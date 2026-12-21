using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/hud_hide_key.tscn) of the hide-UI key, action 0x49404 (UISceneGamePlay::vfunc_14,
/// uiscenegame.cpp:1110; CUIService::FUN_141adbbb0, uiservice.cpp:1067; UISwfEntityManager::SetEnabled, uiswfentitymanager.cpp:794).
/// On the offline HUD, with a spare key bound to the action (no data set binds it by default):
/// <list type="number">
/// <item>the key hides every HUD window drawn before it; the second press draws them again;</item>
/// <item>a talk while hidden draws its window (vfunc_49, :1071) and its end hides the HUD again (vfunc_48, :1048);</item>
/// <item>a field move shows the HUD (FUN_141adb900's FUN_141adbcd0(0), uiservice.cpp:1330), the tooltip and cursor movies with it
/// (GFxManager::FUN_1422aed30 walks them too, gfxmanager.cpp:418-428), and a sub scene still current at the field unload is set
/// back to 0x620001d (UISceneGame::vfunc_56, uiscenegame.cpp:303);</item>
/// <item>a dialog opened while hidden stays hidden: it loads under GFxMovieMain, which the hide holds (gfxmanager.cpp:1114-1196,
/// gfxmovie.cpp:106-109); the second press draws it;</item>
/// <item>the HUD scene's leave (the character list's FUN_141adbcd0(0), uiscenelobbyselect.cpp:210) shows it; the own death keeps
/// it hidden (MyPC::vfunc_137, mypc.cpp:1347-1355, leaves m_0a) and the key still shows it while dead;</item>
/// <item>the field unload ends an open talk (UITalkManager::SendNpcTalkMode0, uiscenegame.cpp:305) only when a sub scene other
/// than the field's was current, on a stand-in session in <see cref="LiveSession.Instance"/>.</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class HudHideKeyCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new HudHideKeyDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class HudHideKeyDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly int[] Route = { 2000062, 2000001 };
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    static void Call(object o, string name)
    {
        var m = o.GetType().GetMethod(name, Private, null, System.Type.EmptyTypes, null) ?? throw new System.MissingMethodException(o.GetType().Name, name);
        m.Invoke(o, null);
    }
    void Fail(string what) { failures++; GD.Print("hud hide key: FAIL " + what); }
    /// <summary>The cursor's idle time before the run held it off (-1: not yet changed); given back at the finish.</summary>
    double savedIdleSeconds = -1;

    void Finish(string what)
    {
        if (savedIdleSeconds >= 0) MouseCursorLayer.IdleSeconds = savedIdleSeconds;
        GD.Print("hud hide key: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(System.Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    static bool Drawn(MovieDialog d)
    {
        // IsViewShown skips a released dialog: its view stays visible in the tree while the close queue frees it
        if (!MovieDialog.IsViewShown(d) || !d.IsInsideTree()) return false;
        for (Node n = d; n != null; n = n.GetParent())
            if (n is CanvasLayer { Visible: false }) return false;
        return true;
    }
    static string NameOf(MovieDialog d) => d.Host?.Controller?.GetType().Name ?? d.Name;
    static void Collect(Node n, List<MovieDialog> into)
    {
        if (n is MovieDialog d) into.Add(d);
        foreach (var c in n.GetChildren()) Collect(c, into);
    }
    List<MovieDialog> DrawnNow()
    {
        var all = new List<MovieDialog>();
        Collect(GetTree().Root, all);
        return all.Where(Drawn).ToList();
    }

    /// <summary>A released window stays in the tree while the close queue frees it over 30 frames, and its view stays
    /// visible in the tree (only its canvas item is hidden, on the rendering server): it does not count as drawn, at
    /// the release and a frame into the queue.</summary>
    async Task ReleasedNotDrawn(string step, MovieDialog d)
    {
        if (!await Until(() => !IsInstanceValid(d) || d.Released, 600)) { Fail($"{step}: the window was not released"); return; }
        for (int f = 0; f < 2; f++)
        {
            if (!IsInstanceValid(d) || !d.IsInsideTree()) { Fail($"{step}: the released window left the tree at frame {f}, nothing checked"); return; }
            bool viewInTree = d.View is { } v && IsInstanceValid(v) && v.IsVisibleInTree();
            if (Drawn(d) || DrawnNow().Contains(d)) Fail($"{step}: the released window counts as drawn at frame {f}");
            GD.Print($"hud hide key: {step}: released window at frame {f}: in the tree, view visible in the tree {viewInTree}, drawn {Drawn(d)}");
            if (f == 0) await Frames(1);
        }
    }

    static Key? GodotKeyOf(int dik) =>
        typeof(HudScene).GetMethod("GodotKeyOfId", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, new object[] { dik }) as Key?;

    bool inactiveSaid;

    async Task Tap(Key key)
    {
        if (!Ms2Godot.Movement.MoveInput.IsAppActive && !inactiveSaid)
        {
            inactiveSaid = true;
            GD.Print($"hud hide key: a press while the window is not active (sound {Ms2.Formats.Options.SoundMix.Shared.AppActive}, focused {DisplayServer.WindowIsFocused()}): the HUD reads no key");
        }
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Frames(1);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(3);
    }

    bool Settled() => Field.LoadComplete && GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Portals: not null };

    void AllHidden(string step, List<MovieDialog> before)
    {
        var still = before.Where(d => IsInstanceValid(d) && Drawn(d)).Select(NameOf).ToList();
        if (still.Count > 0) Fail($"{step}: still drawn: {string.Join(", ", still)}");
        GD.Print($"hud hide key: {step}: {before.Count - still.Count} of {before.Count} windows hidden");
    }

    void AllBack(string step, List<MovieDialog> before)
    {
        var gone = before.Where(d => IsInstanceValid(d) && !Drawn(d)).Select(NameOf).ToList();
        if (gone.Count > 0) Fail($"{step}: not drawn again: {string.Join(", ", gone)}");
        GD.Print($"hud hide key: {step}: {before.Count(d => IsInstanceValid(d) && Drawn(d))} of {before.Count} windows drawn");
    }

    async Task Run()
    {
        // the cursor's idle hide (3 s without the mouse on the keyboard control type) would hide the cursor movie through a step
        // that sends no mouse input, so the field move's check of the HUD hide on the cursor would see the idle hide instead:
        // it is held off for this run and a cursor already hidden for idling is drawn again (SetPlaying restarts the idle time)
        savedIdleSeconds = MouseCursorLayer.IdleSeconds;
        MouseCursorLayer.IdleSeconds = 1e6;
        MouseCursorLayer.SetPlaying(Get(hud, "playGate") as System.Func<bool>);
        // the HUD reads no key while the window is not active (MoveInput.IsAppActive): a run where every press did nothing says so
        if (!Ms2Godot.Movement.MoveInput.IsAppActive)
            GD.Print($"hud hide key: the window is not active before the presses (sound {Ms2.Formats.Options.SoundMix.Shared.AppActive}, focused {DisplayServer.WindowIsFocused()})");
        Ms2Godot.Movement.MoveInput.WindowFocused = true;
        var layers = MovieLayerHost.Layers;
        var table = (Get(hud, "hudModel") as UiModel)?.Keys;
        if (table == null) { Fail("no key table"); Finish("no keys"); return; }
        table.BackupKeys();
        int type = 0;
        foreach (long a in FieldShortcuts.DialogActions)
            foreach (int dik in table.KeysOfAction(a))
                if (type == 0 && table.TryGetBinding(dik, out var bd)) type = bd.Type;
        int spare = Enumerable.Range(1, 0xd2).FirstOrDefault(d => GodotKeyOf(d) is { } g && g != Key.Escape && g != Key.Enter && g != Key.Tab
            && table.TryGetBinding(d, out var bd) && bd.Type == 0 && bd.Code == 0);
        if (spare == 0 || !table.SetBinding(spare, type, FieldShortcuts.HudToggleAction, 0, 0)) { Fail("no spare key took the hide-UI action"); Finish("no key"); return; }
        var key = GodotKeyOf(spare).Value;
        GD.Print($"hud hide key: action 0x{FieldShortcuts.HudToggleAction:x} on key 0x{spare:x} ({key}), binding type {type}");

        var before = DrawnNow();
        if (before.Count < 5) Fail($"only {before.Count} HUD windows drawn before the key");
        GD.Print("hud hide key: drawn before: " + string.Join(", ", before.Select(NameOf)));

        // 1. the key, twice
        await Tap(key);
        if (!layers.HudHidden) Fail("key: the HUD is not hidden");
        AllHidden("key", before);
        await Tap(key);
        if (layers.HudHidden) Fail("key again: the HUD is still hidden");
        AllBack("key again", before);

        // 1b. a dialog opened while hidden
        await Tap(key);
        var known = new List<MovieDialog>();
        Collect(GetTree().Root, known);
        Call(hud, "ToggleMyInfo");
        MovieDialog opened = null;
        bool loaded = await Until(() =>
        {
            var now = new List<MovieDialog>();
            Collect(GetTree().Root, now);
            opened = now.FirstOrDefault(d => !known.Contains(d) && d.IsInsideTree() && d.Host?.Controller is Ms2.Ui.Hud.MyInfoController);
            return opened != null;
        }, 900);
        if (!loaded) Fail("open while hidden: the character window did not open");
        else
        {
            await Frames(10);
            if (Drawn(opened)) Fail("open while hidden: the character window is drawn over the hidden HUD");
            await Tap(key);
            if (!Drawn(opened)) Fail("open while hidden, key again: the character window is not drawn");
            GD.Print($"hud hide key: open while hidden: drawn after the second press {Drawn(opened)}");
            Call(hud, "ToggleMyInfo");
            await ReleasedNotDrawn("open while hidden, close", opened);
            await Frames(10);
        }
        if (layers.HudHidden) await Tap(key);

        // 2. a talk while hidden
        await Tap(key);
        var talk = NpcTalk.Current;
        var npc = (Get(talk, "npcs") as List<FieldNpcs.Placed>)?.FirstOrDefault(n => n.Row != null && !n.Mob);
        if (talk == null || npc == null || !talk.Start(npc)) Fail("talk: no npc talk opened");
        else
        {
            bool shown = await Until(() => Get(talk, "window") is MovieDialog w && Drawn(w), 900);
            if (!shown) Fail("talk: the talk window is not drawn while the HUD is hidden");
            if (!layers.HudHidden) Fail("talk: the hide was dropped by the talk");
            talk.End();
            if (!await Until(() => Get(talk, "window") == null, 600)) Fail("talk: the talk did not end");
            await Frames(5);
            if (!layers.HudHidden) Fail("talk end: the HUD is not hidden again");
            AllHidden("talk end", before);
            GD.Print($"hud hide key: talk: window drawn {shown}");
        }
        await Tap(key);
        AllBack("talk, key again", before);

        // 3. a field move with the HUD hidden and a sub scene current
        var tip = TooltipLayer.Instance;   // the hide holds the tooltip movie by its own layer (TooltipLayer.MoviesHiddenChanged)
        var cursor = MouseCursorLayer.LayerMovie;
        bool cursorDrawn = cursor?.Visible ?? false;
        await Tap(key);
        if (tip == null) Fail("move: no tooltip layer");
        else if (tip.Visible) Fail("move: the tooltip layer is drawn while the HUD is hidden");
        if (cursorDrawn && cursor.Visible) Fail("move: the cursor movie is drawn while the HUD is hidden");
        layers.EnterSubScene(SubSceneId.MiniGame);
        var left = FieldContents.Current;
        FieldContents.ServerMove(GetTree(), Route[0]);
        // the field takes input during the loading screen's fade-out, so a move can start before the fade ends: the old
        // screen's fade end (OnLoadingClosed) comes in during the move and must leave the move's cover up
        if (left != null && IsInstanceValid(left))
        {
            Call(left, "OnLoadingClosed");
            if (!Ms2.Ui.FieldMoveCover.Up) Fail("move: the fade end of the screen before lowered the cover of a move that had started");
        }
        await Frames(5);
        if (!await Until(Settled, 3600)) Fail("move: the field did not load");
        await Frames(30);
        // the loading screen's fade-in is a timeline of the movie, so it ends after a time, not a frame count: a headless run draws
        // 30 frames in far less than the fade; the field's keys (FieldMoveCover) come back as it starts, the HUD at its end
        if (!await Until(() => !Ms2.Ui.FieldMoveCover.Up && !FieldContents.CoverUp, 3600)) Fail("move: the loading screen did not close");
        if (layers.HudHidden) Fail("move: the HUD is still hidden after the field move");
        if (layers.CurrentSubScene != SubSceneId.Field) Fail($"move: the sub scene is 0x{layers.CurrentSubScene:x}, not the field's");
        if (!layers.IsVisible(CommonDepth.HpBar) || !layers.IsVisible(CommonDepth.Dialog)) Fail("move: the field's layers are not visible");
        if (tip != null && !tip.Visible) Fail("move: the tooltip layer is still hidden after the field move");
        if (cursorDrawn && !cursor.Visible) Fail("move: the cursor movie is still hidden after the field move");
        var after = DrawnNow();
        if (after.Count < 5) Fail($"move: only {after.Count} windows drawn after the move");
        GD.Print($"hud hide key: move: hidden {layers.HudHidden}, sub scene 0x{layers.CurrentSubScene:x}, {after.Count} windows drawn");

        // 4. the HUD scene's leave (relog) and the own death
        await Tap(key);
        if (!layers.HudHidden) Fail("relog: the key did not hide the HUD in the new field");
        Call(hud, "ResetSceneHotkeys");
        if (layers.HudHidden) Fail("relog: the HUD scene's leave kept the HUD hidden");
        await Tap(key);
        if (!layers.HudHidden) Fail("death: the key did not hide the HUD");
        Call(hud, "OnOwnDied");
        if (!layers.HudHidden) Fail("death: the own death showed the HUD (the client keeps the hide)");
        await Tap(key);
        if (layers.HudHidden) Fail("death, key again: the key did not show the HUD");
        AllBack("death, key again", after);

        // 5. the field unload's talk end (UISceneGame::vfunc_56): an npc-less talk sends nothing, so only TalkEnded counts
        var instance = typeof(LiveSession).GetProperty("Instance")!;
        var live = new LiveSession { IsTalking = () => true };
        int ended = 0;
        live.TalkEnded += () => ended++;
        try
        {
            instance.SetValue(null, live);
            Call(hud, "WorldUnLoadComplete");
            if (ended != 0) Fail($"unload: the field's own sub scene ended the talk {ended} times");
            layers.EnterSubScene(SubSceneId.MiniGame);
            Call(hud, "WorldUnLoadComplete");
            if (ended != 1) Fail($"unload: a sub scene at the field unload ended the talk {ended} times, expected 1");
            if (layers.CurrentSubScene != SubSceneId.Field) Fail($"unload: the sub scene is 0x{layers.CurrentSubScene:x}, not the field's");
            GD.Print($"hud hide key: unload: talk ended {ended}, sub scene 0x{layers.CurrentSubScene:x}");
        }
        finally
        {
            instance.SetValue(null, null);
            live.Free();
        }

        table.RestoreKeysFromBackup();
        Finish("the hide-UI key hides and shows the HUD; open-while-hidden, talk, field move, relog, death and unload paths hold");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail("timed out"); Finish("timed out"); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Settled()) return;
        if (++wait < 40) return;
        hud = h; started = true;
        _ = Run();
    }
}
