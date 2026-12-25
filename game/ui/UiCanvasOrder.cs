namespace Ms2Godot.Ui;

/// <summary>
/// The canvas layer numbers of the UI's own canvases, in the client's <see cref="Ms2.Ui.CommonDepth"/> order. The client
/// draws every movie in one stage by its depth (UISwfEntity::LoadSwf, uiswfentity.cpp:215-227; a shown box is brought to
/// the front of its layer, uimessagebox.cpp:735-739); here a movie of a depth that must draw over or under another canvas
/// takes its canvas from this table.
/// <list type="bullet">
/// <item><see cref="Hud"/>: the HUD's one stage, whose dialogs keep their depth order inside it (<see cref="DialogLayerOrder"/>).
/// In a talk the client still shows its Scene (12), SkillHolder (24) and CinematicDialog (27) dialogs, all under the talk.</item>
/// <item><see cref="Talk"/>: the talk cinematic, UITalkCinematic (LoadSwf(0x1c), uitalkcinematic.cpp:194, Cinematic = 28).</item>
/// <item>Over the talk, as the client draws them over Cinematic (28) while the talk scene shows them (FUN_141ada6f0 for
/// 0x6200031, uiservice.cpp:834-842, and FUN_141adb4c0, uiservice.cpp:1808-1844, which never hides 33, 34 or 38):
/// <see cref="Dialogs"/> (the cut scene movie, Cutscene 33; the system menu and the reconnect notice, hidden in a talk),
/// <see cref="MassiveEvent"/> (30), <see cref="MessageBox"/> (the box, 25 or a modal box's PopupModal 34),
/// <see cref="GuideEvent"/> (the guide, 35, and a story book over a modal box, 34),
/// <see cref="SystemText"/> (the system lines, 36), <see cref="Tooltip"/> (37), <see cref="TopLayerNotify"/> (38) and the
/// <see cref="MouseCursor"/> (39).</item>
/// <item><see cref="HudOverlay"/>: our own HUD texts, between the HUD's stage and the talk.</item>
/// </list>
/// </summary>
public static class UiCanvasOrder
{
    /// <summary>The talk while a window it opened has a phone's whole screen (<see cref="PhoneWindows"/>): under the HUD's stage.</summary>
    public const int TalkBehind = 7;
    /// <summary>The touch controls (our own, <see cref="TouchView"/>): under the HUD's stage, so an open window covers them.</summary>
    public const int Touch = 8;
    /// <summary>The screen mask (ScreenMask, 10), under the HUD's movies.</summary>
    public const int ScreenMask = 9;
    /// <summary>The HUD's stage (its dialogs from Default 0 to GuideEvent 35) and the popup talk line.</summary>
    public const int Hud = 10;
    /// <summary>Our own HUD texts that are not client movies (the first-run scale banner, the offline quest guide label): over
    /// the HUD's stage, under the talk, as HUD dialogs are.</summary>
    public const int HudOverlay = 11;
    /// <summary>The talk cinematic (Cinematic, 28): over the HUD's stage, under every canvas after it.</summary>
    public const int Talk = 12;
    /// <summary>The cut scene movie (Cutscene, 33), the system menu and options, the party popup menu and the reconnect notice.</summary>
    public const int Dialogs = 13;
    /// <summary>The massive event (MassiveEvent, 30): over the talk, under the message box. Its own number, as two canvases of
    /// one number in different parents are not drawn in add order.</summary>
    public const int MassiveEvent = 14;
    /// <summary>The message box (Dialog 25, Cutscene 33 or PopupModal 34).</summary>
    public const int MessageBox = 15;
    /// <summary>The guide (GuideEvent, 35) and a story book over a modal box (PopupModal, 34).</summary>
    public const int GuideEvent = 16;
    /// <summary>The system lines (SystemText, 36).</summary>
    public const int SystemText = 17;
    /// <summary>The tooltip (Tooltip, 37): over every dialog.</summary>
    public const int Tooltip = 21;
    /// <summary>The top layer notice (TopLayerNotify, 38): over the tooltip, under the cursor.</summary>
    public const int TopLayerNotify = 22;
    /// <summary>The small menu of a long press (our own, <see cref="Ms2Godot.Ui.FingerMenu"/>): over the tooltip the press brought up.</summary>
    public const int FingerMenu = 23;
    /// <summary>The mark and the button labels of the pad's focus (our own, <see cref="Ms2Godot.Ui.PadFocusView"/>): over the tooltip of the focused place.</summary>
    public const int PadFocus = 24;
    /// <summary>The loading cover: over everything above.</summary>
    public const int LoadingCover = 100;
    /// <summary>The reconnect notice while the loading cover is up: its Cancel must be seen and reached there too.</summary>
    public const int OverLoadingCover = 101;
    /// <summary>The mouse cursor (MouseCursor, 39): over everything else.</summary>
    public const int MouseCursor = 102;
}
