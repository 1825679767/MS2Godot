using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The item enchant window UIItemEnchantDialog (0x4e92) with its C++ side as <see cref="ItemEnchantDialogController"/>, over the
/// session's <see cref="Ms2.Ui.Items.ItemEnchantBook"/>. Live only: the NPC talk's open-dialog action (NpcTalk mode 3 sub 4,
/// argument "expMode" for the peachy mode) opens it. The enchantable bag holds the worn layer-0 equips too (uiitemenchantdialog.cpp:887).
/// </summary>
public partial class HudScene
{
    ItemEnchantDialogController itemEnchant;
    MovieDialog itemEnchantMovie;

    bool ItemEnchantOpen => itemEnchant != null && !itemEnchant.IsClosed;

    void OpenItemEnchant()
    {
        if (ItemEnchantOpen) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item enchant: needs the live session"); return; }
        var book = live.EnchantBook;
        book.IsGms2 = live.GameProfile.IsGms2;
        book.Send = live.SendEnchant;
        // a request the server leaves without a word: the time sync asked behind it is answered in order
        book.AskSign = () =>
        {
            if (live.GameSession is not { } session) return () => true;
            var request = session.NextTimeSyncRequest();
            live.SendEnchant(request);
            uint sequence = (uint)request.Sequence;
            return () => unchecked((int)(session.Latency.Answered - sequence)) >= 0;
        };
        book.CanUseItem = item => item?.Record is { } e && live.CanUseOwnItem(e);
        // vfunc_85 @0x1419bfca0 and OnSelectItem (uiitemenchantdialog.cpp:566, 747): FUN_141b213c0, a talk without an npc, sends
        // mode 6 with GetTalkNpcId (the npc data id, else the special npc); a field npc's talk sends mode 4
        book.Talk = () => (live.TalkWithoutNpc(), live.TalkNpcDataId);
        var table = hudModel.Tables.Items;
        var countByTag = Ms2.Ui.Hud.LapenshardUpgradeTabPage.TagCounter(() => live.Items.All, table, itemUse.Error);
        book.NeedsBindingBox = item => book.NeedsPeachyBindingBox(item, hudModel.IsFeatureEnabled(0x87),
            hudModel.Tables.EnchantItemBindingRequireLevel, countByTag, live.Me.User?.CharacterId ?? 0);
        ShowItemEnchant(book, cat => BagItemsOf(live, cat, table),
            countByTag,
            () => live.GameSession?.ServerTime ?? 0, live.EndTalkMode0,   // vfunc_67: SendNpcTalkMode0
            () => ItemEnchantDialogController.WornLayerItems(live.Me.Equips, table, hudModel.Tables.ItemModels),
            isGms2: live.GameProfile.IsGms2,
            saleRate: () => live.EnchantEvents.SaleEnchantRate() / 10000f + live.OwnAbilityRate(0x41),   // uiitemenchantdialog.cpp:992-993
            eventRate: live.EnchantEvents.EnchantRateForLevel);
    }

    static void EnchantBox(string text) => MessageBoxQueue.ShowMessageBox(text, 0, null, "");

    /// <summary>OnItemEnchant's modes 9 and 12 without the enchant window (scenestategame.cpp:6178-6204).</summary>
    void EnchantNotice(int id, int arg)
    {
        string text = ItemEnchantDialogController.NoticeOf(hudModel?.Tables, id, arg);
        if (text.Length == 0) return;
        if (id == 0) EnchantBox(text);
        else SystemNoticeText(text);
    }

    void ShowItemEnchant(Ms2.Ui.Items.ItemEnchantBook book, Func<int, IEnumerable<Ms2.Ui.Items.Item>> bag, Func<int, int> countByTag,
        Func<long> now, Action closed, Func<IEnumerable<Ms2.Ui.Items.Item>> worn = null, bool isGms2 = false,
        Func<float> saleRate = null, Func<int, uint> eventRate = null) =>
        ShowItemEnchantWindow(book, bag, countByTag, now, closed, worn, isGms2, saleRate, eventRate, TakeItemToChange(), false);

    /// <summary><paramref name="takesOver"/>: in the place of the one that is open, drawn another way.</summary>
    void ShowItemEnchantWindow(Ms2.Ui.Items.ItemEnchantBook book, Func<int, IEnumerable<Ms2.Ui.Items.Item>> bag, Func<int, int> countByTag,
        Func<long> now, Action closed, Func<IEnumerable<Ms2.Ui.Items.Item>> worn, bool isGms2,
        Func<float> saleRate, Func<int, uint> eventRate, long first, bool takesOver)
    {
        if (itemEnchantMovie != null) { itemEnchantMovie.Host.Unload(); itemEnchantMovie.QueueFree(); itemEnchantMovie = null; }
        var c = new ItemEnchantDialogController
        {
            FirstItem = first, TakesOver = takesOver,
            Book = book, Now = now, BagItems = bag, WornItems = worn ?? (() => System.Array.Empty<Ms2.Ui.Items.Item>()), CountByTag = countByTag,
            Enchantable = hudModel.Tables.ItemOptions.InEnchantLimit, GmLevel = () => ChatLog?.GmLevel() ?? 0,
            IsGms2 = isGms2,
            Feature86 = () => hudModel.IsFeatureEnabled(0x86) ? 1 : 0,
            SaleRate = saleRate ?? (() => 0f),
            EventRateBonus = eventRate ?? (_ => 0u),
            FailStackLimit = () => hudModel.Tables.EnchantFailStackUsingMaxCount,
            ExpDivisor = it => Ms2.Ui.Items.ItemEnchantBook.ExpDivisor(it, !isGms2),
        };
        c.NoticeText += SystemNoticeText;
        c.BoxText += EnchantBox;
        c.PlaySystemSound += key => FieldAudio.Instance?.PlayUi(key);
        c.Talk = () => World.NpcTalk.Current?.Cinematic;   // FindTalkCinematic(0x4e40)
        c.TalkBranch += result => Ms2Godot.Net.LiveSession.Instance?.SelectOwnTalkBranch(result);
        c.Closed += closed;
        // NotifyGameEventChanged while the window is open (the notice is registered in vfunc_8, taken back in vfunc_67)
        var events = Ms2Godot.Net.LiveSession.Instance?.EventStates;
        Action<int, string, int> gameEventChanged = (_, name, change) => { if (itemEnchant == c) c.OnGameEventChanged(name, change); };
        if (events != null) events.Changed += gameEventChanged;
        var stopBag = WatchBag(c.BagChanged);
        c.Gone += () =>
        {
            if (events != null) events.Changed -= gameEventChanged;
            stopBag();
        };
        c.Unloaded += () =>
        {
            itemEnchantMovie?.Host.Unload(); itemEnchantMovie?.QueueFree(); itemEnchantMovie = null;
        };
        itemEnchant = c;
        itemEnchantMovie = NewEnchantView(c, ReopenItemEnchant);
        reopenItemEnchant = () =>
        {
            if (itemEnchant != c || itemEnchantMovie == null) return;
            c.Closed -= closed;      // the talk goes on
            c.HandOver();
            ShowItemEnchantWindow(book, bag, countByTag, now, closed, worn, isGms2, saleRate, eventRate, c.FirstItem, true);
        };
        GD.Print($"item enchant: load={itemEnchantMovie.Loaded}");
        uiRoot.AddChild(itemEnchantMovie);
    }

    /// <summary>The scene ends with the windows open: they give the book and the inventory back.</summary>
    void UnloadUpgradeWindows()
    {
        var m = itemEnchantMovie;
        itemEnchantMovie = null;
        m?.Host.Unload();
        m?.QueueFree();
        DropItemRemakeMovie();
    }

    /// <summary>The open window follows the inventory. The items of one packet come one by one: they are taken over together, behind it.</summary>
    static Action WatchBag(Action follow)
    {
        if (Ms2Godot.Net.LiveSession.Instance?.Items is not { } items) return () => { };
        bool asked = false, over = false;
        void Take() { asked = false; if (!over) follow(); }
        void Moved() { if (!asked && !over) { asked = true; Callable.From(Take).CallDeferred(); } }
        Action<EquipItem> added = _ => Moved();
        Action<EquipItem, bool> removed = (_, _) => Moved();
        Action<long> changed = _ => Moved();
        items.Added += added; items.Removed += removed; items.Changed += changed;
        return () => { over = true; items.Added -= added; items.Removed -= removed; items.Changed -= changed; };
    }

    /// <summary>--uigen-open itemenchant: the dialog on a local book with one item and its info, for the gallery (no server).</summary>
    void OpenItemEnchantShot()
    {
        var table = hudModel.Tables.Items;
        int id = new[] { 11300001, 12000001, 20000001 }.FirstOrDefault(i => !string.IsNullOrEmpty(hudModel.Tables.ItemName(i)));
        if (id == 0) { GD.Print("item enchant shot: no item"); return; }
        var item = Ms2.Ui.Items.Item.Create(table, id, 1);
        item.Uid = 1;
        item.Record = new Ms2.Net.Packets.EquipItem { Id = id, Uid = 1 };
        var book = new Ms2.Ui.Items.ItemEnchantBook { Send = _ => { }, Find = u => u == 1 ? item : null, CanEnchantItem = _ => true };
        ShowItemEnchant(book, cat => cat == 0 ? new[] { item } : System.Array.Empty<Ms2.Ui.Items.Item>(), _ => 0, () => 0, () => { });
        book.Select(1);
        book.Apply(new Ms2.Net.Packets.ItemEnchantMessage.Info(1, 1, new Ms2.Net.Packets.EnchantIngredient[0], 0,
            new System.Collections.Generic.Dictionary<int, int> { [1] = 100 }, new Ms2.Net.Packets.EnchantRates(40, 0, 25, 5, 2), 0, 0, 0, id, 1, 1));
    }

    static IEnumerable<Ms2.Ui.Items.Item> BagItemsOf(Ms2Godot.Net.LiveSession live, int tab, Ms2.Ui.Items.ItemDataTable table)
    {
        if (live.Inventory == null) yield break;
        foreach (var cell in live.Inventory.Cells(tab))
            if (!cell.Empty && live.Items.Get(cell.Uid) is { } e && InventoryController.ToItem(e, table) is { } item) yield return item;
    }
}
