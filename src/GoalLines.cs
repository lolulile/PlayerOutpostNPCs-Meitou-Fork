using Meitou.Data;
using Meitou.Data.Fcs;
namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // Read the original goal links. Simulation goals lose attribution and merge duplicates.
    internal static string[] GoalLines(GameDatabase db, GameRecord squad, string selected, bool ja)
    {
        string Name(GameRecord r) => string.IsNullOrWhiteSpace(r.Name) ? r.StringId : r.Name;
        var blocks = new List<(GameRecord Record, string? Child)>();
        void AddRoot(GameRecord root)
        {
            var seen = new HashSet<string>();
            void Visit(GameRecord r, string? child)
            {
                if (!seen.Add(r.StringId)) return;
                blocks.Add((r, child));
                foreach (var link in r.GetReferences("inherits from"))
                    if (db.Find(link.TargetStringId) is { Type: FcsRecordType.AiPackage } parent)
                        Visit(parent, Name(r));
            }
            Visit(root, null);
        }
        if (selected == "")
        {
            if (squad.GetReferences("Leader AI Goals").Count > 0 || squad.GetReferences("AI Goals").Count > 0)
                AddRoot(squad);
            foreach (var link in squad.GetReferences("AI packages"))
                if (db.Find(link.TargetStringId) is { Type: FcsRecordType.AiPackage } p) AddRoot(p);
        }
        else if (db.Find(selected) is { Type: FcsRecordType.AiPackage } picked) AddRoot(picked);

        var lines = new List<string>();
        foreach (var (role, label) in new[] { ("Leader", "隊長"), ("Squad", "部隊"), ("Squad2", "第2部隊"), ("Slave", "奴隷") })
        {
            bool heading = false;
            foreach (var (r, child) in blocks)
            {
                var specific = r.GetReferences(role + " AI Goals");
                var common = r.GetReferences("AI Goals");
                if (specific.Count == 0 && (role == "Slave" || common.Count == 0)) continue;
                if (!heading) lines.Add(ja ? "【" + label + "】" : "[" + role + "]");
                heading = true;
                var title = Name(r);
                if (r == squad) title += ja ? "（部隊テンプレート）" : " (squad template)";
                if (child != null) title += ja ? $"（継承先：{child}）" : $" (inherited by {child})";
                lines.Add("  " + title);
                foreach (var link in role == "Slave" ? specific : specific.Concat(common))
                {
                    var v = link.Values;
                    string task = db.Find(link.TargetStringId) is { Type: FcsRecordType.AiTask } t ? Name(t) : link.TargetStringId;
                    string hours = v.Value0 == 0 && v.Value1 >= 24 ? (ja ? "終日" : "all day") : $"{v.Value0}-{v.Value1}h";
                    string priority = v.Value2 == 0 ? "" : (ja ? "  優先度 " : "  priority ") + v.Value2;
                    lines.Add($"      {task}   {hours}{priority}");
                }
            }
        }
        return lines.Count == 0 ? [ja ? "（行動なし）" : "(no goals)"] : lines.ToArray();
    }
}
