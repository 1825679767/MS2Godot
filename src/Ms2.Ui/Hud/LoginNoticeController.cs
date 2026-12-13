using Ms2.Net.Wire;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UILoginNotice (dialog 0x4f2a, movie uiloginnotice, GetTypeName "LoginNotice"; uiloginnotice.cpp). The ctor sets m_80 0 (no saved window
/// position). OnLoadComplete (@0x140ea61d0, :32-53) is UIDialog's, BindCloseButton("m_closeButton"), the m_createButton click handler
/// (SwfLoadError without the button) and SendNoticeDialog (@0x140ea64e0), SendOp::NoticeDialog u8 1. The create button
/// (OnClickCreateButton @0x140ea6540) opens dialog 0x4eea (the character create) and closes this one (vfunc_67).
/// The opener: UICharacterListDialog::OnLoadComplete (uicharacterlistdialog.cpp:709-710) opens 0x4f2a while IsBurningLevelupEventRunning
/// (:880-888: the server's LoginNotice game event is on, CGameRule::IsLoginNoticeOn, and the attend table's kind 900 lookup does not
/// answer true), and its vfunc_67 closes it again (:806-807).
/// The lobby holds the LoginNotice game event (<see cref="LoginNoticeEvents"/>, GameEventLoginNotice::OnStart, gameeventlobbymap.cpp:115)
/// from the login connection's GameEvent packets, and the character list scene opens this dialog when it loads. Neither the KMS fork
/// nor upstream Maple2 handles NoticeDialog (the opcode is only in RecvOp).
/// </summary>
public sealed class LoginNoticeController : UiController
{
    public const int UiId = 0x4f2a;

    /// <summary>The attend table kind whose true value turns the notice off for the account (IsBurningLevelupEventRunning, :885).</summary>
    public const int AttendKind = 900;

    /// <summary>The character create dialog OnClickCreateButton opens (:56-60).</summary>
    public const int CreateDialogId = 0x4eea;

    public override string Movie => "uiloginnotice";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "LoginNotice";    // GetTypeName (:35)

    /// <summary>SendNoticeDialog's packet to the server (FUN_140710590).</summary>
    public Action<IOutPacket> Send = _ => { };

    /// <summary>CUIService::OpenDialog(id), what OnClickCreateButton does with 0x4eea.</summary>
    public event Action<int> OpenDialog;

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindCloseButton("m_closeButton");
        var create = Host.Child("m_createButton");
        if (create == null) Host.RT.NoteMissing("login notice: m_createButton");
        else Listen(create, OnClickCreateButton);
        Send(new NoticeDialogShown());
    }

    /// <summary>OnClickCreateButton (@0x140ea6540).</summary>
    public void OnClickCreateButton()
    {
        OpenDialog?.Invoke(CreateDialogId);
        Close();
    }

    void Listen(object target, Action a)
    {
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(target, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>BindCloseButton (uidialog.cpp:977): the child's click runs the close.</summary>
    void BindCloseButton(string name)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing("login notice: " + name); return; }
        Listen(b, Close);
    }
}
