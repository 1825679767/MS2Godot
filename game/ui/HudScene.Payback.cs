using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The merat payback window, UIPaybackDialog (0x4f93, movie uipaybackdialog) as <see cref="PaybackDialogController"/> over the session's
/// <see cref="PaybackManager"/>. Opened by the game menu's payback entry (FUN_14193d700, <see cref="GameMenuActions.TogglePayback"/>).
/// </summary>
public partial class HudScene
{
    PaybackDialogController payback;
    MovieDialog paybackMovie;

    bool PaybackOpen => payback != null && !payback.IsClosed;
    /// <summary>Whether the window is up (the live run's check).</summary>
    public bool PaybackOpenScripted => PaybackOpen;

    /// <summary>The menu's m_isEnabled UIPaybackDialog::IsPaybackAvailable (@0x140e6f890).</summary>
    bool PaybackAvailable() => Ms2Godot.Net.LiveSession.Instance?.Payback.IsAvailable() == true;

    /// <summary>
    /// UIGameMenuDialog::FUN_14193d700 (@0x14193d700, uigamemenudialog.cpp:2238-2253): nothing without feature 0x109;
    /// content shutdown 0x6f shows notice 0x2f7; the reset window closes the window and shows box 0xd4f; a payback that is
    /// not available closes it and shows s_payback_error_uiopen_end_time; else ToggleDialog(0x4f93).
    /// </summary>
    void PaybackMenu()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var manager = live.Payback;
        if (!manager.FeatureEnabled()) return;
        if (manager.ContentShutdown())
        {
            SystemNoticeText(hudModel.Tables.Common(PaybackManager.ShutdownNoticeId) ?? "");
        }
        else if (manager.IsResetWindow())
        {
            if (PaybackOpen) payback.Close();
            ShowPaybackBox(hudModel.Tables.Common(0xd4f));
        }
        else if (!manager.IsAvailable())
        {
            if (PaybackOpen) payback.Close();
            ShowPaybackBox(hudModel.Tables.Common("s_payback_error_uiopen_end_time"));
        }
        else if (PaybackOpen) payback.Close();
        else OpenPayback();
    }

    /// <summary>PaybackManagerClient::TogglePaybackDialog (@0x140a8b290, paybackmanagerclient.cpp:148), the market's button: nothing
    /// without a payback, box 0xd4f in the reset window, else the window opens or closes.</summary>
    void TogglePayback()
    {
        if (Ms2Godot.Net.LiveSession.Instance?.Payback is not { } manager || !manager.IsAvailable(notify: true)) return;
        if (manager.IsResetWindow()) ShowPaybackBox(hudModel.Tables.Common(0xd4f));
        else if (PaybackOpen) payback.Close();
        else OpenPayback();
    }

    static void ShowPaybackBox(string text) => MessageBoxQueue.Show(MessageBoxQueue.Create(0, text ?? "", null, ""));

    void OpenPayback()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (GuideRefusesOpen("PaybackDialog") || PaybackOpen) return;
        if (paybackMovie != null) { paybackMovie.Host.Unload(); paybackMovie.QueueFree(); paybackMovie = null; }
        var c = new PaybackDialogController(live.Payback)
        {
            HasLocalPlayer = () => hudModel.HasLocalPlayer,
            Notice = SystemNoticeText,
            SalePrice = live.SaleEvents.SalePrice,
            HasEnoughCurrency = (payType, amount) => payType switch
            {
                1 => hudModel.Player.Mesos >= amount,
                9 => hudModel.Player.RedMerat >= amount,
                3 => Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) >= amount,
                _ => false,
            },
            ItemTab = id => live.Inventory?.TabOfItem(id) ?? -1,
            EmptySlotCount = tab => EmptyBagCells(live.Inventory, tab),
            InventoryTabName = InventoryTabName,
            OpenMarketBill = OpenMarketBill,
        };
        if (liveShop != null) c.Purchases = liveShop.Purchases;   // CMeratMarketMan's one queue, shared with the shop and the markets
        live.DailyReset += c.OnDailyReset;                 // the 0x10b handler the dialog registers in its constructor
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            live.DailyReset -= c.OnDailyReset;             // and unregisters in its destructor
            m.Host.Unload();
            m.QueueFree();
            if (paybackMovie == m) paybackMovie = null;
        };
        payback = c; paybackMovie = m;
        GD.Print($"payback: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>CloseClosableDialogs at the scene's leave: the open window closes now, so its daily reset hook comes off the session.</summary>
    void ClosePaybackAtLeave()
    {
        if (payback != null && paybackMovie != null) payback.CloseAtOnce();
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string PaybackText()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var p = live?.Payback;
        return $"{(PaybackOpen ? "open" : "closed")} load={paybackMovie?.Loaded} available={p?.IsAvailable()} level={p?.Level} merat={p?.Merat} products={p?.Products.Count}";
    }
}
