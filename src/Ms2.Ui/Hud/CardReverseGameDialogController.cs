using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UICardReverseGameDialog (client/ms2/uicardreversegamedialog.cpp, UI id 0x4f02, type name "CardReverseGameDialog", movie
/// uicardreversegamedialog): the card flip game. Opening it sends CardReverseGame 0 (OnLoadInit @0x140f26cd0, :162). The server
/// answers with the deck (mode 0: each card's item id, rank and count become a bound item slot and an "updateItem" call), the
/// shuffle (mode 1: three picks, "onShuffle", the deck is kept for the face down cards and shuffled), a pick (mode 2) and the
/// result (mode 3). The movie reports a click (onCardClick: CardReverseGame 2, no index; the clicked index is kept), a card that
/// opened (onCardOpen) and the shuffle button (onShuffleButton: CardReverseGame 1).
/// OnLoadInit enters the mini game sub scene (:152-154) and the unload (vfunc_67 @0x140f26c00, :143-145) leaves it for the
/// field's (<see cref="MiniGameScene"/>).
/// </summary>
public sealed class CardReverseGameDialogController : UiController
{
    public const int UiId = 0x4f02;
    /// <summary>The bound slots' icon type and flags (CreateItemInfoSlot(key, item, 0, 0x415, 0)).</summary>
    public const int IconType = 0x415, SlotFlags = 0;
    public const string PlayNoticeKey = "s_card_reverse_game_dialog_play_notice";
    /// <summary>Common strings: the result text, the pick count line, the close question.</summary>
    public const int ResultStringId = 0xc3f, SelectInfoStringId = 0xc40, CloseQuestionStringId = 0xc41;
    public const int Picks = 3;

    public override string Movie => "uicardreversegamedialog";
    /// <summary>The ctor's m_2c = 0xc (uicardreversegamedialog.cpp:105): the Scene layer, which the mini game sub scene keeps shown.</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "updateItem";
    public override string TypeName => "CardReverseGameDialog";
    /// <summary>The ctor's SetFlag(0, 1) (uicardreversegamedialog.cpp:106): always on (UIDialog::vfunc_56), so the Esc key, the field Esc's
    /// open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846; CUIService::IsDialogClosable,
    /// uiservice.cpp:1005).</summary>
    public override bool AlwaysOn => true;
    /// <summary>The ctor: SetTweenEnabled(1).</summary>
    protected override bool TweenEnabled => true;
    /// <summary>
    /// The mini game sub scene is drawn at UI scale option 1 whatever the player's (FUN_141276490): the table is 1049 high and just
    /// fits the 1082 high stage of a 1920 x 1080 window; at option 0.8 its top and bottom rows were off the window. Every window gets
    /// that view, as the Mapleopoly board does.
    /// </summary>
    public override (float W, float H) MinStage => (1920f, 1080f);
    public override bool FillsStage => true;

    /// <summary>CardReward: the index it has in the deck, the item, and the key of its bound slot.</summary>
    public sealed class Card
    {
        public int Index, ItemId, Rank = 1, Count;
        public string BindId = "";
    }

    readonly List<Card> deck = new();       // m_1a8
    List<Card> shuffled = new();            // m_1c8
    readonly List<string> binds = new();    // m_180
    int bindSeq;                            // m_1a0
    int rewardItem, rewardCount;            // m_1e8, m_1ec (the notice's count)
    int clicked = -1;                       // m_1f0
    int picksLeft;                          // m_1f4
    Card picked;                            // m_1f8

    /// <summary>FUN_140710590: sends a packet; false when it did not go out.</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>The message box (type 0 for the result, 1 for the close question).</summary>
    public Action<MessageBoxData> ShowBox = _ => { };
    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords (@0x1416fb300).</summary>
    public Func<string, string> ReplaceObjectAndValueWords = s => s;
    /// <summary>FUN_14028dfa0 on the play notice key with the item name and the count.</summary>
    public Func<string, string, uint, string> FormatNotice = (key, name, n) => key + " " + name + " " + n;
    /// <summary>The shuffle's random source (rand() % n).</summary>
    public Func<int, int> Rand = n => Random.Shared.Next(n);
    /// <summary>The mini game sub scene: true for SetSubScene(0x6200022) + CUIService FUN_141ad9e50 / FUN_141ada6f0(0x6200022),
    /// false for vfunc_67's FUN_141ada610 / FUN_141adad20(0x6200022) + SetSubScene(0x620001d) (the HUD drives MovieLayers).</summary>
    public Action<bool> MiniGameScene = _ => { };

    public int PicksLeft => picksLeft;
    public int Clicked => clicked;
    public IReadOnlyList<Card> Deck => deck;
    public IReadOnlyList<Card> Shuffled => shuffled;
    public IReadOnlyList<string> Binds => binds;
    public bool HasPicked => picked != null;

    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>The own pc's move and attack keys: OnLoadInit takes them (uicardreversegamedialog.cpp:161: FUN_141901470(0, 0x4f02)),
    /// the close and the unload give them back (vfunc_67, :141: FUN_141901470(1, 0x4f02)).</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndAttack, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    public CardReverseGameDialogController() { Unloaded += keys.Give; Unloaded += LeaveMiniGameScene; }

    /// <summary>The mini game sub scene is held (entered and not yet left): the close leaves it once, an unload without a close too.</summary>
    public bool InMiniGameScene { get; private set; }
    void EnterMiniGameScene() { InMiniGameScene = true; MiniGameScene(true); }
    void LeaveMiniGameScene() { if (!InMiniGameScene) return; InMiniGameScene = false; MiniGameScene(false); }
    /// <summary>The HUD leaves the tree with the dialog still open (a logout, back to character select): the dialog goes with the
    /// scene without its close or an Unloaded, so the sub scene it holds is left here. The mini game scene's layers (0xb/0x24/0x25,
    /// FUN_141ada6f0 uiservice.cpp:847-850) are the client's per game scene state, and the next login starts in the field's
    /// 0x620001d.</summary>
    public void LeaveSceneAtHudExit() => LeaveMiniGameScene();

    /// <summary>OnLoadInit (@0x140f26cd0): the lists and counters reset, then CardReverseGame 0.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        EnterMiniGameScene();   // SetSubScene(0x6200022) + FUN_141ad9e50 / FUN_141ada6f0 (:152-154)
        keys.Take();
        shuffled = new List<Card>();
        deck.Clear();
        bindSeq = 0;
        picked = null;
        picksLeft = 0;
        clicked = -1;
        Send(new CardReverseRequest(CardReverseRequest.Load));
    }

    /// <summary>vfunc_67 (the close): every bound slot is destroyed.</summary>
    public override void Close()
    {
        keys.Give();
        ReleaseBinds();
        base.Close();
        LeaveMiniGameScene();   // vfunc_67's FUN_141ada610 / FUN_141adad20(0x6200022) + SetSubScene(0x620001d), after UIDialog::vfunc_67
    }

    void ReleaseBinds()
    {
        foreach (var n in binds) Model?.UnregisterItemSlot(n);
        binds.Clear();
    }

    string Bind(Card c)
    {
        var t = Model.Tables;
        if (Item.CreatePlain(t.Items, c.ItemId, (byte)c.Rank) is not { } item) return null;
        item.SetCountClamped(c.Count);
        string key = $"{TypeName}_{bindSeq++}";
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, IconType, SlotFlags);
        binds.Add(key);
        c.BindId = key;
        return key;
    }

    void SendUpdate(int index, Card c)
    {
        string name = Model.Tables.StringTableText(1, c.ItemId) ?? "";
        Host.Invoke(Host.Entity, "updateItem", Host.Obj(
            ("index", (uint)index), ("bindID", c.BindId), ("itemID", (uint)c.ItemId), ("itemRank", (uint)c.Rank),
            ("itemCount", c.Count), ("itemName", name)));
    }

    /// <summary>vfunc_79 (@0x140f26e00, opcode 0xda).</summary>
    public void OnMessage(CardReverseMessage m)
    {
        switch (m.Mode)
        {
            case CardReverseMessage.Deck: OnDeck(m); break;
            case CardReverseMessage.Shuffle:
                picksLeft = Picks;
                if (Loaded) Host.Invoke(Host.Entity, "onShuffle");
                shuffled = new List<Card>(deck);
                ReleaseBinds();
                Shuffle(shuffled);
                break;
            case CardReverseMessage.Pick:
                if (deck.Count == 0) return;
                picked = deck[Math.Clamp(m.Index, 0, deck.Count - 1)];
                picksLeft--;
                shuffled.RemoveAll(c => c.Index == picked.Index);
                if (Loaded) Host.Invoke(Host.Entity, "openCard", clicked);
                break;
            case CardReverseMessage.ResultMode:
                if (m.Result == 0)
                {
                    var box = MessageBoxQueue.Create(0, ReplaceObjectAndValueWords(ClientFormat.Format(Model.Tables.Common(ResultStringId), rewardItem)), null, "");
                    if (box != null) ShowBox(box);
                    if (Loaded) Host.Invoke(Host.Entity, "setShuffleButton", 1);
                }
                break;
        }
    }

    void OnDeck(CardReverseMessage m)
    {
        deck.Clear();
        ReleaseBinds();
        rewardItem = m.Value1;
        rewardCount = m.Value2;
        int i = 0;
        foreach (var c in m.Cards ?? Array.Empty<CardReverseCard>())
        {
            var card = new Card { Index = i, ItemId = c.ItemId, Rank = c.Rank, Count = c.Count };
            if (Loaded)   // the client keeps the card (m_1a8.Add) only with the movie up
            {
                Bind(card);
                SendUpdate(i, card);
                deck.Add(card);
            }
            i++;
        }
        if (Loaded)
            Host.Invoke(Host.Entity, "setPlayInfoText", FormatNotice(PlayNoticeKey, Model.Tables.StringTableText(1, rewardItem) ?? "", (uint)rewardCount));
    }

    /// <summary>ShuffleCards: a Fisher-Yates pass with the client's rand().</summary>
    void Shuffle(List<Card> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Rand(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    /// <summary>vfunc_28 (@0x140f27b50), compared without case; the rest is UIDialog's.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onShuffleButton", StringComparison.OrdinalIgnoreCase))
        {
            Send(new CardReverseRequest(CardReverseRequest.ShuffleCommand));
            return true;
        }
        if (string.Equals(name, "onCardClick", StringComparison.OrdinalIgnoreCase))
        {
            if (picked == null && picksLeft > 0 && Loaded && clicked == -1 && args is { Length: > 0 })
            {
                Send(new CardReverseRequest(CardReverseRequest.CardClick));
                clicked = (int)Rt.ToUint32(args[0]);
            }
            return true;
        }
        if (string.Equals(name, "onCardOpen", StringComparison.OrdinalIgnoreCase))
        {
            if (Loaded && args is { Length: > 0 })
            {
                int index = (int)Rt.ToUint32(args[0]);
                bool opened = args.Length > 1 && Rt.ToBoolean(args[1]);
                if (opened && picked != null)
                {
                    Bind(picked);
                    SendUpdate(index, picked);
                    OnCardTweenComplete();
                    clicked = -1;
                    picked = null;
                }
                else if (shuffled.Count > 0)
                {
                    var card = shuffled[^1];
                    shuffled.RemoveAt(shuffled.Count - 1);
                    Bind(card);
                    SendUpdate(index, card);
                }
            }
            return true;
        }
        if (string.Equals(name, "onCardTweenComplete", StringComparison.OrdinalIgnoreCase))
        {
            OnCardTweenComplete();
            return true;
        }
        if (string.Equals(name, "OnCloseDialog", StringComparison.OrdinalIgnoreCase))
        {
            if (picksLeft > 0)
            {
                var box = MessageBoxQueue.Create(1, Model.Tables.Common(CloseQuestionStringId) ?? "", null, "");
                if (box != null)
                {
                    box.Callback = (result, b) => { if (result == 0) Close(); return true; };
                    ShowBox(box);
                }
            }
            else Close();
            return true;
        }
        return false;
    }

    /// <summary>OnCardTweenComplete: "setSelectInfoText"(FormatStringId(0xc40, picks left, 3)).</summary>
    public void OnCardTweenComplete()
    {
        if (!Loaded) return;
        Host.Invoke(Host.Entity, "setSelectInfoText", ClientFormat.Format(Model.Tables.Common(SelectInfoStringId), picksLeft, Picks));
    }

    /// <summary>vfunc_49 (@0x140f27ef0): with a local player, the item of the tooltip's id, rank and count as ASTooltip(player, 0x20, 2).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (!Model.HasLocalPlayer || args is not { Length: > 2 }) return null;
        if (Item.Create(Model.Tables.Items, (int)Rt.ToUint32(args[0]), (byte)Rt.ToUint32(args[1])) is not { } item) return null;
        item.SetCountClamped((int)Rt.ToUint32(args[2]));
        var book = new ItemTooltip(Model, 0x80);
        if (book.FillSkillBook(item)) return book.Data;    // GMS2: a skill book beside the skill it teaches (uicardreversegamedialog.cpp:401)
        var tip = new ItemTooltip(Model, 0x20);
        return tip.Fill(item) ? tip.Data : null;
    }

    /// <summary>The bound slots' tooltip (ItemInfoSlot flags 0).</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!binds.Contains(name) || !Model.ItemSlots.TryGetValue(name, out var slot)) return base.GetSlotTooltip(name);
        return slot.Tooltip(Model);
    }
}
