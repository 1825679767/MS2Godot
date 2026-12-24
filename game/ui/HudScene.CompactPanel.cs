using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: on a phone the party frames and the quest tracker share the top left corner as one small
/// panel (<see cref="CompactPanel"/>, option "Compact quests and party"). Both are the parts drawn natively, at one size in
/// millimetres whatever the interface's scale is, and moved by their loaders like the other parts of <see cref="TouchHudPlaces"/>:
/// their places on a computer stay as they are. The panel comes and goes with the touch controls' places.
/// </summary>
public partial class HudScene
{
    /// <summary>Millimetres: the panel's unit, its width, the most it reaches down, and the least place it is put into.</summary>
    const float CompactUnitMm = .1054f, CompactHighMm = 30f, CompactLeastMm = (float)CompactPanel.StripHeight * CompactUnitMm;

    readonly CompactPanel compactPanel = new();
    NativeParty compactParty;
    NativeQuestGuide compactQuests;
    bool compactOn, compactReady;
    Vector2 compactAt;      // the panel's corner, window pixels
    uint compactBeside;     // the fingers that came down beside the open list

    float CompactUnit => CompactUnitMm * touchLayout.PxPerMm;

    /// <summary>Each frame while the controls are up, before the places: the panel comes, goes, or gets a part that was made new.</summary>
    void RefreshCompactPanel()
    {
        bool inParty = PartyWindowOpen;
        var members = inParty ? party.Part : null;
        var quests = questGuideSide?.Part;
        // both or none: the original's movie of one of them would lie over the panel
        bool on = TouchOptions.Wanted(Settings.TouchCompact, TouchHudPlaces.IsPhone(touchLayout))
            && (!inParty || members != null) && (questGuideSide == null || quests != null);
        if (on == compactOn && (!on || members == compactParty && quests == compactQuests)) return;
        if (!on) { LeaveCompactPanel(); return; }
        if (!compactReady)
        {
            compactReady = true;
            var (list, goals) = Settings.ReadCompactPanel();
            compactPanel.Restore(list, goals);
            compactPanel.Chosen += () => Settings.SaveCompactPanel(compactPanel.Open, compactPanel.MissionOpen);
            compactPanel.Changed += PlaceCompactParts;
            compactPanel.Opened += () =>        // one thing of the controls is open at a time
            {
                SetTouchOpen(TouchOpen.None);
                phoneChat?.Close();
            };
        }
        if (!compactOn)
        {
            HomeTouchPart(TouchHudPart.Party);
            HomeTouchPart(TouchHudPart.Quests);
        }
        compactOn = true;
        if (members == null) (compactPanel.Members, compactPanel.Buttons, compactPanel.Vote) = (0, 0, 0);
        if (quests == null) (compactPanel.HasQuest, compactPanel.Mission) = (false, 0);
        else if (quests != compactQuests) questGuideSide.SetPageRows(QuestGuideController.AllRows);     // the panel cuts the pages itself
        (compactParty, compactQuests) = (members, quests);
        if (members != null) members.Compact = compactPanel;
        if (quests != null) quests.Compact = compactPanel;
        touchPlaceLayout = -1;      // the places are found again in this frame
    }

    /// <summary>Both parts stand as on a computer again.</summary>
    void LeaveCompactPanel()
    {
        if (!compactOn) return;
        compactOn = false;
        if (compactParty != null && party?.Part == compactParty) { compactParty.Compact = null; HomeCompactPart(partyMovie); }
        if (compactQuests != null && questGuideSide?.Part == compactQuests) { compactQuests.Compact = null; HomeCompactPart(questGuide); }
        (compactParty, compactQuests) = (null, null);
        touchPlaceLayout = -1;
    }

    /// <summary>Asks the places for the panel's; it may open down to what is below it there, or as far as its greatest height.</summary>
    void SetCompactPlace()
    {
        float mm = touchLayout.PxPerMm;
        touchPlaces.SetNew(TouchHudPart.QuestStrip, (float)CompactPanel.Width * CompactUnit, CompactHighMm * mm, CompactLeastMm * mm);
    }

    /// <summary>Puts the panel to the place found; with none it keeps the one it had, and the compact controls put it away.</summary>
    void TakeCompactPlace()
    {
        if (!compactOn) return;
        if (touchPlaces.Width(TouchHudPart.QuestStrip) > 0f)
        {
            compactAt = new Vector2(Mathf.Round(touchPlaces.X(TouchHudPart.QuestStrip)), Mathf.Round(touchPlaces.Y(TouchHudPart.QuestStrip)));
            compactPanel.Room = touchPlaces.Height(TouchHudPart.QuestStrip) / CompactUnit;      // not what is free below: the chat comes after it
        }
        PlaceCompactParts();
    }

    void PlaceCompactParts()
    {
        if (!compactOn) return;
        if (compactParty != null) PlaceCompactPart(partyMovie, compactAt);
        if (compactQuests != null) PlaceCompactPart(questGuide, compactAt + new Vector2(0f, Mathf.Round((float)compactPanel.Now.QuestY * CompactUnit)));
    }

    /// <summary>Scales and moves a part by its loader, so that its own corner is at a point of the window.</summary>
    void PlaceCompactPart(MovieDialog m, Vector2 at)
    {
        if (!IsInstanceValid(m) || m.Released || m.Player?.HostLoader is not { } loader || m.Host?.Entity is not Ms2.Avm2.Flash.AsDisplayObject e) return;
        var window = m.View.GetGlobalTransformWithCanvas();
        double unit = Mathf.Abs(window.Scale.X);
        if (unit <= 0) return;
        double scale = CompactUnit / unit;
        ShiftCompactLoader(loader, scale, (at.X - window.Origin.X) / unit - scale * e.Matrix.Tx, (at.Y - window.Origin.Y) / unit - scale * e.Matrix.Ty);
    }

    static void HomeCompactPart(MovieDialog m)
    {
        if (IsInstanceValid(m) && !m.Released && m.Player?.HostLoader is { } loader) ShiftCompactLoader(loader, 1, 0, 0);
    }

    static void ShiftCompactLoader(Ms2.Avm2.Flash.AsDisplayObject loader, double scale, double x, double y)
    {
        var t = loader.Matrix;
        if (t.A == scale && t.D == scale && t.Tx == x && t.Ty == y) return;
        (t.A, t.D, t.Tx, t.Ty) = (scale, scale, x, y);
        loader.Matrix = t;
        loader.ScriptMoved();
    }

    /// <summary>A finger came down: whether that is beside the open list. Asked now, because the mouse button Godot makes of the
    /// finger is up before the finger is, and may have opened the list.</summary>
    void FingerBesideCompactList(int f, Vector2 at, Viewport vp)
    {
        compactBeside &= ~(1u << f);
        if (!compactOn || !compactPanel.Now.List || !touchUp || PhoneWindows.TakesFingers) return;     // a window in front has every finger
        if (touchLayout.Hit(at.X, at.Y) == TouchButton.None && !CompactPanelAt(at) && !TouchRoute.IsWindow(TouchLayerAt(vp, at))) compactBeside |= 1u << f;
    }

    /// <summary>A finger was lifted: a tap beside the open list closes it, and still does what it does there. A drag, a tap on a
    /// button of the controls and one on a window leave it open.</summary>
    void TapBesideCompactList(int f, Vector2 at, bool lost)
    {
        if ((compactBeside & 1u << f) == 0) return;
        compactBeside &= ~(1u << f);
        if (compactOn && !lost && touchUp && !TouchSlipped(f, at)) compactPanel.OpenList(false);
    }

    /// <summary>One of the panel's parts lies under a point.</summary>
    bool CompactPanelAt(Vector2 at) => compactOn && (CompactPartAt(partyMovie, at) || CompactPartAt(questGuide, at));

    /// <summary>The open list lies under a point. One quest needs more height than the smallest place has, and then reaches over
    /// a button's edge: the finger is the list's there until it closes.</summary>
    bool CompactListAt(Vector2 at) => compactOn && compactPanel.Now.List && CompactPartAt(questGuide, at);

    static bool CompactPartAt(MovieDialog m, Vector2 at) => IsInstanceValid(m) && MovieDialog.IsViewShown(m) && m.View.HitsShapesAt(at);
}
