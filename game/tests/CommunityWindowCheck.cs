using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/community_window.tscn; args after `--`: --size WxH, --shot-dir DIR, --only TEXT for the steps whose name
/// has it, --part LIST of steps, align, texts, reopen, sounds; without it steps): the friends window and its small question window of a
/// HudScene without a session, opened natively and as the original's movie one after the other and taken through the same steps with real mouse events. After each step both are compared pixel by pixel; the
/// parts that differ are listed with their places. Quits with 0 when every step holds.
/// </summary>
public partial class CommunityWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1920, 1080);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new Ms2.Formats.Options.WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CommunityWindowDriver { Name = "CommunityWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class CommunityWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    /// <summary>A pixel differs when a channel does by more than this; the share of a window's pixels that may.</summary>
    const int Level = 24;
    const double Allowed = 0.003;
    /// <summary>Steps where the two windows are meant to differ. The original asks for the trophies' tooltip and never shows it.</summary>
    static readonly Dictionary<string, double> Meant = new() { ["over-trophy"] = 0.04 };
    /// <summary>The list's frame ends here in a soft edge the world and the hud show through, which move between the two pictures.</summary>
    const int EdgeLeft = 4, EdgeBottom = 832;

    sealed record Step(string Name, Func<Task> Do, bool Question = false);

    readonly List<string> fails = new();
    readonly Dictionary<string, Image> native = new();
    string shotDir, only, parts = "steps";
    HudScene hud;
    bool gms2;
    Vector2 mouse;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("community window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("communityMovie");
    MovieDialog QuestionMovie => Field<MovieDialog>("communityQueryMovie");
    CommunityController List => Field<CommunityController>("community");
    // the buttons of a question without a warning
    static readonly ChatRect QuestionOk = new(73, 176, 106, 42), QuestionCancel = new(179, 176, 106, 42);
    CommunityQueryController Question => Field<CommunityQueryController>("communityQuery");

    /// <summary>A window as wide as this data's, for the places of its parts.</summary>
    CommunityWindow plan;

    static Vector2 At(MovieDialog movie, double x, double y)
    {
        var e = (AsDisplayObject)movie.Host.Entity;
        return movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }
    Vector2 At(double x, double y) => At(Movie, x, y);
    static (double, double) Middle(ChatRect r) => (r.X + r.W / 2, r.Y + r.H / 2);
    Vector2 At(ChatRect r) { var (x, y) = Middle(r); return At(x, y); }
    Vector2 InRow(int row, ChatRect r) { var (x, y) = plan.RowAt(row); var (mx, my) = Middle(r); return At(x + mx, y + my); }
    Vector2 Ask(ChatRect r) { var (x, y) = Middle(r); return At(QuestionMovie, x, y); }

    async Task Move(Vector2 p)
    {
        // twice: the movie's rows that were just made take the mouse with its second move over them
        for (int i = 1; i >= 0; i--)
        {
            var to = p + new Vector2(i, 0);
            GetViewport().WarpMouse(to);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - mouse });
            mouse = to;
            await Frames(2);
        }
    }
    void Button(MouseButton b, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = down && b == MouseButton.Left ? MouseButtonMask.Left : 0,
    });
    async Task Down(Vector2 p) { await Move(p); Button(MouseButton.Left, true); await Frames(2); }
    async Task Up() { Button(MouseButton.Left, false); await Frames(2); }
    async Task Click(Vector2 p) { await Down(p); await Up(); }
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

    async Task Tab(int tab) { await Click(At(plan.TabRect(tab))); plan.Model.SelectTab(tab); await Away(); }

    async Task Ask(int question)
    {
        bool memo = question is 4 or 5;
        long id = question == 4 ? 401 : 900401;
        await CloseQuestion();
        if (memo) ((CommunityQueryController)Call("CommunityQuery")).OnQuery(0, question, question == 4 ? "BlockedOne" : "Visitor0", id.ToString(), "");
        else ((CommunityQueryController)Call("CommunityQuery")).OnQuery(0, question);
        await Seconds(0.3);
        if (QuestionMovie?.Host.Entity is AsDisplayObject e) GD.Print($"community window: question {question} stands at {e.x},{e.y}, centred by {Question?.Native?.CentredSize}");
        Check(Question?.Native == null == Settings.OriginalInventory, $"question {question} is of the kind that was chosen");
        await Away();
    }

    /// <summary>The drawn question's box has the keys from the start, the original's after a click: without them the two look the same.</summary>
    void LeaveBoxes()
    {
        if (Question?.Native != null) QuestionMovie.Host.Player.SetFocus(null, null);
    }

    // the marks stand behind texts: where, only the drawn window tells
    readonly Dictionary<string, ChatRect> marks = new();
    ChatRect Seen(string name, Func<CommunityWindow, ChatRect> where)
    {
        if (!Settings.OriginalInventory && Movie.FindChildren("*", "", true, false).OfType<Ms2Godot.Ui.Native.CommunityCanvas>().FirstOrDefault() is { } canvas)
            marks[name] = where((CommunityWindow)typeof(Ms2Godot.Ui.Native.CommunityCanvas).GetField("win", Private)!.GetValue(canvas));
        Check(marks.ContainsKey(name), "the drawn window says where the " + name + " stands");
        return marks.GetValueOrDefault(name);
    }
    ChatRect Cup() => Seen("cup", w => w.TrophyRect(0) with { W = 40 });
    ChatRect NearMark() => Seen("friend mark", w => w.FriendRect(2));
    ChatRect PartyMark() => Seen("party mark", w => w.PartyRect(1));

    /// <summary>What the tooltip layer shows, with its place in the window.</summary>
    void SayTooltips(string step, string kind)
    {
        if (UiHost.Tooltips is not TooltipController t || Movie == null) return;
        var root = At(0, 0);
        foreach (object id in t.Open)
            if (t.TooltipById(id) is { } tip)
            {
                var spot = typeof(TooltipController).GetMethod("Spot", Private)!.Invoke(t, new object[] { tip });
                GD.Print($"community window tooltip {step} {kind}: {spot} size {tip.width:F0}x{tip.height:F0} shown {tip.visible}, window at {((AsDisplayObject)Movie.Host.Entity).x},{((AsDisplayObject)Movie.Host.Entity).y}");
            }
    }

    static IEnumerable<AsDisplayObject> Below(AsDisplayObject o)
    {
        yield return o;
        if (o is AsContainer c)
            for (int i = 0; i < c.numChildren; i++)
                if (c.getChildAt(i) is { } child)
                    foreach (var x in Below(child)) yield return x;
    }

    static string Told(AsDisplayObject root, AsDisplayObject o)
    {
        var b = o.GetBounds(root);
        string s = $"{o.GetType().Name} {o.name} {b} a={o.alpha:F2} vis={o.visible}";
        if (o is AsMovieClip m) s += $" frame={m.currentFrame} {m.currentLabel} mouse={m.mouseEnabled}/{m.mouseChildren} on={m.enabled}";
        if (o is AsTextField t) s += $" '{t.text}' max={t.maxChars} sel={t.selectionBeginIndex}..{t.selectionEndIndex} h={t.textHeight:F1} {t.type} color={t.textColor:x}";
        return s;
    }

    async Task ProbeQuestions()
    {
        foreach (int q in new[] { 1, 2, 4 })
        {
            await Ask(q);
            var root = (AsDisplayObject)QuestionMovie.Host.Entity;
            GD.Print($"community window probe ask{q} at {root.x},{root.y} focus {(root.stage.focus as AsDisplayObject)?.name} of {(root.stage.focus as AsDisplayObject)?.parent?.name}");
            foreach (var o in Below(root)) if (o is AsTextField or AsMovieClip) GD.Print($"community window probe ask{q} " + Told(root, o));
        }
    }

    void ProbePlaces(int tab)
    {
        if (typeof(MovieDialog).GetField("native", Private)?.GetValue(Movie) is CommunityWindowHost { Window: { } w })
        {
            for (int i = 0; i < 4; i++) GD.Print($"probe native tab{tab} row{i} trophy {w.TrophyRect(i).X:0.###} friend {w.FriendRect(i).X:0.###} party {w.PartyRect(i).X:0.###}");
            return;
        }
        var root = (AsDisplayObject)Movie.Host.Entity;
        foreach (var o in Below(root))
            if (o.name is "m_textCount" or "m_trophy" or "m_iconBuddy" or "m_iconParty" or "m_charinfo" or "m_name" && o.visible)
                GD.Print($"probe movie tab{tab} {o.parent?.y} {o.name} x {o.x:0.###} y {o.y:0.###} {(o is AsTextField tf ? $"wide {tf.textWidth:0.###} field {tf.width:0.###} line {tf.getLineMetrics(0).x:0.###} {tf.htmlText}" : "")}");
    }

    List<Step> Steps()
    {
        var list = new List<Step>();
        void Add(string name, Func<Task> what) => list.Add(new(name, what));
        int tabs = gms2 ? 4 : 5;
        for (int t = 0; t < tabs; t++)
        {
            int tab = t;
            Add("tab" + t, () => Tab(tab));
            Add($"tab{t}-end", async () => { await Move(InRow(3, new(200, 40, 10, 10))); await Wheel(60); await Away(); });
        }
        Add("over-tab", () => Move(At(plan.TabRect(1))));
        Add("over-add", async () => { await Tab(1); await Move(At(plan.Add)); });
        Add("over-close", () => Move(At(plan.Close)));
        Add("over-visit", () => Move(InRow(0, plan.VisitRect(false))));
        Add("over-trophy", () => Move(InRow(0, Cup())));
        Add("over-mark", async () => { await Tab(0); await Move(InRow(2, NearMark())); });
        Add("over-party", async () => { await Tab(1); await Move(InRow(1, PartyMark())); });
        Add("over-row", () => Move(InRow(0, new(150, 60, 10, 10))));
        Add("over-up", () => Move(At(plan.ScrollRect.X + 12, plan.ScrollRect.Y + 12)));
        Add("down-add", () => Down(At(plan.Add)));
        Add("up-away", async () => { await Move(new Vector2(3, 3)); await Up(); });
        Add("over-accept", async () => { await Tab(2); await Move(InRow(0, plan.AcceptRect)); });
        Add("over-decline", () => Move(InRow(0, plan.DeclineRect)));
        Add("over-note", async () => { await Tab(3); await Move(InRow(0, plan.MemoRect)); });
        Add("note", async () => { await Click(InRow(0, plan.MemoRect)); await Away(); });
        Add("note-left", async () => { await Click(At(300, 30)); await Away(); });
        return list;
    }

    List<Step> Questions()
    {
        var list = new List<Step>();
        foreach (int q in gms2 ? new[] { 4, 2, 1 } : new[] { 3, 4, 5, 2, 1 })
        {
            int question = q;
            list.Add(new("ask" + q, async () => { await Ask(question); LeaveBoxes(); await Seconds(0.3); }, true));
        }
        list.Add(new("ask-over-ok", () => Move(Ask(QuestionOk)), true));
        list.Add(new("ask-over-cancel", () => Move(Ask(QuestionCancel)), true));
        return list;
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            if (args[i] == "--only") only = args[i + 1];
            if (args[i] == "--part") parts = args[i + 1];
        }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("community window: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && !Ms2Godot.Field.LoadComplete; i++) await Frames(1);
        await Seconds(1);
        GetViewport().Disable3D = true;     // the field moves behind the frame's edges, which are half transparent
        gms2 = (bool)Call("Gms2Community");
        plan = new CommunityWindow(!gms2);
        Fill(hud, gms2);
        bool was = Settings.OriginalInventory;
        int textSize = Settings.TextSize;
        try
        {
            foreach (string part in parts.Split(','))
            {
                Settings.OriginalInventory = false;
                switch (part)
                {
                    case "align": await CheckAlign(); break;
                    case "texts": await CheckTexts(); break;
                    case "reopen": await CheckReopen(); break;
                    case "sounds": await CheckSounds(); break;
                    default:
                        foreach (bool original in new[] { false, true })
                        {
                            Settings.OriginalInventory = original;
                            await Walk(original);
                        }
                        break;
                }
            }
        }
        finally { (Settings.OriginalInventory, Settings.TextSize) = (was, textSize); }
    }

    /// <summary>Eight players of each kind: short and long names, with and without a home, a message, trophies, a place.</summary>
    internal static void Fill(HudScene hud, bool gms2)
    {
        var book = (BuddyBook)typeof(HudScene).GetMethod("CommunityBook", Private)!.Invoke(hud, null);
        var homes = (HomeBlockBook)typeof(HudScene).GetMethod("HomeBlocks", Private)!.Invoke(hud, null);
        book.Clear();
        homes.Clear();
        for (int kind = 1; kind <= 3; kind++)
            for (int i = 0; i < 8; i++)
            {
                bool odd = i % 2 == 1;
                book.Add(new BuddyInfo
                {
                    Id = kind * 100 + 100 + i + 1, CharacterId = kind * 1000 + i + 1, AccountId = kind * 1000 + i + 1,
                    Name = kind == 3 && i == 0 ? "BlockedOne" : i == 5 ? $"player{kind}{i}" : i == 4 ? $"Alba{kind}" : i == 2 ? "WWWWWWWWWWWW" : $"Player{kind}{i}", Level = 10 + i * 12, JobCode = 10, Channel = i + 1,
                    MapId = 2000062, Received = kind == 2, Blocked = kind == 3, Waiting = kind == 1 && i is 1 or 5 && kind == 1, Online = kind == 1 && i is not (3 or 6), Away = i == 4,
                    Message = kind == 2 ? odd ? "Hello! Shall we play together some day? I am here each evening and at the weekend." : "Hi" : "",
                    TodayMemo = i == 0 ? "A short note" : i == 2 ? "A note that is as long as a player may write one, and a little more" : "",
                    Memo = kind == 3 ? i == 1 ? "" : i == 2 ? "He took the item and left the party, twice in one day and then again" : "Bad words" : "",
                    HomeMapId = odd ? 0 : 62000000, HomePlot = odd ? 0 : 12, HomeName = odd ? "" : "The house on the hill",
                    Trophy = (i * 100, i * 20, i * 3),
                });
            }
        if (!gms2) homes.Apply(new HomeBlockPacket.List(Enumerable.Range(0, 3).Select(i =>
            new HomeBlockEntry(900401 + i, 9100 + i, 9200 + i, "Visitor" + i, (ushort)(20 + i), 10, 10, "", i == 1 ? "" : "A noisy visitor")).ToArray()));
    }

    internal static IEnumerable<NearbyPlayer> Nearby() => Enumerable.Range(0, 8).Select(i => new NearbyPlayer(i == 3 ? 1001 : 7000 + i, i == 2 ? "WWWWWWWWWWWW" : "Nearby" + i, "", 5 + i * 9,
        10, i % 2 == 0 ? "The house on the hill" : "", i == 1 ? "Looking for friends" : "", (i * 50, i * 7, i)));

    /// <summary>Opens the window for the first time and closes it, with the players of this check around.</summary>
    async Task Prepare()
    {
        typeof(HudScene).GetField("community", Private)!.SetValue(hud, null);
        Call("ToggleCommunity"); await Frames(3);
        List.NearbyPlayers = Nearby;
        List.SelfCharacterId = () => 1005;
        List.IsPartyMember = id => id is 1001 or 1003 or 7001;
        Call("ToggleCommunity"); await Seconds(0.6);
    }

    async Task Walk(bool original)
    {
        string kind = original ? "original" : "native";
        await Prepare();
        List.SetTab(0);
        ulong t = Time.GetTicksUsec();
        Call("ToggleCommunity");
        GD.Print($"community window: {kind} open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        await Seconds(0.8);
        Check(Movie != null && List is { IsClosed: false }, kind + " opens");
        GD.Print($"community window: {kind} stands at {((AsDisplayObject)Movie!.Host.Entity).x},{((AsDisplayObject)Movie.Host.Entity).y}, centred by {List.Native?.CentredSize}");
        Check(List.Native == null == original, "the window is the " + kind + " one");
        if (OS.GetCmdlineUserArgs().Contains("--probe")) for (int i = 0; i < 4; i++) { await Tab(i); await Frames(10); ProbePlaces(i); }
        ulong begun = Time.GetTicksMsec();
        foreach (var step in Steps().Concat(Questions()))
        {
            if (step.Question && List is { IsClosed: false }) { await Click(At(plan.Close)); await Seconds(0.6); Check(Movie == null, "the close button closes the " + kind + " one"); }
            if (only != null && !step.Name.Contains(only)) continue;
            await step.Do();
            await Seconds(0.25);
            if (step.Name.StartsWith("over") || step.Name.StartsWith("note"))
            {
                await Seconds(0.4);     // a tooltip comes in slowly, on a busy machine more so
                SayTooltips(step.Name, kind);
            }
            await Take(step, original);
        }
        if (original && OS.GetCmdlineUserArgs().Contains("--probe")) await ProbeQuestions();
        await CloseQuestion();
        GD.Print($"community window: {kind} steps took {(Time.GetTicksMsec() - begun) / 1000.0:F0} s");
    }

    async Task CloseQuestion()
    {
        if (Question is { IsClosed: false } q) q.Close();
        for (int i = 0; i < 60 && QuestionMovie != null; i++) await Frames(1);
    }

    async Task Take(Step step, bool original)
    {
        var movie = step.Question ? QuestionMovie : Movie;
        if (movie == null) { Check(false, $"{step.Name}: no window, original {original}"); return; }
        // the light around a note that is written comes and goes: the movie is met where it stands as in the native picture
        if (original && step.Name == "note" && native.TryGetValue(step.Name, out var met))
            for (int i = 0; i < PulseFrames; i++)
            {
                using var now = (await Picture(step, movie)).Image;
                if (Different(step, met, now, 1).Count <= Allowed * met.GetWidth() * met.GetHeight()) break;
            }
        var (image, scale) = await Picture(step, movie);
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{step.Name}-{(original ? "original" : "native")}.png"));
        if (!original) { native[step.Name] = image; return; }
        if (native.TryGetValue(step.Name, out var own)) Compare(step, own, image, scale);
        image.Dispose();
    }

    const int PulseFrames = 90;

    /// <summary>The window as it is on the screen with 8 units around it, and how many pixels a unit has.</summary>
    async Task<(Image Image, double Scale)> Picture(Step step, MovieDialog movie)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        double w = step.Question ? 361 : plan.Width, h = step.Question ? 290 : CommunityWindow.Height;
        Vector2 from = At(movie, -8, -8), to = At(movie, w + 8, h + 8);
        var rect = new Rect2I((Vector2I)from.Round(), (Vector2I)(to - from).Round()).Intersection(new Rect2I(Vector2I.Zero, all.GetSize()));
        var image = all.GetRegion(rect);
        image.Convert(Image.Format.Rgb8);
        return (image, (to.X - from.X) / (w + 16));
    }

    /// <summary>The pixels that differ, counted, and how many each cell of <paramref name="cell"/> pixels has.</summary>
    (int Count, int[] Cells) Different(Step step, Image a, Image b, double scale, int cell = 16)
    {
        byte[] x = a.GetData(), y = b.GetData();
        int w = a.GetWidth(), h = a.GetHeight(), n = 0, cw = w / cell + 1, ch = h / cell + 1;
        var cells = new int[cw * ch];
        double left = (8 + EdgeLeft) * scale, right = (8 + plan.Width - EdgeLeft) * scale, bottom = (8 + EdgeBottom) * scale;
        for (int i = 0, p = 0; i < w * h; i++, p += 3)
        {
            // the light that runs along the title bar is at another place each time
            if (!step.Question && (i / w < 62 * scale || i / w >= bottom || i % w < left || i % w >= right)) continue;
            if (Math.Max(Math.Abs(x[p] - y[p]), Math.Max(Math.Abs(x[p + 1] - y[p + 1]), Math.Abs(x[p + 2] - y[p + 2]))) <= Level) continue;
            n++;
            cells[i / w / cell * cw + i % w / cell]++;
        }
        return (n, cells);
    }

    /// <summary>Counts the pixels that differ, and lists where: blocks of 16 units that touch are one place.</summary>
    void Compare(Step step, Image a, Image b, double scale)
    {
        string name = step.Name;
        if (a.GetSize() != b.GetSize()) { Check(false, $"{name}: sizes {a.GetSize()} {b.GetSize()}"); return; }
        int w = a.GetWidth(), h = a.GetHeight(), cell = Math.Max(4, (int)(16 * scale)), cw = w / cell + 1, ch = h / cell + 1;
        var (n, cells) = Different(step, a, b, scale, cell);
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
        GD.Print($"community window {name}: {n} pixels differ {string.Join(" ", places.Take(12))}");
        Check(n <= Meant.GetValueOrDefault(name, Allowed) * w * h, $"{name}: {n} of {w * h} pixels differ");
    }
}
