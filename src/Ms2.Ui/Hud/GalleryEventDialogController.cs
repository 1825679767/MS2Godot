using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The gallery event board, UIGalleryEventDialog (client/ms2/uigalleryeventdialog.cpp, 0x140c165e0-0x140c18f10; UI id 0x4f59, movie
/// uigalleryeventdialog) over <see cref="GalleryBoard"/> (the event, the card quests, the opened count and the three requests). OnLoadComplete
/// (@0x140c16850) loads the illustration (loadIllust) and adds a card per quest of the event (addCard: the card's and the quest's state, the quest's
/// first choice reward as the item bound to the slot), sets the two board reward items (setRewardItem), the board reward button and the opened count
/// (setOpenCount). The movie answers a card click with onCardOpen (the limit's box, else mode 7), the quest reward button with onQuestReward (mode 8)
/// and the board reward with onBoardReward (mode 9). The server's answers (<see cref="OnGrant"/>, FUN_140c17200) open a card, mark its quest claimed and
/// show the board reward's items; a quest of event mission kind 4 changing (<see cref="OnQuestEvent"/>, vfunc_o178_10) updates its card and the rewards.
/// OnPreviewItem (OpenItemPreview @0x140c18e10, uigalleryeventdialog.cpp:500-507) opens the HUD item preview when the preview action key (300038)
/// is held and the preview HUD is on.
/// STILL-OPEN: no event row with a gallery event in either data set (only injected events and the unit tests cover it).
/// </summary>
public sealed class GalleryEventDialogController : UiController
{
    public const int UiId = 0x4f59;
    /// <summary>The quest event mission kind of a gallery card quest (CQuestData m_350).</summary>
    public const int GalleryMission = 4;
    /// <summary>IsActionKeyDown(300038, 0, 0) in UIGalleryEventDialog::OpenItemPreview (@0x140c18e10, uigalleryeventdialog.cpp:502).</summary>
    public const long PreviewAction = 0x49406;

    public override string Movie => "uigalleryeventdialog";
    protected override bool TweenEnabled => true;   // UIGalleryEventDialog ctor: SetTweenEnabled(1) (uigalleryeventdialog.cpp:126)
    protected override string EntityMethod => "addCard";
    /// <summary>GetTypeName (@0x140c16740).</summary>
    public override string TypeName => "GalleryEventDialog";

    readonly GalleryBoard board;
    ItemSlotBinder binder;

    public GalleryEventDialogController(GalleryBoard board)
    {
        this.board = board;
        Unloaded += () => binder?.Clear();               // the destructor's FUN_140d43990
    }

    public GalleryBoard Board => board;

    /// <summary>GetQuestName.</summary>
    public Func<int, string> QuestName = _ => "";
    /// <summary>FUN_1416e5660: every condition text of a quest, one per line.</summary>
    public Func<int, string> ConditionLines = _ => "";
    /// <summary>The quest data's first choice reward (item, rank, count), null for a quest without one.</summary>
    public Func<int, (int ItemId, int Rank, int Count)?> CardReward = _ => null;
    /// <summary>The quest data's event mission kind (m_350), null for a quest without data.</summary>
    public Func<int, int?> EventMission = _ => null;
    /// <summary>CheckEventContext's s_galleryevent_invalid_event notice (a system notice of the common string key).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>ShowMessageBox(text, 0, 0, ""): a plain box.</summary>
    public Action<string> ShowText = t => MessageBoxQueue.ShowMessageBox(t, 0, null, "");
    /// <summary>CInputKeyHandler::IsActionKeyDown(300038, 0, 0) (uigalleryeventdialog.cpp:502).</summary>
    public Func<long, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn and OpenPreview(item, 0) (uigalleryeventdialog.cpp:505).</summary>
    public Func<bool> IsPreviewHudOn = () => false;
    public Action<Item> PreviewItem = _ => { };

    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>The client's UIGalleryEventDialog constructor: the binder "UIGalleryEvent_QuestReward" with icon type 17.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        binder ??= new ItemSlotBinder(Model, "UIGalleryEvent_QuestReward") { IconType = 17 };
        if (board.Event() is not { } e) return;
        AddCards(e);
        SetRewardItems(e);
        UpdateOpenCount();
    }

    /// <summary>FUN_140c176f0 (@0x140c176f0): the illustration, then the cards unless the board is done (completed).</summary>
    void AddCards(GalleryEvent e)
    {
        if (Host.Entity == null) return;
        Host.Invoke(Host.Entity, "loadIllust", e.Title ?? "");
        if (board.AllRewarded() || board.Received(e)) { Host.Invoke(Host.Entity, "completed"); return; }
        for (int i = 0; i < e.Cards.Count; i++)
        {
            int card = e.Cards[i];
            if (CardReward(card) is not { } item) return;           // the client asserts and stops without a quest or a reward
            var questInfo = Host.Obj(
                ("id", (uint)card), ("state", board.QuestState(i)),
                ("binding", binder.BindNewItem(item.ItemId, item.Rank, item.Count)),
                ("desc", QuestName(card) ?? ""), ("itemID", (uint)item.ItemId), ("itemRank", item.Rank), ("itemCount", item.Count),
                ("iconPath", IconPath(item.ItemId)));
            var info = Host.Obj(("state", board.CardState(i)), ("questInfo", questInfo));
            Host.Invoke(Host.Entity, "addCard", info);
        }
    }

    /// <summary>FUN_140c17d20 (@0x140c17d20): the board's first two reward items, active once the board can be claimed, and the board button.</summary>
    void SetRewardItems(GalleryEvent e)
    {
        if (Host.Entity == null || e.Items.Count < 2) return;
        int active = board.AllRewarded() ? 1 : 0;
        Host.Invoke(Host.Entity, "setRewardItem", RewardInfo(e.Items[0], active), RewardInfo(e.Items[1], active));
        UpdateBoardRewardButton();
    }

    object RewardInfo(GuildStorageItem item, int active) => Host.Obj(
        ("id", (uint)item.ItemId), ("rank", item.Rank), ("active", active),
        ("itemName", Model.Tables.ItemName(item.ItemId) ?? ""), ("icon", IconPath(item.ItemId)), ("itemCount", (uint)item.Count));

    /// <summary>UpdateBoardRewardButton (@0x140c18460).</summary>
    void UpdateBoardRewardButton() => Host.Invoke(Host.Entity, "enableBoardRewardButton", board.AllRewarded() ? 1 : 0);

    /// <summary>UpdateOpenCount (@0x140c18330): the opened cards against the event's limit.</summary>
    void UpdateOpenCount()
    {
        if (Host?.Entity == null || board.Event() is not { } e) return;
        Host.Invoke(Host.Entity, "setOpenCount", board.OpenedCount(e), e.OpenLimit);
    }

    /// <summary>GetItemIconPath (@0x140c189d0): "" for item 0 or an unknown item.</summary>
    string IconPath(int itemId) => itemId == 0 ? "" : Model.Tables.Items.Get(itemId)?.IconPath ?? "";

    /// <summary>
    /// FUN_140c17200 (@0x140c17200), the EventReward answers while the dialog is up: mode 7 opens the card and updates the count; mode 8 marks the
    /// card's quest claimed and plays the completion when every card is; mode 9 refreshes the reward items (the notices are the caller's).
    /// </summary>
    public void OnGrant(int mode, int index)
    {
        if (IsClosed || Host?.Entity == null) return;
        switch (mode)
        {
            case 7:
                Host.Invoke(Host.Entity, "openCard", index);
                UpdateOpenCount();
                break;
            case 8:
                Host.Invoke(Host.Entity, "setQuestState", index, 2);
                if (board.AllRewarded()) Host.Invoke(Host.Entity, "playComplete");
                break;
            case 9:
                if (board.Event() is { } e) SetRewardItems(e);
                break;
        }
    }

    /// <summary>vfunc_o178_10 (@0x140c17020): a quest of event mission kind 4 sets its card's quest state and the rewards again.</summary>
    public void OnQuestEvent(int questId)
    {
        if (IsClosed || Host?.Entity == null || board.Event() is not { } e) return;
        if (EventMission(questId) != GalleryMission) return;
        for (int i = 0; i < e.Cards.Count; i++)                                  // UpdateQuestState (@0x140c181a0)
            if (e.Cards[i] == questId) Host.Invoke(Host.Entity, "setQuestState", i, board.QuestState(i));
        SetRewardItems(e);
    }

    /// <summary>vfunc_28 (@0x140c16be0): onCardOpen, onBoardReward, onQuestReward and OnPreviewItem.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onCardOpen", StringComparison.OrdinalIgnoreCase))
        {
            if (!board.HasEvent) { Notice("s_galleryevent_invalid_event"); return true; }          // CheckEventContext
            if (board.LimitReached()) { ShowText(Common("s_galleryevent_cannot_open_card")); return true; }
            if (args is not { Length: > 0 }) return false;
            board.SendCardOpen((int)Rt.ToUint32(args[0]));
            return true;
        }
        if (name.Equals("onBoardReward", StringComparison.OrdinalIgnoreCase))
        {
            if (!board.HasEvent) Notice("s_galleryevent_invalid_event");
            else board.SendBoardReward();
            return true;
        }
        if (name.Equals("onQuestReward", StringComparison.OrdinalIgnoreCase))
        {
            if (args is not { Length: > 0 }) return false;
            if (!board.HasEvent) Notice("s_galleryevent_invalid_event");
            else board.SendQuestReward((int)Rt.ToUint32(args[0]));
            return true;
        }
        if (name.Equals("OnPreviewItem", StringComparison.OrdinalIgnoreCase))
        {
            if (args is not { Length: >= 2 }) return false;
            OpenItemPreview((int)Rt.ToUint32(args[0]), (int)Rt.ToUint32(args[1]));
            return true;
        }
        return base.OnCallback(name, args);
    }

    /// <summary>UIGalleryEventDialog::OpenItemPreview (@0x140c18e10, uigalleryeventdialog.cpp:500-507): requires loaded movie,
    /// preview action key 300038 held, valid item, and ItemPreviewMgr::IsHudOn before calling OpenPreview(item, 0).</summary>
    void OpenItemPreview(int id, int rank)
    {
        if (Host?.Entity == null) return;
        if (!ActionKeyDown(PreviewAction)) return;
        var item = Item.Create(Model.Tables.Items, id, rank);
        if (item == null) return;
        if (IsPreviewHudOn()) PreviewItem(item);
    }

    /// <summary>vfunc_45 (@0x140c16950): getTooltipQuest(quest) is the text of its conditions, only for a quest that is active or rewarded;
    /// getTooltipItem(item, rank) is the item's tooltip for the local player.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (name.Equals("getTooltipQuest", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            int quest = (int)Rt.ToUint32(args[0]);
            if (board.Quest(quest) is not { IsActive: true } and not { IsRewarded: true }) return null;
            var tip = AsTooltip.Text(ConditionLines(quest));
            tip?.SetTooltipAlign(1);
            return tip;
        }
        if (name.Equals("getTooltipItem", StringComparison.OrdinalIgnoreCase) && args is { Length: >= 2 })
        {
            if (!Model.HasLocalPlayer) return null;
            int id = (int)Rt.ToUint32(args[0]);
            int rank = (int)Rt.ToUint32(args[1]);
            var tip = new ItemTooltip(Model, 0x20);
            if (!tip.FillById(id, rank)) return null;
            tip.SetEnablePreview(Model.Tables.Items.Get(id));   // FUN_1409db870 (uigalleryeventdialog.cpp:191)
            return tip.Data;
        }
        return base.GetUserData(name, args);
    }
}
