using System.Globalization;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWeddingHallListDialog (client/ms2/uiweddinghalllistdialog.cpp, 0x140fd8df0-0x140fdab30; "WeddingHallListDialog", UI id 0x4f96, movie
/// uiweddinghalllistdialog): the weddings of the hall tickets the manager keeps, in two lists, those not yet begun (m_openList) and those
/// under way (m_progressList). The ctor (@0x140fd8df0) turns the tween on. OnLoadComplete (@0x140fd8fa0) fills both
/// (UpdateHallLists @0x140fd9110); a removed ticket (WeddingManager::OnInvitationRemove) marks the dialog, vfunc_72 (@0x140fd8f50) refills
/// it at the next frame. Each row is the couple (s_wedding_hall_list_name), the hall name and the wedding number; the movie's onEnter
/// answers with the number as text (vfunc_28 @0x140fd8fd0) and the dialog asks to enter that wedding (WeddingManager::SendInvitation).
/// A ticket whose package or hall the table does not know is left out.
/// </summary>
public sealed class WeddingHallListDialogController : UiController
{
    public const int UiId = 0x4f96;
    const string EntityClass = "scaleform.ms2.controls.dialog.Wedding.WeddingHallListDialog";

    public override string Movie => "uiweddinghalllistdialog";
    public override int LoadLayer => CommonDepth.Scene;   // m_2c = 0xc (uiweddinghalllistdialog.cpp:48)
    protected override bool TweenEnabled => true;   // UIWeddingHallListDialog ctor: SetTweenEnabled(1) (uiweddinghalllistdialog.cpp:50)
    protected override string EntityMethod => "";
    public override AsObject FindEntity() => FindByClass(EntityClass);
    /// <summary>GetTypeName (@0x140fd8ec0).</summary>
    public override string TypeName => "WeddingHallListDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiweddinghalllistdialog.cpp:49)

    /// <summary>The manager (tickets, the enabled check, the error notices).</summary>
    public WeddingManagerState Manager = new();
    public WeddingHallTable Halls = new();
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>The hall's map name (CStringTable::FUN_141811980(3, field id)).</summary>
    public Func<int, string> HallName = _ => "";
    /// <summary>The send of WeddingManager::SendInvitation (send Wedding mode 0x1A with the wedding number).</summary>
    public Action<Ms2.Net.Wire.IOutPacket> Send = _ => { };
    /// <summary>The error notice of the manager (WeddingManager::ShowError).</summary>
    public Action<int> ShowError = _ => { };

    bool refresh;
    /// <summary>The wedding numbers of the open and the progress list, the last time they were filled.</summary>
    public IReadOnlyList<ulong> Open => open;
    public IReadOnlyList<ulong> Progress => progress;
    readonly List<ulong> open = new(), progress = new();

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        UpdateHallLists();
    }

    /// <summary>Streamer mode switched: the couples again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) UpdateHallLists();
    }

    /// <summary>FUN_140fd90f0 (@0x140fd90f0): the next frame refills the lists.</summary>
    public void MarkRefresh() => refresh = true;

    /// <summary>vfunc_72 (@0x140fd8f50): the per frame step, the refill a removed ticket asked for.</summary>
    public void Tick()
    {
        if (!refresh) return;
        refresh = false;
        UpdateHallLists();
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (!name.Equals("onEnter", StringComparison.OrdinalIgnoreCase)) return false;
        if (args is not { Length: > 0 }) return false;
        if (ulong.TryParse(Convert.ToString(args[0], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong sn))
            Enter(sn);
        return true;
    }

    /// <summary>WeddingManager::SendInvitation (@0x141b86750): the error 0x12 while the wedding is disabled, else send mode 0x1A with the number.</summary>
    public void Enter(ulong weddingSn)
    {
        if (!Manager.IsEnabled()) ShowError(0x12);
        else Send(WeddingAction.Enter(weddingSn));
    }

    /// <summary>UpdateHallLists (@0x140fd9110).</summary>
    public void UpdateHallLists()
    {
        open.Clear(); progress.Clear();
        if (Host?.Entity == null) return;
        var openList = Host.Child("m_openList");
        var progressList = Host.Child("m_progressList");
        if (openList == null || progressList == null) { Close(); return; }
        Clean(openList); Clean(progressList);
        long now = Now();
        string nameFmt = Model.Tables?.Common("s_wedding_hall_list_name") ?? "";
        foreach (var (sn, t) in Manager.CollectTickets(now))
        {
            if (!Halls.HasPackage(t.PackageId) || Halls.Find(t.PackageId, t.HallId) == null) continue;
            var row = Host.Obj(("name", ClientFormat.Format(nameFmt, ShownName(t.Groom), ShownName(t.Bride))),
                ("hall", HallName(Halls.FieldId(t.PackageId, t.HallId, WeddingHallTable.IsNight(t.Time)))),
                ("weddingSN", sn.ToString(CultureInfo.InvariantCulture)));
            bool isOpen = t.Time > now;
            Push(isOpen ? openList : progressList, row);
            (isOpen ? open : progress).Add(sn);
        }
        Validate(openList); Validate(progressList);
    }

    void Clean(object list)
    {
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
    }

    void Push(object list, object row)
    {
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", row);
    }

    void Validate(object list)
    {
        Host.Invoke(list, "invalidate");       // ASUIComponent::vfunc_24(true)
        Host.Invoke(list, "validateNow");
    }
}
