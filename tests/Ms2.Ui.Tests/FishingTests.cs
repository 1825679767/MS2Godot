using System.Numerics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CFishingManager's state (fishingmanager.cpp: the packet modes of FUN_140cd9840 @0x140cd9840, Update @0x140cdb920 :928, the cell key of
/// FUN_140cd85e0) and UIFishingFloatDialog (0x4ee7, uifishingfloatdialog.cpp @0x140f43f20 / 0x140f44180 / 0x140f44280) over the real movie.
/// </summary>
[DataFixture]
public class FishingTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    [Test]
    public void TheErrorCodesMapToTheCommonStrings()
    {
        var expected = new Dictionary<int, int> { [5] = 0xbdd, [1] = 0xbde, [2] = 0xbdf, [3] = 0xbe0, [4] = 0xbe1, [9] = 0xbe2, [6] = 0xbe3, [7] = 0xbe5, [8] = 0xbe6 };
        foreach (var (code, id) in expected) Assert.That(FishingState.ErrorStringId(code), Is.EqualTo(id), "code " + code);
        Assert.That(FishingState.ErrorStringId(0), Is.EqualTo(0));
        Assert.That(FishingState.ErrorStringId(10), Is.EqualTo(0));
    }

    [Test]
    public void TheCellKeyPacksTheLowBytesOfThe150Grid()
    {
        Assert.That(FishingState.CellKey(new Vector3(150, 300, 450)), Is.EqualTo(1 | (2 << 8) | (3 << 16)));
        Assert.That(FishingState.CellKey(new Vector3(-150, 0, 0)), Is.EqualTo(0xff), "(int)(-1) keeps the low byte");
        var s = new FishingState { FloatPosition = new Vector3(160, 310, 525) };
        Assert.That(s.FloatCell, Is.EqualTo(FishingState.CellKey(new Vector3(160, 310, 450))), "the point 75 below the float");
        Assert.That(new FishingState().FloatCell, Is.EqualTo(0));
    }

    [Test]
    public void TheAutoFishingEffectSendsTheLineOutWhileNoBiteRuns()
    {
        var s = new FishingState();
        Assert.That(s.CastsOnBuff(1), Is.False, "not fishing");
        s.Apply(new FishingMessage.Prepare(77));
        Assert.That(s.CastsOnBuff(1), Is.True);
        Assert.That(s.CastsOnBuff(0) || s.CastsOnBuff(3), Is.False, "another effect");
        s.Apply(new FishingMessage.Bite(false, 500));
        Assert.That(s.CastsOnBuff(1), Is.False, "a bite runs");
    }

    [Test]
    [GameData]
    public void TheDataHasEffectsThatSendTheLineOut()
    {
        // eventBuffType 1 of an additional effect's BasicProperty: the auto fishing effects
        var t = Tables();
        var ids = new SortedSet<uint>();
        foreach (var n in packs.List("Xml"))
        {
            bool gms2 = n.StartsWith(Skills.AdditionalTable.Gms2Folder, StringComparison.OrdinalIgnoreCase);
            if (!gms2 && !n.StartsWith("additional/", StringComparison.OrdinalIgnoreCase)) continue;
            string text = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n));
            if (!text.Contains("eventBuffType=\"1\"", StringComparison.OrdinalIgnoreCase)) continue;
            if (gms2) { if (uint.TryParse(Path.GetFileNameWithoutExtension(n), out uint id)) ids.Add(id); }
            else foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "<additional\\b[^>]*?\\bid=\"(\\d+)\""))
                    ids.Add(uint.Parse(m.Groups[1].Value));
        }
        var rows = ids.Where(i => t.Additional.GetAdditional(i)?.Levels.Any(l => l.EventBuffType == 1) == true).ToList();
        TestContext.Progress.WriteLine($"auto fishing effects in {DataSets.Name}: {string.Join(", ", rows)}");
        Assert.That(rows, Is.Not.Empty);
    }

    [Test]
    public void PrepareStartsAndStopEndsTheFishing()
    {
        var s = new FishingState();
        s.Apply(new FishingMessage.Prepare(77));
        Assert.That((s.Fishing, s.RodUid, s.BiteEnd, s.Great), Is.EqualTo((true, 77L, 0, false)));
        s.Apply(new FishingMessage.Bite(true, 500));
        Assert.That((s.Great, s.BiteEnd), Is.EqualTo((true, 500)));
        s.Apply(new FishingMessage.Stop());
        Assert.That((s.Fishing, s.RodUid, s.BiteEnd, s.Great), Is.EqualTo((false, 0L, 0, false)));
    }

    [Test]
    public void CubesAreReplacedUnlessAppended()
    {
        var s = new FishingState();
        var a = new FishingMessage.Cube(1, 10, 20, 30, 1);
        var b = new FishingMessage.Cube(2, 11, 21, 31, 2);
        s.Apply(new FishingMessage.Cubes(false, new[] { a }));
        s.Apply(new FishingMessage.Cubes(true, new[] { b }));
        Assert.That(s.Cubes.Keys, Is.EquivalentTo(new[] { 1, 2 }));
        s.Apply(new FishingMessage.Cubes(false, new[] { b }));
        Assert.That(s.Cubes.Keys, Is.EquivalentTo(new[] { 2 }));
    }

    static FishingState Biting(bool great, out int cell)
    {
        var s = new FishingState { FloatPosition = new Vector3(300, 450, 600) };
        cell = s.FloatCell;
        s.Apply(new FishingMessage.Prepare(5));
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(cell, 20000001, 33, 10, 3) }));
        s.Apply(new FishingMessage.Bite(great, 1000));
        return s;
    }

    [Test]
    public void ABiteOpensTheFloatGameOnlyOnceItsEndPassedAndWithACubeAtTheFloat()
    {
        var s = Biting(true, out int cell);
        Assert.That(s.Tick(1000, true, out _), Is.EqualTo(FishingState.Step.None), "not before the end passed");
        Assert.That(s.Tick(1001, true, out var cube), Is.EqualTo(FishingState.Step.OpenFloat));
        Assert.That((cube.Id, cube.FishId, cube.Rank), Is.EqualTo((cell, 20000001, (ushort)3)));
        Assert.That(s.BiteEnd, Is.EqualTo(0), "the bite is over");
        Assert.That(s.Tick(1002, true, out _), Is.EqualTo(FishingState.Step.None));
    }

    [Test]
    public void ABiteWithoutACubeAtTheFloatStaysUntilOneArrives()
    {
        var s = new FishingState { FloatPosition = new Vector3(300, 450, 600) };
        s.Apply(new FishingMessage.Prepare(5));
        s.Apply(new FishingMessage.Bite(true, 10));
        Assert.That(s.Tick(99, true, out _), Is.EqualTo(FishingState.Step.None));
        Assert.That(s.BiteEnd, Is.EqualTo(10), "kept");
        s.Apply(new FishingMessage.Cubes(true, new[] { new FishingMessage.Cube(s.FloatCell, 1, 2, 3, 1) }));
        Assert.That(s.Tick(99, true, out _), Is.EqualTo(FishingState.Step.OpenFloat));
    }

    [Test]
    public void ANonGreatBiteIsMissed()
    {
        var s = Biting(false, out _);
        Assert.That(s.Tick(2000, true, out _), Is.EqualTo(FishingState.Step.BiteMissed));
    }

    [Test]
    public void AResultEndsTheBite()
    {
        // OnFishingResult (:1384-1386): m_nBiteEnd = 0, m_bGreat = 0; a bite answered by a result opens no float game later
        var s = Biting(true, out _);
        s.Apply(new FishingMessage.Result(20000001, 33, true, false, null));
        Assert.That(s.BiteEnd, Is.EqualTo(0));
        Assert.That(s.Great, Is.False);
        Assert.That(s.Tick(2000, true, out _), Is.EqualTo(FishingState.Step.None));
    }

    [Test]
    public void TheLargestSizeClassHasNoUpperBound()
    {
        // CFishData::IsLargestSizeClass (fishsimultedata.cpp:133) tests only the class's minimum; GetSizeClass gives 4 past d*10
        var f = FishData.Load(new System.Xml.Linq.XElement("fish", new System.Xml.Linq.XAttribute("id", 1),
            new System.Xml.Linq.XAttribute("smallSize", "10-20"), new System.Xml.Linq.XAttribute("bigSize", "30-40")));
        Assert.That(f.IsLargestSizeClass(39), Is.False);
        Assert.That(f.IsLargestSizeClass(40), Is.True);
        Assert.That(f.IsLargestSizeClass(400), Is.True);
        Assert.That(f.GetSizeClass(401), Is.EqualTo(4));
        Assert.That(f.IsLargestSizeClass(401), Is.True, "past the class's maximum");
    }

    [Test]
    [GameData]
    public void TheBiteTextListsAreTheCommonStringsOfTheConstants()
    {
        // fishingStartCastingBarText / fishingStartBalloonText (FUN_140cdd1f0 picks one of each) and the float game's
        // fishFightingCastingBarText / fishFightingBalloonText: the tables set them as key0, key1, ...
        var t = Tables();
        Assert.That(t.FishStartCastingBarText, Is.Not.Empty);
        Assert.That(t.FishStartBalloonText, Is.Not.Empty);
        Assert.That(t.FishFightingCastingBarText, Is.Not.Empty);
        Assert.That(t.FishFightingBalloonText, Is.Not.Empty);
        foreach (var k in t.FishStartCastingBarText.Concat(t.FishStartBalloonText).Concat(t.FishFightingCastingBarText).Concat(t.FishFightingBalloonText))
            Assert.That(t.Common(k), Is.Not.Null.And.Not.Empty, k);
    }

    [Test]
    public void AListConstantIsItsNumberedKeysUpToTheFirstGap()
    {
        // Values<T>::Define (unit_1402ab440_constantsblocks.cpp:366): key0, key1, ... until one is missing
        var k = new Ms2.Formats.World.ClientConstants(new Dictionary<string, string>
        {
            ["textA0"] = "a", ["textA1"] = "b", ["textA3"] = "d", ["textB"] = "x",
        });
        Assert.That(k.Strings("textA"), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(k.Strings("textB"), Is.Empty);
    }

    [Test]
    public void ARodThatLeftTheBagStopsTheFishing()
    {
        var s = new FishingState();
        s.Apply(new FishingMessage.Prepare(5));
        Assert.That(s.Tick(1, true, out _), Is.EqualTo(FishingState.Step.None));
        Assert.That(s.Tick(1, false, out _), Is.EqualTo(FishingState.Step.StopFishing));
    }

    sealed class Rig
    {
        public readonly FishingFloatDialogController C = new();
        public readonly UiModel Model = new(Tables()) { HasLocalPlayer = true };
        public readonly List<string> Sounds = new();
        public readonly List<(int Index, bool On)> Loops = new();
        public int Fails;
        public UiHost Host;
        public Runtime RT;

        public Rig()
        {
            C.ActionKeyName = (a, k) => $"key{a:x}/{k}";
            C.FailMinigame = () => Fails++;
            C.PlaySystemSound += Sounds.Add;
            C.LoopSound += (i, on) => Loops.Add((i, on));
        }

        public void Load()
        {
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            RT = rt;
            p.StageW = 1920; p.StageH = 1080;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, C.Movie + " load: " + string.Join("; ", rt.Errors));
            Player = p;
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Player Player;
    }

    [Test]
    [GameData]
    public void TheLoadStartsTheActionLoopAndPlaysThePopupSound()
    {
        var r = new Rig();
        r.Load();
        Assert.That(r.Sounds, Is.EqualTo(new[] { FishingFloatDialogController.ActionPopupSound }));
        Assert.That(r.Loops, Is.EqualTo(new[] { (0, true) }));
        Assert.That(r.C.LoopPlaying(0), Is.True);
        Assert.That(r.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheActionKeyRunsTheMoviesPressAndReleaseHandlers()
    {
        var r = new Rig();
        Assert.That(r.C.ActionKeyEvent(true), Is.False, "no movie yet: the key is not taken");
        r.Load();
        Assert.That(r.C.ActionKeyEvent(true), Is.True);
        Assert.That(r.C.ActionKeyEvent(false), Is.True);
        Assert.That(r.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OnFloatOutAndInSwapTheRedAndBlueLoops()
    {
        var r = new Rig();
        r.Load();
        r.Loops.Clear();
        r.C.OnCallback("onFloatOut", Array.Empty<object>());
        Assert.That(r.Loops, Is.EqualTo(new[] { (1, true) }));
        r.C.OnCallback("onFloatIn", Array.Empty<object>());
        Assert.That(r.Loops, Is.EqualTo(new[] { (1, true), (1, false), (2, true) }));
        Assert.That(r.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OnFloatTouchDownFailsTheGameClosesAndStopsEveryLoop()
    {
        var r = new Rig();
        r.Load();
        r.C.OnCallback("onFloatOut", Array.Empty<object>());
        r.Sounds.Clear();
        r.C.OnCallback("onFloatTouchDown", Array.Empty<object>());
        Assert.That(r.Fails, Is.EqualTo(1));
        for (int i = 0; i < 120 && !r.C.IsClosed; i++) r.Player.Tick();      // the close tween
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(r.Sounds, Is.EqualTo(new[] { FishingFloatDialogController.ActionFailSound }));
        for (int i = 0; i < 3; i++) Assert.That(r.C.LoopPlaying(i), Is.False, "loop " + i);
    }

    /// <summary>FishingAction::vfunc_1 (FUN_140cdb250): a fish cube at the float, the wait timer over, no result timer, no bite.</summary>
    [Test]
    public void TheCastKeyAppliesOnlyWithAFishCubeAndTheTimersOver()
    {
        var s = new FishingState { FloatPosition = new Vector3(300, 450, 600) };
        int cell = s.FloatCell;
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "not fishing");
        s.Apply(new FishingMessage.Prepare(5));
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "no cube at the float");
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(cell, 0, 0, 0, 0) }));
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "a cube without a fish");
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(cell, 20000001, 33, 10, 3) }));
        Assert.That(s.CanCast(1999, 1000, 0), Is.False, "the float's wait timer (1000 ms) runs");
        Assert.That(s.CanCast(2000, 0, 0), Is.False, "no float down yet");
        Assert.That(s.CanCast(2000, 1000, 0), Is.True);
        Assert.That(s.CanCast(2500, 1000, 1000), Is.False, "the result timer (2000 ms) runs");
        Assert.That(s.CanCast(3000, 1000, 1000), Is.True);
        s.Apply(new FishingMessage.Bite(true, 9000));
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "a bite is pending");
    }

    [Test]
    public void TheFishingMapHoldsOnlyTheFishingAction()
    {
        Assert.That(ActionKeyPoll.PickFishing(true), Is.EqualTo(ActionKeyTarget.Fishing));
        Assert.That(ActionKeyPoll.PickFishing(false), Is.EqualTo(ActionKeyTarget.None));
        var p = new ActionKeyPoll { Current = ActionKeyTarget.Fishing };
        Assert.That(p.InActiveMap(cubeMode: false, fishingMap: true), Is.True);
        Assert.That(p.InActiveMap(cubeMode: false), Is.False, "the normal map has no fishing action");
        Assert.That(p.InActiveMap(cubeMode: true, fishingMap: true), Is.False);
        p.Current = ActionKeyTarget.Talk;
        Assert.That(p.InActiveMap(cubeMode: false, fishingMap: true), Is.False, "the fishing map has no talk");
        Assert.That(p.InActiveMap(cubeMode: false), Is.True);
    }

    [Test]
    [GameData]
    public void GetResultIsFalseWithoutTheMovie()
        => Assert.That(new FishingFloatDialogController().GetResult(), Is.False);

    [Test]
    public void CastPrecheckFollowsClientOrderAndChecksStateSpotAndDismount()
    {
        // CanFishInCurrentState (@0x140cdc810, fishingmanager.cpp:1186-1220)
        Assert.That(FishingState.CanFishInState(1, 1), Is.True);
        foreach (int sub in new[] { 6, 7, 8, 9 })
            Assert.That(FishingState.CanFishInState(1, sub), Is.False, $"idle sub {sub} blocked");
        Assert.That(FishingState.CanFishInState(2, 0), Is.True);
        Assert.That(FishingState.CanFishInState(0xb, 0), Is.True);
        Assert.That(FishingState.CanFishInState(0xf, 0), Is.True);
        Assert.That(FishingState.CanFishInState(0x21, 0, rideeStateId: 1), Is.True);
        Assert.That(FishingState.CanFishInState(0x21, 0, rideeStateId: 2), Is.True);
        Assert.That(FishingState.CanFishInState(0x21, 0, rideeStateId: 6), Is.False);
        Assert.That(FishingState.CanFishInState(6, 0), Is.False, "jumping blocked");

        // CastPrecheckNotice order (FUN_140cdae30 @0x140cdae30, fishingmanager.cpp:792-831)
        int dismountCalls = 0;
        Func<bool> okDismount = () => { dismountCalls++; return true; };
        Func<bool> failDismount = () => { dismountCalls++; return false; };
        Assert.That(FishingState.CastPrecheckNotice(true, false, false, false, false, true, okDismount), Is.EqualTo(FishingState.NoticeNoFishingField));
        Assert.That(FishingState.CastPrecheckNotice(false, false, false, false, false, true, okDismount), Is.EqualTo(FishingState.NoticeInvalidItem));
        Assert.That(FishingState.CastPrecheckNotice(false, true, false, true, false, true, okDismount), Is.EqualTo(FishingState.NoticeInvalidCube));
        Assert.That(FishingState.CastPrecheckNotice(false, true, true, false, false, true, okDismount), Is.EqualTo(FishingState.NoticeInvalidCube));
        Assert.That(FishingState.CastPrecheckNotice(false, true, true, true, false, true, okDismount), Is.EqualTo(FishingState.NoticeNoWater));
        Assert.That(dismountCalls, Is.EqualTo(0), "dismount runs only after spot check");
        Assert.That(FishingState.CastPrecheckNotice(false, true, true, true, true, true, failDismount), Is.EqualTo(FishingState.NoticeRide));
        Assert.That(dismountCalls, Is.EqualTo(1));
        Assert.That(FishingState.CastPrecheckNotice(false, true, true, true, true, true, okDismount), Is.EqualTo(0));
        Assert.That(dismountCalls, Is.EqualTo(2));
        Assert.That(FishingState.CastPrecheckNotice(false, true, true, true, true, false, failDismount), Is.EqualTo(0));
    }

    [Test]
    public void HasFishingSpotChecksFacingQuadrantOpenTopAndFluidDepth()
    {
        // Player at (150, 150, 300): kAt = (150, 150, 225), kAhead = (75, 75, 0) -> kBase = (1, 1, 1)
        var pos = new Vector3(150f, 150f, 300f);
        // Facing +X (rotZ = 90): checks i in 4..6 (cx = 2..4), j in 1..5 (cy = -1..3)
        Assert.That(FishingState.HasFishingSpot(pos, 90f, c => c == (2, 1, 1) ? FishingState.FluidCubeKind : null), Is.True);
        Assert.That(FishingState.HasFishingSpot(pos, 270f, c => c == (2, 1, 1) ? FishingState.FluidCubeKind : null), Is.False, "water behind player");
        // Blocked top cell (z + 1) hides the fluid cube below
        Assert.That(FishingState.HasFishingSpot(pos, 90f, c => c == (2, 1, 2) ? 1 : c == (2, 1, 1) ? FishingState.FluidCubeKind : null), Is.False);
        // Non-fluid cube above fluid cube stops vertical scan
        Assert.That(FishingState.HasFishingSpot(pos, 90f, c => c == (2, 1, 1) ? 1 : c == (2, 1, 0) ? FishingState.FluidCubeKind : null), Is.False);
        // Fluid cube 2 cells down (n = 2) with air above succeeds; 3 cells down fails
        Assert.That(FishingState.HasFishingSpot(pos, 90f, c => c == (2, 1, -1) ? FishingState.FluidCubeKind : null), Is.True);
        Assert.That(FishingState.HasFishingSpot(pos, 90f, c => c == (2, 1, -2) ? FishingState.FluidCubeKind : null), Is.False);
        // Negative rotZ wraps cleanly: -90 == 270 (-X: cx in -2..0)
        Assert.That(FishingState.HasFishingSpot(pos, -90f, c => c == (0, 1, 1) ? FishingState.FluidCubeKind : null), Is.True);
        // Facing -Y (0 deg: cy in -2..0) and +Y (180 deg: cy in 2..4)
        Assert.That(FishingState.HasFishingSpot(pos, 0f, c => c == (1, 0, 1) ? FishingState.FluidCubeKind : null), Is.True);
        Assert.That(FishingState.HasFishingSpot(pos, 180f, c => c == (1, 2, 1) ? FishingState.FluidCubeKind : null), Is.True);
    }

    [Test]
    public void StateFishingSubStatesAnimationsGuidesLineAndZeroAllocTick()
    {
        // Animations (StateFishing::vfunc_9 @0x140ddb010, StateFishingFloat::vfunc_9 @0x140ddc240)
        Assert.That(FishingState.FishingAnim(FishingState.SubStart), Is.EqualTo("Fishing_Start_A"));
        Assert.That(FishingState.FishingAnim(FishingState.SubIdle), Is.EqualTo("Fishing_Idle_A"));
        Assert.That(FishingState.FishingAnim(FishingState.SubBore, true), Is.EqualTo("Fishing_Bore_A"));
        Assert.That(FishingState.FishingAnim(FishingState.SubBore, false), Is.EqualTo("Fishing_Bore_B"));
        Assert.That(FishingState.FishingAnim(FishingState.SubReelIn), Is.EqualTo("Fishing_Reel_In_A"));
        Assert.That(FishingState.FishingAnim(FishingState.SubEnd), Is.EqualTo("Fishing_End_A"));
        Assert.That(FishingState.FloatAnim(FishingState.FloatIdle), Is.EqualTo("float_Idle_A"));
        Assert.That(FishingState.FloatAnim(FishingState.FloatFishing), Is.EqualTo("float_Fishing_A"));
        Assert.That(FishingState.FloatAnim(FishingState.FloatEnd), Is.EqualTo("float_End_A"));

        // Sub-state gating on CanCast (FUN_140cdb250 :881-887: pcSub 0x76/0x77 and guideSub 0x7a)
        var s = new FishingState { FloatPosition = new Vector3(300, 450, 600) };
        int cell = s.FloatCell;
        s.Apply(new FishingMessage.Prepare(7));
        s.EnterState(19000001);
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(cell, 20000001, 33, 10, 3) }));
        Assert.That(s.PcSub, Is.EqualTo(FishingState.SubStart));
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "0x75 start blocks cast");
        Assert.That(s.OnSequenceEnded(), Is.EqualTo(FishingState.SequenceOutcome.ShowGuideAndCheckAuto));
        Assert.That(s.PcSub, Is.EqualTo(FishingState.SubIdle));
        Assert.That(s.CanCast(5000, 1000, 0), Is.True, "0x76 + 0x7a allows cast");
        Assert.That(s.TickBore(10f, 10f), Is.True);
        Assert.That(s.PcSub, Is.EqualTo(FishingState.SubBore));
        Assert.That(s.CanCast(5000, 1000, 0), Is.True, "0x77 + 0x7a allows cast");
        s.SetSubStates(FishingState.SubIdle, FishingState.FloatFishing);
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "guide 0x7b blocks cast");
        s.SetSubStates(FishingState.SubReelIn, FishingState.FloatIdle);
        Assert.That(s.CanCast(5000, 1000, 0), Is.False, "pc 0x78 blocks cast");
        s.SetSubStates(FishingState.SubEnd, FishingState.FloatEnd);
        Assert.That(s.OnSequenceEnded(), Is.EqualTo(FishingState.SequenceOutcome.CheckAutoCast));
        Assert.That((s.PcSub, s.GuideSub), Is.EqualTo((FishingState.SubIdle, FishingState.FloatIdle)));

        // Fishing line control points (CFishingGuideObject::FUN_1410a5690 @0x1410a5690, cubecraft_1.cpp:1206-1233)
        var rod = new Vector3(0, 0, 100);
        var flt = new Vector3(300, 0, 0);
        Assert.That(FishingState.BuildLineControlPoints(FishingState.SubStart, rod, flt, out _, out _, out _, out _), Is.False);
        Assert.That(FishingState.BuildLineControlPoints(FishingState.SubIdle, rod, flt, out var p0, out var p1, out var p2, out var p3), Is.True);
        Assert.That(p0, Is.EqualTo(new Vector3(300, 0, 200)), "slack control point 0");
        Assert.That(p3, Is.EqualTo(new Vector3(600, 0, 100)), "slack control point 3");
        Assert.That(FishingState.BuildLineControlPoints(FishingState.SubReelIn, rod, flt, out p0, out p1, out p2, out p3), Is.True);
        Assert.That((p0, p1, p2, p3), Is.EqualTo((rod, rod, flt, flt)), "taut while reeling");

        // Remote + local fishing guide tracking (GuideObject type 1)
        var remoteCreate = new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 9001, 555, new System.Numerics.Vector3(100, 200, 300), Vector3.Zero, 0, null);
        Assert.That(s.ApplyGuide(remoteCreate, ownCharacterId: 111, out bool ownChanged), Is.True);
        Assert.That(ownChanged, Is.False);
        Assert.That(s.Guides.ContainsKey(9001), Is.True);
        Assert.That(s.FindGuideByOwner(555)?.Position, Is.EqualTo(new Vector3(100, 200, 300)));
        var remoteRemove = new GuideObjectMessage.Remove(9001, 555);
        Assert.That(s.ApplyGuide(remoteRemove, ownCharacterId: 111, out ownChanged), Is.True);
        Assert.That(s.Guides.ContainsKey(9001), Is.False);

        // Allocation guard: per-frame line evaluation + bore tick must allocate 0 bytes
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 120; i++)
            {
                FishingState.BuildLineControlPoints(FishingState.SubIdle, rod, flt, out p0, out p1, out p2, out p3);
                for (int seg = 0; seg <= 12; seg++)
                    FishingState.EvaluateLinePoint(p0, p1, p2, p3, seg / 12f);
                s.TickBore(0.016f, 10f);
            }
        });
        Assert.That(alloc, Is.EqualTo(0), "fishing state/line per-frame math must allocate 0 bytes");
    }

    [Test]
    public void SplashPositionCubeMarkPositionAndAttemptRecordFollowClient()
    {
        int cell = CubeCell.Key(2, -1, 3);
        Assert.That(FishingState.SplashPosition(cell), Is.EqualTo(new Vector3(300f, -150f, 600f)), "PlaySplashEffect: z + 150");
        Assert.That(FishingState.CubeMarkPosition(cell), Is.EqualTo(new Vector3(300f, -150f, 599f)), "AddCubeMark: z + 149");

        var s = new FishingState();
        s.Apply(new FishingMessage.Result(20000001, 45, true, false, new FishingMessage.Record(20000001, 1, 0, 45)));
        s.Apply(new FishingMessage.Result(20000001, 30, false, false, null));
        s.Apply(new FishingMessage.Result(20000001, 55, true, false, new FishingMessage.Record(20000001, 2, 1, 55)));
        Assert.That((s.Record.TryCount, s.Record.SuccessCount, s.Record.Counts[20000001]), Is.EqualTo((3, 2, 2)));
        s.Record.Disabled = true;
        s.Record.AddAttempt(20000001, true);
        Assert.That(s.Record.TryCount, Is.EqualTo(3), "disabled record ignores attempts");
        s.Record.Reset();
        Assert.That((s.Record.TryCount, s.Record.SuccessCount, s.Record.Counts.Count), Is.EqualTo((0, 0, 0)));
    }

    [Test]
    public void AutoFishingBaitValidationBuffLookupAndTickFollowClient()
    {
        // CanUseBait (@0x140cdbbd0, fishingmanager.cpp:1033-1052)
        Assert.That(FishingState.CanUseBait(true, true, false, false, false, false, false, false, true, true), Is.True);
        Assert.That(FishingState.CanUseBait(false, true, false, false, false, false, false, false, true, true), Is.False, "no player");
        Assert.That(FishingState.CanUseBait(true, false, false, false, false, false, false, false, true, true), Is.False, "expired");
        Assert.That(FishingState.CanUseBait(true, true, true, false, false, false, false, false, true, true), Is.False, "pcbang required");
        Assert.That(FishingState.CanUseBait(true, true, false, false, true, false, false, false, true, true), Is.False, "vip required");
        Assert.That(FishingState.CanUseBait(true, true, false, false, false, false, true, false, true, true), Is.False, "wedding required");
        Assert.That(FishingState.CanUseBait(true, true, false, false, false, false, false, false, false, true), Is.False, "level");
        Assert.That(FishingState.CanUseBait(true, true, false, false, false, false, false, false, true, false), Is.False, "job");

        // BaitBuffId (FUN_140cdbe80 @0x140cdbe80, fishingmanager.cpp:1086-1099)
        var baitData = new Items.ItemData { Id = 30000100, SkillId = 70001, SkillLevel = 2 };
        Assert.That(FishingState.BaitBuffId(0, _ => baitData, (_, _) => 999), Is.EqualTo(0));
        Assert.That(FishingState.BaitBuffId(30000100, _ => baitData, (sid, slv) => sid == 70001 && slv == 2 ? 55501 : 0), Is.EqualTo(55501));

        // Update 1000 ms bait tick (:985-995) and AutoCount reset on Stop
        var s = new FishingState { BaitId = 30000100, AutoCount = 5 };
        s.Apply(new FishingMessage.Prepare(10));
        s.Apply(new FishingMessage.AutoFishing(true));
        long last = 0;
        Assert.That(s.ShouldAutoUseBait(1000, ref last, hasBaitBuff: false), Is.True);
        Assert.That(s.ShouldAutoUseBait(1500, ref last, hasBaitBuff: false), Is.False, "throttled under 1000 ms");
        Assert.That(s.ShouldAutoUseBait(2000, ref last, hasBaitBuff: true), Is.False, "buff already active");
        Assert.That(s.ShouldAutoUseBait(3000, ref last, hasBaitBuff: false), Is.True);
        s.Apply(new FishingMessage.Stop());
        Assert.That(s.AutoCount, Is.EqualTo(0), "Stop clears AutoCount");
    }

    [Test]
    public void AStopWithAutoCountsLeftReportsTheAutoExtendCancel()
    {
        // FUN_140cdd030 (fishingmanager.cpp:1323-1327): the s_msg_autofishing_extend_cancel notice is chosen while AutoCount
        // is still above 0, before the state is zeroed.
        var s = new FishingState { AutoCount = 3 };
        s.Apply(new FishingMessage.Prepare(10));
        s.Apply(new FishingMessage.Stop());
        Assert.That((s.LastStopCancelledAutoExtend, s.AutoCount), Is.EqualTo((true, 0)));
        s.Apply(new FishingMessage.Prepare(10));
        s.Apply(new FishingMessage.Stop());
        Assert.That(s.LastStopCancelledAutoExtend, Is.False, "no auto counts left: no notice");
    }

    [Test]
    public void TheAutoBaitUsesTheBaitSkillOnlyWhileItsBuffIsOff()
    {
        // Update (fishingmanager.cpp:985-995): AdditionalCliList::FUN_140970020(nBuff, 0, 0, 1) on -> nothing;
        // off -> FUN_14092f4e0(bait SkillId). A bait with buff 0 still asks the list (no early return).
        var bait = new Items.ItemData { Id = 30000100, SkillId = 70001, SkillLevel = 2 };
        System.Func<int, Items.ItemData> data = id => id == bait.Id ? bait : null;
        System.Func<int, int, int> first = (sid, slv) => sid == 70001 && slv == 2 ? 55501 : 0;
        Assert.That(FishingState.AutoBaitSkill(bait.Id, data, first, b => b == 55501), Is.EqualTo(0), "buff on");
        Assert.That(FishingState.AutoBaitSkill(bait.Id, data, first, _ => false), Is.EqualTo(70001), "buff off");
        Assert.That(FishingState.AutoBaitSkill(0, data, first, _ => false), Is.EqualTo(0), "no bait");
        var noSkill = new Items.ItemData { Id = 30000101 };
        Assert.That(FishingState.AutoBaitSkill(noSkill.Id, _ => noSkill, first, _ => false), Is.EqualTo(0), "bait without a skill");
    }

    [Test]
    public void TheAutoBaitTickAllocatesNothingWhileTheBuffIsOn()
    {
        // The 1000 ms tick of Update (:985-995) with the bait buff active: 0 B per tick.
        var bait = new Items.ItemData { Id = 30000100, SkillId = 70001, SkillLevel = 2 };
        System.Func<int, Items.ItemData> data = id => id == bait.Id ? bait : null;
        System.Func<int, int, int> first = (sid, slv) => 55501;
        System.Func<uint, bool> on = b => b == 55501;
        var s = new FishingState { BaitId = bait.Id, AutoCount = 5 };
        s.Apply(new FishingMessage.Prepare(10));
        s.Apply(new FishingMessage.AutoFishing(true));
        long last = 0, now = 0;
        int used = 0;
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 120; i++)
            {
                now += 1000;
                if (s.ShouldAutoUseBait(now, ref last, hasBaitBuff: false))
                    used += FishingState.AutoBaitSkill(s.BaitId, data, first, on);
            }
        });
        Assert.That(alloc, Is.EqualTo(0), "the auto bait tick must allocate 0 bytes");
        Assert.That(used, Is.EqualTo(0), "the buff is on: no bait skill");
    }

    // StateFishingFloat::GetGridCell (@0x140ddc3c0): 75 toward the sign of x and y, then the 150 unit cell
    [Test]
    public void TheFloatGridCellRoundsXAndYToTheNearestCubeCentre()
    {
        Assert.That(FishingState.FloatGridCell(new Vector3(74f, 76f, 149f)), Is.EqualTo((0, 1, 0)));
        Assert.That(FishingState.FloatGridCell(new Vector3(-74f, -76f, 151f)), Is.EqualTo((0, -1, 1)));
        Assert.That(FishingState.FloatGridCell(new Vector3(0f, 0f, 0f)), Is.EqualTo((0, 0, 0)));
    }

    // FUN_140ddc4b0 (@0x140ddc4b0, statefishingdata.cpp:648-652): 30 ahead of the float, the owner's height + 150
    [Test]
    public void TheFloatProbeStartsAheadOfTheFloatAboveTheOwner()
    {
        var o = FishingState.FloatProbeOrigin(new Vector3(300f, 600f, 40f), new Vector3(0f, 1f, 0f), 200f);
        Assert.That(o, Is.EqualTo(new Vector3(300f, 630f, 350f)));
    }

    // FUN_140ddc4b0 (:654-671): miss refuses, a hit with no entity allows, an entity hit needs water and a fishing cube
    [Test]
    public void TheFloatStepNeedsWaterOverAFishingCube()
    {
        var s = new FishingState();
        var cube = FishingState.FloatGridCell(new Vector3(450f, 300f, 0f));
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(CubeCell.Key(cube.X, cube.Y, cube.Z), 20000001, 33, 10, 3) }));
        var floatPos = new Vector3(450f, 260f, 55f);
        Assert.That(s.FloatProbeAllows(floatPos, false, false, 0, default, out var place), Is.False, "a miss refuses");
        Assert.That(place, Is.Null);
        Assert.That(s.FloatProbeAllows(floatPos, true, false, 0, new Vector3(450f, 300f, 0f), out place), Is.True, "no entity allows");
        Assert.That(place, Is.Null);
        Assert.That(s.FloatProbeAllows(floatPos, true, true, 0, new Vector3(450f, 300f, 0f), out _), Is.False, "ground refuses");
        Assert.That(s.FloatProbeAllows(floatPos, true, true, FishingState.FloatWaterKind, new Vector3(900f, 300f, 0f), out _),
            Is.False, "water with no fishing cube refuses");
        Assert.That(s.FloatProbeAllows(floatPos, true, true, FishingState.FloatWaterKind, new Vector3(450f, 300f, 0f), out place),
            Is.True, "water over a fishing cube allows");
        Assert.That(place, Is.Null, "same cell height: no place");
    }

    // FUN_140ddc4b0 (:666-667): a hit whose +55 cell height differs from the float's +5 sets the float on the water
    [Test]
    public void AFloatOnAnotherHeightIsSetOnTheWater()
    {
        var s = new FishingState();
        var hit = new Vector3(450f, 300f, 140f);
        var cube = FishingState.FloatGridCell(hit);
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(CubeCell.Key(cube.X, cube.Y, cube.Z), 20000001, 33, 10, 3) }));
        Assert.That(s.FloatProbeAllows(new Vector3(450f, 260f, 55f), true, true, FishingState.FloatWaterKind, hit, out var place), Is.True);
        Assert.That(place, Is.EqualTo(new Vector3(450f, 300f, 195f)));
    }

    [Test]
    public void MovingTheOwnFloatMovesItsGuideEntry()
    {
        var s = new FishingState();
        s.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 7, 42, new Vector3(10, 20, 30), Vector3.Zero, 0, null), 42, out _);
        s.MoveOwnFloat(42, new Vector3(110f, 20f, 30f));
        Assert.That(s.FloatPosition, Is.EqualTo(new Vector3(110f, 20f, 30f)));
        Assert.That(s.FindGuideByOwner(42).Position, Is.EqualTo(new Vector3(110f, 20f, 30f)));
    }

    // FUN_140cdc520 (fishingmanager.cpp:1157-1183): the standing ground needs a hit on an entity, not water and not a Fluid cube
    [Test]
    public void StandingGroundNeedsAHitEntityThatIsNotWater()
    {
        Assert.That(FishingState.StandingGroundAllows(false, false, 0, null), Is.False, "a miss refuses");
        Assert.That(FishingState.StandingGroundAllows(true, false, 0, null), Is.False, "a hit with no entity refuses (:1165)");
        Assert.That(FishingState.StandingGroundAllows(true, true, FishingState.FloatWaterKind, null), Is.False, "the water group refuses");
        Assert.That(FishingState.StandingGroundAllows(true, true, 0, FishingState.FluidCubeKind), Is.False, "a Fluid cube refuses");
        Assert.That(FishingState.StandingGroundAllows(true, true, 0, null), Is.True, "ground with no cube allows");
        Assert.That(FishingState.StandingGroundAllows(true, true, 0, 1), Is.True, "a solid cube allows");
    }

    // The float's per-frame step (TickFishingFloat): guide lookup, probe origin, probe check and move allocate 0 bytes
    [Test]
    public void TheFloatStepAllocatesNothing()
    {
        var s = new FishingState();
        var hitPoint = new Vector3(450f, 300f, 140f);
        var cube = FishingState.FloatGridCell(hitPoint);
        s.Apply(new FishingMessage.Cubes(false, new[] { new FishingMessage.Cube(CubeCell.Key(cube.X, cube.Y, cube.Z), 20000001, 33, 10, 3) }));
        s.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 7, 42, new Vector3(450f, 260f, 55f), Vector3.Zero, 0, null), 42, out _);
        s.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 8, 43, new Vector3(0f, 0f, 0f), Vector3.Zero, 0, null), 42, out _);
        var dir = new Vector3(0f, 1f, 0f);
        int allowed = 0;
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 120; i++)
            {
                var g = s.FindGuideByOwner(42);
                var origin = FishingState.FloatProbeOrigin(g.Position, dir, 0f);
                if (s.FloatProbeAllows(g.Position, true, true, FishingState.FloatWaterKind, hitPoint, out var place)) allowed++;
                s.MoveOwnFloat(42, place ?? origin);
                s.MoveOwnFloat(42, new Vector3(450f, 260f, 55f));
            }
        });
        Assert.That(alloc, Is.EqualTo(0), "the float's per-frame step must allocate 0 bytes");
        Assert.That(allowed, Is.GreaterThan(0));
        Assert.That(s.FindGuideByOwner(42).Position, Is.EqualTo(new Vector3(450f, 260f, 55f)));
    }

    // Unk_FishLine (fishingmanager.cpp:277-448): initial spawn, cell snap, 200 ms ease-out slide, cursor sound, landing
    // enabled/disabled swap, removal, and zero per-frame allocations
    [Test]
    public void FishingCursorSnapsSlidesSwapsEnabledAndAllocatesNothing()
    {
        var s = new FishingState();
        // Water cube at cell (2, -1, 0) -> world top surface cell position (300, -150, 150)
        int fishCellKey = CubeCell.Key(2, -1, 0);
        s.Apply(new FishingMessage.Cubes(false, new[]
        {
            new FishingMessage.Cube(fishCellKey, 20000001, 33, 10, 3),
        }));

        // Cell snap math (FUN_1410b7ba0(pos, 0, 10, 0) + GetCellPosition), positive and negative axes
        Assert.That(FishingCursorPose.CursorCellPosition(new Vector3(310f, -140f, 155f)), Is.EqualTo(new Vector3(300f, -150f, 150f)));
        Assert.That(FishingCursorPose.CursorCellPosition(new Vector3(-10f, -10f, 145f)), Is.EqualTo(new Vector3(0f, 0f, 150f)));
        Assert.That(FishingCursorPose.BoundEffectKey(0), Is.EqualTo("FISH_BOUND_EFFECT_SMALL"));
        Assert.That(FishingCursorPose.BoundEffectKey(3), Is.EqualTo("FISH_BOUND_EFFECT_BIG_FISH"));
        Assert.That(FishingCursorPose.BoundEffectKey(4), Is.Null);

        FishingCursorPose pose = default;
        // 1. Spawn over an empty tile (cell 1, -1, 0): disabled model
        var startPos = new Vector3(160f, -140f, 155f);
        var c0 = pose.Step(startPos, s, 1000, out bool snd, out bool landed, out _);
        Assert.That(c0, Is.EqualTo(FishingCursorPose.Change.Shown | FishingCursorPose.Change.Model | FishingCursorPose.Change.Move));
        Assert.That((pose.Active, pose.Enabled, pose.At, snd, landed), Is.EqualTo((true, false, startPos, false, false)));
        Assert.That(pose.ResourceKey, Is.EqualTo(FishingCursorPose.DisabledKey));

        // 2. Next frame snaps to (150, -150, 150) and starts 200 ms slide with cursor sound
        var c1 = pose.Step(startPos, s, 1016, out snd, out landed, out _);
        Assert.That((c1, pose.Flying, pose.Target, snd, landed),
            Is.EqualTo((FishingCursorPose.Change.None, true, new Vector3(150f, -150f, 150f), true, false)));

        // 3. Mid-slide at 100 ms uses Unk_EaseOut
        var cMid = pose.Step(startPos, s, 1116, out snd, out landed, out _);
        Assert.That((cMid, pose.Flying, snd, landed), Is.EqualTo((FishingCursorPose.Change.Move, true, false, false)));
        Assert.That(pose.At.X, Is.InRange(150f, 160f));

        // 4. Landing at >= 200 ms stops slide and emits landed
        var cEnd = pose.Step(startPos, s, 1216, out snd, out landed, out var landedPos);
        Assert.That((cEnd, pose.Flying, pose.At, pose.Enabled, landed, landedPos),
            Is.EqualTo((FishingCursorPose.Change.Move, false, new Vector3(150f, -150f, 150f), false, true, new Vector3(150f, -150f, 150f))));

        // 5. Move float onto the fish cell (2, -1, 0) -> slides and swaps to Enabled on landing
        var fishFloatPos = new Vector3(310f, -140f, 155f);
        pose.Step(fishFloatPos, s, 1300, out snd, out _, out _);
        Assert.That((pose.Flying, pose.Target, snd), Is.EqualTo((true, new Vector3(300f, -150f, 150f), true)));
        var cFish = pose.Step(fishFloatPos, s, 1500, out _, out landed, out landedPos);
        Assert.That(cFish, Is.EqualTo(FishingCursorPose.Change.Move | FishingCursorPose.Change.Model));
        Assert.That((pose.Enabled, landed, landedPos), Is.EqualTo((true, true, new Vector3(300f, -150f, 150f))));
        Assert.That(pose.ResourceKey, Is.EqualTo(FishingCursorPose.EnabledKey));

        // 6. Steady-state + slide loop allocates 0 bytes
        long alloc = Alloc.Least(() =>
        {
            long t = 2000;
            for (int i = 0; i < 64; i++, t += 16)
                pose.Step(fishFloatPos, s, t, out _, out _, out _);
        });
        Assert.That(alloc, Is.EqualTo(0), "steady-state FishingCursorPose.Step must allocate 0 bytes");

        // 7. Guide removed hides cursor and clears Flying
        var cHide = pose.Step(null, s, 4000, out _, out _, out _);
        Assert.That((cHide, pose.Active, pose.Flying), Is.EqualTo((FishingCursorPose.Change.Shown, false, false)));
        Assert.That(pose.Step(null, s, 4016, out _, out _, out _), Is.EqualTo(FishingCursorPose.Change.None));
    }
}
