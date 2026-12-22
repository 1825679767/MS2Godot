using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// Another player's pet window (uiotherpetsystemdialog): UIOtherPetSystemDialog (0x4f41), the pet window with vfunc_84 0
/// (TabContentsPetInfo(0): the "OtherPetInfoBasic" bag, no rename, the auto item rows without their buttons, the pet bag's slot count from the pet
/// row). ShowPet (@0x140e6d4a0, from the ResponsePet 0x10 handler) keeps the owner and the pet item (FUN_140e6d5b0) and opens
/// the window, or on an open one sets the title and sends the page event 0; the title (FUN_140e6d6b0) is s_pet_owner with the
/// owner's name, untouched when the owner is not in the field. vfunc_67 drops the pet.
/// </summary>
public sealed class OtherPetSystemDialogController : PetSystemDialogController
{
    public override string Movie => "uiotherpetsystemdialog";
    protected override bool TweenEnabled => true;   // UIOtherPetSystemDialog ctor: SetTweenEnabled(1) (uiotherpetsystemdialog.cpp:52)
    public override string TypeName => "OtherPetSystemDialog";
    public new const int UiId = 0x4f41;
    protected override int PetKind => 0;

    Item shown;
    public string Owner { get; private set; }

    public OtherPetSystemDialogController() => Pet = () => shown;

    /// <summary>FUN_140e6d5b0 on an open window: the shown pet and its owner's name (null: the owner is not in the field), the
    /// title, the page event 0. The host opens a closed window first; a null pet is ignored (ShowPet).</summary>
    public void ShowPet(Item pet, string owner)
    {
        if (pet == null) return;
        shown = pet;
        Owner = owner;
        if (Host == null || IsClosed) return;
        SetTitle();
        NotifyPage(0);
    }

    public override void Close()
    {
        base.Close();
        shown = null;
    }

    /// <summary>Streamer mode switched: the owner in the title again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) SetTitle();
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        SetTitle();
    }

    void SetTitle()
    {
        if (Owner != null && Host.Child("m_title") is { } title) Host.Set(title, "text", ClientFormat.Format(T("s_pet_owner"), Model.ShownName(Owner)));
    }
}
