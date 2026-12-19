using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The massive event pane (UIMassiveEvent, 0x4e4c, uimassiveevent.cpp): CUIService registers it at init (uiservice.cpp:2333)
/// and loads it with the game scene 0x620001d (uiservice.cpp:813), into the movie layer 0x1e (CommonDepth.MassiveEvent);
/// the MassiveEvent packet drives it (CSceneStateGame::OnMassiveEvent, @0x141722f70), its vfunc_15 runs the step countdown
/// each frame, and the game scene's field unload clears its stage (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1153). It is
/// kept across relayouts. The event intro (UIEventIntroduce, 0x4f06, uieventintroduce.cpp) loads with the same scene after it
/// (uiservice.cpp:820/887) into the same layer; MassiveEvent kind 7 and the rank duel's Pvp 0x1a-0x1f drive it.
/// </summary>
public partial class HudScene
{
    CanvasLayer massiveEventLayer;      // CommonDepth.MassiveEvent (30): over the dialogs and the cinematic, under the HUD's top layers
    MovieDialog massiveEventMovie;
    MassiveEventController massiveEvent;
    MovieDialog eventIntroduceMovie;
    EventIntroduceController eventIntroduce;
    /// <summary>The event intro 0x4f06 once its movie is loaded, else null.</summary>
    public EventIntroduceController EventIntroduce => eventIntroduce is { Host.Entity: not null } c ? c : null;
    Action unwatchMassiveEvent;

    void MassiveEventPane()
    {
        if (massiveEvent != null) return;
        massiveEvent = new MassiveEventController
        {
            NowMs = () => (uint)Time.GetTicksMsec(),
            // PlaySystemSound (table/systemsound.xml through the audio bank); the print is the no-bank fallback
            SystemSound = key => { if (FieldAudio.Instance?.PlayUi(key) != true) NotApplied.Print($"massive event: system sound {key} is not played"); },
            ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind),
            Text = t => Notices?.Text(t) ?? t.Text ?? "",
            EventIntroduce = () => EventIntroduce,
            ClientSize = () =>
            {
                var size = (Vector2)ScreenMode.PixelSize(GetWindow());
                return ((int)size.X, (int)size.Y, UiScale.MovieScale(size));
            },
        };
        // over the HUD, the talk (28) and the dialogs, as layer 30 is over the dialog layer 25, and under the message box (34): a
        // canvas number of its own between those (UiCanvasOrder.MassiveEvent), since the box's canvas has another parent
        massiveEventLayer = new CanvasLayer { Layer = UiCanvasOrder.MassiveEvent, Offset = UiScale.MovieOrigin };
        MovieLayerHost.Bind(massiveEventLayer, Ms2.Ui.CommonDepth.MassiveEvent);
        AddChild(massiveEventLayer);
        massiveEventMovie = new MovieDialog(assets, massiveEvent, hudModel, ScreenMode.PixelSize(GetWindow()));
        massiveEventLayer.AddChild(massiveEventMovie);
        eventIntroduce = new EventIntroduceController();
        eventIntroduceMovie = new MovieDialog(assets, eventIntroduce, hudModel, ScreenMode.PixelSize(GetWindow()));
        massiveEventLayer.AddChild(eventIntroduceMovie);
        if (Net.LiveSession.Instance is { } live)
        {
            Action<Ms2.Net.Packets.MassiveEventMessage> on = massiveEvent.Apply;
            live.MassiveEventReceived += on;
            unwatchMassiveEvent = () => live.MassiveEventReceived -= on;
        }
    }

    /// <summary>UIMassiveEvent::vfunc_15 (@0x1419f5a30): the step countdown.</summary>
    void MassiveEventTick() => massiveEvent?.Tick();

    void MassiveEventUnwatch()
    {
        unwatchMassiveEvent?.Invoke();
        unwatchMassiveEvent = null;
    }
}
