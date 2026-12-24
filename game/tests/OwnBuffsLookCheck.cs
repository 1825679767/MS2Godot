using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The own buffs drawn natively beside the movie's (res://tests/own_buffs_look.tscn): the offline HUD shows the same buffs at the same
/// stopped time in both modes, at several times, window, interface and text sizes and with the readable font. <c>-- --out DIR</c> gets
/// a picture per case (the movie's, ours, the difference). Quits with 1 when more than <c>--allow N</c> pixels (40) of a case differ
/// clearly (<c>--only a,b</c>: those cases), when a tooltip does not open over an icon, or when the still strip keeps running.
/// <c>--touch WxH</c> adds a phone of that size with the touch buttons on: where the icons are and a finger held on one.
/// </summary>
public partial class OwnBuffsLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        // read once, when the HUD's class is first used: a 6.7 inch phone at 3120x1440, a 6.5 inch one at the other sizes
        if (OwnBuffsLookDriver.Touched is { X: > 0 } t)
            System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", (t.Length() / (t.X == 3120 ? 6.7f : 6.5f)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new OwnBuffsLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class OwnBuffsLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const uint Start = 1_000_000;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<AdditionalLevelData> shown = new();
    HudScene hud;
    MovieDialog movie => (MovieDialog)Get(hud, "playerInfoMovie");      // another one after each change of the bar
    MainPlayerInfoController info;
    AdditionalBuffList list;
    uint tick = Start;
    Vector2 at;         // the first icon, on the movie's stage
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o.GetType().GetField(name, Private)?.GetValue(o);
    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    void Fail(string what) { failures++; GD.Print("own buffs look: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 200_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"own buffs look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    /// <summary>So many buffs and debuffs of the player's data that have an icon and show their time.</summary>
    void Choose(AdditionalTable table, int wanted = 12, int wantedDebuffs = 4)
    {
        shown.Clear();
        int buffs = 0, debuffs = 0;
        var icons = new HashSet<string>();
        foreach (uint from in new uint[] { 10000001, 10100001, 10200001, 10300001, 10400001, 10500001, 10600001, 10700001, 40000001, 40500001, 50000001, 70000001, 90000001 })
            for (uint id = from; id < from + 1200 && (buffs < wanted || debuffs < wantedDebuffs); id++)
            {
                if (table.GetLevel(id, 1) is not { } l || string.IsNullOrEmpty(l.Icon) || l.IsHideBuffIcon || l.IsBuff && buffs == wanted || !l.IsBuff && debuffs == wantedDebuffs) continue;
                if (!icons.Add(l.Icon)) continue;
                shown.Add(l);
                if (l.IsBuff) buffs++; else debuffs++;
            }
        GD.Print($"own buffs look: {buffs} buffs, {debuffs} debuffs");
        if (buffs < 5 || debuffs < 1) Fail("the data has too few buffs with an icon in the searched ids");
    }

    void Add()
    {
        tick = Start;
        foreach (var own in ((StubHudData)Get(hud, "data")).Buffs) list.Apply(own);      // the offline player's, without an end
        for (int i = 0; i < shown.Count; i++)
        {
            uint length = (uint)(8000 + i * i * 9000);      // seconds, minutes
            list.Apply(new BuffPacket(BuffPacket.Add, list.UpperTargetId, 5000 + i, i % 3 == 0 ? 77 : list.UpperTargetId, 0,
                new BuffState(Start, Start + length, shown[i].Parent.Id, shown[i].Level, i % 4 == 1 ? i + 1 : 1, 1), 0));
        }
    }

    /// <summary>Every buff goes the client's way, then the empty maps are cleared: they give freed places out again in another order, and the icons follow the maps'.</summary>
    void Clear()
    {
        list.ClearAll();
        ((System.Collections.IDictionary)Get(list, "map")).Clear();
        ((System.Collections.IDictionary)Get(Get(info, "effects"), "effects")).Clear();
    }

    void Remove(int i)
    {
        if (list.Find(5000 + i) != null) list.Apply(new BuffPacket(BuffPacket.Remove, list.UpperTargetId, 5000 + i, 1, 0, null, null));
    }

    /// <summary>The buffs change with the whole bar they stand in, as the option does it.</summary>
    async Task Mode(bool classic)
    {
        Change(classic);
        for (int i = 0; i < 300 && !movie.Loaded; i++) await Frames(1);
        await Frames(3);
        if ((info.BuffStrip == null) != classic) Fail($"the mode did not change (original {classic})");
    }

    void Change(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
    }

    /// <summary>The icons' part of the screen.</summary>
    Rect2I Part()
    {
        var (x, y) = ((AsDisplayObject)info.Host.Child("m_effectManager")).LocalToGlobal(0, 0);
        var xf = movie.View.GetGlobalTransformWithCanvas();
        var a = xf * new Vector2((float)x - 410, (float)y - 150);
        var b = xf * new Vector2((float)x + 372, (float)y + 32); // the bar's own slots begin below
        return new Rect2I((Vector2I)a, (Vector2I)(b - a)).Intersection(new Rect2I(Vector2I.Zero, GetWindow().Size));
    }

    /// <summary>The rest of the interface out of sight, which changes with the option too and reaches into the icons' part at a large scale.
    /// Gives back what puts it in place again, but for a window that closed by itself meanwhile.</summary>
    Action Alone()
    {
        Action back = () => { };
        for (Node n = movie.View; n != null && n != hud; n = n.GetParent())
            foreach (var beside in n.GetParent()?.GetChildren() ?? [])
            {
                if (beside == n) continue;
                if (beside is CanvasLayer { Visible: true } layer) { layer.Visible = false; back += () => { if (IsInstanceValid(layer)) layer.Visible = true; }; }
                else if (beside is CanvasItem { Modulate.A: > 0 } item) { var was = item.Modulate; item.Modulate = Colors.Transparent; back += () => { if (IsInstanceValid(item)) item.Modulate = was; }; }
            }
        return back;
    }

    async Task<Image> Shot()
    {
        var back = Alone();
        await Frames(5);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        back();
        var part = all.GetRegion(Part());
        part.Convert(Image.Format.Rgb8);
        return part;
    }

    /// <summary>A line one pixel wide counts apart: the movie's masks leave one between the two halves of the disc while no time is used,
    /// which ours has not.</summary>
    static (int Apart, int Lines, Image Picture) Compare(Image a, Image b)
    {
        var size = a.GetSize();
        byte[] p = a.GetData(), q = b.GetData(), d = new byte[p.Length];
        int apart = 0, lines = 0;
        var far = new bool[p.Length / 3 + 1];
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            int m = 0;
            for (int k = 0; k < 3; k++)
            {
                int by = Math.Abs(p[i + k] - q[i + k]);
                m = Math.Max(m, by);
                d[i + k] = (byte)Math.Min(255, by * 4);
            }
            far[i / 3] = m > 16;
        }
        for (int i = 0; i < far.Length - 1; i++)
            if (far[i]) if (i > 0 && far[i - 1] || far[i + 1]) apart++; else lines++;
        using var diff = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, d);
        var sheet = Image.CreateEmpty(size.X, size.Y * 3 + 8, false, Image.Format.Rgb8);
        sheet.Fill(Colors.Magenta);
        var whole = new Rect2I(Vector2I.Zero, size);
        sheet.BlitRect(a, whole, Vector2I.Zero);
        sheet.BlitRect(b, whole, new Vector2I(0, size.Y + 4));
        sheet.BlitRect(diff, whole, new Vector2I(0, size.Y * 2 + 8));
        return (apart, lines, sheet);
    }

    static bool Asked(string name) => Arg("--only") is not { } only || only.Split(',').Contains(name);

    void Judge(string name, Image a, Image b)
    {
        int allow = int.TryParse(Arg("--allow"), out int n) ? n : 40;
        var (apart, lines, picture) = a.GetSize() == b.GetSize() ? Compare(a, b) : (int.MaxValue, 0, a);
        GD.Print($"own buffs look: {name}: {apart} pixels differ clearly, {lines} in lines one pixel wide");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
    }

    async Task At(uint ms)
    {
        tick = Start + ms;
        await Frames(2);
        tick++;                 // the movie's ring stops at its frame with the second update
    }

    async Task Fresh(bool classic)
    {
        Clear();
        await Frames(2);
        await Mode(classic);
        Add();
        await Frames(3);
    }

    /// <summary>The movie's icons beside ours at each time; with <paramref name="leave"/> those buffs end before the last one.</summary>
    async Task Case(string name, int[] leave, params uint[] times)
    {
        if (!Asked(name) && name != "beside" && !name.StartsWith("touch")) return;
        var seen = new List<Image>();
        foreach (bool classic in new[] { true, false })
        {
            await Fresh(classic);
            for (int i = 0; i < times.Length; i++)
            {
                if (leave != null && i == times.Length - 1) foreach (int k in leave) Remove(k);
                await At(times[i]);
                seen.Add(await Shot());
            }
        }
        for (int i = 0; i < times.Length; i++) Judge($"{name}-{times[i]}", seen[i], seen[i + times.Length]);
        foreach (var s in seen) s.Dispose();
    }

    /// <summary>What changes under running buffs looks like buffs that came after the change: the mode both ways, and the font.</summary>
    async Task Live()
    {
        if (!Asked("live")) return;
        bool font = Settings.ReadableFont;
        foreach (var (name, before, change, back, classic) in new (string, bool, Func<Task>, Action, bool)[]
        {
            ("live-native", true, () => Mode(false), null, false),
            ("live-original", false, () => Mode(true), null, true),
            ("live-font", false, () => { Settings.ReadableFont = !font; return Task.CompletedTask; }, () => Settings.ReadableFont = font, false),
        })
        {
            await Fresh(before);
            await At(1000);
            await Frames(5);
            await change();
            await Frames(3);
            await At(3000);
            await Frames(20);
            var live = await Shot();
            await Fresh(classic);
            await At(3000);
            var fresh = await Shot();
            Judge(name, fresh, live);
            live.Dispose();
            fresh.Dispose();
            back?.Invoke();
        }
    }

    static void Move(Vector2 at) => Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });

    /// <summary>The mouse over the first buff opens its tooltip and leaving closes it, in both modes.</summary>
    async Task Hover()
    {
        foreach (bool classic in new[] { true, false })
        {
            Clear();
            await Frames(2);
            await Mode(classic);
            Add();
            await Frames(3);
            tick = Start + 1000;
            await Frames(5);
            Move(movie.View.GetGlobalTransformWithCanvas() * at);
            int open = 0;
            for (ulong until = Time.GetTicksMsec() + 3000; open == 0 && Time.GetTicksMsec() < until;) { await Frames(1); open = Tooltips; }
            if (open == 0)
            {
                var under = movie.Player.MouseTarget(at.X, at.Y) as AsDisplayObject;
                Fail($"no tooltip over an icon (original {classic}): mouse {movie.Player.MouseX},{movie.Player.MouseY} for {at}, under it {under?.GetType().Name} of {under?.Parent?.name}");
            }
            Move(new Vector2(3, 3));
            await Frames(10);
            if (Tooltips != 0) Fail($"the tooltip stays after the mouse left (original {classic})");
        }
    }

    /// <summary>A part of the display that only throws when its node is made.</summary>
    sealed class ThrowingPart : NativeHudPart
    {
        protected override int TooltipId => -98;
        public ThrowingPart(UiHost host, object clip) : base(host, clip) { }
        protected override void AddHits(Ms2.Avm2.Flash.AsGraphics g) { }
        public override object At(double x, double y) => null;
        public override AsTooltip TooltipOf(object hit) => null;
        public override Ms2.Avm2.Flash.RectD PlaceOf(object hit) => default;
        public override void MarkAll() => Mark();
    }

    /// <summary>A part that throws while it is made or drawn costs its own picture only: the buffs come from the movie then.</summary>
    async Task Broken()
    {
        if (!Asked("broken")) return;
        foreach (bool first in new[] { true, false })
        {
            string when = first ? "at the first drawing" : "while it runs";
            await Fresh(first);
            if (first) Change(false);       // the new bar draws with the next frame
            var view = movie.View;
            var lookup = view.ImageLookup;
            view.ImageLookup = _ => throw new InvalidOperationException("a picture that throws");
            if (!first)
            {
                Remove(0);
                await At(500);
                Add();
            }
            await At(1000);
            await Frames(6);
            if (IsInstanceValid(view)) view.ImageLookup = lookup;
            await At(3000);
            await Frames(4);
            if (info.BuffStrip != null) Fail("the original icons are not back after a throw " + when);
            if (movie.View.FindChild("BuffStripCanvas", true, false) != null) Fail("the canvas stays after a throw " + when);
            if (info.Native != null) Fail("the bar is still ours without the icons' pictures " + when);
            foreach (string broken in new[] { "buffArtBroken", "mainBarArtBroken" }) hud.GetType().GetField(broken, Private).SetValue(hud, false);
        }
        int told = 0;
        var part = new ThrowingPart(info.Host, info.Host.Child("m_effectManager"));
        movie.View.AddNative<Ms2Godot.Ui.Native.BuffStripCanvas>(part.Root, () => throw new InvalidOperationException("a part that throws"), _ => told++);
        await Case("beside", null, 3000);
        if (told != 1) Fail($"the owner of a part that throws heard of it {told} times");
        movie.View.RemoveNative(part.Root);
        part.Remove();
    }

    /// <summary>With UI packs that lack a picture the movie's icons are there, and that is said once however often the option is switched.</summary>
    async Task Packless()
    {
        if (!Asked("packless")) return;
        await Fresh(true);
        var art = Ms2Godot.Ui.Native.NativeWindowArt.Start((UiAssets)Get(hud, "assets"), Ms2Godot.Ui.Native.BuffStripCanvas.Movie, pics =>
        {
            Ms2Godot.Ui.Native.BuffStripCanvas.Ask(pics);
            pics.Fail("a picture no pack has");
        });
        void Put(string field, object value) => hud.GetType().GetField(field, Private).SetValue(hud, value);
        object made = Get(hud, "buffArt");
        Put("buffArt", null);
        Put("buffArtStarted", art);
        var told = new Told();
        OS.AddLogger(told);
        Settings.OriginalInventory = false;
        for (int i = 0; i < 3; i++)
        {
            Change(false);
            await At(3000);
            await Frames(4);
            if (info.BuffStrip != null) Fail("our icons are shown without a picture they need");
            if (hud.GetType().GetField("buffArt", Private).GetValue(hud) != null) Fail("art that lacks a picture is kept");
        }
        OS.RemoveLogger(told);
        GD.Print($"own buffs look: packless: {told.Count} line(s) in the log");
        if (told.Count != 1) Fail($"packs without a picture are told {told.Count} times");
        Put("buffArtBroken", false);
        Put("buffArt", made);
        await Mode(false);
    }

    sealed partial class Told : Logger
    {
        int count;
        public int Count => Volatile.Read(ref count);
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
            Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if ((code + rationale).Contains("own buffs:")) Interlocked.Increment(ref count);
        }
    }

    /// <summary>A part given to the view, or taken back, while its object stands still in the movie is seen on the next frames.</summary>
    async Task Swap()
    {
        if (!Asked("swap")) return;
        await Fresh(false);
        await At(3000);
        await Frames(6);
        var root = info.BuffStrip.Root;
        Node Drawn(string name) => movie.View.FindChild(name, true, false);
        var plain = new BareCanvas { Name = "BarePart" };
        movie.View.RemoveNative(root);
        await Frames(4);
        if (Drawn("BuffStripCanvas") != null) Fail("the canvas stays after its part was taken back");
        movie.View.AddNative(root, () => plain);
        await Frames(4);
        if (Drawn("BarePart") == null) Fail("a part given to a still object is not shown");
        movie.View.RemoveNative(root);
        await Frames(4);
        if (Drawn("BarePart") != null) Fail("the second part stays after it was taken back");
        if (IsInstanceValid(plain)) plain.Free();
        await Mode(true);
        await Frames(4);
        await Mode(false);
        await Frames(4);
    }

    sealed partial class BareCanvas : Node2D, INativeContent
    {
        public Node2D ContentOf(Ms2.Avm2.Flash.AsDisplayObject o) => null;
        public bool ForMouseOnly(Ms2.Avm2.Flash.AsDisplayObject o) => false;
        public void TextChanged() { }
    }

    /// <summary>With the touch controls on (<c>--touch WxH</c>, the window's size) the native icons stand elsewhere than the movie's: in
    /// both modes none is under a button, a finger on one is the interface's, and one held opens its tooltip.</summary>
    async Task Touch()
    {
        if (Touched is not { X: > 0 } size) return;
        var before = GetWindow().Size;
        var mode = Settings.TouchMode;
        GetWindow().Size = size;
        Settings.TouchMode = Ms2.Formats.Options.TouchOptions.Mode.On;
        await Frames(20);
        string name = $"touch{size.X}";
        var layout = (Ms2.Ui.Touch.TouchLayout)Get(hud, "touchLayout");
        if (Get(hud, "touchView") is not CanvasItem { Visible: true }) Fail("the touch controls are not shown");
        var ownerAt = hud.GetType().GetMethod("TouchOwnerAt", Private);
        foreach (bool classic in new[] { true, false })
        {
            await Fresh(classic);
            await At(3000);
            await ToSignal(GetTree().CreateTimer(1.8), SceneTreeTimer.SignalName.Timeout);      // the places follow a change inside a part every 1.5 s
            GetChild<CanvasLayer>(0).Visible = false;       // the field, the buttons and the icons as a player sees them
            await Frames(5);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using (var all = GetViewport().GetTexture().GetImage())
                if (Arg("--out") is { } dir) all.SavePng($"{dir}/{name}-{(classic ? "original" : "native")}.png");
            GetChild<CanvasLayer>(0).Visible = true;
            var xf = movie.View.GetGlobalTransformWithCanvas();
            int covered = 0, other = 0;
            var middles = Middles(classic).Select(c => xf * c).ToList();
            foreach (var c in middles)
            {
                if ((Ms2.Ui.Touch.TouchOwner)ownerAt.Invoke(hud, new object[] { GetViewport(), c }) == Ms2.Ui.Touch.TouchOwner.Controls) other++;
                foreach (var b in Enum.GetValues<Ms2.Ui.Touch.TouchButton>())
                    if (layout.Shown(b) && c.DistanceTo(new Vector2(layout.X(b), layout.Y(b))) < layout.Radius(b)) { covered++; GD.Print($"own buffs look: {name}: the icon at {c} is under {b}"); }
            }
            var place = GetViewport().GetFinalTransform() * middles[^1];
            void Finger(bool down) => Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Position = place, Pressed = down });
            Finger(true);
            await Frames(90);
            int open = Tooltips;
            Finger(false);
            await Frames(10);
            Move(new Vector2(3, 3));
            await Frames(10);
            GD.Print($"own buffs look: {name} (original {classic}): {middles.Count} icons, {covered} under a button, {other} not the interface's, {open} tooltips under a finger");
            if (middles.Count < 5 || covered > 0 || other > 0 || open != 1) Fail($"{name} (original {classic}): icons, buttons or the tooltip are not right");
            if (Tooltips != 0) Fail($"a tooltip stays after the finger left (original {classic})");
        }
        Settings.TouchMode = mode;
        GetWindow().Size = before;
        await Frames(20);
    }

    /// <summary>The middles of the shown icons on the stage, the debuffs last.</summary>
    List<Vector2> Middles(bool classic)
    {
        var all = new List<Vector2>();
        void Middle(AsDisplayObject of, double x, double y)
        {
            var (gx, gy) = of.LocalToGlobal(x, y);
            all.Add(new((float)gx, (float)gy));
        }
        if (classic)
        {
            foreach (var row in new[] { info.Effects.ContainerA, info.Effects.ContainerB })
                foreach (var k in ((AsContainer)row).Children)
                    if (k is { IsVisible: true }) Middle(k, 20, 20);
            return all;
        }
        var strip = info.BuffStrip;
        foreach (var row in new[] { strip.Buffs, strip.Debuffs })
            for (int i = 0; i < row.Count; i++)
                if (row[i] is { Visible: true } icon && strip.PlaceOf(icon) is var r) Middle(strip.Root, r.X + r.W / 2, r.Y + r.H / 2);
        return all;
    }

    internal static Vector2I Touched => Arg("--touch")?.Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h) ? new(w, h) : default;

    static int Tooltips => TooltipLayer.Instance?.Controller?.Open.Count ?? 0;

    /// <summary>Buffs that come, go and run on while the HUD is hidden (a cutscene, or the movie's own clip) are right in the first picture after it.</summary>
    async Task Hidden()
    {
        if (!Asked("hidden")) return;
        await Mode(false);
        var clip = (AsDisplayObject)info.Host.Child("m_effectManager");
        foreach (var (name, show) in new (string, Action<bool>)[] { ("hidden-hud", on => movie.View.Visible = on), ("hidden-clip", on => clip.visible = on) })
        {
            var seen = new List<Image>();
            foreach (bool away in new[] { false, true })
            {
                await Fresh(false);
                await At(300);
                await Frames(3);
                if (away) show(false);
                await Frames(3);
                foreach (int k in new[] { 1, 4, 9 }) Remove(k);
                await At(3000);
                await Frames(20);
                if (away) show(true);
                await Frames(20);
                seen.Add(await Shot());
            }
            Judge(name, seen[0], seen[1]);
            foreach (var s in seen) s.Dispose();
        }
    }

    async Task Run()
    {
        info = (MainPlayerInfoController)Get(hud, "playerInfo");
        list = (AdditionalBuffList)Get(hud, "ownBuffs");
        var tables = ((Ms2.Ui.UiModel)Get(hud, "hudModel")).Tables;
        list.ServerTick = () => tick;
        info.TickMs = () => tick;
        Choose(tables.Additional);
        AddChild(new CanvasLayer { Layer = 9 });
        GetChild<CanvasLayer>(0).AddChild(new ColorRect { Color = new Color(0.45f, 0.55f, 0.4f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });
        Move(new Vector2(3, 3));

        await Mode(false);
        Add();
        await Frames(3);
        tick = Start + 1000;
        await Frames(5);
        var strip = info.BuffStrip;
        var (ix, iy) = strip.Root.LocalToGlobal(strip.Buffs.X + strip.Buffs[0].X + 20, strip.Buffs.Y + strip.Buffs[0].Y + 20);      // the same place holds an icon after every Add
        at = new Vector2((float)ix, (float)iy);
        await Hover();
        bool original = Settings.OriginalInventory, font = Settings.ReadableFont;
        (int text, int scale) = (Settings.TextSize, Settings.UiScale);
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        await Case("normal", null, 0, 100, 300, 480, 600, 3000, 7400, 40000);
        await Case("leave", [1, 4, 9], 2000, 3000);
        await Live();
        await Hidden();
        await Pages();
        await Broken();
        await Packless();
        await Swap();
        await Touch();
        Settings.TextSize = 150;
        await Case("text150", null, 3000);
        Settings.TextSize = text;
        Settings.ReadableFont = !font;
        await Case("font", null, 3000);
        Settings.ReadableFont = font;
        Scale(130);
        await Frames(10);
        await Case("scale130", null, 100, 3000);
        Scale(150);
        await Frames(10);
        await Case("scale150", null, 100, 3000);
        Scale(scale);
        GetWindow().Size = new Vector2I(1920, 1080);
        await Frames(10);
        await Case("window1080", null, 3000);
        GetWindow().Size = new Vector2I(1280, 720);
        await Frames(10);
        Clear();
        Choose(tables.Additional, 40, 20);
        await Case("many", null, 3000);
        await Frames(4);

        var canvas = movie.View.FindChild("BuffStripCanvas", true, false);
        if (canvas == null) Fail("no canvas in the movie's view");
        else if (canvas.IsProcessing()) Fail("the still strip runs every frame");
        Clear();
        await Mode(true);
        await Frames(4);
        canvas = movie.View.FindChild("BuffStripCanvas", true, false);
        if (canvas != null) Fail("the canvas stays with the original icons");
        await Mode(original);
    }
}
