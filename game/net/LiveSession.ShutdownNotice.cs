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
        SendQuit = () => { if (game == null) return; game.ClientClosing = true; Send(new ShutdownQuit()); },   // the flag first: the server answers with the close
    };

    void OnShutdownNotice(ShutdownNoticePacket packet)
    {
        GD.Print($"live: shutdown notice {packet}");
        ShutdownNotices.Apply(packet);
    }
}
