using System.Numerics;
using HarmonyLib;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // Merchant.cpp presetDistance: match record and 3D distance, not facing.
    static LayoutItem[] Preset(PopulationData d, BuildSite house, string name)
    {
        if (name.Length == 0 || d.Db.Find(house.Record) is not { } record ||
           d.Layouts is not { } layouts || !layouts.Names(record, false).Contains(name, StringComparer.Ordinal) ||
           layouts.Find(record, name, false) is not { } plan) return [];
        return layouts.Items(plan).ToArray();
    }
    internal static bool MatchesPreset(LayoutItem[] preset, BuildSite house, BuildSite child)
    {
        if (preset.Length == 0) return false;
        var rotation = house.Rotation.LengthSquared() > 0 ? Quaternion.Normalize(house.Rotation) : Quaternion.Identity;
        var local = Vector3.Transform(child.Position - house.Position, Quaternion.Conjugate(rotation));
        return preset.Any(item => item.Building.StringId == child.Record && Vector3.DistanceSquared(local, item.Position) <= 1f);
    }
    static void ReturnFurniture(World w, PopulationData d, BuildSite child, Loan? loan)
    {
        var rec = d.Db.Find(child.Record);
        bool sales = loan?.Sales ?? (rec?.GetReferences("functionality") is [var fn, ..] &&
            d.Db.Find(fn.TargetStringId)?.GetInt("function", -1) == TownBuildings.ShopFunction);
        loans.Remove(child);
        var fixture = w.Fixtures.Find(child.Id);
        child.Owner = d.PlayerFaction;
        if (!child.Complete) return;
        var machine = w.SystemOf<ProductionSystem>()?.Ensure(w, child);
        if (sales)
        {
            if (fixture?.Contents is { } inventory) pendingStock.Remove(inventory);
            machine?.Storage?.Items.Clear();
            if (machine != null) machine.LoadedItems = null;
            if (fixture != null)
            {
                fixture.Contents?.Items.Clear();
                fixture.LoadedContents = null;
            }
        }
        // Hand the live inventory to production before removing the NPC container.
        if (!sales && machine?.Storage is { } grid && fixture?.Contents is { } contents)
        {
            if (!ReferenceEquals(grid, contents))
            {
                grid.Items.Clear();
                grid.Items.AddRange(contents.Items);
            }
            machine.LoadedItems = fixture.LoadedContents;
        }
        if (fixture != null && (sales || machine?.Storage != null && fixture.Contents != null))
        {
            if (storage.TryGetValue(w, out var list)) list.Remove(fixture);
            AccessTools.Method(w.Fixtures.GetType(), "RemoveBuilding").Invoke(w.Fixtures, [w, child.Id]);
            w.Fixtures.RegisterPlayerBuilding(w, d, child);
        }
        foreach (var f in w.Fixtures.OfBuilding(child.Id)) f.Owner = child.Owner;
    }
}
