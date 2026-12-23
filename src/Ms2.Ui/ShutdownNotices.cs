using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// The server's closing as CClientPlatformNexonKorea shows it (unit_140c77ab0_clientplatformnexonkorea.cpp): the ShutdownNotice
/// packet (@0x140c78260) keeps the closing time, or says goodbye and shows the exit box; the frame's update (@0x140c77e80)
/// shows a system notice 30, 15 and 5 minutes before the time.
/// </summary>
public sealed class ShutdownNotices
{
    public Func<long> ServerNow = () => 0;
    public Func<long> ZoneOffset = () => 0;
    /// <summary>GetStringCommon.</summary>
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>ShowSystemNotice(text, type, 1); null while there is no HUD.</summary>
    public Action<string, int> Notice;
    /// <summary>FUN_140d73c60: show a message box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The RequestQuit of the goodbye.</summary>
    public Action SendQuit = () => { };

    /// <summary>g_nShutdownTime (0x143ab2908).</summary>
    public long Time { get; private set; }
    /// <summary>g_socketClosing (0x143ab2910): the server closes this connection, so its end shows no disconnect box
    /// (CGameSocket::OnClose, gamesocket.cpp:228) and starts no reconnect (reconnectionmanagercli.cpp:63).</summary>
    public bool Closing { get; private set; }

    string message = "";            // DAT_143ab2d78
    uint? lastTick;
    readonly bool[] noticed = new bool[3];      // g_aShutdownNoticed: each once in a client run, whatever time comes later
    /// <summary>The seconds before the closing that each notice covers: over the first, up to the second.</summary>
    static readonly (int Over, int UpTo)[] Windows = { (1740, 1800), (840, 900), (240, 300) };

    /// <summary>The notices that came while <see cref="Notice"/> was null: the client has its HUD's text from the login on,
    /// ours comes with the field.</summary>
    readonly List<(Func<string> Text, int Type)> held = new();

    /// <summary>The packet, @0x140c78260.</summary>
    public void Apply(ShutdownNoticePacket packet)
    {
        switch (packet)
        {
            case ShutdownNoticePacket.ClosingTime t: Time = t.Time; break;
            case ShutdownNoticePacket.Quit q:
                Closing = true;
                message = q.Text;
                SendQuit();
                Box(q.TitleId);
                break;
            case ShutdownNoticePacket.Notice n: Say(() => n.Text, 3); break;
        }
    }

    /// <summary>The frame's update, @0x140c77e80: looks once a second.</summary>
    public void Tick(uint now)
    {
        lastTick ??= now;
        if (Time <= 0 || now - lastTick.Value < 1000) return;
        lastTick = now;
        long remain = Time - ServerNow();
        int i = Array.FindIndex(Windows, w => remain > w.Over && remain <= w.UpTo);
        if (i < 0 || noticed[i]) return;
        noticed[i] = true;
        int hour = Quest.QuestTime.LocalTm(Time, ZoneOffset()).Hour;
        Say(() => Quest.ClientFormat.Format(Common(0x9a5) ?? "", hour), 1);
    }

    /// <summary>The end of a field's load while the connection closes: the box again (worldservice_1.cpp:6933-6941).</summary>
    public void FieldLoaded() { if (Closing) Box(0x219); }

    /// <summary>Shows the held notices; the HUD calls it once <see cref="Notice"/> is set.</summary>
    public void ShowHeld()
    {
        if (Notice == null) return;
        foreach (var (text, type) in held) Notice(text(), type);
        held.Clear();
    }

    /// <summary>The session ends: the time comes with the next login again. The shown notices stay shown.</summary>
    public void LeaveGame()
    {
        Time = 0;
        Closing = false;
        message = "";
        held.Clear();
    }

    void Say(Func<string> text, int type)
    {
        if (Notice != null) Notice(text(), type);
        else held.Add((text, type));
    }

    void Box(int titleId)
    {
        var box = MessageBoxQueue.Create(0, message, null, LoginRefusalBox.MaintenanceExitTag);
        box.Title = Common(titleId);
        ShowBox(box);
    }
}
