using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    Ms2.Ui.ShutdownNotices shutdownNotices;
    /// <summary>The server's closing (CClientPlatformNexonKorea's ShutdownNotice handler and update); the HUD sets its notice line.</summary>
    public Ms2.Ui.ShutdownNotices ShutdownNotices => shutdownNotices ??= new Ms2.Ui.ShutdownNotices
    {
        ServerNow = () => ServerTime, ZoneOffset = () => Ms2.Net.MsTime.CalcZoneOffset,
        SendQuit = () => { if (game != null) Send(new ShutdownQuit()); },
    };

    void OnShutdownNotice(ShutdownNoticePacket packet)
    {
        GD.Print($"live: shutdown notice {packet}");
        ShutdownNotices.Apply(packet);
        if (ShutdownNotices.Closing) game?.Reconnection.Disable();   // ShouldReconnect: never while closing (reconnectionmanagercli.cpp:63)
    }
}
