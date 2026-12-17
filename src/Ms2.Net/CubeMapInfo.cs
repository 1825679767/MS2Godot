using Ms2.Net.Packets;

namespace Ms2.Net;

/// <summary>
/// The cube map values CubeMapInformationService keeps from OnLoadUgcMap (scenestategame.cpp:2243-2327). Both modes call
/// the same setters, with the reader's defaults when the packet has no info: no owner, empty name and message, area 10,
/// height 5, the house setting cleared, no permission and no layout. The field teardown (WorldService FUN_141bbc580,
/// worldservice_1.cpp:10015, through FUN_1410b76a0 to the reset FUN_1410d0310, cubemapinformationservice_3.cpp:5428-5480)
/// clears them on every new field load (<see cref="Reset"/>); LoadMap's same-map early return does not.
/// The plot bounds FUN_1410c3670 (:4733, p300 / p30c) are Ms2.Ui.CubeCellMap.ApplyArea and the setting's Apply on the read
/// info (scenestategame.cpp:2241) is the session's ApplyHomeSetting.
/// STILL-OPEN: the map id setter's pass over the cubes (FUN_1410c3020, :1398-1410: each cube with field48 0 takes the map id
/// in field54) is not ported; nothing drawn reads it.
/// </summary>
public sealed class CubeMapInfo
{
    /// <summary>The permission kinds the reset clears (0 to 8, :5469-5476).</summary>
    public const int PermissionKinds = 9;

    /// <summary>f1b0 (FUN_1410c3020 sets): the packet's map id.</summary>
    public int MapId { get; private set; }
    /// <summary>f1b4 (FUN_1410c3120): the house info's third i32, the plot number (retail sends it here). The client reads
    /// it as the group (GetAddressText, FUN_141902ac0 uicommon.cpp:2069-2080, the save slot dialog's FUN_1408a06a0(f1b8, f1b4)).</summary>
    public int PlotGroup { get; private set; }
    /// <summary>f1b8 (FUN_1410c3160): the house info's fourth i32, the plot's map. The client reads it as the
    /// map (the same callers as <see cref="PlotGroup"/>).</summary>
    public int PlotMap { get; private set; }
    /// <summary>f1c0 (FUN_1410c31a0 sets, FUN_1410c3180 reads): the owner's account id; 0 for none. The house checks
    /// compare it with the own account (e.g. FUN_1410d5640, :1192).</summary>
    public long Owner { get; private set; }
    /// <summary>s1c8 (FUN_1410c3220).</summary>
    public string Name { get; private set; } = "";
    /// <summary>s1d0 (FUN_1410c32b0).</summary>
    public string Message { get; private set; } = "";
    /// <summary>f1d8 (FUN_1410c3310): the info's first byte.</summary>
    public int HeadByte { get; private set; }
    /// <summary>f2f0 (FUN_1410c3410).</summary>
    public int CurrentArchitectScore { get; private set; }
    /// <summary>f2f4 (FUN_1410c3450).</summary>
    public int ArchitectScore { get; private set; }
    /// <summary>f2f8 (FUN_1410c3490): 0 after the reset, 10 from a packet without info.</summary>
    public int Area { get; private set; }
    /// <summary>f2fc (FUN_1410c34d0): 0 after the reset, 5 from a packet without info.</summary>
    public int Height { get; private set; }
    /// <summary>f330 (FUN_1410c3630 sets, FUN_1410c3650 reads, FUN_1410c35c0 tests == 1): the byte after the plot number.</summary>
    public int PlotMode { get; private set; }
    /// <summary>f418 (FUN_1410c3530): the house setting (Unk_UhSetting: background, lighting, camera).</summary>
    public byte Background { get; private set; }
    public byte Lighting { get; private set; }
    public byte Camera { get; private set; }

    // f368 (FUN_1410c3e40) and f378 (FUN_1410c3f10) by kind: a packet sets the kinds it carries and leaves the others
    readonly Dictionary<int, bool> permissionSet = new();
    readonly Dictionary<int, int> permissionValue = new();
    readonly List<UgcMapLayout> designs = new();
    readonly List<UgcMapLayout> blueprints = new();

    public CubeMapInfo() => Reset();

    /// <summary>f450 (FUN_1410d5ae0 sets, FUN_1410d5b00 reads; 1 from the ctor, cubemapinformationservice_3.h:429, and the
    /// field reset leaves it): the own home info's load sets it (scenestategame.cpp:10229), the decorating exp notice
    /// (ResponseCube 0x3d) clears it once shown.</summary>
    public bool ConstructExpNoticeArmed { get; set; } = true;

    /// <summary>f3dc (FUN_1410d5530; the home menu's "the design has changes"): reset false, set by <see cref="SetDesignChanged"/>.
    /// The cube place, replace and remove answers set it true (cubemapinformationservice_3.cpp:2717-2772; the tests are Ms2.Ui.CubeCellMap.MarksDesignChanged).</summary>
    public bool DesignChanged { get; private set; }

    /// <summary>FUN_1410d54f0 (@0x1410d54f0, cubemapinformationservice_3.cpp:1162): only while the service's owner is the own account.</summary>
    public void SetDesignChanged(bool changed, long ownAccount)
    {
        if (ownAccount != Owner) return;
        DesignChanged = changed;
    }

    /// <summary>FUN_1410d4450 (@0x1410d4450, :2025): the slot's name and time when the slot is in a388, else a new slot at the end;
    /// nothing unless <paramref name="characterId"/> is the service's owner (FUN_1410c3180).</summary>
    public void SetDesignSlot(long characterId, int slot, string name, long time) => SetSlot(designs, characterId, slot, name, time);

    /// <summary>FUN_1410d4710 (@0x1410d4710, :2044): the same for a3a8.</summary>
    public void SetBlueprintSlot(long characterId, int slot, string name, long time) => SetSlot(blueprints, characterId, slot, name, time);

    void SetSlot(List<UgcMapLayout> list, long characterId, int slot, string name, long time)
    {
        if (Owner != characterId) return;
        var info = new UgcMapLayout(slot, name, time);
        int i = list.FindIndex(l => l.Id == slot);
        if (i >= 0) list[i] = info; else list.Add(info);
    }

    /// <summary>FUN_1410c3e40 (@0x1410c3e40): f368[kind] = on (ResponseCube 0x2a, scenestategame.cpp:10619-10626).</summary>
    public void SetPermission(int kind, bool on) => permissionSet[kind] = on;
    /// <summary>FUN_1410c3f10 (@0x1410c3f10): f378[kind] = value (ResponseCube 0x2b, scenestategame.cpp:10627-10633).</summary>
    public void SetPermissionValue(int kind, int value) => permissionValue[kind] = value;
    /// <summary>The permission part of the reset (:5455-5475): kinds 0 to 8 off and value 0, any other kind dropped.</summary>
    public void ResetPermissions()
    {
        permissionSet.Clear();
        permissionValue.Clear();
        for (int k = 0; k < PermissionKinds; k++) { permissionSet[k] = false; permissionValue[k] = 0; }
    }

    /// <summary>f368's flag of the kind: false when no packet set it.</summary>
    public bool PermissionSet(int kind) => permissionSet.TryGetValue(kind, out bool v) && v;
    /// <summary>f378's value of the kind: 0 when no packet set it.</summary>
    public int PermissionValue(int kind) => permissionValue.TryGetValue(kind, out int v) ? v : 0;
    /// <summary>
    /// CubeMapInformationService::FUN_1410c3cd0 (@0x1410c3cd0, cubemapinformationservice_3.cpp:1823-1843), which
    /// WorldService::FUN_141bdb660 forwards: the house's restriction of the kind holds for the own pc. Not set (f368) or set
    /// off: false. A value (f378) of 1 holds for everyone but the owner (FUN_1410c3180 against the own account,
    /// DAT_143ab2820); 2 holds for everyone but the owner and the owner's party (MyPC::IsPartyMemberByAccountId), and holds
    /// with no local player; 0 or another value holds for everyone.
    /// </summary>
    public bool PermissionApplies(int kind, long ownAccount, bool hasLocalPlayer, Func<long, bool> isPartyMemberAccount)
    {
        if (!PermissionSet(kind)) return false;
        int state = PermissionValue(kind);
        if (state != 0)
        {
            if (Owner == ownAccount && state == 1) return false;
            if (state == 2)
            {
                if (Owner == ownAccount) return false;
                if (!hasLocalPlayer) return true;
                if (isPartyMemberAccount != null && isPartyMemberAccount(Owner)) return false;
            }
        }
        return true;
    }

    /// <summary>a388 (FUN_1410d43c0 appends): the own house's designs.</summary>
    public IReadOnlyList<UgcMapLayout> Designs => designs;
    /// <summary>a3a8 (FUN_1410d4680 appends): the own house's blueprints.</summary>
    public IReadOnlyList<UgcMapLayout> Blueprints => blueprints;

    /// <summary>f420 (FUN_1410d5700 sets, FUN_1410d5730 reads; cubemapinformationservice_3.cpp:1123-1125): the house's meso
    /// balance, from ResponseCube 0x35 and 0x38 (scenestategame.cpp:10602, :10800). The home info dialog shows it as sent.</summary>
    public long BalanceMeso { get; private set; }
    /// <summary>f428 (FUN_1410d5750 sets, FUN_1410d5780 reads; :1127-1129): the meret balance.</summary>
    public long BalanceMerat { get; private set; }
    // f430 (std::set<u64>): the build helpers' character ids, in key order
    readonly SortedSet<long> helpers = new();
    /// <summary>f430 copied out (FUN_1410d5930, :1229): the helpers in id order.</summary>
    public IReadOnlyCollection<long> Helpers => helpers;
    /// <summary>FUN_1410d58c0 (:1222).</summary>
    public bool IsHelper(long characterId) => helpers.Contains(characterId);
    /// <summary>FUN_1410d57a0 (:1208): ResponseCube 0x39 and each id of 0x3b (scenestategame.cpp:10768, :10813).</summary>
    public void AddHelper(long characterId) => helpers.Add(characterId);
    /// <summary>FUN_1410d5830 (:1215): ResponseCube 0x3a (scenestategame.cpp:10783).</summary>
    public void RemoveHelper(long characterId) => helpers.Remove(characterId);
    /// <summary>FUN_1410d5700 / FUN_1410d5750 together, as 0x35 and 0x38 call them.</summary>
    public void SetBalance(long meso, long merat) { BalanceMeso = meso; BalanceMerat = merat; }
    /// <summary>FUN_1410c3220 (:1500): ResponseCube 0x15 for the house's owner (scenestategame.cpp:10257).</summary>
    public void SetName(string name) => Name = name ?? "";
    /// <summary>FUN_1410c32b0 (:1504): ResponseCube 0x1d (scenestategame.cpp:10279).</summary>
    public void SetMessage(string message) => Message = message ?? "";
    /// <summary>FUN_1410c3410 / FUN_1410c3450: ResponseCube 0x1c (scenestategame.cpp:10360-10361).</summary>
    public void SetArchitectScores(int current, int total) { CurrentArchitectScore = current; ArchitectScore = total; }

    /// <summary>FUN_1410d0310's part for these values (:5447-5478, the balance and helpers :5541-5543).</summary>
    public void Reset()
    {
        MapId = PlotGroup = PlotMap = 0;
        Owner = 0;
        Name = Message = "";
        HeadByte = CurrentArchitectScore = ArchitectScore = Area = Height = PlotMode = 0;
        Background = Lighting = Camera = 0;
        ResetPermissions();
        designs.Clear();
        blueprints.Clear();
        DesignChanged = false;
        BalanceMeso = BalanceMerat = 0;   // :5541-5543
        helpers.Clear();
    }

    /// <summary>FUN_1410c3560 (cubemapinformationservice_3.cpp:1530): the background byte of the house setting.</summary>
    public void SetBackground(byte v) => Background = v;
    /// <summary>FUN_1410c3580 (:1532): the light byte.</summary>
    public void SetLighting(byte v) => Lighting = v;
    /// <summary>FUN_1410c35a0 (:1534): the camera byte.</summary>
    public void SetCamera(byte v) => Camera = v;

    /// <summary>OnLoadUgcMap's setters (:2248-2281 for mode 0, :2294-2327 otherwise; the same calls).</summary>
    public void Apply(LoadUgcMap m)
    {
        var h = m.Home;
        MapId = m.MapId;
        PlotMap = h?.PlotMap ?? 0;
        PlotGroup = h?.PlotGroup ?? 0;
        Owner = h?.Owner ?? 0;
        Name = h?.Name ?? "";
        Message = h?.Message ?? "";
        HeadByte = h?.HeadByte ?? 0;
        CurrentArchitectScore = h?.CurrentArchitectScore ?? 0;
        ArchitectScore = h?.ArchitectScore ?? 0;
        PlotMode = h?.PlotMode ?? 0;
        Area = h?.Area ?? 10;
        Height = h?.Height ?? 5;
        Background = h?.Background ?? 0;
        Lighting = h?.Lighting ?? 0;
        Camera = h?.Camera ?? 0;
        if (h == null) return;
        designs.AddRange(h.Designs);
        blueprints.AddRange(h.Blueprints);
        for (int k = 0; k < h.Permissions.Count; k++)
        {
            var (set, value) = h.Permissions[k];
            permissionSet[k] = set;
            if (set) permissionValue[k] = value;
        }
    }
}
