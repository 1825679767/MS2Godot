using Ms2.Avm2;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIEnterEventFieldDialog (client/ms2/uientereventfielddialog.cpp, "EnterEventFieldDialog", UI id 0x4f00, movie
/// uientereventfielddialog on the dialog layer 25): the button a running EventFieldPopup game event shows under the minimap
/// (<see cref="EventFieldPopups"/>). Its click (the movie's m_enterButton, "onEnterEventField") asks with a yes / no box whether
/// to enter the event's field; yes sends EnterEventField. Every second it hides itself in a tutorial field, in the event's own
/// field and in the map types 5, 7, 8, 9, 14 and 17 (CFieldData::FUN_1403752c0, fielddata.cpp:783). The ctor (@0x140f3fb10)
/// sets m_2c 0x19 and SetFlag(0, 1): an always-on dialog.
/// </summary>
public sealed class EnterEventFieldDialogController : UiController
{
    public const int UiId = 0x4f00;
    /// <summary>The minimap's UI id (FindMinimapDialog(0x4e29) in vfunc_43).</summary>
    public const int MinimapUiId = 0x4e29;
    /// <summary>s_gameevent_enterfield_confirm, the box text with the field's name.</summary>
    public const int ConfirmTextId = 0xc3e;
    /// <summary>The interval of vfunc_72's m_tick check.</summary>
    public const uint VisibleMs = 1000;

    public override string Movie => "uientereventfielddialog";
    public override int LoadLayer => CommonDepth.Dialog;
    protected override string EntityMethod => "alignment";
    public override string TypeName => "EnterEventFieldDialog";   // GetTypeName (@0x140f3fbe0)
    public override bool AlwaysOn => true;                         // ctor SetFlag(0, 1)
    /// <summary>No SetTweenEnabled in the ctor (@0x140f3fb10): m_c4 stays 0, so UIDialog::OnLoadComplete (uidialog.cpp:701) never
    /// invokes startOpen and the align widget's place (table/alignwidget.xml, top right) is not tweened back to the movie's y.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>The ms tick of m_tick (Unk_IntervalTimer).</summary>
    public Func<uint> NowMs = () => (uint)Environment.TickCount;
    /// <summary>WorldService::GetFieldData: the current field's id, HasTutorialType and map type; null without one.</summary>
    public Func<(int Id, bool Tutorial, int MapType)?> CurrentField = () => null;
    /// <summary>FindMinimapDialog(0x4e29): null without one; else whether its movie is loaded (FUN_1422dc430) and its clip's
    /// global x (LocalToGlobal of its ASMovieClip; null when that fails).</summary>
    public Func<(bool Loaded, double? X)?> Minimap = () => null;
    /// <summary>FUN_140d73f20 + FUN_140d73c60: the box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_140710590: the packet sent; null = not connected.</summary>
    public Action<Ms2.Net.Wire.IOutPacket> Send;
    /// <summary>FUN_141924680: the host loads the movie when it is not.</summary>
    public Action OpenRequested;

    /// <summary>m_nFieldId: the event's field.</summary>
    public int FieldId { get; private set; }
    uint lastTick;     // m_tick

    /// <summary>SetFieldId (@0x140f40320).</summary>
    public void SetFieldId(int fieldId) => FieldId = fieldId;

    /// <summary>GameEventEventFieldPopupCli::OnStart (@0x140ce2c50): an open dialog closed (vfunc_67), the field set, opened.</summary>
    public void Start(int fieldId)
    {
        if (IsOpen) Close();
        SetFieldId(fieldId);
        OpenRequested?.Invoke();
    }

    /// <summary>GameEventEventFieldPopupCli::vfunc_6 (@0x140ce2cd0): an open dialog closed.</summary>
    public void End()
    {
        if (IsOpen) Close();
    }

    /// <summary>UIDialog::FUN_141924630 (uidialog.cpp:438): vfunc_55 is false, the dialog is not closed (a close tween running
    /// still counts as open).</summary>
    public bool IsOpen => Host?.Entity != null && !IsClosed;
    /// <summary>The close tween runs (m_68 set, m_c0 1): the host drops the movie before it opens the dialog again.</summary>
    public bool Closing => CloseAsked && !IsClosed;

    /// <summary>OnLoadComplete (@0x140f3fc80): UIDialog's, NotifyGameStart registered (the host lays the dialog out at the game
    /// start), m_tick started, UpdateVisible.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        lastTick = NowMs();
        UpdateVisible();
    }

    /// <summary>vfunc_28 (@0x140f3fd90): "onEnterEventField" shows a yes / no box (type 1) of s_gameevent_enterfield_confirm
    /// with the field's name (string table 3); yes is <see cref="OnEnterConfirm"/>.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "onEnterEventField", StringComparison.OrdinalIgnoreCase)) return false;
        string text = ClientFormat.Format(Model?.Tables.Common(ConfirmTextId) ?? "", Model?.Tables.MapName(FieldId) ?? "");
        ShowBox(MessageBoxQueue.CreateWithCallback(text, 1, OnEnterConfirm));
        return true;
    }

    /// <summary>OnEnterConfirm (@0x140f40340): yes (0) sends EnterEventField with no body.</summary>
    bool OnEnterConfirm(int result, MessageBoxData box)
    {
        if (result == 0) Send?.Invoke(new Ms2.Net.Packets.EnterEventFieldRequest());
        return true;
    }

    /// <summary>
    /// vfunc_43 (@0x140f3ffb0), and OnNotifyGameStart (@0x140f403a0): a dialog that keeps its place stays; else, with the
    /// minimap there, a minimap not loaded yet marks the dialog for re-alignment (m_60), a loaded one places it at the top,
    /// centred 10 pixels right of the minimap clip's global x (not left of 0). No minimap: nothing.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        if (KeepsPlace(stageW, stageH)) return;
        if (Minimap() is not { } mm) return;
        if (!mm.Loaded) { MarkRealign(); return; }
        int x = 0;
        if (mm.X is { } gx)
        {
            int width = (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width")));
            x = (int)((gx - (double)(int)((float)width * 0.5f)) + 10.0);
        }
        SetPositionInt(x > 0 ? x : 0, 0);
    }

    /// <summary>vfunc_72 (@0x140f402a0), each frame while loaded: UpdateVisible every second.</summary>
    public void Update()
    {
        if (Host?.Entity == null) return;
        uint ms = NowMs();
        if (ms - lastTick < VisibleMs) return;
        lastTick = ms;
        UpdateVisible();
    }

    /// <summary>UpdateVisible (@0x140f403d0): without field data nothing; hidden in a tutorial field, in the event's field and
    /// where FUN_1403752c0 is false (map types 5, 7, 8, 9, 14, 17); vfunc_8 only when that differs from vfunc_9.</summary>
    void UpdateVisible()
    {
        if (CurrentField() is not { } f) return;
        bool show = !f.Tutorial && f.Id != FieldId && ShowsInMapType(f.MapType);
        if (show != EntityShown) Host.SetVisible(Host.Entity, show);
    }

    /// <summary>CFieldData::FUN_1403752c0 (fielddata.cpp:783-787): false for the map types 5, 7, 8, 9, 14 and 17.</summary>
    public static bool ShowsInMapType(int mapType) => mapType switch
    {
        5 or 7 or 8 or 9 or 14 or 17 => false,
        _ => true,
    };
}
