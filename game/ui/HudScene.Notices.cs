using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The upper HUD's scrolling notice (UIUpperHudDialog, uiupperhuddialog.cpp:598, :956): the live session's game rule texts
/// (<see cref="GameNotices"/>, the StringBoard, StringBoardLink and hot time game events) and hot time events feed
/// <see cref="Ms2.Ui.Hud.UpperHudController"/>; a change of the game events pulls the joined text (OnGameEventChanged ->
/// ShowPendingNotice), a click on the notice navigates the web browser 0x4e6a to the link.
/// </summary>
public partial class HudScene
{
    Action unwatchGameNotices;

    void WatchNotices()
    {
        unwatchGameNotices?.Invoke();
        unwatchGameNotices = null;
        if (upperHudSide == null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;   // offline there are no game events
        var hud = upperHudSide;
        hud.HotTimes = live.HotTimes;
        hud.Notices = live.Notices;
        hud.Party = live.Party;
        Action<Ms2.Net.Packets.PartyMessage> partyApplied = _ => hud.UpdateSearchDungeon();   // handler 0x53 (OnSearchDungeonPacket)
        live.Party.Applied += partyApplied;
        Action changed = hud.ShowPendingNotice;
        Action<string> open = OpenNoticeLink;
        live.Notices.Changed += changed;
        hud.OpenLink += open;
        unwatchGameNotices = () =>
        {
            live.Notices.Changed -= changed;
            live.Party.Applied -= partyApplied;
            hud.OpenLink -= open;
        };
        hud.ShowPendingNotice();
        hud.UpdateSearchDungeon();
    }

    /// <summary>OpenEventBrowser (uiupperhuddialog.cpp:537): UIWebBrowserBase::Navigate(FUN_1401d4330(link, 0), once) of 0x4e6a, the
    /// link narrowed to the data's code page (<see cref="CodePageText"/>); with no page backend the system browser, as the other
    /// in-client links.</summary>
    void OpenNoticeLink(string url)
    {
        url = CodePageText.Narrow(url, CodePageText.ForRegion(TablePath.Region(e => assets.Packs.Exists("Xml", e))));
        if (WebBrowser.Service.Pages != null) NavigateInClient(url);
        else WebBrowser.NavigateOutside(url);
    }
}
