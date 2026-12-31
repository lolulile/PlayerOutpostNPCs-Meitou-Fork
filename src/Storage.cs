using Meitou.Simulation.Construction;
using Meitou.Data.World;
using Meitou.Simulation.Factions;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    static readonly Action<FixtureRegistry, string, List<Fixture>> index = Method<Action<FixtureRegistry, string, List<Fixture>>>(typeof(FixtureRegistry), "IndexBuilding");
    static readonly Func<SavedPiece, Inventory, ItemFactory, Action<Inventory>?, IReadOnlyList<FactionData>?, List<SaveItem>?> unpack = Method<Func<SavedPiece, Inventory, ItemFactory, Action<Inventory>?, IReadOnlyList<FactionData>?, List<SaveItem>?>>(typeof(FurnitureInventorySave), "Read");
    static readonly Action<SavedPiece, Fixture, Inventory> pack = Method<Action<SavedPiece, Fixture, Inventory>>(typeof(FurnitureInventorySave), "WriteInto");
    static readonly ConditionalWeakTable<World, List<Fixture>> storage = new();
    static SavedPiece? Piece(SaveGame save, Meitou.Simulation.Construction.BuildSite site)
    {
        if (!save.Zones.TryGetValue(site.Zone, out var z) ||
            z.BuildingList?.Instances.FirstOrDefault(i => i.Id == site.Id && !i.IsRemoved && i.Target == site.Record) is not { } i) return null;
        return new SavedPiece(z, i, null, false);
    }
    static void LoadStorage(World world, SaveGame save, PopulationData data)
    {
        var houses = new HashSet<string>();
        foreach (var zone in save.Zones.Values)
            foreach (var state in zone.File.Records)
            {
                if (!Plugin.Wiped(state) || !state.StringId.EndsWith("-S23", StringComparison.Ordinal) ||
                   state.Strings.GetValueOrDefault("residents template") is not { Length: > 0 } template ||
                   state.Strings.GetValueOrDefault("owner faction ID") is not { Length: > 0 } faction ||
                   world.Buildings.Find(state.StringId[..^4]) is not { } b || b.Destroyed || b.Parent != null || b.Town <= 0 ||
                   b.Owner < 0 || b.Owner == data.PlayerFaction || data.FactionId(b.Owner) != faction ||
                   world.Buildings.FindTown(b.Town) is not { } town || town.Owner != data.PlayerFaction ||
                   town.SaveHandle != Hand.Read(state, "town") || Tenant(world, b.Id) != null) continue;
                var layout = state.Strings.GetValueOrDefault(LayoutKey, "");
                leases.GetOrCreateValue(world).Register(new(b.Id, b.Town, faction, Hand.Null, template, layout));
                if (state.Strings.TryGetValue(RebuildKey, out var pkg) && data.Db.Find(template)?.GetBool("regenerates") == true)
                {
                    var regW = leases.GetOrCreateValue(world);
                    regW.Active[b.Id] = regW.Active[b.Id] with { GroupKey = state.Ints.GetValueOrDefault(RebuildGroup) };
                    regW.Watches[b.Id] = new Watch(null, pkg) { Ready = true, Pending = true };
                }
                houses.Add(b.Id);
                if (data.Db.Find(template) is { } rec && SquadFactory.IsTemplate(rec))
                    SetupHouse(world, b, SquadTemplate.From(rec), layout);
            }
        RestoreMates(world, data, save);
        // Populate the panel even when loading directly into a paused world.
        world.SystemOf<Local>()?.Schedule(world);
        if (world.Saved is not { } pop || storage.TryGetValue(world, out _)) return;
        foreach (var sp in pop.Platoons) if (homes.TryGetValue(sp, out var h) && !sp.Despawned) houses.Add(h.Id);
        if (houses.Count == 0) return;
        if (leases.TryGetValue(world, out var registry)) foreach (var h in registry.Active.Values)
            if (world.Buildings.Find(h.Id) is { } site) RegisterItems(world, data, site, h, save);
        var list = storage.GetOrCreateValue(world);
        var reg = world.Fixtures;
        var note = AccessTools.Property(typeof(FixtureRegistry), "NoteContainerOwners").GetValue(reg) as Action<Inventory, int>;
        var tags = save.Zones.Values.SelectMany(z => z.File.Records).Where(r => r.Ints.ContainsKey(LoanKey))
            .ToLookup(r => r.StringId, r => r.Ints[LoanKey]);
        foreach (var b in world.Buildings.All)
        {
            if (b.Parent is { } parentId && houses.Contains(parentId) && !b.Destroyed && b.Complete &&
               data.Db.Find(b.Record)?.GetReferences("functionality") is [var role, ..] &&
               data.Db.Find(role.TargetStringId)?.GetInt("function", -1) == TownBuildings.CageFunction)
                reg.RegisterPlayerBuilding(world, data, b);
            if (b.Parent is { } host && houses.Contains(host) && b.Owner != data.PlayerFaction &&
                tags[b.Id + "-S23"].FirstOrDefault() is int tag && tag is 1 or 2 or 3)
                loans.Add(b, new(host, tag != 1 || IsLegacyCounter(world, data, b, host)) { Pending = tag == 3 });
            if (b.Parent is not { } parent || !houses.Contains(parent) || b.Owner < 0 || b.Owner == data.PlayerFaction ||
                b.Destroyed || !b.Complete || world.Machines.Find(b.Id) != null ||
                data.Db.Find(b.Record) is not { } rec || !rec.GetBool("has inventory") ||
                Piece(save, b) is not { } piece) continue;
            var inv = piece.Zone.File.Records.FirstOrDefault(r => r.RecordType == FcsRecordType.InventoryState && piece.Instance.States.Contains(r.StringId));

            var size = MachineData.StorageGrid(data.Db, rec);
            var grid = new Inventory(size.Width, size.Height) { StackBonusMult = rec.GetFloat("stackable bonus mult", 1) };
            List<SaveItem>? snapshot = inv == null ? [] : unpack(piece, grid, data.Items, g => note?.Invoke(g, b.Owner), data.Factions);
            List<SaveItem> raw = inv == null ? [] : SaveInventory.Read(piece.Zone.File, inv);
            if (snapshot == null || raw.Count != (inv?.Instances.Count ?? 0) || !CompleteItems(raw, snapshot))
            {
                Console.WriteLine($"[PON WARN] incomplete inventory, skipped {b.Id}");
                continue;
            }
            reg.RegisterPlayerBuilding(world, data, b);
            var f = reg.Find(b.Id);
            if (f == null)
            {
                if (reg.OfBuilding(b.Id).Count != 0) continue;
                f = new Fixture
                {
                    Id = b.Id,
                    Building = b.Id,
                    HostRecordId = b.Record,
                    Kind = FixtureKind.Container,
                    Owner = b.Owner,
                    Position = b.Position,
                    Rotation = b.Rotation,
                    RecordId = b.Record,
                    Contents = grid
                };
                index(reg, b.Id, [f]);
            }
            else
            {
                if (f.Kind != FixtureKind.Container || f.Owner != b.Owner || f.Contents != null) continue;
                AccessTools.Property(typeof(Fixture), "Contents").SetValue(f, grid);
            }
            f.LoadedContents = snapshot;
            list.Add(f);
            if (loans.TryGetValue(b, out var pending) && pending.Pending) pendingStock.Add(grid, pending);
            if ((!loans.TryGetValue(b, out var loan) || loan.Sales) && rec.GetReferences("functionality") is [var fn, ..] && data.Db.Find(fn.TargetStringId) is { } definition)
                LinkStock(world, parent, b, f, definition.GetInt("function", -1));
        }
        if (Plugin.Options.DebugLog) Console.WriteLine($"[PON] containers={list.Count} stacks={list.Sum(f => f.Contents!.Items.Count)}");
    }
    static bool IsLegacyCounter(World world, PopulationData data, BuildSite b, string host)
    {
        if (!b.Complete || Tenant(world, host) is not { } tenant || data.FactionId(b.Owner) != tenant.Item1 ||
           data.Db.Find(b.Record)?.GetReferences("functionality") is not [var fn, ..] ||
           data.Db.Find(fn.TargetStringId)?.GetInt("function", -1) != TownBuildings.ShopFunction ||
           data.Db.Find(tenant.Item2) is not { } rec || !SquadFactory.IsTemplate(rec)) return false;
        var t = SquadTemplate.From(rec);
        return t.HasShop || t.BuildingDesignation is 1 or 3;
    }
    static bool CompleteItems(List<SaveItem> a, List<SaveItem> b)
    {
        if (a.Count != b.Count) return false;
        if (a.Count == 0) return true;
        if (a.Select(x => (x.X, x.Y)).Distinct().Count() != a.Count) return false;
        foreach (var x in a)
        {
            var y = b.Find(i => i.X == x.X && i.Y == x.Y && i.BaseId == x.BaseId && i.Quantity == x.Quantity);
            if (y == null || !CompleteItems(x.Contents ?? [], y.Contents ?? [])) return false;
        }
        return true;
    }
    static void WriteStorage(SaveGame game, World world)
    {
        if (!storage.TryGetValue(world, out var list)) return;
        foreach (var f in list)
            if (world.Fixtures.Find(f.Id) == f && f.Contents is { } grid && world.Buildings.Find(f.Id) is { } b &&
                !b.Destroyed && b.Record == f.RecordId && b.Owner == f.Owner && Piece(game, b) is { } piece) pack(piece, f, grid);
    }
}
