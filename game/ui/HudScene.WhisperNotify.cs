using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIWhisperNotifyDialog (0x4e5e, <see cref="WhisperNotifyController"/>): the whisper, gift and boss notices over the chat. The
/// game scene opens it with the HUD (UISceneGame's open list, uiservice.cpp:733, after the quest guide 0x4e43) and it stays.
/// A received whisper (uimessenger.cpp:2884), a gift mail (scenestategame.cpp:11630) and the side popup's boss notice
/// (uisidepopuptalk_1.cpp:273) reach it; it listens for downloaded profile pictures (vfunc_65's UGC listener).
/// </summary>
public partial class HudScene
{
    WhisperNotifyController whisperNotify;
    MovieDialog whisperNotifyMovie;
    Action unwatchWhisperNotify;

    void WhisperNotify(Control ui)
    {
        if (whisperNotifyMovie == null)
        {
            var images = Ms2Godot.Net.ProfileImageService.Images;
            var c = whisperNotify = new WhisperNotifyController
            {
                Ticks = () => (long)Time.GetTicksMsec(),
                ProfileImage = (id, picture) => images.Path(id, picture, true),     // FUN_141028be0(id, picture, 1, "")
                ProfileImagePath = key => images.ProfileImagePath(key, false),      // GetProfileImagePath(key, 0)
            };
            whisperNotifyMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        }
        ui.AddChild(whisperNotifyMovie);
        whisperNotifyMovie.Visible = !Settings.StreamerMode;
        WatchWhisperNotify();
    }

    void WatchWhisperNotify()
    {
        if (unwatchWhisperNotify != null || whisperNotify == null) return;
        var c = whisperNotify;
        var images = Ms2Godot.Net.ProfileImageService.Images;
        Action<long, string> ready = c.OnProfileImage;
        images.Ready += ready;
        ChatLog.WhisperNotify = (id, text, pic) =>
        {
            c.AddWhisper(id, text, pic);
            TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.Whisper);
        };
        unwatchWhisperNotify = () =>
        {
            images.Ready -= ready;
            if (ChatLog != null) ChatLog.WhisperNotify = null;
        };
    }
}
