using System;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>The outcome of a build validator check: passed, refused with the client's error code, or not decidable here
/// because a rule reads state ours does not keep (<see cref="CubeBuildResult.OpenReason"/>).</summary>
public enum CubeBuildOutcome : byte { Pass, Fail, Open }

/// <summary>
/// One validator answer. <see cref="Code"/> is the error code of the first rule that refused (the value the client leaves in
/// its nErr). A rule that could not be decided does not stop the walk: the later rules still run, so a later refusal is a
/// refusal whatever the open rule would have said (both stop the client with 0); its code is then
/// <see cref="CodeCertain"/> false, as the open rule may have refused first with its own code.
/// </summary>
public readonly struct CubeBuildResult
{
    public readonly CubeBuildOutcome Outcome;
    public readonly int Code;
    public readonly bool CodeCertain;
    /// <summary>The first rule that could not be decided (a const string), null when none.</summary>
    public readonly string OpenReason;

    CubeBuildResult(CubeBuildOutcome o, int code, bool certain, string open)
    {
        Outcome = o;
        Code = code;
        CodeCertain = certain;
        OpenReason = open;
    }

    public static readonly CubeBuildResult Passed = new(CubeBuildOutcome.Pass, 0, true, null);
    public static CubeBuildResult Failed(int code, string openBefore) => new(CubeBuildOutcome.Fail, code, openBefore == null, openBefore);
    public static CubeBuildResult Undecided(string reason) => new(CubeBuildOutcome.Open, 0, false, reason);

    public bool Passes => Outcome == CubeBuildOutcome.Pass;
    public bool Fails => Outcome == CubeBuildOutcome.Fail;
    public override string ToString() => Outcome switch
    {
        CubeBuildOutcome.Pass => "Pass",
        CubeBuildOutcome.Fail => CodeCertain ? $"Fail(0x{Code:x})" : $"Fail(0x{Code:x}, after open: {OpenReason})",
        _ => $"Open({OpenReason})",
    };
}

/// <summary>
/// What CUGCBuildValidatorCli reads from the world, the local pc and its craft. One instance is kept and refilled by the
/// craft, so a check allocates nothing.
/// </summary>
public sealed class CubeBuildContext
{
    /// <summary>WorldService::GetLocalPlayer() != null (vfunc_1 @0x1408816d0, code 0x33).</summary>
    public bool HasLocalPc;
    /// <summary>PC::GetAccountId of the local pc (DAT_143ab2820).</summary>
    public long AccountId;
    /// <summary>MyPC::GetActiveCubeCraft() != null.</summary>
    public bool HasCraft;
    /// <summary>The craft's mode (Unk_PCCubeCraft::GetMode).</summary>
    public int CraftMode;
    /// <summary>The field's cube service (m_pCubeService, CubeMapInformationService).</summary>
    public CubeCellMap Cubes;
    /// <summary>FUN_14053f870: the item's data, null without one.</summary>
    public Func<int, ItemData> ItemDataOf;
    /// <summary>GetObjectData(objCode) (@0x140704ec0): null for 0 or without data.</summary>
    public Func<int, ObjectData> ObjectDataOf;
    /// <summary>WorldService::GetFieldData() != null.</summary>
    public bool HasField;
    /// <summary>CFieldData::m_nIndoorMask (<see cref="FieldData.IndoorMask"/>).</summary>
    public int IndoorMask = 1;
    /// <summary>CFieldData::FUN_140374410(GetFieldId()): the field's map type is 3 (a home).</summary>
    public bool FieldIsHome;
    /// <summary>FUN_14092f660 (DAT_1439f4a7c == 0): the server announced no channel (<see cref="ChannelChangeState.NoServerChannel"/>).</summary>
    public bool NoServerChannel;
    /// <summary>FUN_1408a07b0(GetFieldId(), DAT_1439f4a7c, DAT_143ab2820): the field is in a massive construction event for the
    /// account (<see cref="ConstructionEvents.IsMassiveConstruction"/>).</summary>
    public bool Massive;
    /// <summary>MyPC::FUN_1415302e0 (<see cref="CubeLock"/>); null leaves the lock rule open.</summary>
    public CubeLock Locks;
    /// <summary>The pc's construction unlock (m_b15d4); null leaves the lock rule open.</summary>
    public bool? ConstructionUnlocked;
    /// <summary>The account session's housing values (IsHousingOwner @0x140930c90, FUN_140930d20 @0x140930d20).</summary>
    public HousingState Housing;
    /// <summary>CItemDataTable::GetHousing and the price table (CPriceTable); null leaves the rules that read them open.</summary>
    public HousingTable Table;
    /// <summary>GetUGCMap's groups (<see cref="UgcMapTable"/>); null leaves the admin-only rules open.</summary>
    public UgcMapTable UgcMaps;
    /// <summary>WorldService::GetFieldId().</summary>
    public int FieldId;
    /// <summary>CMIS f1b8 and f1b4, LoadUgcMap's house nE and nD (scenestategame.cpp:2249-2250, :2295-2296; the Maple2
    /// server writes the outdoor plot's map id as nD and its number as nE); 0 without the house info.</summary>
    public int HomeUgcMap, HomeUgcGroup;
    /// <summary>CMIS f1b0, LoadUgcMap's map id (<see cref="Ms2.Net.CubeMapInfo.MapId"/>): the block the plot owners are found by.</summary>
    public int CubeMapId;
    /// <summary>The furnishing storage and the cube stock (DAT_143ab2e20, DAT_143ab2e50); null leaves the stock rule open.</summary>
    public Hud.FurnishingStock Stock;
    /// <summary>The stock rule's answer, kept while the stock and the cube map stay the same.</summary>
    public readonly FurnishingRoom Furnishings = new();
    /// <summary>CMIS FUN_1410d27c0's answers, kept while the cube map stays the same.</summary>
    public readonly CubePlaceLimits Limits = new();

    /// <summary>
    /// CubeMapInformationService::FUN_1410d55d0 (@0x1410d55d0, cubemapinformationservice_3.cpp:1176-1184) with the field
    /// and a cube group: indoors (f208-&gt;IsIndoor) the house's own pair, FUN_1408a06a0(f1b8, f1b4), else
    /// FUN_1408a06a0(field, group); null without the table.
    /// </summary>
    public bool? IsAdminOnlyGroup(int group) =>
        UgcMaps == null ? null : IsIndoor ? UgcMaps.IsAdminOnly(HomeUgcMap, HomeUgcGroup) : UgcMaps.IsAdminOnly(FieldId, group);

    /// <summary>CFieldData::IsIndoor (@0x140375130, fielddata.cpp:757): mask 2 or 4.</summary>
    public bool IsIndoor => IndoorMask is 2 or 4;
}

/// <summary>
/// CUGCBuildValidator / CUGCBuildValidatorCli (commonfiles/ugcbuildvalidator.cpp): the client's build checks, as the craft's
/// guide pick reaches them. Unk_PCCubeCraft::FUN_1410ae380 (@0x1410ae380, cubecraft_2.cpp:1336-1404) is the only caller in
/// the client: the result picks the guide's look (<see cref="Check"/>), and the error code is thrown away there. Craft mode 2
/// sets 1 before any rule, so only <see cref="Build"/> (vfunc_36, mode 1) and <see cref="Replace"/> (vfunc_38, mode 2) run,
/// always with a craft mode other than 2; vfunc_37 (mode 3) and vfunc_39 sit in the mode-2 attach branch after that return
/// and are never reached, nor are vfunc_40/41/42 (no caller), so their rules (codes 0x10-0x18, 0x1a, 0x1c's move, 0x28, 0x29,
/// 0x3e, ...) are not ported.
/// <para>Rules that read state ours does not keep answer Open; the walk goes on so that a later refusal still refuses.</para>
/// </summary>
public static class CubeBuildValidator
{
    // the open reasons (const: a check allocates nothing)
    public const string OpenLock = "lock: construction unlock or the lock tables unknown";
    public const string OpenStock = "stock: no furnishing inventory";
    public const string OpenHousingTable = "housing table not loaded";
    public const string OpenAdminOnly = "CMIS FUN_1410d55d0: the UGC map table is not loaded";
    public const string OpenHeight = "height: the UGC map table (outdoor group height limit) is not loaded";
    public const string OpenQuota = "quota: CMIS FUN_1410d27c0: the UGC map table is not loaded";

    /// <summary>
    /// FUN_1410ae380 for craft modes 0 and 2 (the look of the guide, m_nCheck): mode 2 is always 1; no item data keeps the
    /// value (null); no cube at the cell runs <see cref="Build"/>; a cube of another item, or of the same item that is not the
    /// same CubeItemInfo (IsSameItem), runs <see cref="Replace"/>; the same item gives 0. Any other mode is 0. An open result
    /// is null too: an unported path does nothing, so m_nCheck keeps its value.
    /// </summary>
    public static int? Check(CubeBuildContext c, (int X, int Y, int Z) cell, CubeItemInfo item)
    {
        if (!c.HasLocalPc) return null;
        if (c.CraftMode == 2) return 1;
        if (c.CraftMode != 0) return 0;
        int itemId = item?.ItemId ?? 0;
        if (c.ItemDataOf?.Invoke(itemId) == null) return null;
        CubeBuildResult r;
        int key = CubeCell.Key(cell.X, cell.Y, cell.Z);
        if (!c.Cubes.TryCubeItemAtKey(key, out var at))
            r = Build(c, cell, item);
        else if (at.ItemId != itemId || !at.IsSameItem(item))
            r = Replace(c, cell, item);
        else
            return 0;
        return r.Outcome switch
        {
            CubeBuildOutcome.Pass => 1,
            CubeBuildOutcome.Fail => 0,
            _ => null,
        };
    }

    /// <summary>
    /// vfunc_36 (@0x140880a00, ugcbuildvalidator.cpp:250-279), mode 1: build on an empty cell. In order: the base checks
    /// (vfunc_1); a cube at the cell (2); no cube under it to stand on (vfunc_34, 7); then vfunc_27 (always 1), 10, 32, 3, 6,
    /// 4, 5, 8, 7, 29, 9, 25 and 2.
    /// </summary>
    public static CubeBuildResult Build(CubeBuildContext c, (int X, int Y, int Z) cell, CubeItemInfo item)
    {
        if (Base(c, item, out var data) is int baseCode) return CubeBuildResult.Failed(baseCode, null);
        if (c.Cubes.TryCubeAtCell(cell, out _)) return CubeBuildResult.Failed(2, null);
        if (!Support(c, cell, out var support)) return CubeBuildResult.Failed(7, null);
        string open = null;
        int code;
        if ((code = Step(Owner(c, support.Group, support.Floor), 8, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Texture(data, item), 0x62, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Stock(c, item.ItemId), 0x5b, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(FunctionCubeArea(c, data, support.Group), 0x5f, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Space(c, data), 6, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        // vfunc_5 (@0x140881bb0, code 5) tests only for craft mode 2, which never gets here
        if ((code = Step(c.Cubes.IsCellInBounds(cell.X, cell.Y) ? Tri.Pass : Tri.Fail, 0x2c, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Height(c, cell, support), 0x2b, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(StackAttach(c, cell, data), 0x3d, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Quotas(c, item, data, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Indoor(c, cell, support.Group, data, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Lock(c, item.ItemId), 4, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        return open == null ? CubeBuildResult.Passed : CubeBuildResult.Undecided(open);
    }

    /// <summary>
    /// vfunc_38 (@0x140880e30, ugcbuildvalidator.cpp:312-339), mode 2: replace the cube at the cell. In order: the base
    /// checks (vfunc_1); no cube at the cell (0x1c); then vfunc_8, 27, 32, 3, 6, 4; vfunc_35 (attachable in craft mode 2,
    /// never here, 0x1d); vfunc_11, 13, 31, 9, 25 and 2.
    /// </summary>
    public static CubeBuildResult Replace(CubeBuildContext c, (int X, int Y, int Z) cell, CubeItemInfo item)
    {
        if (Base(c, item, out var data) is int baseCode) return CubeBuildResult.Failed(baseCode, null);
        if (!c.Cubes.TryCubeAtCell(cell, out var cube)) return CubeBuildResult.Failed(0x1c, null);
        string open = null;
        int code;
        if ((code = Step(c.Cubes.IsCellInBounds(cell.X, cell.Y) ? Tri.Pass : Tri.Fail, 0x2c, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Texture(data, item), 0x62, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Stock(c, item.ItemId), 0x5b, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        int areaGroup = Support(c, cell, out var found) ? found.Group : cube.Group;
        if ((code = Step(FunctionCubeArea(c, data, areaGroup), 0x5f, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Space(c, data), 6, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Owner(c, cube.Group, cube.Floor), 8, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Changeable(c, cell, cube, data)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(StackAttach(c, cell, data), 0x3f, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Quotas(c, item, data, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Indoor(c, cell, areaGroup, data, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        if ((code = Step(Lock(c, item.ItemId), 4, ref open)) != 0) return CubeBuildResult.Failed(code, open);
        return open == null ? CubeBuildResult.Passed : CubeBuildResult.Undecided(open);
    }

    enum Tri : byte { Pass, Fail, Open }

    // a rule's answer: 0 to go on (an open one notes its reason once), else its code
    static int Step((Tri T, string Why) r, int code, ref string open)
    {
        if (r.T == Tri.Fail) return code;
        if (r.T == Tri.Open) open ??= r.Why;
        return 0;
    }

    static int Step(Tri t, int code, ref string open) => t == Tri.Fail ? code : 0;

    /// <summary>CUGCBuildValidator::vfunc_1 (@0x140880790, :176-191) then CUGCBuildValidatorCli::vfunc_1 (@0x1408816d0,
    /// :457-468): no item 0x2a, no item data 3, no local pc 0x33. The modes here (1, 2) never skip the item tests.</summary>
    static int? Base(CubeBuildContext c, CubeItemInfo item, out ItemData data)
    {
        data = null;
        if (item == null) return 0x2a;
        data = c.ItemDataOf?.Invoke(item.ItemId);
        if (data == null) return 3;
        if (!c.HasLocalPc) return 0x33;
        return null;
    }

    /// <summary>vfunc_34 (@0x140884be0, :1222-1244) for a craft mode other than 2: FUN_1410b8790 of the cell (the cube a build
    /// stands on).</summary>
    static bool Support(CubeBuildContext c, (int X, int Y, int Z) cell, out CubeTraits t)
    {
        t = default;
        if (!c.HasLocalPc || !c.HasCraft) return false;
        return c.Cubes.TrySupportCube(cell, c.Massive, out t, out _);
    }

    /// <summary>
    /// vfunc_10 (@0x140882340, :685-718; the build's cube, vfunc_34) and vfunc_11 (@0x140882590, :721-746; the cube at the
    /// cell), code 8: a massive construction passes; the plot owner of the cube's (group, floor) (GetOwnerId) is the pc, or
    /// the house owner (IsHousingOwner), or, when the group is admin-only (CMIS FUN_1410d55d0), the second owner
    /// (FUN_140930d20, ResponseCubeSecondOwner 0x3c). DAT_143ae0fb4 (a debug pass) is never set.
    /// </summary>
    static (Tri, string) Owner(CubeBuildContext c, int group, int floor)
    {
        if (c.Massive) return (Tri.Pass, null);
        long owner = c.Cubes.OwnerIdOf(group, floor);
        if (owner == c.AccountId) return (Tri.Pass, null);
        var h = c.Housing;
        if (h != null && h.IsSecondOwner(owner))
        {
            bool? admin = c.IsAdminOnlyGroup(group);
            if (admin == true) return (Tri.Pass, null);
            if (admin == null) return h.IsHousingOwner(owner) ? (Tri.Pass, null) : (Tri.Open, OpenAdminOnly);
        }
        return h != null && h.IsHousingOwner(owner) ? (Tri.Pass, null) : (Tri.Fail, null);
    }

    /// <summary>CUGCBuildValidator::vfunc_32 (@0x140880800, :194-202), code 0x62: an item with a texture mesh needs an
    /// uploaded look (CubeItemInfo::FUN_1408b3860).</summary>
    static Tri Texture(ItemData data, CubeItemInfo item) =>
        !data.HasCubeTextureMesh || item.HasUploadedLook ? Tri.Pass : Tri.Fail;

    /// <summary>
    /// vfunc_3 (@0x1408817f0, :485-511), code 0x5b, for a craft mode other than 2: the item needs its housing row; a row with
    /// a price (hasPrice, the price table's ugcHousingBuy) passes; else the stored and stocked count (DAT_143ab2e20 /
    /// DAT_143ab2e50, the second one with the cubes that stand) must exceed the placed count (CountCubesByItemId).
    /// </summary>
    static (Tri, string) Stock(CubeBuildContext c, int itemId)
    {
        if (c.Table == null) return (Tri.Open, OpenHousingTable);
        var row = c.Table.Get(itemId);
        if (row == null) return (Tri.Fail, null);
        if (row.HasPrice) return (Tri.Pass, null);
        if (c.Stock == null) return (Tri.Open, OpenStock);
        return c.Furnishings.Has(c.Stock, c.Cubes, itemId) ? (Tri.Pass, null) : (Tri.Fail, null);
    }

    /// <summary>
    /// vfunc_6 (@0x140881ca0, :535-559), code 0x5f: in an admin-only group (CMIS FUN_1410d55d0) or a massive construction,
    /// an item whose install object is an npc (FUN_1408b5620), the trigger tool ui (5820), the fitting doll (54c0), the bank
    /// (5570), breeding (5e10) or farming (5ec0) refuses. Without such an item it passes; with one, a massive construction
    /// refuses and else the group's flag decides. The group is the build's cube's (vfunc_34: outside craft mode 2 the cube
    /// FUN_1410b8790 finds from the cell down, for a replace the cell's own cube), else the cell's (vfunc_33), else 0
    /// (:566-575).
    /// </summary>
    static (Tri, string) FunctionCubeArea(CubeBuildContext c, ItemData data, int group)
    {
        var fc = FunctionCubeOf(c, data);
        bool hit = IsNpc(data, fc)
            || (fc != null && (fc.UiFunction == 1 || (fc.ControlType == 3 && fc.UiFunction == 2) || fc.UiFunction == 4
                || fc.ControlType == 7 || fc.ControlType == 8));
        if (!hit) return (Tri.Pass, null);
        if (c.Massive) return (Tri.Fail, null);
        return c.IsAdminOnlyGroup(group) switch { true => (Tri.Fail, null), false => (Tri.Pass, null), _ => (Tri.Open, OpenAdminOnly) };
    }

    /// <summary>vfunc_4 (@0x140881a40, :515-530), code 6: (craft mode not 2) no server channel outside a home refuses; no field
    /// data refuses; the field's indoor mask must lie inside the item's install space.</summary>
    static Tri Space(CubeBuildContext c, ItemData data)
    {
        if (!c.HasLocalPc || !c.HasCraft) return Tri.Fail;
        if (c.CraftMode != 2 && c.NoServerChannel && !c.FieldIsHome) return Tri.Fail;
        if (!c.HasField || c.IndoorMask != (c.IndoorMask & data.InstallSpace)) return Tri.Fail;
        return Tri.Pass;
    }

    /// <summary>vfunc_7 (@0x140881e40, :562-570), code 0x2b: CMIS FUN_1410d2590, the cell within the build height of the build's
    /// cube's (group, floor).</summary>
    static (Tri, string) Height(CubeBuildContext c, (int X, int Y, int Z) cell, CubeTraits support) =>
        c.Cubes.HeightOk(cell, support.Group, support.Floor, c.IsIndoor, c.CraftMode, c.Massive, c.UgcMaps, c.FieldId) switch
        {
            true => (Tri.Pass, null),
            false => (Tri.Fail, null),
            null => (Tri.Open, OpenHeight),
        };

    /// <summary>vfunc_29 (@0x140884920, :1164-1177, code 0x3d) and vfunc_31 (@0x140884aa0, :1196-1209, code 0x3f): an item
    /// that cannot stack on an attach refuses when the cube above the cell is attachable (field60).</summary>
    static Tri StackAttach(CubeBuildContext c, (int X, int Y, int Z) cell, ItemData data)
    {
        if (data.InstallCannotStackAttach == 0) return Tri.Pass;
        if (!c.Cubes.TryCubeAtCell((cell.X, cell.Y, cell.Z + 1), out var above)) return Tri.Pass;
        return above.Attachable != 0 ? Tri.Fail : Tri.Pass;
    }

    /// <summary>
    /// vfunc_13 (@0x140882a00, :764-839), replace only: the item's kind (FUN_1408a0190 of its subtype) must be the cube's
    /// (0x1d); an unchangeable cube or item refuses (0x3a); a wall cube with cubes attached needs a wall item that every
    /// attached cube can attach to (0x1e); a player's attachable cube is not replaced (0x1d); the cube above must stack on the
    /// item (0x1f; <see cref="ItemData.InstallStackableIn"/>). The craft mode 2 test between (placeable / FUN_1408b4e90) never runs here.
    /// </summary>
    static int Changeable(CubeBuildContext c, (int X, int Y, int Z) cell, CubeTraits cube, ItemData data)
    {
        int kind = FunctionCubes.ObjCodeOf(data.Subtype);
        if (kind != cube.Kind) return 0x1d;
        if (cube.Unchangeable != 0 || data.InstallUnchangeable != 0) return 0x3a;
        if (!c.HasLocalPc || !c.HasCraft) return 0x1d;
        int key = CubeCell.Key(cell.X, cell.Y, cell.Z);
        if (cube.Wall != 0 && c.Cubes.HasAttached(key))
        {
            if (data.InstallWall == 0) return 0x1e;
            foreach (var side in c.Cubes.AttachedTo(key))
                if (c.Cubes.TryTraits(side.Value, out var other) && (other.Attachable & kind) == 0) return 0x1e;
        }
        if (cube.Placed && c.Cubes.TryCubeItemAtKey(key, out var at)
            && c.ItemDataOf?.Invoke(at.ItemId) is { InstallAttachable: not 0 })
            return 0x1d;
        if (c.Cubes.TryCubeAtCell((cell.X, cell.Y, cell.Z + 1), out var above) && (data.InstallStackableIn(c.IndoorMask) & above.Kind) == 0)
            return 0x1f;
        return 0;
    }

    /// <summary>
    /// vfunc_9 (@0x140881f60, :599-680): the install quotas first (CMIS FUN_1410d27c0, <see cref="CubePlaceLimits"/>: the own
    /// plot is at its limit of buildings 0x2d, trigger tools 0x4b or install npcs 99); then in plot mode 1 an npc item (0x5d) or a nurturing cube
    /// (0x65) refuses; in plot mode 3 a doNotInstallBlueprint item or one the price table does not sell (0x5c), one with a
    /// trophy (0x6c), one without a price row (0x6b), or an uploaded look made by another account (look +0x34, 0x6f) refuses.
    /// </summary>
    static int Quotas(CubeBuildContext c, CubeItemInfo item, ItemData data, ref string open)
    {
        if (!c.HasLocalPc) return 0x2d;
        var fc = FunctionCubeOf(c, data);
        if (data.Type == 6 && data.Subtype == 4 && !HasRoom(c, CubePlaceLimits.Building, ref open)) return 0x2d;
        if (fc != null && fc.UiFunction == 1 && !HasRoom(c, CubePlaceLimits.TriggerTool, ref open)) return 0x4b;
        if (fc != null && fc.ControlType == 0xb && !HasRoom(c, CubePlaceLimits.InstallNpc, ref open)) return 99;
        int plot = c.Cubes.PlotMode;
        if (plot == 1)
        {
            if (IsNpc(data, fc)) return 0x5d;
            if (fc != null && fc.ControlType == 0xd) return 0x65;
        }
        if (plot == 3)
        {
            if (c.Table == null) { open ??= OpenHousingTable; return 0; }
            uint id = (uint)item.ItemId;
            var row = c.Table.Get(item.ItemId);
            if (row != null && row.DoNotInstallBlueprint) return 0x5c;
            if (!c.Table.IsHousingBuyable(id)) return 0x5c;
            if (row != null && row.TrophyId > 0) return 0x6c;
            if (!c.Table.HasPriceRow(id)) return 0x6b;
            if (item.HasUploadedLook && (long)item.Look.Value34 != c.AccountId) return 0x6f;
        }
        return 0;
    }

    /// <summary>CMIS FUN_1410d27c0 for the own account; without the UGC map table the rule is open and the walk goes on.</summary>
    static bool HasRoom(CubeBuildContext c, int mode, ref string open)
    {
        if (c.Limits.HasRoom(c, mode) is { } room) return room;
        open ??= OpenQuota;
        return true;
    }

    /// <summary>
    /// vfunc_25 (@0x1408841e0, :1067-1110), codes 0x40 / 0x41, for an item whose install object is an npc cube
    /// (FUN_1407075a0: control type 4 or 0xb): the field must be indoors and a home (0x40); a maid also needs
    /// room under the plot's maid limit (FUN_1410d27c0, 0x40), then a ground cube of the group right under the cell
    /// (FUN_1410d2da0, 0x41). The group (m_pCube's field50) is that of the cube vfunc_34
    /// finds from the cell down (a replace sets it in vfunc_13, :781).
    /// </summary>
    static int Indoor(CubeBuildContext c, (int X, int Y, int Z) cell, int group, ItemData data, ref string open)
    {
        var fc = FunctionCubeOf(c, data);
        if (!IsNpcCube(fc)) return 0;
        if (!c.HasField || !c.IsIndoor) return 0x40;
        if (!c.HasLocalPc || !c.HasCraft) return 0x40;
        if (IsNpc(data, fc))
        {
            if (!HasRoom(c, CubePlaceLimits.Maid, ref open)) return 0x40;
            if (!c.Cubes.GroupCellBelow(group, cell)) return 0x41;
        }
        if (!c.FieldIsHome) return 0x40;
        return 0;
    }

    /// <summary>vfunc_2 (@0x140881740, :471-482), code 4: for a craft mode other than 2 (FUN_1410a8ab0), a locked item
    /// (MyPC::FUN_1415302e0) refuses.</summary>
    static (Tri, string) Lock(CubeBuildContext c, int itemId)
    {
        if (!c.HasLocalPc || !c.HasCraft) return (Tri.Fail, null);
        if (c.CraftMode == 2) return (Tri.Pass, null);
        if (c.Locks == null || c.ConstructionUnlocked is not { } unlocked) return (Tri.Open, OpenLock);
        return c.Locks.IsLocked(itemId, hasItemData: true, unlocked) ? (Tri.Fail, null) : (Tri.Pass, null);
    }

    static ObjectData.FunctionCube FunctionCubeOf(CubeBuildContext c, ItemData data)
    {
        if (data.InstallObjCode == 0) return null;
        var fc = c.ObjectDataOf?.Invoke(data.InstallObjCode)?.Cube;
        return fc is { Enabled: true } ? fc : null;
    }

    /// <summary>FUN_1407075a0 (@0x1407075a0, objectdata.cpp:487-503): an enabled function cube of control type 4 or 0xb.</summary>
    static bool IsNpcCube(ObjectData.FunctionCube fc) => fc != null && (fc.ControlType == 4 || fc.ControlType == 0xb);

    /// <summary>FUN_1408b5620 / FUN_1408b56c0 (@0x1408b56c0, ugcmapoptions.cpp:609-618): a maid id and an npc cube.</summary>
    static bool IsNpc(ItemData data, ObjectData.FunctionCube fc) => data.MaidId > 0 && IsNpcCube(fc);

    /// <summary>FUN_1408b5620 (@0x1408b5620, ugcmapoptions.cpp:596-605) by item id: no id or no item data is false, else
    /// FUN_1408b56c0 (a maid id and an enabled npc function cube of the install object).</summary>
    public static bool IsMaidNpcItem(int itemId, Func<int, ItemData> itemDataOf, Func<int, ObjectData> objectDataOf)
    {
        if (itemId == 0 || itemDataOf?.Invoke(itemId) is not { } data) return false;
        if (data.MaidId <= 0 || data.InstallObjCode == 0) return false;
        var fc = objectDataOf?.Invoke(data.InstallObjCode)?.Cube;
        return fc is { Enabled: true } && IsNpcCube(fc);
    }
}
