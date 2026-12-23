using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIItemAutoUseOptionDialog (0x4ef4), the pet's auto-use rows, with its C++ side as <see cref="ItemAutoUseOptionController"/>.
/// The client opens it from the pet info tab's PetInfoSkill::OnAutoItemUse (tabcontentspetinfo.cpp:913); <see cref="OpenItemAutoUse"/>
/// is that open (the pet window's <see cref="PetSystemDialogController.OpenAutoItemUse"/>). Its rows find their items through
/// CPetManager::FindItemById / CountItems: the pet bag first, then the inventory.
/// </summary>
public partial class HudScene
{
    ItemAutoUseOptionController itemAutoUse;
    MovieDialog itemAutoUseMovie;

    bool ItemAutoUseOpen => itemAutoUse != null && !itemAutoUse.IsClosed;

    /// <summary>CUIService::OpenDialog(0x4ef4): opens only a closed dialog.</summary>
    internal bool OpenItemAutoUse()
    {
        if (ItemAutoUseOpen) return true;
        if (itemAutoUseMovie != null) { itemAutoUseMovie.Host.Unload(); itemAutoUseMovie.QueueFree(); itemAutoUseMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new ItemAutoUseOptionController
        {
            Saved = () => live?.Pets.Options ?? System.Array.Empty<Ms2.Net.Packets.PetOption>(),
            Send = p => live?.SendPetOptions(p),
            HasPet = () => live?.Pets.Loot != null,
            SwapSaved = (a, b) => live?.Pets.SwapOptions(a, b),
            FindPetItem = id => PetBagItemById(live, id),
            CountPetItems = id => PetBagCount(live, id),
            FindPetItemByUid = uid => live?.Pets.Inventory?.ItemByUid(uid) is { } e ? InventoryController.ToItem(e, hudModel.Tables.Items) : null,
            ItemSoundById = id => PlayItemSound(hudModel.Tables.Items.Get(id)),
            SlotWorld = QuickSlotWorld,
            LinkItem = ChatLog.LinkItem,                    // Slot::vfunc_15: Shift+click links the row's item into the chat input
        };
        c.Unloaded += () =>
        {
            itemAutoUseMovie?.Host.Unload(); itemAutoUseMovie?.QueueFree(); itemAutoUseMovie = null;
        };
        itemAutoUse = c;
        itemAutoUseMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"item auto use: load={itemAutoUseMovie.Loaded}");
        uiRoot.AddChild(itemAutoUseMovie);
        return itemAutoUseMovie.Loaded;
    }

    /// <summary>CPetManager::FindItemById (@0x140c892c0): the pet bag's item of the id, else the inventory's (FUN_140a5e2e0).</summary>
    Ms2.Ui.Items.Item PetBagItemById(Ms2Godot.Net.LiveSession live, int id)
    {
        if (id == 0 || live == null) return null;
        var table = hudModel.Tables.Items;
        // CPetInventory::FindUsableItemById (petmanager.cpp:252) skips what PC::CanUseItem refuses, then FUN_140a5e2e0 (inventory.cpp:663) does the same
        var found = Ms2.Ui.Items.InventoryCount.FirstByIdPetBagFirst(live.Pets.Inventory?.All, live.Items.All, table, id, live.CharacterId, live.ServerTime, live.OwnItemUsePc());
        return found != null ? InventoryController.ToItem(found, table) : null;
    }

    /// <summary>CPetManager::CountItems(id, 0) (@0x140c89440): the pet bag's count of the id plus the inventory's (FUN_140a5f180).</summary>
    int PetBagCount(Ms2Godot.Net.LiveSession live, int id)
    {
        if (live == null) return 0;
        // CPetInventory::GetItemCount (petmanager.cpp:396) skips what PC::CanUseItem refuses, as FUN_140a5f180 does (inventory.cpp:798)
        return Ms2.Ui.Items.InventoryCount.ByIdWithPetBag(live.Pets.Inventory?.All, live.Items.All, hudModel.Tables.Items, id, live.CharacterId, live.ServerTime, live.OwnItemUsePc());
    }

    internal bool OpenItemAutoUseScripted() => OpenItemAutoUse() && ItemAutoUseOpen;

    /// <summary>The live run's step: the bag item dragged from its bag slot onto a row (the controller's SlotDroppedOn with the bag as
    /// the source); true when the row then holds the item.</summary>
    internal bool ItemAutoUseDropScripted(int row, int itemId, int tab)
    {
        if (!ItemAutoUseOpen || BagSlotScripted(itemId, tab) is not { } from) return false;
        itemAutoUse.SlotDroppedOn(ItemAutoUseOptionController.SlotName(row), from, inventory);
        return itemAutoUse.ItemIdOf(row) == itemId;
    }

    /// <summary>The live run's step: the dropdown of a row set to a threshold row through the movie's own list, then OK.</summary>
    internal bool ApplyItemAutoUseScripted(int row, int selected)
    {
        if (!ItemAutoUseOpen) return false;
        return itemAutoUse.SelectRow(row, selected) && itemAutoUse.OnCallback("onclickok", System.Array.Empty<object>());
    }
}
