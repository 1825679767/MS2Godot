using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIHomeInfoEditDialog (dialog 0x4f79, GetTypeName "HomeInfoEditDialog" @0x140c264f0; uihomeinfoeditdialog.cpp), a modal dialog: the
/// home's name and notice. OnConfirm sends the name (RequestCube 0x15) when the client's name check passes and then the notice
/// (RequestCube 0x1d); a refused name shows the check's text and keeps the dialog open with nothing sent. The texts shown change only
/// when the server answers (ResponseCube 0x15 / 0x1d).
/// </summary>
public class HomeInfoEditDialogController : ModalDialogController
{
    public const int UiId = HomeInfoDialogController.EditUiId;
    public override int TypeId => UiId;

    public override string Movie => "uihomeinfoeditdialog";
    protected override bool TweenEnabled => true;   // UIHomeInfoEditDialog ctor: SetTweenEnabled(1) (uihomeinfoeditdialog.cpp:125)
    /// <summary>Unused: the movie class's methods are not public (onConfirm, onChangeHomeName ...), see FindEntity.</summary>
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.HomeInfoEditDialog";

    /// <summary>The movie's entity is found by its class (HomeInfoEditDialog).</summary>
    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }
    public override string TypeName => "HomeInfoEditDialog";

    /// <summary>GetHomeInfoDialog(0x4ed8): the home info dialog when it is up, else null.</summary>
    public Func<HomeInfoDialogController> InfoDialog = () => null;
    /// <summary>The CubeMapInformationService (GetHomeName reads its name, FUN_1410c31d0); null for none.</summary>
    public Func<CubeMapInfo> CubeMap = () => null;
    /// <summary>GetLanguage.</summary>
    public Func<int> Language = () => 0;
    /// <summary>GetStringCommon.</summary>
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>CommonString GetChecker; null skips the name and its send.</summary>
    public BanTextChecker Checker;
    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    /// <summary>FUN_140c26920 (@0x140c26920): the name's limit, 8 for languages 0 and 1, else 16.</summary>
    public static int NameMaxChars(int language) => language is 0 or 1 ? 8 : 0x10;

    /// <summary>FUN_140c26850 (@0x140c26850): the info dialog's notice text, or common 0x574 without it.</summary>
    string NoticeText() => InfoDialog() is { } d ? d.NoticeText() : Common(0x574);

    /// <summary>OnLoadComplete (@0x140c26540): UIModalDialog's, then m_homeName (its limit and the home's name) and m_homeNotice
    /// (100 characters and the notice).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        if (Host.Child("m_homeName") is { } name)
        {
            Host.Set(name, "maxChars", (double)NameMaxChars(Language()));
            Host.Set(name, "text", CubeMap()?.Name ?? "");
        }
        if (Host.Child("m_homeNotice") is { } notice)
        {
            Host.Set(notice, "maxChars", 100.0);
            Host.Set(notice, "text", NoticeText());
        }
    }

    /// <summary>vfunc_43 (@0x140c26770): vfunc_2(0, 0, 0), the centre.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    /// <summary>vfunc_28 (@0x140c267e0): UIDialog's, then OnConfirm (compared without case).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "OnConfirm", StringComparison.OrdinalIgnoreCase)) return false;
        OnConfirm();
        return true;
    }

    /// <summary>
    /// OnConfirm (@0x140c26970): only while the info dialog is up. The name loses its leading and trailing commas (CString::Trim(L","));
    /// a passing CheckHomeName sends 0x15 with it, a failing one shows its text (box 0) and returns with the dialog open and nothing
    /// more sent. Then the notice goes out as typed (0x1d), and the dialog closes (vfunc_67).
    /// </summary>
    public void OnConfirm()
    {
        if (InfoDialog() != null && Host?.Entity != null)
        {
            if (Host.Child("m_homeName") is { } nameInput && Checker != null)
            {
                string name = Avm2.Rt.ToString(Host.Get(nameInput, "text")).Trim(',');
                if (Checker.CheckHomeName(name, out var message) == 0) Send(new HomeNameRequest(name));
                else
                {
                    ShowBox(MessageBoxQueue.Create(0, message ?? "", null, ""));
                    return;
                }
            }
            if (Host.Child("m_homeNotice") is { } notice)
                Send(new HomeMessageRequest(Avm2.Rt.ToString(Host.Get(notice, "text"))));
        }
        Close();
    }
}
