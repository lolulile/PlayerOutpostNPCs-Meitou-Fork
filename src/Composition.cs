using Meitou.Data.Gameplay;
using Meitou.Data.Fcs;
using Meitou.Simulation.Population;
using Meitou.Simulation.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
namespace PlayerOutpostNPCs.MeitouFork;

internal record PackageOption(string Id, string Name, bool Listed);
internal record MemberSlot(int Group, string Id, int Low, int High);
internal static partial class Residents
{
    static readonly Action<AiSystem, World, SetSquadPackages> setPackages =
        Method<Action<AiSystem, World, SetSquadPackages>>(typeof(AiSystem), "TakePackages");
    internal static PackageOption[] Packages(PopulationData d)
    {
        var used = d.Db.OfType(FcsRecordType.SquadTemplate).SelectMany(r => r.GetReferences("AI packages")).Select(x => x.TargetStringId).ToHashSet();
        return d.Db.OfType(FcsRecordType.AiPackage).Select(r =>
        {
            string n = r.Name.ToLowerInvariant();
            bool show = used.Contains(r.StringId) && n.Length >= 3 && !n.StartsWith('_') && !n.StartsWith("ai_package") &&
                n.Any(c => "aeiouy".Contains(c)) && !n.StartsWith("addon") && !n.StartsWith("base-") && !n.Replace(" ", "").EndsWith("-base");
            return new PackageOption(r.StringId, n.Length == 0 ? r.StringId : r.Name, show);
        }).OrderBy(x => x.Name, StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering)).ToArray();
    }
    static bool RandomSlot(SquadTemplate t) => t.NumRandomChars > 0 || t.NumRandomCharsMax > 0;
    internal static MemberSlot[] Slots(SquadTemplate t)
    {
        List<MemberSlot> slots = [];
        if (RandomSlot(t)) slots.Add(new(0, "", t.NumRandomChars, Math.Max(t.NumRandomChars, t.NumRandomCharsMax)));
        int g = 0;
        foreach (var group in new[] { t.Squad, t.Squad2, t.Animals, t.Animals2 })
        {
            g++;
            foreach (var x in group) slots.Add(new(g, x.Id, x.V0, x.V1 > 0 && x.V1 != 100 ? Math.Max(x.V0, x.V1) : x.V0));
        }
        foreach (var mate in t.Housemates)
        {
            var (low, high) = SquadFactory.HousemateRange(mate);
            slots.Add(new(5, mate.Id, low, high));
        }
        return slots.ToArray();
    }
    // A housemate is a separate squad. Auto counts if the template can produce a member.
    internal static bool CanSpawn(SquadTemplate t, MemberSlot[] slots, int[] counts)
    {
        if (t.Leader != null) return true;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].Group != 5 && (counts[i] < 0 ? slots[i].High : counts[i]) > 0) return true;
        return false;
    }
    // Copy just the reference lists. Never edit the database shared between residents.
    internal static SquadTemplate? Configure(SquadTemplate t, string counts)
    {
        if (counts == "") return t.Leader != null || Slots(t).Any(x => x.Group != 5 && x.High > 0) ? t : null;
        var slots = Slots(t);
        var parts = counts.Split(',');
        if (parts.Length != slots.Length) return null;
        int[] values = new int[parts.Length];
        for (int j = 0; j < values.Length; j++)
            if (!int.TryParse(parts[j], out values[j]) || values[j] < -1 || values[j] > slots[j].High) return null;
        if (!CanSpawn(t, slots, values)) return null;
        if (values.All(x => x == -1)) return t;
        int i = 0;
        int picks = RandomSlot(t) ? values[i++] : -1;
        RecordLink[] Apply(IReadOnlyList<RecordLink> group) => group.Select(x =>
        {
            int n = values[i++];
            return n < 0 ? x : x with { V0 = n, V1 = 0 };
        }).ToArray();
        return t with
        {
            DontMultiply = t.DontMultiply || values.Take(values.Length - t.Housemates.Count).Any(x => x >= 0),
            NumRandomChars = picks < 0 ? t.NumRandomChars : picks,
            NumRandomCharsMax = picks < 0 ? t.NumRandomCharsMax : picks,
            Squad = Apply(t.Squad),
            Squad2 = Apply(t.Squad2),
            Animals = Apply(t.Animals),
            Animals2 = Apply(t.Animals2),
            Housemates = Apply(t.Housemates)
        };
    }
}
