using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The beauty list, UIBeautyListDialog (0x4efe, movie uibeautylistdialog) as <see cref="BeautyListDialogController"/>: opened by the
/// game menu's beauty entry (17) and its key (400024, ToggleDialog(0x4efe), keytable.cpp:849). Its three buttons send Beauty mode 10
/// with the kind, or ask the goto-map box first (uibeautylistdialog.cpp:107-150). Offline the send is logged.
/// </summary>
public partial class HudScene
{
    BeautyListDialogController beautyList;
    MovieDialog beautyListMovie;

    bool BeautyListOpen => beautyList != null && !beautyList.IsClosed;
    /// <summary>Scripted runs and tests: the list is up.</summary>
    public bool BeautyListIsOpen => BeautyListOpen;

    void ToggleBeautyList()
    {
        if (BeautyListOpen) { beautyList.Close(); return; }
        if (GuideRefusesOpen("BeautyListDialog")) return;
        if (beautyListMovie != null) { beautyListMovie.Host.Unload(); beautyListMovie.QueueFree(); beautyListMovie = null; }
        var c = new BeautyListDialogController
        {
            Send = p =>
            {
                if (Ms2Godot.Net.LiveSession.Instance is { } l) l.SendBeauty(p);
                else GD.Print($"beauty list: {p.GetType().Name} not sent (offline)");
            },
            HasPlayer = () => HasLocalPlayerNode,
            FieldId = () => Ms2Godot.Net.LiveSession.Instance?.FieldId ?? 0,
            CanMoveFromHere = BeautyCanMoveFromHere,
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (beautyListMovie == m) beautyListMovie = null;
        };
        beautyList = c; beautyListMovie = m;
        uiRoot.AddChild(m);
    }
}
