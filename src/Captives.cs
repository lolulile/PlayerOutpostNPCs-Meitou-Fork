using Meitou.Simulation.Factions;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // Town cages are indexed under a house, player-built cages under their own site.
    // Only expose the combined view during native captive generation.
    [ThreadStatic] static (FixtureRegistry Registry, string Id, List<Fixture> Cages)? scope;
    static void Cages(FixtureRegistry __instance, string __0, ref IReadOnlyList<Fixture> __result)
    {
        if (scope is { } s && s.Registry == __instance && s.Id == __0) __result = s.Cages;
    }
    static void AddCaptives(World w, PopulationData d, PopulationSystem pop, object built, Squad owner, Home h)
    {
        var t = SquadTemplate.From(d.Db.Find(h.Template)!);
        if (t.Slaves.Count == 0 && t.Prisoners.Count == 0) return;
        var fixtures = w.Fixtures;
        var cages = new List<Fixture>();
        foreach (var piece in w.Buildings.All)
        {
            if (piece.Parent != h.Id || piece.Destroyed || !piece.Complete || piece.Owner != owner.Faction) continue;
            fixtures.RegisterPlayerBuilding(w, d, piece);
            foreach (var f in fixtures.OfBuilding(piece.Id))
                if (f.Kind == FixtureKind.Cage && f.Owner == owner.Faction) cages.Add(f);
        }
        var stateType = AccessTools.Inner(typeof(PopulationSystem), "SiteState");
        var state = Activator.CreateInstance(stateType, [null, -1])!;
        AccessTools.Property(built.GetType(), "Home").SetValue(built, owner.HomeBuilding);
        var prior = scope;
        try
        {
            scope = (fixtures, h.Id, cages);
            foreach (string operation in new[] { "MakePrisoners", "MakeSlaves" })
                AccessTools.Method(typeof(PopulationSystem), operation).Invoke(pop, [w, built, owner, null, 100f, state]);
        }
        finally { scope = prior; }
        foreach (int id in (IReadOnlyList<int>)AccessTools.Field(stateType, "Squads").GetValue(state)!)
        {
            if (w.Squads.Find(id) is not { } group || group.Faction == d.PlayerFaction || group.Members.Count == 0) continue;
            var child = h with { GroupKey = 0, MasterKey = group.SlaveCreated ? h.GroupKey : 0, Mate = true, Template = group.TemplateId, MemberFaction = d.FactionId(group.Faction) };
            group.HomeBuilding = owner.HomeBuilding! with { Fixtures = [], ResidentsTemplate = group.TemplateId };
            group.HomeCentre = owner.HomeCentre; group.HomeFilled = true;
            live.Add(group, child);
            foreach (var m in group.Members) first.Add(w.Characters.Cold(m.Slot)!, child);
            Board(group);
        }
    }
    // Squad IDs are allocated on activation. Match within the saved home,
    // in either activation order, without changing escaped or freed members.
    static void RestoreMaster(World world, Squad squad)
    {
        if (!live.TryGetValue(squad, out var h) || (h.MasterKey == 0 && h.GroupKey == 0)) return;
        foreach (var other in world.Squads.All)
        {
            if (other == squad || !live.TryGetValue(other, out var a) || a.Id != h.Id) continue;
            if (h.MasterKey > 0 && a.GroupKey == h.MasterKey) Link(squad, other);
            if (h.GroupKey > 0 && a.MasterKey == h.GroupKey) Link(other, squad);
        }
        void Link(Squad slaves, Squad master)
        {
            foreach (var id in slaves.Members)
                if (world.Characters.Cold(id.Slot) is { SlaveState: 1, SlaveMaster: < 0 } c && c.SlaveOwner == master.Faction)
                    c.SlaveMaster = master.Id;
        }
    }
}
