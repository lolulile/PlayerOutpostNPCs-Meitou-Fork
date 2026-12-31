using Meitou.Data;
using Meitou.Simulation.Construction;
using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;
using Meitou.Simulation.Population;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;

namespace PlayerOutpostNPCs.MeitouFork;

public sealed record Request(string House, string Faction = "", string Template = "", string Layout = "", string Package = "", string Counts = "") : SimCommand, IPausedCommand;
public sealed class Wire : ICommandCodec<Request>
{
    public void Write(BinaryWriter b, Request x) { b.Write(x.House); b.Write(x.Faction); b.Write(x.Template); b.Write(x.Layout); b.Write(x.Package); b.Write(x.Counts); }
    public Request Read(BinaryReader b, long tick) => new(b.ReadString(), b.ReadString(), b.ReadString(), b.ReadString(), b.ReadString(), b.ReadString()) { Tick = tick };
}
internal record Choice(string Faction, string Name, SquadTemplate Squad)
{
    public int Role => Residents.Designation(Squad);
}
internal record Page(string House, string Name, Offer[] Rows, string[] Layouts, int Status = 0, string Owner = "", string Lease = "")
{
    internal Dictionary<string, string[]> Leaders { get; init; } = new();
    internal static string[] LeaderNames(GameDatabase db, string template)
    {
        var refs = db.Find(template)?.GetReferences("leader");
        if (refs == null || refs.Count == 0) return [];
        var names = refs.Take(3).Select(link =>
        {
            var id = link.TargetStringId;
            var name = db.Find(id)?.Name;
            return string.IsNullOrWhiteSpace(name) ? id : name;
        }).ToArray();
        if (refs.Count > 3) names[2] += " …";
        return names;
    }
    internal HashSet<string> Regenerating { get; init; } = [];
    internal bool Editing { get; init; }
    internal Dictionary<string, string[]> Details { get; init; } = new();
    internal PackageOption[] Packages { get; init; } = [];
    internal Dictionary<string, string> Names { get; init; } = new();
}
internal sealed class Local(PopulationData d, Menu ui) : IPausedCommandHandler
{
    Request? pending;
    static readonly Func<BuildingRegistry, long> revision = HarmonyLib.AccessTools.PropertyGetter(typeof(BuildingRegistry), "RegisteredAccessRevision").CreateDelegate<Func<BuildingRegistry, long>>();
    long last = long.MinValue;
    public void Schedule(World w) => Refresh(w);
    void Refresh(World w)
    {
        ui.Addresses = Residents.Addresses(w);
        long stamp = revision(w.Buildings);
        if (w.Settings.Server != null || w.Players.Seats.Count != 1)
        {
            ui.Available = null; last = long.MinValue; return;
        }
        if (stamp == last && ui.Available != null) return;
        // Build once per structural/ownership change. Never expose live sites to the UI.
        HashSet<string> ids = new();
        foreach (var b in w.Buildings.All)
            if (Residents.EligibleShell(w, d, b)) ids.Add(b.Id);
        foreach (var b in w.Buildings.All)
            if (b.Parent is { } id && !b.Destroyed && b.Owner != d.PlayerFaction) ids.Remove(id);
        ui.Available = ids;
        last = stamp;
    }
    public void SlowWorld(World w)
    {
        if (pending is { } job) { pending = null; Process(w, job); }
        Residents.Repopulate(w, d);
    }
    void Process(World w, Request job)
    {
        var status = Residents.Evict(w, d, job.House, job.Faction, job.Template, true);
        Refresh(w);
        ui.Result = new(job.House, "", [], [], status);
    }
    public void Inputs(World w, IReadOnlyList<SimCommand> commands)
    {
        Refresh(w);
        foreach (var cmd in commands)
        {
            if (cmd is not Request x || x.Seat != 0 || w.Settings.Server != null || w.Players.Seats.Count != 1) continue;
            var b = w.Buildings.Find(x.House);
            if (x.Layout is "@ai" or "@applyai") { ui.Result = Residents.Edit(w, d, x); continue; }
            if (x.Layout == "@evict")
            {
                if (w.Characters.Phase == TablePhase.Outside) Process(w, x);
                else pending = x;
                continue;
            }
            if (x.Layout == "@preview")
            {
                if (b == null || Residents.Tenant(w, x.House) is not { } h) { ui.Result = new(x.House, "", [], [], 6); continue; }
                int status = Residents.Evict(w, d, x.House, h.Item1, h.Item2, false);
                ui.Result = new(x.House, (b.CustomName ?? b.Name) + " / " + d.FactionRecord(b.Owner).Name, [], [], status, h.Item1, h.Item2);
                continue;
            }
            if (b == null || !Residents.Vacant(w, d, b)) { ui.Result = new(x.House, "", [], [], 1); continue; }
            if (x.Template != "")
            {
                bool ok = Residents.AdmitConfigured(w, d, x.House, x.Faction, x.Template, x.Layout, x.Package, x.Counts);
                Refresh(w);
                ui.Result = new(x.House, (b.CustomName ?? b.Name), [], [], ok ? 2 : 3);
                continue;
            }
            var catalog = Residents.Catalog(d);
            string[] layouts = d.Layouts?.Names(d.Db.Find(b.Record)!, false).Where(n => n.Length > 0).Distinct().Order().ToArray() ?? [];
            ui.Result = catalog with { House = x.House, Name = b.CustomName ?? b.Name, Rows = Residents.CurrentRows(d, catalog.Rows), Layouts = ["", .. layouts] };
        }
    }
}
internal sealed class Menu(ModContext context) : IUiExtension
{
    public string Id => "PlayerOutpostNPCs_Meitou_Fork";
    internal volatile HashSet<string>? Available;
    internal volatile string[] Addresses = [];
    internal volatile Page? Result;
    long epoch = -1;
    internal readonly ResidentOptions Config = Plugin.Options;
    string[] Goals(Page p) => p.Details.GetValueOrDefault(package?.Id ?? "", []);
    int stage, offset;
    string faction = "", layout = "";
    int role;
    Choice? picked;
    PackageOption? package;
    bool all;
    Show filter = Show.Default;
    MemberSlot[] slots = [];
    int[] counts = [];
    void Pick(Choice choice)
    {
        picked = choice;
        package = null;
        slots = Residents.Slots(choice.Squad);
        counts = Enumerable.Repeat(-1, slots.Length).ToArray();
    }
    bool CanReview => picked != null && Residents.CanSpawn(picked.Squad, slots, counts);
    string DefaultAi => L("部隊標準", "Squad default");
    string SlotName(Page p, MemberSlot s)
    {
        string prefix = L("ランダム|部隊Ⅰ|部隊Ⅱ|動物Ⅰ|動物Ⅱ|同居部隊", "Random|Squad I|Squad II|Animals I|Animals II|Housemates").Split('|')[s.Group];
        string name = p.Names.GetValueOrDefault(s.Id, s.Id);
        return prefix + " " + (name.Length > 12 ? name[..12] + "…" : name) + (s.Low == s.High ? $" ({s.Low})" : $" ({s.Low}–{s.High})");
    }
    static string L(string ja, string en) => Loc.Language.Code.StartsWith("ja") ? ja : en;
    static string Role(int i)
    {
        string[] names = L("指定なし|店舗|兵舎|酒場|病院|武器庫|倉庫|監獄|本部|住宅|奴隷収容所|小住宅", "None|Shop|Barracks|Bar|Hospital|Armoury|Storage|Prison|HQ|Residential|Slave storage|Small house").Split('|');
        return i >= 0 && i < names.Length ? names[i] : i.ToString();
    }
    public void Frame(ModFrame f)
    {
        if (f.TitleOpen || epoch != -1 && epoch != f.WorldNumber) Result = null;
        epoch = f.WorldNumber;
    }
    (Page Page, int Stage, bool All, Show Filter, string Language)? cacheKey;
    (string text, Action press)[] cached = [];
    (string text, Action press)[] Options(Page p)
    {
        var key = (p, stage, all, filter, Loc.Language.Code);
        if (cacheKey != key)
        {
            cached = BuildOptions(p);
            cacheKey = key;
        }
        return cached;
    }
    (string text, Action press)[] BuildOptions(Page p)
    {
        var rows = p.Rows.Where(x => x.Id == faction).SelectMany(x => x.Squads.Select(t =>
            new Choice(x.Id, string.IsNullOrEmpty(t.Faction) || t.Faction == x.Id ? x.Name :
                p.Rows.FirstOrDefault(y => y.Id == t.Faction)?.Name ?? t.Faction, t))).OrderBy(x => x.Role).ThenBy(x => x.Squad.Name);
        switch (stage)
        {
            case 0: return p.Rows.Where(x => x.Visible(filter)).Select(x => (x.Name + "   /   " + x.Id, (Action)(() => faction = x.Id))).ToArray();
            case 1: return rows.Select(x => x.Role).Distinct().Select(i => (Role(i), (Action)(() => role = i))).ToArray();
            case 2: return rows.Where(x => x.Role == role).Select(x => (x.Squad.Name + "   /   " + x.Squad.Id, (Action)(() => Pick(x)))).ToArray();
            case 4:
                return [(DefaultAi,()=>package=null),..p.Packages.Where(a=>all||a.Listed)
                .Select(a=>(a.Name+"  /  "+a.Id,(Action)(()=>package=a)))];
            default:
                var selected = p.Rows.Single(o => o.Id == faction);
                return p.Layouts.OrderByDescending(x => x == picked!.Squad.LayoutInterior).Select(x => (x == "" ? L("NONE（既存の家具を使用）", "NONE (keep furniture)") : selected.PresetLabel(picked!.Squad, x), (Action)(() => layout = x))).ToArray();
        }
    }
    public void Register(UiRegistration r)
    {
        var panel = r.RegisterStyle("panel", new() { Background = new(.095f, .084f, .075f, .99f) });
        var button = r.RegisterStyle("button", new() { Skin = "Kenshi_Button1Skin", TextAlign = "Center VCenter", Text = new(.96f, .9f, .8f, 1) });
        var label = r.RegisterStyle("label", new() { Text = new(.96f, .86f, .7f, 1) });
        var hidden = new UiNode(r.Key("hidden")) { Visible = false, Pickable = false };
        r.AddBuildingActions(c => !Config.ShowButtons ? [] : c.Building.SiteId is { } key && Addresses.Contains(key) ?
            [new UiBuildingAction(L("退去させる","Evict"),L("退去内容を確認します","Review eviction"),()=>{
                Result=null;
                c.Enqueue(new Request(key,Layout:"@preview"){Tick=c.Tick});
            }),..(Config.ShowResidentAi?new[]{new UiBuildingAction(L("入居者AI","Resident AI"),L("主部隊のAIを変更","Change primary squad AI"),()=>{
                Result=null;stage=4;offset=0;package=null;
                c.Enqueue(new Request(key,Layout:"@ai"){Tick=c.Tick});
            })}:Array.Empty<UiBuildingAction>())] : c.Building.Owned && c.Building.SiteId is { Length: > 0 } id && Available?.Contains(id) == true ?
            [new UiBuildingAction(L("入居者を追加","Add resident"),L("自拠点の空き家にNPCを入居させます","Move NPCs into an empty outpost house"),()=>{
                Result=null;stage=offset=0;picked=null;filter=Show.Default;faction="";
                c.Enqueue(new Request(id){Tick=c.Tick});
            })] : []);
        UiNode? previous = null;
        Page? source = null;
        string? language = null;
        float viewWidth = 0, viewHeight = 0;
        var action = r.RegisterAction("select", x =>
        {
            previous = null;
            if (Result is not { } p) return;
            if (!p.Editing && stage == 5 && x.Argument is { Length: > 1 } key && int.TryParse(key[1..], out int n) && n >= 0 && n < counts.Length)
            {
                counts[n] = key[0] switch
                {
                    'm' => Math.Max(-1, counts[n] - 1),
                    'p' => Math.Min(slots[n].High, counts[n] + 1),
                    'r' => -1,
                    'h' => slots[n].High,
                    _ => counts[n]
                };
                return;
            }
            if (stage == 0 && x.Argument is "ally" or "neutral" or "hostile" or "hidden")
            {
                filter ^= x.Argument switch { "ally" => Show.Allied, "neutral" => Show.Neutral, "hostile" => Show.Hostile, _ => Show.Unlisted };
                offset = 0; faction = ""; picked = null; return;
            }
            switch (x.Argument)
            {
                case "applyAI":
                    if (p.Editing && stage == 5)
                    {
                        context.Enqueue(new Request(p.House, p.Owner, p.Lease, "@applyai", package?.Id ?? "") { Tick = context.Tick });
                        Result = null;
                    }
                    return;
                case "goals": if (offset + 8 < Goals(p).Length) offset += 8; return;
                case "all": all = !all; offset = 0; return;
                case "review": if (stage == 5 && CanReview) { stage = 6; offset = 0; } return;
                case "more": if (offset + 6 < slots.Length) offset += 6; return;
                case "less": offset = Math.Max(0, offset - 6); return;
                case "close": Result = null; return;
                case "back": stage = Math.Max(0, stage - 1); offset = 0; return;
                case "prev": offset = Math.Max(0, offset - 8); return;
                case "next": if (offset + 8 < Options(p).Length) offset += 8; return;
                case "evict":
                    if (p.Status != 4) return;
                    Result = null;
                    context.Enqueue(new Request(p.House, p.Owner, p.Lease, "@evict") { Tick = context.Tick });
                    return;
                case "yes":
                    if (stage != 6 || picked == null || p.Status != 0 || !CanReview) return;
                    Result = null;
                    context.Enqueue(new Request(p.House, faction, picked.Squad.Id, layout, package?.Id ?? "", string.Join(",", counts)) { Tick = context.Tick });
                    return;
            }
            if (stage < 5 && int.TryParse(x.Argument, out int i) && Options(p).ElementAtOrDefault(i).press is { } run) { run(); stage++; offset = 0; }
        });
        r.Contribute(UiSlots.Overlay, f =>
        {
            if (Result is not { } p) { previous = null; source = null; cacheKey = null; cached = []; return hidden; }
            if (previous != null && ReferenceEquals(source, p) && language == Loc.Language.Code &&
               viewWidth == f.Viewport.Width && viewHeight == f.Viewport.Height) return previous;
            source = p; language = Loc.Language.Code;
            viewWidth = f.Viewport.Width; viewHeight = f.Viewport.Height;
            return previous = Build(f, p);
        });
        UiNode Build(UiFrameContext f, Page p)
        {
            var leaders = stage == 5 && !p.Editing && picked != null ? p.Leaders.GetValueOrDefault(picked.Squad.Id, []) : Array.Empty<string>();
            float extra = 34 * Math.Max(0, leaders.Length - 1);
            bool warn = stage == 5 && !p.Editing && picked != null && p.Regenerating.Contains(picked.Squad.Id);
            float width = Math.Min(f.Viewport.Width - 10, 540), height = p.Status == 4 ? 212 : p.Status != 0 ? 120 : stage == 6 ? 326 : stage is 4 or 0 ? 446 : 402 + extra + (warn ? 34 : 0);
            var root = new UiNode(r.Key("house")) { Style = panel, Layer = UiOverlayLayer.Popup, Placement = new(width, height, (f.Viewport.Width - width) / 2, Math.Max(0, (f.Viewport.Height - height) / 2)) };
            void Add(string key, string text, float x, float y, float w, bool btn = true, bool enabled = true)
            {
                root.Children.Add(new UiNode(r.Key("a" + key), btn ? UiNodeKind.Button : UiNodeKind.Label) { Text = (text.Length > 45 ? text[..44] + "…" : text).Replace("#", "##"), Placement = new(w, 32, x, y), Enabled = enabled, Action = btn && enabled ? action : "", Argument = key, Style = btn ? button : label });
            }
            Add("close", L("閉じる", "Close"), width - 98, height - 44, 86);
            if (p.Status == 4)
            {
                Add("houseName", p.Name, 14, 12, width - 28, false);
                Add("warn1", L("入居部隊・追加内装・商品を削除し、既存家具は残します。", "Removes residents, preset and shop stock."), 14, 58, width - 28, false);
                Add("warn2", L("建物をプレイヤー所有に戻しますか？", "Return this building to the player?"), 14, 94 + extra, width - 28, false);
                Add("evict", L("退去を確定", "Confirm eviction"), 14, height - 44, 182);
                return root;
            }
            if (p.Status >= 5)
            {
                Add("notice", p.Status == 8 ? L("入居者のAIを変更しました", "Resident AI updated") : p.Status == 5 ? L("退去が完了し、建物が自分の所有に戻りました", "Evicted. Building returned to you.") :
                    p.Status == 7 ? L("担ぎ状態や部隊の所属を確認してください", "Check carried characters and squad membership.") :
                    L("入居部隊の状態を確認し、再度お試しください", "Unavailable. Check residents and retry."), 14, 16, width - 28, false);
                return root;
            }
            if (p.Status != 0)
            {
                Add("msg", p.Status == 1 ? L("自拠点の完成済みの建物を選んでください", "Select a completed outpost house") : p.Status == 2 ? L("入居しました", "Residents added") : L("部隊・人数・AI・内装の設定を確認してください", "Check squad, counts, AI and layout"), 14, 16, width - 28, false);
                return root;
            }
            if (stage > 0 && !(p.Editing && stage == 4)) Add("back", L("戻る", "Back"), 12, height - 44, 84);
            Add("title", p.Editing ? L("主部隊の現在のAI   ", "Current resident AI   ") + p.Name : L("派閥|建物の用途|部隊|内装  ★ 部隊の標準設定|AIパッケージ|部隊編成|入居の確認", "Faction|Building role|Squad|Interior  ★ Squad default|AI package|Composition|Confirm").Split('|')[stage] + "   /   " + p.Name, 14, 10, width - 28, false);
            if (p.Editing && stage == 5)
            {
                var lines = Goals(p);
                Add("choice", package?.Name ?? DefaultAi, 12, 44, width - 24, false);
                for (int i = offset; i < Math.Min(offset + 8, lines.Length); i++)
                    Add("goal" + i, lines[i], 12, 78 + 33 * (i - offset), width - 24, false);
                if (offset > 0) Add("prev", "<", 104, height - 44, 44);
                if (offset + 8 < lines.Length) Add("goals", ">", width - 148, height - 44, 44);
                Add("applyAI", L("適用", "Apply"), width / 2 - 66, height - 44, 132);
                return root;
            }
            if (stage == 5)
            {
                if (leaders.Length == 0) Add("leader", L("隊長指定なし", "No fixed leader"), 14, 46, width - 28, false);
                for (int j = 0; j < leaders.Length; j++)
                {
                    string label = j == 0 ? L("隊長", "Leader") : L("候補", "Candidate");
                    Add("leader" + j, label + "   " + leaders[j], 14, 46 + j * 34, width - 28, false);
                }
                if (slots.Length == 0) Add("fixed", L("人数を変更できる枠はありません", "No adjustable members"), 14, 94 + extra, width - 28, false);
                for (int i = offset; i < Math.Min(offset + 6, slots.Length); i++)
                {
                    float y = 84 + extra + (i - offset) * 39;
                    Add("name" + i, SlotName(p, slots[i]), 12, y, width - 244, false);
                    Add("m" + i, "−", width - 228, y, 32);
                    Add("r" + i, counts[i] < 0 ? L("標準", "Auto") : counts[i].ToString(), width - 192, y, 70);
                    Add("p" + i, "+", width - 118, y, 32);
                    Add("h" + i, "MAX", width - 82, y, 68);
                }
                Add("tip", !CanReview ? L("主部隊に1人以上必要です（動物も可）", "Main squad needs a member or animal.") : L("同居は部隊数。数値を押すと標準に戻ります。", "Click a count to restore its default."), 12, 319 + extra, width - 162, false);
                if (offset > 0) Add("less", "<", width - 146, 319 + extra, 52);
                if (offset + 6 < slots.Length) Add("more", ">", width - 86, 319 + extra, 52);
                if (warn) Add("regen", L("再生成時は指定人数が維持されません。", "Respawn resets squad size to its default."), 12, 353 + extra, width - 24, false);
                Add("review", L("確認へ", "Review"), width / 2 - 68, height - 44, 136, enabled: CanReview);
            }
            else if (stage == 6)
            {
                Add("who", L("移転先 ", "Owner ") + picked!.Name + " / " + Role(role) + " / " + picked.Squad.Name, 14, 52, width - 28, false);
                Add("layout", L("内装   ", "Interior   ") + (layout == "" ? L("NONE（既存の家具を使用）", "NONE (keep furniture)") : layout), 14, 88, width - 28, false);
                Add("ai", "AI   " + (package?.Name ?? DefaultAi), 14, 122, width - 28, false);
                Add("members", L("編成   ", "Composition   ") + (counts.All(x => x < 0) ? DefaultAi : string.Join(" / ", counts.Select((x, i) => (x < 0 ? L("標準", "Auto") : x.ToString()) + (slots[i].Group == 5 ? L("部隊", " squads") : "")))), 14, 156, width - 28, false);
                if (layout != "") Add("replace", L("既存家具を撤去し、収納物を床に落とします。", "Replaces furniture. Contents drop to the floor."), 14, 194, width - 28, false);
                Add("warn", L("建物の所有権が移ります。敵対派閥は攻撃してきます。", "Ownership transfers. Hostile residents may attack."), 14, 230, width - 28, false);
                Add("yes", L("入居させる", "Move in"), width / 2 - 76, height - 44, 152);
            }
            else
            {
                if (stage == 4) Add("all", (all ? "[X] " : "[ ] ") + L("すべてのAIパッケージを表示", "Show all AI packages"), 12, 354, width - 24);
                var opts = Options(p);
                if (stage == 0)
                {
                    float unit = (width - 24) / 4;
                    void Toggle(string key, Show flag, string title, int col) => Add(key, (filter.HasFlag(flag) ? "[X] " : "[ ] ") + title, 12 + unit * col, 354, unit - 3);
                    Toggle("ally", Show.Allied, L("友好", "Allied"), 0);
                    Toggle("neutral", Show.Neutral, L("中立", "Neutral"), 1);
                    Toggle("hostile", Show.Hostile, L("敵対", "Hostile"), 2);
                    Toggle("hidden", Show.Unlisted, L("非表示派閥", "Unlisted"), 3);
                    if (opts.Length == 0) Add("empty", L("条件に合う派閥はありません", "No matching factions"), 12, 78, width - 24, false);
                }
                for (int i = offset; i < Math.Min(offset + 8, opts.Length); i++) Add(i.ToString(), opts[i].text, 12, 52 + (i - offset) * 37, width - 24);
                if (offset > 0) Add("prev", "<", width / 2 - 98, height - 44, 46);
                Add("page", $"{(opts.Length == 0 ? 0 : offset / 8 + 1)} / {(opts.Length + 7) / 8}", width / 2 - 32, height - 44, 78, false);
                if (offset + 8 < opts.Length) Add("next", ">", width / 2 + 52, height - 44, 46);
            }
            return root;
        }
    }
}
