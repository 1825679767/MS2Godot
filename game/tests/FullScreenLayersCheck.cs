using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Flow;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Contracts;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/full_screen_layers.tscn, with game data), GitHub issue #244: whatever covers the window covers
/// it at every interface size and window size. In the client a change of the scale updates every movie's viewport with it
/// (GFxManager::FUN_1422aff10, gfxmanager.cpp:730-752: UpdateStageSize, then SetViewportScale, for each movie).
/// The cases are 1280 x 720, 1920 x 1080, 2560 x 1440 and 3440 x 1440, each with every interface size the options offer there
/// (5 % steps) and the experimental 150 % and 200 %. They run over
/// <list type="bullet">
/// <item>a loading screen: built before the player's size is set, changed while it is up, moved to another parent;</item>
/// <item>the HUD's own load with an interface size of 1.15: the cover is looked at in each frame until the field is in;</item>
/// <item>login, character select (with the login notice over it) and character creation;</item>
/// <item>the HUD with, in turn, the world map, the revive window, a cut scene (fade and black bars), a talk (its black bars),
/// a cut scene movie, the fall fade, a message box with the advertising banner and the reconnect notice;</item>
/// <item>the resize events: each movie of the HUD and of the root's layers hears one for one change.</item>
/// </list>
/// In each case every movie must have the stage and the draw scale of its window; every movie part and every picture that
/// covers the window at 1280 x 720 and the default size must cover it (<see cref="FullScreenLayersDriver.FixedShapes"/> apart).
/// <c>-- --only=&lt;part&gt;</c> runs one part (loading, load, login, select, create, events, hud) and
/// <c>--list</c> prints every failing case. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FullScreenLayersCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FullScreenLayersDriver());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene changes.</summary>
public partial class FullScreenLayersDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Vector2I[] Windows = { new(1280, 720), new(1920, 1080), new(2560, 1440), new(3440, 1440) };
    static readonly string Only = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--only="))?["--only=".Length..];

    static readonly bool List = OS.GetCmdlineUserArgs().Contains("--list");

    readonly record struct Case(Vector2I Window, float Option, int Extra)
    {
        public override string ToString() => $"{Window.X}x{Window.Y} size {Option:0.00}" + (Extra == 100 ? "" : $" extra {Extra} %");
    }

    static readonly Case Base = new(new(1280, 720), 1f, 100);
    readonly List<Case> cases = new();
    readonly SortedDictionary<string, (int Count, string First)> fails = new();
    int checks;

    Window Root => GetTree().Root;
    static MethodInfo Method(object o, string name) => o.GetType().GetMethod(name, Private);
    static void Call(object o, string name, params object[] args) => (Method(o, name) ?? throw new MissingMethodException(o.GetType().Name, name)).Invoke(o, args);
    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);

    void Fail(string what, string where)
    {
        if (List) GD.Print($"full screen layers: {what}: {where}");
        fails[what] = fails.TryGetValue(what, out var f) ? (f.Count + 1, f.First) : (1, where);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<bool> Until(Func<bool> done, int seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)seconds * 1000;
        while (!done()) { if (Time.GetTicksMsec() > end) return false; await Frames(1); }
        return true;
    }

    public override async void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        foreach (var w in Windows)
        {
            int min = (int)Math.Ceiling(UiScale.MinOption(w) * 20 - 1e-3);
            for (int i = min; i <= 24; i++) cases.Add(new(w, i / 20f, 100));
            cases.Add(new(w, 1f, 150));
            cases.Add(new(w, 1f, 200));
        }
        try { await Run(); }
        catch (Exception e) { Fail("exception " + e, ""); }
        foreach (var (what, f) in fails) GD.Print($"full screen layers: FAIL {what}: {f.Count} times, first {f.First}");
        GD.Print($"full screen layers: {(fails.Count == 0 ? "ok" : "FAIL")}, {cases.Count} cases, {checks} checks, {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static bool Wants(string part) => Only == null || Only == part;

    async Task Run()
    {
        await Frames(3);
        if (Wants("loading")) await LoadingScreen();
        if (Wants("login") || Wants("select"))
        {
            UiScale.SetOptionScale(PlayedAt);      // as the game scene leaves it at a logout
            GameFlow.Start(GetTree());
            if (!await Until(() => GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 300)) { Fail("no login scene", ""); return; }
            await Frames(40);
            EnteredAt("login", 1f);
            if (Wants("login")) await Sweep("login");
            if (Wants("select"))
            {
                UiScale.SetOptionScale(PlayedAt);
                UiBridge.Raise(UILoginDialogContract.Movie, UILoginDialogContract.ToHost.OnConnect);
                if (!await Until(() => GetTree().CurrentScene is CharacterListScene { ListReady: true }, 300)) { Fail("no character select", ""); return; }
                await Frames(40);
                EnteredAt("select", 1f);
                await Sweep("select");
                Call(GetTree().CurrentScene, "OpenLoginNotice");
                await Frames(40);
                if (!Dialogs().Any(m => m.Host.Controller is LoginNoticeController)) Fail("no login notice", "");
                await Sweep("login notice");
                // another map loads the field again, the lobby stays entered: the size set in it stays
                UiScale.SetOptionScale(PlayedAt);
                var before = GetTree().CurrentScene;
                Call(before, "CrossfadeReload", false);
                if (!await Until(() => GetTree().CurrentScene is CharacterListScene { ListReady: true } s && s != before, 300)) { Fail("no character select after a map change", ""); return; }
                await Frames(40);
                EnteredAt("select, another map", PlayedAt);
            }
        }
        if (Wants("create"))
        {
            Ui.Create.CharacterCreateScene.Enter(GetTree());
            await Frames(60);
            await Sweep("create, jobs");
            Ui.Create.CharacterCreateScene.PickJobScripted();
            if (!await Until(() => Ui.Create.CharacterCreateScene.OnCreatePage, 300)) { Fail("no create page", ""); return; }
            await Frames(40);
            await Sweep("create, look");
        }
        if (Wants("load") || Wants("events") || Wants("hud")) await Hud();
    }

    /// <summary>The player's size in the game, still set when the login or the character select is entered.</summary>
    const float PlayedAt = 1.2f;

    /// <summary>The scene just entered runs at <paramref name="option"/> and its movies are laid out for it.</summary>
    void EnteredAt(string scene, float option)
    {
        checks++;
        if (UiScale.OptionScale != option) Fail($"{scene}: entered at another interface size", $"{UiScale.OptionScale:0.00}, should be {option:0.00}");
        Movies(scene + ", entered", new(Root.Size, option, 100));
    }

    // ---- the loading screen ------------------------------------------------------------------------------------------

    async Task LoadingScreen()
    {
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        foreach (var c in cases)
        {
            // the option is set between the build and the first frame, as a field's load does it
            await Apply(Base);
            Root.Size = c.Window;
            var layer = new CanvasLayer { Layer = 100, Name = "Loading" };
            var movie = new LoadingMovie(assets, Root.Size);
            layer.AddChild(movie);
            movie.Start(null, null, "", false, true);          // FieldContents.CoverLoad starts it before its layer joins the tree
            UiScale.SetOptionScale(c.Option);
            UiScale.SetExtraScale(c.Extra);
            Root.AddChild(layer);
            await Frames(1);
            Movie(movie.Dialog, "loading, size set before it shows", c);
            await Bands(movie.Dialog, "loading, size set before it shows", c);
            // changed while it is up
            UiScale.SetExtraScale(100);
            UiScale.SetOptionScale(1f);
            await Frames(2);
            Movie(movie.Dialog, "loading, back to the default size while up", c);
            await Bands(movie.Dialog, "loading, back to the default size while up", c);
            UiScale.SetOptionScale(c.Option);
            UiScale.SetExtraScale(c.Extra);
            await Frames(2);
            Movie(movie.Dialog, "loading, size changed while up", c);
            await Bands(movie.Dialog, "loading, size changed while up", c);
            // the field's overlay takes the running screen over
            UiScale.SetExtraScale(100);
            UiScale.SetOptionScale(c.Option == 1f ? 1.1f : 1f);
            var other = new CanvasLayer { Layer = 100 };
            Root.AddChild(other);
            movie.GetParent().RemoveChild(movie);
            other.AddChild(movie);
            await Frames(1);
            Movie(movie.Dialog, "loading, moved to another parent", c);
            await Bands(movie.Dialog, "loading, moved to another parent", c);
            layer.Free();
            other.Free();
        }
        await Apply(Base);
    }

    /// <summary>The loading screen's bands are on the edges of the stage it has now, and its progress is inside it
    /// (LoadingProgress.onStageResize: setClearScreen, then the progress).</summary>
    async Task Bands(MovieDialog m, string where, Case c)
    {
        await Frames(2);                  // the stage's Event.RESIZE comes with the movie's next advance
        checks++;
        var h = m.Host;
        double Of(string part, string value) => Convert.ToDouble(h.Get(h.GetSlot(h.Entity, part), value) ?? double.NaN);
        double w = Of("m_progressBgBottom", "width"), bottom = Of("m_progressBgBottom", "y") + Of("m_progressBgBottom", "height");
        double top = Of("m_progressBgTop", "y");
        if (!(Math.Abs(w - m.Player.StageW) <= 1.5 && Math.Abs(bottom - m.Player.StageH) <= 1.5 && Math.Abs(top) <= 1.5))   // a missing band is NaN
            Fail($"{where}: the loading screen's bands are not on the stage's edges",
                $"{c}: bottom band {w:0} wide ends at {bottom:0}, top band at {top:0}, stage {m.Player.StageW}x{m.Player.StageH}");
    }

    // ---- the HUD -----------------------------------------------------------------------------------------------------

    async Task Hud()
    {
        await Apply(Base);
        GameOptions.Current.InterfaceOption.UIScale = 1.15f;     // in memory only
        GetTree().ChangeSceneToFile("res://ui/hud.tscn");
        HudScene hud = null;
        ulong end = Time.GetTicksMsec() + 600_000;
        int covers = 0;
        while (hud == null)
        {
            if (Time.GetTicksMsec() > end) { Fail("no field", ""); return; }
            await Frames(1);
            foreach (var m in All<LoadingMovie>(Root)) if (m.Dialog is { Released: false }) { covers++; Movie(m.Dialog, "the field's load", new(new(1280, 720), 1.15f, 100)); }
            if (GetTree().CurrentScene is HudScene h && Field.LoadComplete) hud = h;
        }
        if (covers == 0) Fail("the load showed no loading screen", "");
        await Frames(60);
        Movies("after the field's load", new(new(1280, 720), 1.15f, 100));
        if (Wants("events")) await ResizeEvents(hud);
        if (!Wants("hud")) return;

        await Sweep("hud");
        hud.OpenWorldMapScripted();
        await Frames(40);
        await Sweep("world map");
        Call(hud, "ToggleWorldMap");
        await Frames(20);

        Call(hud, "OpenAutoRevive", 600_000);
        await Frames(20);
        await Sweep("revive");

        var cine = new CutSceneCinematic();
        Call(hud, "OpenCinematicPane", cine);
        var pane = (MovieDialog)Get(hud, "cinematicMovie");
        pane.Visible = true;
        await Frames(5);
        pane.Host.Invoke("setCinematic", (uint)1, "text");
        await Frames(40);
        await Sweep("cut scene");
        Call(hud, "UnloadCinematicPane");

        var talk = NpcTalk.Current;
        var npc = (Get(talk, "npcs") as List<FieldNpcs.Placed>)?.FirstOrDefault(n => n.Row != null && !n.Mob);
        if (npc == null) Fail("no npc to talk to", "");
        else
        {
            talk.Start(npc);
            if (!await Until(() => Get(talk, "window") is MovieDialog { Host.Controller: TalkCinematicController { IsLoaded: true } }, 60)) Fail("the talk did not open", "");
            await Frames(40);
            await Sweep("talk");
            talk.End();
            await Until(() => Get(talk, "window") == null, 20);
        }

        var fall = All<VoidFallFadeLayer>(Root).FirstOrDefault();
        if (fall == null) Fail("no fall fade layer", "");
        MessageBoxQueue.ShowWithCallback("message", 1, (_, _) => true);
        Call(hud, "ShowReconnectNotify", 1, 3);
        var boxes = All<MessageBoxLayer>(Root).First();
        boxes.OpenBannerAdvertising();                      // the banner under the exit box, over the HUD
        await Frames(20);
        if (!Dialogs().Any(m => m.Host.Controller is BannerAdvertisingDialogController)) Fail("no advertising banner", "");
        await Sweep("message box and reconnect");
        boxes.ReleaseBannerAdvertising();
        Call(hud, "HideReconnectNotify");

        MovieLayerHost.Layers.EnterCutScene();
        var film = new CutSceneMovie(_ => { }) { Layers = MovieLayerHost.Layers };
        hud.OfflineCutSceneMovie = film;
        film.Start("common\\Common_Opening.usm", 1);
        if (!await Until(() => hud.CutSceneVideoShown, 60)) Fail("the cut scene movie did not start", "");
        await Frames(10);
        await Sweep("cut scene movie");
        film.Stop();
    }

    /// <summary>Every movie of the HUD and of the root's layers hears one Event.RESIZE for one change of its stage, also when
    /// the change leaves the window and the draw scale as they were (the HUD's widest shape), and none without a change.</summary>
    async Task ResizeEvents(HudScene hud)
    {
        var movies = new List<MovieDialog>();
        Call(hud, "CollectMovies", hud, movies);
        HudScene.AddRootLayers(movies);
        await Apply(new(new(3440, 1440), 1f, 100));
        await Frames(5);
        var heard = new int[movies.Count];
        for (int i = 0; i < movies.Count; i++)
        {
            int at = i;
            Func<object[], object> onResize = _ => { heard[at]++; return null; };
            movies[i].Host.Invoke(movies[i].Player.Stage, "addEventListener", "resize", onResize, false, 0, false);
        }
        async Task Step(string what, Action change)
        {
            var stage = movies.Select(m => (m.Player.StageW, m.Player.StageH)).ToArray();
            var scale = movies.Select(m => m.View.StageScale).ToArray();
            Array.Clear(heard);
            change();
            await Frames(5);
            int moved = 0;
            for (int i = 0; i < movies.Count; i++)
            {
                if (movies[i].Released) continue;
                bool changed = stage[i] != (movies[i].Player.StageW, movies[i].Player.StageH) || scale[i] != movies[i].View.StageScale;
                if (changed) moved++;
                checks++;
                if (heard[i] != (changed ? 1 : 0)) Fail($"{what}: {movies[i].Host.Controller.Movie} heard the wrong number of resize events", $"{heard[i]}, its stage {(changed ? "changed" : "did not change")}");
            }
            GD.Print($"full screen layers: {what}: {moved} of {movies.Count} movies changed");
            if (moved == 0) Fail($"{what}: no movie changed", "");
            Cursor(what);
        }
        // the drawn cursor stays under a mouse at rest, whatever the change does to the movie's scale
        var cursor = MouseCursorLayer.Instance;
        var rest = new Vector2(700, 500);
        cursor?._Input(new InputEventMouseMotion { Position = rest, GlobalPosition = rest });
        void Cursor(string what)
        {
            checks++;
            if (cursor?.Movie is not { } m) { Fail($"{what}: no mouse cursor movie", ""); return; }
            var at = m.View.GetGlobalTransformWithCanvas() * new Vector2((float)m.Player.MouseX, (float)m.Player.MouseY);
            if (at.DistanceTo(rest) > 0.5f) Fail($"{what}: the drawn cursor left the mouse at rest", $"{at}, the mouse {rest}");
        }
        Cursor("before a change");
        await Step("widest shape 16:9", () => UiScale.SetHudMaxAspect(16));
        await Step("widest shape off", () => UiScale.SetHudMaxAspect(0));
        await Step("interface size", () => UiScale.SetOptionScale(1.2f));
        await Step("window", () => Root.Size = new(1920, 1080));
        await Step("ten sizes in one frame", () => { for (int i = 1; i <= 10; i++) Root.Size = new(1920 - 40 * i, 1080 - 20 * i); });
        await Apply(Base);
    }

    // ---- the sweep ---------------------------------------------------------------------------------------------------

    async Task Apply(Case c)
    {
        Root.Size = c.Window;
        UiScale.SetOptionScale(c.Option);
        UiScale.SetExtraScale(c.Extra);
        await Frames(3);
    }

    async Task Sweep(string name)
    {
        await Apply(Base);
        await Frames(5);
        var rects = All<Control>(Root).Where(c => Shown(c) && Covers(Rect(c), Base.Window)).ToList();
        var parts = new List<(MovieDialog Movie, AsDisplayObject Part)>();
        foreach (var m in Dialogs()) if (MovieDialog.IsViewShown(m)) Parts(m, m.Player.Root, 0, parts);
        GD.Print($"full screen layers: {name}: {rects.Count} pictures ({string.Join(", ", rects.Select(r => r.Name))}), "
            + $"{parts.Count} movie parts ({string.Join(", ", parts.Select(PartName).Distinct())})");
        foreach (var c in cases)
        {
            await Apply(c);
            Movies(name, c);
            foreach (var r in rects)
            {
                if (!IsInstanceValid(r) || !Shown(r)) continue;
                checks++;
                if (!Covers(Rect(r), c.Window)) Fail($"{name}: picture {r.Name} does not cover the window", $"{c}: {Rect(r)}");
            }
            foreach (var p in parts)
            {
                if (!IsInstanceValid(p.Movie) || p.Movie.Released || !MovieDialog.IsViewShown(p.Movie) || p.Part.stage == null || !p.Part.EffectivelyVisible) continue;
                checks++;
                var b = Shows(p.Part);
                if (!CoversStage(p.Movie, b) && !(c.Window.X >= 2 * c.Window.Y && FixedShape(p, b))) Fail($"{name}: {PartName(p)} does not cover its stage", $"{c}: {b.X:0},{b.Y:0} {b.W:0}x{b.H:0} of {p.Movie.Player.StageW}x{p.Movie.Player.StageH}");
            }
        }
        await Apply(Base);
    }

    /// <summary>The movie and the instance names down to the part; one without a name is its index in its parent.</summary>
    static string PartName((MovieDialog Movie, AsDisplayObject Part) p)
    {
        string path = "";
        for (var o = p.Part; o?.Parent != null; o = o.Parent)
            path = "/" + (string.IsNullOrEmpty(o.name) ? o.Parent.Children.IndexOf(o).ToString() : o.name) + path;
        return p.Movie.Host.Controller.Movie + path;
    }

    /// <summary>Parts whose movie keeps their shape: centred at the full height on a window of 2:1 and wider, with a part behind
    /// them that covers it. The job page's size marker (m_fullBg takes the stage's size), the cut scene's 16:10 caption area
    /// (setStageSize widens only m_bgLayer), the cut scene movie's video (scaleMode maintainAspectRatio, on a black picture) and the
    /// page of the talk window without a movie (its bars and its fade are drawn over the whole screen).</summary>
    internal static readonly (string Movie, string Part)[] FixedShapes =
        { ("uicharactercreateselectdialog", "/m_content/m_size/0"), ("uicutscenecinematic", "/m_captionLayer/0"), ("uicutscenemovie", "/uicutscenemovie/0/1"),
          ("uitalkcinematic", "/uitalkcinematic/0/0") };

    static bool FixedShape((MovieDialog Movie, AsDisplayObject Part) p, RectD b)
    {
        string name = PartName(p);
        return FixedShapes.Any(f => name.StartsWith(f.Movie + "/") && name.EndsWith(f.Part))
            && b.Y <= 1.5 && b.Y + b.H >= p.Movie.Player.StageH - 1.5 && Math.Abs(b.X + b.W / 2 - p.Movie.Player.StageW / 2.0) <= 2;
    }

    /// <summary>What a part shows on the stage: without what its masks hide (the world map's panned map is larger than its window).</summary>
    static RectD Shows(AsDisplayObject o)
    {
        RectD r;
        if (o is AsContainer c)
        {
            r = c.ToGlobalMatrix().Apply(c.VisibleBounds());    // knows the timeline's masks, not the script's
            if (c.Children.Count > 0)
            {
                var kids = RectD.None;
                foreach (var k in c.Children) if (k is { IsVisible: true, MaskOwner: null }) kids = kids.Union(Shows(k));
                r = Cut(r, kids);
            }
        }
        else r = o.GetBounds(null);
        return o.mask is { } m ? Cut(r, m.GetBounds(null)) : r;
    }

    static RectD Cut(RectD a, RectD b)
    {
        double x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y), w = Math.Min(a.X + a.W, b.X + b.W) - x, h = Math.Min(a.Y + a.H, b.Y + b.H) - y;
        return a.IsEmpty || b.IsEmpty || w <= 0 || h <= 0 ? RectD.None : new RectD(x, y, w, h);
    }

    /// <summary>The parts of a movie that cover its stage, the innermost of each branch.</summary>
    static bool Parts(MovieDialog m, AsDisplayObject o, int depth, List<(MovieDialog, AsDisplayObject)> into)
    {
        if (o == null || !o.EffectivelyVisible || !CoversStage(m, Shows(o))) return false;
        bool inner = false;
        if (o is AsContainer c && depth < 8)
            for (int i = 0; i < c.Children.Count; i++) inner |= Parts(m, c.Children[i], depth + 1, into);
        if (!inner) into.Add((m, o));
        return true;
    }

    static bool CoversStage(MovieDialog m, RectD b) =>
        !b.IsEmpty && b.X <= 1.5 && b.Y <= 1.5 && b.X + b.W >= m.Player.StageW - 1.5 && b.Y + b.H >= m.Player.StageH - 1.5;

    static bool Shown(Control c) => c.IsVisibleInTree();
    static Rect2 Rect(Control c) => c.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, c.Size);
    static bool Covers(Rect2 r, Vector2 window) => r.Position.X <= 0.5f && r.Position.Y <= 0.5f && r.End.X >= window.X - 0.5f && r.End.Y >= window.Y - 0.5f;

    IEnumerable<T> All<T>(Node n) where T : Node
    {
        for (int i = 0; i < n.GetChildCount(); i++)
        {
            var c = n.GetChild(i);
            if (c is SubViewport) continue;     // a picture of its own, not the window
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    IEnumerable<MovieDialog> Dialogs() => All<MovieDialog>(Root).Where(m => !m.Released);

    void Movies(string where, Case c) { foreach (var m in Dialogs()) Movie(m, where, c); }

    static readonly MethodInfo ScaleOf = typeof(MovieDialog).GetMethod("Scale", Private), WindowOf = typeof(MovieDialog).GetMethod("LayoutWindow", Private);

    /// <summary>The movie has the stage and the draw scale of its window, and a full-screen one reaches the window's far corner.</summary>
    void Movie(MovieDialog m, string where, Case c)
    {
        checks++;
        var at = WindowOf.Invoke(m, new object[] { (Vector2)ScreenMode.PixelSize(Root) });
        var w = at is ValueTuple<Vector2, float> v ? v.Item1 : (Vector2)at;
        float scale = (float)ScaleOf.Invoke(m, new object[] { w });
        var stage = UiScale.MovieStageAt(w, scale);
        string movie = m.Host.Controller.Movie;
        if (m.Player.StageW != stage.X || m.Player.StageH != stage.Y || Math.Abs(m.View.StageScale - scale) > 1e-4f)
            Fail($"{where}: {movie} is not laid out for the window", $"{c}: stage {m.Player.StageW}x{m.Player.StageH} drawn at {m.View.StageScale:0.000}, "
                + $"should be {stage.X}x{stage.Y} at {scale:0.000}; covers {m.Player.StageW * m.View.StageScale:0}x{m.Player.StageH * m.View.StageScale:0}");
    }
}
