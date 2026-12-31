using System.Runtime.CompilerServices;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Locks;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    static readonly ConditionalWeakTable<World, Dictionary<string, List<TownFixture>>> stockByHouse = new();

    static void LinkStock(World world, string parent, BuildSite site, Fixture box, int function)
    {
        if (box.Contents is not { } grid || world.Buildings.Find(parent)?.Owner != box.Owner) return;
        var entry = new TownFixture(box.Id, box.RecordId, false, site.Position, TownBuildings.YawOf(site.Rotation))
        {
            StorageWidth = grid.Width,
            StorageHeight = grid.Height,
            Floor = site.Floor,
            Function = function
        };
        if (!entry.HoldsShopStock) return;
        var index = stockByHouse.GetOrCreateValue(world);
        if (!index.TryGetValue(parent, out var list)) index.Add(parent, list = []);
        list.Add(entry);
    }

    static IReadOnlyList<TownFixture> StockFixtures(World world, Home h, int owner)
    {
        if (!stockByHouse.TryGetValue(world, out var index) || !index.TryGetValue(h.Id, out var list)) return [];
        return list.Where(e => world.Fixtures.Find(e.Id) is { Contents: not null } f && f.Owner == owner &&
            world.Buildings.Find(e.Id) is { Destroyed: false, Complete: true } b && b.Parent == h.Id && b.Owner == owner).ToArray();
    }
}
