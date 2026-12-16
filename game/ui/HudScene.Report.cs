using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The report window: UIReportDialog (0x4e86, movie uireportdialog) with its C++ side as <see cref="ReportDialogController"/>.
/// Dispatches all six CClientPlatformBase::vfunc_48 (@0x140c75e70, ms2clientplatformbase.cpp:366-402) categories:
/// 0 character, 1 chat line, 2 wall poster, 3 design item, 4 home / real estate page, and 7 pet; its send goes out as
/// RequestReport through the live session.
/// </summary>
public partial class HudScene
{
    ReportDialogController report;      // from open until the close
    MovieDialog reportMovie;            // the movie, from open until the unload

    bool ReportOpen => report != null && !report.IsClosed;

    /// <summary>CClientPlatformBase::vfunc_48 (@0x140c75e70, ms2clientplatformbase.cpp:366-402): returns when the report
    /// dialog is already open (FUN_141924630() == 1); otherwise applies the target for cases 0/1/2/3/4/7, opens the dialog
    /// (FUN_141924680) and plays PlaySystemSound("PremiumShop_ReportSiren").</summary>
    bool OpenReport(UserReportData data)
    {
        if (data == null || ReportOpen) return false;
        if (reportMovie != null) { reportMovie.Host.Unload(); reportMovie.QueueFree(); reportMovie = null; }
        var c = new ReportDialogController
        {
            Common = hudModel.Tables.Common,
            Send = p =>
            {
                if (Ms2Godot.Net.LiveSession.Instance is { } live) live.SendBuddy(p);
                else GD.Print($"report: offline, not sent: {p}");
            },
            Buddies = CommunityBook(),
        };
        if (!c.ApplyReport(data)) return false;
        c.SystemNotice += text => SystemNoticeText(text);
        c.TargetBlocked += BlindReported;
        c.BannerBlinded += id => Ugc().RemoveBanner(id);                       // uireportdialog.cpp:438
        c.DesignItemBlinded += key =>                                          // uireportdialog.cpp:443, NotifyBlindTarget
        {
            meratMarket?.OnBlindTarget(key);
            blueprintMarket?.OnBlindTarget(key);
        };
        c.Unloaded += () => { reportMovie?.Host.Unload(); reportMovie?.QueueFree(); reportMovie = null; };
        report = c;
        reportMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"report: load={reportMovie.Loaded} type={data.Type} target={data.Target}");
        uiRoot.AddChild(reportMovie);
        FieldAudio.Instance?.PlayUi(ReportDialogController.SirenSound);
        return true;
    }

    /// <summary>BlockReportedTarget's blinds (uireportdialog.cpp:435-447): a wall poster's upload id on list 2, a design
    /// item's id on list 3, a real estate page's name on list 4 (<see cref="BlindList"/>, written to the account folder).
    /// The poster's banner refresh (CUgcManager FUN_1418885b0) is <see cref="Ms2.Ui.Hud.UgcManager.RemoveBanner"/>; the design
    /// item's NotifyBlindTarget is ReportDialogController.DesignItemBlinded, which redraws the open markets' row.</summary>
    static void BlindReported(Ms2.Net.Packets.ReportKind kind, long id, string target)
    {
        var list = GameOptions.Blind;
        switch (kind)
        {
            case Ms2.Net.Packets.ReportKind.WallPoster: list.BlockId(2, (ulong)id); break;
            case Ms2.Net.Packets.ReportKind.DesignItem: list.BlockId(3, (ulong)id); break;
            case Ms2.Net.Packets.ReportKind.RealEstate: list.Block(4, target); break;     // m_strTarget, not the page id
        }
    }

    /// <summary>OnReport (uicommon.cpp:310-328) -> CClientPlatformBase::vfunc_48 (ms2clientplatformbase.cpp:366-402):
    /// UIReportDialog::FUN_141ab9c50(owner, name, 0, 0) for another player's house plot.</summary>
    bool OpenReportRealEstate(long ownerAccountId, string name)
        => OpenReport(UserReportData.RealEstate(ownerAccountId, name ?? "", 0, 0));

    /// <summary>ReportProduct (@0x140ec1340, uimeratmarketcommon.cpp:1223-1256): refuses own product with common notice 0x8ae,
    /// else opens the design item report (case 3).</summary>
    void OpenReportDesignItem(Ms2.Net.Packets.MeratKey productKey, long targetId, string itemName, string sellerName)
    {
        string localName = hudModel.HasLocalPlayer ? hudModel.Player.Name : "";
        if (!UserReportData.TryDesignItem(localName, productKey, targetId, itemName, sellerName, out var data))
        {
            SystemNoticeText(hudModel.Tables.Common(UserReportData.SelfProductNotice));
            return;
        }
        OpenReport(data);
    }
}
