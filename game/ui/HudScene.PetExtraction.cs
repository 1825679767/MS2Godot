using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The pet extraction window: UIPetExtractionScrollDialog (0x4f4a) as <see cref="PetExtractionScrollDialogController"/>, opened by
/// using a "PetExtraction" scroll and answered by PetSkinBadge. Live only.
/// </summary>
public partial class HudScene
{
    PetExtractionScrollDialogController petExtraction;  // from open until the close
    MovieDialog petExtractionMovie;                     // the movie, from open until the unload

    bool PetExtractionOpen => petExtraction != null && !petExtraction.IsClosed;

    /// <summary>PetExtraction (@0x140d21a10): SetScrollUid(the scroll's uid), then the open.</summary>
    void OpenPetExtraction(Item scroll)
    {
        if (PetExtractionOpen) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("pet extraction: needs the live session"); return; }
        if (petExtractionMovie != null) { petExtractionMovie.Host.Unload(); petExtractionMovie.QueueFree(); petExtractionMovie = null; }
        var tables = hudModel.Tables;
        Item ItemOf(EquipItem e) => e == null ? null : InventoryController.ToItem(e, tables.Items);
        var c = new PetExtractionScrollDialogController
        {
            UseItem = (uid, arg) => live.Inventory?.RequestUse?.Invoke(uid, arg),
            Find = uid => ItemOf(live.Items.Get(uid)),
            Notice = t => SystemNoticeText(t, SystemTextController.Warning, false),   // ShowSystemNotice(text, 1, 0): no chat line (uipetextractionscrolldialog.cpp:256-266)
            Text = key => tables.Common(key) ?? key,
            ItemName = item => ItemTooltip.FormatName(tables, item),
        };
        c.SetScrollUid(scroll.Uid);
        c.InventoryButtons += InventoryButtonsAndFlags;
        live.PetSkinBadgeReceived += c.OnResult;
        c.Closed += () => live.PetSkinBadgeReceived -= c.OnResult;
        c.Unloaded += () =>
        {
            petExtractionMovie?.Host.Unload(); petExtractionMovie?.QueueFree(); petExtractionMovie = null;
        };
        petExtraction = c;
        BindBoxAnswers();
        petExtractionMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"pet extraction: load={petExtractionMovie.Loaded}");
        uiRoot.AddChild(petExtractionMovie);
    }

    // ---- the scripted live run's hooks -----------------------------------------------------------------------------------

    /// <summary>The open window: the target pet's uid and the badge's item id; null when it is not open.</summary>
    public (long Target, int Badge)? PetExtractionScripted() =>
        PetExtractionOpen ? (petExtraction.TargetUid, petExtraction.Badge?.ItemId ?? 0) : null;

    /// <summary>The bag pet <paramref name="uid"/> dropped on the slot (FUN_140e71d40).</summary>
    public bool PetExtractionDropScripted(long uid)
    {
        if (!PetExtractionOpen) return false;
        petExtraction.DropPet(uid);
        return petExtraction.TargetUid == uid;
    }

    /// <summary>onOk's confirm answered yes (OnConfirmUseScroll(0)): the scroll's use with the target's uid.</summary>
    public bool PetExtractionConfirmScripted()
    {
        if (!PetExtractionOpen) return false;
        petExtraction.OnConfirmUseScroll(0);
        return true;
    }
}
