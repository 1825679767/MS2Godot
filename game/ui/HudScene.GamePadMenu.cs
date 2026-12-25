using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIGamePadMenuDialog (0x4f63, movie uigamepadmenudialog): the pad's menu bar over the "gamePad" set of the game menu table. The key
/// row 800004 toggles it; it takes the pad's d-pad (vfunc_13 @0x140c1b230: 0x92-0x95 step the row and the page) and its action key
/// (0x493e2 clicks the current drop-down), and its 50 ms tick (vfunc_72 @0x140c1b400) hands the menus to the movie one by one.
/// </summary>
public partial class HudScene
{
    MovieDialog gamePadMenuMovie;
    GamePadMenuController gamePadMenu;

    bool GamePadMenuOpen => gamePadMenu != null && !gamePadMenu.IsClosed;
    bool GamePadMenuShown => GamePadMenuOpen && ViewShown(gamePadMenuMovie);

    /// <summary>
    /// Whether a pad key goes to the gamepad menu bar, a drawn message box or photo mode before the typing check of
    /// <see cref="PadKeyPressed"/>: the on-screen keyboard's South reopen stays off then, so one press never both answers
    /// the box (or the bar) and opens Steam's keyboard.
    /// </summary>
    public bool PadKeysTakenBeforeTyping =>
        GamePadMenuShown || MessageBoxLayer.Instance is { Drawn: true } || Ms2.Ui.InputBlock.PhotoModeActive;

    /// <summary>The bar has the action key now: the field's own poll, which comes before the bar's, leaves it alone.</summary>
    internal bool GamePadMenuHasKeys => GamePadMenuShown;

    /// <summary>One key for the open bar. Its confirm key is the field's action key: held on after the bar closed it starts no talk.</summary>
    bool GamePadMenuKey(int id)
    {
        if (!GamePadMenuShown || !gamePadMenu.KeyPressed(id)) return false;
        if (hudModel.Keys.IsKeyBoundToAction(id, GamePadMenuController.ConfirmAction)) MessageBoxLayer.ConsumedInteract = true;
        return true;
    }

    /// <summary>CUIService::ToggleDialog(0x4f63): closes the open bar, else opens it.</summary>
    void ToggleGamePadMenu()
    {
        if (GamePadMenuOpen) gamePadMenu.Close();
        else OpenGamePadMenu();
    }

    void OpenGamePadMenu()
    {
        minimapSide?.DismissToggledTab();
        LoadGameMenuTable();
        if (gamePadMenuMovie != null) { gamePadMenuMovie.Host.Unload(); gamePadMenuMovie.QueueFree(); gamePadMenuMovie = null; }
        if (gamePadMenu == null)
        {
            gamePadMenu = new GamePadMenuController { Table = gameMenuTable, Clock = () => (long)Time.GetTicksMsec() };
            gamePadMenu.EnabledBy = GameMenuEnabledBy;
            gamePadMenu.NewBy = GameMenuNewBy;
            gamePadMenu.FilterPasses = GameMenuFilterPasses;
            gamePadMenu.MenuAction += GameMenuAction;
            gamePadMenu.ToggleDialog += GameMenuToggle;
            gamePadMenu.Unloaded += () =>
            {
                gamePadMenuMovie?.Host.Unload();
                gamePadMenuMovie?.QueueFree();
                gamePadMenuMovie = null;
            };
        }
        gamePadMenuMovie = new MovieDialog(assets, gamePadMenu, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(gamePadMenuMovie);
    }

    void TickGamePadMenu()
    {
        if (GamePadMenuOpen) gamePadMenu.Tick((long)Time.GetTicksMsec());
    }

    /// <summary>
    /// The bar's keyboard keys: while it is open its vfunc_13 (@0x140c1b230) sees a key first, also with a text field focused
    /// (m_5c): the d-pad keys step the cursor, a key bound to 0x493e2 clicks (<see cref="GamePadMenuController.KeyPressed"/>).
    /// The pad's own events are taken here while the pad is read (the pad option on, SetGamePadEnabled): their presses are read
    /// once per frame by the gated read (<see cref="TickPad"/>, which gives the bar its keys first), so no Godot control acts on
    /// them as well.
    /// </summary>
    bool GamePadMenuInput(InputEvent e)
    {
        if (e is InputEventJoypadButton or InputEventJoypadMotion) return Movement.PadPoll.Enabled;
        if (GamePadMenuShown && e is InputEventKey { Pressed: true, Echo: false } k) return GamePadMenuKey(IdOfKey(k));
        return false;
    }
}
