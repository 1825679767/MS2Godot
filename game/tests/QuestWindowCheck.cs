using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/quest_window.tscn; args after `--`: --size WxH, --shot-dir DIR, --only TEXT for the steps whose name
/// has it, --part align,texts,life,search,cost for one or more of the checks of the native window alone): the quest journal of a HudScene without a session, opened natively and as the original's movie one after the other and
/// taken through the same steps with real mouse events. After each step both windows are compared pixel by pixel; the parts that
/// differ are listed with their places, and more than <see cref="Allowed"/> of a window's pixels fail the step (<see cref="Meant"/>: more). Quits with 0 when
/// every step holds.
/// </summary>
public partial class QuestWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1920, 1080);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new QuestWindowDriver { Name = "QuestWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class QuestWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    /// <summary>A pixel differs when a channel does by more than this; the share of a window's pixels that may.</summary>
    const int Level = 24;
    const double Allowed = 0.003;
    /// <summary>The steps where the window is meant to differ from the movie's by more, and how much of it may.</summary>
    static readonly Dictionary<string, double> Meant = new()
    {
        // a name a little too long for its row is drawn smaller, the movie cuts its end off
        ["tab1-1"] = 0.015, ["tab1-1-quest"] = 0.015, ["tab3-0-quest"] = 0.015, ["tab3-1"] = 0.015, ["tab3-1-quest"] = 0.015, ["list-end"] = 0.006,
        ["new-long"] = 0.025,           // and leaves its mark the room, which the movie draws under the state's sign
        ["tab0-2-quest"] = 0.006,       // a done quest's buttons stand over its reward slots, in the movie the slots over the buttons
        ["lu-end"] = 0.013,             // the pane's end is one pixel further than the movie's
        ["items-end"] = 0.08, ["over-item"] = 0.24,     // the movie cuts a sixth reward at the pane's edge, here it begins a second row
    };
    /// <summary>The labels the native window has lower or higher than the movie, halfway down their boxes: in the comparison their
    /// places are left out, --part align measures them.</summary>
    static IEnumerable<Rect2> Labels(string step)
    {
        // the search field in front of the filter is not in the movie either
        yield return new((float)QuestWindow.SearchX - 1, (float)QuestWindow.SearchY - 1, (float)(QuestWindow.FilterX - QuestWindow.SearchX - 1), (float)QuestWindow.SearchHeight + 2);
        if (step is "options" or "options-box")
            yield return new((float)QuestWindow.BoxX + 24, (float)(QuestWindow.BoxY + QuestWindow.BoxInset), (float)QuestWindow.BoxWidth - 24, (float)(QuestWindow.BoxStep * QuestWindowState.Settings));
    }
    const int PlayerLevel = 45;
    static readonly string[] EveryButton = { "giveup", "gotoNpc", "gotoDungeon", "gotoReEntry", "gotoDispatch", "partyFind", "partyFindCancel" };

    /// <summary>One step: what is done to the open window, given the native window's places.</summary>
    sealed record Step(string Name, Func<Task> Do);

    readonly List<string> fails = new();
    readonly Dictionary<string, Image> native = new();
    readonly Dictionary<string, Vector2> points = new();        // of the native run, for the movie
    string shotDir, only, part;
    HudScene hud;
    QuestTable table;
    Vector2 mouse;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("quest window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("questLog");
    QuestDialogController Log => Field<QuestDialogController>("questLogSide");
    QuestWindow Win => Log?.Native as QuestWindow;

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = (AsDisplayObject)Movie.Host.Entity;
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    /// <summary>A place the native window gives, kept for the movie's run.</summary>
    Vector2 Place(string name, Func<QuestWindow, (double X, double Y)> of)
    {
        if (Win is { } w) { var (x, y) = of(w); points[name] = new Vector2((float)x, (float)y); }
        var p = points[name];
        return At(p.X, p.Y);
    }

    void Send(InputEvent e) => Input.ParseInputEvent(e);
    async Task Move(Vector2 p)
    {
        // twice: the movie's rows that were just made take the mouse with its second move over them
        for (int i = 1; i >= 0; i--)
        {
            var to = p + new Vector2(i, 0);
            GetViewport().WarpMouse(to);
            Send(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - mouse });
            mouse = to;
            await Frames(2);
        }
    }
    void Button(MouseButton b, bool down) => Send(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = down && b == MouseButton.Left ? MouseButtonMask.Left : 0,
    });
    async Task Click(Vector2 p)
    {
        await Move(p);
        Button(MouseButton.Left, true); await Frames(2);
        Button(MouseButton.Left, false); await Frames(2);
    }
    async Task Wheel(int notches)
    {
        for (int i = 0; i < Math.Abs(notches); i++)
        {
            var b = notches > 0 ? MouseButton.WheelDown : MouseButton.WheelUp;
            Button(b, true); Button(b, false);
            await Frames(1);
        }
    }
    Task Away() => Move(new Vector2(3, 3));

    static (double, double) Row(QuestWindow w, int row, double x = 200) => (QuestWindow.ListX + x, QuestWindow.ListY + (row - w.List.First + 0.5) * QuestWindow.RowHeight);
    static int First(QuestWindow w, Func<QuestLogNode, bool> kind)
    {
        for (int i = w.List.First; i < Math.Min(w.RowCount, w.List.First + QuestWindow.ShownRows); i++) if (kind(w.Row(i))) return i;
        return -1;
    }
    void MarkNew() { Log.Log.Pinned.Clear(); Log.Log.Pinned.AddRange(table.Quests.Select(q => (int)q.Id)); }
    static bool Quest(QuestLogNode n) => n.Renderer == QuestWindowState.QuestRow;

    async Task Tab(int tab, int sub)
    {
        await Click(At(QuestWindow.TabX + tab * QuestWindow.TabStep + 60, QuestWindow.TabY + 16));
        await Click(At(QuestWindow.SubX + 60, QuestWindow.SubY + (sub + 0.5) * QuestWindow.SubStep));
        await Away();
    }

    List<Step> Steps()
    {
        var list = new List<Step>();
        void Add(string name, Func<Task> what) => list.Add(new(name, what));
        for (int t = 0; t < 4; t++)
            for (int s = 0; s < 3; s++)
            {
                if (t is 1 or 3 && s == 2) continue;
                int tab = t, sub = s;
                string at = $"tab{t}-{s}";
                Add(at, () => Tab(tab, sub));
                Add(at + "-quest", async () =>
                {
                    int row = Win is { } w ? First(w, Quest) : -1;
                    if (row < 0 && Win != null) { await Click(Place(at + "-chapter", w => Row(w, 0))); }
                    else if (points.ContainsKey(at + "-chapter")) await Click(Place(at + "-chapter", null));
                    await Click(Place(at + "-row", w => Row(w, Math.Max(0, First(w, Quest)))));
                    await Away();
                });
            }
        Add("over-row", async () => { await Tab(0, 1); await Move(Place("over-row", w => Row(w, 3))); });
        Add("over-chapter", () => Move(Place("over-chapter", w => Row(w, Math.Max(0, First(w, n => !Quest(n)))))));
        Add("down-chapter", async () => { Button(MouseButton.Left, true); await Frames(2); });
        Add("chapter-turned", async () => { Button(MouseButton.Left, false); await Frames(2); await Away(); });
        Add("over-box", () => Move(Place("over-box", w => Row(w, First(w, n => Quest(n) && QuestWindowState.CanCheck(n)), QuestWindow.CheckX + 10))));
        Add("list-scrolled", async () => { await Move(Place("list", w => Row(w, w.List.First + 5))); await Wheel(7); await Away(); });
        Add("list-end", async () => { await Move(Place("list", w => Row(w, w.List.First + 5))); await Wheel(200); await Away(); });
        // with nothing chosen the window asks for a quest again, the movie's paper stays empty: the lists are compared with a quest shown
        Add("filter-off", async () => { await Click(At(QuestWindow.FilterX + 11, QuestWindow.FilterY + 11)); await Click(Place("filter-row", w => Row(w, Math.Max(0, First(w, Quest))))); await Away(); });
        // the quests of the shown list just taken: the mark stands after each name, short or long
        Add("new", async () => { MarkNew(); await Tab(1, 1); await Tab(0, 1); });
        Add("new-long", async () => { await Tab(3, 1); });
        Add("new-end", async () => { await Tab(0, 1); Log.Log.Pinned.Clear(); await Tab(1, 1); await Tab(0, 1); await Click(Place("filter-row", w => Row(w, Math.Max(0, First(w, Quest))))); await Away(); });
        Add("over-tab", () => Move(At(QuestWindow.TabX + QuestWindow.TabStep + 60, QuestWindow.TabY + 16)));
        Add("over-sub", () => Move(At(QuestWindow.SubX + 60, QuestWindow.SubY + 15)));
        Add("over-close", () => Move(At(1017, 30)));
        Add("options", async () => { await Click(At(1018, 74)); await Away(); });
        Add("options-box", async () => { await Click(At(850, 119)); await Seconds(0.3); });
        Add("options-closed", async () => { await Click(At(909, 215)); await Away(); });
        var picks = Picks().ToList();
        Add("picks", async () =>
        {
            Log.Log.State = new QuestShotState(table, PlayerLevel, picks.Select(p => p.Item2).Distinct());
            await Tab(1, 1); await Tab(0, 1);
            await Click(Place("first-row", w => Row(w, Math.Max(0, First(w, Quest)))));   // the movie's hint goes with the first press
            await Away();
        });
        foreach (var (name, id) in picks)
        {
            Add(name, async () => { Log.SelectQuest(id); await Seconds(0.2); await Away(); });
            Add(name + "-end", async () => { await Move(At(800, 400)); await Wheel(60); await Away(); });
            if (name == "items") Add("over-item", () => Move(Place("item", w =>
            {
                for (int y = 210; y < 560; y += 6) if (w.HitTest(650, y).Part is QuestSpot.Reward or QuestSpot.Goal) return (650, y);
                return (650, 500);
            })));
            if (name == "story") Add("over-action", () => Move(Place("action", w => (w.ActionX(0) + 50, QuestWindow.ActionY + 20))));
        }
        return only == null ? list : list.Where(s => s.Name.Contains(only)).ToList();
    }

    /// <summary>Quests that show each kind of content the pane has: the first of the table with it.</summary>
    IEnumerable<(string, int)> Picks()
    {
        var all = table.Quests.Where(q => table.ChapterText(q.Chapter) != null).OrderBy(q => q.Id).ToList();
        (string, Func<QuestData, bool>)[] kinds =
        {
            ("karma", q => q.Complete.Karma > 0), ("lu", q => q.Complete.Lu > 0), ("guild", q => q.Complete.GuildFund > 0), ("fame", q => q.Complete.UseMainFamePoint > 0),
            ("goals", q => q.Conditions.Count >= 3),
        };
        foreach (var (name, has) in kinds) if (all.FirstOrDefault(has) is { } q) yield return (name, q.Id);
        if (all.MaxBy(q => q.Complete.ChoiceRewards.Count) is { } items) yield return ("items", items.Id);
        if (all.MaxBy(q => QuestDetail.QuestStory(Log.Log, q, Log.Detail).Length) is { } story) yield return ("story", story.Id);
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            if (args[i] == "--only") only = args[i + 1];
            if (args[i] == "--part") part = args[i + 1];
        }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("quest window: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<Ms2.Ui.UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        CharacterFolder.Shot = new CharacterFolder(1, 2);
        CharacterFolder.Shot.Delete("QuestDialog.xml");
        table = (QuestTable)Call("SessionQuestTable");
        for (int i = 0; i < 1200 && !Ms2Godot.Field.LoadComplete; i++) await Frames(1);
        await Frames(5);
        Check(Field<object>("questArt") == null && Field<object>("questArtStarted") == null, "the field load makes none of the journal's pictures, its first open does");
        // the field moves behind the frame's edges, which are half transparent
        GetViewport().Disable3D = true;
        bool was = Settings.OriginalInventory;
        int text = Settings.TextSize;
        try
        {
            if (part != null) Settings.OriginalInventory = false;
            foreach (string p in part?.Split(',') ?? Array.Empty<string>())
            {
                ulong from = Time.GetTicksMsec();
                switch (p)
                {
                    case "align": await CheckAlign(); break;
                    case "texts": await CheckTexts(); break;
                    case "life": await CheckLife(); break;
                    case "search": await CheckSearch(); break;
                    case "cost": await CheckCost(); break;
                    default: Check(false, "no part " + p); break;
                }
                GD.Print($"quest window: part {p} took {(Time.GetTicksMsec() - from) / 1000.0:F0} s");
            }
            if (part != null) return;
            foreach (bool original in new[] { false, true })
            {
                Settings.OriginalInventory = original;
                await Walk(original);
            }
        }
        finally { (Settings.OriginalInventory, Settings.TextSize) = (was, text); }
    }

    /// <summary>The journal opened with the same quests, open chapters and options each time.</summary>
    async Task OpenFresh(bool original)
    {
        CharacterFolder.Shot.Delete("QuestDialog.xml");
        Log?.Log.ClearFlags();
        typeof(HudScene).GetField("questLogSide", Private)!.SetValue(hud, null);
        (GameOptions.Etc.DisplayEpicQuest, GameOptions.Etc.DisplayWorldQuestV2, GameOptions.Etc.DisplayRepeatQuest) = (true, true, true);
        Call("OpenQuestLog", 0); await Frames(5);
        Log.Log.State = QuestShotState.Played(table, PlayerLevel);
        Log.Detail.Buttons = (_, q) => EveryButton.Skip(q.Id % 7).Take(q.Id % 4).ToArray();
        (Log.OpenTab, Log.OpenSubTab) = (0, 1);
        ulong t = Time.GetTicksUsec();
        Call("OpenQuestLog", 0);
        GD.Print($"quest window: {(original ? "original" : "native")} open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        await Seconds(1);
    }

    async Task CloseWindow() { await Click(At(1017, 30)); await Seconds(0.6); }

    async Task Walk(bool original)
    {
        string kind = original ? "original" : "native";
        await OpenFresh(original);
        Check(Movie != null && Log is { IsClosed: false }, kind + " opens");
        Check(Win == null == original, "the window is the " + kind + " one");
        foreach (var step in Steps())
        {
            await step.Do();
            await Seconds(0.45);
            await Take(step.Name, original);
        }
        await CloseWindow();
        Check(Movie == null, "the close button closes the " + kind + " one");
    }

    async Task Take(string name, bool original)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        Vector2 from = At(-8, -8), to = At(QuestWindow.Width + 8, QuestWindow.Height + 8);
        var rect = new Rect2I((Vector2I)from.Round(), (Vector2I)(to - from).Round()).Intersection(new Rect2I(Vector2I.Zero, all.GetSize()));
        var image = all.GetRegion(rect);
        image.Convert(Image.Format.Rgb8);
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{name}-{(original ? "original" : "native")}.png"));
        if (!original) { native[name] = image; return; }
        if (!native.TryGetValue(name, out var own)) return;
        Compare(name, own, image, (to.X - from.X) / (QuestWindow.Width + 16));
        image.Dispose();
    }

    /// <summary>Counts the pixels that differ, and lists where: blocks of 16 units that touch are one place.</summary>
    void Compare(string name, Image a, Image b, double scale)
    {
        if (a.GetSize() != b.GetSize()) { Check(false, $"{name}: sizes {a.GetSize()} {b.GetSize()}"); return; }
        byte[] x = a.GetData(), y = b.GetData();
        int w = a.GetWidth(), h = a.GetHeight(), n = 0, cell = Math.Max(4, (int)(16 * scale)), cw = w / cell + 1, ch = h / cell + 1;
        var cells = new int[cw * ch];
        var labels = Labels(name).ToArray();
        using var diff = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        for (int i = 0, p = 0; i < w * h; i++, p += 3)
        {
            int d = Math.Max(Math.Abs(x[p] - y[p]), Math.Max(Math.Abs(x[p + 1] - y[p + 1]), Math.Abs(x[p + 2] - y[p + 2])));
            if (shotDir != null && d > 4) diff.SetPixel(i % w, i / w, new Color(d / 255f * 2, d > Level ? 1 : 0.2f, 0));
            // the light that runs along the title bar is at another place each time
            if (d <= Level || i / w < 62 * scale) continue;
            var at = new Vector2((float)(i % w / scale - 8), (float)(i / w / scale - 8));
            if (labels.Any(r => r.HasPoint(at))) continue;
            n++;
            cells[i / w / cell * cw + i % w / cell]++;
        }
        var places = new List<string>();
        for (int c = 0; c < cells.Length; c++)
        {
            if (cells[c] == 0) continue;
            int left = c % cw, right = left, top = c / cw, bottom = top, count = 0;
            var open = new Stack<int>();
            open.Push(c);
            while (open.TryPop(out int k))
            {
                if (cells[k] == 0) continue;
                count += cells[k];
                cells[k] = 0;
                int cx = k % cw, cy = k / cw;
                (left, right, top, bottom) = (Math.Min(left, cx), Math.Max(right, cx), Math.Min(top, cy), Math.Max(bottom, cy));
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (cx + dx >= 0 && cx + dx < cw && cy + dy >= 0 && cy + dy < ch) open.Push((cy + dy) * cw + cx + dx);
            }
            double Unit(int v) => Math.Round(v * cell / scale - 8);
            places.Add($"{Unit(left)},{Unit(top)}..{Unit(right + 1)},{Unit(bottom + 1)}:{count}");
        }
        if (n > 0 && shotDir != null) diff.SavePng(Path.Combine(shotDir, name + "-diff.png"));
        GD.Print($"quest window {name}: {n} pixels differ {string.Join(" ", places.Take(12))}");
        Check(n <= Meant.GetValueOrDefault(name, Allowed) * w * h, $"{name}: {n} of {w * h} pixels differ");
    }
}
