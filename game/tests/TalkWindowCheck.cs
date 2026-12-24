using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/talk_window.tscn; run with --fixed-fps 60; args after `--`: --size WxH, --only NAME[,NAME], --shot-dir DIR,
/// --texts, --cost, --text N (text size in percent)): the npc talk in the original's movie and in the native window, over the same pages. Both are shown at the same frames and
/// under the same mouse, and their pictures are compared pixel by pixel; the shots hold the original, the native window and
/// what differs. Each shot has the share of pixels it may differ in. With --texts the talk texts of the data are laid out in both
/// instead (each fortieth, and the 500 longest): as many lines, and a scroll bar where the original has one. --cost counts what an open and the frames allocate. Quits with 0 when all of it holds.
/// </summary>
public partial class TalkWindowCheck : Node
{
    /// <summary>A pixel counts as different when a colour is further off than this (of 255).</summary>
    const int Near = 24;

    /// <summary>One open window: the movie's or the native one.</summary>
    sealed class Talk
    {
        public TalkCinematicController C;
        public MovieDialog Window;
        public bool Native;
        public int LoadedAt;
        public readonly List<(string Name, Image[] Pictures)> Shots = new();
    }

    sealed record Case(string Name, int Set, TalkCinematicController.TalkContent Page, Func<Talk, Task> Run, Action<TalkCinematicController> Setup = null, bool FromOpen = false);

    readonly List<string> fails = new();
    string shotDir;
    Vector2I size = new(1280, 720);
    PackSet packs;
    UiAssets assets;
    GameTables tables;
    NativeWindowArt art;
    NpcScriptTable scripts;
    Vector2 mouse;

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();

    public override async void _Ready()
    {
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        if ((shotDir = Arg("--shot-dir")) != null) Directory.CreateDirectory(shotDir);
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        ScreenMode.UseWindowPixels(GetWindow());
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"talk window check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // ---- what the pages show

    bool ImageExists(string path)
    {
        int at = path.IndexOf("resource/image/", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && packs.Exists("Resource/Image", path[(at + "resource/image/".Length)..].ToLowerInvariant());
    }

    const string Words = "You have come at the right time. The road to the harbour is closed,\nand nobody has heard from the lighthouse since the storm.";
    static readonly string Long = string.Join("\n", Enumerable.Range(1, 9).Select(i => $"Line {i} of a letter that is longer than the window is high."));

    static TalkCinematicController.TalkContent Page(string words, params string[] choices)
    {
        var page = new TalkCinematicController.TalkContent { Script = words, QuestId = 5 };
        foreach (string c in choices) page.Distractors.Add((c, true));
        return page;
    }

    static readonly int[] SomeItems = { TalkCinematicController.GuildCoinItem, 20000001, 11300001, 20300001, 30000001, 40100001, 20000024, 11400001, 15000001 };

    List<Item> Items(int count)
    {
        var all = SomeItems.Select(id => Item.Create(tables.Items, id, 1)).Where(i => i != null).Take(count).ToList();
        for (int i = 0; i < all.Count; i++) all[i].Count = new uint[] { 1, 25, 1000 }[i % 3];
        if (all.Count < count) fails.Add($"only {all.Count} of {count} items in this data");
        return all;
    }

    IEnumerable<Case> Cases(string left, string right)
    {
        yield return new("open", 4, Page(Words), async t =>
        {
            foreach (int at in new[] { 4, 9, 14, 19, 24, 29 }) { await Until(t, at); await Shot(t, "frame" + at); }
        }, FromOpen: true);
        yield return new("text", 4, Page(Words), async t =>
        {
            await Frames(30); await Shot(t, "rest");
            await Mouse(t, 1380, 1170); await Shot(t, "over next");
            await Mouse(t, 1200, 1170); await Shot(t, "over end");
        });
        yield return new("name of two lines", 4, Page(Words), async t => { await Frames(30); await Shot(t, "rest"); }, c => c.NpcName = _ => "The keeper of\nthe lighthouse");
        yield return new("rich", 4, Page("A <b>bold</b> word, a <font color='#ff8000'>coloured</font> one,\n<font size='40'>a large</font> one and <i>others</i>\nEin gro\u00dfes \u00dcbel, \u00e7a va, \u0417\u0430\u0439\u043a\u0430"), async t => { await Frames(30); await Shot(t, "rest"); });
        // the longest name, text and choices of the data, and its text with the most colours
        // (a letter our fonts lack stands lower in the movie's view: the engine's label moves such a line down)
        string longName = scripts.AllNpcs().Select(n => scripts.NpcDisplayName(n.Id)).Where(n => n != null && n.All(char.IsAscii)).MaxBy(n => n.Length);
        string text = scripts.ScriptTexts.Where(t => t != null).MaxBy(t => t.Split('\n').Max(l => l.Length)), colours = scripts.ScriptTexts.Where(t => t != null).MaxBy(t => t.Split("<font").Length);
        var picks = scripts.AllNpcs().SelectMany(n => n.Scripts).SelectMany(s => s.Contents).SelectMany(c => c.Distractors).Select(d => d.Text ?? "").Distinct().OrderByDescending(t => t.Length).Take(4).ToArray();
        foreach (var (of, words) in new[] { ("longest", text), ("colours", colours) })
            yield return new(of, 4, Page(words), async t => { await Frames(30); await Shot(t, "rest", 0.06); }, c => c.NpcName = _ => longName);
        yield return new("longest choices", 9, Page("One", picks), async t => { await Frames(30); await Shot(t, "rest"); }, c => c.NpcName = _ => longName);
        yield return new("choices", 9, Page("One\nTwo", "Yes, tell me more.", "No.", "A choice so long that it does not fit in the row it stands in, and is made smaller until it does", "Four", "Five", "Six", "Seven"), async t =>
        {
            await Frames(30); await Shot(t, "rest");
            await Mouse(t, 900, ChoiceY(1)); await Shot(t, "over the second");
            await Mouse(t, 100, 100);
            for (int i = 0; i < 5; i++) t.C.Key(TalkCinematicController.TalkKey.Down);
            await Frames(12); await Shot(t, "sixth");
        });
        yield return new("quests", 5, Page("What brings you here?"), async t => { await Frames(30); await Shot(t, "rest"); }, c =>
        {
            c.Flags = 1 | 2 | 8;
            c.QuestIds.AddRange(new[] { 1, 2, 3 });
            c.QuestOf = q => new("Quest " + q, 10, q == 2 ? "_epic" : "");
            c.QuestStateString = q => q == 3 ? 0x5db : q == 2 ? 0x5da : 0x5d9;
        });
        yield return new("long", 4, Page(Long), async t =>
        {
            await Frames(30); await Shot(t, "rest");
            await Mouse(t, 900, 1000);
            Wheel(false); await Frames(12); await Shot(t, "one down");
            for (int i = 0; i < 9; i++) { Wheel(false); await Frames(2); }
            // at this size every third line stands on a whole pixel, and the movie's view puts one of them a pixel up from one scroll place to another
            await Frames(12); await Shot(t, "end", size.Y == 1440 ? 0.15 : Same);
        });
        yield return new("sizes", 4, Page("One <font size=\"16\">two</font> <font color=\"#C66455\" size=\"22\">three</font>\nFour <font size=\"40\">five</font>"), async t => { await Frames(30); await Shot(t, "rest"); });
        yield return new("another text", 9, Page("One\nTwo", "Yes, tell me more.", "No."), async t =>
        {
            await Frames(30);
            t.C.ModifyScript("Three\nFour", null);
            await Frames(10); await Shot(t, "rest");
        });
        yield return new("accept", 6, Page(Words), async t => { await Frames(30); await Shot(t, "rest"); });
        yield return new("complete", 7, Page(Words), async t =>
        {
            foreach (int at in new[] { 3, 9, 14, 20, 26, 34, 40, 50, 90 }) { await Until(t, at, true); await Shot(t, "frame" + at, at < 60 ? Shine : Same); }
        }, c =>
        {
            c.QuestOf = q => new("Quest", 10, "");
            c.QuestRewardOf = q => new() { Exp = 1234567, Meso = 8900, Karma = 3, Lu = 4 };
        });
        foreach (var (name, count) in new[] { ("one item", 1), ("four items", 4) })
            yield return new(name, 3, new() { Script = "One", OpenTalkReward = true }, async t =>
            {
                foreach (int at in new[] { 12, 22, 30, 40, 52, 70, 110 }) { await Until(t, at, true); await Shot(t, "frame" + at, at < 60 ? Shine : Same); }
                // nothing in the window changes under it; the tooltip is another dialog's, asked for as TalkRewardTooltipTests compares
                await Mouse(t, 170, 1070, 40); await Shot(t, "mouse on the first");
            }, c => { c.Reward.Meso = 99; c.Reward.Merat = 5; c.Reward.Exp = count == 1 ? 1000 : 0; c.Reward.Items.AddRange(Items(count)); });
        foreach (bool lucky in new[] { false, true })
            yield return new(lucky ? "maid lucky" : "maid", 4, Page("One"), async t =>
            {
                await Frames(20);
                t.C.ShowMaidRewardPage(Items(1), "Reward", "Mood +1", "Affinity +2", lucky);
                t.C.ModifyScript("Two", null);
                t.LoadedAt = now;
                foreach (int at in new[] { 12, 22, 34, 46, 70, 110 }) { await Until(t, at, true); await Shot(t, "frame" + at, at < 60 ? Shine : Same); }
            });
        // what a maid's own talk gives, as the server's packets bring it. After a jackpot some languages' line is wider than its field:
        // the original cuts it off, the native window makes it smaller
        foreach (int count in new[] { 0, 1 })
            yield return new(count == 0 ? "maid talk" : "maid talk item", 4, new() { Script = "One", OpenTalkReward = true }, async t =>
            {
                foreach (int at in new[] { 12, 22, 34, 110 }) { await Until(t, at, true); await Shot(t, "frame" + at, count == 1 ? CutOff : at < 60 ? 2 * Shine : Same); }
            }, c =>
            {
                c.TalkMaid = () => TalkPortraits.Maid;
                c.Rewards.OnRewardExp(-1000);
                c.Rewards.OnRewardAffinity(count == 0 ? 35 : 10000, count == 1);
                c.Reward.Items.AddRange(Items(count));
            });
        yield return new("firework", 4, Page("One"), async t =>
        {
            await Frames(20);
            t.C.PlayFireworkEffect();
            t.LoadedAt = now;
            foreach (int at in new[] { 3, 12, 24, 40, 50, 60, 100 }) { await Until(t, at, true); await Shot(t, "frame" + at); }
        });
        if (left != null)
            yield return new("faces", 4, new() { Script = Words, LeftIllust = left, RightIllust = right, SpeakerIllust = right }, async t =>
            {
                foreach (int at in new[] { 2, 8, 16, 40 }) { await Until(t, at, true); await Shot(t, "frame" + at); }
                t.C.OnServerPage(new() { Script = "Two", LeftIllust = left, RightIllust = right, SpeakerIllust = left }, 4);
                t.LoadedAt = now;
                foreach (int at in new[] { 4, 34 }) { await Until(t, at, true); await Shot(t, "other speaker " + at); }
                t.C.OnServerPage(new() { Script = "Three", LeftIllust = right, SpeakerIllust = right }, 4);
                t.LoadedAt = now;
                foreach (int at in new[] { 6, 36 }) { await Until(t, at, true); await Shot(t, "one leaves " + at); }
            });
        // the original's fade keeps the clock's time, not the frames': it is compared as it starts and as it ends
        foreach (string action in new[] { "fadein", "fadeout" })
            yield return new(action, 4, new() { Script = "One", ScreenEffectMovie = action == "fadein" ? "mask_black" : "mask_white", ScreenEffectAction = action, ScreenEffectValue = 3000 }, async t =>
            {
                await Until(t, 2, true); await Shot(t, "start");
                ulong end = Time.GetTicksMsec() + 3500;
                while (t.Native ? !((TalkWindow)t.C.Native).ButtonsShown : Time.GetTicksMsec() < end) await Frames(1);
                await Frames(2); await Shot(t, "end");
            });
        var plates = packs.List("Resource/Image").Where(f => f.StartsWith("questimageplate/", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal).Take(2).Select(f => "Data/Resource/Image/" + f).ToArray();
        if (plates.Length == 0) fails.Add("no picture for the middle of the window in this data");
        else
            yield return new("plate", 4, new() { Script = Words, ImagePlate = plates[0] }, async t =>
            {
                foreach (int at in new[] { 2, 6, 12, 40 }) { await Until(t, at, true); await Shot(t, "frame" + at); }
                t.C.OnServerPage(new() { Script = "Two", ImagePlate = plates[^1] }, 4);
                t.LoadedAt = now;
                foreach (int at in new[] { 4, 40 }) { await Until(t, at, true); await Shot(t, "other " + at); }
                t.C.OnServerPage(new() { Script = "Three" }, 4);
                t.LoadedAt = now;
                foreach (int at in new[] { 4, 40 }) { await Until(t, at, true); await Shot(t, "none " + at); }
            });
    }

    static double ChoiceY(int at) => 894 + (2 + at) * 46 + 20;

    /// <summary>The data's talk texts in both windows, each fortieth and the longest: as many lines as the original's field says it has
    /// (its choices and rewards are placed by that), and a scroll bar where it has one.</summary>
    async Task Texts()
    {
        static int Rows(string s) => s.Split('\n').Sum(l => 1 + l.Length / 60);
        var texts = scripts.ScriptTexts.Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList();
        int all = texts.Count;
        texts = texts.Where((_, i) => i % 40 == 0).Concat(texts.OrderByDescending(Rows).Take(500)).Distinct().ToList();
        var seen = new (int Lines, bool Scrolls)[2, texts.Count];
        var both = Enumerable.Range(0, texts.Count).ToList();
        var widths = new ClientWidths(UiAssets.Shared(PackSet.Shared(Settings.DataDir)));
        for (int w = 0; w < 2; w++)
        {
            bool native = w == 0;
            var t = Open(new("texts", 4, Page("One"), null), native);
            // the movie takes the client's advances, as the native text does
            if (!native) TextMeasure.Width = widths.Of;
            openedAt = now;
            while (!t.C.IsLoaded && now - openedAt < 120) await Frames(1);
            var field = native ? null : (AsTextField)t.Window.Host.Get(t.Window.Host.FindNamed("typingText"), "textField");
            var bar = native ? null : (AsDisplayObject)t.Window.Host.FindNamed("m_scrollBar");
            foreach (int i in both)
            {
                if (!t.C.IsTalkComplete) await Frames(3);
                if (!t.C.OnServerPage(Page(texts[i]), 4)) { fails.Add($"text {i} is not shown"); return; }
                // while it is typed a text has one size in the original
                if (texts[i].Contains("size=", StringComparison.OrdinalIgnoreCase))
                    for (double from = now; !t.C.IsTalkComplete && now - from < 600;) await Frames(1);
                int lines = native ? ((TalkWindow)t.C.Native).Lines : field.numLines;
                bool near = lines >= TalkWindow.ShownRows - 1;
                if (near || i % 100 == 0) await Frames(2);
                seen[w, i] = (lines, near && (native ? ((TalkWindow)t.C.Native).HasScroll : bar.visible));
            }
            t.Window.Host.Unload();
            t.Window.QueueFree();
            await Frames(2);
        }
        // the movie's view ends a line at a space that hangs past the edge and at a non-breaking one, the client does not
        static bool Hangs(string s) => System.Text.RegularExpressions.Regex.IsMatch(System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", ""), " (\r|\n|$)|\u00a0|&nbsp;");
        int bad = 0, known = 0;
        foreach (int i in both)
            if (seen[0, i] == seen[1, i]) continue;
            else if (Hangs(texts[i])) { known++; GD.Print($"talk window: a space at a line's end: original {seen[1, i]}, native {seen[0, i]}: {texts[i]}"); }
            else if (bad++ < 20 && Settings.TextSize == 100) fails.Add($"original {seen[1, i]}, native {seen[0, i]}: {texts[i]}");
        int Scrolls(int w) => both.Count(i => seen[w, i].Scrolls);
        int most = both.Max(i => seen[1, i].Lines);
        GD.Print($"talk window: {both.Count} of {all} texts at {Settings.TextSize}%, {most} lines at the most, {Scrolls(1)} scroll in the original, {Scrolls(0)} in the native window, {bad} differ, {known} by a space at a line's end");
        if (known > both.Count / 200 && Settings.TextSize == 100) fails.Add($"{known} texts differ by a space");
        if (both.Count < 1000 || most < 2) fails.Add($"only {both.Count} texts of {most} lines at the most in this data");
    }

    /// <summary>What the native window allocates: its opens, then its frames with a page, a reward and nothing to do.</summary>
    async Task Cost()
    {
        for (int i = 0; i < 2; i++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            openedAt = now;
            var t = Open(new("cost", 4, Page(Words), null), true);
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            while (!t.C.IsLoaded && now - openedAt < 120) await Frames(1);
            GD.Print(FormattableString.Invariant($"talk window: cost: open {i + 1}: {bytes / 1024} KB, page after {now - openedAt} frames"));
            if (i == 1)
            {
                var canvas = (TalkCanvas)t.Window.View.FindChild("TalkCanvas", true, false);
                if (canvas.IsProcessing()) Count(canvas, "after the opening");
                if (!t.C.OnServerPage(Page(Words, "Yes", "No"), 9)) fails.Add("cost: the page with choices is not shown");
                Count(canvas, "a page with choices");
                foreach (string time in new[] { "the first", "another" })
                {
                    t.C.Reward.Items.AddRange(Items(4));
                    t.C.Reward.Meso = 99;
                    if (!t.C.OnServerPage(new() { Script = "One", OpenTalkReward = true }, 3)) fails.Add("cost: the page with a reward is not shown");
                    Count(canvas, time + " page with a reward");
                    if (!t.C.OnServerPage(Page(Words), 4)) fails.Add("cost: the page after it is not shown");
                    Count(canvas, "the page after it");
                }
            }
            t.Window.Host.Unload();
            t.Window.QueueFree();
            await Frames(2);
        }

        void Count(TalkCanvas canvas, string what)
        {
            int frames = 0, filled = 0;
            long all = 0, most = 0;
            while (canvas.IsProcessing() && frames < 1000)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                canvas._Process(1 / 60.0);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                frames++;
                all += bytes;
                most = Math.Max(most, bytes);
                if (bytes > 0) filled++;
            }
            GD.Print($"talk window: cost: {what}: {frames} frames, {filled} of them allocate, {all / 1024} KB, {most / 1024} KB at the most, then it stops");
            if (frames is 0 or 1000) fails.Add($"cost: {what} ran {frames} frames");
        }
    }

    // ---- the two windows

    Talk Open(Case of, bool native)
    {
        var (width, height, scale) = UiScale.ClientSize(GetWindow());
        var c = new TalkCinematicController
        {
            Talking = true, TalkNpcId = 1, Content = of.Page, ButtonSet = of.Set, NpcName = _ => "Harbour Master", NpcIllust = _ => "", FileExists = ImageExists,
            ClientWidth = width, ClientHeight = height, MovieScale = scale, TextPercent = () => Settings.TextSize,
        };
        of.Setup?.Invoke(c);
        c.SendNext += _ => { };
        c.SendEnd += () => { };
        var t = new Talk { C = c, Native = native };
        // as in a field, with a local player
        var model = TalkCinematicController.FieldModel(tables, "Player", 50, new UiModel(tables).Player.JobGroup);
        if (!native) t.Window = new MovieDialog(assets, c, model, size);
        else
        {
            var host = new TalkWindowHost(c);
            t.Window = new MovieDialog(assets, c, model, size, native: host);
            t.Window.View.ShowNative(new TalkCanvas(host, assets, art, t.Window.View.ResolveImage, what => fails.Add("the canvas lacks " + what)));
        }
        AddChild(t.Window);
        return t;
    }

    int now;
    public override void _Process(double delta) => now++;
    int openedAt;

    /// <summary>Until so many frames after the window was made, or after its page came. The next shot is one of a motion.</summary>
    async Task Until(Talk t, int frame, bool page = false)
    {
        while (now - (page ? t.LoadedAt : openedAt) < frame) await Frames(1);
        moving = true;
    }

    /// <summary>A native window's canvas can start a frame after a movie's. In a motion three frames of it are taken, and the one
    /// nearest to the original's counts: what is compared is the picture, not that frame.</summary>
    const int Late = 3;
    bool moving;

    async Task Mouse(Talk t, double x, double y, int wait = 14)
    {
        var (gx, gy) = ((AsDisplayObject)t.Window.Host.Entity).LocalToGlobal(x, y);
        var p = t.Window.View.GetGlobalTransformWithCanvas() * new Vector2((float)gx, (float)gy);
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse });
        mouse = p;
        await Frames(wait);
    }

    void Wheel(bool up)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = down, Factor = 1 });
    }

    /// <summary>The share of pixels (in percent) that may differ: a label that falls between two pixels, and the amounts while
    /// they shine, whose bright copy our movie view draws without adding it, and a line the original cuts off.</summary>
    const double Same = 0.03, Shine = 0.35, CutOff = 1.3;
    /// <summary>The share allowed in each shot, by its name.</summary>
    readonly Dictionary<string, double> allowed = new();

    async Task Shot(Talk t, string name, double percent = Same)
    {
        int count = moving && t.Native ? Late : 1;
        moving = false;
        var taken = new Image[count];
        for (int i = 0, first = 0; i < count; i++)
        {
            // as a frame begins, the picture is the one of the frame before it (the signal itself: a task would go on a frame later)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (i == 0) first = now;
            else if (now != first + i) fails.Add($"{name}: the pictures are of frames {first} and {now}, not one after the other");
            taken[i] = GetViewport().GetTexture().GetImage();
            taken[i].Convert(Image.Format.Rgb8);
        }
        t.Shots.Add((name, taken));
        allowed[name] = percent;
    }

    async Task Run()
    {
        if (int.TryParse(Arg("--text"), out int percent)) Settings.TextSize = percent;
        packs = PackSet.Shared(Settings.DataDir);
        assets = UiAssets.Shared(packs);
        tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        scripts = NpcScriptTable.Load(packs, GameOptions.StringLanguage);
        UiCode.Load(Settings.DataDir);
        AddChild(new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Color = new Color(0.35f, 0.45f, 0.4f), Size = size });
        art = NativeWindowArt.Finish(NativeWindowArt.Start(assets, TalkCanvas.Movie, TalkCanvas.Ask), assets, TalkCanvas.Movie, TalkCanvas.Ask);
        if (art.Pictures.Broken is { } broken) { fails.Add("the UI packs lack " + broken); return; }
        var illusts = new TalkPortraits(packs, assets, tables.CommonResource("ILLUST_PATH")).Two(scripts);
        if (illusts.Count < 2) fails.Add($"only {illusts.Count} of 2 portraits with colour in this data");
        string[] only = Arg("--only")?.Split(',');
        await Frames(5);
        // else part of the window lies beside the picture, and what is not in it is not compared
        if (GetViewport().GetVisibleRect().Size != size) { fails.Add($"the picture is {GetViewport().GetVisibleRect().Size}, not {size}"); return; }
        if (OS.GetCmdlineUserArgs().Contains("--texts")) { await Texts(); return; }
        if (OS.GetCmdlineUserArgs().Contains("--cost")) { await Cost(); return; }
        foreach (var of in Cases(illusts.FirstOrDefault(), illusts.LastOrDefault()).ToList())
        {
            if (only != null && !only.Contains(of.Name)) continue;
            var both = new Talk[2];
            for (int i = 0; i < 2; i++)
            {
                mouse = new Vector2(3, 3);
                GetViewport().WarpMouse(mouse);
                openedAt = now;
                var t = both[i] = Open(of, i == 1);
                if (!of.FromOpen)
                {
                    while (!t.C.IsLoaded && now - openedAt < 120) await Frames(1);
                    t.LoadedAt = now;
                }
                await of.Run(t);
                if (t.Native)
                {
                    await Frames(140);
                    var canvas = t.Window.View.FindChild("TalkCanvas", true, false);
                    // a lucky gift glows as long as it is shown
                    if (canvas == null || canvas.IsProcessing() != ((TalkWindow)t.C.Native).Lucky) fails.Add(of.Name + ": the window at rest still runs each frame");
                }
                GD.Print($"talk window: {of.Name}, {(t.Native ? "native" : "original")}: page after {t.LoadedAt - openedAt} frames");
                t.Window.Host.Unload();
                t.Window.QueueFree();
                await Frames(2);
            }
            for (int i = 0; i < both[0].Shots.Count; i++)
            {
                Compare(of.Name, both[0].Shots[i], both[1].Shots[i]);
                // a mouse that does not reach the windows would show nothing in either
                var (name, pictures) = both[0].Shots[i];
                if (name.StartsWith("over ") && Off(pictures[0].GetData(), both[0].Shots[i - 1].Pictures[0].GetData(), pictures[0].GetWidth()).Count == 0)
                    fails.Add($"{of.Name}, {name}: the mouse over it changes nothing in the original");
            }
            allowed.Clear();
        }
    }

    /// <summary>The window's bar at the bottom: dark over the whole width, in place of the ground's green.</summary>
    static bool Shows(Image picture)
    {
        int w = picture.GetWidth(), y = picture.GetHeight() * 93 / 100, dark = 0;
        for (int x = 0; x < w; x += 8) { var c = picture.GetPixel(x, y); if (c.G < 0.3f) dark++; }
        return dark > w / 8 * 6 / 10;
    }

    void Compare(string of, (string Name, Image[] Pictures) movie, (string Name, Image[] Pictures) native)
    {
        var original = movie.Pictures[0];
        byte[] a = original.GetData();
        int w = original.GetWidth(), h = original.GetHeight(), best = 0;
        var off = Off(a, native.Pictures[0].GetData(), w);
        for (int i = 1; i < native.Pictures.Length; i++)
            if (Off(a, native.Pictures[i].GetData(), w) is var o && o.Count < off.Count) (off, best) = (o, i);
        double percent = 100.0 * off.Count / (a.Length / 3);
        if (!Shows(original)) fails.Add($"{of}, {movie.Name}: the picture does not show the window");
        string line = FormattableString.Invariant($"{of}, {movie.Name}: {off.Count} pixels ({percent:0.000}%) differ, by {off.Worst} at most{(off.Count == 0 ? "" : $", in {off.Box}")}{(best > 0 ? $"; {best} later" : "")}");
        GD.Print("talk window: " + line);
        if (percent > allowed[movie.Name]) fails.Add(line);
        if (shotDir == null) return;
        using var all = Image.CreateEmpty(w, h * 3, false, Image.Format.Rgb8);
        var whole = new Rect2I(0, 0, w, h);
        all.BlitRect(original, whole, Vector2I.Zero);
        all.BlitRect(native.Pictures[best], whole, new Vector2I(0, h));
        using var diff = Image.CreateFromData(w, h, false, Image.Format.Rgb8, off.Picture);
        all.BlitRect(diff, whole, new Vector2I(0, 2 * h));
        all.SavePng(Path.Combine(shotDir, $"{of}-{movie.Name}.png".Replace(' ', '_')));
    }

    static (int Count, int Worst, string Box, byte[] Picture) Off(byte[] a, byte[] b, int w)
    {
        var d = new byte[a.Length];
        int count = 0, worst = 0, x0 = w, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int i = 0; i < a.Length; i += 3)
        {
            int off = Math.Max(Math.Abs(a[i] - b[i]), Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));
            d[i] = d[i + 1] = d[i + 2] = (byte)Math.Min(255, off * 3);
            worst = Math.Max(worst, off);
            if (off <= Near) continue;
            int x = i / 3 % w, y = i / 3 / w;
            count++;
            (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
        }
        return (count, worst, $"{x0},{y0} to {x1},{y1}", d);
    }
}
