using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// StateAutoInteraction (state 0x39, stateinteractdata.cpp:675-810), CSmartPushAutoInteraction::FUN_140dd3a70
/// (smartpush.cpp:1176-1255), and RideOffActionAutoInteraction (type 17, rideonaction.cpp:700-728, mypc.cpp:3512-3521).
/// </summary>
[DataFixture]
public sealed class AutoInteractionStateTests
{
    sealed class FakeHost : IAutoInteractionHost
    {
        public bool HasPlayer { get; set; } = true;
        public bool IsRiding { get; set; }
        public bool HasHeldItem { get; set; }
        public long NowMs { get; set; }
        public bool MountCastingBar { get; set; } = true;
        public Dictionary<int, int> ActionValues { get; } = new() { [101] = 3, [102] = 4, [103] = 5, [104] = 6 };

        public readonly List<string> Calls = new();
        public readonly List<IOutPacket> Sent = new();
        public ICastingEventListener ActiveListener;
        public string LastCastText;
        public int LastCastDuration;
        public (int PushId, ushort Count, int RecipeId)? RideOffSent;

        public void DropHeldItem() => Calls.Add("dropHeld");
        public int ActionValueOf(int pushId) => ActionValues.TryGetValue(pushId, out int v) ? v : 0;
        public string CommonText(string key) => $"txt:{key}";
        public bool StartCasting(ICastingEventListener listener, string text, int durationMs)
        {
            Calls.Add($"cast:{text}:{durationMs}");
            if (!MountCastingBar) return false;
            ActiveListener = listener;
            LastCastText = text;
            LastCastDuration = durationMs;
            return true;
        }
        public void CancelCasting() { ActiveListener = null; Calls.Add("cancelCast"); }
        public void PlayAnimation(string animName, bool loop) => Calls.Add($"anim:{animName}:{loop}");
        public void StopAnimation() => Calls.Add("stopAnim");
        public void Send(IOutPacket packet) { Sent.Add(packet); Calls.Add($"send:{packet.Op}"); }
        public void RideOffForAutoInteraction(int pushId, ushort count, int recipeId)
        {
            RideOffSent = (pushId, count, recipeId);
            Calls.Add($"rideOff:{pushId}:{count}:{recipeId}");
        }
    }

    [Test]
    public void EnterPlaysAnimDropsHeldItemCasts2000msAndSendsSmartPushOnFinish()
    {
        var host = new FakeHost { HasHeldItem = true };
        var state = new AutoInteractionState(host);

        state.Start(102, 5, 30000001);

        Assert.That(state.IsCasting, Is.True);
        Assert.That(state.PushId, Is.EqualTo(102));
        Assert.That(state.Count, Is.EqualTo(5));
        Assert.That(state.RecipeId, Is.EqualTo(30000001));
        Assert.That(host.LastCastText, Is.EqualTo("txt:s_mastery_autogathering_progress"));
        Assert.That(host.LastCastDuration, Is.EqualTo(2000));
        Assert.That(host.Calls, Is.EqualTo(new[]
        {
            "anim:Object_React_C:True",
            "dropHeld",
            "cast:txt:s_mastery_autogathering_progress:2000",
        }));

        // Before finish, ticking without move sends nothing.
        state.Tick(moveInput: false);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(state.IsCasting, Is.True);

        // Casting finishes -> OnCastingFinished sets m_n48 = 1, next Tick sends SmartPush(pushId, count, recipeId, true).
        host.ActiveListener.OnCastingFinished();
        state.Tick(moveInput: false);

        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        var req = (SmartPushAutoInteractionRequest)host.Sent[0];
        Assert.That((req.PushId, req.Count, req.RecipeId), Is.EqualTo((102, 5, 30000001)));

        // Verify exact wire layout: i32 pushId, i32 count, i32 recipeId, bool true (stateinteractdata.cpp:740-746)
        var w = new ByteWriter();
        req.Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadInt(), Is.EqualTo(102));
        Assert.That(r.ReadInt(), Is.EqualTo(5));
        Assert.That(r.ReadInt(), Is.EqualTo(30000001));
        Assert.That(r.ReadBool(), Is.True);
        r.ExpectEnd("SmartPushAutoInteractionRequest");
    }

    [Test]
    public void RidingSendsRideOffActionAutoInteractionAndRoundTripsWireFormat()
    {
        var host = new FakeHost { IsRiding = true };
        var state = new AutoInteractionState(host);

        state.Start(101, 12, 30000003);

        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.RideOffSent, Is.EqualTo((101, (ushort)12, 30000003)));

        // Verify RideOffAutoInteractionRequest matches RideOffAction.Read case 17 (rideonaction.cpp:713-728)
        var pkt = new RideOffAutoInteractionRequest(101, 12, 30000003);
        var w = new ByteWriter();
        pkt.Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(1)); // mode 1
        var decoded = RideOffAction.Read(r);
        r.ExpectEnd("RideOffAutoInteractionRequest");
        Assert.That(decoded, Is.InstanceOf<RideOffAutoInteraction>());
        var a = (RideOffAutoInteraction)decoded;
        Assert.That((a.Type, a.Arg, a.Value28, a.Value2C, a.Value30), Is.EqualTo(((byte)17, (byte)0, 101, (ushort)12, 30000003)));

        // After ResponseRide mode 1, Enter starts the state.
        host.IsRiding = false;
        state.Enter(a.Value28, a.Value2C, a.Value30);
        Assert.That(state.IsCasting, Is.True);
        Assert.That(host.LastCastText, Is.EqualTo("txt:s_mastery_automining_progress"));
    }

    [Test]
    public void MoveOrCancelAbortsWithoutSending()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);

        state.Start(103, 3, 30000010);
        Assert.That(host.LastCastText, Is.EqualTo("txt:s_mastery_autobreeding_progress"));
        state.Tick(moveInput: true);

        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Calls, Does.Contain("cancelCast"));
        Assert.That(host.Calls, Does.Contain("stopAnim"));

        // Fallback timer when no casting bar is mounted
        host.MountCastingBar = false;
        host.NowMs = 1000;
        state.Start(104, 4, 30000020);
        state.Tick(moveInput: false);
        Assert.That(state.IsCasting, Is.True);
        host.NowMs = 2999;
        state.Tick(moveInput: false);
        Assert.That(state.IsCasting, Is.True);
        host.NowMs = 3000;
        state.Tick(moveInput: false);
        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void FindNearbyGatheringRecipeStopsOnFirstInRangeNodeOfMatchingType()
    {
        var rowWrongType = new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindGathering, GatheringRecipeId = 1001, InteractionDistance = 300f };
        var rowOutOfRange = new InteractObjectRow { Id = 2, Type = InteractObjectMessage.KindGathering, GatheringRecipeId = 2001, InteractionDistance = 100f };
        var rowIneligible = new InteractObjectRow { Id = 3, Type = InteractObjectMessage.KindGathering, GatheringRecipeId = 2002, InteractionDistance = 300f };
        var rowEligible = new InteractObjectRow { Id = 4, Type = InteractObjectMessage.KindGathering, GatheringRecipeId = 2003, InteractionDistance = 300f };

        static FieldEntity MakeEntity(string name, int rowId, string pos)
        {
            var raw = new XEntity { Id = name, ModelName = "MS2InteractObject", Name = name };
            raw.Props["interactID"] = rowId.ToString();
            raw.Props["Position"] = pos;
            raw.Props["Rotation"] = "0, 0, 0";
            var flat = new FlatModel { Name = "MS2InteractMesh" };
            flat.Mixins.Add("MS2InteractObject");
            return new FieldEntity { Raw = raw, Flat = flat };
        }

        var host = new LiveInteractObjectsTests.Host();
        host.GatherEffectRecipes.Add(2003);
        var table = new InteractObjectTable(new Dictionary<int, InteractObjectRow>
        {
            [1] = rowWrongType,
            [2] = rowOutOfRange,
            [3] = rowIneligible,
            [4] = rowEligible,
        });
        var live = new LiveInteractObjects(host, table);
        live.Attach(new[]
        {
            MakeEntity("wrong", 1, "10, 0, 0"),
            MakeEntity("far", 2, "250, 0, 0"),
            MakeEntity("first_ineligible", 3, "50, 0, 0"),
            MakeEntity("second_eligible", 4, "60, 0, 0"),
        });

        int RecipeType(int r) => r == 1001 ? 3 : 4;

        // smartpush.cpp:1211-1254: stops at first in-range node of matching type (2002); because it fails
        // CanShowGatheringEffect, must return 0 rather than skipping ahead to 2003.
        Assert.That(live.FindNearbyGatheringRecipe(default, 4, RecipeType), Is.EqualTo(0));

        // Once the first in-range node (2002) becomes eligible, it is returned (still skipping wrong-type and out-of-range).
        host.GatherEffectRecipes.Add(2002);
        Assert.That(live.FindNearbyGatheringRecipe(default, 4, RecipeType), Is.EqualTo(2002));
    }

    [Test]
    public void InvalidCountOrRecipeIgnoredAndRideOffCountClamped()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);

        state.Start(101, 0, 30000001);
        state.Start(101, -5, 30000001);
        state.Start(101, 3, 0);
        state.Start(101, 3, -1);
        state.Enter(101, 0, 30000001);
        state.Enter(101, 3, 0);
        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Calls, Is.Empty);

        host.IsRiding = true;
        state.Start(101, 70000, 30000001);
        Assert.That(host.RideOffSent, Is.EqualTo((101, ushort.MaxValue, 30000001)));
    }

    [Test]
    public void SmartPushConfirmReEvaluatesNearbyRecipeOnOk()
    {
        var table = new SmartPushTable(
            XDocument.Parse("<ms2><push id='5' content='AutoMining' actionType='autoInteraction' actionValue='3' requireMerat='0' requireItem='30000100:,1,1' imgPath='mine.png'/></ms2>"),
            _ => true,
            XDocument.Parse("<ms2/>"));
        var boxes = new List<MessageBoxData>();
        var started = new List<(int PushId, int Count, int RecipeId)>();
        var notices = new SmartPushNotices(table, k => k, (_, _) => "") { ShowBox = boxes.Add };

        int nearbyRecipe = 30000001;
        var field = new SmartPushField
        {
            HasPlayer = () => true,
            FindNearbyGatheringRecipe = _ => nearbyRecipe,
            RecipeName = r => $"Node{r}",
            RecipeMaxGatherCount = _ => 10,
            CountInventoryItem = (_, _) => 5,
            ItemName = _ => "Ticket",
            StartAutoInteraction = (id, count, recipe) => started.Add((id, count, recipe)),
        };
        var mgr = new SmartPushManager(table, notices, k => k, field);

        // Open confirm box while near 30000001, then walk away before pressing OK -> must not start.
        mgr.Update(100);
        mgr.OnPushClicked(5);
        Assert.That(boxes, Has.Count.EqualTo(1));
        nearbyRecipe = 0;
        boxes[0].ClickedTag = "3";
        boxes[0].Callback(0, boxes[0]);
        Assert.That(started, Is.Empty);

        // Move to a different node 30000009 before pressing OK -> starts with current recipe 30000009.
        nearbyRecipe = 30000009;
        boxes[0].Callback(0, boxes[0]);
        Assert.That(started, Is.EqualTo(new[] { (5, 3, 30000009) }));
    }

    static string RepoRoot() => Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));

    [Test]
    public void ResetPath_MoveInputCancelsAutoInteraction()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);
        state.Start(101, 2, 30000001);
        state.Tick(moveInput: true);
        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Calls, Does.Contain("cancelCast"));
        Assert.That(host.Calls, Does.Contain("stopAnim"));
    }

    [Test]
    public void ResetPath_CastingReplacedCancelsAutoInteractionWithoutCancellingReplacement()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);
        state.Start(101, 2, 30000001);
        host.Calls.Clear();

        state.OnCastingCancelled();

        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Calls, Is.EqualTo(new[] { "stopAnim" }));
    }

    [Test]
    public void ResetPath_ServerStateChangeCancelsAutoInteraction()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);
        state.Start(101, 2, 30000001);
        state.Cancel();
        Assert.That(state.IsCasting, Is.False);
        Assert.That(host.Sent, Is.Empty);

        string live = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.cs"));
        string auto = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.AutoInteraction.cs"));
        Assert.That(live, Does.Contain("Me.StateEntered += LeaveAutoInteractionForServerState;"));
        Assert.That(auto, Does.Contain("if (state != AutoInteractionState.StateId) autoInteraction?.Cancel();"));
    }

    [Test]
    public void ResetPath_HitCancelsAutoInteraction()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);
        state.Start(101, 2, 30000001);
        state.Cancel();
        Assert.That(state.IsCasting, Is.False);

        string hits = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.Hits.cs"));
        Assert.That(hits, Does.Contain("if (change != HitReaction.Change.None || total < 0) autoInteraction?.Cancel();"));
    }

    [Test]
    public void ResetPath_FieldLeaveDropOwnPcCancelsAutoInteraction()
    {
        string live = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.cs"));
        string dropBlock = BraceBlock(live, "void DropOwnPc()");
        // the field leave ends every own state record through EndOwnStateRecords (the re-add's path too)
        Assert.That(dropBlock, Does.Contain("EndOwnStateRecords();"));
        Assert.That(BraceBlock(live, "void EndOwnStateRecords()"), Does.Contain("autoInteraction?.Cancel();"));
    }

    [Test]
    public void ResetPath_SameFieldTeleportCancelsAutoInteraction()
    {
        string live = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.cs"));
        string block = BraceBlock(live, "Inbound.UserMoveByPortal");
        Assert.That(block, Does.Contain("autoInteraction?.Cancel();"));
    }

    [Test]
    public void ResetPath_RideOnCancelsAutoInteraction()
    {
        string ride = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.Ride.cs"));
        string block = BraceBlock(ride, "void OwnRideOn(");
        Assert.That(block, Does.Contain("autoInteraction?.Cancel();"));
    }

    [Test]
    public void ResetPath_LocalSkillCastCancelsAutoInteraction()
    {
        string cast = File.ReadAllText(Path.Combine(RepoRoot(), "game", "ui", "HudScene.Cast.cs"));
        string block = BraceBlock(cast, "bool ExitOwnStateForCast(");
        Assert.That(block, Does.Contain("CancelAutoInteraction()"));
    }

    [Test]
    public void ResetPath_DisconnectCancelsAutoInteraction()
    {
        string live = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.cs"));
        string block = BraceBlock(live, "if (game.IsDrained)");
        Assert.That(block, Does.Contain("autoInteraction?.Cancel();"));
    }

    /// <summary>
    /// Slices <paramref name="src"/> from <paramref name="marker"/> through the matching closing brace of its
    /// method or statement block, skipping C# comments and string/char literals so edits earlier in the method
    /// cannot push a later call past a fixed character window.
    /// </summary>
    static string BraceBlock(string src, string marker)
    {
        int start = src.IndexOf(marker, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), $"marker not found: {marker}");
        int depth = 0;
        for (int i = start + marker.Length; i < src.Length; i++)
        {
            char c = src[i];
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
            {
                while (i < src.Length && src[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/')) i++;
                i++;
                continue;
            }
            if (c == '\'')
            {
                i++;
                while (i < src.Length)
                {
                    if (src[i] == '\\') i++;
                    else if (src[i] == '\'') break;
                    i++;
                }
                continue;
            }
            if (c == '"')
            {
                bool verbatim = (i > 0 && src[i - 1] == '@') || (i > 1 && src[i - 1] == '$' && src[i - 2] == '@');
                bool interp = (i > 0 && src[i - 1] == '$') || (i > 1 && src[i - 1] == '@' && src[i - 2] == '$');
                i = SkipString(src, i, verbatim, interp);
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}' && depth > 0)
            {
                depth--;
                if (depth == 0) return src.Substring(start, i - start + 1);
            }
        }
        Assert.Fail($"unterminated brace block after: {marker}");
        return "";
    }

    static int SkipString(string src, int quoteIdx, bool verbatim, bool interp)
    {
        int i = quoteIdx + 1;
        while (i < src.Length)
        {
            char c = src[i];
            if (interp && c == '{')
            {
                if (i + 1 < src.Length && src[i + 1] == '{') { i += 2; continue; }
                int exprDepth = 1;
                i++;
                while (i < src.Length && exprDepth > 0)
                {
                    if (src[i] == '\'')
                    {
                        i++;
                        while (i < src.Length)
                        {
                            if (src[i] == '\\') i++;
                            else if (src[i] == '\'') break;
                            i++;
                        }
                    }
                    else if (src[i] == '"')
                    {
                        bool nv = (i > 0 && src[i - 1] == '@') || (i > 1 && src[i - 1] == '$' && src[i - 2] == '@');
                        bool ni = (i > 0 && src[i - 1] == '$') || (i > 1 && src[i - 1] == '@' && src[i - 2] == '$');
                        i = SkipString(src, i, nv, ni);
                    }
                    else if (src[i] == '{') exprDepth++;
                    else if (src[i] == '}') exprDepth--;
                    i++;
                }
                continue;
            }
            if (verbatim)
            {
                if (c == '"')
                {
                    if (i + 1 < src.Length && src[i + 1] == '"') { i += 2; continue; }
                    return i;
                }
            }
            else
            {
                if (c == '\\') { i += 2; continue; }
                if (c == '"') return i;
            }
            i++;
        }
        return src.Length - 1;
    }

    [Test]
    public void ResetPath_SessionResetCancelsAndClearsAutoInteraction()
    {
        string reset = File.ReadAllText(Path.Combine(RepoRoot(), "game", "net", "LiveSession.SessionReset.cs"));
        Assert.That(reset, Does.Contain("autoInteraction?.Cancel(); autoInteraction = null;"));
    }

    [Test]
    public void ProgressTextKeysMatchAllFourMasteryActionValues()
    {
        Assert.That(AutoInteractionState.ProgressTextKey(3), Is.EqualTo("s_mastery_automining_progress"));
        Assert.That(AutoInteractionState.ProgressTextKey(4), Is.EqualTo("s_mastery_autogathering_progress"));
        Assert.That(AutoInteractionState.ProgressTextKey(5), Is.EqualTo("s_mastery_autobreeding_progress"));
        Assert.That(AutoInteractionState.ProgressTextKey(6), Is.EqualTo("s_mastery_autofarming_progress"));
        Assert.That(AutoInteractionState.ProgressTextKey(0), Is.EqualTo(""));
    }

    [Test]
    public void LuaGatheringMaxCountMatchesClientLuaFormula()
    {
        Assert.That(MasteryRecipeTable.LuaGatheringMaxCount(10, 100), Is.EqualTo(60));
        Assert.That(MasteryRecipeTable.LuaGatheringSuccessProp(60, 10, 100, "KR"), Is.EqualTo(0));
        Assert.That(MasteryRecipeTable.LuaGatheringSuccessProp(59, 10, 100, "KR"), Is.GreaterThan(0));
    }

    [Test]
    public void TickAllocatesZeroBytes()
    {
        var host = new FakeHost();
        var state = new AutoInteractionState(host);
        state.Start(101, 2, 30000001);
        state.Tick(false);

        long least = long.MaxValue;
        for (int pass = 0; pass < 3 && least != 0; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) state.Tick(false);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
    }

    [Test]
    public void HudSceneWiresStartAutoInteraction()
    {
        string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        string hudCs = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.cs"));
        Assert.That(hudCs, Does.Contain("StartAutoInteraction ="));
        Assert.That(hudCs, Does.Contain("FindNearbyGatheringRecipe ="));
        Assert.That(hudCs, Does.Contain("RecipeMaxGatherCount ="));
    }

    [Test]
    [GameData]
    public void RealDataHasSmartPushAutoInteractionProgressStrings()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = new GameTables(packs, "en");
        for (int action = 3; action <= 6; action++)
        {
            string key = AutoInteractionState.ProgressTextKey(action);
            Assert.That(tables.Common(key), Is.Not.Null.And.Not.Empty, $"missing common string {key}");
        }
    }
}
