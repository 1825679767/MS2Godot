using System;
using System.Collections.Generic;

namespace Ms2Godot.Ui;

/// <summary>
/// The game menu popup events' client side (GameEventGameMenuPopupCli, gameeventcli.cpp:236-262) on the HUD: OnStart (@0x140ce2aa0)
/// and vfunc_6 (@0x140ce2b10) write the menu's text map (kept on the session, <see cref="Ms2.Ui.GameMenuPopups"/>) and, while the
/// game menu is open (FUN_141924630), run its UpdateEventPopups.
/// </summary>
public partial class HudScene
{
    Action unwatchGameMenuPopups;

    /// <summary>The game menu's m_menuText in UpdateEventPopups' walk order; empty without a session.</summary>
    IReadOnlyList<KeyValuePair<int, string>> GameMenuPopupTexts() =>
        Ms2Godot.Net.LiveSession.Instance?.GameMenuPopups.MenuTexts ?? (IReadOnlyList<KeyValuePair<int, string>>)Array.Empty<KeyValuePair<int, string>>();

    /// <summary>Once per scene: a started or ended popup event updates the open game menu's popups.</summary>
    void WatchGameMenuPopups()
    {
        if (unwatchGameMenuPopups != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action onChanged = () => gameMenu?.UpdateEventPopups();
        live.GameMenuPopups.Changed += onChanged;
        unwatchGameMenuPopups = () => live.GameMenuPopups.Changed -= onChanged;
    }
}
