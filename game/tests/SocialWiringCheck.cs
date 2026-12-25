using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/social_wiring.tscn) of three pieces the HUD joins, on the offline HUD:
/// <list type="number">
/// <item>the mail list's reply button toggles the write window (ReplyToMail, uimaillistdialog.cpp:585): the first reply opens it
/// with the mail, a second one closes it;</item>
/// <item>the player menu's trade request (UIPopUpMenu::SendTradeRequest, uipartydialog.cpp:3261) while a guide event holds the
/// trade window shut (UIDialog::vfunc_73, uidialog.cpp:668): the notice, nothing sent; after the hold it is sent;</item>
/// <item>a starting trade (CTradeManagerEx::OnTradeStarted, trademanagerex_1.cpp:533-535) closes the npc shop, the Meret market
/// and the bank before its own window opens.</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SocialWiringCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SocialWiringDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class SocialWiringDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o.GetType().GetField(name, Private)!.GetValue(o);
    void Check(bool ok, string what) { if (ok) return; failures++; GD.Print("social wiring: FAIL " + what); }
    void Finish()
    {
        GD.Print("social wiring: " + (failures == 0 ? "OK" : $"{failures} failures"));
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task<bool> Until(Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        return cond();
    }

    async Task Run()
    {
        try { await MailReply(); TradeRefusal(); await TradeStartCloses(); }
        catch (Exception e) { Check(false, "threw " + e); }
        Finish();
    }

    async Task MailReply()
    {
        hud.OpenMailScripted();
        var mail = (MailListController)Get(hud, "mail");
        mail.Book.AddIfNew(new MailInfo { Kind = 1, Id = 41, Sender = "Mapler", Title = "Hello", Content = "See you.", SentTime = 1_700_000_000 });
        Check(!hud.MailSendOpenScripted, "the write window is open before a reply");
        mail.OnCallback("onreply", new object[] { "42" });
        Check(!hud.MailSendOpenScripted, "a reply to an unknown mail opened the write window");
        mail.OnCallback("onreply", new object[] { "41" });
        Check(await Until(() => hud.MailSendOpenScripted, 60), "the first reply did not open the write window");
        Check(((MailSendDialogController)Get(hud, "mailSend")).HasReply, "the write window does not answer the mail");
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        mail.OnCallback("onreply", new object[] { "41" });
        Check(await Until(() => !hud.MailSendOpenScripted, 120), "a second reply did not close the write window");
    }

    /// <summary>In one frame: the session and the guide are the check's own, and are gone before the HUD's next frame.</summary>
    void TradeRefusal()
    {
        var instance = typeof(LiveSession).GetProperty(nameof(LiveSession.Instance))!;
        object before = instance.GetValue(null);
        var guideBefore = GuideManager.Current;
        var live = new LiveSession();
        AddChild(live);
        try
        {
            instance.SetValue(null, live);
            typeof(HudScene).GetField("tradesWatched", Private)!.SetValue(hud, false);
            typeof(HudScene).GetMethod("WatchTrades", Private)!.Invoke(hud, null);
            var sent = new List<IOutPacket>();
            live.Trades.Send = sent.Add;
            var guide = GuideManager.Current = new GuideManager(new GuideWorld());
            guide.AddDialogLimit("TradeDialogEx");
            int notices = hud.SystemNoticesScripted.Count;
            live.Trades.RequestTrade(9);
            Check(sent.Count == 0, "a trade request was sent while the guide holds the trade window");
            Check(hud.SystemNoticesScripted.Count == notices + 1, $"{hud.SystemNoticesScripted.Count - notices} notices for the refusal, want 1");
            guide.RemoveDialogLimit("TradeDialogEx");
            live.Trades.RequestTrade(9);
            Check(sent.Count == 1, $"{sent.Count} trade requests after the hold, want 1");
            Check(hud.SystemNoticesScripted.Count == notices + 1, "a notice without a hold");
            (Get(hud, "unwatchTrades") as Action)?.Invoke();
        }
        finally
        {
            GuideManager.Current = guideBefore;
            instance.SetValue(null, before);
            live.Free();
        }
    }

    /// <summary>The three windows open offline; the session is the check's own only while the trade starts.</summary>
    async Task TradeStartCloses()
    {
        object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private, Type.EmptyTypes)!.Invoke(hud, args);
        Call("OpenShop");
        hud.OpenMeratMarket();
        typeof(HudScene).GetMethod("ShowStoreWindow", Private, new[] { typeof(StoreDialogController) })!
            .Invoke(hud, new object[] { new StoreDialogController { Book = new() } });
        var shop = (Ms2.Ui.Shop.ShopController)Get(hud, "shop");
        var market = hud.MeratMarketDialog;
        var bank = (StoreDialogController)Get(hud, "store");
        // closing or closed: the close tween runs on after the call (UiController.Close)
        static bool Shut(Ms2.Ui.UiController c) => c.IsClosed || c.CloseRuns;
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(!Shut(shop) && market != null && !Shut(market) && !Shut(bank), "the shop, the market and the bank are not open before the trade");

        var instance = typeof(LiveSession).GetProperty(nameof(LiveSession.Instance))!;
        object before = instance.GetValue(null);
        var live = new LiveSession();
        AddChild(live);
        try
        {
            instance.SetValue(null, live);
            typeof(HudScene).GetField("tradesWatched", Private)!.SetValue(hud, false);
            Call("WatchTrades");
            live.Trades.FindPlayer = _ => new Ms2.Ui.TradePartner("Mapler", "");
            bool openAtStart = true;
            live.Trades.OpenDialog += _ => openAtStart = !Shut(shop) || !Shut(market) || !Shut(bank);
            var watched = (Action)Get(hud, "unwatchTrades");
            live.Trades.OnTrade(new TradeMessage(5) { Id = 9 });
            Check(Shut(shop), "the npc shop is open after the trade started");
            Check(Shut(market), "the Meret market is open after the trade started");
            Check(Shut(bank), "the bank is open after the trade started");
            Check(!openAtStart, "a window the start closes was open as the trade's opened");
            watched?.Invoke();
        }
        finally
        {
            instance.SetValue(null, before);
            live.Free();
        }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Check(false, "timed out"); Finish(); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (GetTree().GetFirstNodeInGroup(FieldContents.Group) is not FieldContents { Portals: not null } || ++wait < 40) return;
        hud = h; started = true;
        _ = Run();
    }
}
