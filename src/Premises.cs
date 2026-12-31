using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Locks;
namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // CrimeSystem checks the building record, not TownBuilding.IsShop.
    // Stamp only the main squad and leave the clock and door rounds to Meitou.
    static void SetupHouse(World w, BuildSite site, SquadTemplate t, string layout = "")
    {
        var reg = w.Fixtures;
        SetResidentName(site, Meitou.Data.World.ResidentRuins.DisplayName(t with { LayoutInterior = layout }));
        reg.NoteSetup(site.Id, t);
        reg.NoteAssigned(site.Id, t);
        reg.RecordOf(site.Id)!.Designation = Designation(t);
        site.Public = t.PublicDay;
        reg.SetPublic(site.Id, t.PublicDay);
    }

    static void ResetHouse(World w, BuildSite site)
    {
        if (originalNames.TryGetValue(site, out var before)) { site.CustomName = before.Custom; originalNames.Remove(site); }
        if (w.Fixtures.RecordOf(site.Id) is { } r)
        {
            r.Designation = 0;
            r.PublicDay = false;
            r.Template = null;
        }
        site.Public = false;
        w.Fixtures.SetPublic(site.Id, false);
        if (w.SystemOf<LockSystem>() is { } locks)
            AccessTools.Method(typeof(LockSystem), "ClearHouseLocked").Invoke(locks, [site.Id]);
    }
}
