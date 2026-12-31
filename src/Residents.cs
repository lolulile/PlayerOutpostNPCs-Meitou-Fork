using System.Numerics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // Local to the saved platoon: IDs and handles can repeat across saves.
    sealed record Home(string Id, int Town, string Faction, Hand Resident, string Template, string Layout, bool Mate = false, string? MemberFaction = null, int GroupKey = 0, int MasterKey = 0)
    {
        public string SquadOwner => MemberFaction ?? Faction;
    }
    static readonly ConditionalWeakTable<SavedPlatoon, Home> homes = new();
    static readonly ConditionalWeakTable<Squad, Home> live = new();

    static T Method<T>(Type type, string name) where T : Delegate =>
        AccessTools.Method(type, name).CreateDelegate<T>();
    static readonly Func<SavePlatoon, ulong> key = Method<Func<SavePlatoon, ulong>>(typeof(SaveLoader), "KeyOf");
    static readonly Action<Platoon, SavePlatoon> read = Method<Action<Platoon, SavePlatoon>>(typeof(SaveLoader), "ReadSavedState");
    static readonly Action<World, SavePlatoon, SavedPopulation, Platoon, SavedPlatoon> add =
        Method<Action<World, SavePlatoon, SavedPopulation, Platoon, SavedPlatoon>>(typeof(SaveLoader), "AddPlatoon");
    static readonly Func<BuildSite, TownBuilding> built = Method<Func<BuildSite, TownBuilding>>(typeof(SquadAutonomy), "BuiltHome");

    internal static void Install(Harmony h)
    {
        InstallItems(h);
        h.Patch(AccessTools.Method(typeof(PopulationSystem), "DeclareDead"), postfix: new HarmonyMethod(typeof(Residents), nameof(Declared)));
        InstallFirstStock(h);
        h.Patch(AccessTools.Method(typeof(Meitou.Simulation.Locks.FixtureRegistry), "OfBuilding"), postfix: new HarmonyMethod(typeof(Residents), nameof(Cages)));
        h.Patch(AccessTools.Method(AccessTools.Inner(typeof(SaveCapture), "WildPlatoonWriter"), "Write"), postfix: new HarmonyMethod(typeof(Residents), nameof(Captured)));
        h.Patch(AccessTools.Method(typeof(SaveCapture), "BeginState"), postfix: new HarmonyMethod(typeof(Residents), nameof(Persist)));
        h.Patch(AccessTools.Method(typeof(SaveLoader), "Load"), postfix: new HarmonyMethod(typeof(Residents), nameof(LoadStorage)));
        h.Patch(AccessTools.Method(typeof(FurnitureInventorySave), "Write"), postfix: new HarmonyMethod(typeof(Residents), nameof(WriteStorage)));
        var characters = typeof(SaveLoader).Assembly.GetType("Meitou.Simulation.Saving.SavedCharacters", true)!;
        h.Patch(AccessTools.Method(characters, "Restore"), postfix: new HarmonyMethod(typeof(Residents), nameof(RestoreMaster)));
        h.Patch(AccessTools.Method(characters, "NewSquad"), postfix: new HarmonyMethod(typeof(Residents), nameof(Assign)));
        h.Patch(AccessTools.Method(typeof(AiSystem), "Attach", new[] { typeof(World), typeof(Squad) }),
            postfix: new HarmonyMethod(typeof(Residents), nameof(Board)));
        h.Patch(AccessTools.Method(typeof(PopulationSystem), "MoveOutOfPlayerWalls"),
            prefix: new HarmonyMethod(typeof(Residents), nameof(AllowEviction)));
        h.Patch(AccessTools.Method(typeof(PopulationSystem), "BindWildPlatoons"),
            postfix: new HarmonyMethod(typeof(Residents), nameof(NoWildQuota)));
        h.Patch(AccessTools.Method(typeof(SaveLoader), "LoadNpcPlatoon"),
            prefix: new HarmonyMethod(typeof(Residents), nameof(Load)));
    }

    static bool Load(World world, SavePlatoon platoon, PopulationData data, LoadedSave loaded,
        SavedPopulation context, Hand? campaignHome)
    {
        var r = platoon.Record;
        if (campaignHome != null || !platoon.IsLoaded || platoon.IsDead || platoon.Characters.Count == 0 ||
            r.Strings.GetValueOrDefault("basetown") != "player_town_template" || platoon.Handle.IsNull ||
            !SquadFactory.IsTemplate(data.Db.Find(platoon.SquadTemplate))) return true;
        var hand = Hand.Read(r, "homebuilding");
        var town = Hand.Read(r, "hometown");
        if (hand.IsNull || town.IsNull || context.Handles.Building(hand) is not { } state ||
            Hand.Read(state, "handle") != hand || Hand.Read(state, "town") != town ||
            !state.StringId.EndsWith("-S23", StringComparison.Ordinal) ||

            state.Strings.GetValueOrDefault("owner faction ID") is not { Length: > 0 } owner ||
            data.FactionIndex(owner) < 0 || data.FactionIndex(owner) == context.PlayerFaction) return true;
        var resident = Hand.Read(state, "residents");
        var faction = data.FactionIndex(platoon.FactionId);
        bool mate = Plugin.Wiped(state) || resident.C != platoon.Handle.C || resident.Cs != platoon.Handle.Cs;
        var primary = state.Strings.GetValueOrDefault("residents template", "");
        if (primary.Length == 0) return true;
        if (mate)
        {
            if (r.Strings.GetValueOrDefault("Lolu_PON_host") != primary &&
                !(data.Db.Find(primary)?.GetReferences("housemates").Any(x => x.TargetStringId == platoon.SquadTemplate) ?? false)) return true;
        }
        else if (owner != platoon.FactionId || primary != platoon.SquadTemplate) return true;
        if ((resident.IsNull && (!Plugin.Wiped(state) || primary.Length == 0)) ||
            faction < 0 || faction == context.PlayerFaction || world.Buildings.Find(state.StringId[..^4]) is not { } house ||
            house.Owner != data.FactionIndex(owner) || house.Parent != null || house.Town <= 0 ||
            world.Buildings.FindTown(house.Town) is not { } outpost || outpost.Owner != context.PlayerFaction ||
            outpost.SaveHandle != town) return true;
        if (context.PlatoonIds.ContainsKey((platoon.Handle.C, platoon.Handle.Cs))) return false;

        // Outposts have no static town index. Use the engine's position-based
        // activation path without allocating a synthetic town or rolling a squad.
        var at = new Vector2(platoon.Position.X, platoon.Position.Z);
        var sp = new SavedPlatoon { Source = platoon, Anchor = at, Pinned = false, Wild = WildKind.Sector };
        foreach (var c in platoon.Characters) sp.Members.Add(new SavedMember { Source = c });
        var package = r.Strings.GetValueOrDefault("currentPackage", "");
        var (fallback, job) = PlatoonJobs.For(data.Ai, SquadTemplate.From(data.Db.Find(platoon.SquadTemplate)!),
            platoon.FactionId, true, package);
        var p = new Platoon
        {
            Id = world.Platoons.NextId(),
            Origin = -1,
            TemplateId = platoon.SquadTemplate,
            Faction = faction,
            Key = key(platoon),
            Size = sp.Members.Count,
            Position = at,
            State = PlatoonState.Unloaded,
            Package = package.Length > 0 ? package : fallback?.Id,
            Job = job,
            Saved = sp
        };
        read(p, platoon);
        p.Persistent = true;
        var lease = new Home(house.Id, house.Town, owner, resident, mate ? platoon.SquadTemplate : state.Strings.GetValueOrDefault("squad template", primary),
            state.Strings.GetValueOrDefault(LayoutKey, ""), mate, platoon.FactionId, r.Ints.GetValueOrDefault("Lolu_PON_group"), r.Ints.GetValueOrDefault("Lolu_PON_master"));
        homes.Add(sp, lease);
        if (!mate) SetupHouse(world, house, SquadTemplate.From(data.Db.Find(platoon.SquadTemplate)!), lease.Layout);
        if (!mate) leases.GetOrCreateValue(world).Register(lease);
        add(world, platoon, context, p, sp);
        loaded.TownBoundPlatoons++;
        return false;
    }

    static void NoWildQuota(SavedPopulation saved)
    {
        foreach (var p in saved.Platoons) if (homes.TryGetValue(p, out _)) p.WildSite = -1;
    }

    static void Assign(World world, SavedPlatoon sp, Squad __result)
    {
        if (!homes.TryGetValue(sp, out var h) || world.Buildings.Find(h.Id) is not { } site ||
            world.SystemOf<PopulationSystem>()?.Data is not { } db ||
            site.Owner != db.FactionIndex(h.Faction) || __result.Faction != db.FactionIndex(h.SquadOwner) || site.Town != h.Town) return;
        __result.HomeBuilding = Residence(world, site, h, sp.Source.SquadTemplate);
        __result.HomeCentre = new(site.Position.X, site.Position.Z);
        __result.HomeFilled = true;
        live.Add(__result, h);
        WatchMain(world, db, h, __result, sp.Source.Record.Strings.GetValueOrDefault("currentPackage", ""));
    }
    static bool AllowEviction(Squad squad) => !live.TryGetValue(squad, out _);
    static void Board(Squad squad)
    {
        if (live.TryGetValue(squad, out var h) && squad.Ai is { } ai && squad.HomeBuilding?.Key == h.Id)
        {
            ai.Outpost = h.Town;
            // Spawn may have attached AI before the home was assigned.
            if (squad.HomeBuilding.IsGate) ai.GateHome = ai.OwnHome = squad.HomeBuilding;
        }
    }
}
