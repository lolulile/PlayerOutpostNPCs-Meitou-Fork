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
    static readonly ConditionalWeakTable<CharacterCold, Home> first = new();
    static TownBuilding Residence(World w, BuildSite b, Home h, string template)
    {
        var home = built(b) with { Name = b.CustomName ?? b.Name, InteriorLayout = h.Layout, OwnerFactionId = h.Faction, ResidentsTemplate = template, CanHouse = true, Fixtures = h.Mate ? [] : StockFixtures(w, h, b.Owner) };
        if (w.SystemOf<PopulationSystem>()?.Data is not { } d || d.Db.Find(template) is not { } r) return home;
        // FindGate prefers the assigned home over a nearby gate.
        if (d.Db.Find(b.Record) is { } shellRecord && TownBuildings.IsGate(d.Db, shellRecord, new()))
            home = home with { IsGate = true, IsGateway = shellRecord.GetBool("is gateway"), HasInterior = shellRecord.GetReferences("interior").Count > 0 };
        var t = SquadTemplate.From(r);
        List<HomeSpot> spots = [], furniture = [];
        foreach (var child in w.Buildings.All)
        {
            if (child.Parent != b.Id || child.Destroyed || !child.Complete || d.Db.Find(child.Record) is not { } rec) continue;
            if (!rec.GetBool("is node"))
            {
                if (TownBuildings.FurnitureSpot(d.Db, rec, child.Position, TownBuildings.YawOf(child.Rotation)) is { } seat)
                    furniture.Add(seat with { Piece = child.Id, Floor = child.Floor });
                continue;
            }
            spots.Add(new HomeSpot(TownBuildings.NodeKind(rec), child.Position, TownBuildings.YawOf(child.Rotation) - MathF.PI / 2)
            {
                NodeType = rec.GetInt("node type"),
                Floor = child.Floor
            });
        }
        // Vanilla saves omit invisible interior nodes. Mirror TownBuildingContents.LaySpot
        // without spawning furniture or replacing the squad's selected AI.
        if (h.Layout.Length > 0 && d.Layouts is { } layouts && d.Db.Find(b.Record) is { } shell &&
            layouts.Find(shell, h.Layout, false) is { } plan)
        {
            foreach (var item in layouts.Items(plan))
            {
                var node = item.Building;
                if (!node.GetBool("is node")) continue;
                var (pos, rot) = BuildingLayouts.Place(b.Position, b.Rotation, item);
                var kind = TownBuildings.NodeKind(node);
                int type = node.GetInt("node type");
                if (spots.Any(s => s.Kind == kind && s.NodeType == type && Vector3.DistanceSquared(s.Position, pos) <= 0.01f)) continue;
                spots.Add(new HomeSpot(kind, pos, TownBuildings.YawOf(rot) - MathF.PI / 2) { NodeType = type, Floor = item.Floor });
            }
        }
        return home with { Spots = spots, Furniture = furniture, IsBar = t.BuildingDesignation == 3, IsShop = t.BuildingDesignation == 1 || t.HasShop };
    }
    sealed record Match(Home Home, int Id);
    static readonly ConditionalWeakTable<SavePlatoon, Match> fresh = new();
    static void Captured(object __instance, int squadId, object members)
    {
        if (squadId < 0 || members is not IList { Count: > 0 } m ||
            !first.TryGetValue((CharacterCold)((ITuple)m[0]!)[0]!, out var h)) return;
        var jobs = (IList)AccessTools.Field(__instance.GetType(), "_jobs").GetValue(__instance)!;
        var job = jobs[jobs.Count - 1]!;
        var p = (SavePlatoon)AccessTools.Property(job.GetType(), "Platoon").GetValue(job)!;
        if (p.FactionId == h.SquadOwner && p.SquadTemplate == h.Template) fresh.Add(p, new(h, squadId));
    }
    internal static bool EligibleShell(World w, PopulationData d, BuildSite b) =>
        b.Complete && !b.Destroyed && !b.TownBuilt && b.LevelPlacement == null && b.Parent == null &&
        b.Owner == d.PlayerFaction && b.Town > 0 && w.Buildings.FindTown(b.Town)?.Owner == d.PlayerFaction &&
        BuildingRegistry.TryParseId(b.Id, out _, out _) && d.Db.Find(b.Record) is { } shell &&
        (shell.GetReferences("interior").Count > 0 || TownBuildings.IsGate(d.Db, shell, new()));
    internal static bool Vacant(World w, PopulationData d, BuildSite b) =>
        EligibleShell(w, d, b) &&
        !w.Buildings.All.Any(x => x.Parent == b.Id && !x.Destroyed && x.Owner != d.PlayerFaction);
    internal static bool AdmitConfigured(World w, PopulationData d, string id, string faction, string template, string layout, string package, string counts)
    {
        var fac = d.FactionIndex(faction);
        if (w.Settings.Server != null || fac < 0 || fac == d.PlayerFaction || w.Buildings.Find(id) is not { } b || !Vacant(w, d, b) ||
           d.Db.Find(template) is not { Type: FcsRecordType.SquadTemplate } r || w.SystemOf<PopulationSystem>() is not { } pop) return false;
        if (Configure(SquadTemplate.From(r), counts) is not { } t) return false;
        var brain = w.SystemOf<AiSystem>();
        if (package != "" && (brain == null || d.Ai.Package(package) == null)) return false;
        if (!Catalog(d).Rows.Any(x => x.Id == faction && x.Squads.Any(a => a.Id == template))) return false;
        if (!string.IsNullOrEmpty(t.Faction))
        {
            faction = t.Faction; fac = d.FactionIndex(faction);
            if (fac < 0 || fac == d.PlayerFaction) return false;
        }
        LayoutItem[] items = [];
        if (layout != "")
        {
            if (w.SystemOf<Meitou.Simulation.Production.ProductionSystem>() == null && w.Buildings.All.Any(x => x.Parent == id && w.Machines.Find(x.Id) != null)) return false;
            if (d.Layouts?.Find(d.Db.Find(b.Record)!, layout, false) is not { } plan) return false;
            items = d.Layouts.Items(plan).ToArray();
            if (items.Length == 0 && !d.Layouts.ItemGroups(plan).Any()) return false;
        }
        ulong key = 14695981039346656037UL;
        foreach (char c in id + ":" + template) key = unchecked((key ^ c) * 1099511628211UL);
        var at = new Vector2(b.Position.X, b.Position.Z);
        var made = AccessTools.Method(typeof(PopulationSystem), "BuildOne").Invoke(pop, [t, fac, d.FactionRecord(fac), key, w.Seed, at, 0, null, -1, null, w.Tick, null, null]);
        if (made == null) return false;
        var extra = new List<(object Built, string Id)>();
        ulong serial = 0;
        foreach (var link in t.Housemates)
        {
            var (low, high) = SquadFactory.HousemateRange(link);
            var seed = unchecked(key + w.Seed + (ulong)w.Tick + ++serial * 0x9e3779b97f4a7c15UL);
            int number = high > low ? new Random(unchecked((int)(seed ^ (seed >> 32)))).Next(low, high + 1) : low;
            if (number <= 0 || d.Db.Find(link.Id) is not { } entry || !SquadFactory.IsTemplate(entry)) continue;
            var mate = SquadTemplate.From(entry) with { Faction = faction };
            for (int n = 0; n < number; n++)
            {
                var planMate = AccessTools.Method(typeof(PopulationSystem), "BuildOne").Invoke(pop, [mate, fac, d.FactionRecord(fac), unchecked(key + ++serial), w.Seed, at, 0, null, -1, null, w.Tick, null, null]);
                if (planMate == null) continue;
                AccessTools.Property(planMate.GetType(), "NearY").SetValue(planMate, b.Position.Y);
                extra.Add((planMate, link.Id));
            }
        }
        AccessTools.Property(made.GetType(), "NearY").SetValue(made, b.Position.Y);
        var spawn = AccessTools.Method(typeof(PopulationSystem), "SpawnSquad");
        var s = (Squad)spawn.Invoke(pop, [w, made, null, 100f, false, -1, false, 0f, false, null, false, -1, spawn.GetParameters()[12].DefaultValue, false])!;
        if (s.Members.Count == 0) return false;
        if (layout != "") ReplaceInterior(w, b);
        b.Owner = fac;
        SetupHouse(w, b, t, layout);
        foreach (var fixture in w.Fixtures.OfBuilding(id)) fixture.Owner = fac;
        var h = new Home(id, b.Town, faction, Hand.Null, template, layout, GroupKey: t.Slaves.Count > 0 ? 1 : 0);
        if (layout == "") Lend(w, d, b, t.HasShop || t.BuildingDesignation is 1 or 3);
        foreach (var i in items)
        {
            var (pos, rot) = BuildingLayouts.Place(b.Position, b.Rotation, i);
            var rec = i.Building;
            var child = new BuildSite { Materials = [], Id = w.Buildings.NewId(WorldLayout.ZoneOf(pos.X, pos.Z)), Record = rec.StringId, Name = rec.Name, Position = pos, Rotation = rot, Floor = i.Floor, Outside = i.Outside, Parent = id, Owner = fac, Town = b.Town, Complete = true, Progress = 1, Target = 1 };
            w.Buildings.Add(child);
            var reg = w.Fixtures;
            reg.RegisterPlayerBuilding(w, d, child);
            if (!rec.GetBool("has inventory")) continue;
            var size = MachineData.StorageGrid(d.Db, rec);
            var grid = new Inventory(size.Width, size.Height) { StackBonusMult = rec.GetFloat("stackable bonus mult", 1) };
            var box = reg.Find(child.Id);
            if (box == null && reg.OfBuilding(child.Id).Count == 0)
            {
                box = new Fixture { Id = child.Id, Building = child.Id, HostRecordId = child.Record, Kind = FixtureKind.Container, Owner = fac, Position = pos, Rotation = rot, RecordId = child.Record, Contents = grid };
                index(reg, child.Id, [box]);
            }
            if (box?.Kind != FixtureKind.Container) continue;
            if (box.Contents == null) AccessTools.Property(typeof(Fixture), "Contents").SetValue(box, grid);
            storage.GetOrCreateValue(w).Add(box);
            if (rec.GetReferences("functionality") is [var fn, ..] && d.Db.Find(fn.TargetStringId) is { } def)
                LinkStock(w, id, child, box, def.GetInt("function", -1));
        }
        s.HomeBuilding = Residence(w, b, h, template);
        s.HomeCentre = at; s.HomeFilled = true;
        live.Add(s, h);
        leases.GetOrCreateValue(w).Register(h);
        WatchMain(w, d, h, s, package);
        RegisterItems(w, d, b, h, null);
        foreach (var m in s.Members) first.Add(w.Characters.Cold(m.Slot)!, h);
        if (s.Ai == null && w.SystemOf<AiSystem>() is { } ai) AccessTools.Method(typeof(AiSystem), "Attach", [typeof(World), typeof(Squad)]).Invoke(ai, [w, s]);
        Board(s);
        AddCaptives(w, d, pop, made, s, h);
        int groupKey = 1;
        foreach (var (builtMate, mid) in extra)
        {
            var group = (Squad)spawn.Invoke(pop, [w, builtMate, null, 100f, false, -1, false, 0f, false, null, false, -1, spawn.GetParameters()[12].DefaultValue, false])!;
            if (group.Members.Count == 0) { w.Squads.Remove(group.Id); continue; }
            var secondary = h with { Template = mid, Mate = true, GroupKey = d.Db.Find(mid)!.GetReferences("slaves").Count > 0 ? ++groupKey : 0 };
            group.HomeBuilding = Residence(w, b, secondary, mid);
            group.HomeCentre = at; group.HomeFilled = true;
            live.Add(group, secondary);
            WatchMain(w, d, secondary, group, "");
            foreach (var member in group.Members) first.Add(w.Characters.Cold(member.Slot)!, secondary);
            if (group.Ai == null && brain != null) AccessTools.Method(typeof(AiSystem), "Attach", [typeof(World), typeof(Squad)]).Invoke(brain, [w, group]);
            Board(group);
            AddCaptives(w, d, pop, builtMate, group, secondary);
        }
        if (package != "") setPackages(brain!, w, new SetSquadPackages(s.Id, [new SquadPackage(0, package)]) { Tick = w.Tick });
        return true;
    }
}
