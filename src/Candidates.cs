using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;
namespace PlayerOutpostNPCs.MeitouFork;

[Flags] internal enum Show { Allied = 1, Neutral = 2, Hostile = 4, Unlisted = 8, Default = Allied | Neutral }
internal record Offer(string Id, string Name, Show Relation, bool Unlisted, SquadTemplate[] Local, SquadTemplate[] Shared)
{
    internal IReadOnlyDictionary<string, int>? Placements { get; init; }
    internal string PresetLabel(SquadTemplate squad, string preset)
    {
        if (preset.Length == 0) return "";
        bool standard = preset == squad.LayoutInterior;
        int count = standard ? (Placements?.GetValueOrDefault(squad.Id) ?? 0) : 0;
        string suffix = $" ({count})" + (standard ? "  ★" : "");
        // Keep the count visible under the menu's 45-character limit.
        int limit = 45 - suffix.Length;
        if (preset.Length > limit)
        {
            int end = limit - 1;
            if (char.IsHighSurrogate(preset[end - 1])) end--;
            preset = preset[..end] + "…";
        }
        return preset + suffix;
    }
    internal bool Visible(Show mask) => (mask & Relation) != 0 && (!Unlisted || mask.HasFlag(Show.Unlisted));
    internal IEnumerable<SquadTemplate> Squads => Local.Concat(Shared);
}
internal static partial class Residents
{
    internal static int Designation(SquadTemplate t) => t.BuildingDesignation > 0 ? t.BuildingDesignation : t.Vendors.Count > 0 ? 1 : 0;
    internal static bool Allowed(SquadTemplate t) => !t.IsUnique && Designation(t) < 12 &&
        (t.Leader != null || RandomSlot(t) || Slots(t).Any(x => x.Group < 5 && x.High > 0));

    internal static Offer[] Candidates(PopulationData d, SquadTemplate[] ts)
    {
        var places = new Dictionary<string, Dictionary<string, int>>();
        void Include(string id, GameRecord rec, string field)
        {
            if (!places.TryGetValue(id, out var set)) places[id] = set = [];
            foreach (var link in rec.GetReferences(field)) set[link.TargetStringId] = set.GetValueOrDefault(link.TargetStringId) + 1;
        }
        foreach (var town in d.Db.OfType(FcsRecordType.Town))
        {
            var fac = town.GetReferences("faction");
            if (fac.Count == 0) continue;
            foreach (var field in new[] { "residents", "bar squads", "default resident" }) Include(fac[0].TargetStringId, town, field);
        }
        var shared = ts.Where(t => string.IsNullOrEmpty(t.Faction)).ToArray();
        var result = new List<Offer>();
        foreach (var f in d.Factions)
        {
            int index = d.FactionIndex(f.Id);
            if (index < 0 || index == d.PlayerFaction) continue;
            if (d.Db.Find(f.Id) is { } rec) Include(f.Id, rec, "default resident");
            var placed = places.GetValueOrDefault(f.Id);
            var normal = ts.Where(t => (t.Faction == f.Id && Designation(t) > 0) ||
                (placed?.ContainsKey(t.Id) == true && (string.IsNullOrEmpty(t.Faction) ||
                (d.FactionIndex(t.Faction) >= 0 && d.FactionIndex(t.Faction) != d.PlayerFaction)))).ToArray();
            bool wide = normal.Length == 0;
            var own = wide ? ts.Where(t => t.Faction == f.Id).ToArray() : normal;
            if (own.Length == 0 && shared.Length == 0) continue;
            var relation = d.Relations.IsHostile(index, d.PlayerFaction) ? Show.Hostile :
                d.Relations.IsAlly(index, d.PlayerFaction) ? Show.Allied : Show.Neutral;
            result.Add(new(f.Id, string.IsNullOrWhiteSpace(f.Name) ? f.Id : f.Name, relation,
                wide || f.NotReal || f.Id == "GENERATION_TEMPLATE_FACTION", own, wide ? shared : [])
            { Placements = placed });
        }
        return result.OrderBy(x => x.Name).ThenBy(x => x.Id).ToArray();
    }
    internal static SquadTemplate[] Templates(PopulationData d) => d.Db.OfType(FcsRecordType.SquadTemplate).Select(SquadTemplate.From).Where(Allowed).ToArray();

    // FCS definitions are shared for one population database only. Never store a world or a selection.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PopulationData, Page> catalogs = new();
    internal static Page Catalog(PopulationData data) => catalogs.GetValue(data, static d =>
    {
        var ts = Templates(d);
        return new Page("", "", Candidates(d, ts), [])
        {
            Regenerating = ts.Where(t => d.Db.Find(t.Id)?.GetBool("regenerates") == true).Select(t => t.Id).ToHashSet(),
            Leaders = ts.Where(t => t.Leader != null).ToDictionary(t => t.Id, t => Page.LeaderNames(d.Db, t.Id)),
            Packages = Packages(d),
            Names = ts.SelectMany(t => Slots(t)).Select(z => z.Id).Where(id => id != "").Distinct()
                .ToDictionary(id => id, id => d.Db.Find(id)?.Name ?? id)
        };
    });
    internal static Offer[] CurrentRows(PopulationData d, Offer[] rows)
    {
        Offer[]? changed = null;
        for (int i = 0; i < rows.Length; i++)
        {
            var item = rows[i];
            int index = d.FactionIndex(item.Id);
            var relation = d.Relations.IsHostile(index, d.PlayerFaction) ? Show.Hostile :
                d.Relations.IsAlly(index, d.PlayerFaction) ? Show.Allied : Show.Neutral;
            if (relation == item.Relation) continue;
            changed ??= (Offer[])rows.Clone();
            changed[i] = item with { Relation = relation };
        }
        return changed ?? rows;
    }
}
