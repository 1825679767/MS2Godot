using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UISystemMailNotifyDialog (0x4edc, movie uisystemmailnotifydialog), the user condition event's reward mail popup, as
/// <see cref="SystemMailNotifyDialogController"/>. The session keeps the controller (the C++ object lives for the run and takes the
/// UserConditionEvent packet with no movie); the HUD gives it its hooks, opens it on NotifyCompleteMyPC (FUN_1412a5e60) while a mail is
/// pending, makes a movie on each open and runs its 500 ms tick (vfunc_72) each frame.
/// </summary>
public partial class HudScene
{
    MovieDialog systemMailMovie;
    Action unwatchSystemMail;

    bool SystemMailOpen => systemMailMovie != null && Ms2Godot.Net.LiveSession.Instance?.SystemMailNotify is { IsClosed: false };

    void WatchSystemMail()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null || unwatchSystemMail != null) return;
        var c = live.SystemMailNotify;
        c.BoundModel = hudModel;
        c.NowMs = () => Time.GetTicksMsec();
        c.JobGroup = () => hudModel.HasLocalPlayer ? LocalJobs().JobGroupId : null;
        c.PlaySound = key => FieldAudio.Instance?.PlayUi(key);
        c.DialogOpen = () => SystemMailOpen;
        c.Open = OpenSystemMail;
        c.ChatCommand = text => live.SendChat(new Ms2.Net.Packets.UserChatRequest(0, text, "", 0));
        c.SubScene = () => MovieLayerHost.Layers.InFieldSubScene ? SystemMailNotifyDialogController.GameSubScene : 0;
        void OnUnloaded()
        {
            if (systemMailMovie == null) return;
            systemMailMovie.Host.Unload();
            systemMailMovie.QueueFree();
            systemMailMovie = null;
        }
        c.Unloaded += OnUnloaded;
        live.OwnPcCreated += c.OnOwnPcCreated;
        unwatchSystemMail = () =>
        {
            if (systemMailMovie != null) c.CloseAtSceneLeave();      // CloseClosableDialogs: flag 2 is not set
            c.Unloaded -= OnUnloaded;
            live.OwnPcCreated -= c.OnOwnPcCreated;
            c.Open = null;
            c.DialogOpen = () => false;
        };
        if (live.SelfObjectId >= 0) c.OnOwnPcCreated();     // the own PC came before this HUD
        live.Ontime.Flush();                                // an on-time event that came before this HUD
    }

    /// <summary>FUN_141924680 (uidialog.cpp:445): the movie made when it is not up.</summary>
    void OpenSystemMail()
    {
        if (SystemMailOpen || Ms2Godot.Net.LiveSession.Instance?.SystemMailNotify is not { } c) return;
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        systemMailMovie = m;
        GD.Print($"system mail: load={m.Loaded} shown={c.Shown} pending={c.Pending}");
        uiRoot.AddChild(m);
    }

    /// <summary>Scripted runs: the popup's state, for the log.</summary>
    public string SystemMailText()
    {
        var c = Ms2Godot.Net.LiveSession.Instance?.SystemMailNotify;
        return $"system mail open={SystemMailOpen} shown={c?.Shown} pending={c?.Pending} noticed={c?.Noticed} slot={c?.SlotKey} "
            + $"hideAt={c?.HideAt} url={(string.IsNullOrEmpty(c?.Url) ? "" : "set")}";
    }
}
