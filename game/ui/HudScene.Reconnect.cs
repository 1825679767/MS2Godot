using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// Hosts UIReconnectTopLayerNotify (0x4f78, CommonDepth.PopupDialog = 0x1a, uireconnecttoplayernotify.cpp) on the HUD
/// while <see cref="Ms2Godot.Net.LiveSession"/> is reconnecting.
/// </summary>
public partial class HudScene
{
    CanvasLayer reconnectNotifyLayer;
    MovieDialog reconnectNotify;
    ReconnectTopLayerNotifyController reconnectNotifySide;
    Action unwatchReconnect;

    void ReconnectNotifySlot(Control _)
    {
        if (reconnectNotifyLayer != null) return;
        reconnectNotifyLayer = new CanvasLayer { Layer = UiCanvasOrder.Dialogs, Offset = UiScale.MovieOrigin };
        MovieLayerHost.Bind(reconnectNotifyLayer, ReconnectTopLayerNotifyController.DepthLayer);
        AddChild(reconnectNotifyLayer);
    }

    void WatchReconnect(Ms2Godot.Net.LiveSession live)
    {
        UnwatchReconnect();
        if (live == null) return;
        Action<int, int> onProgress = ShowReconnectNotify;
        Action onHidden = HideReconnectNotify;
        live.ReconnectProgress += onProgress;
        live.ReconnectProgressHidden += onHidden;
        unwatchReconnect = () =>
        {
            live.ReconnectProgress -= onProgress;
            live.ReconnectProgressHidden -= onHidden;
            HideReconnectNotify();
        };
    }

    void UnwatchReconnect()
    {
        unwatchReconnect?.Invoke();
        unwatchReconnect = null;
    }

    void ShowReconnectNotify(int attempt, int max)
    {
        if (reconnectNotifyLayer == null || assets == null || !IsInsideTree()) return;
        if (reconnectNotify == null)
        {
            reconnectNotifySide = new ReconnectTopLayerNotifyController();
            reconnectNotifySide.SetRetryCount(attempt, max);
            reconnectNotifySide.Cancelled += () =>
            {
                HideReconnectNotify();
                Ms2Godot.Net.LiveSession.Instance?.CancelReconnect();
            };
            reconnectNotify = new MovieDialog(assets, reconnectNotifySide, NewModel(), ScreenMode.PixelSize(GetWindow()));
            reconnectNotifyLayer.AddChild(reconnectNotify);
            if (reconnectNotify.View is { } v)
            {
                v.LiveWhileHeld = static () => true;   // Cancel answers while everything under it waits for the connection
                v.AllowInPhotoMode = true;
                v.OverLoadingCover = true;             // a map change may be under way when the connection is lost
            }
            TickReconnectNotify();
        }
        else
        {
            reconnectNotifySide?.SetRetryCount(attempt, max);
        }
    }

    /// <summary>Each frame: the notice stands over the loading cover while that is drawn, else in its own place under the message
    /// box. An npc talk, a cut scene and the hide-UI key take the notice's movie layer away, as in the client. Not while the
    /// connection is being taken up again (<see cref="Ms2.Ui.InputBlock.ConnectionHeld"/>): what is on the screen then takes no
    /// input, and only the notice says why and has the way out.</summary>
    void TickReconnectNotify()
    {
        if (reconnectNotify == null) return;
        bool drawn = MovieLayerHost.Layers.IsVisible(ReconnectTopLayerNotifyController.DepthLayer);
        bool over = !drawn && Ms2.Ui.InputBlock.ConnectionHeld();
        if (reconnectNotifyLayer.Visible != (drawn || over)) reconnectNotifyLayer.Visible = drawn || over;
        // the movie follows its layer by itself too (MovieDialog.LayerChanged)
        if (reconnectNotify.View is { } view && view.Visible != (drawn || over)) view.Visible = drawn || over;
        int layer = over || Ms2.Ui.FieldMoveCover.Up || World.FieldContents.CoverUp ? UiCanvasOrder.OverLoadingCover : UiCanvasOrder.Dialogs;
        if (reconnectNotifyLayer.Layer != layer) reconnectNotifyLayer.Layer = layer;
    }

    void HideReconnectNotify()
    {
        if (reconnectNotify != null)
        {
            reconnectNotify.Host?.Unload();
            reconnectNotify.QueueFree();
            reconnectNotify = null;
        }
        reconnectNotifySide = null;
    }
}
