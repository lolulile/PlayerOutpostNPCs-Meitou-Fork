using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    sealed class Registry
    {
        public readonly Dictionary<string, Home> Active = new();
        public readonly Dictionary<string, Watch> Watches = new();
        public readonly Dictionary<Home, Watch> Mates = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<string, BuildSite> Removed = new();
        public readonly Dictionary<string, BuildSite> Returned = new();
        public string[] Keys = [];
        public void Register(Home h)
        {
            Active[h.Id] = h;
            Keys = Active.Keys.ToArray();
        }
    }
    static readonly ConditionalWeakTable<World, Registry> leases = new();
    internal static string[] Addresses(World w) => leases.TryGetValue(w, out var r) ? r.Keys : [];
    static readonly Action<PopulationSystem, World, Squad> removeSquad = Method<Action<PopulationSystem, World, Squad>>(typeof(PopulationSystem), "RemoveSquadForGood");
    static bool UnsafeMembers(World w, Squad s)
    {
        foreach (var m in s.Members)
        {
            if (!w.Characters.IsAlive(m) || w.Characters.Cold(m.Slot) is not { } c || c.IsPlayer || c.SquadId != s.Id ||
                !c.CarriedBy.IsNone || !c.Carrying.IsNone) return true;
        }
        return false;
    }
    // Return 4 for confirmation, 5 for success, 6 for stale or unsafe requests, 7 for busy members.
    internal static int Evict(World w, PopulationData d, string id, string faction, string template, bool confirm)
    {
        if (w.Settings.Server != null || !leases.TryGetValue(w, out var reg) || !reg.Active.TryGetValue(id, out var h) ||
            h.Faction != faction || h.Template != template || w.Buildings.Find(id) is not { } b || b.Destroyed || b.Parent != null ||
            b.Town != h.Town || w.Buildings.FindTown(h.Town)?.Owner != d.PlayerFaction || b.Owner == d.PlayerFaction ||
            d.FactionId(b.Owner) != faction || w.SystemOf<PopulationSystem>() is not { } pop) return 6;
        var ps = w.Platoons.All.Where(p => p.Saved is { } sp && !sp.Despawned && homes.TryGetValue(sp, out var a) && a.Id == id).ToArray();
        var squads = w.Squads.All.Where(s => live.TryGetValue(s, out var a) && a.Id == id).ToArray();
        // The registered lease and verified ownership suffice after the last death.
        bool Matches(Home link, int actual) => link.Id == id && link.Town == h.Town &&
            link.Faction == faction && actual >= 0 && actual != d.PlayerFaction &&
            d.FactionIndex(link.SquadOwner) == actual && (link.Mate || actual == b.Owner);
        foreach (var p in ps)
            if (!homes.TryGetValue(p.Saved!, out var savedHome) || !Matches(savedHome, p.Faction) || p.Pinned || p.State == PlatoonState.Activating ||
                (p.SquadId >= 0 && !squads.Any(s => s.Id == p.SquadId))) return 6;
        foreach (var squad in squads)
        {
            if (!live.TryGetValue(squad, out var liveHome) || !Matches(liveHome, squad.Faction) || squad.HomeBuilding?.Key != id ||
               (squad.PlatoonId >= 0 && !ps.Any(p => p.SquadId == squad.Id))) return 6;
            if (UnsafeMembers(w, squad)) return 7;
        }
        var furniture = w.Buildings.All.Where(x => x.Parent == id && x.Owner == b.Owner).ToArray();
        if (!confirm) return 4;
        if (w.Characters.Phase is TablePhase.Parallel or TablePhase.Inputs or TablePhase.Schedule) return 6;
        var preset = Preset(d, b, h.Layout);
        var attached = ps.Select(p => p.SquadId).ToHashSet();
        foreach (var resident in squads) foreach (var member in resident.Members)
            w.Fixtures.ReleaseHeld(w, member);
        foreach (var p in ps)
        {
            if (!pop.DespawnPlatoon(w, p.Id)) return 6;
            homes.Remove(p.Saved!);
        }
        foreach (var squad in squads)
        {
            if (!attached.Contains(squad.Id)) removeSquad(pop, w, squad);
            live.Remove(squad);
        }
        RemoveItems(w, id);
        foreach (var child in furniture)
        {
            if (loans.TryGetValue(child, out var loan) && loan.Parent == id)
            {
                ReturnFurniture(w, d, child, loan);
                continue;
            }
            if (!MatchesPreset(preset, b, child))
            {
                ReturnFurniture(w, d, child, null);
                continue;
            }
            AccessTools.Method(w.Fixtures.GetType(), "RemoveBuilding").Invoke(w.Fixtures, [w, child.Id]);
            AccessTools.Method(w.Furniture.GetType(), "Forget", [typeof(string)]).Invoke(w.Furniture, [child.Id]);
            if (w.Machines.Find(child.Id) != null) AccessTools.Method(w.Machines.GetType(), "Remove", [typeof(string)]).Invoke(w.Machines, [child.Id]);
            w.Buildings.Remove(child);
            reg.Removed[child.Id] = child;
        }
        if (storage.TryGetValue(w, out var list)) list.RemoveAll(x => reg.Removed.ContainsKey(x.Id));
        if (stockByHouse.TryGetValue(w, out var stocks)) stocks.Remove(id);
        b.Owner = d.PlayerFaction;
        ResetHouse(w, b);
        foreach (var fixture in w.Fixtures.OfBuilding(id)) fixture.Owner = b.Owner;
        reg.Returned[id] = b;
        reg.Active.Remove(id);
        reg.Watches.Remove(id);
        foreach (var m in reg.Mates.Keys.Where(a => a.Id == id).ToArray()) reg.Mates.Remove(m);
        reg.Keys = reg.Active.Keys.ToArray();
        w.Buildings.Touch();
        return 5;
    }
    internal static (string, string)? Tenant(World w, string id) =>
        leases.TryGetValue(w, out var r) && r.Active.TryGetValue(id, out var h) ? (h.Faction, h.Template) : null;

    // The native dismantling pass only recognises player-owned entries. Clean copied NPC records too.
    static void ClearReturned(World w, PopulationData d, SaveGame game)
    {
        if (!leases.TryGetValue(w, out var r)) return;
        var removedHandles = new HashSet<Hand>();
        foreach (var child in r.Removed.Values)
        {
            if (w.Buildings.Find(child.Id) != null || Piece(game, child) is not { } piece) continue;
            var zone = piece.Zone;
            var i = piece.Instance;
            var state = zone.File.Records.FirstOrDefault(x => x.StringId == child.Id + "-S23");
            if (state == null) continue;
            var hand = Hand.Read(state, "handle");
            if (!hand.IsNull) removedHandles.Add(hand);
            AccessTools.GetDeclaredMethods(typeof(MachineSave)).Single(m => m.Name == "WriteInventory" && m.GetParameters().Length == 5)
                .Invoke(null, [zone.File, zone.Coordinate, i, null, new List<SaveItem>()]);
            zone.BuildingList!.Instances.Remove(i);
            zone.File.Records.RemoveAll(x => i.States.Contains(x.StringId));
            if (!hand.IsNull && zone.File.SlotLists.Count > 0) zone.File.SlotLists[0] = [.. zone.File.SlotLists[0].Where(x => x != hand.I)];
        }
        foreach (var b in r.Returned.Values)
        {
            if (w.Buildings.Find(b.Id) != b || !game.Zones.TryGetValue(b.Zone, out var z) ||
                z.File.Records.FirstOrDefault(x => x.StringId == b.Id + "-S23") is not { } state) continue;
            foreach (var keep in w.Buildings.All.Where(x => x.Parent == b.Id && x.Owner == d.PlayerFaction))
            {
                if (!game.Zones.TryGetValue(keep.Zone, out var zone) || zone.File.Records.FirstOrDefault(x => x.StringId == keep.Id + "-S23") is not { } child) continue;
                child.Ints.Remove(LoanKey);
                child.Strings.Remove("meitou site owner");
                child.Strings["owner faction ID0"] = child.Strings["owner faction ID"] = d.FactionId(d.PlayerFaction)!;
            }
            state.Ints.Remove(VacatedKey);
            state.Strings.Remove(RebuildKey); state.Ints.Remove(RebuildGroup);
            state.Strings.Remove(MateKey);
            Hand.Null.Write(state, "residents");
            WriteSiteName(b, state);
            ClearGroups(z, state);
            state.Ints.Remove("meitou designation"); state.Strings.Remove("meitou template"); state.Bools.Remove("meitou house locked");
            foreach (var k in state.Ints.Keys.Where(x => x.StartsWith("internalbuildings-") && x.EndsWith("TYPE")).ToArray())
                if (removedHandles.Contains(Hand.Read(state, k[..^4])) || !w.Buildings.All.Any(x => x.Parent == b.Id)) Hand.Null.Write(state, k[..^4]);
            foreach (var k in new[] { "squad template", "squad template0", "residents template", LayoutKey }) state.Strings[k] = "";
            state.Strings.Remove("meitou site owner");
            state.Strings["owner faction ID"] = state.Strings["owner faction ID0"] = d.FactionId(d.PlayerFaction)!;
        }
    }
}
