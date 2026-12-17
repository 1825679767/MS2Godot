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
            "anim:Object_React_C:False",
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
        Assert.That(MasteryRecipeTable.LuaGatheringSuccessProp(60, 10, 100), Is.EqualTo(0));
        Assert.That(MasteryRecipeTable.LuaGatheringSuccessProp(59, 10, 100), Is.GreaterThan(0));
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
