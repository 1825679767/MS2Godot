using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The chat window drawn natively beside the movie's (res://tests/chat_look.tscn): the offline HUD's first chat window gets the same
/// lines, tabs, mouse and typed text in both modes. <c>-- --out DIR</c> gets a picture per case (the movie's, ours, the difference),
/// <c>--only a,b</c> runs those cases, <c>--allow N</c> is how many pixels of a case may differ clearly, <c>--dump</c> prints the
/// movie's objects and both sides' text lines, <c>--groupchat-fixture</c> adds the group chats' windows and bar. Without
/// <c>--allow</c> the bar has to be the same and a window full of text may differ in 1100 pixels: the movie puts every glyph on
/// its own fraction of a pixel, ours a line's glyphs on the painter's, so edges are up to half a pixel apart. Quits
/// with 1 when more differ, when a switch of the mode loses the window's tabs or lines, or when the native window was refused.
/// </summary>
public partial class ChatLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ChatLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class ChatLookDriver : Node
{
    const int TextEdges = 1100;

    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o.GetType().GetField(name, Private)?.GetValue(o);
    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    static bool Asked(string name) => Arg("--only") is not { } only || only.Split(',').Contains(name);

    void Fail(string what) { failures++; GD.Print("chat look: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    /// <summary>The movie's own moves (a list that unfolds, a pulse) end by time, not by frames.</summary>
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"chat look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    (MovieDialog Movie, MessengerController Side) First => ((List<(MovieDialog Movie, MessengerController Side)>)Get(hud, "messengers"))[0];

    /// <summary>The dialog looked at: the chat window, a group chat's window or their bar.</summary>
    Func<MovieDialog> looked;
    MovieDialog Looked => looked?.Invoke() ?? First.Movie;
    List<(MovieDialog Movie, GroupMessengerController Side)> Groups => (List<(MovieDialog, GroupMessengerController)>)Get(hud, "groupWindows");
    GroupMessengerBrowserController GroupBar => (GroupMessengerBrowserController)Get(hud, "groupBrowser");

    async Task Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        if ((First.Side.Native == null) != classic) Fail($"the mode did not change (original {classic})");
        if ((GroupBar.Native == null) != classic || Groups.Any(g => (g.Side.Native == null) != classic)) Fail($"the group chats' mode did not change (original {classic})");
        await Frames(5);
    }

    // ---- the mouse and the keyboard, by the window's own places

    void At(double x, double y)
    {
        var (sx, sy) = ((AsDisplayObject)Looked.Host.Entity).LocalToGlobal(x, y);
        Looked.Player.MouseMove(sx, sy);
    }

    async Task Click(double x, double y)
    {
        At(x, y);
        await Frames(2);
        Looked.Player.MouseButton(true);
        await Frames(2);
        Looked.Player.MouseButton(false);
        await Frames(2);
    }

    // ---- the pictures

    int above = 60;   // the lists over the window

    /// <summary>The window's part of the screen, with room above and beside it.</summary>
    Rect2I Part()
    {
        var m = Looked;
        var e = (AsDisplayObject)m.Host.Entity;
        var (x, y) = e.LocalToGlobal(0, 0);
        var t = m.View.GetGlobalTransformWithCanvas();
        var from = t * new Vector2((float)x - 8, (float)y - above);
        var to = t * new Vector2((float)(x + width + 12), (float)(y + height + 8));
        return new Rect2I((Vector2I)from, (Vector2I)(to - from)).Intersection(new Rect2I(Vector2I.Zero, GetWindow().Size));
    }

    /// <summary>The rest of the interface blinks and changes by itself.</summary>
    void Alone()
    {
        Node own = Looked.View;
        while (own.GetParent() is { } over && own != hud)
        {
            foreach (var n in over.GetChildren())
                if (n != own && n != fill && n is CanvasItem item && item.Modulate.A > 0) item.Modulate = Colors.Transparent;
                else if (n != own && n is CanvasLayer layer) layer.Visible = false;
            own = over;
        }
    }

    Rect2I part;
    ColorRect fill;
    double width, height;

    async Task<Image> Drawn(bool classic)
    {
        Alone();
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        if (classic) part = Part();
        var cut = all.GetRegion(part);
        cut.Convert(Image.Format.Rgb8);
        return cut;
    }

    static (int Apart, Image Picture) Compare(Image a, Image b)
    {
        var size = a.GetSize();
        byte[] p = a.GetData(), q = b.GetData(), d = new byte[p.Length];
        int apart = 0;
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            int most = 0;
            for (int k = 0; k < 3; k++)
            {
                int by = Math.Abs(p[i + k] - q[i + k]);
                most = Math.Max(most, by);
                d[i + k] = (byte)Math.Min(255, by * 3);
            }
            if (most > 32) apart++;
        }
        using var diff = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, d);
        var sheet = Image.CreateEmpty(size.X, size.Y * 3 + 8, false, Image.Format.Rgb8);
        sheet.Fill(Colors.Magenta);
        var whole = new Rect2I(Vector2I.Zero, size);
        sheet.BlitRect(a, whole, Vector2I.Zero);
        sheet.BlitRect(b, whole, new Vector2I(0, size.Y + 4));
        sheet.BlitRect(diff, whole, new Vector2I(0, size.Y * 2 + 8));
        return (apart, sheet);
    }

    void Lines(int from, int count)
    {
        var log = First.Side.Browser;
        for (int i = from; i < from + count; i++)
        {
            log.AddSystemLine("Line " + i + (i % 4 == 0 ? ", long enough to go on in a second line of the window whatever its width is, or nearly so." : " of the log."), i % 5 == 0 ? TalkKind.SystemNotice : TalkKind.Item);
            int type = (i % 7) switch { 1 => 7, 2 => 8, 3 => 0xb, 4 => 0xc, 5 => 4, _ => 0 };
            log.OnUserChat(new Ms2.Net.Packets.ChatMessage(0, 0, "Hero", false, 0, "Hello " + i, type, false, 0, "", 0, 11000001, 0));
        }
    }

    /// <summary>One state of the window in both modes, reached by the same steps.</summary>
    async Task Case(string name, Func<Task> steps, Func<Task> back = null)
    {
        if (!Asked(name)) return;
        var seen = new List<Image>();
        foreach (bool classic in new[] { true, false })
        {
            await Mode(classic);
            At(-300, -300);
            await steps();
            await Seconds(0.6);
            if (classic && OS.GetCmdlineUserArgs().Contains("--dump")) Dump(name, Looked.Host.Player.Stage, "", 1);      // its open lists lie beside the window
            if (OS.GetCmdlineUserArgs().Contains("--dump")) Lines(name, classic);
            seen.Add(await Drawn(classic));
            GD.Print($"chat look: {name} original {classic}: typing {First.Side.InputActive}");
            if (back != null) await back();
        }
        int allow = int.TryParse(Arg("--allow"), out int n) ? n : name.StartsWith("bar") ? 0 : TextEdges;
        var (apart, picture) = Compare(seen[0], seen[1]);
        GD.Print($"chat look: {name}: {apart} pixels differ clearly of {seen[0].GetWidth()}x{seen[0].GetHeight()}");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
        foreach (var i in seen) i.Dispose();
    }

    /// <summary>Where the log's lines stand in the window's units, in the movie's label and in ours.</summary>
    void Lines(string name, bool classic)
    {
        if (classic)
        {
            static IEnumerable<TextNode> Texts(Node n) => (n is TextNode t ? [t] : Enumerable.Empty<TextNode>()).Concat(n.GetChildren().SelectMany(Texts));
            if (Texts(Looked).MaxBy(t => t.Text.Length) is not { } log) return;
            float k = log.Label.Scale.Y;
            var ls = log.Label.LabelSettings;
            GD.Print($"chat lines: {name} movie by line {log.FaceByLine} scale {k:0.###} label {log.Label.Position.Y:0.##} spacing {ls.LineSpacing:0.###} shadow {ls.ShadowSize} "
                + $"{ls.ShadowColor.A:0.##} tops {string.Join(" ", log.ShownLines().Select(l => $"{l.Top * k:0.00}/{l.Baseline * k:0.00}"))}");
            return;
        }
        if (First.Side.Native is not ChatWindow { Log: var list }) return;
        double y = list.FirstOffset;
        var tops = new List<string>();
        for (int i = list.FirstEntry; i < list.Count && y < list.Room; y += list[i].Advance, i++)
            if (list[i] is Ui.Native.RichText b) foreach (var l in b.Lines) tops.Add($"{y + l.Top:0.00}/{y + l.Baseline:0.00}+{l.Drop:0.00}");
        GD.Print($"chat lines: {name} ours offset {list.FirstOffset:0.00} room {list.Room:0.0} tops {string.Join(" ", tops)}");
    }

    /// <summary>What the movie shows in a case: places, how opaque, texts.</summary>
    static void Dump(string name, object o, string path, double alpha)
    {
        if (o is not AsDisplayObject d || !d.visible) return;
        alpha *= d.alpha;
        path += "/" + d.name;
        var (x, y) = d.LocalToGlobal(0, 0);
        string at = $"chat dump: {name} {path} {x:0.#},{y:0.#} {d.width:0.#}x{d.height:0.#} alpha {alpha:0.##}";
        if (d is AsMovieClip m) at += $" frame {m.currentFrame}";
        if (d is AsTextField t) at += $" [{t.htmlText}] textHeight {t.textHeight:0.#}";
        GD.Print(at);
        if (d is AsContainer c) for (int i = 0; i < c.numChildren; i++) Dump(name, c.getChildAt(i), path, alpha);
    }

    /// <summary>A plain ground in place of the field, whose water moves.</summary>
    void Ground(Color color)
    {
        fill = new ColorRect { Color = color, Position = new(-4000, -4000), Size = new(12000, 12000), MouseFilter = Control.MouseFilterEnum.Ignore };
        var parts = First.Movie.GetParent();
        parts.AddChild(fill);
        parts.MoveChild(fill, 0);
    }

    /// <summary>The target list with other prices (a sale strikes the full price out).</summary>
    void Prices(uint price, uint full)
    {
        var rows = First.Side.SubjectRows();
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Priced) rows[i] = rows[i] with { Price = price, FullPrice = full };
        ((IChatView)Get(First.Side, "view")).SetTargets(rows, () => 3);
    }

    async Task Run()
    {
        Ground(Arg("--ground") == "light" ? new Color(0.75f, 0.7f, 0.6f) : new Color(0.2f, 0.25f, 0.3f));
        await Mode(false);
        if (First.Side.Native is not ChatWindow window) return;
        double w = width = window.Width, h = height = window.Height;
        GD.Print($"chat look: window {w}x{h}, tabs {string.Join(',', First.Side.Tabs.Select(t => t.Name))}");
        Lines(1, 24);
        await Frames(5);
        Task Still() => Task.CompletedTask;
        await Case("end", Still);
        await Case("tab", () => Click(28 + 63 + 30, 12), () => Click(28 + 30, 12));
        await Case("wheel", async () => { At(200, 120); await Frames(2); for (int i = 0; i < 4; i++) UiScrollPolicy.DispatchWheel(First.Movie.Player, 1, Settings.UiScrollSpeed); At(-300, -300); },
            async () => { At(200, 120); await Frames(2); for (int i = 0; i < 40; i++) UiScrollPolicy.DispatchWheel(First.Movie.Player, -1, Settings.UiScrollSpeed); });
        await Case("top", () =>
        {
            At(200, 100);
            for (int i = 0; i < 40; i++) UiScrollPolicy.DispatchWheel(First.Movie.Player, 1, Settings.UiScrollSpeed);
            At(-300, -300);
            return Task.CompletedTask;
        }, () =>
        {
            At(200, 100);
            for (int i = 0; i < 40; i++) UiScrollPolicy.DispatchWheel(First.Movie.Player, -1, Settings.UiScrollSpeed);
            return Task.CompletedTask;
        });
        await Case("targets", () => Click(70, h - 18), () => Click(70, h - 18));
        await Case("sale", async () => { Prices(5, 30); await Frames(2); await Click(70, h - 18); }, async () => { await Click(70, h - 18); Prices(30, 30); });
        await Case("tabmenu", async () =>
        {
            await Click(28 + 63 + 30, 12);
            At(28 + 63 + 30, 12);
            First.Movie.Player.MouseButton(true, Ms2.Avm2.Flash.Player.RightButton);
            First.Movie.Player.MouseButton(false, Ms2.Avm2.Flash.Player.RightButton);
        }, async () => { await Click(200, 100); await Click(28 + 30, 12); });
        await Case("typed", async () => { await Click(250, h - 18); First.Movie.Player.TypeText("Typed words"); });
        await Case("over-tab", async () => { At(28 + 63 + 30, 12); await Frames(3); });
        await Case("over-grip", async () => { At(w - 10, 33); await Frames(3); });
        await Case("over-menu", async () =>
        {
            await Click(28 + 63 + 30, 12);
            At(28 + 63 + 30, 12);
            First.Movie.Player.MouseButton(true, Ms2.Avm2.Flash.Player.RightButton);
            First.Movie.Player.MouseButton(false, Ms2.Avm2.Flash.Player.RightButton);
            await Frames(3);
            // the menu opens over the pointer; this is its lower row
            At(28 + 63 + 30 + 30, 12 - 3 - ChatWindow.MenuRowHeight / 2);
            await Frames(3);
        }, async () => { await Click(200, 100); await Click(28 + 30, 12); });
        await Case("over-subject", async () => { At(70, h - 18); await Frames(3); });
        await Case("over-emotion", async () => { At(w - 16, h - 18); await Frames(3); });
        await GroupCases();
        await Mode(true);
    }

    /// <summary>With --groupchat-fixture: a group chat's window, alone and with its members, and the bar. The messages are one line long:
    /// of a longer one the movie's balloon shows only the first line, ours grows with it.</summary>
    async Task GroupCases()
    {
        await Mode(false);
        if (Groups.Count == 0) { GD.Print("chat look: no group chats (--groupchat-fixture)"); return; }
        var side = Groups[0].Side;
        int id = side.GroupId;
        side.SetMinimized(false);
        for (int i = 0; i < 9; i++)
            GroupBar.QueueTalkLog(id, i % 3 == 0 ? "Hero" : "Friend", "Line " + i);
        await Frames(5);
        looked = () => Groups.First(g => g.Side.GroupId == id).Movie;
        above = 8;
        async Task Look(string name, double w, Func<Task> steps, Func<Task> back = null) { (width, height) = (w, GroupChatWindow.BaseHeight); await Case(name, steps, back); }
        Task Still() => Task.CompletedTask;
        const double alone = GroupChatWindow.BaseWidth, both = alone + GroupChatWindow.MembersWidth;
        await Look("group", alone, Still);
        // a window slides into place when it opens, and a tooltip stays where it was called
        await Look("group-over", alone, async () => { await Seconds(0.6); At(296, 21); await Frames(3); });
        await Look("group-members", both, () => Click(268, 21), () => Click(268, 21));
        await Look("group-invite", both, async () => { await Click(268, 21); At(420, 66); await Frames(3); }, () => Click(268, 21));
        await Look("group-invite-down", both, async () =>
        {
            await Click(268, 21);
            At(420, 66);
            First.Movie.Player.MouseButton(true);
        }, async () => { At(600, 600); First.Movie.Player.MouseButton(false); await Click(268, 21); });

        looked = () => (MovieDialog)Get(hud, "groupMessenger");
        async Task Bar(string name, Func<Task> steps, Func<Task> back = null)
        {
            (width, height) = (GroupChatBar.WidthWith(Groups.Count), GroupChatBar.Height);
            await Case(name, steps, back);
        }
        await Bar("bar", Still);
        await Bar("bar-over", async () => { At(60, 56); await Frames(3); });
        await Bar("bar-new", async () => { At(6 + 120 * Groups.Count + 60, 56); await Frames(3); });
        side.SetMinimized(true);
        GroupBar.QueueTalkLog(id, "Friend", "unread");
        await Frames(5);
        await Bar("bar-unread", Still);
        looked = null;
    }
}
