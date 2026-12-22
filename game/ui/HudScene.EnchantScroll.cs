using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The enchant scroll window UIEnchantScrollDialog (0x4ee0) with its C++ side as <see cref="EnchantScrollDialogController"/>,
/// over the session's <see cref="Ms2.Ui.Items.EnchantScrollBook"/>. Live only: the server opens it (EnchantScroll mode 0,
/// FUN_140f3b920's OpenDialog) after the scroll's item use (the EnchantScroll item function @0x140d225d0).
/// </summary>
public partial class HudScene
{
    EnchantScrollDialogController enchantScroll;    // from open until the close
    MovieDialog enchantScrollMovie;                  // the movie, from open until the unload
    bool enchantScrollWatched;
    Action unwatchEnchantScroll;                     // removed as the HUD leaves the tree

    bool EnchantScrollOpen => enchantScroll != null && !enchantScroll.IsClosed;

    void WatchEnchantScroll()
    {
        if (enchantScrollWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        enchantScrollWatched = true;
        var book = live.ScrollBook;
        book.OpenRequested += OpenEnchantScroll;
        book.Rewarded += OnEnchantScrollReward;
        // FUN_140f3c6c0 runs on the dialog object whether the window is open or not (OnEnchantScroll, scenestategame.cpp:8084):
        // a result after the window closed still refreshes the bag slot, shows the box or the code's notice.
        var results = new EnchantScrollResults(book)
        {
            Model = hudModel,
            FindItem = uid => live.Items.Get(uid) is { } e ? InventoryController.ToItem(e, hudModel.Tables.Items) : null,
        };
        results.NoticeText += SystemNoticeText;
        results.InventorySlotRefresh += uid => inventory?.RefreshItemSlot(uid);
        unwatchEnchantScroll = () =>      // the session and its book outlive this HUD
        {
            book.OpenRequested -= OpenEnchantScroll;
            book.Rewarded -= OnEnchantScrollReward;
            results.Detach();
            // The window goes with the HUD (vfunc_67, uienchantscrolldialog.cpp:136): its handlers leave the book and the
            // book's IsOpen clears, so the next scroll use opens the window again (FUN_140f3b920's OpenDialog, :199).
            if (EnchantScrollOpen) enchantScroll.Close();
            enchantScroll = null;
            if (enchantScrollMovie != null) { enchantScrollMovie.Host.Unload(); enchantScrollMovie.QueueFree(); enchantScrollMovie = null; }
            enchantScrollWatched = false;
        };
    }

    /// <summary>CSceneStateGame::OnEnchantScroll mode 4 (@0x141734950, scenestategame.cpp:8100-8115): shows each reward item
    /// on UIRewardNotify (0x4e5d) and refreshes UIMasteryDialog's magic scroll page (FUN_140eb4ba0 @0x140eb4ba0).</summary>
    void OnEnchantScrollReward(EnchantScrollMessage.Reward reward)
    {
        var notify = EnsureRewardNotify();
        foreach (var (itemId, count) in reward.Items)
            notify.ShowItemReward(itemId, count);
        mastery?.RefreshMagicScrollPage();
    }

    /// <summary>CUIService::OpenDialog(0x4ee0): the movie loads, and its OnLoadComplete runs UpdateScrollInfo.</summary>
    void OpenEnchantScroll()
    {
        if (EnchantScrollOpen) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (enchantScrollMovie != null) { enchantScrollMovie.Host.Unload(); enchantScrollMovie.QueueFree(); enchantScrollMovie = null; }
        var book = live.ScrollBook;   // its sends, item lookup and store are the session's (set with each packet)
        var c = new EnchantScrollDialogController
        {
            Book = book,
            FindItem = uid => live.Items.Get(uid) is { } e ? InventoryController.ToItem(e, hudModel.Tables.Items) : null,
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            ReplaceValueWords = t => hudModel.Tables.ReservedWords.ReplaceValueWords(t, hudModel.ShownSelfName),
        };
        c.Unloaded += () =>
        {
            enchantScrollMovie?.Host.Unload(); enchantScrollMovie?.QueueFree(); enchantScrollMovie = null;
        };
        enchantScroll = c;
        enchantScrollMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"enchant scroll: load={enchantScrollMovie.Loaded}");
        uiRoot.AddChild(enchantScrollMovie);
    }

    // ---- the scripted live run's hooks (LiveSession.CombatRun's scroll steps) ----------------------------------------

    /// <summary>The scroll window is open with its movie loaded.</summary>
    public bool EnchantScrollOpenScripted() => EnchantScrollOpen && enchantScrollMovie?.Loaded == true;

    /// <summary>The bag item <paramref name="itemId"/> dragged from its bag slot onto the window's slot (the movie's notifySlotDrop on
    /// "EnchantScrollDialog" with the bag as the source, the controller's SlotDroppedOn); false without the window or the item.</summary>
    public bool EnchantScrollDropScripted(int itemId, int tab)
    {
        if (!EnchantScrollOpen || BagSlotScripted(itemId, tab) is not { } from) return false;
        enchantScroll.SlotDroppedOn(EnchantScrollDialogController.Slot, from, inventory);
        return true;
    }

    /// <summary>A click on the window's enchant button (m_enchant's CLICK, the movie's onEnchant with its m_guid).</summary>
    public bool EnchantScrollPressScripted()
    {
        if (!EnchantScrollOpenScripted() || enchantScrollMovie.Host.Child("m_enchant") is not { } button) return false;
        var h = enchantScrollMovie.Host;
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        return true;
    }

    /// <summary>The window's book as the run reads it: the scroll, the type, the target level and the item on the slot.</summary>
    public (long Scroll, int Type, int Target, long Slot, bool Open) EnchantScrollStateScripted() =>
        Ms2Godot.Net.LiveSession.Instance?.ScrollBook is { } b ? (b.ScrollUid, b.Type, b.TargetLevel, b.SlotItemUid, EnchantScrollOpen) : default;

    /// <summary>The window closed as its close button closes it.</summary>
    public void EnchantScrollCloseScripted() { if (EnchantScrollOpen) enchantScroll.Close(); }
}
