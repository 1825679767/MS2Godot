using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISystemMailNotifyDialog (uisystemmailnotifydialog.cpp, "SystemMailNotifyDialog", UI id 0x4edc, movie uisystemmailnotifydialog):
/// the bottom-right popup of a user condition event's reward mail (Table/userConditionEvent.xml's &lt;notify&gt;,
/// <see cref="UserConditionEventTable"/>). The C++ object lives for the whole run (CUIService keeps it), so the session keeps one
/// controller and the HUD makes a movie on each open. The UserConditionEvent packet (<see cref="OnPacket"/>, scenestategame.cpp:1785)
/// keeps the pending and shown mail ids; NotifyCompleteMyPC (<see cref="OnOwnPcCreated"/>) opens the dialog in the game scene while a
/// mail is pending. The popup's "open" state hides after 3 s unless the cursor is over it (the movie's hitTestEvent).
/// The on-time event (GameEventOntimeCli::OnStart, gameeventcli.cpp:203, <see cref="OnTime"/>) shows the m_onTimeEvent clip instead.
/// STILL-OPEN: UpdateRemainTime (@0x1412a6390, the on-time clip's countdown) is not ported; GameEventOntimeCli is not in the session's
/// game event list, so the on-time clip is never asked for.
/// </summary>
public sealed class SystemMailNotifyDialogController : UiController
{
    public const int UiId = 0x4edc;
    /// <summary>s_strPopUp (@0x1400ed240).</summary>
    public const string PopUpSound = "system_mail_event_popup";
    /// <summary>s_strPopDown (@0x1400ed210).</summary>
    public const string PopDownSound = "system_mail_event_popdown";
    /// <summary>FUN_1412a60d0 / OnHideTimerExpired: SetHideTimer(3000).</summary>
    public const int HideMs = 3000;
    /// <summary>The game scene's sub scene id (FUN_1412a5e60's GetSubSceneId() == 0x620001d).</summary>
    public const int GameSubScene = 0x620001d;

    public override string Movie => "uisystemmailnotifydialog";
    protected override string EntityMethod => "alignment";              // the movie's own (bottom right)
    public override string TypeName => "SystemMailNotifyDialog";        // GetTypeName (@0x1412a49b0)
    /// <summary>The ctor (@0x1412a4590) sets flag 0 (SetFlag(0, 1)).</summary>
    public override bool AlwaysOn => true;

    public UiModel BoundModel;
    new UiModel Model => Host?.Model ?? BoundModel;

    /// <summary>CUserConditionEventData::GetEvent's table.</summary>
    public UserConditionEventTable Table;
    /// <summary>CGameRule::GetUserConditionText (@0x140478020, gamerule.cpp:1003): the running event's text by game event id.</summary>
    public Func<int, string> UserConditionText = _ => "";
    /// <summary>The local player's GetJobGroupId; null without a local player (WorldService::GetLocalPlayer() == 0).</summary>
    public Func<int?> JobGroup = () => null;
    /// <summary>GetTickCountMs2.</summary>
    public Func<ulong> NowMs = () => (ulong)Environment.TickCount64;
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> PlaySound;
    /// <summary>FUN_141924630 (uidialog.cpp:438): the dialog is open.</summary>
    public Func<bool> DialogOpen = () => false;
    /// <summary>FUN_141924680 (uidialog.cpp:445): open the dialog (the HUD makes its movie).</summary>
    public Action Open;
    /// <summary>FindMessengerBrowser(0x4e61)-&gt;FUN_141a25770(text, 0): a chat command typed for the player.</summary>
    public Action<string> ChatCommand;
    /// <summary>The sub scene id (CUserMail::GetGFxSceneService()-&gt;GetSubSceneId()).</summary>
    public Func<int> SubScene = () => GameSubScene;

    int shown;                // m_178: the mail ShowMail shows
    int pending;              // m_17c: the pending mail (HasPendingMail)
    bool noticed;             // m_180: a type 1 packet came
    bool first = true;        // m_184: the first load shows the pending mail
    bool onTime;              // m_bOnTime
    ulong hideAt;             // m_nHideAt (0 = no timer)
    ulong? lastTick;          // m_tick
    string url = "";          // m_strUrl
    string slot = "";         // m_strSlot
    object evt;               // m_event
    object onTimeEvent;       // m_onTimeEvent

    public int Shown => shown;
    public int Pending => pending;
    public bool Noticed => noticed;
    public bool First => first;
    public bool IsOnTime => onTime;
    public ulong HideAt => hideAt;
    public string Url => url;
    public string SlotKey => slot;

    /// <summary>Clears pending/shown system mail notification state (used on disconnect / return to login).</summary>
    public void Clear()
    {
        shown = 0;
        pending = 0;
        noticed = false;
        first = true;
        onTime = false;
        hideAt = 0;
        lastTick = null;
        url = "";
        slot = "";
        evt = null;
        onTimeEvent = null;
    }

    /// <summary>
    /// FUN_1412a53e0 (@0x1412a53e0, uisystemmailnotifydialog.cpp:324), the UserConditionEvent packet: type 0 (the login's pending mail)
    /// keeps the id as both the shown and the pending mail; type 1 (a met condition) takes a mail with a row: the shown id, the row's
    /// notify preview as the pending one, ShowMail when the dialog is open; then the noticed flag is whether the id is not 0. Other types
    /// read nothing.
    /// </summary>
    public void OnPacket(UserConditionEventPacket p)
    {
        switch (p.Mode)
        {
            case 0:
                shown = p.Id;
                pending = p.Id;
                break;
            case 1:
                if (Table?.Get(p.Id) is { } rec)
                {
                    shown = p.Id;
                    pending = rec.Notify.Preview;
                    if (DialogOpen()) ShowMail(p.Id);
                }
                noticed = p.Id != 0;
                break;
        }
    }

    /// <summary>FUN_1412a5e60 (@0x1412a5e60, :443), NotifyCompleteMyPC: in the game scene with a pending mail the dialog is opened.</summary>
    public void OnOwnPcCreated()
    {
        if (SubScene() != GameSubScene) return;
        if (HasPendingMail) Open?.Invoke();
    }

    /// <summary>HasPendingMail (@0x1412a5ca0).</summary>
    public bool HasPendingMail => pending != 0;

    /// <summary>SetOnTime (@0x1412a5c50).</summary>
    public void SetOnTime(bool on) => onTime = on;

    /// <summary>SetHideTimer (@0x1412a5c70): the hide time from now. The client's argument is an int, so an on-time event that ends
    /// more than 24 days ahead wraps there; not kept.</summary>
    public void SetHideTimer(long ms) => hideAt = NowMs() + (ulong)Math.Max(ms, 0);

    /// <summary>GameEventOntimeCli::OnStart (@0x140ce28a0, gameeventcli.cpp:203) on this dialog: an open one is closed, the on-time
    /// state set with the time left as the hide timer, then the dialog opened.</summary>
    public void OnTime(long remainMs)
    {
        if (DialogOpen()) Close();
        SetOnTime(true);
        SetHideTimer(remainMs);
        Open?.Invoke();
    }

    /// <summary>The user value type a taken on-time event leaves (gameeventcli.cpp:207).</summary>
    public const int OnTimeValue = 400;

    /// <summary>GameEventOntimeCli::OnStart (gameeventcli.cpp:203-221): nothing once the user value 400 is there, else the notice with the
    /// time left to the event's end.</summary>
    public void OnTimeStarted(OntimeEvent e, bool taken, long serverNow)
    {
        if (!taken) OnTime((e.End - serverNow) * 1000);
    }

    /// <summary>GameEventOntimeCli::vfunc_6 (@0x140ce29a0): an open dialog is closed.</summary>
    public void OnTimeEnded()
    {
        if (DialogOpen()) Close();
    }

    /// <summary>
    /// OnLoadComplete (@0x1412a4a00, :250): UIDialog's, m_btnShow's click; in the on-time state the m_onTimeEvent clip with its button,
    /// shown at "open" with the popup sound; else the m_event clip with its m_detail and m_close buttons, hidden at "close", and when a
    /// mail is set and either a type 1 packet came or this is the first load, the noticed flag cleared, ShowMail and the first flag
    /// cleared.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Child("m_btnShow") is { } show) Click(show, ShowClick);
        if (onTime)
        {
            onTimeEvent = Host.Child("m_onTimeEvent");
            if (onTimeEvent != null)
            {
                if (Host.Child("m_onTimeEventButton", onTimeEvent) is { } b) Click(b, OnTimeClick);
                Host.SetVisible(onTimeEvent, true);
                Host.Invoke(onTimeEvent, "gotoAndStop", "open");
                PlaySound?.Invoke(PopUpSound);
            }
            return;
        }
        evt = Host.Child("m_event");
        if (evt != null)
        {
            if (Host.Child("m_detail", evt) is { } d) Click(d, DetailClick);
            if (Host.Child("m_close", evt) is { } c) Click(c, CloseClick);
            Host.SetVisible(evt, false);
            Host.Invoke(evt, "gotoAndStop", "close");
        }
        if (shown != 0 && (noticed || first))
        {
            noticed = false;
            ShowMail(shown);
            if (first) first = false;
        }
    }

    void Click(object button, Action action) =>
        Host.Invoke(button, "addEventListener", "click", (Func<object[], object>)(_ => { action(); return null; }), false, 0, false);

    /// <summary>vfunc_26 (@0x1412a52b0, :294): UIDialog's, the url emptied, the item slot destroyed, m_event dropped. m_onTimeEvent is
    /// not cleared there: it stays until the next on-time load sets it again.</summary>
    protected internal override void OnUnload()
    {
        url = "";
        DestroySlot();
        evt = null;
    }

    /// <summary>vfunc_72 (@0x1412a5340, :306): with the movie and a hide timer, every 500 ms the timer's end runs
    /// OnHideTimerExpired; before it UpdateRemainTime.</summary>
    public void Update()
    {
        if (Host?.Entity == null || hideAt == 0) return;
        ulong now = NowMs();
        lastTick ??= now;
        if (now - lastTick.Value < 500) return;
        lastTick = now;
        if (now >= hideAt) OnHideTimerExpired();
        else UpdateRemainTime(now);
    }

    /// <summary>UpdateRemainTime (@0x1412a6390, :515): the whole seconds left in the on-time clip's content.m_remainTime.</summary>
    void UpdateRemainTime(ulong now)
    {
        if (onTimeEvent == null) return;
        string text = ClientFormat.Format(Model?.Tables.Common("s_systemmail_notify_remain_text") ?? "", (int)((hideAt - now) / 1000));
        SetNestedChildText(onTimeEvent as Ms2.Avm2.Flash.AsDisplayObject, "content", "m_remainTime", text);
    }

    /// <summary>
    /// ShowMail (@0x1412a5570, :356): nothing without the row, the movie, m_event or the local player. The url is the event's user
    /// condition text; the notify rewards for the player's job group: the first one's item slot (FUN_1412a5eb0) bound to m_slot, its
    /// name in content.m_title, and the description (the descKey's common string formatted with the item name when descArg is
    /// "attachment", else descArg) in content.m_desc. Then the popup sound and FUN_1412a60d0 (shown at "open", the 3 s hide timer).
    /// </summary>
    public void ShowMail(int id)
    {
        if (Table?.Get(id) is not { } rec) return;
        if (Host?.Entity == null || evt == null) return;
        if (JobGroup() is not { } job) return;
        url = UserConditionText(rec.GameEventId) ?? "";
        var rewards = rec.RewardsForJob(job);
        if (rewards.Count > 0)
        {
            var r = rewards[0];
            MakeSlot(r);
            if (Host.Child("m_slot", evt) is { } s) Host.Set(s, "binding", slot);
            string name = Model?.Tables.ItemName((int)r.ItemId) ?? "";
            var from = evt as Ms2.Avm2.Flash.AsDisplayObject;
            SetNestedChildText(from, "content", "m_title", name);
            string arg = rec.Notify.DescArg == "attachment" ? name : rec.Notify.DescArg;
            string desc = ClientFormat.Format(Model?.Tables.Common(rec.Notify.DescKey) ?? "", arg);
            SetNestedChildText(from, "content", "m_desc", desc);
        }
        PlaySound?.Invoke(PopUpSound);
        OpenEvent();
    }

    /// <summary>SetNestedChildText (gemstoneslot.cpp:285): the named field of the named container below the root.</summary>
    void SetNestedChildText(Ms2.Avm2.Flash.AsDisplayObject root, string clip, string name, string text)
    {
        if (root == null || Host.FindNamed(clip, root) is not { } c) return;
        Host.SetChildText(name, text, c);
    }

    /// <summary>
    /// FUN_1412a5eb0 (@0x1412a5eb0, :449): the old slot destroyed, then "SystemMailNotifyDialog_&lt;item&gt;" made from the item with
    /// CreateItemInfoSlot(0, 0x401, 0); an unknown item makes no slot. The client passes the reward's count as FUN_140523c40's rarity
    /// argument (its second, astooltip.cpp:2886), so the item's rarity is the count when the data's rank is 0.
    /// </summary>
    void MakeSlot(UserConditionEventTable.Attachment r)
    {
        DestroySlot();
        string key = TypeName + "_" + r.ItemId.ToString(CultureInfo.InvariantCulture);
        if (Model == null || Item.CreatePlain(Model.Tables.Items, (int)r.ItemId, (int)r.Count) is not { } item) return;
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, 0x401, 0);
        slot = key;
    }

    /// <summary>FUN_1412a6080 (@0x1412a6080, :464): DestroyItemInfoSlot, the key emptied.</summary>
    void DestroySlot()
    {
        if (slot.Length != 0) Model?.UnregisterItemSlot(slot);
        slot = "";
    }

    /// <summary>FUN_1412a60d0 (@0x1412a60d0, :471): m_event shown at "open", the 3 s hide timer.</summary>
    void OpenEvent()
    {
        if (evt == null) return;
        Host.SetVisible(evt, true);
        Host.Invoke(evt, "gotoAndStop", "open");
        SetHideTimer(HideMs);
    }

    /// <summary>FUN_1412a61a0 (@0x1412a61a0, :481): m_event at "close", no timer, the shown mail back to the pending one; with none
    /// the dialog is closed; the popdown sound.</summary>
    void CloseEvent()
    {
        if (evt == null) return;
        Host.Invoke(evt, "gotoAndStop", "close");
        hideAt = 0;
        shown = pending;
        if (shown == 0) Close();
        PlaySound?.Invoke(PopDownSound);
    }

    /// <summary>OnHideTimerExpired (@0x1412a62a0, :494): no timer; with m_event, the cursor over it (the movie's hitTestEvent())
    /// restarts the 3 s timer, else the popup closes; with only the on-time clip the on-time state ends and the dialog closes.</summary>
    void OnHideTimerExpired()
    {
        hideAt = 0;
        if (evt != null)
        {
            if (Equals(Host.Invoke("hitTestEvent"), true)) { SetHideTimer(HideMs); return; }
            CloseEvent();
        }
        else if (onTimeEvent != null)
        {
            onTime = false;
            Close();
        }
    }

    /// <summary>FUN_1412a5d10 (@0x1412a5d10, :416), m_btnShow: a closed popup shows the mail again, an open one closes.</summary>
    public void ShowClick()
    {
        if (evt == null) return;
        if (Ms2.Avm2.Rt.ToString(Host.Get(evt, "currentLabel")) == "close") ShowMail(shown);
        else CloseEvent();
    }

    /// <summary>FUN_1412a5ce0 (@0x1412a5ce0, :410), m_detail: the url in the external browser (FUN_1418fe1c0).</summary>
    public void DetailClick() => Model?.OpenExternalWeb?.Invoke(url);

    /// <summary>FUN_1412a5db0 (@0x1412a5db0, :428), m_close.</summary>
    public void CloseClick() => CloseEvent();

    /// <summary>FUN_1412a5de0 (@0x1412a5de0, :434), m_onTimeEventButton: "/AddOntimeEvent" typed in the chat, the dialog closed.</summary>
    public void OnTimeClick()
    {
        ChatCommand?.Invoke("/AddOntimeEvent");
        Close();
    }
}
