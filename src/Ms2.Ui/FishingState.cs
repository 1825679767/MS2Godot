using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The fishing state of CFishingManager (fishingmanager.cpp): the fishing flag, the rod's uid (m_uidRod), the cubes of the float's cells
/// (m_cubes, CFishCube records the Fishing packet's mode 4 sends), the bite (m_bGreat, m_nBiteEnd) and the auto fishing flag. The Fishing
/// packet's modes are applied by <see cref="Apply"/> (FUN_140cd9840 @0x140cd9840, :546) and the per-frame decisions of Update (@0x140cdb920,
/// :928) are <see cref="Tick"/>; the sends, notices and the float dialog are the session's and the HUD's.
/// </summary>
public sealed class FishingState
{
    /// <summary>The common string ids of mode 2's error codes (FUN_140cd9840 :730-760); a code without one shows nothing.</summary>
    public static int ErrorStringId(int code) => code switch
    {
        5 => 0xbdd, 1 => 0xbde, 2 => 0xbdf, 3 => 0xbe0, 4 => 0xbe1, 9 => 0xbe2, 6 => 0xbe3, 7 => 0xbe5, 8 => 0xbe6, _ => 0,
    };

    /// <summary>The float's cell is the cube cell (<see cref="CubeCell"/>) of the point this far under the float (FUN_140cdc950).</summary>
    public const float FloatDrop = 75f;
    /// <summary>CFieldData::FUN_140374410 (@0x140374410, fielddata.cpp:637): m_nMapType 3 refuses fishing (notice 0xbe6).</summary>
    public const int NoFishingMapType = 3;
    /// <summary>FUN_1408a01e0 (@0x1408a01e0, ugcmapdata_1.cpp:100): CubeType "Fluid" is 0x40 (fishing water cube).</summary>
    public const int FluidCubeKind = 0x40;
    /// <summary>CFishingManager::FUN_140cdc520 (@0x140cdc520, fishingmanager.cpp:1157-1183) after its down ray from the
    /// pc's feet + 10 (groups 0x389): fishing needs a hit on an entity (kHit.m_hitEntity, :1165) that is not the water group
    /// (<see cref="FloatWaterKind"/>, FUN_141bcafa0 at :1179) and not a Fluid cube (<see cref="FluidCubeKind"/>, :1170-1171);
    /// <paramref name="cubeKind"/> is the CubeType of the cube under the hit, null when there is none.</summary>
    public static bool StandingGroundAllows(bool hit, bool hitEntity, int hitGroup, int? cubeKind)
        => hit && hitEntity && hitGroup != FloatWaterKind && cubeKind != FluidCubeKind;
    /// <summary>Common string notice ids of CFishingManager::FUN_140cdae30 (@0x140cdae30, fishingmanager.cpp:792-825).</summary>
    public const int NoticeInvalidCube = 0xbdd, NoticeNoWater = 0xbde, NoticeInvalidItem = 0xbdf, NoticeRide = 0xbe4, NoticeNoFishingField = 0xbe6;
    /// <summary>CommonResource keys for fishing effects (commonresource.cpp:212-215).</summary>
    public const string SplashEffectKey = "FISHING_WATER_SPLASH", CubeMarkEffectKey = "FISH_GUIDE_CUBE_EFFECT";

    /// <summary>CFishingManager::PlaySplashEffect (@0x140cdcc70, fishingmanager.cpp:1272-1288): world position of the splash at
    /// cell * 150 + (0, 0, 150).</summary>
    public static Vector3 SplashPosition(int cellKey)
    {
        var (x, y, z) = CubeCell.Unpack(cellKey);
        return new Vector3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size + 150f);
    }

    /// <summary>CFishingManager::AddCubeMark (@0x140cdcaa0, fishingmanager.cpp:1254-1269): world position of the cube mark
    /// effect at cell * 150 + (0, 0, 149).</summary>
    public static Vector3 CubeMarkPosition(int cellKey)
    {
        var (x, y, z) = CubeCell.Unpack(cellKey);
        return new Vector3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size + 149f);
    }

    /// <summary>Unk_FishRecord (fishingmanager.cpp:467-490): tracks catch attempts, successes, and per-fish counts.</summary>
    public sealed class AttemptRecord
    {
        readonly Dictionary<uint, int> counts = new();
        public bool Disabled;
        public int TryCount { get; private set; }
        public int SuccessCount { get; private set; }
        public IReadOnlyDictionary<uint, int> Counts => counts;

        /// <summary>Unk_FishRecord::AddAttempt (@0x140cd8e70, fishingmanager.cpp:467-480).</summary>
        public void AddAttempt(uint fishId, bool success)
        {
            if (Disabled) return;
            TryCount++;
            if (!success) return;
            SuccessCount++;
            counts.TryGetValue(fishId, out int n);
            counts[fishId] = n + 1;
        }

        /// <summary>Unk_FishRecord::Reset (@0x140cd8f10, fishingmanager.cpp:483-489).</summary>
        public void Reset()
        {
            Disabled = false;
            TryCount = 0;
            SuccessCount = 0;
            counts.Clear();
        }
    }

    /// <summary>StateFishing (0x2d, statefishingdata.cpp:549) and StateFishingFloat (0x2e, :676) state ids.</summary>
    public const int StateFishingId = 0x2d, StateFishingFloatId = 0x2e;
    /// <summary>StateFishing sub-states (statefishingdata.cpp:205,314,370,406,410).</summary>
    public const int SubStart = 0x75, SubIdle = 0x76, SubBore = 0x77, SubReelIn = 0x78, SubEnd = 0x79;
    /// <summary>StateFishingFloat sub-states (statefishingdata.cpp:574,613-618).</summary>
    public const int FloatIdle = 0x7a, FloatFishing = 0x7b, FloatEnd = 0x7c;

    /// <summary>StateFishing::vfunc_9 (@0x140ddb010, statefishingdata.cpp:385-415): animation sequence name for a sub-state.</summary>
    public static string FishingAnim(int sub, bool boreAlt = true) => sub switch
    {
        SubStart => "Fishing_Start_A",
        SubIdle => "Fishing_Idle_A",
        SubBore => boreAlt ? "Fishing_Bore_A" : "Fishing_Bore_B",
        SubReelIn => "Fishing_Reel_In_A",
        SubEnd => "Fishing_End_A",
        _ => "",
    };

    /// <summary>StateFishingFloat::vfunc_9 (@0x140ddc240, statefishingdata.cpp:610-619): float guide sequence name.</summary>
    public static string FloatAnim(int sub) => sub switch
    {
        FloatIdle => "float_Idle_A",
        FloatFishing => "float_Fishing_A",
        FloatEnd => "float_End_A",
        _ => "",
    };

    /// <summary>
    /// CFishingGuideObject::FUN_1410a5690 (@0x1410a5690, cubecraft_1.cpp:1206-1233): builds the 4 Catmull-Rom spline control
    /// points between the player's "End_Point01" (<paramref name="rodTip"/>) and the float's "End_Point01"
    /// (<paramref name="floatTip"/>). Returns false while casting (<see cref="SubStart"/> 0x75, line hidden).
    /// </summary>
    public static bool BuildLineControlPoints(int pcSub, Vector3 rodTip, Vector3 floatTip,
        out Vector3 p0, out Vector3 p1, out Vector3 p2, out Vector3 p3)
    {
        if (pcSub == SubStart)
        {
            p0 = p1 = p2 = p3 = Vector3.Zero;
            return false;
        }
        var diff = floatTip - rodTip;
        bool slack = pcSub != SubReelIn && pcSub != SubEnd;
        p0 = slack ? new Vector3(floatTip.X, floatTip.Y, floatTip.Z - 2f * diff.Z) : rodTip;
        p1 = rodTip;
        p2 = floatTip;
        p3 = slack ? new Vector3(rodTip.X + 2f * diff.X, rodTip.Y + 2f * diff.Y, rodTip.Z) : floatTip;
        return true;
    }

    /// <summary>Evaluates a uniform Catmull-Rom spline segment between p1 and p2 at t in [0, 1] without allocation.</summary>
    public static Vector3 EvaluateLinePoint(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * ((2f * p1)
            + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    /// <summary>A tracked fishing guide object (CFishingGuideObject, type 1) for a local or remote PC.</summary>
    public sealed class GuideEntry
    {
        public long GuideId;
        public long OwnerUid;
        public Vector3 Position;
        public Vector3 Direction;
        public int SubState = FloatIdle;
        public bool Visible;
    }

    /// <summary>What <see cref="OnSequenceEnded"/> asks the host to run (StateFishing::EndOfSequence @0x140ddac60).</summary>
    public enum SequenceOutcome { None, ShowGuideAndCheckAuto, CheckAutoCast }

    /// <summary>
    /// CFishingManager::CanFishInCurrentState (@0x140cdc810, fishingmanager.cpp:1186-1220): StateIdle (1) except sub states
    /// 6..9, StateWalk (2), StateEmotion (0xb), StateEmotionIdle (0xf), or StateRide (0x21) with the ridee in state 1 or 2.
    /// </summary>
    public static bool CanFishInState(int stateId, int subStateId, int rideeStateId = 0)
    {
        if (stateId == 1) return subStateId is not (6 or 7 or 8 or 9);
        if (stateId is 2 or 0xb or 0xf) return true;
        if (stateId == 0x21) return rideeStateId is 1 or 2;
        return false;
    }

    /// <summary>
    /// CFishingManager::FUN_140cdd7b0 (@0x140cdd7b0, fishingmanager.cpp:1426-1483): searches the 7x7 cells around the player's
    /// cell (offset 75 cm down, then +/-75 cm on X/Y by sign) in the facing quadrant for an open-top Fluid (0x40) cube within
    /// 0..2 cells below kBase.z. <paramref name="cubeKindAt"/> returns the cube's <see cref="CubeTraits.Kind"/> or null when empty.
    /// </summary>
    public static bool HasFishingSpot(Vector3 pcPos, float rotZDeg, Func<(int X, int Y, int Z), int?> cubeKindAt)
    {
        if (cubeKindAt == null) return false;
        var at = new Vector3(pcPos.X, pcPos.Y, pcPos.Z - FloatDrop);
        var ahead = new Vector3(at.X > 0f ? FloatDrop : -FloatDrop, at.Y > 0f ? FloatDrop : -FloatDrop, 0f);
        var baseCell = CubeCell.Of(at + ahead);
        float rot = rotZDeg % 360f;
        if (rot < 0f) rot += 360f;
        bool sideAxis = (45f < rot && rot <= 135f) || (225f < rot && rot <= 315f);
        for (int i = 0; i < 7; i++)
        {
            for (int j = 0; j < 7; j++)
            {
                if (sideAxis) { if (j == 0 || j == 6) continue; }
                else { if (i == 0 || i == 6) continue; }

                if (!((rot <= 315f && 45f < rot) || j < 3)) continue;
                else if (!(rot <= 45f || 135f < rot || 3 < i)) continue;
                else if (!(rot <= 135f || 225f < rot || 3 < j)) continue;
                else if (!(rot <= 225f || 315f < rot || i < 3)) continue;

                int cx = baseCell.X - 3 + i;
                int cy = baseCell.Y - 3 + j;
                if (cubeKindAt((cx, cy, baseCell.Z + 1)) != null) continue;
                for (int n = 0; n < 3; n++)
                {
                    if (cubeKindAt((cx, cy, baseCell.Z - n)) is int kind)
                    {
                        if (kind == FluidCubeKind) return true;
                        break;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>
    /// CFishingManager::FUN_140cdae30 (@0x140cdae30, fishingmanager.cpp:792-831) cast prechecks in client order:
    /// no-fishing field (0xbe6), missing rod (0xbdf), state or standing ground check (0xbdd), fishing spot check (0xbde),
    /// dismount check when riding (0xbe4). Returns 0 when the cast may be sent.
    /// </summary>
    public static int CastPrecheckNotice(bool noFishingField, bool hasRod, bool stateAllows, bool groundAllows,
        bool hasSpot, bool riding, Func<bool> tryDismount)
    {
        if (noFishingField) return NoticeNoFishingField;
        if (!hasRod) return NoticeInvalidItem;
        if (!stateAllows || !groundAllows) return NoticeInvalidCube;
        if (!hasSpot) return NoticeNoWater;
        if (riding && (tryDismount == null || !tryDismount())) return NoticeRide;
        return 0;
    }

    readonly Dictionary<int, FishingMessage.Cube> cubes = new();
    readonly Dictionary<long, GuideEntry> guides = new();
    /// <summary>m_record (Unk_FishRecord, fishingmanager.cpp:467, :1422).</summary>
    public readonly AttemptRecord Record = new();
    public bool Fishing { get; private set; }
    public long RodUid { get; private set; }
    public int RodItemId { get; set; }
    /// <summary>CFishingManager::GetBaitId / SetBaitId (@0x140cdbe60 / @0x140cdbe40, fishingmanager.cpp:1072-1082).</summary>
    public int BaitId { get; set; }
    /// <summary>CFishingManager::GetAutoCount / SetAutoCount (@0x140cdbdd0 / @0x140cdbdf0, fishingmanager.cpp:1055-1068).</summary>
    public int AutoCount { get; set; }
    public bool Great { get; private set; }
    /// <summary>m_nBiteEnd: the server tick the bite ends at; 0 when none.</summary>
    public int BiteEnd { get; private set; }
    public bool AutoFishing { get; private set; }
    /// <summary>The own PC's StateFishing sub-state (0x75..0x79; 0 when not entered).</summary>
    public int PcSub { get; private set; }
    /// <summary>The own fishing guide's StateFishingFloat sub-state (0x7a..0x7c; 0 when no guide).</summary>
    public int GuideSub { get; private set; }
    /// <summary>StateFishing m_nAC: alternates between Fishing_Bore_A (true) and Fishing_Bore_B (false).</summary>
    public bool BoreAlt { get; private set; } = true;
    float boreElapsed;
    /// <summary>The own fishing guide's last position (the float), null while there is no guide.</summary>
    public Vector3? FloatPosition;

    public IReadOnlyDictionary<int, FishingMessage.Cube> Cubes => cubes;
    /// <summary>All active fishing guides (own and remote PCs) keyed by guide object id.</summary>
    public IReadOnlyDictionary<long, GuideEntry> Guides => guides;
    /// <summary>The guides as the concrete value collection: a per-frame <c>foreach</c> over it does not box its enumerator.</summary>
    public Dictionary<long, GuideEntry>.ValueCollection GuideValues => guides.Values;

    /// <summary>CFishingManager::FUN_140cdc9d0 (@0x140cdc9d0, fishingmanager.cpp:1237-1250): updates own PC and guide sub-states.</summary>
    public void SetSubStates(int pcSub, int guideSub)
    {
        if (pcSub != 0) PcSub = pcSub;
        if (guideSub != 0) GuideSub = guideSub;
        if (pcSub != SubIdle) boreElapsed = 0f;
    }

    /// <summary>StateFishing::vfunc_4 (@0x140dda570): enters fishing at sub 0x75 with the rod item id.</summary>
    public void EnterState(int rodItemId)
    {
        RodItemId = rodItemId;
        PcSub = SubStart;
        if (GuideSub == 0) GuideSub = FloatIdle;
        BoreAlt = true;
        boreElapsed = 0f;
    }

    /// <summary>StateFishing::vfunc_8 (@0x140ddaf00, statefishingdata.cpp:360-382): transitions 0x76 -> 0x77 after boreDurationSec.</summary>
    public bool TickBore(float dt, float boreDurationSec)
    {
        if (PcSub != SubIdle || boreDurationSec <= 0f) { boreElapsed = 0f; return false; }
        boreElapsed += dt;
        if (boreElapsed >= boreDurationSec)
        {
            PcSub = SubBore;
            boreElapsed = 0f;
            BoreAlt = !BoreAlt;
            return true;
        }
        return false;
    }

    /// <summary>StateFishing::EndOfSequence (@0x140ddac60, statefishingdata.cpp:304-357) for the local player.</summary>
    public SequenceOutcome OnSequenceEnded()
    {
        switch (PcSub)
        {
            case SubStart:
                PcSub = SubIdle;
                return SequenceOutcome.ShowGuideAndCheckAuto;
            case SubEnd:
                PcSub = SubIdle;
                GuideSub = FloatIdle;
                return SequenceOutcome.CheckAutoCast;
            case SubBore:
                PcSub = SubIdle;
                return SequenceOutcome.None;
            default:
                return SequenceOutcome.None;
        }
    }

    /// <summary>
    /// Tracks GuideObject type 1 (CFishingGuideObject) for all PCs (local and remote): Create registers the guide, Sync updates
    /// its position, Remove drops it. Returns true for any TypeFishing Create, and for Remove/Sync matching a tracked fishing guide.
    /// </summary>
    public bool ApplyGuide(GuideObjectMessage m, long ownCharacterId, out bool ownChanged)
    {
        ownChanged = false;
        switch (m)
        {
            case GuideObjectMessage.Create c when c.Type == GuideObjectMessage.TypeFishing:
            {
                var pos = new Vector3(c.Position.X, c.Position.Y, c.Position.Z);
                var dir = new Vector3(c.Direction.X, c.Direction.Y, c.Direction.Z);
                var entry = new GuideEntry { GuideId = c.GuideId, OwnerUid = c.OwnerUid, Position = pos, Direction = dir, SubState = FloatIdle };
                guides[c.GuideId] = entry;
                if (c.OwnerUid == ownCharacterId)
                {
                    FloatPosition = pos;
                    GuideSub = FloatIdle;
                    ownChanged = true;
                }
                return true;
            }
            case GuideObjectMessage.Remove rm when guides.TryGetValue(rm.GuideId, out var removed):
            {
                guides.Remove(rm.GuideId);
                if (removed.OwnerUid == ownCharacterId)
                {
                    FloatPosition = null;
                    GuideSub = 0;
                    ownChanged = true;
                }
                return true;
            }
            case GuideObjectMessage.Sync sy when guides.TryGetValue(sy.GuideId, out var synced) && sy.Records.Count > 0:
            {
                var last = sy.Records[^1];
                var pos = new Vector3(last.Position.X, last.Position.Y, last.Position.Z);
                synced.Position = pos;
                if (last.SubState != 0) synced.SubState = last.SubState;
                if (synced.OwnerUid == ownCharacterId)
                {
                    FloatPosition = pos;
                    ownChanged = true;
                }
                return true;
            }
        }
        return false;
    }

    /// <summary>Clears all tracked guides (field unload).</summary>
    public void ClearGuides() => guides.Clear();

    /// <summary>Finds the active fishing guide for an owner character uid, or null.</summary>
    public GuideEntry FindGuideByOwner(long ownerUid)
    {
        foreach (var g in guides.Values)
            if (g.OwnerUid == ownerUid) return g;
        return null;
    }

    /// <summary>The cell key of a point: the cube map's (FUN_1408a13d0, <see cref="CubeCell.Key(Vector3)"/>).</summary>
    public static int CellKey(Vector3 p) => CubeCell.Key(p);

    /// <summary>FUN_140cdc950 (@0x140cdc950): the cell key of the own guide's float; 0 without a guide.</summary>
    public int FloatCell => FloatPosition is { } p ? CellKey(p - new Vector3(0, 0, FloatDrop)) : 0;

    /// <summary>The float's steering speed: StateFishingFloat::vfunc_3 (@0x140ddbff0, statefishingdata.cpp:583-595) steps by
    /// FUN_141671920()->m_f8, the guide's m_unk_180.m_z = 3.5 (CGuideObject ctor, cubecraft_1.cpp:347), in m/s as the pc's
    /// run speed: 350 units a second.</summary>
    public const float FloatSpeed = 350f;
    /// <summary>FUN_140ddc4b0 (@0x140ddc4b0, statefishingdata.cpp:635-672): the probe starts 30 units ahead of the float, 150
    /// above the owner's feet, straight down on groups 0x301; a water hit lifts the float 55 above it; the float's own cell
    /// is taken 5 above its feet.</summary>
    public const float FloatProbeAhead = 30f, FloatProbeUp = 150f, FloatSurfaceLift = 55f, FloatFootLift = 5f;
    public const uint FloatProbeGroups = 0x301;
    /// <summary>The collision group kind (entity property 0xada5c5d2) a probe hit must have: 8, the water group.</summary>
    public const int FloatWaterKind = 8;

    /// <summary>StateFishingFloat::GetGridCell (@0x140ddc3c0, statefishingdata.cpp:617-624): the point moved 75 toward the
    /// sign of its x and y, then FUN_1408a1430 (<see cref="CubeCell.Of"/>): the cube whose centre is nearest.</summary>
    public static (int X, int Y, int Z) FloatGridCell(Vector3 p)
        => CubeCell.Of(new Vector3(p.X + (p.X > 0f ? 75f : -75f), p.Y + (p.Y > 0f ? 75f : -75f), p.Z));

    /// <summary>FUN_140ddc4b0 (:648-652): the probe ray's start for a step of the float at <paramref name="floatPos"/> in the
    /// unit direction <paramref name="dir"/>; <paramref name="ownerZ"/> is the owner pc's feet height.</summary>
    public static Vector3 FloatProbeOrigin(Vector3 floatPos, Vector3 dir, float ownerZ)
        => new(floatPos.X + dir.X * FloatProbeAhead, floatPos.Y + dir.Y * FloatProbeAhead, ownerZ + FloatProbeUp);

    /// <summary>
    /// FUN_140ddc4b0 (@0x140ddc4b0, statefishingdata.cpp:635-672) after its ray: a miss refuses the step; a hit on nothing with
    /// an entity allows it; an entity hit needs the water kind (<see cref="FloatWaterKind"/>) and a fishing cube (FindCube) at
    /// the hit's <see cref="FloatGridCell"/>, else refuses; when the float's cell height (its feet + 5) differs from the
    /// hit's + 55, <paramref name="place"/> is that lifted point (vfunc_19, the float set on the water's height). The zero
    /// direction (:637) and a guide whose owner is not the local pc (:641-643) are the caller's: both allow the step.
    /// </summary>
    public bool FloatProbeAllows(Vector3 floatPos, bool hit, bool hitEntity, int hitKind, Vector3 hitPoint, out Vector3? place)
    {
        place = null;
        if (!hit) return false;
        if (!hitEntity) return true;
        if (hitKind != FloatWaterKind) return false;
        var lifted = new Vector3(hitPoint.X, hitPoint.Y, hitPoint.Z + FloatSurfaceLift);
        var cell = FloatGridCell(hitPoint);
        if (!cubes.ContainsKey(CubeCell.Key(cell.X, cell.Y, cell.Z))) return false;
        if (FloatGridCell(new Vector3(floatPos.X, floatPos.Y, floatPos.Z + FloatFootLift)).Z != FloatGridCell(lifted).Z) place = lifted;
        return true;
    }

    /// <summary>The own float's new point after a step or a place: <see cref="FloatPosition"/> and its guide entry.</summary>
    public void MoveOwnFloat(long ownCharacterId, Vector3 pos)
    {
        FloatPosition = pos;
        if (FindGuideByOwner(ownCharacterId) is { } g) g.Position = pos;
    }

    /// <summary>The fish line's wait timer (Unk_FishLine, fishingmanager.cpp:292, :361) and the result timer (:1384).</summary>
    public const int WaitTimerMs = 1000, ResultTimerMs = 2000;

    /// <summary>
    /// FishingAction::vfunc_1 (FUN_140cdb250 @0x140cdb250, fishingmanager.cpp:867-889): a cube with a fish at the float's cell,
    /// the result timer not running, no bite pending, PC sub-state in 0x76/0x77, guide sub-state 0x7a, and the float's wait
    /// timer expired. When <see cref="PcSub"/> / <see cref="GuideSub"/> are 0 (state machine not entered), defaults to idle.
    /// </summary>
    public bool CanCast(long nowMs, long waitStart, long resultStart) =>
        CanCast(nowMs, waitStart, resultStart, PcSub == 0 ? SubIdle : PcSub, GuideSub == 0 ? FloatIdle : GuideSub);

    /// <summary>CFishingManager::OnNotifyChangeBuff (@0x140cdacb0, fishingmanager.cpp:764-779): the auto fishing effect (level 1 of its
    /// data has eventBuffType 1) came while the player fishes and no bite runs (FUN_140cdbb90, :1025): the line goes out.</summary>
    public bool CastsOnBuff(uint eventBuffType) => eventBuffType == 1 && Fishing && BiteEnd == 0;

    /// <summary>FUN_140cdb250 (@0x140cdb250, :867-889) with explicit PC and guide sub-states (requires pcSub 0x76/0x77 and guideSub 0x7a).</summary>
    public bool CanCast(long nowMs, long waitStart, long resultStart, int pcSub, int guideSub) =>
        Fishing && FloatPosition != null && waitStart != 0 && cubes.TryGetValue(FloatCell, out var c) && c.FishId != 0
        && !(resultStart != 0 && nowMs - resultStart < ResultTimerMs) && BiteEnd == 0
        && (pcSub == SubIdle || pcSub == SubBore) && guideSub == FloatIdle
        && nowMs - waitStart >= WaitTimerMs;

    /// <summary>
    /// CFishingManager::CanUseBait (@0x140cdbbd0, fishingmanager.cpp:1033-1052): local player present, item not expired,
    /// PCBang/VIP/Wedding limits satisfied, level and job allowed.
    /// </summary>
    public static bool CanUseBait(bool hasPlayer, bool notExpired, bool isPcBangItem, bool playerPcBang,
        bool isVipItem, bool playerVip, bool hasWeddingLimit, bool playerMarried, bool levelOk, bool jobOk)
    {
        if (!hasPlayer || !notExpired) return false;
        if (isPcBangItem && !playerPcBang) return false;
        if (isVipItem && !playerVip) return false;
        if (hasWeddingLimit && !playerMarried) return false;
        return levelOk && jobOk;
    }

    /// <summary>
    /// CFishingManager::FUN_140cdbe80 (@0x140cdbe80, fishingmanager.cpp:1086-1099): returns the first additional buff id of
    /// the current bait item's skill, or 0 when no bait/data/skill/additional exists.
    /// </summary>
    public static int BaitBuffId(int baitId, Func<int, Items.ItemData> itemData, Func<int, int, int> firstSkillAdditionalId)
    {
        if (baitId == 0 || itemData == null || firstSkillAdditionalId == null) return 0;
        var data = itemData(baitId);
        if (data == null || data.SkillId == 0) return 0;
        return firstSkillAdditionalId(data.SkillId, data.SkillLevel);
    }

    /// <summary>
    /// CFishingManager::Update (:985-995): every 1000 ms while fishing and auto-fishing with a bait selected, returns true
    /// when the player does not currently have the bait's buff active.
    /// </summary>
    public bool ShouldAutoUseBait(long nowMs, ref long lastCheckMs, bool hasBaitBuff)
    {
        if (lastCheckMs != 0 && nowMs - lastCheckMs < 1000) return false;
        lastCheckMs = nowMs;
        return Fishing && AutoFishing && BaitId != 0 && !hasBaitBuff;
    }

    /// <summary>
    /// CFishingManager::Update (fishingmanager.cpp:985-995) once its 1000 ms tick passes: the bait's buff (FUN_140cdbe80,
    /// <see cref="BaitBuffId"/>) is asked of the own list first (AdditionalCliList::FUN_140970020(nBuff, 0, 0, 1),
    /// <paramref name="buffOn"/>); while it is on nothing else is looked up and 0 comes back. Else the skill of the bait's data,
    /// which FUN_14092f4e0 is given once the bag holds the bait (FUN_140a5e2e0) and CanUseBait passes (the caller's steps).
    /// A buff id of 0 is asked like any other (no effect has it), so a bait without a skill gives 0 and nothing is used.
    /// </summary>
    public static int AutoBaitSkill(int baitId, Func<int, Items.ItemData> itemData, Func<int, int, int> firstSkillAdditionalId, Func<uint, bool> buffOn)
    {
        int buff = BaitBuffId(baitId, itemData, firstSkillAdditionalId);
        if (buffOn != null && buffOn((uint)buff)) return 0;
        return baitId != 0 && itemData?.Invoke(baitId) is { } d ? d.SkillId : 0;
    }

    /// <summary>
    /// FUN_140cdd030 (fishingmanager.cpp:1323-1327): the auto count was above 0 when the last end came, so its
    /// s_msg_autofishing_extend_cancel notice shows (the client asks m_nAutoCount before it zeroes it).
    /// </summary>
    public bool LastStopCancelledAutoExtend { get; private set; }

    /// <summary>FUN_140cdd030 (@0x140cdd030) as far as the state goes: not fishing, the bite, rod, auto count and sub-states forgotten.</summary>
    public void End()
    {
        LastStopCancelledAutoExtend = AutoCount > 0;
        Fishing = false;
        RodUid = 0;
        RodItemId = 0;
        AutoCount = 0;
        Great = false;
        BiteEnd = 0;
        AutoFishing = false;
        PcSub = 0;
        GuideSub = 0;
        boreElapsed = 0f;
    }

    /// <summary>The state a mode changes: 0 starts fishing with the rod (FUN_140cdce70 :Fishing = true, no bite), 1 ends, 4 fills the cubes
    /// (not appended: replaced), 7 clears the flag (the list is the book's), 8 keeps the auto flag and ends the bite, 9 the bite, 10 the auto flag.</summary>
    public void Apply(FishingMessage m)
    {
        switch (m)
        {
            case FishingMessage.Prepare p:
                Fishing = true;
                BiteEnd = 0;
                Great = false;
                RodUid = p.RodUid;
                break;
            case FishingMessage.Stop:
                End();
                break;
            case FishingMessage.List:
                Fishing = false;
                break;
            case FishingMessage.Cubes c:
                if (!c.Append) cubes.Clear();
                foreach (var cube in c.Items) cubes[cube.Id] = cube;
                break;
            case FishingMessage.Bite b:
                Great = b.Great;
                BiteEnd = b.EndTick;
                break;
            case FishingMessage.Result r:
                AutoFishing = r.Auto;
                BiteEnd = 0;       // OnFishingResult (:1384-1386)
                Great = false;
                Record.AddAttempt(r.FishId, r.Success);   // OnFishingResult (:1422)
                break;
            case FishingMessage.AutoFishing a:
                AutoFishing = a.On;
                break;
        }
    }

    /// <summary>What Update asks for.</summary>
    public enum Step { None, OpenFloat, BiteMissed, StopFishing }

    /// <summary>
    /// Update (:928): a bite whose end has passed (BiteEnd below the server tick): without a cube at the float's cell nothing happens (and the
    /// bite stays); a great bite opens the float game over that cube (<paramref name="cube"/>), another sends mode 8 with 1
    /// (<see cref="Step.BiteMissed"/>); both end the bite. Then a rod that left the bag stops fishing (mode 1). The bite step comes first and
    /// the rod check is made again by the next call.
    /// </summary>
    public Step Tick(int serverTick, bool rodStillThere, out FishingMessage.Cube cube)
    {
        cube = default;
        if (BiteEnd != 0 && BiteEnd < serverTick)
        {
            if (!cubes.TryGetValue(FloatCell, out cube)) return Step.None;
            BiteEnd = 0;
            return Great ? Step.OpenFloat : Step.BiteMissed;
        }
        if (RodUid != 0 && !rodStillThere) return Step.StopFishing;
        return Step.None;
    }
}
