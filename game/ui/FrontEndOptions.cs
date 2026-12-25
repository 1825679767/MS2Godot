using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The options dialog (UIGameOptionDialog, UI id 0x4ef3) before a field: the login scene's and character select's OnGameOption
/// (UISceneLogin::vfunc_28, uiscenelogin.cpp:288; UICharacterListDialog::vfunc_28, uicharacterlistdialog.cpp:2211) go to
/// FUN_1418fc760 (uichatballoon.cpp:462-476), CUIService::OpenDialog(0x4ef3). In those scenes the dialog runs simple
/// (FUN_141943480, uigameoptiondialog.cpp:346-371): the graphics, sound and language pages, the graphics tab first. A save
/// writes the option file, which the next field load reads. The dialog object is kept between opens, as the client keeps it;
/// each open loads the movie again (as HudScene.OpenGameOption does in a field).
/// </summary>
public sealed partial class FrontEndOptions : Node
{
    readonly UiAssets assets;
    readonly GameOptionHost host;
    readonly GameOptionDialog dialog;
    CanvasLayer layer;      // over the scene's dialogs (UIDialog layer 4, as the HUD's system dialogs); the message boxes are above it
    UiModel model;
    MovieDialog movie;

    /// <param name="sceneId">GFxSceneService::GetSceneId of the scene that opens it (GameFlow.SceneIdFor: 0x6200009 login, 0x620000d character select).</param>
    /// <param name="experimental">Our Experimental page's store (a check's own); null is the game's settings, and with
    /// <paramref name="experimentalPage"/> false the dialog has only the client's pages.</param>
    public FrontEndOptions(UiAssets assets, int sceneId, IExperimentalStore experimental = null, bool experimentalPage = true)
    {
        Name = "GameOption";
        this.assets = assets;
        host = new GameOptionHost(this, assets.Packs, new GameStrings(assets.Packs, assets.Language).Common()) { SceneId = sceneId };
        dialog = host.Dialog = new GameOptionDialog(host);
        // the login scene and character select have no HUD, so show button labels takes its default from the data set here
        // too (feature MainMenuText), as the HUD's store does: a GMS2 data set stores an "on" choice, never drops it
        Experimental = experimental ?? new ExperimentalOptions
        {
            MenuButtonLabelsDefault = () => ExperimentalOptions.MenuButtonLabelsShownBy(assets.Packs),
            CloseOptions = () => { dialog.DropAllChanges(); Close(); },
        };
        if (experimentalPage) dialog.AddOwnPages(Experimental);
    }

    /// <summary>The Experimental page's store: the one given, or the game's settings with this data set's defaults.</summary>
    public IExperimentalStore Experimental { get; }

    public GameOptionDialog Dialog => dialog;
    public GameOptionHost Host => host;
    /// <summary>The movie is loaded and not closing (UIDialog::vfunc_55 false).</summary>
    public bool IsOpen => !host.IsClosed;
    /// <summary>The dialog is open and its view is live, loaded, and visible in the scene tree.</summary>
    public bool IsViewShown => !host.IsClosed && MovieDialog.IsViewShown(movie);
    public MovieDialog Movie => movie;

    /// <summary>CUIService::OpenDialog(0x4ef3): nothing when it is already open; else the movie loads and its OnLoadComplete
    /// runs initData, the simple mode and OpenTab.</summary>
    public void Open()
    {
        if (!host.IsClosed) return;
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the options dialog runs interpreted");
        model ??= StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language)));
        if (layer == null) AddChild(layer = new CanvasLayer { Name = "GameOptionLayer", Layer = UiCanvasOrder.Dialogs });
        var c = new GameOptionController { Dialog = dialog };
        host.Movie = c;
        var m = new MovieDialog(assets, c, model, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (movie == m) { movie = null; host.Movie = null; }
        };
        movie = m;
        layer.AddChild(m);
    }

    public override void _EnterTree()
    {
        UiScale.Changed += OnUiScaleChanged;
        SettingsBackupHost.OptionHost = ImportOptionHost;
    }

    public override void _ExitTree()
    {
        UiScale.Changed -= OnUiScaleChanged;
        if (SettingsBackupHost.OptionHost == ImportOptionHost) SettingsBackupHost.OptionHost = null;
    }

    GameOptionHost ImportOptionHost() => host;

    void OnUiScaleChanged()
    {
        if (movie != null && IsInstanceValid(movie) && IsInsideTree())
            movie.Relayout(ScreenMode.PixelSize(GetWindow()));
    }

    /// <summary>CUIService::CloseDialog(0x4ef3) (uiserverlistdialog.cpp:739).</summary>
    public void Close() => host.Movie?.Close();

    /// <summary>UIGameOptionDialog::vfunc_13 (@0x141942b10): while open the page may take the key; Escape closes (with the
    /// modified-page box). The scene's own keys come after it, as the dialog is over them.</summary>
    public override void _Input(InputEvent e)
    {
        if (!IsViewShown) return;
        if (e is InputEventMouseButton { Pressed: true } mb)     // a mouse key button binds like a key (HudScene.MouseKeys)
        {
            if (dialog.IsEditingKey && HudScene.WheelKeyIdOf(mb) is var wheel and not 0)   // Ctrl, Shift or Alt + wheel: a wheel key
            {
                if (dialog.OnKeyId(wheel) && GetViewport() is { } wvp && IsInstanceValid(wvp)) wvp.SetInputAsHandled();
                return;
            }
            using var mk = HudScene.MouseKeyEvent(mb);
            if (mk != null) HandleKey(mk);
            return;
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k) HandleKey(k);
        else if (e is InputEventKey { Pressed: false } up && dialog.IsEditingKey && HudScene.IdOfKey(up) is var upId and not 0
            && dialog.OnKeyUpId(upId) && GetViewport() is { } uvp && IsInstanceValid(uvp))
            uvp.SetInputAsHandled();     // a modifier pressed in the edit binds on its release (WheelKeys)
    }

    void HandleKey(InputEventKey k)
    {
        var vp = GetViewport();
        if (dialog.IsEditingKey && HudScene.IdOfKey(k) is var id and not 0 && dialog.OnKeyId(id))
        {
            if (IsInstanceValid(vp)) vp.SetInputAsHandled();
            return;
        }
        if (dialog.OnKey(k.Keycode == Key.Escape) && IsInstanceValid(vp)) vp.SetInputAsHandled();
    }

    /// <summary>vfunc_15 (@0x141942bf0): the pages' frame step while open (no allocation; the page snapshot is kept).</summary>
    public override void _Process(double delta)
    {
        dialog.Update();
        // A resolution switch can change the logical viewport without resizing the
        // borderless OS window. Reposition the open dialog and its hit targets together.
        if (IsViewShown)
        {
            var size = ScreenMode.PixelSize(GetWindow());
            if (!movie.Fits(size)) movie.Relayout(size);
        }
        if (IsViewShown && dialog.IsEditingKey && GameOptions.GamePad.Use && host.Keys is Ms2.Ui.KeyTable keys)
            dialog.OnPadKeys(Ms2.Ui.KeyTable.FindActiveComboPrefixKey(HudScene.padKeyDown), keys.FindActivePadKey(HudScene.padKeyDown));
    }
}
