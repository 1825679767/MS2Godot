using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPcBangDialog (client/ms2/uipcbangdialog.cpp, @0x141322c00-0x1413267b0, UI id 0x4ecf, movie uipcbangdialog,
/// type name "PcBangDialog"): displays PC bang play time, active PC bang buff, up to 6 timed play bonus rows
/// (m_timeBonus0..5), and the daily PC bang gift list (m_giftList).
/// </summary>
public sealed class PcBangDialogController : UiController
{
    public const int UiId = 0x4ecf;
    public const int PlayBonusRowCount = 6; // OnLoadInit loop 0..5 (uipcbangdialog.cpp:153)
    public const string BuySound = "cash_Buy";
    public const string GiftSoundFormat = "system_pcbang_gift{0}";

    public override string Movie => "uipcbangdialog";
    protected override bool TweenEnabled => true;   // UIPcBangDialog ctor: SetTweenEnabled(1) (uipcbangdialog.cpp:128)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x141323490, uipcbangdialog.cpp:146).</summary>
    public override string TypeName => "PcBangDialog";

    readonly PcBangState state;
    readonly List<object> rows = new();
    readonly List<object> getButtons = new();
    object giftList;
    bool subscribed;
    ulong lastPlayTimeTickMs;
    ulong lastReceivableTickMs;

    public PcBangDialogController(PcBangState state)
    {
        this.state = state;
        Unloaded += OnUnloaded;
    }

    public PcBangState State => state;
    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>Sends outbound PcBangBonus requests (modes 1, 2, 3).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetServerTick (ms).</summary>
    public Func<uint> ServerTick = () => 0;
    /// <summary>Local player level (for RebuildGiftOrder, uipcbangdialog.cpp:673).</summary>
    public Func<int> PlayerLevel = () => 1;
    /// <summary>GetItemUsableState (uipcbangdialog.cpp:561) of the item made from the data and rank: 0 ok, 1 locked, 2 disabled, 3 condition.</summary>
    public Func<ItemData, int, int> ItemUsableState = (_, _) => 0;
    /// <summary>MyPC::FUN_14152e2f0: the worn item a gift is compared with in its tooltip; null when none.</summary>
    public Func<Item, Item> WornFor = _ => null;
    /// <summary>Plays a system sound by name (cash_Buy, system_pcbang_gift{0}).</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>Shows the reward item message box (0x11, 0xad4, button 0x475; uipcbangdialog.cpp:340-351).</summary>
    public Action<PcBangGiftItem> ShowRewardBox = _ => { };

    /// <summary>OnLoadInit (@0x1413234e0, uipcbangdialog.cpp:150).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Subscribe();
        rows.Clear();
        getButtons.Clear();
        for (int i = 0; i < PlayBonusRowCount; i++)
        {
            if (Host.Child($"m_timeBonus{i}") is not { } row) break;
            if (Host.Child("itemGetButton", row) is not { } btn) break;
            byte rowIdx = (byte)i;
            Listen(btn, () => Send(PcBangBonusRequest.ClaimPlayBonus(rowIdx)));
            getButtons.Add(btn);
            rows.Add(row);
        }
        giftList = Host.Child("m_giftList");
        RefreshAll();
        Send(PcBangBonusRequest.Load()); // RequestInfo (mode 3, uipcbangdialog.cpp:171)
    }

    void Listen(object target, Action action)
    {
        Func<object[], object> fn = _ => { Host.RT.Guard("pcbang click", action); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", fn, false, 0, false);
    }

    void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        state.Changed += OnStateChanged;
        state.StatusUpdated += OnStatusUpdated;
        state.Played += OnPlayed;
        state.RewardReceived += OnRewardReceived;
    }

    void OnUnloaded()
    {
        if (subscribed)
        {
            subscribed = false;
            state.Changed -= OnStateChanged;
            state.StatusUpdated -= OnStatusUpdated;
            state.Played -= OnPlayed;
            state.RewardReceived -= OnRewardReceived;
        }
        rows.Clear();
        getButtons.Clear();
        giftList = null;
    }

    void OnStateChanged()
    {
        if (Loaded) RefreshAll();
    }

    void OnStatusUpdated()
    {
        if (!Loaded) return;
        UpdatePlayTime();
        UpdatePcBangFlag();
        UpdateProgress();
    }

    void OnPlayed(byte index)
    {
        if (Loaded) UpdateProgress();
        if (index < state.PlayBonuses.Count)
            PlaySound(string.Format(GiftSoundFormat, index));
    }

    void OnRewardReceived(PcBangGiftItem gift)
    {
        ShowRewardBox(gift);
        PlaySound(BuySound);
    }

    /// <summary>vfunc_72 (@0x141323d60, uipcbangdialog.cpp:223): 30s play time &amp; progress, 10s receivable count.</summary>
    public void Tick(ulong nowMs)
    {
        if (!state.IsPcBang) return;
        if (Loaded && nowMs - lastPlayTimeTickMs >= 30_000)
        {
            lastPlayTimeTickMs = nowMs;
            UpdatePlayTime();
            UpdateProgress();
        }
        if (nowMs - lastReceivableTickMs >= 10_000)
        {
            lastReceivableTickMs = nowMs;
            state.UpdateReceivable(ServerTick());
        }
    }

    /// <summary>vfunc_28 (@0x141323e20, uipcbangdialog.cpp:247): onClickReceive(giftId) -> PcBangBonus mode 2.</summary>
    public override bool OnCallback(string method, object[] args)
    {
        if (base.OnCallback(method, args)) return true;
        if (method.Equals("onClickReceive", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0)
            {
                int giftId = (int)Rt.ToNumber(args[0]);
                Send(PcBangBonusRequest.ReceiveGift(giftId));
                return true;
            }
        }
        return false;
    }

    /// <summary>vfunc_49 (@0x1413239a0, uipcbangdialog.cpp:188): giftItem and playGift tooltips.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string type = args.Length > 0 ? Rt.ToString(args[0]) : "";
        if (type == "giftItem" && args.Length > 1)
        {
            int giftId = (int)Rt.ToNumber(args[1]);
            var gift = state.GetGift(giftId);
            return gift == null ? null : ItemTooltip.Gift(Model, WornFor, gift.ItemId, gift.Rank, gift.Count);
        }
        if (type == "playGift" && args.Length > 1)
        {
            int idx = (int)Rt.ToNumber(args[1]);
            if (idx < 0 || idx >= state.PlayBonuses.Count) return null;
            var bonus = state.PlayBonuses[idx];
            var item = Item.Create(Model.Tables.Items, bonus.ItemId, bonus.Rank);   // FUN_1409e2ed0 (astooltip.cpp:5033)
            if (item == null) return null;
            item.SetCountClamped(bonus.Count);
            var tip = new ItemTooltip(Model, 0x20);
            return tip.Fill(item) ? tip.Data : null;
        }
        return null;
    }

    /// <summary>RefreshAll (@0x141324dd0, uipcbangdialog.cpp:428).</summary>
    public void RefreshAll()
    {
        if (!Loaded) return;
        UpdatePlayTime();
        UpdatePcBangFlag();
        UpdateBuff();
        UpdateRows();
        RefreshGiftList();
    }

    /// <summary>UpdatePcBangFlag (@0x141324e30, uipcbangdialog.cpp:442).</summary>
    public void UpdatePcBangFlag()
    {
        if (Loaded) Host.Invoke("setPlayPcBang", state.IsPcBang ? 1 : 0);
    }

    /// <summary>UpdatePlayTime (@0x141324ea0, uipcbangdialog.cpp:451).</summary>
    public void UpdatePlayTime()
    {
        if (Loaded) Host.Invoke("setPlayTime", (object)FormatPlayTimeText(state.GetPlayTime(ServerTick())));
    }

    /// <summary>GetPlayTimeText (@0x141325f70, uipcbangdialog.cpp:621): 0xad0 (hours, minutes) or 0xad1 (minutes).</summary>
    public string FormatPlayTimeText(uint playMs)
    {
        int totalSec = (int)(playMs / 1000);
        int hours = totalSec / 3600;
        int minutes = (totalSec % 3600) / 60;
        return hours > 0
            ? ClientFormat.Format(Model.Tables.Common(0xad0) ?? "{0}h {1}m", hours, minutes)
            : ClientFormat.Format(Model.Tables.Common(0xad1) ?? "{0}m", minutes);
    }

    /// <summary>UpdateBuff (@0x141324f40, uipcbangdialog.cpp:460).</summary>
    public void UpdateBuff()
    {
        if (!Loaded || state.BuffId <= 0) return;
        var buff = Model.Tables.Additional.GetLevel((uint)state.BuffId, 1);
        if (buff == null) return;
        Host.Invoke("setIcon", (object)(buff.Icon ?? ""));
        if (Host.Child("buffText") is { } text)
            Host.Set(text, "htmlText", Model.Tables.AdditionalDescription((uint)state.BuffId, buff.Level, "tooltipDescription") ?? "");
    }

    /// <summary>UpdateRows (@0x1413252e0, uipcbangdialog.cpp:493).</summary>
    public void UpdateRows()
    {
        if (!Loaded) return;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (i >= state.PlayBonuses.Count)
            {
                Host.SetVisible(row, false);
                continue;
            }
            Host.SetVisible(row, true);
            var b = state.PlayBonuses[i];
            if (Host.Child("itemSlot", row) is { } slot)
            {
                // FUN_140d00360 (unit_140cff310_gfxutilwrappers.cpp:318): ASSlot::SetItemById + setSlotData.
                var slotFields = new List<(string, object)>();
                if (ItemSlot.BuildById(slotFields, b.ItemId, b.Rank, (uint)b.Count, Model, Model.ItemSlotSources))
                {
                    var slotObj = Host.Obj();
                    for (int k = 0; k < slotFields.Count; k++)
                        Host.Set(slotObj, slotFields[k].Item1, slotFields[k].Item2);
                    Host.Invoke(slot, "setSlotData", slotObj);
                }
            }
            if (row is AsDisplayObject rowObj)
            {
                Host.SetChildText("itemName", Model.Tables.ItemName(b.ItemId) ?? "", rowObj);
                Host.SetChildText("reqPlayTime", ClientFormat.Format(Model.Tables.Common(0x97c) ?? "{0}", b.Minutes), rowObj);
            }
        }
        UpdateProgress();
    }

    /// <summary>UpdateProgress (@0x141325670, uipcbangdialog.cpp:516).</summary>
    public void UpdateProgress()
    {
        if (!Loaded) return;
        uint playMs = state.GetPlayTime(ServerTick());
        for (int i = 0; i < rows.Count && i < state.PlayBonuses.Count; i++)
        {
            var row = rows[i];
            var b = state.PlayBonuses[i];
            bool reached = playMs >= (uint)Math.Max(0, b.RequiredTimeMs);
            bool received = state.IsRowReceived(i);
            if (Host.Child("bgColor", row) is { } bg)
                Host.Invoke(bg, "gotoAndStop", reached ? "black" : "white");
            Host.Set(getButtons[i], "enabled", reached && !received);
            if (Host.Child("isGetItem", row) is { } mark)
                Host.SetVisible(mark, received);
        }
    }

    /// <summary>RebuildGiftOrder (@0x141326040, uipcbangdialog.cpp:650): non-level items first, then level-limited rotated to player level.</summary>
    public List<PcBangGiftItem> OrderedGifts()
    {
        var order = new List<PcBangGiftItem>(state.Gifts.Count);
        var levelLimited = new List<(PcBangGiftItem Gift, int Level)>();
        foreach (var g in state.Gifts)
        {
            var data = Model.Tables.Items.Get(g.ItemId);
            if (data == null) continue;
            if (data.LevelLimit > 0 && !data.HasSkinType)
                levelLimited.Add((g, data.LevelLimit));
            else
                order.Add(g);
        }
        levelLimited.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : a.Gift.GiftId.CompareTo(b.Gift.GiftId));
        int playerLevel = PlayerLevel();
        int split = 0;
        for (int i = 0; i < levelLimited.Count; i++)
        {
            if (levelLimited[split].Level == levelLimited[i].Level) continue;
            if (playerLevel < levelLimited[i].Level) break;
            split = i;
        }
        for (int i = split; i < levelLimited.Count; i++) order.Add(levelLimited[i].Gift);
        for (int i = 0; i < split; i++) order.Add(levelLimited[i].Gift);
        return order;
    }

    /// <summary>RefreshGiftList (@0x141325950, uipcbangdialog.cpp:541).</summary>
    public void RefreshGiftList()
    {
        if (!Loaded || giftList == null) return;
        Host.Invoke(giftList, "resetRenderer");
        var dp = Host.Get(giftList, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        var ordered = OrderedGifts();
        var listRows = new List<object>(ordered.Count);
        foreach (var g in ordered)
        {
            var data = Model.Tables.Items.Get(g.ItemId);
            if (data == null) continue;
            var obj = Host.Obj(
                ("id", (uint)g.GiftId),
                ("label", Model.Tables.ItemName(g.ItemId) ?? ""),
                ("itemGrade", (int)g.Rank),
                ("iconPath", data.IconPath ?? ""),
                ("itemPcBang", data.PCBang ? 1 : 0));
            int lockState = ItemUsableState(data, g.Rank);
            if (lockState == 2) Host.Set(obj, "disable", 1);
            else if (lockState == 1) Host.Set(obj, "itemLock", 1);
            else if (lockState == 3) Host.Set(obj, "itemConditionLock", 1);
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", obj);
            else listRows.Add(obj);
        }
        if (Rt.IsNullish(dp))
        {
            var fresh = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            foreach (var r in listRows) Host.Invoke(fresh, "push", r);
            Host.Set(giftList, "dataProvider", fresh);
        }
        Host.Invoke(giftList, "invalidate");
        Host.Invoke(giftList, "validateNow");
    }
}
