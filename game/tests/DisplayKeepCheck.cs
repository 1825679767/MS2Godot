using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/display_keep.tscn, with --options-file): the display keep question (ours). The game's
/// startup applies the stored mode and asks nothing. On the login options' graphics page the screen mode is switched and
/// saved four times: the question shows with its 15 s countdown each time; Escape reverts, the countdown running out
/// reverts, yes keeps, and a last yes switches back. After each answer the option file, the page's radios and the window
/// request must agree. --dk-shots DIR saves pictures. Quits with 0 when all of that holds, else 1.
/// </summary>
public partial class DisplayKeepCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        bool own = false;
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") own = true;
        if (!own)
        {
            GD.Print("display keep: FAIL no --options-file after \"--\": the check would write the shared user option file");
            GetTree().Quit(1);
            return;
        }
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DisplayKeepDriver());
        GameFlow.Start(GetTree());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene changes.</summary>
public partial class DisplayKeepDriver : Node
{
    string shotDir;
    int failures;

    void Fail(string what) { failures++; GD.Print("display keep: FAIL " + what); }

    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(System.Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }
    async System.Threading.Tasks.Task<bool> UntilMs(System.Func<bool> cond, ulong ms)
    {
        ulong end = Time.GetTicksMsec() + ms;
        while (Time.GetTicksMsec() < end) { if (cond()) return true; await Frames(1); }
        return cond();
    }
    GameFlow Flow => GetTree().Root.GetNodeOrNull<GameFlow>("GameFlow");

    void Shot(string name)
    {
        if (shotDir == null) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, name));
    }

    static void Key(Key k)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
    }

    static bool BoxShown => MessageBoxLayer.Instance?.Shown == true;

    /// <summary>The window request of screen mode <paramref name="mode"/> (0 full screen, 1 window, 2 full window).</summary>
    static bool RequestIs(int mode, WindowRequest? r) => r is { } w && mode switch
    {
        1 => !w.Fullscreen && !w.Maximize,
        2 => w.Maximize,
        _ => w.Fullscreen && !w.Maximize,
    };

    /// <summary>The stored option, the page's radios and the window agree on <paramref name="mode"/>.</summary>
    void CheckMode(string where, int mode, Ms2.Ui.Hud.GameOptionController movie)
    {
        GameOptions.Load();
        int stored = GameOptions.Current.GraphicOption.ScreenMode;
        if (stored != mode) Fail($"{where}: the option file holds screen mode {stored}, not {mode}");
        var page = movie.Controls;     // the page's controls, whichever window draws them
        if (page.IsSelected("m_screenModeWindow") != (mode == 1) || page.IsSelected("m_screenModeFullWindow") != (mode == 2))
            Fail($"{where}: the page shows window={page.IsSelected("m_screenModeWindow")} full window={page.IsSelected("m_screenModeFullWindow")}, not mode {mode}");
        if (!RequestIs(mode, ScreenMode.Current)) Fail($"{where}: the window request is {ScreenMode.Current}, not mode {mode}");
        GD.Print($"display keep: {where}: mode {stored}, window {ScreenMode.Current}, engine mode {DisplayServer.WindowGetMode()}");
    }

    /// <summary>Switches the page to <paramref name="mode"/> and saves; the keep question must show with its countdown.</summary>
    async System.Threading.Tasks.Task<bool> SwitchAndAsk(string where, int mode, Ms2.Ui.Hud.GameOptionController movie, GraphicOptionPage page)
    {
        if (movie.Form is { } form)
        {
            string radio = mode == 1 ? "m_screenModeWindow" : "m_screenModeFullWindow";
            OptionControl row = null;
            foreach (var r in form.Current.Rows) if (r.Name == radio) row = r;
            if (!form.Press(row)) { Fail($"{where}: the page has no {radio} to press"); return false; }
            if (!form.ApplyEnabled) Fail($"{where}: Apply stays off after the choice");
            form.Apply();
        }
        else
        {
            movie.SetSelected("m_screenModeWindow", mode == 1);
            movie.SetSelected("m_screenModeFullWindow", mode == 2);
            movie.OnCallback("OnSave", System.Array.Empty<object>());
        }
        if (!await Until(() => BoxShown, 120)) { Fail($"{where}: no keep question after the switch"); return false; }
        await Frames(10);
        var box = MessageBoxQueue.Current();
        if (box == null || box.Msg != GraphicOptionPage.KeepDisplayQuestion || box.Extra != GraphicOptionPage.KeepDisplayTag)
            Fail($"{where}: the shown box is '{box?.Msg}' ({box?.Extra}), not the keep question");
        else if (!box.HasTimer || box.Timer.Sec != GraphicOptionPage.KeepDisplaySeconds)
            Fail($"{where}: the keep question has no {GraphicOptionPage.KeepDisplaySeconds} s countdown (timer {box.HasTimer}, {box.Timer.Sec} s)");
        if (GameOptions.Current.GraphicOption.ScreenMode != mode) Fail($"{where}: the switch stored mode {GameOptions.Current.GraphicOption.ScreenMode}, not {mode}");
        if (!RequestIs(mode, ScreenMode.Current)) Fail($"{where}: the switched window request is {ScreenMode.Current}, not mode {mode}");
        if (page.PendingRevert == null) Fail($"{where}: no revert is pending");
        return true;
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--dk-shots") shotDir = args[i + 1];

        if (!await Until(() => Flow?.Current == GameFlow.State.Login && GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 3000)) { Done("no login scene"); return; }
        await Frames(60);
        if (BoxShown) Fail($"a box is shown after the startup ('{MessageBoxQueue.Current()?.Msg}'): the startup's mode must not ask");
        int mode0 = GameOptions.Current.GraphicOption.ScreenMode;
        int other = mode0 == 1 ? 2 : 1;
        GD.Print($"display keep: startup mode {mode0}, window {ScreenMode.Current}");
        var login = (LoginScene)GetTree().CurrentScene;
        Shot("01_login.png");
        login.Scene.OnCallback("OnGameOption", System.Array.Empty<object>());
        if (!await Until(() => login.Options is { IsOpen: true, Movie: not null } o && o.Host.Movie is { } c && (c.Form != null || c.Host?.Entity != null), 600)) { Done("OnGameOption opened no options dialog"); return; }
        await Frames(30);
        var opts = login.Options;
        if (opts.Dialog.Tab != opts.Dialog.MovieIndex(6)) { Done($"the options opened tab {opts.Dialog.Tab}, not graphics"); return; }
        var page = (GraphicOptionPage)opts.Dialog.GetPageByIndex(opts.Dialog.Tab);
        var movie = opts.Host.Movie;
        if (page.PendingRevert != null) Fail("a revert is pending before any change");
        Shot("02_options.png");

        // 1: Escape reverts
        if (await SwitchAndAsk("escape", other, movie, page))
        {
            Shot("03_escape_box.png");
            Key(Godot.Key.Escape);
            if (!await Until(() => !BoxShown, 120)) Fail("escape: the keep question stayed open");
            await Frames(20);
            CheckMode("escape", mode0, movie);
            if (!opts.IsOpen) Fail("escape: the Escape closed the options dialog too");
            Shot("04_escape_reverted.png");
        }

        // 2: the countdown runs out and reverts
        if (await SwitchAndAsk("timeout", other, movie, page))
        {
            ulong shown = Time.GetTicksMsec();
            await Frames(60);
            Shot("05_timeout_box.png");
            if (!await UntilMs(() => !BoxShown, 25000)) Fail("timeout: the keep question did not close by itself");
            ulong waited = Time.GetTicksMsec() - shown;
            GD.Print($"display keep: the countdown closed the question after {waited} ms");
            if (waited < (GraphicOptionPage.KeepDisplaySeconds - 1) * 1000UL) Fail($"timeout: closed after {waited} ms, before the countdown");
            await Frames(20);
            CheckMode("timeout", mode0, movie);
            Shot("06_timeout_reverted.png");
        }

        // 3: yes keeps
        if (await SwitchAndAsk("yes", other, movie, page))
        {
            MessageBoxLayer.Instance.Click(0);
            if (!await Until(() => !BoxShown, 120)) Fail("yes: the keep question stayed open");
            await Frames(20);
            CheckMode("yes", other, movie);
            if (page.PendingRevert != null) Fail("yes: a revert is still pending");
            Shot("07_kept.png");
        }

        // 4: back to the startup mode, kept
        if (await SwitchAndAsk("back", mode0, movie, page))
        {
            MessageBoxLayer.Instance.Click(0);
            if (!await Until(() => !BoxShown, 120)) Fail("back: the keep question stayed open");
            await Frames(20);
            CheckMode("back", mode0, movie);
        }
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"display keep: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
