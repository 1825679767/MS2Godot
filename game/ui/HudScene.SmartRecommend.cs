using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UISmartRecommendNotifyDialog (0x4e9e, uismartrecommendnotifydialog) and UISmartRecommendBillingDialog (0x4e9f,
/// uismartrecommendbillingdialog), opened by CGuideActionSmartRecommend (guideaction.cpp:1237).
/// </summary>
public partial class HudScene
{
    SmartRecommendNotifyDialogController smartRecommendNotify;
    MovieDialog smartRecommendNotifyMovie;
    SmartRecommendBillingDialogController smartRecommendBilling;
    MovieDialog smartRecommendBillingMovie;
    bool smartRecommendWatched;
    Action unwatchSmartRecommend;

    bool SmartRecommendNotifyOpen => smartRecommendNotify != null && !smartRecommendNotify.IsClosed && smartRecommendNotifyMovie != null;
    bool SmartRecommendBillingOpen => smartRecommendBilling != null && !smartRecommendBilling.IsClosed && smartRecommendBillingMovie != null;

    void WatchSmartRecommend()
    {
        if (smartRecommendWatched) return;
        smartRecommendWatched = true;
        var live = Ms2Godot.Net.LiveSession.Instance;
        Action<int> onRequested = code => OpenSmartRecommendNotify(code);
        Action<SmartRecommendBillingReply> onReply = reply => smartRecommendBilling?.OnPacket(reply);
        if (live != null)
        {
            live.SmartRecommendRequested += onRequested;
            live.SmartRecommendBillingReceived += onReply;
        }
        unwatchSmartRecommend = () =>
        {
            if (live != null)
            {
                live.SmartRecommendRequested -= onRequested;
                live.SmartRecommendBillingReceived -= onReply;
            }
            if (smartRecommendNotify != null && smartRecommendNotifyMovie != null) smartRecommendNotify.CloseAtOnce();
            if (smartRecommendNotifyMovie != null) { smartRecommendNotifyMovie.Host.Unload(); smartRecommendNotifyMovie.QueueFree(); smartRecommendNotifyMovie = null; }
            smartRecommendNotify = null;
            if (smartRecommendBilling != null && smartRecommendBillingMovie != null) smartRecommendBilling.CloseAtOnce();
            if (smartRecommendBillingMovie != null) { smartRecommendBillingMovie.Host.Unload(); smartRecommendBillingMovie.QueueFree(); smartRecommendBillingMovie = null; }
            smartRecommendBilling = null;
            smartRecommendWatched = false;
            unwatchSmartRecommend = null;
        };
    }

    public void OpenSmartRecommendNotify(int recommendCode)
    {
        var item = hudModel.Tables.SmartRecommend.Find(recommendCode);
        if (item == null) return;
        OpenSmartRecommendNotifyItem(item);
    }

    public void OpenSmartRecommendNotifyItem(SmartRecommendItem item)
    {
        if (item == null) return;
        if (GuideRefusesOpen("SmartRecommendNotifyDialog")) return;
        WatchSmartRecommend();
        if (SmartRecommendNotifyOpen) smartRecommendNotify.Close();
        if (smartRecommendNotifyMovie != null) { smartRecommendNotifyMovie.Host.Unload(); smartRecommendNotifyMovie.QueueFree(); smartRecommendNotifyMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        uint delayMs = (uint)Math.Max(0, FeatureElements.Constants(assets.Packs).Int("SmartRecommendNotify_DurationTick", 10_000));
        var c = new SmartRecommendNotifyDialogController
        {
            OpenBilling = OpenSmartRecommendBilling,
            PlaySound = key => FieldAudio.Instance?.PlayUi(key),
            ServerTick = () => (uint)Math.Max(0, live?.ServerTick ?? 0),
            CloseDelayMs = () => delayMs,
        };
        c.SetItem(item);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (smartRecommendNotifyMovie == m) { smartRecommendNotifyMovie = null; smartRecommendNotify = null; }
        };
        smartRecommendNotify = c;
        smartRecommendNotifyMovie = m;
        uiRoot.AddChild(m);
    }

    public void OpenSmartRecommendBilling(SmartRecommendItem item)
    {
        if (item == null) return;
        if (GuideRefusesOpen("SmartRecommendBillingDialog")) return;
        WatchSmartRecommend();
        if (SmartRecommendBillingOpen) smartRecommendBilling.Close();
        if (smartRecommendBillingMovie != null) { smartRecommendBillingMovie.Host.Unload(); smartRecommendBillingMovie.QueueFree(); smartRecommendBillingMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new SmartRecommendBillingDialogController
        {
            Send = p => live?.SendSmartRecommendBilling(p),
            PlayerMesos = () => hudModel.Player.Mesos,
            HasRequiredItem = (id, rank, count) =>
                live?.Items != null && live.Items.All.Where(s => s.Id == id && s.Rarity == rank).Sum(s => (long)s.Amount) >= count,
            SystemNoticeId = id => SystemNoticeText(hudModel.Tables.Common(id) ?? ""),
            OnPurchaseAccepted = _ => { if (SmartRecommendNotifyOpen) smartRecommendNotify.Close(); },
        };
        c.SetItem(item);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (smartRecommendBillingMovie == m) { smartRecommendBillingMovie = null; smartRecommendBilling = null; }
        };
        smartRecommendBilling = c;
        smartRecommendBillingMovie = m;
        uiRoot.AddChild(m);
    }

    void SmartRecommendTick()
    {
        if (SmartRecommendNotifyOpen) smartRecommendNotify.Tick();
    }
}
