using System;
using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>The guide asset Unk_PCCubeCraft::CreateGuide loads (cubecraft_2.cpp:430-442; the common resource strings,
/// commonresource.cpp:142-144).</summary>
public enum CubeGuideAsset : byte
{
    /// <summary>No guide (another owner, or a craft mode other than 0, 1 and 2).</summary>
    None,
    /// <summary>m_strCubeMarkEnable (+0x1e8, "cubeMarkEnable"): craft mode 0 or 2 with m_nCheck nonzero.</summary>
    Build,
    /// <summary>m_strCubeMarkDisable (+0x1f0, "cubeMarkDisable"): craft mode 0 or 2 with m_nCheck 0.</summary>
    Move,
    /// <summary>m_strCubeMarkEmpty (+0x1f8, "cubeMarkEmpty"): craft mode 1.</summary>
    Inventory,
}

/// <summary>
/// The local pc's cube mode and cube craft: PC::m_nCubeModeFFC, the craft object m_pCubeCraft (Unk_PCCubeCraft) and the
/// craft held back until the pc's model is in the scene (m_n1000, m_spCube1008, m_n1018).
/// <para>The mode is set by PC::vfunc_135 (@0x141659450, pc.cpp:3068), from SetCraftMode (CSceneStateGame::OnSetCraftMode
/// @0x141723410, scenestategame.cpp:7827) and from the pc's AddUser (scenestategame.cpp:11189-11192). A nonzero mode puts
/// the action key on its cube-mode actions (Unk_ActionKeyManager::GetActiveActionMap @0x140953770,
/// actionkeyobject.cpp:707-717). The housing service's step for the own pc (FUN_1410cc160, pc.cpp:3083-3089) is the host's
/// (<see cref="PlotBuildGuides"/>).</para>
/// The rest of the mode change is the host's: the stance (vfunc_59 5 or 1, pc.cpp:3072-3077) and the portrait refresh
/// (scenestategame.cpp:7846-7851) in game/net/LiveSession.Interact.cs, the build HUD (<see cref="ConstructHelpShown"/>) and the
/// palette switch FUN_140ef4330 (mypc.cpp:1364-1397) in game/ui/HudScene.ConstructHelp.cs and HudScene.CubePalette.cs. Another
/// pc's cube mode is kept by game/net/RemoteLayer.cs.
/// The weapons go to the sheath in the mode (FUN_141659000, pc.cpp:2494): the own body's and another pc's rig take the mode in SetState.
/// STILL-OPEN: the craft's start (<see cref="Start"/>) keeps its cell and its guide's yaw, not the effect items or the god mode info.
/// </summary>
public sealed class CubeCraftState
{
    /// <summary>Unk_PCCubeCraft (ctor @0x1410a8550, cubecraft_2.cpp:282): the craft mode and the cube item.</summary>
    public sealed class Craft
    {
        /// <summary>m_nMode (GetMode @0x1410a8a90); SetMode (@0x1410aa550, cubecraft_2.cpp:693) writes it.</summary>
        public int Mode { get; internal set; }
        /// <summary>m_bPending (GetPending @cubecraft_2.cpp:735): false in the ctor (:287), true once RequestCube asked the
        /// server for an item (:602), false again when SetCurrentItem answers (:710). The palette's Space does nothing
        /// while it is set (uiugccubepalettedialog.cpp:2227).</summary>
        public bool RequestPending { get; internal set; }
        /// <summary>m_spItem: the CubeItemInfo the craft was made with; SetCurrentItem (@0x1410aa5c0, :708) copies into it.</summary>
        public CubeItemInfo Item { get; internal set; }
        /// <summary>FUN_1410a8ab0 (cubecraft_2.cpp:332): mode 2, the craft of a lifted cube.</summary>
        public bool HoldsLift => Mode == 2;
        /// <summary>m_ptCell: the corner of the cell the craft points at (GetCellPosition).</summary>
        public Vector3 Cell { get; internal set; }
        /// <summary>m_fLift (ctor 0, cubecraft_2.cpp:291; 0 again at the start, :351): the height added to the cell in front,
        /// +-150 a step (AdjustLift @0x1410aa060, :590-596) through <see cref="CubeCraftState.LiftStep"/>.</summary>
        public float Lift { get; internal set; }
        /// <summary>m_spGuide is set: the guide cube CreateGuide (@0x1410a92c0, :421-464) loads. The host draws it from this
        /// state (<see cref="CubeGuidePose"/>).</summary>
        public bool HasGuide { get; internal set; }
        /// <summary>The z of the rotation FUN_1410aa6f0 (:921-927) gives the guide, in degrees: the owner's target yaw
        /// snapped by <see cref="GuideYawOf"/>, plus m_fYaw (always 0: only the ctor and ReleaseGuide write it, :296, :537).</summary>
        public float GuideYaw { get; internal set; }
        /// <summary>m_bVisible (true in the ctor, cubecraft_2.cpp:286): whether the guide is shown (CreateGuide hands it to
        /// the guide, :461).</summary>
        public bool GuideVisible { get; private set; } = true;
        /// <summary>m_nHud (1 in the ctor, cubecraft_2.cpp:290): 0 while the pc is in state 0x10, which hid the guides
        /// (Update, :1540-1551).</summary>
        public bool HudShown { get; internal set; } = true;
        /// <summary>m_bFirstMove (0 at the craft's start, 1 from its first cell change, cubecraft_2.cpp:347, :1589): the first
        /// move of a craft makes no sound.</summary>
        public bool Moved { get; internal set; }
        /// <summary>RebuildGuides' second guide (@0x1410a9cc0, cubecraft_2.cpp:523-531): in cube mode 2 (a lifted object
        /// carried) with craft mode 0 or 2, FUN_1410a9630 (:467-520) makes m_spGuide2 from the craft's item, for any owner
        /// (no local test): the item's install model at half scale on the owner's Extra_Point01 node. True when that branch
        /// runs with an item (FUN_1410a9630 returns without m_spItem, :471); the host builds the model.</summary>
        public bool CarriesItemModel { get; internal set; }
        /// <summary>m_nCheck (1 in the ctor, cubecraft_2.cpp:284): FUN_1410ae380's answer for the craft's cell (1 the item
        /// may go there, 0 not), which picks the guide's look (<see cref="GuideAsset"/>). A check that cannot be decided
        /// keeps the value (<see cref="CubeBuildValidator.Check"/>).</summary>
        public int Check { get; internal set; } = 1;
        /// <summary>The asset CreateGuide (@0x1410a92c0, :430-442) loads for the guide; <see cref="CubeGuideAsset.None"/>
        /// without a guide.</summary>
        public CubeGuideAsset GuideAsset { get; internal set; }
        /// <summary>How many times CreateGuide made this craft's guide (the host reloads the guide model when it
        /// changes).</summary>
        public int GuideBuilds { get; internal set; }
        public Craft(int mode, CubeItemInfo item) { Mode = mode; Item = item; }

        /// <summary>SetGuideVisible (@0x1410aa380, cubecraft_2.cpp:658-665): nothing in craft mode 1, else sets
        /// <see cref="GuideVisible"/>, which the drawn guide follows (m_spGuide-&gt;vfunc_6, <see cref="CubeGuidePose"/>).</summary>
        public void SetGuideVisible(bool visible)
        {
            if (Mode == 1) return;
            GuideVisible = visible;
        }

        /// <summary>How many times FUN_1410aa590 (@0x1410aa590, cubecraft_2.cpp:701-704) started m_tPulse, the guide's 200 ms scale
        /// pulse (<see cref="CubeGuide.Pulse"/>). The drawn guide starts it again on each change (<see cref="CubeGuidePose"/>); a new
        /// craft has none running (m_tPulse.Reset, :345).</summary>
        public int Pulses { get; private set; }

        /// <summary>FUN_1410aa590: m_tPulse.Start(200).</summary>
        public void StartPulse() => Pulses++;

        /// <summary>m_fScale (1 in the ctor, cubecraft_2.cpp:283): the own scale of the cube the craft points at, which it gets
        /// back when the craft moves on or ends (<see cref="MarkCube"/>).</summary>
        internal float CubeScale = 1f;
    }

    /// <summary>The craft's owner as it reads the local pc. Null while there is no pc to read.</summary>
    public ICubeCraftOwner Owner { get; set; }

    /// <summary>What the build validator FUN_1410ae380 builds (CUGCBuildValidatorCli) reads besides the craft: the field,
    /// the cube map, the tables and the housing state. The craft's mode, the pc, the lock and the construction unlock are
    /// filled from this state at each check. Null: the check is not decided and m_nCheck keeps its value.</summary>
    public CubeBuildContext BuildContext;

    /// <summary>m_nCubeModeFFC (GetCubeMode, pc.cpp:1842).</summary>
    public int CubeMode { get; private set; }
    /// <summary>IsInCubeMode (pc.cpp:1845).</summary>
    public bool InCubeMode => CubeMode != 0;
    /// <summary>MyPC::vfunc_104's first refusal (@0x1415219d0, mypc.cpp:1673): in cube mode (a lifted object carried, or
    /// building) no skill is picked, so the attack and quick slot keys cast nothing; the compact pick (:1682) comes after it
    /// and is held too. The next refusal is the instrument state 0x2f (:1675, <paramref name="curState"/> = GetCurStateId). The
    /// last, scene 0x620000d (:1677), is the character list, where this client has no skill keys at all.</summary>
    public bool HoldsSkillPick(int curState) => InCubeMode || curState == Skills.SkillUseCheck.StatePlayInstrument;
    /// <summary>MyPC::SendCraftModeOff's gate (@0x141530200, mypc.cpp:4501): GetActiveCubeCraft (@0x141530290: not dead, in cube mode, the craft set)
    /// and the craft is not the lift's mode 2 (FUN_1410aa1f0).</summary>
    public bool CanSendCraftModeOff(bool dead) => !dead && InCubeMode && Current is { HoldsLift: false };

    /// <summary>m_pCubeCraft (GetCubeCraft, pc.cpp:1867).</summary>
    public Craft Current { get; private set; }
    /// <summary><see cref="Current"/> was set, started or dropped (a new pc, a cube mode change, the model coming in): the
    /// host rebuilds the craft's carried model (<see cref="Craft.CarriesItemModel"/>; RebuildGuides releases the old one first,
    /// cubecraft_2.cpp:525).</summary>
    public Action CraftChanged;
    /// <summary>The craft waiting for the model (FUN_141661880 with 1, pc.cpp:2627): m_n1000 set, m_n1018 and
    /// m_spCube1008.</summary>
    public Craft Pending { get; private set; }
    /// <summary>The pc's model is in the scene (FUN_141b6efc0 on the pc's entity gives a root).</summary>
    public bool ModelLoaded { get; private set; }

    /// <summary>A new pc (PC ctor, pc.cpp:640: mode 0, no craft, nothing pending, no model yet; MyPC ctor, mypc.cpp:879:
    /// m_b15d4 0).</summary>
    public void NewPc()
    {
        CubeMode = 0;
        ConstructionUnlocked = false;
        Current = null;
        Pending = null;
        ModelLoaded = false;
        Guide = null;
        ConstructHelpShown = false;
        CraftChanged?.Invoke();
    }

    /// <summary>MyPC::vfunc_135's OpenDialog(0x4e85) / CloseDialog(0x4e85) (mypc.cpp:1385-1396), as a state: set to
    /// <see cref="InCubeMode"/> when it changed and the craft mode is not 2; the host opens or closes the build HUD
    /// (<see cref="Hud.ConstructHelpDialogController"/>) to match.</summary>
    public bool ConstructHelpShown { get; private set; }

    /// <summary>MyPC::vfunc_135 (@0x1415238d0, mypc.cpp:1364-1397) around PC::vfunc_135 (@0x141659450, pc.cpp:3068):
    /// PC's part does nothing on a dead pc, else sets the mode, then FUN_141659250 with the craft mode and the item. MyPC's
    /// part, when IsInCubeMode changed and the craft mode is not 2: entering sets <see cref="ConstructionUnlocked"/> from
    /// <see cref="ConstructionUnlockOnEnter"/>, leaving clears it.
    /// <para>Dialog 0x4e85 follows <see cref="ConstructHelpShown"/>. The system sound MyPC's part plays after the open or the close
    /// (PlaySystemSound, mypc.cpp:1390 / :1396) is returned: <see cref="ChangeModeSound"/> on entering, <see cref="EndModeSound"/>
    /// on leaving, null when the mode did not change or the craft mode is 2; the own pc's caller plays it (a remote pc's
    /// PC::vfunc_135 plays nothing). Entering raises <see cref="Entered"/> before the
    /// open: CUIService::FUN_141adc190 (uiservice.cpp:1521-1541) closes the open windows.</para></summary>
    public string Set(int cubeMode, int craftMode, CubeItemInfo item, bool dead)
    {
        bool wasIn = InCubeMode;
        if (!dead)
        {
            CubeMode = cubeMode;
            SetCraft(craftMode, item);
        }
        if (wasIn != InCubeMode && craftMode != 2)
        {
            ConstructionUnlocked = InCubeMode ? ConstructionUnlockOnEnter?.Invoke() : false;
            if (InCubeMode) Entered?.Invoke();
            ConstructHelpShown = InCubeMode;
            return InCubeMode ? ChangeModeSound : EndModeSound;
        }
        return null;
    }

    /// <summary>The own pc entered the cube mode with a craft mode other than 2 (mypc.cpp:1386): the HUD closes the message boxes
    /// and the windows of <see cref="Hud.DialogGates.CubeModeDialogs"/>.</summary>
    public Action Entered;

    /// <summary>DAT_143ae10a8 (mypc.cpp:871): the system sound of entering the cube mode.</summary>
    public const string ChangeModeSound = "ugc_changeMode";
    /// <summary>DAT_143ae14b8 (mypc.cpp:861): the system sound of leaving the cube mode.</summary>
    public const string EndModeSound = "ugc_EndMode";
    /// <summary>DAT_143acf6c0 (cubecraft_2.cpp:151): the system sound of the guide's step to another cell.</summary>
    public const string MoveSound = "ugc_moveblock";

    /// <summary>The value entering the cube mode gives <see cref="ConstructionUnlocked"/>; null (or no function) = unknown.
    /// See <see cref="ConstructionUnlock"/>.</summary>
    public Func<bool?> ConstructionUnlockOnEnter;

    /// <summary>
    /// MyPC::vfunc_135's test on entering the cube mode (mypc.cpp:1374-1384): m_b15d4 is 1 when the CubeMapInformationService
    /// is there and (a) its FUN_1410d55d0(field id, block) is true, or (b) FUN_1408a07b0(field id, current channel, own
    /// account) (<see cref="ConstructionEvents.IsMassiveConstruction"/>, ugcmapdata_1.cpp:158-161), or (c) the own account
    /// is on the ignored construction lock list (<see cref="ConstructionEvents.IsIgnoredConstructionLock"/>); else 0.
    /// <paramref name="adminOnlyMap"/> is (a) (<see cref="IsAdminOnlyOnEnter"/>), null while unknown: then only a true (b)
    /// or (c) gives an answer.
    /// </summary>
    public static bool? ConstructionUnlock(bool? adminOnlyMap, bool massiveConstruction, bool ignoredLock)
    {
        if (adminOnlyMap == true || massiveConstruction || ignoredLock) return true;
        return adminOnlyMap == false ? false : null;
    }

    /// <summary>
    /// CubeMapInformationService::FUN_1410d55d0 (@0x1410d55d0, cubemapinformationservice_3.cpp:1176-1184) with
    /// FUN_1408a18d0 (@0x1408a18d0, ugcmapdata_1.cpp:335-351): indoors returns <c>FUN_1408a06a0(f1b8, f1b4)</c>
    /// (<paramref name="homeUgcMap"/>, <paramref name="homeUgcGroup"/>); outdoors finds the nearest MS2SalePost group
    /// within <see cref="SalePosts.ConstructSearchRadius"/> of <paramref name="playerPos"/> (0 when none or no posts) and
    /// returns <c>FUN_1408a06a0(fieldId, group)</c>. Returns null only when the UGC map table or field data is unavailable.
    /// </summary>
    public static bool? IsAdminOnlyOnEnter(UgcMapTable table, bool? isIndoor, int fieldId, int homeUgcMap, int homeUgcGroup,
        SalePosts posts, Vector3? playerPos, float constructUgcDistance)
    {
        if (table == null || isIndoor is not { } indoor) return null;
        if (indoor) return table.IsAdminOnly(homeUgcMap, homeUgcGroup);
        int block = posts != null && playerPos is { } pos
            ? posts.NearestGroup(pos, SalePosts.ConstructSearchRadius(constructUgcDistance))
            : 0;
        return table.IsAdminOnly(fieldId, block);
    }

    /// <summary>
    /// PC::FUN_141659250 (@0x141659250, pc.cpp:3038): the old craft always goes. In cube mode a new craft is made at once
    /// when the model is loaded, else it waits for it (FUN_141661880). Leaving the cube mode does not drop a craft that is
    /// waiting (the else branch, pc.cpp:3056-3064), so PC::vfunc_12 still makes it.
    /// </summary>
    void SetCraft(int craftMode, CubeItemInfo item)
    {
        if (Current != null) UnmarkCube(Current, Current.Cell);   // FUN_1410a8af0(false), :400-407
        Current = null;
        if (InCubeMode)
        {
            if (!ModelLoaded) Pending = new Craft(craftMode, item);
            else Start(Current = new Craft(craftMode, item));
        }
        CraftChanged?.Invoke();
    }

    /// <summary>
    /// Unk_PCCubeCraft::FUN_1410a8af0(true) (@0x1410a8af0, cubecraft_2.cpp:340-392), as far as the cell and the guide go:
    /// for the local owner the lift goes to 0 and, outside cube mode 1, the cell is the one in front of the pc
    /// (GetCellInFrontOfActor with the lift and 1, then GetCellPosition); in cube mode 1 it is the construction guide's cell
    /// (FUN_1410b7ba0 with -200, :355-359, <see cref="GuideCell"/>), unset without a guide. RebuildGuides (:398) then makes the guide through
    /// CreateGuide (:421-464): only for the local owner and craft modes 0, 1 and 2, with the yaw FUN_1410aa6f0 gives it
    /// (:463). The second FUN_1410aa6f0 when a cube is in the cell (:375-381) gives the same yaw and marks the cube
    /// (<see cref="MarkCube"/>).
    /// STILL-OPEN: CreateGuide's m_spItem-&gt;Clear() in craft mode 1 (:439).
    /// </summary>
    void Start(Craft c)
    {
        var o = Owner;
        bool local = o != null && o.IsLocal;
        c.Moved = false;
        if (local)
        {
            c.Lift = 0f;
            if (CubeMode != 1) c.Cell = CubeCell.Position(CubeCell.InFrontOf(o.Point, o.RotZ, c.Lift, 1));
            else if (Guide != null) c.Cell = GuideCell(Guide);
        }
        RebuildGuides(c);
        MarkCube(c);   // :373-380
    }

    /// <summary>Unk_PCCubeCraft::RebuildGuides (@0x1410a9cc0, cubecraft_2.cpp:526-532), as far as it is state: the cell's
    /// check (FUN_1410ae380), the guide cube (CreateGuide) and the carried item model.</summary>
    void RebuildGuides(Craft c)
    {
        CheckCell(c);
        CreateGuide(c);
        c.CarriesItemModel = CubeMode == 2 && c.Mode is 0 or 2 && c.Item != null;
    }

    /// <summary>Unk_PCCubeCraft::CreateGuide (@0x1410a92c0, cubecraft_2.cpp:421-464): the old guide goes; only for the local
    /// owner, a guide in craft modes 0 and 2 with the build look (common resource cubeMarkEnable, +0x1e8) when m_nCheck is
    /// nonzero, else the move look (cubeMarkDisable, +0x1f0); in craft mode 1 the inventory look (cubeMarkEmpty, +0x1f8);
    /// no guide in another mode. The guide then takes the yaw FUN_1410aa6f0 gives it (:463), which also shows it again
    /// (SetGuideVisible(true) on both of its paths, :883-916), so a rebuilt guide is drawn even after a placement hid it, but
    /// not while the player hides the UI (<see cref="UiHidden"/>).
    /// STILL-OPEN: m_spItem-&gt;Clear() in craft mode 1 (:439).</summary>
    void CreateGuide(Craft c)
    {
        var o = Owner;
        bool local = o != null && o.IsLocal;
        c.GuideAsset = !local ? CubeGuideAsset.None : c.Mode switch
        {
            0 or 2 => c.Check != 0 ? CubeGuideAsset.Build : CubeGuideAsset.Move,
            1 => CubeGuideAsset.Inventory,
            _ => CubeGuideAsset.None,
        };
        c.HasGuide = c.GuideAsset != CubeGuideAsset.None;
        if (!c.HasGuide) return;
        c.GuideBuilds++;
        c.GuideYaw = GuideYawOf(o.TargetYaw);
        ShowGuideOnCell(c);         // FUN_1410aa6f0 (:463) shows it whether or not a cube is in the cell (:883-916)
    }

    /// <summary>UISwfEntityManager::FUN_1410af770: the player hid the UI with the hide-UI key (<see cref="MovieLayers.HudHidden"/>);
    /// null for never. The client's own hide of the guide at the key itself is for region CN only
    /// (<see cref="OnUiHideKey"/>).</summary>
    public Func<bool> UiHidden { get; set; }

    /// <summary>CFeatureManager::IsRegionCN: the Chinese client's files. There the hide-UI key takes the guides along
    /// (<see cref="OnUiHideKey"/>) and the cube the craft points at is drawn a little smaller (<see cref="MarkCube"/>).</summary>
    public Func<bool> RegionCn = static () => false;

    /// <summary>The field's cube scales (CCubeMotionManager's scale map); null (or no function) without a field.</summary>
    public Func<CubeScales> Scales;

    /// <summary>CUIService::FUN_141adbbb0 after the toggle (@0x141adbbb0, uiservice.cpp:1072-1084), region CN only: the pc's
    /// construction guide hides with the UI (vfunc_23) and the active craft's guide with it (SetGuideVisible).</summary>
    public void OnUiHideKey(bool hidden, bool dead)
    {
        if (!RegionCn()) return;
        if (Guide != null) Guide.Hidden = hidden;
        Active(dead)?.SetGuideVisible(!hidden);
    }

    /// <summary>FUN_1410aa6f0's scale (@0x1410aa6f0, cubecraft_2.cpp:896-913) on the cube at the craft's cell once the craft points
    /// at it, region CN with the guide shown: its scale is kept (the end of a blend in flight, :901-904) and it blends to 0.05
    /// less.</summary>
    void MarkCube(Craft c)
    {
        if (!RegionCn() || !c.HasGuide || Owner?.Cubes is not { } cubes || Scales?.Invoke() is not { } scales) return;
        int key = CubeCell.Key(c.Cell);
        if (!cubes.HasCubeAtKey(key)) return;
        c.CubeScale = scales.TryTarget(key, out float to) ? to : scales.Of(key);
        if (c.GuideVisible) scales.Add(key, c.CubeScale - 0.05f);
    }

    /// <summary>The cube at <paramref name="cell"/>, which the craft no longer points at, blends back to its own scale (:873-883,
    /// and the craft's end :400-407).</summary>
    void UnmarkCube(Craft c, Vector3 cell)
    {
        if (!RegionCn() || Owner?.Cubes is not { } cubes || Scales?.Invoke() is not { } scales) return;
        int key = CubeCell.Key(cell);
        if (cubes.HasCubeAtKey(key) && (scales.TryTarget(key, out _) || scales.Of(key) != c.CubeScale)) scales.Add(key, c.CubeScale);
    }

    /// <summary>FUN_1410aa6f0's SetGuideVisible(true) (cubecraft_2.cpp:892-894, :917-919), on both of its paths only while the UI is
    /// not hidden: a guide a placement hid stays hidden on the next cell in a picture without the UI.</summary>
    void ShowGuideOnCell(Craft c)
    {
        if (UiHidden?.Invoke() != true) c.SetGuideVisible(true);
    }

    /// <summary>Unk_PCCubeCraft::FUN_1410ae380 (@0x1410ae380, cubecraft_2.cpp:1336-1404) on the craft's cell:
    /// <see cref="CubeBuildValidator.Check"/> with <see cref="BuildContext"/>; an undecided check (no context, no item data,
    /// an open rule) keeps m_nCheck. No allocation.</summary>
    void CheckCell(Craft c)
    {
        var ctx = BuildContext;
        if (ctx == null) return;
        ctx.HasLocalPc = Owner != null;
        ctx.HasCraft = true;
        ctx.CraftMode = c.Mode;
        ctx.ConstructionUnlocked = ConstructionUnlocked;
        ctx.Locks = Locks;
        if (CubeBuildValidator.Check(ctx, CubeCell.Of(c.Cell), c.Item) is { } check) c.Check = check;
    }

    /// <summary>ResponseCube mode 0 for the pc's craft (CSceneStateGame::OnResponseCube, scenestategame.cpp:9876): the pc's
    /// craft, when it is in cube mode, does SetMode (<c>m_nMode = n; RebuildGuides()</c>, cubecraft_2.cpp:693-697). No craft:
    /// nothing.</summary>
    public void SetCraftMode(int mode)
    {
        var c = Current;
        if (c == null) return;
        c.Mode = mode;
        RebuildGuides(c);
        CraftChanged?.Invoke();
    }

    /// <summary>Raised by <see cref="SetCraftItem"/> for the local pc when the craft's current item changes
    /// (Unk_PCCubeCraft::SetCurrentItem @0x1410aa5c0, cubecraft_2.cpp:720-722: <see cref="Hud.CubeHolder.SelectCube"/>).</summary>
    public event Action<CubeItemInfo> CurrentItemSelected;

    /// <summary>ResponseCube mode 1 for the pc's craft: SetCurrentItem (@0x1410aa5c0, cubecraft_2.cpp:708-722) clears the
    /// pending flag; a null item clears the craft's item; the same instance and item id change nothing; else the item is
    /// copied, the guides rebuilt, and for the local pc <see cref="CurrentItemSelected"/> selects it in the palette (:720-722).
    /// Returns whether it was copied.</summary>
    public bool SetCraftItem(CubeItemInfo info)
    {
        var c = Current;
        if (c == null) return false;
        c.RequestPending = false;   // m_bPending = false (cubecraft_2.cpp:710)
        c.Item ??= new CubeItemInfo();
        if (info == null)
        {
            c.Item = new CubeItemInfo();
            return false;
        }
        if (c.Item.InstanceId == info.InstanceId && c.Item.ItemId == info.ItemId) return false;
        c.Item = new CubeItemInfo { ItemId = info.ItemId, InstanceId = info.InstanceId, Count = info.Count, Look = info.Look };
        RebuildGuides(c);
        if (Owner?.IsLocal == true) CurrentItemSelected?.Invoke(c.Item);   // :720-721 pPC != 0 && pPC == m_pOwner
        CraftChanged?.Invoke();
        return true;
    }

    /// <summary>The pc's construction guide (PC::GetGuide(0), pc.cpp:2083-2102): CConstructionGuideObject, the free-flying
    /// guide a cube mode 1 builder steers. Null while there is none.
    /// <para>Its look is the same for every owner: the <see cref="ModelKfm"/> actor playing <see cref="IdleSequence"/> at the
    /// guide's point and rotation, and under it the "Lift Node" (<see cref="LiftNodeZ"/>, turned by <see cref="GuideLiftYaw"/>)
    /// that holds the craft item's model at <see cref="ItemScale"/> while <see cref="ShowsItemModel"/>. The centerMark under the
    /// lift node, the bird head and the guide cube are the local owner's only.</para></summary>
    public sealed class ConstructionGuide
    {
        /// <summary>FUN_1410a1ee0's SetModelPath (cubecraft_1.cpp:546-548): "urn:gamebryo-animation:60100001_ChocoDuckyBall",
        /// whatever the owner.</summary>
        public const string ModelKfm = "60100001_ChocoDuckyBall";
        /// <summary>The sequence vfunc_11 plays once the model is in (PlayAnimation "Idle_A", cubecraft_1.cpp:806-811).</summary>
        public const string IdleSequence = "Idle_A";
        /// <summary>vfunc_11's CEffectDummy "Lift Node" under "Scene Root" at translate (0, 0, -100) (cubecraft_1.cpp:812-815),
        /// m_spLiftNode: the item model and the local centerMark hang on it.</summary>
        public const string LiftNodeName = "Lift Node";
        public const float LiftNodeZ = -100f;
        /// <summary>m_spGuide-&gt;vfunc_9(0.5f) (cubecraft_1.cpp:612): the item model's scale on the lift node.</summary>
        public const float ItemScale = 0.5f;
        /// <summary>The CommonResource key of m_strLiftEffect (+0x2a0, commonresource.cpp:162 "remove_Cube"): the effect vfunc_11
        /// inserts on the guide when its model is in (cubecraft_1.cpp:801-805) and vfunc_128 on the owner pc (object kind 7)
        /// when the guide goes (:774-783).</summary>
        public const string LiftEffectKey = CubeCellMap.RemoveEffectKey;
        /// <summary>The CommonResource key of m_strCenterMark (+0x1e0, commonresource.cpp "centerMark"): the nif the guide's
        /// ctor loads (CNifLoadingService::Load, cubecraft_1.cpp:507-508), m_spModel. Only the local guide hangs it on the
        /// lift node, each time the item model is rebuilt (FUN_1410a2440, :618-623), and it is never taken off.</summary>
        public const string CenterMarkKey = "centerMark";
        /// <summary>FUN_1410a2440's ground ray for the centerMark (:625-635): from <see cref="CenterMarkRayDrop"/> below the
        /// guide's point (vfunc_18) straight down (RayCastFixedDirection, length 0 = unlimited, groups 0x389).</summary>
        public const float CenterMarkRayDrop = 200f;

        /// <summary>The centerMark's translate on the lift node for a ground hit <paramref name="hitDist"/> below the ray's
        /// start: (0, 0, -(hitDist + 100)) (:629), which with the lift node's -100 puts it on the hit; no hit keeps the last.</summary>
        public static float CenterMarkZ(float hitDist) => -(hitDist + 100f);

        /// <summary>m_spGuide is set (FUN_1410a2440's build, cubecraft_1.cpp:599-615): the lift node holds the model of
        /// <see cref="Item"/>.</summary>
        public bool ShowsItemModel => HasModel && Item.ItemId != 0;

        /// <summary>The guide model FUN_1410a2a60 makes for an item (cubecraft_1.cpp:661-694).</summary>
        public enum ModelKind
        {
            /// <summary>No item data (FUN_14053f870 null): no guide.</summary>
            None,
            /// <summary>CFittingDollCubeGuide::CreateDoll(1, guide id, item) (:674-679): the item's fitting doll pc.</summary>
            FittingDoll,
            /// <summary>CKfmCubeGuide::LoadAsset(install.preset) (:689-692).</summary>
            Preset,
            /// <summary>CNifCubeGuide::LoadAsset(install.asset) (:683-686).</summary>
            Asset,
        }

        /// <summary>FUN_1410a2a60's choice (cubecraft_1.cpp:669-694) for <paramref name="itemId"/> while the owner's craft is in
        /// <paramref name="craftMode"/>: the fitting doll first (FUN_1410ad6a0), then the preset when install.preset is set,
        /// else the install asset.</summary>
        public static ModelKind ModelOf(int craftMode, int itemId, ItemData data, Func<int, Ms2.Formats.World.ObjectData> objectData)
        {
            if (data == null) return ModelKind.None;
            if (IsFittingDoll(craftMode, itemId, data, objectData)) return ModelKind.FittingDoll;
            return string.IsNullOrEmpty(data.InstallPreset) ? ModelKind.Asset : ModelKind.Preset;
        }

        /// <summary>Unk_PCCubeCraft::FUN_1410ad6a0 (@0x1410ad6a0, cubecraft_2.cpp:763-776): the craft's m_nMode is 0 or 2, the
        /// item is set and has data with an install.objCode, and FUN_1407072e0 (@0x1407072e0, objectdata.cpp:420-435) holds:
        /// the object's function cube is enabled with ControlType 3 and UseUiFunction 2 (FittingDoll).</summary>
        public static bool IsFittingDoll(int craftMode, int itemId, ItemData data, Func<int, Ms2.Formats.World.ObjectData> objectData)
            => (craftMode == 0 || craftMode == 2) && itemId != 0 && data is { InstallObjCode: not 0 }
                && objectData?.Invoke(data.InstallObjCode)?.Cube is { Enabled: true, ControlType: 3, UiFunction: 2 };

        /// <summary>The guide's object id (the packet's guide id).</summary>
        public int Id;
        /// <summary>vfunc_23 (@0x1410a3d70, cubecraft_1.cpp:887-896): the guide's model, item and centre mark are not drawn
        /// (<see cref="OnUiHideKey"/>).</summary>
        public bool Hidden { get; internal set; }
        public long OwnerUid;
        /// <summary>vfunc_18: the guide's point.</summary>
        public Vector3 Position;
        /// <summary>vfunc_20: its rotation: the create packet's (FUN_1410a1ee0's vfunc_21(kDir)), then each played record's.</summary>
        public Vector3 Direction;
        /// <summary>m_nDc8: the item id the create packet carried.</summary>
        public int ItemId;
        /// <summary>m_spItem: the copy of the craft's item the guide was last built for (empty from the ctor).</summary>
        public CubeItemInfo Item { get; } = new();
        /// <summary>m_spGuide is set: the guide's item model was made for <see cref="Item"/> (FUN_1410a2a60 found its item
        /// data). The host builds the model (the game's guide actors); its load is taken to succeed here.</summary>
        public bool HasModel { get; internal set; }
        /// <summary>The host's load of the guide's <see cref="ModelKfm"/> actor came back empty (<see cref="LoadModel{T}"/>): it is
        /// not tried again for this guide, which would be every frame while it is out. A new guide tries again.</summary>
        public bool ModelLoadFailed { get; private set; }

        /// <summary>The host's load of the guide's actor: <paramref name="load"/> runs unless an earlier load for this guide came
        /// back null (<see cref="ModelLoadFailed"/>), then this returns null without it.</summary>
        public T LoadModel<T>(Func<T> load) where T : class
        {
            if (ModelLoadFailed) return null;
            var r = load();
            ModelLoadFailed = r == null;
            return r;
        }
        /// <summary>PCBase m_fBF0 (FUN_1410a7600 / FUN_1410a77e0, cubecraft_1.cpp:1498-1507; 0 from the ctor, pcbase.cpp:791):
        /// the guide's rise speed, 10 at the create (:550), +6 / -6 from a lift step (cubecraft_2.cpp:1194, :1216), 0 once
        /// the float settles in a new band (<see cref="FloatStep"/>).</summary>
        public float RiseSpeed;
        /// <summary>StateFloat m_nBand (UpdateBand @0x1417c8560, statefloat.cpp:87-94): (int)((z - 200) / 150) when last
        /// settled.</summary>
        public int Band;
        /// <summary>StateFloat m_bBandChanged: the guide left <see cref="Band"/> since it last settled.</summary>
        public bool BandChanged;
        /// <summary>GameObject m_pos98 (StateFloat::vfunc_8 @0x1417c84b0, statefloat.cpp:89-97: vfunc_22 of the guide's own
        /// Unk_PCMove::FUN_141683900): the move input, x +1 left, y +1 forward (unit_141682f80.cpp:313-335), before the camera turns it; the sync record's
        /// m_pos3c (cubecraft_1.cpp:435).</summary>
        public Vector3 MoveInput;
        /// <summary>The guide's own Unk_PCMove (m_unk_6d8): its diagonal hold and the keys it read last (<see cref="GuideKeys"/>).</summary>
        internal DiagonalHold Hold;
        internal Vector2 Keys;
        /// <summary>CConstructionGuideObject m_bBusy (cubecraft_1.cpp:870, :880): the last move step was undone at the edge of
        /// the build cells; the sync record then carries no move input (:446-447).</summary>
        public bool Busy;
        /// <summary>CGuideObject m_ctrl: the guide's own record controller (<see cref="GuideSyncRecorder"/>), new with the guide.</summary>
        public GuideSyncRecorder Records { get; } = new();
        /// <summary>The guide's state manager queue (CGuideObject::vfunc_114): the records received for it and not yet played
        /// (<see cref="ApplyGuideSync"/>), played in the connection's time when it has a clock (<see cref="GuidePlayout"/>).</summary>
        public GuidePlayout Received { get; } = new();
        /// <summary>What is left of the steps the records made, drawn away over the next frames
        /// (<see cref="NpcPlayout{T}"/> does the same for a body). Only with a clock.</summary>
        internal SmoothOffset Smooth;
        /// <summary>Where the guide is drawn: <see cref="Position"/> and the rest of the last record's step.</summary>
        public Vector3 Drawn => Position + Smooth.Offset;

        public void UpdateBand()
        {
            Band = BandOf(Position.Z);
            BandChanged = false;
        }

        internal static int BandOf(float z) => (int)((z - 200f) / 150f);
    }

    /// <summary>What <see cref="UpdateGuideItem"/> asks of the guide's bird head (<c>UIBirdHead</c>).</summary>
    public enum GuideHeadStep
    {
        /// <summary>Left as it is.</summary>
        None,
        /// <summary>FUN_1410a2a60's end (:707-712): the item's names go to the head (FUN_1418ce8f0) and it is shown.</summary>
        Show,
        /// <summary>An empty item (:609-610): the head is hidden.</summary>
        Hide,
    }

    /// <summary>
    /// CConstructionGuideObject::FUN_1410a2440 (@0x1410a2440, cubecraft_1.cpp:587-642), from its vfunc_53 each update: out of
    /// cube mode 1 the guide's model goes (FUN_1410a29c0) and the head is left; in it, with a craft, a guide without a model
    /// or built for another item (CubeItemInfo::IsSameItem) drops its model, copies the craft's item, and then either builds
    /// the model for a nonzero item (FUN_1410a2a60: nothing without item data, else the model and the head's
    /// <see cref="GuideHeadStep.Show"/>) or hides the head for an empty one. <paramref name="itemExists"/> is FUN_14053f870.
    /// The client runs it for any owner's guide (vfunc_53, :899-913); only the local one's head is used. The model the
    /// result asks for (<see cref="ConstructionGuide.ShowsItemModel"/>) and its lift node are the host's; the turn is
    /// <see cref="GuideLiftYaw"/>.
    /// The local guide's centerMark on the lift node and its ground ray (:617-638) are the host's (ConstructionGuideActors).
    /// </summary>
    public GuideHeadStep UpdateGuideItem(Func<int, bool> itemExists)
    {
        var g = Guide;
        if (g == null) return GuideHeadStep.None;
        if (CubeMode != 1) { g.HasModel = false; return GuideHeadStep.None; }
        if (Current is not { } c) return GuideHeadStep.None;
        var info = c.Item;
        if (g.HasModel && g.Item.IsSameItem(info)) return GuideHeadStep.None;
        g.HasModel = false;
        var item = g.Item;          // CopyFrom into the guide's own item: nothing made per frame
        item.ItemId = info?.ItemId ?? 0;
        item.InstanceId = info?.InstanceId ?? 0;
        item.Count = info?.Count ?? 0;
        item.Look = info?.Look;
        if (g.Item.ItemId == 0) return GuideHeadStep.Hide;
        if (!itemExists(g.Item.ItemId)) return GuideHeadStep.None;
        g.HasModel = true;
        return GuideHeadStep.Show;
    }

    /// <summary>
    /// CConstructionGuideObject::FUN_1410a3190 (@0x1410a3190, cubecraft_1.cpp:717-760), each update after FUN_1410a2440: the
    /// lift node's z rotation relative to the guide's own (vfunc_20 z). An item the data marks attachable takes the side of
    /// the craft's cell against the guide's rotation (FUN_1410ba5f0, <see cref="CubeCellMap.AttachDirection"/>, then
    /// DirectionToAngle); any other item the guide's z plus its staticAngle, snapped to 90 degrees away from 0 as the
    /// mode 1 place sends it (<see cref="ModeOneYaw"/>). Without item data the snap of the guide's own z. 0 with no guide.
    /// An attachable item with no cube map (<paramref name="map"/> null) takes the snap too.
    /// </summary>
    public float GuideLiftYaw(ItemData data, CubeCellMap map)
    {
        var g = Guide;
        if (g == null) return 0f;
        float a = g.Direction.Z;
        if (data is { InstallAttachable: not 0 } && map != null && Current is { } c)
            return CubeCellMap.DirectionToAngle(map.AttachDirection(CubeCell.Of(c.Cell), a)) - a;
        return ModeOneYaw(a, data?.InstallStaticAngle ?? 0f) - a;
    }

    /// <summary>PC::GetConstructionGuide (pc.cpp:2102).</summary>
    public ConstructionGuide Guide { get; private set; }

    /// <summary>The common string of the notice a remove gives the local builder (FUN_141275260(0xbb2, 1, 1),
    /// scenestategame.cpp:12333).</summary>
    public const int GuideEndedText = 0xbb2;

    /// <summary>OnGuideObject mode 0, type 0 (scenestategame.cpp:12268-12274) through CConstructionGuideObject::FUN_1410a1ee0
    /// (cubecraft_1.cpp:536-545): the owner's point with z + 50 replaces the packet's position, the packet's direction is
    /// kept, the item id is stored; vfunc_127 (:762) then sets it as the pc's guide 0. The caller has found the owner (the
    /// client drops the packet without one). A craft already running in cube mode 1 takes the guide's cell on its next <see cref="Update"/>.
    /// The local owner's bird head is the host's (<see cref="UpdateGuideItem"/>, Hud.BirdHeadController).
    /// FUN_1410a77e0(this, 10) (:550) gives it the rise speed <see cref="CreateRiseSpeed"/>, and its StateFloat (state 0x24,
    /// vfunc_4 runs UpdateBand) starts in the band of that point: <see cref="FloatStep"/> lifts it into the next band.
    /// The camera turns to it (vfunc_127, <see cref="GuideCameraFocus"/>, run by the game each frame). Its model is the same
    /// for any owner (<see cref="ConstructionGuide.ModelKfm"/>), drawn by the game.
    /// STILL-OPEN: god mode info.</summary>
    public ConstructionGuide CreateGuide(int guideId, long ownerUid, Vector3 ownerPoint, Vector3 direction, int itemId)
    {
        var g = new ConstructionGuide
        {
            Id = guideId, OwnerUid = ownerUid, Position = new Vector3(ownerPoint.X, ownerPoint.Y, ownerPoint.Z + 50f),
            Direction = direction, ItemId = itemId, RiseSpeed = CreateRiseSpeed,
        };
        g.Received.Speed = GuideMoveSpeed * 100f;
        g.UpdateBand();
        Guide = g;
        return g;
    }

    /// <summary>StateFloat::vfunc_1 (@0x1417c88f0, statefloat.cpp:155): the construction guide's state id.</summary>
    public const byte GuideFloatState = 0x24;

    /// <summary>The construction guide's rise speed at its create (FUN_1410a77e0(this, 10.0f), cubecraft_1.cpp:550).</summary>
    public const float CreateRiseSpeed = 10f;
    /// <summary>The rise speed a lift step gives the construction guide (FUN_1410a77e0(guide, 6.0f / -6.0f),
    /// cubecraft_2.cpp:1194, :1216).</summary>
    public const float LiftRiseSpeed = 6f;

    /// <summary>The construction guide's move speed (CGuideObject ctor @0x1410a0e80, cubecraft_1.cpp:342: m_unk_180.z 3.5,
    /// the pVel->z StateFloat::vfunc_3 reads through FUN_141671920): 3.5 a second in the move's units, 350 field units a second.</summary>
    public const float GuideMoveSpeed = 3.5f;

    /// <summary>
    /// The own construction guide's Unk_PCMove each frame: CGuideObject::vfunc_125 (@0x1410a11e0, cubecraft_1.cpp:390-395) runs
    /// UpdateMoveDirection before its state reads FUN_141683900, so the guide too keeps a diagonal for 50 ms when one of its keys is
    /// let go (<see cref="DiagonalHold"/>). <paramref name="keys"/>: the move keys (x right, y forward), <paramref name="open"/>: the
    /// guide's move gate (FUN_141683ef0) lets them through; shut it gives nothing and forgets the keys.
    /// Returns the direction the guide moves by. No allocation.
    /// </summary>
    public Vector2 GuideKeys(Vector2 keys, bool open, float seconds, bool crisp)
    {
        if (Guide is not { } g) return Vector2.Zero;
        if (!open) { g.Hold = default; g.Keys = default; return Vector2.Zero; }
        var d = g.Hold.Step(g.Keys, keys, seconds, crisp, lastFrame: true);
        g.Keys = keys;
        return d;
    }

    /// <summary>
    /// The own construction guide's StateFloat each frame (StateFloat::vfunc_3 @0x1417c8310, statefloat.cpp:74-85, for an
    /// owner whose vfunc_63 holds): the flight step is CalcMoveDirectionNoYaw of the move input (<paramref name="moveWorld"/>,
    /// unit length or zero, x and y on the ground; <paramref name="moveInput"/> is the input itself, kept as m_pos98) times
    /// <see cref="GuideMoveSpeed"/> times <paramref name="seconds"/>, and FUN_1417c85d0 (@0x1417c85d0, :97-145) adds the
    /// rise: nothing at a rise speed of 0 (IsNearlyEqual); else a band other than the settled one marks the band changed, and
    /// the construction guide (FUN_141671b20, class 0x6200050, so no 0.9 decay) stops once the band changed and its height
    /// above 200 is 50 to 100 into a band (fmodf, fabsf): speed 0 and the band settles there. The rise is speed x
    /// <paramref name="seconds"/>, at most 0.5 a frame either way. The step goes through CConstructionGuideObject::vfunc_68
    /// (@0x1410a3b20, cubecraft_1.cpp:864-885): m_bBusy cleared, PCBase::vfunc_68 moves by the step in the move's 1/100 units
    /// (pcbase.cpp:1761: world units x 100), and a nonzero step of a local guide whose new point is not a build cell
    /// (FUN_1410cdd80 with 200 and no offset; <see cref="CubeBuildContext.Massive"/> passes) is undone, m_bBusy set
    /// (<see cref="ConstructionGuide.Busy"/>), the rise speed kept.
    /// The move input is the guide's own Unk_PCMove (CConstructionGuideObject ctor, :504-518), whose gate
    /// (FUN_141683ef0, unit_141682f80.cpp:495-519) passes for the guide in cube mode 1 where the owner's own is shut (pc.cpp:1862).
    /// Returns whether the guide moved. No allocation.
    /// The guide passes through everything, as the client's does: its controller hits group 3 alone (vfunc_10's SetGroups(8),
    /// cubecraft_1.cpp:785-796), the cubes are in 8 and 9, and no field one can build in has anything in 3.
    /// The input is the keys' and the pad's after the diagonal hold (<see cref="GuideKeys"/>). GetMoveDirection's click move
    /// (:352-360) never reaches the guide: CMouseController takes no click in cube mode 1 (FUN_140ad23f0,
    /// mousecontroller.cpp:492) and ends a walk that runs (FUN_140ad3040, :726-729).
    /// </summary>
    public bool FloatStep(double seconds, Vector3 moveInput = default, Vector3 moveWorld = default)
    {
        var g = Guide;
        if (g == null || Owner is not { IsLocal: true }) return false;
        g.Received.Begin((float)seconds);
        while (g.Received.Take(out var r, out _, out _)) PlayGuideRecord(g, r);
        g.MoveInput = moveInput;
        var before = g.Position;
        g.Busy = false;
        if (!Float(g, seconds, moveWorld)) return false;
        if (!GuideInBuildCells(g, 0))
        {
            g.Position = before;
            g.Busy = true;
            return false;
        }
        return true;
    }

    /// <summary>Another player's construction guide each frame: CGuideObject::vfunc_53 (@0x1410a1930, cubecraft_1.cpp:493-498) is
    /// PCBase::vfunc_53's CStateManager::Update for it, the queued record, then StateFloat::vfunc_3 on the record's move input with
    /// the owner's axes (<see cref="GuideMoveWorld"/>), so the guide flies on until a record stops it. No edge test (m_bLocal,
    /// cubecraft_1.cpp:874). A record carries no rise speed (m_fA4 is not written, statesyncobject.cpp:107-143), so the first one
    /// ends the rise of the create and a lift shows with the builder's next record, as in the client. With a clock the records play
    /// at their own time within the frame and their steps are drawn away (<see cref="GuidePlayout"/>). Nothing is done for a guide
    /// that stands with no record left. Returns whether the guide moved or turned. No allocation.</summary>
    public bool ReplayGuide(float seconds)
    {
        var g = Guide;
        if (g == null || Owner is { IsLocal: true }) return false;
        bool smoothing = g.Smooth.Offset != Vector3.Zero;
        if (g.Received.Idle && g.MoveInput == Vector3.Zero && g.RiseSpeed == 0f && !smoothing) return false;
        g.Smooth.Step(seconds);
        bool changed = smoothing;
        g.Received.Begin(seconds);
        while (g.Received.Take(out var r, out float before, out float behind))
        {
            Float(g, before, GuideMove(g, before));
            var drawn = g.Drawn;
            PlayGuideRecord(g, r);
            if (g.Received.Clock != null)
            {
                Float(g, behind, GuideMove(g, behind));
                g.Smooth.Place(drawn, g.Position);
            }
            changed = true;
        }
        float rest = g.Received.Rest;
        return Float(g, rest, GuideMove(g, rest)) || changed;
    }

    /// <summary>The world direction of another player's guide's move input for a step of <paramref name="seconds"/>.</summary>
    Vector3 GuideMove(ConstructionGuide g, float seconds) =>
        seconds <= 0f || g.MoveInput == Vector3.Zero ? Vector3.Zero
        : GuideMoveWorld?.Invoke(new Vector2(g.MoveInput.X, g.MoveInput.Y)) ?? Vector3.Zero;

    /// <summary>PCBase::CalcMoveDirectionNoYaw of a construction guide of another player: a move input to a world direction of unit
    /// length with its owner's axes (CConstructionGuideObject::vfunc_67, cubecraft_1.cpp:848-862: the owner's vfunc_67). Set once
    /// by the host.</summary>
    public Func<Vector2, Vector3> GuideMoveWorld { get; set; }

    /// <summary>WorldService's world box (m_boundsMin / m_boundsMax, field axes) a guide's move reads as every PCBase's
    /// (<see cref="Float"/>); null: none. Set once by the host.</summary>
    public Func<(Vector3 Min, Vector3 Max)?> GuideWorldBox { get; set; }

    /// <summary>CStateManager::FUN_1417db550's guide branch (statemanager.cpp:422-432) for a record of the queue: the move
    /// input, the point, the rotation and the rise speed (0, see <see cref="ReplayGuide"/>). The target yaw turns no guide.</summary>
    static void PlayGuideRecord(ConstructionGuide g, SyncRecord r)
    {
        g.MoveInput = new Vector3(r.Move.X, r.Move.Y, 0f);
        g.Position = r.Position;
        g.Direction = new Vector3(0f, 0f, r.RotationZ);
        g.RiseSpeed = 0f;
    }

    /// <summary>StateFloat::vfunc_3 with FUN_1417c85d0 (<see cref="FloatStep"/>), then the world box of PCBase::vfunc_68
    /// (pcbase.cpp:1842-1862, WorldService::FUN_141bd36f0 @0x141bd36f0, worldservice_1.cpp:7072-7083): a guide left outside the
    /// box's x or y sides, or above its top, takes the step back on those axes; the up/down part is kept while the step goes down.
    /// Returns whether the guide's point changed.</summary>
    bool Float(ConstructionGuide g, double seconds, Vector3 moveWorld)
    {
        if (seconds <= 0) return false;
        var step = moveWorld * (GuideMoveSpeed * (float)seconds);
        float speed = g.RiseSpeed;
        if (MathF.Abs(speed) > 1e-4f)
        {
            float z = g.Position.Z;
            if (ConstructionGuide.BandOf(z) != g.Band) g.BandChanged = true;
            float into = MathF.Abs((z - 200f) % 150f);
            if (into > 50f && into < 100f && g.BandChanged)
            {
                speed = 0f;
                g.UpdateBand();
            }
            if (speed > 0f) step.Z += MathF.Min((float)(speed * seconds), 0.5f);
            else if (speed < 0f) step.Z += MathF.Max((float)(speed * seconds), -0.5f);
            g.RiseSpeed = speed;
        }
        if (step == Vector3.Zero) return false;
        var at = g.Position;
        var to = at + step * 100f;
        if (GuideWorldBox?.Invoke() is { } box)
        {
            if (to.X < box.Min.X || !(to.X <= box.Max.X)) to.X = at.X;
            if (to.Y < box.Min.Y || !(to.Y <= box.Max.Y)) to.Y = at.Y;
            if (!(to.Z <= box.Max.Z) && !(step.Z < 0f)) to.Z = at.Z;
        }
        if (to == at) return false;
        g.Position = to;
        return true;
    }

    /// <summary>FUN_1410cdd80(guide vfunc_18, vfunc_20, 200, (0, 0, <paramref name="dz"/>)) with its massive construction
    /// pass (FUN_1408a07b0, <see cref="CubeBuildContext.Massive"/>); no cube map: false.</summary>
    bool GuideInBuildCells(ConstructionGuide g, int dz) =>
        BuildContext is { } ctx && (ctx.Massive || ctx.Cubes?.InBuildCells(g.Position, g.Direction.Z, 200f, dz) == true);

    /// <summary>One mesh under the cursor, as the click move reads a pick record (NiPick::Record of CameraMgr FUN_140af0850).</summary>
    public readonly struct GuidePickHit
    {
        /// <summary>The hit mesh's world translate (GetWorldTranslate, MS2 axes).</summary>
        public readonly Vector3 MeshOrigin;
        /// <summary>WorldService::FindObjectByMesh found its object (worldservice_1.cpp:6121): a pc, npc or guide's mesh.</summary>
        public readonly bool WorldObject;
        /// <summary>Its MS2StandardMaterial's kind (FUN_140ef4dd0, m_540; 0 for any other material).</summary>
        public readonly int MaterialKind;

        public GuidePickHit(Vector3 meshOrigin, bool worldObject = false, int materialKind = 0)
        {
            MeshOrigin = meshOrigin;
            WorldObject = worldObject;
            MaterialKind = materialKind;
        }
    }

    /// <summary>The click move's step up from the hit mesh to the cell it tests (NiPoint3(0, 0, 75), uiugccubepalettedialog.cpp:2003).</summary>
    public const float ClickMoveCellRise = 75f;
    /// <summary>The click move's step from that point up to the guide (vUp, :1999).</summary>
    public const float ClickMoveGuideRise = 250f;
    /// <summary>The click move's extra height when the support search (FUN_1410b8790) ends on the hit cube's own cell (:2015-2016).</summary>
    public const float ClickMoveOwnCellRise = 150f;

    /// <summary>
    /// The click move of UGCKeyMode1::vfunc_1 (@0x140ef1c70, uiugccubepalettedialog.cpp:1967-2028) and UGCKeyMode2::vfunc_1
    /// (@0x140ef2370, :2068-2116) on the left button's release, once the host picked (<paramref name="hits"/>, nearest first,
    /// as Gamebryo's NiPick sorts its records). Nothing unless the local pc is in cube mode with a construction guide. Each
    /// hit in turn: with <paramref name="skips"/> (mode 1 only) a mesh of a world object (FindObjectByMesh) or of material
    /// kind 1, 2 or 3 is passed over. The mesh origin must pass FUN_1410cdd80(origin, the guide's rotation, 200,
    /// DAT_143ab2398 = the zero offset, ugcdesigntable.cpp:40) (<see cref="CubeBuildContext.Massive"/> passes; else the build
    /// cells, <see cref="CubeCellMap.InBuildCells(Vector3, float, float, int)"/>) and GetCubeAtPoint must find a cube 75 above
    /// it (<see cref="CubeCellMap.HasCubeAtKey"/>); the guide then goes 250 above that point (vfunc_19, the guide's point),
    /// 150 more when the cube there is the one FUN_1410b8790 (<see cref="CubeCellMap.SupportCell"/>) stands on, and the first
    /// such hit ends the walk. Returns whether the guide moved. No allocation.
    /// </summary>
    public bool ClickMoveGuide(ReadOnlySpan<GuidePickHit> hits, bool skips)
    {
        var g = Guide;
        if (g == null || !InCubeMode || Owner is not { IsLocal: true }) return false;
        if (BuildContext is not { Cubes: { } map } ctx) return false;
        foreach (var h in hits)
        {
            if (skips && (h.WorldObject || h.MaterialKind is 1 or 2 or 3)) continue;
            if (!ctx.Massive && !map.InBuildCells(h.MeshOrigin, g.Direction.Z, 200f, 0)) continue;
            var end = h.MeshOrigin + new Vector3(0f, 0f, ClickMoveCellRise);
            if (!map.HasCubeAtKey(CubeCell.Key(end))) continue;
            var top = end + new Vector3(0f, 0f, ClickMoveGuideRise);
            var cell = CubeCell.Of(end);
            if (map.SupportCell(cell, ctx.Massive) == cell) top.Z += ClickMoveOwnCellRise;
            g.Position = top;
            return true;
        }
        return false;
    }

    /// <summary>What <see cref="RemoveGuide"/> asks the host to do.</summary>
    public enum GuideRemoval
    {
        /// <summary>No such guide: the packet is dropped.</summary>
        None,
        /// <summary>The guide went (vfunc_128, cubecraft_1.cpp:771; PC::SetGuide(null, 0)).</summary>
        Removed,
        /// <summary>The guide went and the local builder has an active craft: MyPC::SendCraftModeOff and the
        /// <see cref="GuideEndedText"/> notice (scenestategame.cpp:12330-12334).</summary>
        SendCraftModeOff,
    }

    /// <summary>OnGuideObject mode 1 (scenestategame.cpp:12312-12337): the guide with that id goes; when the owner is the
    /// local MyPC and it has an active craft (GetActiveCubeCraft), the caller sends CraftModeOff and shows the notice.</summary>
    public GuideRemoval RemoveGuide(int guideId, bool ownerIsLocal, bool dead)
    {
        if (Guide == null || Guide.Id != guideId) return GuideRemoval.None;
        Guide = null;
        return GuideRemovedEndsCraft(ownerIsLocal, dead) ? GuideRemoval.SendCraftModeOff : GuideRemoval.Removed;
    }

    /// <summary>OnGuideObject mode 1's end (scenestategame.cpp:12334-12338), run after the remove of a guide of any type (the
    /// construction guide, the skill magic guide): when the owner is the local MyPC and it has an active craft
    /// (GetActiveCubeCraft), the caller sends CraftModeOff and shows the <see cref="GuideEndedText"/> notice.</summary>
    public bool GuideRemovedEndsCraft(bool ownerIsLocal, bool dead) => ownerIsLocal && Active(dead) != null;

    /// <summary>OnGuideObject mode 2 (scenestategame.cpp:12341-12350, CGuideObject::vfunc_129 @0x1410a1830): the guide's state
    /// records (StateFloat, state 0x24) go into its state manager's queue (vfunc_114, <see cref="SyncRecordQueue.Push"/>), which
    /// <see cref="ReplayGuide"/> plays each frame as another player's body plays its own.</summary>
    public bool ApplyGuideSync(int guideId, System.Collections.Generic.IReadOnlyList<StateSync> records)
    {
        var g = Guide;
        if (g == null || g.Id != guideId) return false;
        for (int i = 0; i < records.Count; i++) g.Received.Push(SyncRecord.From(records[i]));
        return true;
    }

    /// <summary>FUN_1410b7ba0 with the guide's point and rotation, -200 and snap 0 (cubecraft_2.cpp:355-359, :1557-1561),
    /// then GetCellPosition. The snap 0 leaves the rotation out of the cell.</summary>
    static Vector3 GuideCell(ConstructionGuide g) =>
        CubeCell.Position(CubeCell.InFrontOf(g.Position, g.Direction.Z, -200f, 0));

    /// <summary>FUN_1410aa6f0 (:922-925): the target yaw (PCBase::GetTargetYaw, m_f934) snapped up to 90 degrees,
    /// (float)(int)((z + 89) / 90) * 90 with no sign branch; then m_fYaw (0) added. The client keeps m_f934 in [0, 360)
    /// (TurnTowardTargetYaw runs NormalizeDegrees on it, pcbase.cpp:1395; FUN_14166dad0 adds 360 to a negative angle,
    /// :1492), so the owner's yaw, which may be negative, goes through <see cref="NormalizeDegrees"/> first.</summary>
    public static float GuideYawOf(float targetYaw) => (float)(int)((NormalizeDegrees(targetYaw) + 89f) / 90f) * 90f + 0f;

    /// <summary>
    /// Unk_PCCubeCraft::Update (@0x1410ac9b0, cubecraft_2.cpp:1530-1590), from MyPC::vfunc_53 while in cube mode
    /// (mypc.cpp:2969-2970): nothing without the guide, for another owner, or in state 0x10 (it hides the guides). Else the
    /// cell in front of the pc, for a held lift moved to the first free cell of its column (<see cref="FreeCell"/>); when
    /// that cell is not the craft's, the craft takes it and FUN_1410aa6f0 sets the guide's yaw again (:1579). No
    /// allocation.
    /// The guide is hidden in state 0x10 and shown again on leaving it or on a cell change (:1540-1551, FUN_1410aa6f0
    /// :883-890); its slide to the new cell is <see cref="CubeGuide.Slide"/> (the drawn guide's). In cube mode 1 the cell is
    /// the construction guide's (:1557-1561, <see cref="GuideCell"/>), nothing without the guide.
    /// Before the move the craft's current cell is checked again (FUN_1410ae380 on m_ptCell, :1568-1573) and a changed
    /// m_nCheck makes the guide again (CreateGuide, the other look).
    /// A placed cube's rotate answer turns over 200 ms in the field (<see cref="CubeTurns"/>). A step to another cell plays
    /// <see cref="MoveSound"/> (:1585-1586), but not the craft's first one and not with a held lift.
    /// The guide's own yaw blend on m_tRotate (:1590-1606) is never started: the timer is only reset (:299, :1605) and read, no function of the exe writes the timer at +0xe0 or m_fRotFrom/m_fRotTo
    /// (+0x118/+0x11c) of the craft (the decompiled craft unit and every other unit were searched), so the yaw is always the
    /// snapped target yaw and there is nothing to show.
    /// </summary>
    public void Update()
    {
        if (!InCubeMode) return;
        var c = Current;
        var o = Owner;
        if (c == null || !c.HasGuide || o == null || !o.IsLocal) return;
        if (o.StateId == 0x10)
        {
            // :1540-1546: the guides go hidden and m_nHud 0 (the carried model's own hide is the host's, below)
            c.SetGuideVisible(false);
            c.HudShown = false;
            return;
        }
        if (!c.HudShown)
        {
            c.SetGuideVisible(true);                    // :1547-1551
            c.HudShown = true;
        }
        Vector3 down;
        if (CubeMode == 1)
        {
            if (Guide == null) return;
            down = GuideCell(Guide);
        }
        else
        {
            var front = CubeCell.InFrontOf(o.Point, o.RotZ, c.Lift, 1);
            if (c.HoldsLift) front = FreeCell(front, o.Cubes);
            down = CubeCell.Position(front);
        }
        int oldCheck = c.Check;
        CheckCell(c);
        if (oldCheck != c.Check) CreateGuide(c);
        if (down == c.Cell) return;
        if (c.HasGuide) UnmarkCube(c, c.Cell);
        c.Cell = down;                                  // the drawn guide slides there (m_ptLast, m_tSlide.Start(200), :1576-1580: CubeGuide.Slide)
        c.GuideYaw = GuideYawOf(o.TargetYaw);
        ShowGuideOnCell(c);                             // FUN_1410aa6f0 (:883-919) shows the guide on the new cell
        MarkCube(c);
        if (c.Moved && !c.HoldsLift) UiSound.Play(MoveSound);
        c.Moved = true;
    }

    /// <summary>FUN_1410aeec0 (@0x1410aeec0, cubecraft_2.cpp:1456-1480): the cell of the point one down, then the cell,
    /// then one up; the first with no cube (GetCubeAtCell) gives the point, each axis the cell times 150 (FUN_1408a15b0,
    /// ugcmapdata_1.cpp:293). With all three taken the point stays.</summary>
    public static Vector3 FreeCell(Vector3 front, ICubeCells cubes)
    {
        var (x, y, z) = CubeCell.Of(front);
        for (int dz = -1; dz <= 1; dz++)
            if (cubes == null || !cubes.HasCubeAtKey(CubeCell.Key(x, y, z + dz)))
                return new Vector3(x * CubeCell.Size, y * CubeCell.Size, (z + dz) * CubeCell.Size);
        return front;
    }

    /// <summary>MyPC::GetActiveCubeCraft (@0x141530290, mypc.cpp:4516): no craft for a dead pc or outside the cube mode;
    /// else the craft.</summary>
    public Craft Active(bool dead) => dead || !InCubeMode ? null : Current;

    /// <summary>Where Unk_PCCubeCraft::ConfirmPlacement stopped.</summary>
    public enum PlacementStop
    {
        /// <summary>No active craft (PutDownLiftableAction::vfunc_2 @0x14095ad50 does not call it).</summary>
        NoCraft,
        /// <summary>Cube mode 1 (PC::IsCubeMode1, pc.cpp:1848) without the pc's construction guide
        /// (GetConstructionGuide, pc.cpp:2102).</summary>
        NoConstructionGuide,
        /// <summary>Craft mode 1: the housing service's build notice <see cref="ModeOneNotice"/>.</summary>
        BuildNotice,
        /// <summary>The craft has no guide cube (m_spGuide).</summary>
        NoGuide,
        /// <summary>FUN_14053f870 (the item data table) has no row for the craft's item.</summary>
        NoItemData,
        /// <summary>A craft mode other than 2 while the pc's construction unlock (MyPC m_b15d4, an input of the lock check
        /// <see cref="CubeLock"/>) is unknown: <see cref="ConstructionUnlocked"/> null or no <see cref="Locks"/> (for example,
        /// when the UGC map or housing tables failed to load), so nothing is sent.</summary>
        InventoryCheckOpen,
        /// <summary>A craft mode other than 2 and MyPC::FUN_1415302e0 says the item is locked (cubecraft_2.cpp:955-959):
        /// build notice <see cref="CubeLock.LockedNotice"/>.</summary>
        Locked,
        /// <summary>The item has a cube texture mesh and the craft's CubeItemInfo has no uploaded look: build notice
        /// <see cref="TextureNotice"/> (:961-968).</summary>
        NoTextureLook,
        /// <summary>A cube is in the cell but the cube map does not know its item (<see cref="ICubeCells.TryCubeItemAtKey"/>
        /// false), so the 0xf / same-item branch (:1007-1049) is not decided and nothing is sent.</summary>
        CubeInCellOpen,
        /// <summary>The cell's cube holds the same item (Cube::GetItemId and CubeItemInfo::IsSameItem, :1007) and the pc's
        /// craft is in mode 2 (PC::FUN_141659690, pc.cpp:1854): common notice <see cref="SameItemHeldText"/>
        /// (FUN_141275260(0x6c9, 1, 1)) then the NoBuild sound (PlaySystemSound(DAT_143acf6b8), :1039-1043).</summary>
        SameItemHeld,
        /// <summary>The cell's cube holds the same item outside craft mode 2: build notice <see cref="SameItemNotice"/>
        /// (:1044-1047).</summary>
        SameItem,
        /// <summary>The owner has no cube map to look the cell up in (ours: the client always has its service).</summary>
        NoCubeMap,
        /// <summary>RequestCube 10, or 0xf for a cell holding another item (<see cref="CubePlaceRequest"/>), is to be
        /// sent; in craft mode 2 with an attachable item RequestCube 0xb or 0x10 (<see cref="CubeAttachRequest"/>,
        /// FUN_1410aded0).</summary>
        Send,
    }

    /// <summary>MyPC m_b15d4, the pc's construction unlock the lock check reads; null while unknown (set by
    /// <see cref="Set"/> and <see cref="NewPc"/>).</summary>
    public bool? ConstructionUnlocked;
    /// <summary>MyPC::FUN_1415302e0 with its tables and housing state.</summary>
    public CubeLock Locks;

    /// <summary>
    /// MyPC::FUN_1415302e0 for an item with data (UGCCube::IsLocked's last test, ugccubepalette.cpp:166-179, after its own
    /// item data, pc and VIP tests): the palette's sort puts locked cubes after the unlocked ones (FUN_140df1090,
    /// ugccubepalette.cpp:498-526), so the build mode entry's first cube (CubeHolderManager::FUN_1410b50d0) is the first
    /// unlocked one. Without <see cref="Locks"/> nothing is locked; an unknown <see cref="ConstructionUnlocked"/> (only while
    /// in cube mode, outdoors with the block's group unknown) counts as not unlocked.
    /// </summary>
    public bool IsItemLocked(int itemId) => Locks?.IsLocked(itemId, true, ConstructionUnlocked == true) ?? false;

    /// <summary>The build notice ConfirmPlacement gives in craft mode 1 (ShowBuildNotice(0x39), cubecraft_2.cpp:945).</summary>
    public const int ModeOneNotice = 0x39;
    /// <summary>The build notice for a texture cube without its look (ShowBuildNotice(0x62), cubecraft_2.cpp:966).</summary>
    public const int TextureNotice = 0x62;
    /// <summary>The build notice for the same item in the cell outside craft mode 2 (ShowBuildNotice(0x35),
    /// cubecraft_2.cpp:1046).</summary>
    public const int SameItemNotice = 0x35;
    /// <summary>The common string of the same-item notice in craft mode 2 (FUN_141275260(0x6c9, 1, 1),
    /// cubecraft_2.cpp:1041).</summary>
    public const int SameItemHeldText = 0x6c9;
    /// <summary>The common strings of a refused lift step (FUN_141275260(0x6f4 / 0x6f5, 1, 1), cubecraft_2.cpp:1189, :1211).</summary>
    public const int LiftUpRefusedText = 0x6f4, LiftDownRefusedText = 0x6f5;

    /// <summary>
    /// The wheel in cube mode: UGCKeyController::vfunc_6 (@0x140ef2ef0, uiugccubepalettedialog.cpp:2207, only in cube mode,
    /// FUN_140ef4970) to UGCKeyMode1::vfunc_7 (@0x140ef22d0, :2049-2058, only while the palette 0x4f16 is open: the host's),
    /// the mode the controller starts in (:2139-2142): forward FUN_140ef3f70 -> FUN_1410ac1c0 (cubecraft_2.cpp:1178-1199),
    /// back FUN_140ef3fc0 -> FUN_1410ac380 (:1201-1222), each on the active craft (GetActiveCubeCraft). The step is allowed
    /// by FUN_1410ae960 (:1407-1450); else the common notice <see cref="LiftUpRefusedText"/> or
    /// <see cref="LiftDownRefusedText"/> (the returned id; 0 when the lift moved or there is no craft).
    /// <list type="bullet">
    /// <item>Craft mode 2 (a carried lift): the cell in front at the lift (GetCellInFrontOfActor with m_fLift) may be fewer
    /// than <paramref name="limitUp"/> cells above the one at 0 (CubeLiftHeightLimitUp) to go up, fewer than
    /// <paramref name="limitDown"/> below it (CubeLiftHeightLimitDown) to go down.</item>
    /// <item>Another craft mode with the pc's construction guide (HasLift, the build and design modes' cube mode 1):
    /// FUN_1410cdd80 from the guide's point with 200, one cell up (0, 0, 1) to go up, two down (0, 0, -2) to go down; a
    /// massive construction passes both.</item>
    /// <item>Another craft mode without the guide: FUN_1410cdf60 on the cell in front at the lift, one up or one down.</item>
    /// </list>
    /// An allowed step moves m_fLift by a cell (AdjustLift @0x1410aa060, :590-596); then a guide whose sweep the same offset
    /// passes again rises (+6) or sinks (-6) (FUN_1410a77e0, :1191-1196, :1213-1218), which <see cref="FloatStep"/> plays out
    /// to the next band. The debug pass DAT_143ae0fb4 (both allowed) is never set.
    /// </summary>
    public int LiftStep(bool up, int limitUp, int limitDown)
    {
        var c = Current;
        var o = Owner;
        if (!InCubeMode || c == null || o == null || !o.IsLocal) return 0;
        bool can;
        var g = Guide;
        int sweep = up ? 1 : -2;
        if (c.Mode == 2)
        {
            int floor = CubeCell.Of(CubeCell.InFrontOf(o.Point, o.RotZ, 0f, 1)).Z;
            int top = CubeCell.Of(CubeCell.InFrontOf(o.Point, o.RotZ, c.Lift, 1)).Z;
            can = up ? top - floor < limitUp : floor - top < limitDown;
        }
        else if (g != null) can = GuideInBuildCells(g, sweep);
        else
        {
            var top = CubeCell.Of(CubeCell.InFrontOf(o.Point, o.RotZ, c.Lift, 1));
            can = BuildContext?.Cubes?.InBuildCells(top, up ? 1 : -1) == true;
        }
        if (!can) return up ? LiftUpRefusedText : LiftDownRefusedText;
        c.Lift += up ? CubeCell.Size : -CubeCell.Size;
        if (g != null && GuideInBuildCells(g, sweep)) g.RiseSpeed = up ? LiftRiseSpeed : -LiftRiseSpeed;
        return 0;
    }

    /// <summary>The system sound of a placed cube (PlaySystemSound(DAT_143ae79b8), scenestategame.cpp:1222).</summary>
    public const string PlaceSound = "ugc_setblock";
    /// <summary>The system sound of a cube the remove answer takes away (PlaySystemSound(DAT_143ae79c8), scenestategame.cpp:1219).</summary>
    public const string RemoveSound = "ugc_removeblock";
    /// <summary>The system sound of the own pc's turned cube (PlaySystemSound(DAT_143ae79d0), scenestategame.cpp:1220, :10081).</summary>
    public const string RotateSound = "ugc_rotateblock";
    /// <summary>A rotate answer's error for the own pc (scenestategame.cpp:10093-10102): as a place answer's, the 0x6c9 notice
    /// when the pc's craft holds a lift, else the build notice of the error.</summary>
    public PlaceAnswer OnRotateError(ResponseCubeRotate m, int selfObject)
    {
        if (m == null || m.Error == 0 || selfObject == -1 || m.CharacterId != selfObject) return PlaceAnswer.None;
        return Current is { HoldsLift: true } ? PlaceAnswer.SameItemHeld : PlaceAnswer.BuildNotice;
    }

    /// <summary>What a place answer (ResponseCube 0xa / 0xf) does for the local pc (<see cref="OnPlaceAnswer"/>).</summary>
    public enum PlaceAnswer
    {
        /// <summary>Not the local pc's answer: nothing.</summary>
        None,
        /// <summary>Error 0: the guide hidden and <see cref="PlaceSound"/> played.</summary>
        Placed,
        /// <summary>An error while the pc's craft holds a lift: common notice <see cref="SameItemHeldText"/>, then the
        /// NoBuild sound.</summary>
        SameItemHeld,
        /// <summary>An error otherwise: ShowBuildNotice with the answer's error.</summary>
        BuildNotice,
        /// <summary>A remove answer's error 0: the guide shown again and <see cref="RemoveSound"/> played.</summary>
        Removed,
    }

    /// <summary>
    /// CSceneStateGame::OnResponseCube 0xa / 0xf, the local pc's part (scenestategame.cpp:9984-9992, :10012-10030,
    /// :10107-10115, :10122-10140). Only when there is a pc and the answer's character is its object id (0xa with error 0
    /// also needs a character other than 0). Error 0: the active craft (MyPC::GetActiveCubeCraft, mypc.cpp:4516-4523: none
    /// while dead or out of the cube mode) hides its guide (<see cref="Craft.SetGuideVisible"/>), then the place sound.
    /// An error: when the pc's craft holds a lift (PC::FUN_141659690, pc.cpp:1854) the 0x6c9 notice and the NoBuild sound,
    /// else the build notice of the error. <paramref name="selfObject"/> is -1 without a pc.
    /// <para>0xa's error first starts the active craft's scale pulse (<see cref="Craft.StartPulse"/>, :10017-10019), whatever the
    /// craft holds; 0xf's does not.</para>
    /// </summary>
    public PlaceAnswer OnPlaceAnswer(ResponseCubePlace m, int selfObject, bool dead)
    {
        if (m == null || selfObject == -1 || m.CharacterId != selfObject) return PlaceAnswer.None;
        if (m.Error == 0)
        {
            if (m.Mode == ResponseCubePlace.ModePlace && m.CharacterId == 0) return PlaceAnswer.None;
            Active(dead)?.SetGuideVisible(false);
            return PlaceAnswer.Placed;
        }
        if (m.Mode == ResponseCubePlace.ModePlace) Active(dead)?.StartPulse();
        return Current is { HoldsLift: true } ? PlaceAnswer.SameItemHeld : PlaceAnswer.BuildNotice;
    }

    /// <summary>
    /// CSceneStateGame::OnResponseCube 0xc, the local pc's part (scenestategame.cpp:10037-10069), before the cube leaves the
    /// map (<see cref="CubeCellMap.Apply(ResponseCubeRemove)"/>). Only when there is a pc and the answer's character is its object
    /// id. Error 0: the active craft (none while dead or out of the cube mode) shows its guide again
    /// (<see cref="Craft.SetGuideVisible"/>), then <see cref="RemoveSound"/>. An error: as a place answer's, the 0x6c9 notice
    /// and the NoBuild sound when the pc's craft holds a lift, else the build notice of the error.
    /// </summary>
    public PlaceAnswer OnRemoveAnswer(ResponseCubeRemove m, int selfObject, bool dead)
    {
        if (m == null || selfObject == -1 || m.CharacterId != selfObject) return PlaceAnswer.None;
        if (m.Error == 0)
        {
            Active(dead)?.SetGuideVisible(true);
            return PlaceAnswer.Removed;
        }
        return Current is { HoldsLift: true } ? PlaceAnswer.SameItemHeld : PlaceAnswer.BuildNotice;
    }

    /// <summary>The build notice (<see cref="BuildNotice.Show"/>) ConfirmPlacement gives at a stop, 0 for none.</summary>
    public static int NoticeOf(PlacementStop stop) => stop switch
    {
        PlacementStop.BuildNotice => ModeOneNotice,
        PlacementStop.NoTextureLook => TextureNotice,
        PlacementStop.Locked => CubeLock.LockedNotice,
        PlacementStop.SameItem => SameItemNotice,
        _ => 0,
    };

    /// <summary>
    /// PutDownLiftableAction::vfunc_2 (@0x14095ad50, actionkeyobject.cpp) through GetActiveCubeCraft, then
    /// Unk_PCCubeCraft::ConfirmPlacement (@0x1410aad50, cubecraft_2.cpp:936-1063), in its order: in cube mode 1 it returns
    /// without the pc's construction guide; in craft mode 1 it shows build notice 0x39; it returns without its guide cube
    /// or the item's data; outside craft mode 2 the lock check comes next (build notice 0x58; stops at
    /// <see cref="PlacementStop.InventoryCheckOpen"/> if the unlock or lock tables are unavailable); a texture-mesh item needs
    /// the craft's uploaded look (notice 0x62); craft mode 2 with an attachable item takes the attach path (<see cref="Attach"/>).
    /// With the cell free it gives RequestCube 10 with the cell's key, a copy of the craft's item and
    /// <see cref="PlacementYaw"/> of the guide's yaw in <paramref name="send"/>. A cube in the cell holding another item
    /// (another item id, or not CubeItemInfo::IsSameItem) gives RequestCube 0xf with the same key, the copy and
    /// <see cref="SnappedYaw"/> (this branch does not normalize, :1021-1030); the same item gives <see cref="PlacementStop.SameItemHeld"/>
    /// in craft mode 2, else build notice 0x35. Every other stop leaves <paramref name="send"/> null and sends nothing.
    /// <para>Cube mode 1 stops at the first check until the server's construction guide (the pc's guide slot 0,
    /// <see cref="Guide"/>) exists, and then takes its rotation from that guide's own yaw (vfunc_20's z) plus the item's
    /// install staticAngle (:981-985, :1010-1014) in place of the craft guide's, see <see cref="ModeOneYaw"/>.</para>
    /// The caller shows a notice stop's build notice (<see cref="NoticeOf"/>, ShowBuildNotice).
    /// </summary>
    public PlacementStop ConfirmPlacement(bool dead, Func<int, ItemData> itemData, out IOutPacket send)
    {
        send = null;
        var craft = Active(dead);
        if (craft == null) return PlacementStop.NoCraft;
        if (CubeMode == 1 && Guide == null) return PlacementStop.NoConstructionGuide;
        if (craft.Mode == 1) return PlacementStop.BuildNotice;
        if (!craft.HasGuide) return PlacementStop.NoGuide;
        var item = craft.Item;
        var data = item == null ? null : itemData?.Invoke(item.ItemId);
        if (data == null) return PlacementStop.NoItemData;
        if (craft.Mode != 2)
        {
            if (ConstructionUnlocked is not { } unlocked || Locks == null) return PlacementStop.InventoryCheckOpen;
            if (Locks.IsLocked(item.ItemId, hasItemData: true, unlocked)) return PlacementStop.Locked;
        }
        if (data.HasCubeTextureMesh && !item.HasUploadedLook) return PlacementStop.NoTextureLook;
        var cubes = Owner?.Cubes;
        if (craft.Mode == 2 && data.InstallAttachable != 0) return Attach(craft, cubes, out send);
        if (cubes == null) return PlacementStop.NoCubeMap;
        int key = CubeCell.Key(craft.Cell);
        if (cubes.HasCubeAtKey(key))
        {
            if (!cubes.TryCubeItemAtKey(key, out var inCell) || inCell == null) return PlacementStop.CubeInCellOpen;
            if (inCell.ItemId == item.ItemId && inCell.IsSameItem(item))
                return craft.Mode == 2 ? PlacementStop.SameItemHeld : PlacementStop.SameItem;
            send = new CubePlaceRequest(key, CopyOf(item), CubeMode == 1 ? ModeOneYaw(Guide.Direction.Z, data.InstallStaticAngle) : SnappedYaw(craft.GuideYaw), CubePlaceRequest.ReplaceMode);
            return PlacementStop.Send;
        }
        send = new CubePlaceRequest(key, CopyOf(item), CubeMode == 1 ? NormalizeDegrees(ModeOneYaw(Guide.Direction.Z, data.InstallStaticAngle)) : PlacementYaw(craft.GuideYaw));
        return PlacementStop.Send;
    }

    /// <summary>CubeItemInfo's copy ctor (kInfo(*m_spItem), :996 and :1025).</summary>
    static CubeItemInfo CopyOf(CubeItemInfo item) =>
        new() { ItemId = item.ItemId, InstanceId = item.InstanceId, Count = item.Count, Look = item.Look };

    /// <summary>
    /// Unk_PCCubeCraft::FUN_1410aded0 (@0x1410aded0, cubecraft_2.cpp:1284-1334), ConfirmPlacement's path for craft mode 2 and
    /// an attachable item (:971-974): the side (FUN_1410ba5f0, <see cref="CubeCellMap.AttachDirection"/>) of the craft's cell
    /// against the reference yaw, which is the z of the pc's construction guide's rotation (Unk_C2Lift vfunc_20) or else the
    /// pc's own (PC vfunc_20); the angle is that side's (DirectionToAngle). A free cell gives RequestCube 0xb, a cell
    /// holding another item (another item id, or not CubeItemInfo::IsSameItem) 0x10, both with the cell's key, a copy of the
    /// craft's item, the angle and the side. The same item gives <see cref="PlacementStop.SameItemHeld"/>: the craft is in
    /// mode 2 here, so PC::FUN_141659690 holds (:1324-1328; the 0x35 branch, :1329-1332, is not reached). Without a cube map
    /// that knows the walls (<see cref="CubeCellMap"/>) or with a cube whose item the map does not know, nothing is sent.
    /// </summary>
    PlacementStop Attach(Craft craft, ICubeCells cubes, out IOutPacket send)
    {
        send = null;
        var map = cubes as CubeCellMap ?? BuildContext?.Cubes;
        if (map == null) return PlacementStop.NoCubeMap;
        var cell = CubeCell.Of(craft.Cell);
        int key = CubeCell.Key(cell.X, cell.Y, cell.Z);
        float refYaw = Guide != null ? Guide.Direction.Z : Owner?.RotZ ?? 0f;
        int side = map.AttachDirection(cell, refYaw);
        float angle = CubeCellMap.DirectionToAngle(side);
        var item = craft.Item;
        if (!map.HasCubeAtKey(key))
        {
            send = new CubeAttachRequest(key, CopyOf(item), angle, (byte)side);
            return PlacementStop.Send;
        }
        if (!map.TryCubeItemAtKey(key, out var inCell) || inCell == null) return PlacementStop.CubeInCellOpen;
        if (inCell.ItemId == item.ItemId && inCell.IsSameItem(item)) return PlacementStop.SameItemHeld;
        send = new CubeAttachRequest(key, CopyOf(item), angle, (byte)side, CubeAttachRequest.ReplaceMode);
        return PlacementStop.Send;
    }

    /// <summary>Where a cube edit of the craft's cell (<see cref="Rotate"/>, <see cref="Remove"/>, <see cref="HomeAction"/>)
    /// stopped.</summary>
    public enum EditStop
    {
        /// <summary>No active craft (MyPC::GetActiveCubeCraft: a dead pc or outside the cube mode), or no local pc.</summary>
        NoCraft,
        /// <summary>The craft mode does not take the edit.</summary>
        Mode,
        /// <summary>The craft has no guide cube. STILL-OPEN: the client then takes the cell in front of the pc (or of its
        /// construction guide) and still edits m_ptCell (cubecraft_2.cpp:1068-1083, :1119-1133); the local craft always has
        /// a guide in modes 0 to 2, so nothing is sent.</summary>
        NoGuide,
        /// <summary>No cube map (<see cref="BuildContext"/> or its cubes unset).</summary>
        NoCubeMap,
        /// <summary>No cube at the cell: rotate build notice <see cref="RotateNoCubeNotice"/>, remove
        /// <see cref="RemoveNoCubeNotice"/>, the home action nothing.</summary>
        NoCube,
        /// <summary>The map has a cube at the cell but not its plot (group and floor).</summary>
        CubeOpen,
        /// <summary>FUN_1410c6980 says no: rotate build notice <see cref="RotateNotOwnerNotice"/>, remove
        /// <see cref="RemoveNotOwnerNotice"/>.</summary>
        NotOwner,
        /// <summary>A rotation of the cube is still running (CCubeMotionManager::FUN_14115b500, :1092-1094).</summary>
        Turning,
        /// <summary>The cube has no configurable object (HasConfigurableCube, GetObjectData).</summary>
        NotConfigurable,
        /// <summary>The remove asks first (FUN_140ef3840): a box with <see cref="RemoveConfirm.Text"/> whose first button
        /// sends the remove (UIMainPlayerInfo::OnMessage "remove", uimainplayerinfo.cpp:549-566).</summary>
        Confirm,
        /// <summary>The request is to be sent.</summary>
        Send,
    }

    /// <summary>The rotate's build notices (cubecraft_2.cpp:1090, :1107).</summary>
    public const int RotateNotOwnerNotice = 0x1b, RotateNoCubeNotice = 0x1a;
    /// <summary>The remove's build notices (cubecraft_2.cpp:1151, :1174).</summary>
    public const int RemoveNotOwnerNotice = 0x28, RemoveNoCubeNotice = 0x14;
    /// <summary>The feature FUN_140ef3840 and UIMainPlayerInfo read for the fitting doll (IsFeatureEnabled(0xd4)).</summary>
    public const int FittingDollFeature = 0xd4;

    /// <summary>The build notice (ShowBuildNotice) a rotate stop gives, 0 for none.</summary>
    public static int RotateNoticeOf(EditStop stop) => stop switch
    {
        EditStop.NotOwner => RotateNotOwnerNotice,
        EditStop.NoCube => RotateNoCubeNotice,
        _ => 0,
    };

    /// <summary>The build notice a remove stop gives, 0 for none.</summary>
    public static int RemoveNoticeOf(EditStop stop) => stop switch
    {
        EditStop.NotOwner => RemoveNotOwnerNotice,
        EditStop.NoCube => RemoveNoCubeNotice,
        _ => 0,
    };

    /// <summary>CCubeMotionManager::FUN_14115b500 (cubemotionmanager.cpp:284): a rotation tween runs for the cube at the key.
    /// Null: none runs (the field turns a cube at once).</summary>
    public Func<int, bool> CubeTurning;

    /// <summary>
    /// CubeMapInformationService::FUN_1410c6980 (@0x1410c6980, cubemapinformationservice_3.cpp:2223-2247) with no item: true
    /// in a massive construction (FUN_1408a07b0); modes 3 and 4 need the plot owner of the cube's group and floor
    /// (GetOwnerId) to be the account, the house owner (IsHousingOwner) or the 0x3c second owner (FUN_140930d20); other modes
    /// pass. DAT_143ae0fb4 (a debug pass) is never set, and the mode 3 item test (field1c4) needs an item, which neither caller
    /// gives.
    /// </summary>
    public static bool MayEdit(CubeBuildContext c, CubeTraits cube, int mode)
    {
        if (c.Massive) return true;
        if (mode != 3 && mode != 4) return true;
        long owner = c.Cubes.OwnerIdOf(cube.Group, cube.Floor);
        if (owner == c.AccountId) return true;
        var h = c.Housing;
        return h != null && (h.IsHousingOwner(owner) || h.IsSecondOwner(owner));
    }

    /// <summary>The craft, its cell's key, the cube there and the context the edits share, or the stop.</summary>
    EditStop EditCell(bool dead, out Craft craft, out int key, out CubeTraits cube)
    {
        key = 0;
        cube = default;
        craft = Active(dead);
        if (craft == null || Owner == null) return EditStop.NoCraft;
        if (!craft.HasGuide) return EditStop.NoGuide;
        if (BuildContext?.Cubes is not { } map) return EditStop.NoCubeMap;
        key = CubeCell.Key(craft.Cell);
        if (!map.HasCubeAtKey(key)) return EditStop.NoCube;
        return map.TryTraits(key, out cube) ? EditStop.Send : EditStop.CubeOpen;
    }

    /// <summary>
    /// FUN_140ef3f00 (@0x140ef3f00, uiugccubepalettedialog.cpp:2385-2395; the palette's R key) through GetActiveCubeCraft to
    /// FUN_1410ab5a0 (:1055) and Unk_PCCubeCraft::RemoveCube(true) (@0x1410ab5c0, cubecraft_2.cpp:1062-1110), which turns the
    /// cube: craft modes 0, 1 and 2 only; with a cube at the craft's cell, FUN_1410c6980 mode 3 (<see cref="MayEdit"/>) or
    /// build notice 0x1b, a running rotation returns, then RequestCube 0xe with the cell key and bNotice true; no cube gives
    /// build notice 0x1a. STILL-OPEN: the guide trigger 10 after it (CGuideManager::AddTrigger, :2394).
    /// </summary>
    public EditStop Rotate(bool dead, out CubeRotateRequest send)
    {
        send = null;
        var stop = EditCell(dead, out var craft, out int key, out var cube);
        if (stop == EditStop.NoCraft || stop == EditStop.NoGuide) return stop;
        if (craft.Mode is not (0 or 1 or 2)) return EditStop.Mode;
        if (stop != EditStop.Send) return stop;
        if (!MayEdit(BuildContext, cube, 3)) return EditStop.NotOwner;
        if (CubeTurning != null && CubeTurning(key)) return EditStop.Turning;
        send = new CubeRotateRequest(key, true);
        return EditStop.Send;
    }

    /// <summary>The box FUN_140ef3840 shows before a remove: a common string, or (0x474) a formatted one with the item's
    /// name.</summary>
    public readonly record struct RemoveConfirm(int Text, bool WithItemName);

    /// <summary>
    /// FUN_140ef3840 (@0x140ef3840, uiugccubepalettedialog.cpp:2310-2382; the palette's E key and a click on a cube): a dead
    /// pc, no active craft or craft mode 2 (FUN_1410a8ab0) returns. For a cube at the craft's cell on a plot the pc owns
    /// (GetOwnerId == the account) the item's install object picks a box first: a bank (ui function 4,
    /// FUN_1408b5570) 0x46f; a fitting doll (control type 3, ui function 2, FUN_1408b54c0) 0x470, or 0x471 with feature
    /// 0xd4, unless the plot mode (f330) is 1; a password (ui function 6, FUN_1408b5aa0) 0x472; a trigger tool (ui function
    /// 1, FUN_1408b5820) 0x473 unless the plot mode is 1; a cube forbidding jump, climb, skill or instrument
    /// (FUN_1408b5b50) 0x474 with the item's name. A box's first button runs the remove (<see cref="Remove"/>); without a
    /// box it runs at once. A fitting doll without a box while feature 0xd4 is on first runs MyPC::FUN_14152f140 with the
    /// cube's item uid (<paramref name="dollReturn"/>, :2344-2345), then the remove.
    /// </summary>
    public EditStop RemoveKey(bool dead, Func<int, bool> isFeatureEnabled, out RemoveConfirm confirm, out CubeRemoveRequest send)
        => RemoveKey(dead, isFeatureEnabled, out confirm, out send, out _);

    /// <inheritdoc cref="RemoveKey(bool, Func{int, bool}, out RemoveConfirm, out CubeRemoveRequest)"/>
    public EditStop RemoveKey(bool dead, Func<int, bool> isFeatureEnabled, out RemoveConfirm confirm, out CubeRemoveRequest send, out long dollReturn)
    {
        confirm = default;
        send = null;
        dollReturn = 0;
        var craft = Active(dead);
        if (craft == null || Owner == null) return EditStop.NoCraft;
        if (craft.HoldsLift) return EditStop.Mode;
        var c = BuildContext;
        if (c?.Cubes is not { } map) return EditStop.NoCubeMap;
        int key = CubeCell.Key(craft.Cell);
        if (map.HasCubeAtKey(key) && map.TryTraits(key, out var cube)
            && map.OwnerIdOf(cube.Group, cube.Floor) == c.AccountId
            && map.TryCubeItemAtKey(key, out var item) && item != null)
        {
            var fc = FunctionCubeOf(c, item.ItemId);
            bool plotMode1 = map.PlotMode == 1;
            bool doll = isFeatureEnabled != null && isFeatureEnabled(FittingDollFeature);
            if (fc != null && fc.UiFunction == 4) confirm = new RemoveConfirm(0x46f, false);
            else if (fc != null && fc.ControlType == 3 && fc.UiFunction == 2)
            {
                if (!plotMode1) confirm = new RemoveConfirm(doll ? 0x471 : 0x470, false);
                else if (doll) dollReturn = item.InstanceId;
            }
            else if (fc != null && fc.UiFunction == 6) confirm = new RemoveConfirm(0x472, false);
            else if (fc != null && fc.UiFunction == 1)
            {
                if (!plotMode1) confirm = new RemoveConfirm(0x473, false);
            }
            else if (fc != null && (fc.ForbidClimb != 0 || fc.ForbidJump != 0 || fc.ForbidSkill != 0 || fc.ForbidPlayInstrument != 0))
                confirm = new RemoveConfirm(0x474, true);
            if (confirm.Text != 0) return EditStop.Confirm;
        }
        return Remove(dead, out send);
    }

    /// <summary>
    /// UIMainPlayerInfo::OnMessage "remove" (uimainplayerinfo.cpp:549-566), the remove box's first button: with feature 0xd4 on,
    /// the cube at the active craft's cell (FUN_1419f3810 = GetActiveCubeCraft, :1533-1539; GetCubeAtPoint) goes to
    /// MyPC::FUN_14152f140 with its item uid, whatever the cube is (the doll test is FUN_14152f140's own lookup); then the
    /// remove. The uid, 0 when nothing runs.
    /// </summary>
    public long RemoveAnswerDollReturn(Func<int, bool> isFeatureEnabled)
    {
        if (isFeatureEnabled == null || !isFeatureEnabled(FittingDollFeature)) return 0;
        if (Active(false) is not { } craft || BuildContext?.Cubes is not { } map) return 0;
        return map.TryCubeItemAtKey(CubeCell.Key(craft.Cell), out var item) && item != null ? item.InstanceId : 0;
    }

    /// <summary>GetObjectData(install objCode).m_cube when m_bEnabled (the FUN_1407072e0 family, objectdata.cpp:420-590);
    /// null otherwise.</summary>
    static Ms2.Formats.World.ObjectData.FunctionCube FunctionCubeOf(CubeBuildContext c, int itemId)
    {
        if (itemId == 0) return null;
        var data = c.ItemDataOf?.Invoke(itemId);
        if (data == null || data.InstallObjCode == 0) return null;
        var fc = c.ObjectDataOf?.Invoke(data.InstallObjCode)?.Cube;
        return fc is { Enabled: true } ? fc : null;
    }

    /// <summary>
    /// Unk_PCCubeCraft::FUN_1410abb40 (@0x1410abb40, cubecraft_2.cpp:1112-1176): craft mode 2 returns; with a cube at the
    /// craft's cell, FUN_1410c6980 mode 4 (<see cref="MayEdit"/>) or build notice 0x28, then RequestCube 0xc with the cell
    /// key; no cube gives build notice 0x14. The 0xd branch is dead (<see cref="CubeRemoveRequest"/>). STILL-OPEN: the
    /// guide trigger 7 with the item id for a cube of kind 2 (:1166-1169).
    /// </summary>
    public EditStop Remove(bool dead, out CubeRemoveRequest send)
    {
        send = null;
        var craft = Active(dead);
        if (craft == null || Owner == null) return EditStop.NoCraft;
        if (craft.HoldsLift) return EditStop.Mode;
        var stop = EditCell(dead, out _, out int key, out var cube);
        if (stop != EditStop.Send) return stop;
        if (!MayEdit(BuildContext, cube, 4)) return EditStop.NotOwner;
        send = new CubeRemoveRequest(key);
        return EditStop.Send;
    }

    /// <summary>
    /// FUN_140ef44f0 (@0x140ef44f0, uiugccubepalettedialog.cpp:2522-2531; the palette's C key) through GetActiveCubeCraft to
    /// Unk_PCCubeCraft::FUN_1410ac540 (@0x1410ac540, cubecraft_2.cpp:1241-1282): in the cube mode, not craft mode 3, a cube
    /// at the craft's cell whose object is configurable (HasConfigurableCube, objectdata.cpp:640-653) gives HomeAction 0xd
    /// with the cell key. Every other case sends nothing and shows nothing.
    /// </summary>
    public EditStop HomeAction(bool dead, out HomeActionCubeRequest send)
    {
        send = null;
        var stop = EditCell(dead, out var craft, out int key, out var cube);
        if (stop == EditStop.NoCraft || stop == EditStop.NoGuide) return stop;
        if (craft.Mode == 3) return EditStop.Mode;
        if (stop != EditStop.Send) return stop;
        if (cube.ObjCode == 0 || BuildContext.ObjectDataOf?.Invoke(cube.ObjCode) is not { Config.Enabled: not 0 })
            return EditStop.NotConfigurable;
        send = new HomeActionCubeRequest(key);
        return EditStop.Send;
    }

    /// <summary>
    /// The yaw ConfirmPlacement sends outside cube mode 1 (cubecraft_2.cpp:987-997): the guide's rotation (set by
    /// EulerToMatrix @0x140b86230, statecoupleemotion.cpp:1033, from the owner's angles with z = the guide yaw) read back
    /// with ToEulerAnglesXYZ (z = atan2(m[0][1], m[0][0])) times -57.295776; then snapped to 90 degrees away from 0 by its
    /// sign (the compare in double) and NormalizeDegrees. The owner's x and y angles are taken as 0 (the pc only turns
    /// about z), so the matrix is MakeZRotation(yaw * -0.017453292) alone; efd's atan2 is taken as the exact one.
    /// </summary>
    public static float PlacementYaw(float guideYaw) => NormalizeDegrees(SnappedYaw(guideYaw));

    /// <summary>The guide's yaw read back and snapped to 90 degrees away from 0 (<see cref="PlacementYaw"/> without
    /// NormalizeDegrees): what RequestCube 0xf sends (cubecraft_2.cpp:1017-1024).</summary>
    public static float SnappedYaw(float guideYaw)
    {
        float a = guideYaw * -0.017453292f;
        return Snap90(MathF.Atan2(MathF.Sin(a), MathF.Cos(a)) * -57.295776f);
    }

    /// <summary>The 90-degree snap away from 0 by the angle's sign (the compare in double), cubecraft_2.cpp:998-1003, :1027-1032.</summary>
    static float Snap90(float z)
        => (double)z < 0.0 ? (float)(int)((z - 89f) / 90f) * 90f : (float)(int)((z + 89f) / 90f) * 90f;

    /// <summary>The yaw ConfirmPlacement sends in cube mode 1 (cubecraft_2.cpp:981-985, :1010-1014): the construction guide's own
    /// rotation z (Unk_C2Lift vfunc_20) plus the placed item's ItemInstallData staticAngle, snapped to 90 degrees (the free-cell
    /// send then runs NormalizeDegrees, the replace send does not). No matrix read back, unlike <see cref="SnappedYaw"/>.</summary>
    public static float ModeOneYaw(float constructionGuideYaw, float staticAngle) => Snap90(constructionGuideYaw + staticAngle);

    /// <summary>NormalizeDegrees (@0x140291b70, commonfiles/commonutil.cpp:1518-1525): truncated to an int, % 360, a
    /// negative one plus 360.</summary>
    public static float NormalizeDegrees(float d)
    {
        int n = (int)d % 360;
        if (n < 0) n += 360;
        return n;
    }

    /// <summary>PC::vfunc_12 (@0x1416515a0, pc.cpp:844-852): the model is in the scene; a waiting craft is made and the
    /// wait cleared, then it starts (FUN_1410a8af0(true), pc.cpp:848-850).</summary>
    public void ModelAttached()
    {
        ModelLoaded = true;
        if (Pending == null) return;
        Current = Pending;
        Pending = null;
        Start(Current);
        CraftChanged?.Invoke();
    }
}

/// <summary>The local pc as Unk_PCCubeCraft reads it.</summary>
public interface ICubeCraftOwner
{
    /// <summary>WorldService::GetLocalPlayer() is the craft's owner.</summary>
    bool IsLocal { get; }
    /// <summary>PCBase::FUN_1416767d0: the pc's point, the ridee's when riding (MS2 axes).</summary>
    Vector3 Point { get; }
    /// <summary>GetRideeAwareRotation().z in degrees.</summary>
    float RotZ { get; }
    /// <summary>PCBase::GetTargetYaw (m_f934, pcbase.cpp:1469) in degrees.</summary>
    float TargetYaw { get; }
    /// <summary>GetCurStateId.</summary>
    int StateId { get; }
    /// <summary>The cube map's cubes.</summary>
    ICubeCells Cubes { get; }
}

/// <summary>The question before a placed cube is taken away: UIMainPlayerInfo::OnMessage "remove" (uimainplayerinfo.cpp:539-585). The first
/// button does it, and every answer goes on to the next box (FUN_14151f200).</summary>
public sealed class CubeRemoveQuestion(Action remove) : Hud.IMessageBoxListener
{
    public const string Tag = "remove";
    public bool OnMessageBox(Hud.MessageBoxController sender, int button, string tag)
    {
        if (tag == Tag && button == 0) remove();
        Hud.MessageBoxQueue.Next();
        return true;
    }
}
