using HarmonyLib;
using System.Collections;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    const string RebuildKey = "Lolu_PON_rebuild_ai", RebuildGroup = "Lolu_PON_rebuild_group";
    sealed class Watch(Squad? unit, string package)
    {
        public Squad? Unit = unit;
        public string Package = package;
        public bool Pending, Ready;
    }
    static readonly Func<World, Squad, bool> wiped = Method<Func<World, Squad, bool>>(typeof(PopulationSystem), "AllDead");
    static void WatchMain(World w, PopulationData d, Home h, Squad s, string package)
    {
        if (d.Db.Find(h.Template)?.GetBool("regenerates") != true) return;
        var registry = leases.GetOrCreateValue(w);
        if (!h.Mate) registry.Watches[h.Id] = new(s, package);
        else if (h.MasterKey == 0 && d.Db.Find(registry.Active.GetValueOrDefault(h.Id)?.Template ?? "")?.GetReferences("housemates").Any(x => x.TargetStringId == h.Template) == true)
            registry.Mates[h] = new(s, package);
    }
    static void Declared(World world, Squad squad)
    {
        if (!live.TryGetValue(squad, out var h) || !leases.TryGetValue(world, out var r)) return;
        var watch = h.Mate ? r.Mates.GetValueOrDefault(h) : r.Watches.GetValueOrDefault(h.Id);
        if (watch != null && watch.Unit == squad && wiped(world, squad)) watch.Pending = true;
    }
    // Newly admitted squads have no platoon until the first save and reload.
    static void ObserveDeaths(World w)
    {
        if (!leases.TryGetValue(w, out var r)) return;
        foreach (var m in r.Mates.Values)
            if (!m.Pending && m.Unit is { } unit && w.Squads.Find(unit.Id) == unit && wiped(w, unit)) m.Pending = true;
        foreach (var watch in r.Watches.Values)
            if (!watch.Pending && watch.Unit is { } s && w.Squads.Find(s.Id) == s && wiped(w, s)) watch.Pending = true;
    }
    internal static void Repopulate(World w, PopulationData d)
    {
        if (!leases.TryGetValue(w, out var r) || (r.Watches.Count == 0 && r.Mates.Count == 0) || w.Settings.Server != null ||
           w.LoadedZones is not { } zones || w.SystemOf<PopulationSystem>() is not { } pop) return;
        ObserveDeaths(w);
        int serial = 0;
        foreach (var id in r.Keys)
            if (r.Watches.TryGetValue(id, out var watch) && watch.Pending && r.Active.TryGetValue(id, out var h)) TryRebuild(w, d, r, zones, pop, h, watch, 0);
        foreach (var (mate, tracker) in r.Mates)
        {
            serial++;
            if (tracker.Pending && r.Active.ContainsKey(mate.Id)) TryRebuild(w, d, r, zones, pop, mate, tracker, serial);
        }
        static void TryRebuild(World w, PopulationData d, Registry r, IReadOnlyCollection<ZoneCoordinate> zones, PopulationSystem pop, Home h, Watch watch, int index)
        {
            string id = h.Id;
            int faction = d.FactionIndex(h.SquadOwner);
            if (faction < 0 || faction == d.PlayerFaction || w.Buildings.Find(id) is not { } b ||
               b.Destroyed || b.Town != h.Town || w.Buildings.FindTown(b.Town)?.Owner != d.PlayerFaction ||
               b.Owner != d.FactionIndex(h.Faction) || b.Owner == d.PlayerFaction) return;
            if (!zones.Contains(b.Zone)) { watch.Ready = true; return; }
            if (!watch.Ready || d.Db.Find(h.Template) is not { } rec || !rec.GetBool("regenerates")) return;
            if (w.Squads.All.Any(a => live.TryGetValue(a, out var link) && (h.Mate ? ReferenceEquals(link, h) : link.Id == id && !link.Mate) && !wiped(w, a))) return;
            if (w.Platoons.All.Any(p => !p.Dead && p.Saved is { Despawned: false } sp && homes.TryGetValue(sp, out var link) && (h.Mate ? ReferenceEquals(link, h) : link.Id == id && !link.Mate))) return;
            watch.Ready = false;
            var at = new Vector2(b.Position.X, b.Position.Z);
            ulong key = unchecked((ulong)w.Tick + (ulong)index * 0x9e3779b97f4a7c15UL + 1469598103934665603UL);
            foreach (char c in id + ":" + h.Template) key = unchecked((key ^ c) * 1099511628211UL);
            var t = SquadTemplate.From(rec);
            var made = AccessTools.Method(typeof(PopulationSystem), "BuildOne").Invoke(pop, [t, faction, d.FactionRecord(faction), key, w.Seed, at, 0, null, -1, null, w.Tick, null, null]);
            if (made == null) return;
            AccessTools.Property(made.GetType(), "NearY").SetValue(made, b.Position.Y);
            var spawn = AccessTools.Method(typeof(PopulationSystem), "SpawnSquad");
            var s = (Squad)spawn.Invoke(pop, [w, made, null, 100f, false, -1, false, 0f, false, null, false, -1, CharacterSpawnKind.PlatoonRegenerate, true])!;
            if (s.Members.Count == 0) { w.Squads.Remove(s.Id); return; }
            var next = h.Mate ? h : h with { Resident = Hand.Null };
            if (!h.Mate) r.Active[id] = next;
            s.HomeBuilding = Residence(w, b, next, h.Template);
            s.HomeCentre = at; s.HomeFilled = true;
            live.Add(s, next);
            foreach (var m in s.Members) first.Add(w.Characters.Cold(m.Slot)!, next);
            watch.Unit = s; watch.Pending = false;
            if (w.SystemOf<AiSystem>() is { } brain)
            {
                if (s.Ai == null) AccessTools.Method(typeof(AiSystem), "Attach", [typeof(World), typeof(Squad)]).Invoke(brain, [w, s]);
                if (watch.Package != "" && d.Ai.Package(watch.Package) != null)
                    setPackages(brain, w, new SetSquadPackages(s.Id, [new SquadPackage(0, watch.Package)]) { Tick = w.Tick });
            }
            Board(s); RestoreMaster(w, s);
        }
    }

    // Only missing platoons need a marker. Equal template IDs can represent distinct squads.
    const string MateKey = "Lolu_PON_pending_mates";
    sealed record Ticket(string Template, string Faction, int Group, string Package);
    static void SaveMates(World w, Home h, FcsRecord state)
    {
        state.Strings.Remove(MateKey);
        if (!leases.TryGetValue(w, out var r) || r.Mates.Count == 0) return;
        var jobs = r.Mates.Where(x => x.Key.Id == h.Id && x.Value.Pending)
            .Select(x => new Ticket(x.Key.Template, x.Key.SquadOwner, x.Key.GroupKey, x.Value.Package)).ToArray();
        if (jobs.Length > 0) state.Strings[MateKey] = System.Text.Json.JsonSerializer.Serialize(jobs);
    }
    static void RestoreMates(World w, PopulationData d, SaveGame game)
    {
        if (!leases.TryGetValue(w, out var r)) return;
        foreach (var h in r.Active.Values)
        {
            if (w.Buildings.Find(h.Id) is not { } b || !game.Zones.TryGetValue(b.Zone, out var zone) ||
               zone.File.Records.FirstOrDefault(x => x.StringId == h.Id + "-S23")?.Strings.GetValueOrDefault(MateKey) is not { } json) continue;
            Ticket[]? jobs;
            try { jobs = System.Text.Json.JsonSerializer.Deserialize<Ticket[]>(json); }
            catch (System.Text.Json.JsonException) { continue; }
            foreach (var t in jobs ?? [])
            {
                if (t?.Template == null || t.Faction == null || t.Package == null ||
                   d.Db.Find(h.Template)?.GetReferences("housemates").Any(x => x.TargetStringId == t.Template) != true ||
                   d.Db.Find(t.Template)?.GetBool("regenerates") != true) continue;
                var mate = h with { Mate = true, MemberFaction = t.Faction, Template = t.Template, GroupKey = t.Group, Resident = Hand.Null };
                r.Mates[mate] = new(null, t.Package) { Ready = true, Pending = true };
            }
        }
    }
}
