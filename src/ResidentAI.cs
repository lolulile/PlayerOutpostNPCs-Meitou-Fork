using HarmonyLib;
using Meitou.Modding;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;
using Meitou.Simulation.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Factions;

namespace PlayerOutpostNPCs.MeitouFork;

public sealed class ResidentOptions
{
    [Setting("入居・退去ボタンを表示 / Show resident buttons")]
    public bool ShowButtons { get; set; } = true;
    [Setting("「入居者AI」を表示 / Show resident AI button")]
    public bool ShowResidentAi { get; set; }
    [Setting("デバッグログを出力 / Debug logging")]
    public bool DebugLog { get => Volatile.Read(ref debug); set => Volatile.Write(ref debug, value); }
    bool debug;
}
internal static partial class Residents
{
    internal static Page Edit(World w, PopulationData d, Request x)
    {
        Page fail = new(x.House, "", [], [], 6);
        if (Tenant(w, x.House) is not { } t || w.Buildings.Find(x.House) is not { } site ||
           d.Db.Find(t.Item2) is not { } record || d.FactionId(site.Owner) != t.Item1) return fail;
        var s = w.Squads.All.FirstOrDefault(a => live.TryGetValue(a, out var h) && !h.Mate && h.Id == x.House && a.HomeBuilding?.Key == x.House && a.Faction == site.Owner);
        if (s == null || w.SystemOf<AiSystem>() is not { } brain) return fail;
        var template = SquadTemplate.From(record);
        var defaults = d.Ai.Packages(template, t.Item1, true);
        if (x.Layout == "@ai")
        {
            var choices = Packages(d);
            bool ja = Meitou.Localisation.Loc.Language.Code.StartsWith("ja");
            var goals = choices.ToDictionary(a => a.Id, a => GoalLines(d.Db, record, a.Id, ja));
            goals[""] = GoalLines(d.Db, record, "", ja);
            return new(x.House, s.Ai?.Current?.Name ?? s.Ai?.Packages.FirstOrDefault().Package?.Name ?? template.Name, [], [], 0, t.Item1, t.Item2) { Editing = true, Packages = choices, Details = goals };
        }
        if ((x.Faction, x.Template) != t || x.Package != "" && d.Ai.Package(x.Package) == null) return fail;
        if (x.Package != "") setPackages(brain, w, new SetSquadPackages(s.Id, [new SquadPackage(0, x.Package)]) { Tick = w.Tick });
        else if (defaults.Count > 0)
        {
            setPackages(brain, w, new SetSquadPackages(s.Id, defaults.Select(p => new SquadPackage(p.Slot, p.Package.Id)).ToArray()) { Tick = w.Tick });
            if (s.Ai == null) return fail;
            foreach (var field in new[] { "Replacement", "Replacements" }) AccessTools.Property(typeof(Blackboard), field).SetValue(s.Ai, null);
        }
        else AccessTools.Method(typeof(AiSystem), "Attach", [typeof(World), typeof(Squad)]).Invoke(brain, [w, s]);
        Board(s);
        if (leases.TryGetValue(w, out var regAI) && regAI.Watches.TryGetValue(x.House, out var watch)) watch.Package = x.Package;
        if (s.PlatoonId >= 0 && w.Platoons.Find(s.PlatoonId) is { } p)
        {
            var (fallback, job) = PlatoonJobs.For(d.Ai, template, t.Item1, true, x.Package);
            p.Package = x.Package == "" ? fallback?.Id : x.Package; p.Job = job;
        }
        return new(x.House, "", [], [], 8);
    }
}
