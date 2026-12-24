using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/talk_phone.tscn; args after `--`: --size WxH, --dpi N, --side N (safe edge left and right), --text N
/// (text size in percent), --only name[,name], --sweep, --shot-dir DIR): the npc talk's phone window, opened by its controller as in
/// the game. Each kind of page is measured by its drawn pixels (<see cref="PhoneMeasure"/>), stands still when nothing changes, and a
/// finger's tap on it is answered once. With --sweep every quest's reward and every page's choices of the data are laid out, and what
/// does not fit is told. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class TalkPhoneCheck : Node
{
    readonly List<string> fails = new();
    string shotDir;
    int shot;
    Vector2I size;
    PhoneSet parts;
    PhoneMetrics metrics;
    PhoneInk ink;
    PhoneArt art;
    NativeWindowArt stage;
    TalkPortraits portraits;
    PackSet packs;
    UiAssets assets;
    GameTables tables;
    QuestTable quests;

    TalkCinematicController talk;
    TalkPhoneWindow window;
    MovieDialog dialog;
    readonly List<string> sent = new();

    static string Arg(string name, string none) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? none;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("talk phone FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Ready() => _ = RunAll();

    async Task RunAll()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); GD.Print("talk phone FAIL: " + e); }
        GD.Print(fails.Count == 0 ? "talk phone OK" : $"talk phone: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // ---- the pages

    sealed record Case(string Name, int Set, TalkCinematicController.TalkContent Page, Action<TalkCinematicController> Setup = null, Func<Task> Then = null, string Tap = null, string Sends = null);

    const string Words = "You have come at the right time. The road to the harbour is closed, and nobody has heard from the lighthouse since the storm.";
    const string German = "Du kommst genau zur rechten Zeit. Die Stra\u00dfe zum Hafen ist gesperrt, und seit dem Unwetter hat niemand mehr etwas vom Leuchtturm geh\u00f6rt. W\u00e4rst du so freundlich, nachzusehen, ob es dem W\u00e4rter gut geht?";
    static readonly string Long = string.Join("\n", Enumerable.Range(1, 9).Select(i => $"Line {i} of a letter that is longer than the window is high."));

    static TalkCinematicController.TalkContent Page(string words, params string[] choices)
    {
        var page = new TalkCinematicController.TalkContent { Script = words, QuestId = 5, Page = 1, Pages = 3 };
        foreach (string c in choices) page.Distractors.Add((c, true));
        return page;
    }

    static readonly int[] SomeItems = { 20000001, 11300001, 20300001, 30000001, 40100001, 20000024, 11400001, 15000001 };

    static Action<TalkCinematicController> Quest(string name, uint state, TalkCinematicController.QuestReward gives = null, int items = 0, int[] of = null) => c =>
    {
        c.QuestOf = q => new(name, 55, "");
        c.QuestStateString = q => (int)state;
        c.QuestRewardOf = q => gives;
        for (int i = 0; i < items && gives != null; i++) gives.ChoiceRewards.Add((of[i], 1, new[] { 1, 25, 1000 }[i % 3]));
    };

    /// <summary>What the quests of the data give at the most: five items beside two amounts, or one beside four.</summary>
    static TalkCinematicController.QuestReward GivesMuch(bool amounts) => amounts
        ? new() { Exp = 123456789, Meso = 9876543, Karma = 300, Lu = 40 } : new() { Exp = 5438652, Meso = 6400 };
    static TalkCinematicController.QuestReward Gives() => new() { Exp = 38000, Meso = 12400 };

    IEnumerable<Case> Cases(string left, string right)
    {
        int[] items = SomeItems.Where(id => tables.Items.Get(id) is { } d && d.IsJobRecommended(new UiModel(tables).Player.JobGroup)).Take(5).ToArray();
        Check(items.Length == 5, $"only {items.Length} of 5 items in this data");
        TalkCinematicController.TalkContent Faces(TalkCinematicController.TalkContent p) { (p.LeftIllust, p.RightIllust, p.SpeakerIllust) = (left ?? "", right ?? "", left ?? ""); return p; }

        yield return new("plain", 4, Faces(Page(Words)), Tap: "next", Sends: "next");
        yield return new("plain-end", 4, Page(Words), Tap: "end", Sends: "end");
        yield return new("one-button", 1, Page(Words));
        yield return new("german", 4, Page(German));
        yield return new("rich", 4, Page("A <b>bold</b> word, a <font color='#ff8000'>coloured</font> one,\\na <font size='40'>large</font> one and <i>others</i>\n\u0417\u0430\u0439\u043a\u0430, \u00e7a va"));
        yield return new("long", 4, Page(Long));
        yield return new("long-end", 4, Page(Long), Then: () => { window.Words.List.Scroll.Jump(window.Words.List.Scroll.Max); window.ListMoved?.Invoke(window.Words); return Task.CompletedTask; });
        yield return new("accept", 6, Page(Words), Quest("The Light on the Rocks", 0x5d9, Gives(), 2, items), Tap: "next", Sends: "accept next");
        yield return new("accept-nothing", 6, Page(Words), Quest("The Light on the Rocks", 0x5d9), Tap: "end", Sends: "end");
        yield return new("item-open", 6, Page(Words), Quest("The Light on the Rocks", 0x5d9, Gives(), 2, items), Then: async () => { await Tap("item 1"); Check(!window.Details.Hidden, "a tap on an item does not show it"); });
        yield return new("complete", 7, Page(Words), Quest("The Light on the Rocks", 0x5db, Gives(), 3, items), Tap: "next", Sends: "complete next");
        yield return new("complete-much", 7, Page(German), Quest("Die au\u00dferordentlich lange Geschichte vom verschwundenen Leuchtturmw\u00e4rter", 0x5db, GivesMuch(false), 5, items));
        yield return new("complete-amounts", 7, Page(Words), Quest("[Repeatable] Party with the couple and attack monsters together in the Forest of Lost Memories or elsewhere by swinging trees.", 0x5db, GivesMuch(true), 1, items));
        yield return new("talk-reward", 3, new() { Script = "One", OpenTalkReward = true, Pages = 1 }, c =>
        {
            c.Reward.Meso = 99; c.Reward.Merat = 5;
            c.Reward.Items.AddRange(items.Take(4).Select(id => Item.Create(tables.Items, id, 1)));
        });
        yield return new("maid", 4, Page("One"), Then: () =>
        {
            talk.ShowMaidRewardPage(new List<Item> { Item.Create(tables.Items, items[0], 1) }, "Reward", "Mood +1", "Affinity +2", true);
            talk.ModifyScript("Two", null);
            return Task.CompletedTask;
        });
        foreach (int count in new[] { 0, 1 })
            yield return new(count == 0 ? "maid-talk" : "maid-talk-item", 4, new() { Script = "One", OpenTalkReward = true, Pages = 1 }, c =>
            {
                c.TalkMaid = () => TalkPortraits.Maid;
                c.Rewards.OnRewardExp(-1000);
                c.Rewards.OnRewardAffinity(10000, true);
                c.Reward.Items.AddRange(items.Take(count).Select(id => Item.Create(tables.Items, id, 1)));
            });
        yield return new("choices", 9, Page("What brings you here?", "Yes, tell me more.", "No."), Tap: "choice 1", Sends: "next");
        yield return new("choices-many", 9, Page(Words, "Yes, tell me more.", "No.", "A choice so long that it does not fit in the row it stands in, and takes a second line or is made smaller until it does", "Four", "Five", "Six", "Seven"));
        yield return new("choices-german", 9, Page(German, "Ich h\u00e4tte gern mehr \u00fcber die Leuchtturmw\u00e4rtergeschichte erfahren.", "Donaudampfschifffahrtsgesellschaftskapit\u00e4n", "Nein, danke."));
        yield return new("quests", 5, Page("What brings you here?"), c =>
        {
            c.Flags = 1 | 2 | 4 | 8;
            c.QuestIds.AddRange(new[] { 1, 2, 3 });
            c.QuestOf = q => new("Quest " + q, 10, q == 2 ? "_epic" : "");
            c.QuestStateString = q => q == 3 ? 0x5db : q == 2 ? 0x5da : 0x5d9;
        });
        yield return new("many-pages", 4, new() { Script = Words, QuestId = 5, Page = 11, Pages = 24 });
    }

    // ---- the window

    void Open(int set, TalkCinematicController.TalkContent page, Action<TalkCinematicController> setup)
    {
        var (width, height, scale) = UiScale.ClientSize(GetWindow());
        talk = new TalkCinematicController
        {
            Talking = true, TalkNpcId = 1, Content = page, ButtonSet = set, NpcName = _ => "Harbour Master", NpcIllust = _ => "", FileExists = ImageExists,
            ClientWidth = width, ClientHeight = height, MovieScale = scale,
        };
        setup?.Invoke(talk);
        sent.Clear();
        talk.SendNext += _ => sent.Add("next");
        talk.SendEnd += () => sent.Add("end");
        talk.SendQuestAccept += (_, _) => sent.Add("accept");
        talk.SendQuestComplete += (_, _, _) => sent.Add("complete");
        window = new TalkPhoneWindow(parts.Kit());
        var host = new TalkPhoneHost(talk, window);
        dialog = new MovieDialog(assets, talk, TalkCinematicController.FieldModel(tables, "Player", 50, new UiModel(tables).Player.JobGroup), size, native: host);
        dialog.View.ShowNative(new TalkPhoneCanvas(host, assets, art, stage, ink, dialog.View.ResolveImage, what => Check(false, "the canvas lacks " + what)));
        AddChild(dialog);
    }

    void Close()
    {
        dialog.Host.Unload();
        dialog.QueueFree();
        dialog = null;
    }

    async Task Still(string name)
    {
        for (int i = 0; i < 400 && (!talk.IsLoaded || window.Counting || window.Dirty || !window.Stage.ButtonsShown); i++) await Frames(1);
        Check(!window.Counting && !window.Dirty, name + ": the window does not come to rest");
    }

    /// <summary>A part's middle in the pixels of the screen.</summary>
    Vector2? MiddleOf(string part)
    {
        window.Settle();
        foreach (var a in window.Areas)
        {
            if (a.Hidden || a.Find(part) is not { } p) continue;
            double x = p.Box.X + p.Box.W / 2.0, y = p.Box.Y + p.Box.H / 2.0;
            if (a.List != null && a.List.Parts.Contains(p)) (x, y) = (x + a.List.View.X, y + a.List.View.Y - a.List.Scroll.Offset);
            return new Vector2((float)x, (float)y);
        }
        return null;
    }

    /// <summary>A finger on the screen, by the engine's own input.</summary>
    async Task Tap(string part)
    {
        if (MiddleOf(part) is not { } at) { Check(false, "no " + part + " to tap"); return; }
        // the input is given in the units of the viewport, whose picture has the screen's pixels
        at /= (float)(ScreenMode.PixelSize(GetWindow()).X / GetViewport().GetVisibleRect().Size.X);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        foreach (bool down in new[] { true, false })
        {
            await Frames(2);
            Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 });
        }
        await Frames(2);
    }

    async Task Measure(string name)
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var c = PhoneMeasure.Of(window, ink, art, image);
        // a page of words alone keeps its buttons where a quest page has them, so its area has no equal margins
        bool plain = window.Side.Hidden && window.Cards.Hidden;
        // and an item's details have their only slot at the left of its text
        var faults = c.Faults.Where(f => !(f.Contains(": margins of ") && (plain && f.StartsWith("words / ") || f.StartsWith("item / "))) && !AtTheEdge(f)).ToList();
        GD.Print($"talk phone {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {faults.Count} faults");
        foreach (var f in faults) Check(false, $"{name}: {f}");
        if (talk.Content is { LeftIllust.Length: > 0, RightIllust.Length: > 0 } two)
        {
            Portrait(name, "the one who speaks", image, two.LeftIllust, 100 + window.Stage.Left.Shift, speaks: true);
            Portrait(name, "the one who listens", image, two.RightIllust, 1060 + window.Stage.Right.Shift, speaks: false);
        }
    }

    /// <summary>One who speaks is drawn in the portrait's own colours, one who listens in greys. Compared where the portrait hides the
    /// map and no part of the window lies over it.</summary>
    void Portrait(string name, string who, Image screen, string illust, double left, bool speaks)
    {
        const int rows = 200;
        using var picture = portraits.Picture(illust);
        double k = screen.GetWidth() / window.Stage.ScreenWidth, own = 0, drawn = 0;
        int seen = 0;
        foreach (var (x, y) in TalkPortraits.Solid(picture, rows))
        {
            int px = (int)((left + x + 0.5 - window.Stage.ScreenX) * k), py = (int)((121 + y + 0.5 - window.Stage.ScreenY) * k);
            if (px < 0 || py < 0 || px >= screen.GetWidth() || py >= screen.GetHeight()) continue;
            own += TalkPortraits.Colour(picture.GetPixel(x, y));
            drawn += TalkPortraits.Colour(screen.GetPixel(px, py));
            seen++;
        }
        Check(seen > 500, $"{name}: only {seen} pixels of {who}");
        if (seen == 0) return;
        (own, drawn) = (own / seen, drawn / seen);
        GD.Print($"talk phone {name}: {who} has the colour {drawn:0.000}, its picture {own:0.000}");
        Check(speaks ? Math.Abs(drawn - own) < 0.02 : drawn < 0.02, $"{name}: {who} is drawn with the colour {drawn:0.000}, the picture has {own:0.000}");
    }

    /// <summary>A line of an item's details that begins at the very edge of its list, where the measure takes the ground from: its first
    /// letters are not seen as text. Its other three edges must be right.</summary>
    bool AtTheEdge(string fault)
    {
        if (!fault.StartsWith("item / item line ") || !fault.Contains(" is drawn at ")) return false;
        var n = Regex.Matches(fault[fault.LastIndexOf(" is drawn at ")..], @"-?\d+(\.\d+)?").Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
        return n.Length == 8 && Math.Abs(n[4] - window.Details.List.View.X) <= 2 && n[0] >= n[4] - 1 && Enumerable.Range(1, 3).All(i => Math.Abs(n[i] - n[i + 4]) <= 1.5);
    }

    bool ImageExists(string path)
    {
        int at = path.IndexOf("resource/image/", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && packs.Exists("Resource/Image", path[(at + "resource/image/".Length)..].ToLowerInvariant());
    }

    async Task Run()
    {
        var wh = Arg("--size", "3120x1440").Split('x').Select(int.Parse).ToArray();
        size = new Vector2I(wh[0], wh[1]);
        int dpi = int.Parse(Arg("--dpi", "512")), side = int.Parse(Arg("--side", "145")), text = int.Parse(Arg("--text", "100"));
        shotDir = Arg("--shot-dir", null);
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        ScreenMode.UseWindowPixels(GetWindow());
        await Frames(5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == size.X && (int)have.Y == size.Y, $"the window is {have}, not {size}");

        packs = PackSet.Shared(Settings.DataDir);
        assets = UiAssets.Shared(packs);
        tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        quests = NpcTalk.ClientQuests(packs);
        UiCode.Load(Settings.DataDir);
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", dpi.ToString());
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", $"{side},0,{side},0");
        (Settings.TouchWindows, Settings.TextSize) = (TouchOptions.Mode.On, text);
        Check(PhoneUi.Chosen(GetWindow()), "the phone windows are not chosen by their option");
        if (PhoneUi.For(assets, GetWindow(), TalkPhoneWindow.ReferenceWidth) is not { } made) { Check(false, "the UI packs lack a part of the phone windows"); return; }
        (metrics, art, ink) = parts = made;
        Check(metrics.SafeLeft >= side && metrics.TextScale == text / 100.0, $"the edge is {metrics.SafeLeft}, the text {metrics.TextScale}");
        stage = NativeWindowArt.Finish(NativeWindowArt.Start(assets, TalkCanvas.Movie, TalkScenery.Ask), assets, TalkCanvas.Movie, TalkScenery.Ask);
        Check(stage.Pictures.Broken == null, "the UI packs lack " + stage.Pictures.Broken);
        AddChild(new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Color = new Color(0.35f, 0.5f, 0.4f), Size = GetViewport().GetVisibleRect().Size });

        var scripts = NpcScriptTable.Load(packs, GameOptions.StringLanguage);
        if (OS.GetCmdlineUserArgs().Contains("--sweep")) { await Sweep(scripts); return; }
        portraits = new TalkPortraits(packs, assets, tables.CommonResource("ILLUST_PATH"));
        var illusts = portraits.Two(scripts);
        Check(illusts.Count == 2, $"only {illusts.Count} of 2 portraits with colour in this data");
        string[] only = Arg("--only", null)?.Split(',');
        foreach (var of in Cases(illusts.FirstOrDefault(), illusts.LastOrDefault()).ToList())
        {
            if (only != null && !only.Contains(of.Name)) continue;
            Open(of.Set, of.Page, of.Setup);
            await Still(of.Name);
            if (of.Then != null) await of.Then();
            await Frames(3);
            await Still(of.Name);
            await Measure(of.Name);
            var canvas = dialog.View.FindChild("TalkPhoneCanvas", true, false);
            Check(canvas != null && !canvas.IsProcessing(), of.Name + ": the window at rest still runs each frame");
            Check(sent.Count == 0, $"{of.Name}: sent {string.Join(" ", sent)} without a tap");
            if (of.Tap != null)
            {
                await Tap(of.Tap);
                Check(string.Join(" ", sent) == of.Sends, $"{of.Name}: a tap on {of.Tap} sent '{string.Join(" ", sent)}', not '{of.Sends}'");
            }
            Close();
            await Frames(2);
        }
    }

    // ---- every reward and every choice of the data

    async Task Sweep(NpcScriptTable scripts)
    {
        QuestData now = null;
        Open(4, Page("One"), c =>
        {
            c.QuestOf = q => now == null ? null : new(quests.QuestName(now.Id), now.Level, "");
            c.QuestStateString = _ => 0x5db;
            c.QuestRewardOf = _ => now == null ? null : RewardOf(now);
        });
        await Still("sweep");
        int least = int.MaxValue, pages = 0;
        var small = new SortedDictionary<int, int>();
        var bad = new List<string>();
        var most = new SortedDictionary<(int, int), int>();
        void Look(PhoneArea a, string what)
        {
            window.Settle();
            pages++;
            var parts = a.List is { Parts.Count: > 0 } list ? list.Parts : a.Parts;
            double right = a.List is { Parts.Count: > 0 } ? a.List.View.W : a.Box.Right - metrics.Gap;
            int smallest = int.MaxValue;
            foreach (var p in parts)
            {
                foreach (var t in p.Texts)
                {
                    smallest = Math.Min(smallest, t.Size);
                    double end = p.Kind == PhoneKind.Field ? p.Box.Right - metrics.Gap : right;
                    var (box, _) = ink.Where(t);
                    if (box.End.X > end + 1) bad.Add($"{what}: '{t.Text}' ends at {box.End.X:0}, not before {end:0}");
                    if (p.Kind == PhoneKind.Field && (box.Position.Y < p.Box.Y + metrics.S(8) || box.End.Y > p.Box.Bottom - metrics.S(8))) bad.Add($"{what}: '{t.Text}' leaves its card");
                    if (t.Text.EndsWith('\u2026') && now?.Id is var id && !(id is { } known && quests.QuestName(known).EndsWith('\u2026'))) bad.Add($"{what}: cut to '{t.Text}'");
                }
            }
            if (smallest == int.MaxValue) return;
            least = Math.Min(least, smallest);
            if (smallest < metrics.Least) bad.Add($"{what}: a text of {smallest} pixels: {string.Join(" | ", parts.SelectMany(p => p.Texts).Select(t => t.Text))} with {window.Stage.ItemCount} items");
            most[(window.Stage.ItemCount, window.Stage.Values.Count)] = most.GetValueOrDefault((window.Stage.ItemCount, window.Stage.Values.Count)) + 1;
            small[smallest] = small.GetValueOrDefault(smallest) + 1;
        }
        // a page is refused while the one before it is still written or its reward still counted
        int refused = 0;
        void Turn(TalkCinematicController.TalkContent page, int set)
        {
            for (int i = 0; i < 20; i++)
            {
                dialog.Player.Tick();
                window.Advance(1);
                if (talk.OnServerPage(page, set)) return;
            }
            refused++;
        }
        void Say(string what)
        {
            Check(refused == 0, $"{what}: {refused} pages were not shown");
            refused = 0;
            GD.Print($"talk phone sweep: {pages} {what}, the smallest text of each: {string.Join(", ", small.Select(s => $"{s.Key} px {s.Value}x"))}");
            Check(pages > 0, "no " + what);
            Check(bad.Count == 0, $"{what}: {bad.Count} do not fit:\n    " + string.Join("\n    ", bad.Take(40)));
            if (most.Count > 1) GD.Print("talk phone sweep: items+amounts: " + string.Join(", ", most.Reverse().Select(m => $"{m.Key.Item1}+{m.Key.Item2} {m.Value}x")));
            most.Clear();
            (least, pages) = (int.MaxValue, 0);
            small.Clear();
            bad.Clear();
        }
        foreach (var q in quests.Quests.OrderBy(q => q.Id))
        {
            now = q;
            Turn(new() { Script = "One", QuestId = (int)q.Id }, 7);
            Look(window.Side, "quest " + q.Id);
        }
        Say("quest rewards");
        now = null;
        await Frames(2);
        var seen = new HashSet<string>();
        foreach (var npc in scripts.AllNpcs().OrderBy(n => n.Id))
            foreach (var page in npc.Scripts.SelectMany(s => s.Contents))
            {
                if (page.Distractors.Count == 0) continue;
                var of = Page("One", page.Distractors.Select(d => d.Text).ToArray());
                if (!seen.Add(string.Join("|", page.Distractors.Select(d => d.Text)))) continue;
                Turn(of, 9);
                if (window.ChoiceCount > 0) Look(window.Cards, "npc " + npc.Id);
            }
        Say("lists of choices");
        // the window knows colours and line breaks, and shows the words of what else a text has; a picture would be lost
        var tags = scripts.ScriptTexts.Concat(seen).Where(t => t != null).SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t, @"<\s*([A-Za-z]+)").Select(m => m.Groups[1].Value.ToLowerInvariant()))
            .GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        GD.Print("talk phone sweep: tags in the texts: " + string.Join(", ", tags.Select(t => $"{t.Key} {t.Value}x")));
        Check(!tags.ContainsKey("img"), "the texts have pictures the window does not show");
        Close();
        await Frames(2);
    }

    TalkCinematicController.QuestReward RewardOf(QuestData d)
    {
        var ctx = new QuestRewards.Context(Math.Max(1, d.Level), 0);
        var t = quests.Rewards;
        var r = new TalkCinematicController.QuestReward
        {
            Exp = t.Exp(d, ctx), Meso = t.Meso(d, ctx), Karma = t.Karma(d), Lu = t.Lu(d), GuildExp = t.GuildExp(d, ctx), GuildFund = t.GuildFund(d, ctx), FamePoint = t.FamePoint(d),
            GuildCoin = t.GuildCoin(d, ctx),
        };
        foreach (var x in d.Complete.ChoiceRewards) r.ChoiceRewards.Add((x.ItemId, x.Rank, x.Count));
        r.ForEveryone = d.Complete.ForEveryone ?? 0;
        return r;
    }
}
