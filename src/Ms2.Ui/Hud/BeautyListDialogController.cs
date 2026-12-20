using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// The beauty list, UIBeautyListDialog (client/ms2/uibeautylistdialog.cpp, 0x140f004b0-0x140f01070; UI id 0x4efe, movie
/// uibeautylistdialog, type name "BeautyListDialog" @0x140f00550): three buttons that pick the kind of salon to go to, as the game
/// menu's beauty entry (17) and its key (400024) open it. onClickHair asks for kind 1, onClickColoring kind 5, onClickFace kind 3
/// (vfunc_28 @0x140f00730, :107-150). With no own character nothing happens (the dialog stays). From a map where the player may not
/// move on the spot (<see cref="CanMoveFromHere"/>, FUN_1418fe060) and that is no salon map (<see cref="IsSalonMap"/> @0x140f006b0)
/// the client first shows the box "s_beauty_goto_map_return_warn" (type 1, the kind appended), and only its answer 0 sends the request
/// (SendBeautyMode10 @0x140f00610: Beauty mode 10, i16 kind); in the other cases it sends it at once. Then the dialog closes
/// (vfunc_67).
/// STILL-OPEN: <see cref="CanMoveFromHere"/> is the host's: FUN_1418fe060 reads the account's session state (DAT_143ab2878, set by the
/// character list packet at scenestategame.cpp:2341) and the client country (DAT_143ab0248), which this client does not keep.
/// </summary>
public sealed class BeautyListDialogController : UiController
{
    public const int UiId = 0x4efe;
    /// <summary>The kinds of the three buttons (vfunc_28's nType).</summary>
    public const int KindHair = 1, KindColoring = 5, KindFace = 3;

    public override string Movie => "uibeautylistdialog";
    protected override bool TweenEnabled => true;   // UIBeautyListDialog ctor: SetTweenEnabled(1) (uibeautylistdialog.cpp:45)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "BeautyListDialog";

    /// <summary>Beauty mode 10 and the kind: SendBeautyMode10's and vfunc_28's own send (FUN_140710590).</summary>
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>WorldService::GetLocalPlayer() != null.</summary>
    public Func<bool> HasPlayer = () => false;
    /// <summary>WorldService::GetFieldId.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>FUN_1418fe060 (uicommon.cpp:666): the player may use the beauty map list from this map without the warning.</summary>
    public Func<bool> CanMoveFromHere = () => false;

    /// <summary>The kind a click callback asks for (vfunc_28's _stricmp chain), 0 for another name.</summary>
    public static int KindOf(string callback) => (callback ?? "").ToLowerInvariant() switch
    {
        "onclickhair" => KindHair,
        "onclickcoloring" => KindColoring,
        "onclickface" => KindFace,
        _ => 0,
    };

    /// <summary>IsSalonMap @0x140f006b0: the field is one of the three goto fields of the constants.</summary>
    public static bool IsSalonMap(GameTables t, int field) =>
        field == t.BeautyHairShopGotoFieldId || field == t.BeautyColorShopGotoFieldId || field == t.BeautyFaceShopGotoFieldId;

    /// <summary>FUN_1418fe060 (@0x1418fe060, uicommon.cpp:666) as far as it is recovered: with no channel (DAT_1439f4a7c == 0, a house or
    /// instance map) the player's own house field (CFieldData::FUN_140374410, own plot owner); with a channel, no account session state
    /// (FUN_140930b10 false). The GMS case (country 2 on map 0x1e8673) is not kept.</summary>
    public static bool CanMove(int channel, bool fieldIsHome, bool ownsPlot, int accountState) =>
        channel == 0 ? fieldIsHome && ownsPlot : accountState == 0;

    public override bool OnCallback(string name, object[] args)
    {
        int kind = KindOf(name);
        if (kind == 0) return false;
        if (!HasPlayer()) return false;                         // pPlayer == 0: return 0, the dialog stays
        bool salon = IsSalonMap(Model.Tables, FieldId());
        if (!CanMoveFromHere() && !salon)
        {
            var box = MessageBoxQueue.CreateWithCallback(Model.Tables.Common("s_beauty_goto_map_return_warn"), 1, SendBeautyMode10);
            box.Append(kind);
            ShowBox(box);
        }
        else Send(new BeautyListRequest((short)kind));
        Close();                                                // vfunc_67
        return true;
    }

    /// <summary>SendBeautyMode10 (@0x140f00610): the answer 0 sends the kind the box carries.</summary>
    bool SendBeautyMode10(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        Send(new BeautyListRequest((short)box.ArgInt(0, 0)));
        return true;
    }
}
