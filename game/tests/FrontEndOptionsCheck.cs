using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Flow;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Contracts;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/front_end_options.tscn, with --options-file): the options dialog before a field. The offline
/// flow's login scene and then character select each take OnGameOption (FUN_1418fc760, uichatballoon.cpp:462-476:
/// OpenDialog(0x4ef3)); on character select it comes from the list movie's own option button handler (LobbyDialog.onClickOption).
/// Each time the options movie must load in simple mode (FUN_141943480, uigameoptiondialog.cpp:346-371: the graphics tab, only
/// the client's pages of type 6, 7 and 0xe enabled; of our own pages those with a button of their own or in the Graphics and
/// Sound lists) and Escape must close it. On character select the shadow setting is changed in the
/// movie and saved; the option file must hold it, and after Start the field must be built with it (FieldShadows reads the
/// stored option at the field load). The shadow level is set to 0 in the file first and put back at the end.
/// --feo-shots DIR saves a picture before and after each open. Quits with 0 when all of that holds, else 1.
/// </summary>
public partial class FrontEndOptionsCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FrontEndOptionsDriver());
        GameFlow.Start(GetTree());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene changes.</summary>
public partial class FrontEndOptionsDriver : Node
{
    string shotDir;
    int failures;
    int? oldShadow;      // the file's shadow level, put back at the end

    void Fail(string what) { failures++; GD.Print("front end options: FAIL " + what); }

    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(System.Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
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

    /// <summary>The dialog of <paramref name="options"/> is loaded, simple, on the graphics tab (the client's page number, our
    /// entries in the lists before it not counted), with only the client's pages of type 6, 7 and 0xe enabled and our own
    /// pages outside the Game and Controls lists, whose buttons are off.</summary>
    async System.Threading.Tasks.Task<bool> CheckOpen(string where, System.Func<FrontEndOptions> options)
    {
        if (!await Until(() => options() is { IsOpen: true, Movie: not null } o && o.Host.Movie is { } c && (c.Form != null || c.Host?.Entity != null), 600))
        {
            Fail($"{where}: OnGameOption opened no options dialog");
            return false;
        }
        await Frames(30);
        var d = options().Dialog;
        if (!d.Simple) Fail($"{where}: the dialog is not simple (scene id {options().Host.SceneId:x})");
        if (d.ClientTab != 6) Fail($"{where}: the dialog opened page {d.ClientTab} (tab {d.Tab}), not the graphics page 6");
        int ownOn = 0;
        foreach (var p in d.Pages)
        {
            bool want = p is IOwnOptionTab own ? own.ParentGroup is not (0 or 3) : p.Type == 6 || p.Type == 7 || p.Type == 0xe;
            if (p is IOwnOptionTab && p.Enabled) ownOn++;
            if (p.Enabled != want) Fail($"{where}: page {p.Id} (type {p.Type}) enabled={p.Enabled}");
        }
        if (ownOn == 0) Fail($"{where}: none of our own pages is enabled");
        return true;
    }

    /// <summary>Escape closes the dialog: UIGameOptionDialog::vfunc_13 -> OnCloseDialog (@0x141944150). When a page reads back
    /// other values than the stored ones the modified box (0x84b) comes first; its Escape is a cancel, which drops the
    /// changes and closes (OnMessage "OnSaveAndCheck"). The box must not stay behind for the next scene.</summary>
    async System.Threading.Tasks.Task CheckClosesOnEscape(string where, FrontEndOptions o, string boxShot)
    {
        Key(Godot.Key.Escape);
        await Frames(10);
        if (o.IsOpen && MessageBoxLayer.Instance?.Shown == true)
        {
            foreach (var p in o.Dialog.Pages)
                if (p.HasChanges() != 0) GD.Print($"front end options: {where}: the modified box, page {p.Id} (type {p.Type}) reads back other values");
            Shot(boxShot);
            Key(Godot.Key.Escape);
        }
        if (!await Until(() => !o.IsOpen && o.Movie == null, 600)) Fail($"{where}: Escape did not close the options dialog");
        if (MessageBoxLayer.Instance?.Shown == true) Fail($"{where}: a message box stayed open after the options dialog closed");
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--feo-shots") shotDir = args[i + 1];

        // the login scene; the shadow level is set after the startup, which writes a first option file itself (ApplyAtStartup)
        if (!await Until(() => Flow?.Current == GameFlow.State.Login && GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 3000)) { Done("no login scene"); return; }
        oldShadow = GameOptions.Current.GraphicOption.ShadowLevel;
        GameOptions.Current.GraphicOption.ShadowLevel = 0;
        GameOptions.Save();
        await Frames(60);
        var login = (LoginScene)GetTree().CurrentScene;
        Shot("01_login_before.png");
        login.Scene.OnCallback("OnGameOption", System.Array.Empty<object>());   // UISceneLogin::vfunc_28 (uiscenelogin.cpp:288)
        if (await CheckOpen("login", () => login.Options))
        {
            Shot("02_login_options.png");
            await CheckClosesOnEscape("login", login.Options, "02b_login_box.png");
        }

        // character select
        UiBridge.Raise(UILoginDialogContract.Movie, UILoginDialogContract.ToHost.OnConnect);
        if (!await Until(() => GetTree().CurrentScene is CharacterListScene { ListReady: true }, 6000)) { Done("character select never took input"); return; }
        await Frames(30);
        var list = (CharacterListScene)GetTree().CurrentScene;
        Shot("03_select_before.png");
        var h = list.Controller.Host;
        h.Invoke(h.Entity, "onClickOption", (object)null);     // LobbyDialog.onClickOption -> OnGameOption
        if (!await CheckOpen("character select", () => list.Options)) { Done(null); return; }
        Shot("04_select_options.png");

        // the shadow choice on the graphics page (0 off, 1 level 2, 2 level 3), then the movie's save
        var o = list.Options;
        var movie = o.Host.Movie;
        var controls = movie.Controls;     // the page's controls, whichever window draws them
        controls.SetSelectedIndex("m_shadow", 2);
        if (controls.GetSelectedIndex("m_shadow") != 2) Fail($"the graphics page has no shadow menu to set ({controls.GetSelectedIndex("m_shadow")})");
        movie.OnCallback("OnSave", System.Array.Empty<object>());
        if (GameOptions.Current.GraphicOption.ShadowLevel != 3) Fail($"the save left shadow level {GameOptions.Current.GraphicOption.ShadowLevel}, not 3");
        GameOptions.Load();
        int stored = GameOptions.Current.GraphicOption.ShadowLevel;
        GD.Print($"front end options: shadow level in the option file after the save: {stored}");
        if (stored != 3) Fail($"the option file holds shadow level {stored}, not 3");
        await CheckClosesOnEscape("character select", o, "04b_select_box.png");
        Shot("05_select_closed.png");

        // Start: the field load reads the stored option
        long chosenId = Session.List()[list.ListIndex].User.CharacterId;
        if (!await Until(() => (GetTree().CurrentScene as CharacterListScene)?.SendGameStart(chosenId.ToString()) == true, 3000)) { Done("no dialog took the start"); return; }
        if (!await Until(() => Flow.Current == GameFlow.State.Game && GetTree().CurrentScene is HudScene && Field.Active is { } f && f is not LobbyFieldScene && f.IsInsideTree(), 6000)) { Done("the field was never entered"); return; }
        await Frames(30);
        GD.Print($"front end options: in the field, shadow option {GameOptions.Current.GraphicOption.ShadowLevel}, field shadow level {FieldShadows.Level}");
        if (GameOptions.Current.GraphicOption.ShadowLevel != 3) Fail($"the field runs with shadow option {GameOptions.Current.GraphicOption.ShadowLevel}, not 3");
        if (FieldShadows.Level < 3) Fail($"the field was built with shadow level {FieldShadows.Level}, under the saved 3");
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        if (oldShadow is int shadow)
        {
            GameOptions.Current.GraphicOption.ShadowLevel = shadow;
            GameOptions.Save();
        }
        GD.Print($"front end options: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
