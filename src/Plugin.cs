using Meitou.Simulation;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Simulation.Construction;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Data.Save;
using Meitou.Data.Fcs;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

[assembly: System.Reflection.AssemblyVersion("0.0.42.0")]
namespace PlayerOutpostNPCs.MeitouFork;

public sealed partial class Plugin : IMod
{
    internal static readonly ResidentOptions Options = new();
    public void Initialize(ModContext c)
    {
        Install(c.Harmony);
        var menu = new Menu(c);
        c.AddSettings(menu.Config);
        c.RegisterCommand("admit", new Wire(), (w, x) => w.Settings.Server == null && w.Players.Seats.Count == 1);
        c.AddUi(menu); c.AddFrame(menu.Frame);
        c.AddSystem("resident", ctx => new Local(ctx.Data, menu), SystemAnchor.End);
    }

    public static void Install(Harmony harmony)
    {
        var method = AccessTools.Method(typeof(BuildingSave), "ReadSitesAndTowns")
            ?? throw new MissingMethodException("BuildingSave.ReadSitesAndTowns");
        Residents.Install(harmony);
        InstallImport(harmony);
        harmony.Patch(method, prefix: new HarmonyMethod(typeof(Plugin), nameof(BeforeSites)));
    }

    // Only records verified against the save's player towns and building instances.
    // Do not stamp the source save or carry IDs over to another world.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FcsRecord, object> vacant = new();
    internal static bool Wiped(FcsRecord state) => vacant.TryGetValue(state, out _);

    // Both the navigation seed and the world reader pass through here.
    // Keep the original save and the caller's state index untouched.
    static void BeforeSites(SaveGame save, GameDatabase db, string playerFactionId, PopulationData? population,
        ref Dictionary<string, FcsRecord> states, SaveHandles handles)
    {
        if (population == null || string.IsNullOrEmpty(playerFactionId) || save.TownInstanceList == null) return;
        var ids = save.TownInstanceList.Instances
            .Where(i => !i.IsRemoved && i.Target == "player_town_template")
            .Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var towns = save.Towns.Where(t => !t.IsNest && t.FactionId == playerFactionId &&
            ids.Contains(t.Instance) && !t.Handle.IsNull).Select(t => t.Handle).ToHashSet();
        if (towns.Count == 0) return;
        Dictionary<string, FcsRecord>? view = null;
        var candidates = new Dictionary<Hand, FcsRecord>();
        var active = new HashSet<(Hand, string)>();
        var living = new HashSet<(int, int)>();
        var empty = new HashSet<FcsRecord>();
        foreach (var p in save.Platoons)
        {
            if (!p.IsDead)
            {
                living.Add((p.Handle.C, p.Handle.Cs));
                active.Add((Hand.Read(p.Record, "homebuilding"), p.SquadTemplate));
            }
            if (p.FactionId == playerFactionId || string.IsNullOrEmpty(p.FactionId) ||
                string.IsNullOrEmpty(p.SquadTemplate) || p.Record.Strings.GetValueOrDefault("basetown") != "player_town_template") continue;
            var town = Hand.Read(p.Record, "hometown");
            if (!towns.Contains(town)) continue;
            var home = Hand.Read(p.Record, "homebuilding");
            if (home.IsNull || handles.Building(home) is not { } s || Hand.Read(s, "handle") != home ||
                Hand.Read(s, "town") != town || s.Bools.GetValueOrDefault("is inside building") ||
                s.Bools.GetValueOrDefault("meitou town built") ||
                s.Strings.GetValueOrDefault("owner faction ID") != p.FactionId ||
                s.Strings.GetValueOrDefault("residents template") != p.SquadTemplate ||
                population.FactionIndex(p.FactionId) < 0) continue;
            var resident = Hand.Read(s, "residents");
            if (resident.IsNull || resident.C != p.Handle.C || resident.Cs != p.Handle.Cs) continue;
            if (!p.IsDead) candidates[home] = s;
        }
        foreach (var s in states.Values)
        {
            if (s.Strings.GetValueOrDefault("residents template") is not { Length: > 0 } template) continue;
            vacant.Remove(s);
            if (s.Bools.GetValueOrDefault("is inside building") || s.Bools.GetValueOrDefault("meitou town built") ||
               !towns.Contains(Hand.Read(s, "town")) ||
               s.Strings.GetValueOrDefault("owner faction ID") is not { Length: > 0 } owner ||
               owner == playerFactionId || population.FactionIndex(owner) < 0) continue;
            var handle = Hand.Read(s, "handle");
            if (handle.IsNull || !ReferenceEquals(handles.Building(handle), s) || candidates.ContainsKey(handle)) continue;
            var resident = Hand.Read(s, "residents");
            // A broken link to a live squad must not turn it into an empty lease.
            if (!resident.IsNull && living.Contains((resident.C, resident.Cs))) continue;
            if (s.Ints.GetValueOrDefault(Residents.VacatedKey) != 1 &&
               (active.Contains((handle, template)) || !Meitou.Simulation.Factions.SquadFactory.IsTemplate(db.Find(template)))) continue;
            empty.Add(s);
            candidates[handle] = s;
        }
        if (candidates.Count == 0) return;

        // A clone cannot be looked up by the original record's reference identity
        // in ParentIds. Pin the parent's real instance ID on the child copy.
        var children = new Dictionary<Hand, (Hand home, string parent)>();
        foreach (var zone in save.Zones.Values)
        {
            if (zone.BuildingList is not { } list) continue;
            foreach (var i in list.Instances)
            {
                if (i.IsRemoved) continue;
                string key = BuildingKey.Of(zone.Coordinate, i.Id);
                if (!states.TryGetValue(key, out var s) || !s.Strings.ContainsKey("residents template")) continue;
                var home = Hand.Read(s, "handle");
                if (!candidates.TryGetValue(home, out var expected) || !ReferenceEquals(s, expected) ||
                    !BuildingRegistry.TryParseId(i.Id, out _, out _) || db.Find(i.Target)?.Type != FcsRecordType.Building) continue;
                var origin = WorldLayout.ZoneOf(i.Position.X, i.Position.Z);
                if (origin != zone.Coordinate && save.Zones.TryGetValue(origin, out var other) &&
                    other.BuildingList?.Instances.Any(x => x.Id == i.Id && !x.IsRemoved) == true) continue;
                view ??= new(states, states.Comparer);
                view[key] = ForRead(s, playerFactionId);
                if (empty.Contains(s)) vacant.GetOrCreateValue(s);
                foreach (string field in s.Ints.Keys)
                {
                    if (!field.StartsWith("internalbuildings-", StringComparison.Ordinal) ||
                        !field.EndsWith("TYPE", StringComparison.Ordinal)) continue;
                    var child = Hand.Read(s, field[..^4]);
                    if (!child.IsNull && child != home && handles.Building(child) is { } item &&
                        Hand.Read(item, "handle") == child && Hand.Read(item, "isInsideBuilding") == home)
                        children[child] = (home, i.Id);
                }
            }
        }
        if (view == null) return;
        int restored = 0;
        foreach (var (key, s) in states)
        {
            if (!s.Bools.GetValueOrDefault("is inside building") || s.Bools.GetValueOrDefault("meitou town built")) continue;
            var child = Hand.Read(s, "handle");
            if (!children.TryGetValue(child, out var link) || !ReferenceEquals(handles.Building(child), s) ||
                Hand.Read(s, "isInsideBuilding") != link.home) continue;
            string owner = s.Strings.GetValueOrDefault("owner faction ID", "");
            if (owner.Length == 0 || population.FactionIndex(owner) < 0) continue;
            var copy = ForRead(s, playerFactionId);
            copy.Strings[BuildingSave.MeitouParent] = link.parent;
            view[key] = copy;
            restored++;
        }
        states = view;
        if (Options.DebugLog) Console.WriteLine($"[PON] matched interiors={restored}");
    }

    static FcsRecord ForRead(FcsRecord original, string player)
    {
        var copy = original.Clone();
        copy.Strings["meitou site owner"] = original.Strings["owner faction ID"];
        copy.Strings["owner faction ID"] = player;
        return copy;
    }
}
