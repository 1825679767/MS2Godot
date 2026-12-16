using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The GM item create window UIItemOptionCreateDialog (0x4ecd) as <see cref="ItemOptionCreateDialogController"/>: left Ctrl+O in
/// the field toggles it for a GM account (UISceneGamePlay::HandleDebugHotkeys, uiscenegame.cpp:1290, a developer build hotkey the
/// retail client lacks; <see cref="ItemOptionCreateDialogController.HotkeyOpens"/>); the create button sends RequestItemCreate.
/// Live only.
/// </summary>
public partial class HudScene
{
    ItemOptionCreateDialogController itemOptionCreate;   // from open until the close
    MovieDialog itemOptionCreateMovie;                   // the movie, from open until the next open or the unload

    bool ItemOptionCreateOpen => itemOptionCreate != null && !itemOptionCreate.IsClosed;

    void UnloadItemOptionCreate()
    {
        if (ItemOptionCreateOpen) itemOptionCreate.Close();
        itemOptionCreate = null;
        if (itemOptionCreateMovie == null) return;
        itemOptionCreateMovie.Host.Unload();
        itemOptionCreateMovie.QueueFree();
        itemOptionCreateMovie = null;
    }

    /// <summary>CUIService::ToggleDialog(0x4ecd).</summary>
    void ToggleItemOptionCreate()
    {
        if (ItemOptionCreateOpen) { itemOptionCreate.Close(); return; }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item create: needs the live session"); return; }
        if (itemOptionCreateMovie != null) { itemOptionCreateMovie.Host.Unload(); itemOptionCreateMovie.QueueFree(); itemOptionCreateMovie = null; }
        var c = new ItemOptionCreateDialogController { Send = live.SendItemCreate };
        itemOptionCreate = c;
        itemOptionCreateMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item create: load={itemOptionCreateMovie.Loaded}");
        uiRoot.AddChild(itemOptionCreateMovie);
    }

    /// <summary>
    /// The window's vfunc_13 (@0x1412d27d0) takes Enter (the search) and Tab (onTabKey) while it is open. Left Ctrl+O
    /// (IsKeyDown(0x1d), WasKeyPressed(0x18)) in the field scene toggles it unless FUN_14116d7a0(0xf) holds input back, for a GM
    /// account only (<see cref="ItemOptionCreateDialogController.HotkeyOpens"/>, ChatLog's GM level); the key goes on as the Ctrl+P
    /// one does.
    /// </summary>
    bool ItemOptionCreateKeys(InputEventKey k, bool field)
    {
        if (ItemOptionCreateOpen && ViewShown(itemOptionCreateMovie))
        {
            if (k.Keycode == Key.Enter) return itemOptionCreate.EnterKey();
            if (k.Keycode == Key.Tab) return itemOptionCreate.TabKey();
        }
        if (field && k.PhysicalKeycode == Key.O && LeftCtrlDown && k.CtrlPressed && !Ms2.Ui.InputBlock.Active
            && ItemOptionCreateDialogController.HotkeyOpens(ChatLog?.GmLevel() ?? 0))
            ToggleItemOptionCreate();
        return false;
    }

    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool ItemOptionCreateOpenScripted() => ItemOptionCreateOpen && itemOptionCreateMovie?.Loaded == true;

    /// <summary>The Ctrl+O toggle itself (the scripted run opens it without the GM test).</summary>
    public void ItemOptionCreateToggleScripted() => ToggleItemOptionCreate();

    /// <summary>The search box's Enter with <paramref name="text"/>; the listed ids' count.</summary>
    public int ItemOptionCreateSearchScripted(string text)
    {
        if (!ItemOptionCreateOpenScripted()) return -1;
        itemOptionCreate.UpdateItemList("", text);
        return itemOptionCreate.ListedIds.Count;
    }

    /// <summary>The create button: the movie's OnCreateItem(item, count, rank).</summary>
    public bool ItemOptionCreateScripted(int itemId, int count, int rank)
    {
        if (!ItemOptionCreateOpenScripted()) return false;
        return itemOptionCreate.OnCallback("OnCreateItem", new object[] { (uint)itemId, (uint)count, (uint)rank });
    }
}
