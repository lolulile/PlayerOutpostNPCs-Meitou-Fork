using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;
using System.Collections;
using System.Runtime.CompilerServices;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    const string Link = "Lolu_PON_item_";
    const string Timer = "meitou slot due ";
    static readonly ConditionalWeakTable<World, Dictionary<string, TownBuilding>> layoutsByWorld = new();
    static readonly ConditionalWeakTable<object, TownBuilding> slotHomes = new();
    static readonly Type slotType = AccessTools.Inner(typeof(ItemSlots), "Slot");
    static readonly System.Reflection.FieldInfo groundId = AccessTools.Field(slotType, "Item"),
        due = AccessTools.Field(slotType, "DueAt"), slotId = AccessTools.Field(slotType, "Id"),
        slotOwner = AccessTools.Field(slotType, "Owner");
    static readonly System.Reflection.MethodInfo fill = AccessTools.Method(typeof(ItemSlots), "Fill");
    delegate bool AddItems(ItemSlots slots, World w, PopulationData data, int site, TownBuilding home, int owner, IReadOnlyList<GroundItem> items);
    static readonly AddItems addSlots = BindSlots();
    static AddItems BindSlots()
    {
        var method = AccessTools.Method(typeof(ItemSlots), "AddSlots");
        if (method.ReturnType == typeof(bool)) return method.CreateDelegate<AddItems>();
        var legacy = method.CreateDelegate<Action<ItemSlots, World, PopulationData, int, TownBuilding, int, IReadOnlyList<GroundItem>>>();
        return (slots, w, data, site, home, owner, items) =>
        {
            legacy(slots, w, data, site, home, owner, items);
            return false;
        };
    }
    static readonly Action<InteriorSave, SaveGame, World, GameDatabase, TownBuilding, FcsRecord, ulong> furnish =
        Method<Action<InteriorSave, SaveGame, World, GameDatabase, TownBuilding, FcsRecord, ulong>>(typeof(InteriorSave), "Furnish");

    static void InstallItems(Harmony h) => h.Patch(fill,
        prefix: new HarmonyMethod(typeof(Residents), nameof(BeforeFill)),
        postfix: new HarmonyMethod(typeof(Residents), nameof(AfterFill)));
    static void BeforeFill(World world, object s, out int __state)
        => __state = slotHomes.TryGetValue(s, out _) ? world.GroundItems.Count : -1;

    // Meitou normally detaches blueprint rolls immediately. Keep our placement
    // bound until taken, including when residents have not yet streamed in.
    static void AfterFill(World world, object s, int __state)
    {
        if (__state < 0 || world.GroundItems.Count != __state + 1) return;
        var g = world.GroundItems.All[__state];
        var id = (string)slotId.GetValue(s)!;
        if (g.Slot != id && (g.Slot != null || g.Item.Type != FcsRecordType.Blueprint)) return;
        int owner = (int)slotOwner.GetValue(s)!;
        if (g.Slot != id || g.OwnedBy != owner) world.GroundItems.Claim(g.Id, id, owner);
        groundId.SetValue(s, g.Id);
    }

    static void RegisterItems(World w, PopulationData d, BuildSite b, Home h, SaveGame? save)
    {
        if (h.Mate || h.Layout.Length == 0 || d.Db.Find(b.Record) is not { } shell ||
           d.Layouts is not { } layouts || layouts.Find(shell, h.Layout, false) is not { } plan) return;
        var houses = layoutsByWorld.GetOrCreateValue(w);
        if (houses.ContainsKey(b.Id)) return;
        var slots = layouts.ItemGroups(plan).Select((g, i) =>
        {
            var (at, rot) = BuildingLayouts.Place(b.Position, b.Rotation, g);
            return new TownItemSlot($"{b.Id}/item{i}", g.Building.StringId, at, rot, g.Floor);
        }).ToArray();
        if (slots.Length == 0) return;
        var home = built(b) with { ItemSlots = slots, InteriorLayout = h.Layout, ResidentsTemplate = h.Template, OwnerFactionId = h.Faction };
        var state = save?.Zones.GetValueOrDefault(b.Zone)?.File.Records.FirstOrDefault(r => r.StringId == b.Id + "-S23");
        // Only legacy serialised interiors use the game's proximity matching.
        // New leases never adopt the player's loose items, even at identical coordinates.
        bool legacy = state != null && !state.Ints.ContainsKey(Link + "version") &&
            save!.Zones[b.Zone].File.Records.Any(r => r.RecordType == FcsRecordType.ItemPlacementGroup &&
                Hand.Read(r, "isInsideBuilding") == Hand.Read(state, "handle"));
        var all = (IList)AccessTools.Field(typeof(ItemSlots), "_all").GetValue(w.ItemSlots)!;
        int first = all.Count;
        // Since 0.63, true means a saved item was laid, not that slots were registered.
        if (addSlots(w.ItemSlots, w, d, -1, home, b.Owner, legacy ? w.GroundItems.All : []) && w.Saved is { } saved)
            AccessTools.Method(typeof(SavedPopulation), "ResolveOwners").Invoke(saved, [w]);
        houses.Add(b.Id, home);
        var loaded = state == null || legacy ? null : w.GroundItems.All.Where(g => g.Slot == null && g.Item.Saved != null)
            .ToLookup(g => g.Item.Saved!.StringId);
        for (int i = first; i < all.Count; i++)
        {
            var s = all[i]!;
            var id = (string)slotId.GetValue(s)!;
            var suffix = id[(b.Id.Length + 1)..];
            slotHomes.Add(s, home);
            slotOwner.SetValue(s, b.Owner);
            if (state == null)
            {
                due.SetValue(s, 0d);
                fill.Invoke(w.ItemSlots, [w, d, s]);
            }
            else if (state.Floats.TryGetValue(Timer + suffix, out var hour))
            {
                var def = d.Db.Find((string)AccessTools.Field(slotType, "GroupId").GetValue(s)!)!;
                var max = Math.Max(def.GetInt("min respawn time"), def.GetInt("max respawn time"));
                due.SetValue(s, Math.Min(hour, w.GameHours + Math.Max(0, max)));
            }
            else if (loaded != null && state.Strings.TryGetValue(Link + suffix, out var key) &&
                    loaded[key].FirstOrDefault(g => w.GroundItems.Find(g.Id)?.Slot == null) is { } g)
            {
                w.GroundItems.Claim(g.Id, id, b.Owner);
                groundId.SetValue(s, g.Id);
            }
        }
    }
    static void RemoveItems(World w, string id)
    {
        if (!layoutsByWorld.TryGetValue(w, out var houses) || !houses.Remove(id, out var home)) return;
        // A pick-up removes the ground entry, a re-drop gets a new id.
        foreach (var g in w.GroundItems.All.Where(g => ItemSlots.BuildingOf(g.Slot) == id).ToArray())
            w.GroundItems.Take(g.Id);
        AccessTools.Method(typeof(ItemSlots), "RemoveBuilding").Invoke(w.ItemSlots, [home]);
    }
    static void ClearGroups(SaveZone z, FcsRecord state)
    {
        foreach (var k in state.Strings.Keys.Where(k => k.StartsWith(Link, StringComparison.Ordinal)).ToArray()) state.Strings.Remove(k);
        state.Ints.Remove(Link + "version");
        foreach (var k in state.Floats.Keys.Where(k => k.StartsWith(Timer, StringComparison.Ordinal)).ToArray()) state.Floats.Remove(k);
        var hand = Hand.Read(state, "handle");
        if (hand.IsNull) return;
        var ids = z.File.Records.Where(r => r.RecordType == FcsRecordType.ItemPlacementGroup &&
            Hand.Read(r, "isInsideBuilding") == hand).Select(r => r.StringId).ToHashSet();
        if (ids.Count == 0) return;
        z.BuildingList?.Instances.RemoveAll(i => i.States.Any(ids.Contains));
        z.File.Records.RemoveAll(r => ids.Contains(r.StringId));
    }
    static void SaveItems(World w, PopulationData d, SaveGame game)
    {
        if (!layoutsByWorld.TryGetValue(w, out var houses) || houses.Count == 0) return;
        Dictionary<string, FcsRecord> states = new();
        foreach (var (id, home) in houses)
        {
            if (!game.Zones.TryGetValue(home.Zone, out var z) || z.BuildingList == null ||
               z.File.Records.FirstOrDefault(r => r.StringId == id + "-S23") is not { } state) continue;
            ClearGroups(z, state);
            state.Ints[Link + "version"] = 1;
            states[id] = state;
        }
        w.ItemSlots.WriteDue(w, states);
        // GroundItemSave writes live items in zone order after any unknown records.
        // Untouched zones retain source IDs. A newly placed item forces a rewrite.
        Dictionary<ZoneCoordinate, int> counts = new();
        for (int i = w.GroundItems.All.Count - 1; i >= 0; i--)
        {
            var g = w.GroundItems.All[i];
            var zone = WorldLayout.ZoneOf(g.Position.X, g.Position.Z);
            int n = counts[zone] = counts.GetValueOrDefault(zone) + 1;
            if (g.Slot is not { } sid || ItemSlots.BuildingOf(sid) is not { } id || !states.TryGetValue(id, out var state) ||
               game.Zones.GetValueOrDefault(zone)?.ItemList?.Instances is not { } entries || n > entries.Count) continue;
            state.Strings[Link + sid[(id.Length + 1)..]] = g.Item.Saved?.StringId ?? entries[^n].Target;
        }
        foreach (var (id, state) in states) furnish(w.Interiors, game, w, d.Db, houses[id], state, w.Seed);
    }
}
