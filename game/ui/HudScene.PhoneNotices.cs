using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>Port extension, not in the client: the notice lines (uisystemtext) in a size a phone can show
/// (<see cref="PhoneNotices"/>). Tablets and the desktop keep the client's.</summary>
public partial class HudScene
{
    readonly PhoneNotices phoneNotices = new();

    /// <summary>What hangs or stands beside the lines at the screen's upper edge; a mirrored layout has it on the other side.</summary>
    static readonly TouchHudPart[] BesideNotices =
        [TouchHudPart.QuestStrip, TouchHudPart.Party, TouchHudPart.Quests, TouchHudPart.ChatLine, TouchHudPart.Navigator, TouchHudPart.Minimap];

    /// <summary>Per frame, between the movie's frame and its drawing: a text the movie hands on in that frame is never drawn unfitted.
    /// Nothing is set while nothing changed, and nothing asked while no line shows.</summary>
    void TickPhoneNotices()
    {
        if (systemText is not { Released: false } m || m.Host?.Entity is not AsContainer entity) return;
        if (PhoneWindows.Form != WindowForm.Phone)
        {
            if (m.Fitted == null) return;
            phoneNotices.Restore();
            m.FitTo(null);
            return;
        }
        if (phoneNotices.Idle(entity)) return;
        m.FitTo(phoneNotices.Place(entity, NoticeRoomNow(m)));
    }

    NoticeRoom NoticeRoomNow(MovieDialog m)
    {
        var screen = PhoneUi.ScreenOf(GetWindow());
        float left = screen.Left, right = screen.Width - screen.Right, over = Mathf.Max(FirstRunScaleBanner.Bottom, UpdateNoticeBanner.Bottom);
        float floor = screen.Height - TouchDisplay.Keyboard(GetViewport());
        if (touchPlaced && !PhoneWindows.Covers)    // a phone's window hides them all
        {
            foreach (var part in BesideNotices)
            {
                var box = TouchPlaceBox(part);
                if (box.Size.X <= 0f) continue;
                if (box.GetCenter().X < screen.Width * .5f) left = Mathf.Max(left, box.End.X);
                else right = Mathf.Min(right, box.Position.X);
            }
            if (TouchPlaceBox(TouchHudPart.BossBar) is { Size.X: > 0f } bar) over = Mathf.Max(over, bar.End.Y);
            if (TouchPlaceBox(TouchHudPart.Buttons) is { Size.X: > 0f } buttons) floor = Mathf.Min(floor, buttons.Position.Y);
        }
        return NoticeRoom.Of(screen, Settings.TextSize / 100.0, m.PcPlace.Scale, over, floor, left, right);
    }
}
