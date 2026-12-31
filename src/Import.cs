using HarmonyLib;
using System.Runtime.CompilerServices;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace PlayerOutpostNPCs.MeitouFork;

public sealed partial class Plugin
{
    sealed class Carry : Dictionary<FcsRecord, string> { }
    static readonly ConditionalWeakTable<SaveGame, Carry> pending = new();
    // Rebuild creates new SavePlatoon wrappers but retains the original records.
    // Never match by handle alone: independent imports may reuse the same IDs.
    static readonly ConditionalWeakTable<FcsRecord, object> importedResidents = new();
    static bool GroundPlayers(SaveGame game, Func<float, float, float> groundAt)
    {
        static bool Resident(SavePlatoon p) => importedResidents.TryGetValue(p.Record, out _);
        if (!game.Platoons.Any(Resident)) return true;
        SquadReset.PlaceOnGround(game.Platoons.Where(p => !Resident(p)), groundAt);
        if (game.Clans is { Platoons.Count: > 0 } clans)
            SquadReset.PlaceOnGround(clans.Platoons, groundAt);
        return false;
    }
    static void InstallImport(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(SaveImport), "PlaceOnGround"),
            prefix: new HarmonyMethod(typeof(Plugin), nameof(GroundPlayers)));
        h.Patch(AccessTools.Method(typeof(SaveImport), "FilterUniques"),
            prefix: new HarmonyMethod(typeof(Plugin), nameof(KeepResidents)));
        h.Patch(AccessTools.Method(typeof(SaveImport), "FilterZones"),
            prefix: new HarmonyMethod(typeof(Plugin), nameof(IncludeHomes)),
            finalizer: new HarmonyMethod(typeof(Plugin), nameof(RestoreOwners)));
    }

    // KeepSquads already reset player positions. Include tenants before rebuilding unique NPC references.
    static void KeepResidents(SaveGame game, List<SavePlatoon> keep, ImportOptions options, PopulationData data)
    {
        pending.Remove(game);
        if (!options.HasFlag(ImportOptions.Buildings) || game.PlayerFaction is not { } player) return;
        var states = HeldSave.BuildingStates(game);
        var view = states;
        BeforeSites(game, data.Db, player.Id, data, ref view, game.BuildHandles());
        if (ReferenceEquals(view, states)) return;
        var carry = new Carry();
        var houses = new Dictionary<Hand, FcsRecord>();
        foreach (var (id, s) in states)
        {
            if (ReferenceEquals(view[id], s)) continue;
            carry[s] = s.Strings["owner faction ID"];
            if (!s.Bools.GetValueOrDefault("is inside building")) houses[Hand.Read(s, "handle")] = s;
        }
        foreach (var p in game.Platoons)
        {
            var r = p.Record;
            if (!p.IsLoaded || p.IsDead || p.Characters.Count == 0 || p.Handle.IsNull ||
                r.Strings.GetValueOrDefault("basetown") != "player_town_template" ||
                !houses.TryGetValue(Hand.Read(r, "homebuilding"), out var house) ||
                Hand.Read(r, "hometown") != Hand.Read(house, "town") || p.FactionId == player.Id || data.FactionIndex(p.FactionId) < 0) continue;
            var host = house.Strings["residents template"];
            var leader = Hand.Read(house, "residents");
            if (leader.C == p.Handle.C && leader.Cs == p.Handle.Cs ? host != p.SquadTemplate || p.FactionId != carry[house] :
                r.Strings.GetValueOrDefault("Lolu_PON_host") != host &&
                !(data.Db.Find(host)?.GetReferences("housemates").Any(x => x.TargetStringId == p.SquadTemplate) ?? false)) continue;
            if (keep.Contains(p)) continue;
            keep.Add(p);
            game.Quick.Records.Add(r);
            if (options.HasFlag(ImportOptions.ResetPositions)) importedResidents.GetOrCreateValue(r);
        }
        pending.Add(game, carry);
    }

    // Limit ownership substitution to the zone filter, including its exception path.
    static void IncludeHomes(SaveGame game, ref Carry? __state)
    {
        if (!pending.TryGetValue(game, out var carry)) return;
        pending.Remove(game);
        __state = carry;
        foreach (var s in carry.Keys) s.Strings["owner faction ID"] = game.PlayerFaction!.Id;
    }
    static void RestoreOwners(Carry? __state)
    {
        if (__state != null) foreach (var (s, owner) in __state) s.Strings["owner faction ID"] = owner;
    }
}
