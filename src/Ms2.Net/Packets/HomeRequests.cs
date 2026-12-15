using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>UIPopUpMenu::SendRequestHome (uipartydialog.cpp:3385, @0x141a86a50), the menu's Invite to My Home: RequestHome u8 1 and the
/// character's name (WriteUnicodeString).</summary>
public sealed record HomeInviteRequest(string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestHome;
    public void Write(ByteWriter w) { w.WriteByte(1); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>UIPopUpMenu::SendRequestCube (uipartydialog.cpp:3424, @0x141a86bd0), the menu's furnishing rights grant: RequestCube
/// u8 0x39 and the name. The client narrows the name to the ANSI code page (FUN_14016a600) and WriteUnicodeStringA widens it
/// back (FUN_14016a730, packet.h:66) before the u16 length + UTF-16 write. The round trip keeps only the characters of the
/// client's code page (DAT_1439f4840, CP949 on KMS2: all Hangul and ASCII; any other character comes back as '?'); game
/// names hold only such characters, so the name is written as it is.</summary>
public sealed record FurnishingRightsRequest(string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x39); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>MyPC::SendHouseSetting (@0x141530720, mypc.cpp:4375-4384): RequestCube u8 0x18, u8 kind (0 public, 1 password, 2 private),
/// the value (the password, else empty; WriteUnicodeString) and u8 flag. Not sent without the local home's map info (GetUGCMapInfo).
/// GMS2 (SetHomeOpenType @0x140894cf0, sent at 0x140894e9e) writes RequestCube u8 0x18, u8 kind and the string with no flag byte.</summary>
public sealed record HouseSettingRequest(byte Kind, string Value, bool Flag) : IProfileOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte(0x18); w.WriteByte(Kind); w.WriteUnicodeString(Value ?? "");
        if (!profile.IsGms2) w.WriteByte((byte) (Flag ? 1 : 0));
    }
}

/// <summary>UIHomeOptionDialog::SendRequestCubeMode42 (@0x140fa9ad0, uihomeoptiondialog.cpp:254): RequestCube u8 0x2a, u8 row, bool on.</summary>
public sealed record HomeOptionRowSwitchRequest(byte Row, bool On) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x2a); w.WriteByte(Row); w.WriteByte((byte) (On ? 1 : 0)); }
}

/// <summary>UIHomeOptionDialog::SendRequestCubeMode43 (@0x140fa9b50, uihomeoptiondialog.cpp:265): RequestCube u8 0x2b, u8 row, u8 level.</summary>
public sealed record HomeOptionRowLevelRequest(byte Row, byte Level) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x2b); w.WriteByte(Row); w.WriteByte(Level); }
}

/// <summary>UIHomeOptionDialog::SendRequestCubeMode49 (@0x140fa9bd0, uihomeoptiondialog.cpp:276): RequestCube u8 0x31, nothing else (the home's visitors are sent out).</summary>
public sealed record HomeKickUsersRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x31); }
}

/// <summary>UIHomeInsideOptionDialog's send (FUN_140c280d0 @0x140c280d0, uihomeinsideoptiondialog.cpp:200-233): RequestCube u8 mode (0x33 background,
/// 0x34 light, 0x36 camera), u8 the combo's selected index.</summary>
public sealed record HomeInsideOptionRequest(byte Mode, byte Index) : IOutPacket {
    public const byte Background = 0x33, Light = 0x34, Camera = 0x36;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Index); }
}

/// <summary>CUgcSignCinematicComponent::vfunc_2 (cinematiccomponent.cpp:1034-1049): RequestCube u8 sub (5 from the plot's owner, 2 the
/// purchase from anyone else), i32 plot, i32 value (0 for 5; 0 to 2 at random for 2 from a player with no home).</summary>
public sealed record UgcSignRequest(byte Sub, int Plot, int Value) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(Sub); w.WriteInt(Plot); w.WriteInt(Value); }
}

/// <summary>UIHomeMenuDialog::SendRequestCube (@0x140c2b3e0, uihomemenudialog.cpp:759): RequestCube u8 0x1f, nothing else (the home is demolished).</summary>
public sealed record HomeDemolishRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x1f); }
}

/// <summary>MyPC::SendCraftModeOff (@0x141530200, mypc.cpp:4501): RequestSetCraftMode u8 0, u8 0.</summary>
public sealed record CraftModeOffRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestSetCraftMode;
    public void Write(ByteWriter w) { w.WriteByte(0); w.WriteByte(0); }
}

/// <summary>MyPC::FUN_14152feb0 (@0x14152feb0, mypc.cpp:4175-4187): RequestSetCraftMode u8 mode, then u8 1 and the
/// CubeItemInfo (FUN_1408b39c0) with a cube, else u8 0.</summary>
public sealed record CraftModeStartRequest(byte Mode, CubeItemInfo Item) : IOutPacket {
    public Outbound Op => Outbound.RequestSetCraftMode;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteByte((byte)(Item != null ? 1 : 0));
        Item?.Write(w);
    }
}

/// <summary>MyPC::SendRequestHome (@0x14152a240, mypc.cpp:3162-3169): RequestHome u8 3, i32 id (the model house of a first
/// home, -1 none).</summary>
public sealed record HomeWarpRequest(int Template) : IOutPacket {
    public Outbound Op => Outbound.RequestHome;
    public void Write(ByteWriter w) { w.WriteByte(3); w.WriteInt(Template); }
}

/// <summary>UIHomeSaveSlotDialog's design save (OnSaveNameEntered @0x140faa7d0, SendRequestCubeMode46 @0x140faadb0): RequestCube u8 0x2e, i32 slot, unicode name.</summary>
public sealed record HomeDesignSaveRequest(int Slot, string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x2e); w.WriteInt(Slot); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>OnLoadConfirmed's direct design load (@0x140faac30, taken when the plot is in design mode or a GM level 50 up meets an admin only group): RequestCube u8 0x2f, i32 slot.</summary>
public sealed record HomeDesignLoadDirectRequest(int Slot) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x2f); w.WriteInt(Slot); }
}

/// <summary>SendRequestCubeMode35 (@0x140ee8360, uiugccubebilldialog.cpp:264), the ask for a design's bill: RequestCube u8 0x23, i32 cube id (the slot).</summary>
public sealed record HomeDesignBillRequest(int Slot) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x23); w.WriteInt(Slot); }
}

/// <summary>The blueprint save (OnBlueprintSaveNameEntered @0x140faaeb0, SendRequestCubeMode64 @0x140fab420): RequestCube u8 0x40, i32 slot, unicode name.</summary>
public sealed record HomeBlueprintSaveRequest(int Slot, string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x40); w.WriteInt(Slot); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>SendRequestCubeMode65 (@0x140fab310): RequestCube u8 0x41, i32 slot.</summary>
public sealed record HomeBlueprintLoadRequest(int Slot) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x41); w.WriteInt(Slot); }
}

/// <summary>UIUGCCubeBillDialog::SendRequestCube (@0x140ee80a0, uiugccubebilldialog.cpp:243-249): the purchase of a cube, RequestCube u8 0x30, i32 cube id.</summary>
public sealed record CubeBuyRequest(int CubeId) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x30); w.WriteInt(CubeId); }
}

/// <summary>UIUGCCubeBillDialog::SendRequestCube (@0x140ee80a0, uiugccubebilldialog.cpp:250-255): the purchase of a blueprint, RequestCube u8 0x46, i64 the blueprint item's uid.</summary>
public sealed record BlueprintBuyRequest(long BlueprintUid) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x46); w.WriteLong(BlueprintUid); }
}

/// <summary>SendRequestCubeMode66 (@0x140ee86f0, uiugccubebilldialog.cpp:311-320): the ask for a blueprint's bill, RequestCube u8 0x42, i64 the blueprint's uid, bool true.</summary>
public sealed record BlueprintBillAskRequest(long BlueprintUid) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x42); w.WriteLong(BlueprintUid); w.WriteBool(true); }
}

/// <summary>UIHomeInfoEditDialog::OnConfirm (@0x140c26970, uihomeinfoeditdialog.cpp:181-218): the home's new name, RequestCube u8 0x15 and
/// the name (WriteUnicodeString), sent only when CBanTextChecker::CheckHomeName passes.</summary>
public sealed record HomeNameRequest(string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x15); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>UIHomeInfoEditDialog::OnConfirm (uihomeinfoeditdialog.cpp:207-212): the home's notice, RequestCube u8 0x1d and the text area's
/// text (WriteUnicodeString), sent after the name whatever the notice is.</summary>
public sealed record HomeMessageRequest(string Message) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x1d); w.WriteUnicodeString(Message ?? ""); }
}

/// <summary>UIMessageBox::SendRequestCube (@0x1419fc690, uimessagebox.cpp), button 0 of the "confirmCommend" box OnRecommend
/// (uicommon.cpp:332-348) opens, and CUserCommandCli::CommendHome (usercommandcli.cpp:1079): RequestCube u8 0x19, nothing else.</summary>
public sealed record HomeVoteRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x19); }
}

/// <summary>UIHomeInfoDialog::FUN_1412c7ff0 (@0x1412c7ff0, uihomeinfodialog.cpp), the budget box's callback: RequestCube u8 0x38, i64 meso,
/// i64 merat.</summary>
public sealed record HomeBudgetRequest(long Meso, long Merat) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x38); w.WriteLong(Meso); w.WriteLong(Merat); }
}

/// <summary>UIHomeInfoDialog::SendRequestCubeMode58 (@0x1412c79e0, uihomeinfodialog.cpp:671): the list's "OnRemoveUser", RequestCube u8 0x3a
/// and the name; the client's ANSI round trip (FUN_14016a600 then WriteUnicodeStringA) is the one <see cref="FurnishingRightsRequest"/>
/// describes, so the name is written as it is.</summary>
public sealed record HomeHelperRemoveRequest(string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x3a); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>StateHomeConvenient::Finish (@0x140ddd950, statehomeconvenient.cpp) for a bank call (kind 1 or 2): RequestHomeBank u8 kind.</summary>
public sealed record HomeBankRequest(byte Kind) : IOutPacket {
    public Outbound Op => Outbound.RequestHomeBank;
    public void Write(ByteWriter w) { w.WriteByte(Kind); }
}

/// <summary>CHomeDoctorCinematicComponent::vfunc_2 (@0x141080ff0, cinematiccomponent.cpp:1103-1135) after its price check:
/// RequestHomeDoctor, no body.</summary>
public sealed record HomeDoctorRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestHomeDoctor;
    public void Write(ByteWriter w) { }
}

/// <summary>UIRealEstateDialog::SendRequestCubeMode2 (@0x141ab38e0, uirealestatedialog.cpp:404-425) for a character that has a home:
/// RequestCube u8 2, i32 group, i32 index (always 0). Without a home the client opens the model house dialog instead, whose
/// OnHomeConcept (UIUGCModelHouseDialog::vfunc_28 @0x140faf4f0) sends the same with the plot and the picked concept.</summary>
public sealed record HomeContractRequest(int Group, int Index) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(2); w.WriteInt(Group); w.WriteInt(Index); }
}

/// <summary>MyPC::SendRequestHome (@0x14152a240, mypc.cpp:3163): RequestHome u8 3, i32 the concept. The model house dialog sends
/// it for a concept picked without a plot.</summary>
public sealed record HomeConceptRequest(int Concept) : IOutPacket {
    public Outbound Op => Outbound.RequestHome;
    public void Write(ByteWriter w) { w.WriteByte(3); w.WriteInt(Concept); }
}

/// <summary>UIRealEstateDialog::OnMessage (@0x141ab39f0, uirealestatedialog.cpp:479) for the "onExtension" box after its money checks:
/// RequestCube u8 9, no body.</summary>
public sealed record HomeExtendRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(9); }
}

/// <summary>UIRealEstateSell::SendRequestCube (@0x141ab6ad0, uirealestatesell.cpp:242-262) once the typed name equals the
/// character's: RequestCube u8 6, no body (the name only gates the send).</summary>
public sealed record HomeForfeitRequest() : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(6); }
}

/// <summary>UIHomeResizeDialog's box callbacks on answer 0 (uihomeresizedialog.cpp:220-262): SendRequestCubeMode37 (@0x140c2ce70)
/// u8 0x25 area up, SendRequestCubeMode38 (@0x140c2cd90) u8 0x26 area down, SendRequestCubeMode44 (@0x140c2cee0) u8 0x2c height up,
/// SendRequestCubeMode45 (@0x140c2ce00) u8 0x2d height down; RequestCube with no body.</summary>
public sealed record HomeResizeRequest(byte Mode) : IOutPacket {
    public const byte AreaUp = 0x25, AreaDown = 0x26, HeightUp = 0x2c, HeightDown = 0x2d;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(Mode); }
}

/// <summary>RequestCube 0x29 with the grade (u8): the mastery dialog's housing tab claims a housing grade's reward items
/// (UIMasteryDialog vfunc_28 onReceiveItem, main tab 2 with the housing sub-tab, uimasterydialog.cpp).</summary>
public sealed record HousingGradeRewardRequest(byte Grade) : IOutPacket {
    public const byte Mode = 0x29;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Grade); }
}

/// <summary>UIUGCHousingPointDialog::OnRewardItem (@0x140faefe0, uiugchousingpointdialog.cpp:355-363), the "OnRewardItem" call
/// while today's reward is not yet taken (FUN_1409301c0 false): RequestCube u8 0x28, no body (the check-in that pays the day's
/// housing point reward).</summary>
public sealed record HousingRewardRequest() : IOutPacket {
    public const byte Mode = 0x28;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(Mode); }
}

/// <summary>UIHomePasswordDialog::SendRequestCube (@0x1412c96d0, uihomepassworddialog.cpp:199-213): RequestCube u8 0x18, u8 mode
/// (1 set from OnConfirm, 0 clear from the "onStop" box) and the password (WriteUnicodeString). Unlike
/// <see cref="HouseSettingRequest"/> no flag byte follows: OnConfirm pops the movie's bool but the sender drops it.
/// Not sent without the local home's map info.</summary>
public sealed record HomePasswordRequest(byte Mode, string Password) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x18); w.WriteByte(Mode); w.WriteUnicodeString(Password ?? ""); }
}

/// <summary>UIHomePasswordDialog::vfunc_67 (@0x1412c8d30, uihomepassworddialog.cpp:71-78), the dialog's close: FunctionCube u8 7 and
/// the cube id the server named (SetPassword, WriteUnicodeStringA). GMS2 (@0x140a08f80) writes mode 6 (`mov byte [rax],6` at
/// 0x140a08fc8) before the same string.</summary>
public sealed record HomePasswordCloseRequest(string CubeId) : IProfileOutPacket {
    public Outbound Op => Outbound.FunctionCube;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte((byte) (profile.IsGms2 ? 6 : 7)); w.WriteUnicodeString(CubeId ?? ""); }
}

/// <summary>UIHomeSummonDialog::Summon (@0x141299be0, unit_141299650_uihomesummondialog.cpp:121-143) for a name of 2+ characters:
/// RequestCube u8 0x1e, the cube id the server named (SetName, widened by FUN_14016a730) and the typed name.</summary>
public sealed record HomeSummonRequest(string CubeId, string Name) : IOutPacket {
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(0x1e); w.WriteUnicodeString(CubeId ?? ""); w.WriteUnicodeString(Name ?? ""); }
}

/// <summary>CNetworkService::SendRetrieveFurnishingItem (@0x141538600, networkservice.cpp:491-499): FurnishingStorage u8 4, i64 the
/// stored item's uid, i16 the bag slot the client picked for it (FUN_140a612b0 over the item's tab, the whole count), i32 the
/// count. Not sent past the item's retrieve time (FUN_140528a90 must be in the future) or without a free slot (notice 0x44
/// with the tab's name and s_warningBag instead).</summary>
public sealed record FurnishingRetrieveRequest(long Uid, short Slot, int Count) : IOutPacket {
    public Outbound Op => Outbound.FurnishingStorage;
    public void Write(ByteWriter w) { w.WriteByte(4); w.WriteLong(Uid); w.WriteShort(Slot); w.WriteInt(Count); }
}

/// <summary>UIUGCCubePaletteDialog::FUN_140eec330 (@0x140eec330, uiugccubepalettedialog.cpp:1287-1298), the OK of the destroy box
/// OnDestroyCubeItem opens for the selected cube (box 0x11, text 0xdf with the count): FurnishingStorage u8 6, i64 the cube's
/// instance id (the stored stack's uid).</summary>
public sealed record FurnishingDestroyRequest(long Uid) : IOutPacket {
    public Outbound Op => Outbound.FurnishingStorage;
    public void Write(ByteWriter w) { w.WriteByte(6); w.WriteLong(Uid); }
}

/// <summary>UIPopUpMenu::RequestHomeActionMode1/3/2 (uipartydialog.cpp:3446-3479, @0x141a86d20/@0x141a86db0/@0x141a86e40), the own
/// home's visitor actions: HomeAction u8 mode (1, 3 or 2) and the target's name.</summary>
public sealed record HomeActionVisitorRequest(byte Mode, string Name) : IOutPacket
{
    public const byte Smite = 1, Kick = 2, Revive = 3;
    public Outbound Op => Outbound.HomeAction;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteUnicodeString(Name ?? ""); }
}
