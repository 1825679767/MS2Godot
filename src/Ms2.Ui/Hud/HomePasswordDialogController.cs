using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIHomePasswordDialog (ms2/client/ms2/uihomepassworddialog.cpp; UI id 0x4ed6, GetTypeName "HomePasswordDialog" @0x1412c8cb0):
/// the house password window of a password cube (function cube sub kind 6). CFunctionCubeObject::OpenHomePassword
/// (@0x1412282a0, functioncubeobject.cpp:1073) opens it with the cube's id (SetPassword, m_178). It shows whether a password is
/// set until when (the home info's +0x38), sets a 6-character password (RequestCube 0x18 mode 1) and clears it after a yes/no box
/// (mode 0); its close tells the server the cube is left (FunctionCube 7 with the cube id).
/// </summary>
public sealed class HomePasswordDialogController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4ed6;
    public const string StopTag = "onStop";

    public override string Movie => "uihomepassworddialog";
    protected override bool TweenEnabled => true;   // UIHomePasswordDialog ctor: SetTweenEnabled(1) (uihomepassworddialog.cpp:48)
    protected override string EntityMethod => "setState";
    public override string TypeName => "HomePasswordDialog";

    /// <summary>m_178: the password cube's id (SetPassword @0x1412c9680).</summary>
    public string CubeId { get; private set; } = "";

    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>MyPC::GetUGCMapInfo (null for none); +0x38 (<see cref="ResponseCubeHomeInfo.PasswordExpiry"/>) is the password's expiry.</summary>
    public Func<ResponseCubeHomeInfo> OwnInfo = () => null;
    public Func<long> ServerTime = () => 0;
    public Func<int, string> Common = MessageBoxData.Common;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): the common text box.</summary>
    public Action<int> ShowCommon = id => MessageBoxQueue.ShowCommon(id, 0, null, "");
    /// <summary>ShowMessageBox(text, type, listener, tag).</summary>
    public Action<string, int, IMessageBoxListener, string> ShowMessage = (t, type, l, tag) => MessageBoxQueue.ShowMessageBox(t, type, l, tag);
    public Action NextBox = MessageBoxQueue.Next;

    /// <summary>SetPassword (@0x1412c9680).</summary>
    public void SetPassword(string cubeId) => CubeId = cubeId ?? "";

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>The password's expiry (+0x38) while it is later than the server time, else null.</summary>
    long? ActiveExpiry() => OwnInfo() is { } info && ServerTime() < info.PasswordExpiry ? info.PasswordExpiry : null;

    /// <summary>
    /// OnLoadComplete (@0x1412c8db0, :88-115): UIDialog's; with a player and its home info, "setState"(text, set) where set is
    /// server time &lt; +0x38: set gives 0xb08 with the expiry's year, month, day, hour and minute, else 0xb09.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity is not { } e || !HasPlayer() || OwnInfo() == null) return;
        if (ActiveExpiry() is long expiry)
        {
            var t = MsTime.LocalTm(expiry);
            Host.Invoke(e, "setState", F(0xb08, t.Year, t.Month, t.Day, t.Hour, t.Minute), true);
        }
        else Host.Invoke(e, "setState", Common(0xb09) ?? "", false);
    }

    /// <summary>vfunc_43 (@0x1412c94d0): UIDialog's, then the entity's vfunc_2(0, 0, 0), align 0.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 0, 0, 0);
    }

    /// <summary>
    /// vfunc_28 (@0x1412c9090, :124-172): OnClose closes (vfunc_67); OnConfirm(password, flag) trims the password: not 6
    /// characters gives box 0xb0a, else SendRequestCube(1, password); OnStop, with a password still running, asks box type 1 of
    /// 0xb06 (the expiry) tagged "onStop". All three are answered.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "onconfirm":
                if (args.Length > 0)
                {
                    string password = Rt.ToString(args[0]).Trim();
                    if (password.Length != 6) ShowCommon(0xb0a);
                    else SendRequestCube(1, password);
                }
                return true;
            case "onstop":
                if (HasPlayer() && ActiveExpiry() is long expiry)
                {
                    var t = MsTime.LocalTm(expiry);
                    ShowMessage(F(0xb06, t.Year, t.Month, t.Day, t.Hour, t.Minute), 1, this, StopTag);
                }
                return true;
        }
        return false;
    }

    /// <summary>vfunc_67 (@0x1412c8d30, :71-78): FunctionCube 7 with the cube id, then UIDialog's close.</summary>
    public override void Close()
    {
        if (IsClosed) return;
        Send(new HomePasswordCloseRequest(CubeId));
        base.Close();
    }

    /// <summary>OnMessage (@0x1412c9580, :185-197): a box's answer takes the next box; yes on "onStop" clears the password
    /// (SendRequestCube(0, "")). Every yes is handled, the other answers are not.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox();
        if (button != 0) return false;
        if (tag == StopTag) SendRequestCube(0, "");
        return true;
    }

    /// <summary>SendRequestCube (@0x1412c96d0, :199-213): with a player and its home info, RequestCube 0x18.</summary>
    void SendRequestCube(byte mode, string password)
    {
        if (!HasPlayer() || OwnInfo() == null) return;
        Send(new HomePasswordRequest(mode, password));
    }
}
