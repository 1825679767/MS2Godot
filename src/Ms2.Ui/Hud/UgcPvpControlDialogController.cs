using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUGCPVPControlDialog (client/ms2/uiugcpvpcontroldialog.cpp, UI id 0x4f64, type name "UGCPVPControlDialog", movie
/// uiugcpvpcontroldialog): the start panel of a user made PvP map. HomeAction kind 14, sub 0 opens it and carries six option flags
/// (ReadPvpControl @0x140fb5650: the dialog opened, then six u8 into m_b178..m_b17d; <see cref="UgcPvpControl"/>). OnLoadComplete
/// (@0x140fb54f0) binds the drag bar "m_dragBar" and the close button "m_btnClose" and calls the movie's setData with the six flags.
/// vfunc_28 (@0x140fb5790) takes OnStart: the six int arguments go out as HomeAction u8 0xe, u8 1 and six u8
/// (<see cref="HomeActionPvpControlRequest"/>), and the dialog closes either way.
/// <para>STILL-OPEN: the client reads six arguments but checks only nArgs >= 5; with five arguments it reads a sixth value past the
/// list. Here a missing sixth argument is 0.</para>
/// </summary>
public sealed class UgcPvpControlDialogController : UiController
{
    public const int UiId = 0x4f64;

    public override string Movie => "uiugcpvpcontroldialog";
    protected override string EntityMethod => "setData";
    /// <summary>GetTypeName (@0x140fb54a0).</summary>
    public override string TypeName => "UGCPVPControlDialog";

    byte[] flags = new byte[6];   // m_b178..m_b17d

    /// <summary>FUN_140710590: sends a packet; false when it did not go out.</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>FUN_141924680: opens this dialog.</summary>
    public Action OpenRequested = () => { };

    public IReadOnlyList<byte> Flags => flags;

    /// <summary>ReadPvpControl (@0x140fb5650): the dialog opened, then the six flags kept (shown by OnLoadComplete). The client's
    /// movie loads after the read, so OnLoadComplete sees the new flags; here the open can load at once, so the flags are kept
    /// first.</summary>
    public void OnControl(UgcPvpControl m)
    {
        flags = new[] { m.Flag0, m.Flag1, m.Flag2, m.Flag3, m.Flag4, m.Flag5 };
        OpenRequested();
    }

    /// <summary>OnLoadComplete (@0x140fb54f0): UIDialog's, the drag bar and close button (the movie's own handlers), setData(six flags).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar"), uiugcpvpcontroldialog.cpp:74; the movie does not bind it itself
        if (Host.Child("m_btnClose") is { } x)
        {
            Func<object[], object> f = _ => { Close(); return null; };
            Host.Invoke(x, "addEventListener", "buttonClick", f, false, 0, false);   // BindCloseButton
        }
        if (Host?.Entity != null)
            Host.Invoke(Host.Entity, "setData", (int)flags[0], (int)flags[1], (int)flags[2], (int)flags[3], (int)flags[4], (int)flags[5]);
    }

    /// <summary>vfunc_28 (@0x140fb5790): OnStart sends the flags (with five or more arguments), then closes.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "OnStart", StringComparison.OrdinalIgnoreCase)) return false;
        if (args is { Length: >= 5 })
        {
            byte B(int i) => i < args.Length ? (byte)(int)Ms2.Avm2.Rt.ToNumber(args[i]) : (byte)0;
            Send(new HomeActionPvpControlRequest(B(0), B(1), B(2), B(3), B(4), B(5)));
        }
        Close();
        return true;
    }
}
