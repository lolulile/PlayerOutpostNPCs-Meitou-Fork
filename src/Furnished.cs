using HarmonyLib;
using Meitou.Data.World;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using System.Runtime.CompilerServices;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // Mark the individual site, not a record name or position shared with another piece.
    const string LoanKey = "Lolu_PON_loan_v1";
    // Same item transfer as ProductionSystem.Sync when a machine loses its site.
    static readonly Action<ProductionSystem, World, Machine> dropAll = Method<Action<ProductionSystem, World, Machine>>(typeof(ProductionSystem), "DropAll");
    static void ReplaceInterior(World w, BuildSite house)
    {
        var production = w.SystemOf<ProductionSystem>();
        foreach (var piece in w.Buildings.All.Where(x => x.Parent == house.Id && !x.Destroyed).ToArray())
        {
            var machine = w.Machines.Find(piece.Id);
            var grids = new HashSet<Inventory>();
            if (machine != null)
            {
                dropAll(production!, w, machine);
                if (machine.Storage is { } grid) grids.Add(grid);
                AccessTools.Method(w.Machines.GetType(), "Remove", [typeof(string)]).Invoke(w.Machines, [piece.Id]);
            }
            foreach (var f in w.Fixtures.OfBuilding(piece.Id))
                if (f.Contents is { } inventory && grids.Add(inventory))
                    foreach (var item in inventory.Items.ToArray()) w.GroundItems.Drop(item, piece.Position, 0);
            AccessTools.Method(w.Fixtures.GetType(), "RemoveBuilding").Invoke(w.Fixtures, [w, piece.Id]);
            AccessTools.Method(w.Furniture.GetType(), "Forget", [typeof(string)]).Invoke(w.Furniture, [piece.Id]);
            w.Buildings.Remove(piece);
        }
    }
    sealed record Loan(string Parent, bool Sales) { public bool Pending; }
    static readonly ConditionalWeakTable<BuildSite, Loan> loans = new();
    static void Lend(World w, PopulationData d, BuildSite house, bool merchant)
    {
        var prod = w.SystemOf<ProductionSystem>();
        foreach (var b in w.Buildings.All.Where(x => x.Parent == house.Id && !x.Destroyed).ToArray())
        {
            if (b.Owner != d.PlayerFaction) continue;
            if (!b.Complete)
            {
                // Transfer the construction site without activating furniture or stock.
                b.Owner = house.Owner;
                loans.Add(b, new(house.Id, false));
                continue;
            }
            var rec = d.Db.Find(b.Record);
            var machine = w.Machines.Find(b.Id);
            int fn = machine?.Data.Function ?? (rec?.GetReferences("functionality") is [var link, ..] ?
                d.Db.Find(link.TargetStringId)?.GetInt("function", -1) ?? -1 : -1);
            // Ownership applies even when no container or production component exists.
            b.Owner = house.Owner;
            bool sales = false;
            if (fn is TownBuildings.ShopFunction or TownBuildings.GeneralStorageFunction or TownBuildings.ResourceStorageFunction)
            {
                machine ??= prod?.Ensure(w, b);
                w.Fixtures.RegisterPlayerBuilding(w, d, b);
                var box = w.Fixtures.Find(b.Id);
                var grid = box?.Contents is { Items.Count: > 0 } existing ? existing : machine?.Storage ?? box?.Contents;
                if (grid != null && box == null && w.Fixtures.OfBuilding(b.Id).Count == 0)
                {
                    box = new Fixture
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
                    index(w.Fixtures, b.Id, [box]);
                }
                if (grid != null && box?.Kind == FixtureKind.Container &&
                    (machine?.Storage is not { Items.Count: > 0 } old || old == grid))
                {
                    // Transfer the grid itself. Production must not drop the same items on its next sync.
                    AccessTools.Property(typeof(Fixture), "Contents").SetValue(box, grid);
                    box.LoadedContents = null;
                    if (machine != null) AccessTools.Method(w.Machines.GetType(), "Remove", [typeof(string)]).Invoke(w.Machines, [b.Id]);
                    box.Owner = b.Owner;
                    var list = storage.GetOrCreateValue(w);
                    if (!list.Contains(box)) list.Add(box);
                    sales = merchant && fn == TownBuildings.ShopFunction;
                    if (sales) LinkStock(w, house.Id, b, box, fn);
                }
            }
            var loan = new Loan(house.Id, sales);
            loans.Add(b, loan);
            if (sales && w.Fixtures.Find(b.Id)?.Contents is { Items.Count: > 0 } stock)
            {
                loan.Pending = true; pendingStock.Add(stock, loan);
            }
            foreach (var f in w.Fixtures.OfBuilding(b.Id)) f.Owner = b.Owner;
        }
    }
}
