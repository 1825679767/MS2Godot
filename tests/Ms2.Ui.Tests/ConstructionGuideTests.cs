using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CConstructionGuideObject's create (CGuideObject::FUN_1410a1ee0, cubecraft_1.cpp:536-545) and remove
/// (CSceneStateGame::OnGuideObject mode 1, scenestategame.cpp:12312-12337) on the local pc, the cube mode 1 cell from the
/// guide (Unk_PCCubeCraft::FUN_1410a8af0 :355-359, Update :1557-1561) and the craft's SetMode / SetCurrentItem
/// (cubecraft_2.cpp:693-715, from ResponseCube modes 0 and 1).</summary>
public class ConstructionGuideTests
{
    sealed class Cells : ICubeCells
    {
        public readonly HashSet<int> Keys = new();
        public bool HasCubeAtKey(int key) => Keys.Contains(key);
    }

    sealed class Owner : ICubeCraftOwner
    {
        public bool IsLocal { get; set; } = true;
        public Vector3 Point { get; set; } = new(1000f, 1000f, 150f);
        public float RotZ { get; set; }
        public float TargetYaw { get; set; }
        public int StateId { get; set; } = 1;
        public Cells Cells = new();
        public ICubeCells Cubes => Cells;
    }

    static CubeCraftState Building(Owner o, int craftMode = 0)
    {
        var c = new CubeCraftState { Owner = o };
        c.NewPc();
        c.ModelAttached();
        c.Set(1, craftMode, new CubeItemInfo { ItemId = 50100001 }, dead: false);
        return c;
    }

    [Test]
    public void ACreatedGuideStartsAtTheOwnerPointRaisedFiftyAndKeepsThePacketDirection()
    {
        var c = Building(new Owner());
        var g = c.CreateGuide(guideId: 77, ownerUid: 5L, ownerPoint: new Vector3(300f, 450f, 150f),
            direction: new Vector3(0f, 0f, 90f), itemId: 50100001);
        Assert.That(c.Guide, Is.SameAs(g));
        Assert.That(g.Id, Is.EqualTo(77));
        Assert.That(g.Position, Is.EqualTo(new Vector3(300f, 450f, 200f)));
        Assert.That(g.Direction, Is.EqualTo(new Vector3(0f, 0f, 90f)));
        Assert.That(g.ItemId, Is.EqualTo(50100001));
    }

    /// <summary>Another player's guide (OnGuideObject type 0 for an owner that is not the local pc, scenestategame.cpp:12259-12351):
    /// it is that pc's guide 0, synced by its id and removed without ending any craft of the local pc.</summary>
    [Test]
    public void AnotherPlayersGuideIsCreatedSyncedAndRemovedOnItsOwnersState()
    {
        var remote = new CubeCraftState { Owner = new Owner { IsLocal = false } };
        remote.NewPc();
        var g = remote.CreateGuide(9, 42L, new Vector3(10f, 20f, 30f), new Vector3(0f, 0f, 45f), 50100001);
        Assert.That((remote.Guide, g.Position, g.OwnerUid), Is.EqualTo((g, new Vector3(10f, 20f, 80f), 42L)));
        Assert.That(remote.ApplyGuideSync(8, new[] { new StateSync { Position = new Vector3S(1, 2, 3) } }), Is.False, "another id");
        Assert.That(remote.ApplyGuideSync(9, new[] { new StateSync { Animation = 0x80, Position = new Vector3S(100, 200, 300), Unknown3 = 100 } }), Is.True);
        Assert.That(remote.ReplayGuide(0.016f), Is.True);
        Assert.That(g.Position, Is.EqualTo(new Vector3(100f, 200f, 300f)));
        Assert.That(remote.RemoveGuide(8, false, false), Is.EqualTo(CubeCraftState.GuideRemoval.None));
        Assert.That(remote.RemoveGuide(9, false, false), Is.EqualTo(CubeCraftState.GuideRemoval.Removed), "no craft of the local pc ends");
        Assert.That(remote.Guide, Is.Null);
    }

    /// <summary>CConstructionGuideObject::FUN_1410a2440 (cubecraft_1.cpp:587-642): the bird head's names are set and shown
    /// once per new craft item that has item data, an empty item hides it, an item without data leaves it, and outside cube
    /// mode 1 the guide's model goes so the next mode 1 frame shows the head again.</summary>
    [Test]
    public void TheGuideShowsTheBirdHeadOncePerNewItemWithDataAndHidesItForAnEmptyItem()
    {
        var c = Building(new Owner());
        var known = new HashSet<int> { 50100001, 50100002 };
        bool Exists(int id) => known.Contains(id);
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.None), "no guide");
        var g = c.CreateGuide(1, 5L, new Vector3(0f, 0f, 150f), Vector3.Zero, 50100001);
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.Show));
        Assert.That((g.Item.ItemId, g.HasModel), Is.EqualTo((50100001, true)));
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.None), "the same item: nothing again");
        c.SetCraftItem(new CubeItemInfo { ItemId = 50100002, InstanceId = 9 });
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.Show), "another item");
        c.SetCraftItem(new CubeItemInfo { ItemId = 50199999, InstanceId = 10 });
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.None), "no item data: FUN_1410a2a60 builds nothing");
        Assert.That((g.Item.ItemId, g.HasModel), Is.EqualTo((50199999, false)));
        c.SetCraftItem(null);
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.Hide), "an empty item hides the head");
        c.SetCraftItem(new CubeItemInfo { ItemId = 50100001, InstanceId = 11 });
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.Show));
        c.Set(2, 0, new CubeItemInfo { ItemId = 50100001, InstanceId = 11 }, dead: false);
        Assert.That((c.UpdateGuideItem(Exists), g.HasModel), Is.EqualTo((CubeCraftState.GuideHeadStep.None, false)), "out of mode 1: the model goes");
        c.Set(1, 0, new CubeItemInfo { ItemId = 50100001, InstanceId = 11 }, dead: false);
        Assert.That(c.UpdateGuideItem(Exists), Is.EqualTo(CubeCraftState.GuideHeadStep.Show), "back in mode 1: built and shown again");
    }

    [Test]
    public void TheCellOfCubeModeOneIsTheGuidePointMovedTwoHundredDown()
    {
        var c = Building(new Owner());
        c.CreateGuide(1, 5L, new Vector3(310f, 460f, 150f), Vector3.Zero, 1); // guide at z 200
        c.Update();
        // x, y: +75 then cell 150: (385,535) -> (300,450); z: 200-200 = 0 -> 0
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(300f, 450f, 0f)));
    }

    [Test]
    public void TheCellFollowsTheGuideAsItMoves()
    {
        var c = Building(new Owner());
        var g = c.CreateGuide(1, 5L, new Vector3(0f, 0f, 150f), Vector3.Zero, 1);
        c.Update();
        var first = c.Current.Cell;
        g.Position = new Vector3(400f, -100f, 600f);
        c.Update();
        // x 475 -> 450; y -100 + 75 = -25, a negative y goes one cell down: -175 truncates to cell -1 = -150; z 400 -> 300
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(450f, -150f, 300f)));
        Assert.That(c.Current.Cell, Is.Not.EqualTo(first));
    }

    [Test]
    public void TheGuideRotationDoesNotMoveTheCellAsTheDistanceAheadIsZero()
    {
        var c = Building(new Owner());
        c.CreateGuide(1, 5L, new Vector3(310f, 460f, 150f), new Vector3(0f, 0f, 135f), 1);
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(300f, 450f, 0f)));
    }

    [Test]
    public void AGuideThatExistsBeforeTheCraftGivesItsCellAtTheStart()
    {
        var o = new Owner();
        var c = new CubeCraftState { Owner = o };
        c.NewPc();
        c.ModelAttached();
        c.Set(1, 0, new CubeItemInfo { ItemId = 1 }, dead: false);
        c.CreateGuide(1, 5L, new Vector3(310f, 460f, 150f), Vector3.Zero, 1);
        c.Set(1, 0, new CubeItemInfo { ItemId = 1 }, dead: false); // a new craft starts with the guide in place
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(300f, 450f, 0f)));
    }

    [Test]
    public void WithoutAGuideTheCellOfCubeModeOneStaysWhereItWas()
    {
        var c = Building(new Owner());
        c.Update();
        Assert.That(c.Current.Cell, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void CubeModeTwoStillTakesTheCellInFrontOfThePc()
    {
        var o = new Owner { Point = new Vector3(10f, 10f, 160f), RotZ = 90f };
        var c = new CubeCraftState { Owner = o };
        c.NewPc();
        c.ModelAttached();
        c.Set(2, 2, new CubeItemInfo { ItemId = 1 }, dead: false);
        c.CreateGuide(1, 5L, new Vector3(5000f, 5000f, 5000f), Vector3.Zero, 1);
        c.Update();
        // the held lift moves to the first free cell of its column, one down (FreeCell), the guide's point is not read
        Assert.That(c.Current.Cell, Is.EqualTo(new Vector3(150f, 0f, 0f)));
    }

    [Test]
    public void TheGuideSyncMovesTheGuideToTheRecordPoint()
    {
        var c = Building(new Owner());
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        var recs = new List<StateSync> { new() { Animation = 0x80, Position = new Vector3S(120, -40, 333) } };
        Assert.That(c.ApplyGuideSync(9, recs), Is.True);
        Assert.That(c.Guide.Position, Is.EqualTo(new Vector3(0f, 0f, 50f)), "the record waits for the guide's next frame");
        c.FloatStep(0.001);
        Assert.That(c.Guide.Position, Is.EqualTo(new Vector3(120f, -40f, 333f)));
    }

    // ---- another player's guide between its records -----------------------------------------------------------------------

    /// <summary>Another player's guide that stands (its create rise over), its owner's axes the world's.</summary>
    static CubeCraftState Remote(out CubeCraftState.ConstructionGuide g)
    {
        var c = new CubeCraftState { Owner = new Owner { IsLocal = false }, GuideMoveWorld = i => new Vector3(i.X, i.Y, 0f) };
        c.NewPc();
        g = c.CreateGuide(9, 42L, Vector3.Zero, Vector3.Zero, 50100001);
        g.RiseSpeed = 0f;
        return c;
    }

    static StateSync Record(short x, short y, short z, float moveX = 0f, float moveY = 0f, short rotation = 0, short ms = 100) => new()
    {
        State = 0x24, Animation = 0x80, Position = new Vector3S(x, y, z), Float1 = moveX, Float2 = moveY, Rotation = rotation, Unknown3 = ms,
    };

    /// <summary>StateFloat::vfunc_3 over the record's move input: the guide flies on between two records as a player's body walks on, and
    /// the record of the released key stops it at its point.</summary>
    [Test]
    public void AnotherPlayersGuideFliesOnBetweenRecordsAndStopsAtTheRelease()
    {
        var c = Remote(out var g);
        c.ApplyGuideSync(9, new[] { Record(100, 0, 300, moveX: 1f) });
        var at = new List<float>();
        for (int i = 0; i < 6; i++) { c.ReplayGuide(0.02f); at.Add(g.Position.X); }
        Assert.That(at[0], Is.GreaterThanOrEqualTo(100f));
        for (int i = 1; i < at.Count; i++)
            Assert.That(at[i] - at[i - 1], Is.EqualTo(CubeCraftState.GuideMoveSpeed * 0.02f * 100f).Within(0.01f), $"frame {i}: even steps, no jump");
        Assert.That(g.Position.Z, Is.EqualTo(300f));
        c.ApplyGuideSync(9, new[] { Record(170, 0, 300) });
        for (int i = 0; i < 10; i++) c.ReplayGuide(0.02f);
        Assert.That(g.Position, Is.EqualTo(new Vector3(170f, 0f, 300f)));
    }

    /// <summary>ReadShortDiv10: the record's rotation in tenths of a degree, on the guide with the record that carries it.</summary>
    [Test]
    public void AnotherPlayersGuideTurnsToTheRecordsRotation()
    {
        var c = Remote(out var g);
        c.ApplyGuideSync(9, new[] { Record(0, 0, 0, rotation: 1355) });
        Assert.That(g.Direction, Is.EqualTo(Vector3.Zero));
        Assert.That(c.ReplayGuide(0.02f), Is.True);
        Assert.That(g.Direction.Z, Is.EqualTo(135.5f).Within(0.001f));
    }

    /// <summary>The first record ends the rise of the create (a record carries no rise speed); without one the guide rises until it settles.</summary>
    [Test]
    public void AnotherPlayersGuideRisesOnItsCreateUntilARecord()
    {
        var c = new CubeCraftState { Owner = new Owner { IsLocal = false } };
        c.NewPc();
        var g = c.CreateGuide(9, 42L, Vector3.Zero, Vector3.Zero, 50100001);
        float z = g.Position.Z;
        Assert.That(g.RiseSpeed, Is.GreaterThan(0f));
        for (int i = 0; i < 200; i++) c.ReplayGuide(0.02f);
        Assert.That(g.Position.Z, Is.GreaterThan(z));
        Assert.That(c.ReplayGuide(0.02f), Is.False, "settled");
        g = c.CreateGuide(10, 42L, Vector3.Zero, Vector3.Zero, 50100001);
        c.ApplyGuideSync(10, new[] { Record(0, 0, 50) });
        for (int i = 0; i < 20; i++) c.ReplayGuide(0.02f);
        Assert.That(g.Position, Is.EqualTo(new Vector3(0f, 0f, 50f)));
    }

    /// <summary>A builder's flight of <paramref name="flight"/> seconds as its own client sends it (<see cref="GuideSyncRecorder"/>, 60
    /// frames a second), its records read after <paramref name="lateness"/> (by record), on another client. Returns how far
    /// past the flight's end the guide was drawn, the longest step back and the end's error.</summary>
    static (float Past, float Back, float End) Flown(float flight, PlayoutClock clock, params float[] lateness)
    {
        const float dt = 1f / 60f;
        var c = Remote(out var g);
        g.Received.Clock = clock;
        g.Position = Vector3.Zero;
        var recorder = new GuideSyncRecorder();
        var from = Vector3.Zero;
        var wire = new List<(float At, StateSync Record)>();
        float past = float.MinValue, back = 0f, last = 0f;
        int sent = 0, lastFlying = (int)MathF.Round((0.5f + flight) / dt);
        float end = (lastFlying - 30) * CubeCraftState.GuideMoveSpeed * 100f * dt;
        for (int i = 0; i < 180; i++)
        {
            var input = i >= 30 && i < lastFlying ? Vector3.UnitX : Vector3.Zero;
            // the state's step, then the record (LiveSession's order): a new input's record holds the point after its first step
            from += input * (CubeCraftState.GuideMoveSpeed * 100f * dt);
            if (recorder.Tick(dt, 0x24, input, false, from, 0f, 2, 0, out _) is { } r)
            {
                var copy = new StateSync { State = r.State, Animation = r.Animation, Position = r.Position, Float1 = r.Float1, Float2 = r.Float2, Unknown3 = r.Unknown3 };
                wire.Add((i * dt + (sent < lateness.Length ? lateness[sent] : 0f), copy));
                sent++;
            }
            for (int k = 0; k < wire.Count; k++)
                if (wire[k].At <= i * dt + 1e-4f) { c.ApplyGuideSync(9, new[] { wire[k].Record }); wire.RemoveAt(k--); }
            c.ReplayGuide(dt);
            back = MathF.Max(back, last - g.Drawn.X);
            last = g.Drawn.X;
            past = MathF.Max(past, last - end);
        }
        Assert.That(wire, Is.Empty);
        return (past, back, MathF.Abs(g.Drawn.X - end));
    }

    /// <summary>The client plays a record when it comes: a short flight's start goes out with its stop's record and the stop up to 100 ms after it,
    /// so the guide runs past the end and steps back. With the connection's clock the flight lasts as long as it did.</summary>
    [TestCase(0.05f)]
    [TestCase(0.1f)]
    [TestCase(0.35f)]
    [TestCase(1f)]
    public void AnotherPlayersGuideDoesNotRunPastItsStop(float flight)
    {
        var (past, back, end) = Flown(flight, new PlayoutClock());
        Assert.That((past < 6f, back < 1f, end < 1.01f), Is.EqualTo((true, true, true)), $"{past}, {back}, {end}");
    }

    [Test]
    public void TheClientsOwnQueueRunsAShortFlightPastItsEnd()
    {
        var (past, back, _) = Flown(0.05f, null);
        Assert.That(past, Is.GreaterThan(12f));
        Assert.That(back, Is.GreaterThan(12f));
    }

    /// <summary>A stop that comes 200 ms late on a connection whose clock knows such records: played in its time.</summary>
    [Test]
    public void AnotherPlayersGuideStopsInTimeOnAnUnevenConnection()
    {
        var clock = new PlayoutClock();
        for (int i = 0; i < 100; i++) clock.Sample(i % 10 == 0 ? 0.2 : 0);
        for (int i = 0; i < 200; i++) clock.Tick(0.02);
        Assert.That(clock.Delay, Is.EqualTo(0.205).Within(1e-6));
        float[] late = { 0f, 0f, 0.2f };   // the standing guide's first record, the start, the stop
        var (past, back, end) = Flown(0.5f, clock, late);
        Assert.That(past < 6f && back < 1f && end < 1.01f, Is.True, $"{past}, {back}, {end}");
        Assert.That(Flown(0.5f, null, late).Past, Is.GreaterThan(60f), "the client's queue: 200 ms at 350 a second");
    }

    /// <summary>A stop later than the clock allows for: the guide has run on, and it glides back over a few frames where
    /// the client puts it back in one.</summary>
    [Test]
    public void AGuidesLateStopIsDrawnAwayNotJumped()
    {
        var (past, back, end) = Flown(0.5f, new PlayoutClock(), 0f, 0f, 0.2f);
        Assert.That((past > 60f, back < 14f, end < 1.01f), Is.EqualTo((true, true, true)), $"{past}, {back}, {end}");
    }

    /// <summary>A builder who flies against the edge of the build cells and keeps the key pressed: its guide stands there, and so it
    /// does on another client, on an even frame rate and an uneven one. The client says nothing until the key is let go
    /// (cubecraft_1.cpp:426-447 compares the held record with m_pos98), so another player's guide flies on by 350 a second.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void AnotherPlayersGuideStandsAtTheBuildCellEdgeWithItsOwner(bool uneven)
    {
        var own = CubeLiftStepTests.BuildMode(new CubeLiftStepTests.Owner { Point = CubeLiftStepTests.At(11, 11, 1) }, CubeLiftStepTests.Plot());
        for (int i = 0; i < 600 && Math.Abs(own.Guide.RiseSpeed) > 0f; i++) own.FloatStep(1.0 / 60);
        var c = Remote(out var g);
        g.Received.Clock = new PlayoutClock();
        g.Position = own.Guide.Position;
        var recorder = new GuideSyncRecorder();
        float past = 0f, back = 0f, last = g.Drawn.X;
        int sent = 0, held = 0;
        for (int i = 0; i < 300; i++)
        {
            float dt = uneven && i % 3 != 0 ? 1f / 200f : 1f / 60f;
            var input = i is >= 20 and < 240 ? Vector3.UnitX : Vector3.Zero;
            own.FloatStep(dt, input, input);
            if (own.Guide.Busy) held++;
            if (recorder.Tick(dt, CubeCraftState.GuideFloatState, input, own.Guide.Busy, own.Guide.Position, 0f, 2, 0, out _) is { } r)
            {
                sent++;
                c.ApplyGuideSync(9, new[] { new StateSync { State = r.State, Animation = r.Animation, Position = r.Position, Float1 = r.Float1, Float2 = r.Float2, Unknown3 = r.Unknown3 } });
            }
            c.ReplayGuide(dt);
            back = MathF.Max(back, last - g.Drawn.X);
            last = g.Drawn.X;
            past = MathF.Max(past, last - own.Guide.Position.X);
        }
        Assert.That(held, Is.GreaterThan(60), "the owner's guide was held at the edge");
        Assert.That((past < 6f, back < 1.01f), Is.EqualTo((true, true)), $"{past}, {back}");
        Assert.That(last, Is.EqualTo(own.Guide.Position.X).Within(1.01f));
        Assert.That(sent, Is.InRange(3, 9), "the stand, the flight, the stop at the edge; a shorter frame may still take a last step");
    }

    /// <summary>PCBase::vfunc_68's world box (pcbase.cpp:1842-1862): a guide whose stop never comes ends at the field's bounds.</summary>
    [Test]
    public void AGuideDoesNotLeaveTheWorldBox()
    {
        var c = Remote(out var g);
        c.GuideWorldBox = () => (new Vector3(-500f, -500f, 0f), new Vector3(500f, 500f, 1000f));
        c.ApplyGuideSync(9, new[] { Record(0, 0, 300, moveX: 0.8f, moveY: 0.6f) });
        for (int i = 0; i < 600; i++) c.ReplayGuide(0.02f);
        Assert.That(g.Position.X, Is.InRange(490f, 500f));
        Assert.That(g.Position.Y, Is.InRange(490f, 500f), "each side on its own: it slides");
        Assert.That(g.Position.Z, Is.EqualTo(300f));
        var own = new CubeCraftState { Owner = new Owner(), GuideWorldBox = c.GuideWorldBox };
        own.NewPc();
        own.BuildContext = new CubeBuildContext { Massive = true };
        var mine = own.CreateGuide(9, 42L, Vector3.Zero, Vector3.Zero, 50100001);
        for (int i = 0; i < 600; i++) own.FloatStep(0.02, Vector3.UnitX, Vector3.UnitX);
        Assert.That(mine.Position.X, Is.InRange(490f, 500f), "the own guide's move reads the same box");
    }

    /// <summary>A guide that stands costs nothing, and one that flies allocates nothing.</summary>
    [Test]
    public void AnotherPlayersGuideDoesNoWorkWhileItStandsAndAllocatesNothing()
    {
        int asked = 0;
        var c = Remote(out var g);
        c.GuideMoveWorld = i => { asked++; return new Vector3(i.X, i.Y, 0f); };
        Assert.That(c.ReplayGuide(0.02f), Is.False, "no record yet");
        c.ApplyGuideSync(9, new[] { Record(100, 0, 300, moveX: 1f) });
        for (int i = 0; i < 100; i++) c.ReplayGuide(0.001f);
        Assert.That(asked, Is.EqualTo(100));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) c.ReplayGuide(0.001f);
        long flying = GC.GetAllocatedBytesForCurrentThread() - before;
        c.ApplyGuideSync(9, new[] { Record(170, 0, 300) });
        for (int i = 0; i < 20; i++) c.ReplayGuide(0.02f);
        asked = 0;
        int moved = 0;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) if (c.ReplayGuide(0.02f)) moved++;
        long standing = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That((flying, standing, asked, moved), Is.EqualTo((0L, 0L, 0, 0)));

        // with a clock and records on the way
        g.Received.Clock = new PlayoutClock();
        StateSync[] go = { Record(100, 0, 300, moveX: 1f) }, stop = { Record(170, 0, 300) };
        for (int n = 0; n < 2; n++) { c.ApplyGuideSync(9, go); c.ApplyGuideSync(9, stop); for (int i = 0; i < 100; i++) c.ReplayGuide(0.02f); }
        c.ApplyGuideSync(9, go);
        c.ApplyGuideSync(9, stop);
        before = GC.GetAllocatedBytesForCurrentThread();
        moved = 0;
        for (int i = 0; i < 200; i++) if (c.ReplayGuide(0.02f)) moved++;
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        Assert.That(moved, Is.InRange(1, 60), "and it rests again");
        Assert.That(g.Drawn, Is.EqualTo(new Vector3(170f, 0f, 300f)));
    }

    [Test]
    public void ASyncOfAnotherGuideIsDropped()
    {
        var c = Building(new Owner());
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        var recs = new List<StateSync> { new() { Animation = 0x80, Position = new Vector3S(120, -40, 333) } };
        Assert.That(c.ApplyGuideSync(10, recs), Is.False);
        Assert.That(c.Guide.Position, Is.EqualTo(new Vector3(0f, 0f, 50f)));
    }

    [Test]
    public void TheRemoveOfTheGuideLeavesTheBuildModeOfTheLocalPcWithItsCraft()
    {
        var c = Building(new Owner());
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        var r = c.RemoveGuide(9, ownerIsLocal: true, dead: false);
        Assert.That(c.Guide, Is.Null);
        Assert.That(r, Is.EqualTo(CubeCraftState.GuideRemoval.SendCraftModeOff));
        Assert.That(CubeCraftState.GuideEndedText, Is.EqualTo(0xbb2));
    }

    [Test]
    public void TheRemoveOfTheGuideOfAnotherPcSendsNothing()
    {
        var c = Building(new Owner());
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        Assert.That(c.RemoveGuide(9, ownerIsLocal: false, dead: false), Is.EqualTo(CubeCraftState.GuideRemoval.Removed));
        Assert.That(c.Guide, Is.Null);
    }

    [Test]
    public void TheRemoveOfTheLocalGuideWithoutAnActiveCraftOnlyDropsTheGuide()
    {
        var c = new CubeCraftState { Owner = new Owner() };
        c.NewPc();
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        Assert.That(c.RemoveGuide(9, ownerIsLocal: true, dead: false), Is.EqualTo(CubeCraftState.GuideRemoval.Removed));
    }

    [Test]
    public void TheRemoveOfAnyGuideOfTheLocalPcEndsItsActiveCraft()
    {
        // OnGuideObject mode 1's end runs for every guide type (scenestategame.cpp:12334-12338): a skill magic guide's
        // remove, with no construction guide at all, still ends the local builder's craft
        var c = Building(new Owner());
        Assert.That(c.Guide, Is.Null);
        Assert.That(c.GuideRemovedEndsCraft(ownerIsLocal: true, dead: false), Is.True);
        Assert.That(c.GuideRemovedEndsCraft(ownerIsLocal: false, dead: false), Is.False);
        Assert.That(c.GuideRemovedEndsCraft(ownerIsLocal: true, dead: true), Is.False);
        var idle = new CubeCraftState { Owner = new Owner() };
        idle.NewPc();
        Assert.That(idle.GuideRemovedEndsCraft(ownerIsLocal: true, dead: false), Is.False);
    }

    [Test]
    public void TheRemoveOfAnUnknownGuideIsDropped()
    {
        var c = Building(new Owner());
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        Assert.That(c.RemoveGuide(8, ownerIsLocal: true, dead: false), Is.EqualTo(CubeCraftState.GuideRemoval.None));
        Assert.That(c.Guide, Is.Not.Null);
    }

    [Test]
    public void ANewPcHasNoGuide()
    {
        var c = Building(new Owner());
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        c.NewPc();
        Assert.That(c.Guide, Is.Null);
    }

    [Test]
    public void ConfirmingInCubeModeOneNoLongerStopsAtTheMissingGuideOnceTheGuideIsThere()
    {
        var c = Building(new Owner());
        Assert.That(c.ConfirmPlacement(false, _ => null, out _), Is.EqualTo(CubeCraftState.PlacementStop.NoConstructionGuide));
        c.CreateGuide(9, 5L, Vector3.Zero, Vector3.Zero, 1);
        Assert.That(c.ConfirmPlacement(false, _ => null, out _), Is.Not.EqualTo(CubeCraftState.PlacementStop.NoConstructionGuide));
    }

    [Test]
    public void TheCraftModeAnswerSetsTheModeAndRebuildsTheCarriedModel()
    {
        var o = new Owner();
        var c = new CubeCraftState { Owner = o };
        c.NewPc();
        c.ModelAttached();
        c.Set(2, 1, new CubeItemInfo { ItemId = 7 }, dead: false);
        Assert.That(c.Current.CarriesItemModel, Is.False);
        int changed = 0;
        c.CraftChanged = () => changed++;
        c.SetCraftMode(0);
        Assert.That(c.Current.Mode, Is.EqualTo(0));
        Assert.That(c.Current.CarriesItemModel, Is.True);
        Assert.That(changed, Is.EqualTo(1));
    }

    [Test]
    public void TheCraftModeAnswerWithoutACraftDoesNothing()
    {
        var c = new CubeCraftState { Owner = new Owner() };
        c.NewPc();
        Assert.That(() => c.SetCraftMode(2), Throws.Nothing);
        Assert.That(c.Current, Is.Null);
    }

    [Test]
    public void TheCraftItemAnswerCopiesANewItemAndRebuilds()
    {
        var c = Building(new Owner(), craftMode: 0);
        bool? selected = null;
        c.CraftChanged = () => selected = true;
        var item = new CubeItemInfo { ItemId = 50100002, InstanceId = 44 };
        Assert.That(c.SetCraftItem(item), Is.True);
        Assert.That(c.Current.Item.ItemId, Is.EqualTo(50100002));
        Assert.That(c.Current.Item.InstanceId, Is.EqualTo(44));
        Assert.That(c.Current.Item, Is.Not.SameAs(item));
        Assert.That(selected, Is.True);
    }

    [Test]
    public void TheCraftItemAnswerOfTheSameInstanceAndItemChangesNothing()
    {
        var c = Building(new Owner(), craftMode: 0);
        var item = new CubeItemInfo { ItemId = 50100002, InstanceId = 44 };
        c.SetCraftItem(item);
        int changed = 0;
        c.CraftChanged = () => changed++;
        Assert.That(c.SetCraftItem(new CubeItemInfo { ItemId = 50100002, InstanceId = 44, Count = 9 }), Is.False);
        Assert.That(changed, Is.EqualTo(0));
    }

    [Test]
    public void ANullCraftItemClearsTheItem()
    {
        var c = Building(new Owner(), craftMode: 0);
        c.SetCraftItem(new CubeItemInfo { ItemId = 50100002, InstanceId = 44 });
        c.SetCraftItem(null);
        Assert.That(c.Current.Item.ItemId, Is.EqualTo(0));
    }

    /// <summary>CConstructionGuideObject::FUN_1410a3190 (cubecraft_1.cpp:717-760): the lift node turns, against the guide's own
    /// rotation z, to the guide's z plus the item's staticAngle snapped to 90 away from 0; the snap of the guide's z alone
    /// without item data; nothing without a guide.</summary>
    [Test]
    public void TheLiftNodeTurnsToTheSnappedGuideRotationPlusTheStaticAngle()
    {
        var c = Building(new Owner());
        Assert.That(c.GuideLiftYaw(null, null), Is.Zero, "no guide");
        var g = c.CreateGuide(1, 5L, new Vector3(0f, 0f, 150f), new Vector3(0f, 0f, 100f), 50100001);
        c.Update();
        Assert.That(c.GuideLiftYaw(null, null), Is.EqualTo(80f), "180 - 100");
        Assert.That(c.GuideLiftYaw(new Items.ItemData { InstallStaticAngle = 45f }, null), Is.EqualTo(80f), "145 snaps to 180");
        Assert.That(c.GuideLiftYaw(new Items.ItemData { InstallStaticAngle = -20f }, null), Is.EqualTo(-10f), "80 snaps to 90");
        g.Direction = new Vector3(0f, 0f, -30f);
        Assert.That(c.GuideLiftYaw(null, null), Is.EqualTo(-60f), "-30 snaps away from 0 to -90");
    }

    /// <summary>FUN_1410a3190's attachable branch (:735-748): the side of the craft's cell (FUN_1410ba5f0) against the guide's z,
    /// its angle (DirectionToAngle) less the guide's z; with no cube map the snap is left.</summary>
    [Test]
    public void AnAttachableItemTurnsTheLiftNodeToTheSideOfTheWallBesideTheCell()
    {
        var c = Building(new Owner());
        c.CreateGuide(1, 5L, new Vector3(0f, 0f, 350f), new Vector3(0f, 0f, 100f), 50100001);
        c.Update();
        var cell = CubeCell.Of(c.Current.Cell);
        var wall = new Items.ItemData { Id = 50200001, InstallWall = 1 };
        var map = new CubeCellMap { ItemDataOf = id => id == wall.Id ? wall : null };
        Assert.That(map.Place(CubeCell.Key(cell.X + 1, cell.Y, cell.Z), new CubeItemInfo { ItemId = wall.Id, InstanceId = 1, Count = 1 }, _ => true), Is.True);
        var attach = new Items.ItemData { InstallAttachable = 1 };
        // 100 rounds to 180 (north, side 2) and the walk north, east finds the wall east: side 3, angle 90
        Assert.That(c.GuideLiftYaw(attach, map), Is.EqualTo(-10f));
        Assert.That(c.GuideLiftYaw(attach, new CubeCellMap()), Is.EqualTo(-100f), "no wall: side 0, angle 0");
        Assert.That(c.GuideLiftYaw(attach, null), Is.EqualTo(80f), "no map: the snap");
    }

    /// <summary>FUN_1410a2440 (:599-615): the item's model hangs on the lift node only in cube mode 1, once the item has data,
    /// and not for an empty item; another player's guide the same (vfunc_53 runs it for any owner, :899-913).</summary>
    [Test]
    public void TheGuideHoldsTheItemModelOnlyForAnItemWithDataInCubeModeOne()
    {
        foreach (bool local in new[] { true, false })
        {
            var c = Building(new Owner { IsLocal = local });
            var g = c.CreateGuide(1, 5L, new Vector3(0f, 0f, 150f), Vector3.Zero, 50100001);
            Assert.That(g.ShowsItemModel, Is.False, "before the update");
            c.UpdateGuideItem(_ => false);
            Assert.That(g.ShowsItemModel, Is.False, "no item data");
            c.UpdateGuideItem(_ => true);
            Assert.That((g.ShowsItemModel, g.Item.ItemId), Is.EqualTo((true, 50100001)), local ? "local" : "remote");
            c.SetCraftItem(new CubeItemInfo());
            c.UpdateGuideItem(_ => true);
            Assert.That(g.ShowsItemModel, Is.False, "an empty item");
        }
        Assert.That((CubeCraftState.ConstructionGuide.ModelKfm, CubeCraftState.ConstructionGuide.IdleSequence,
            CubeCraftState.ConstructionGuide.LiftNodeZ, CubeCraftState.ConstructionGuide.ItemScale),
            Is.EqualTo(("60100001_ChocoDuckyBall", "Idle_A", -100f, 0.5f)), "cubecraft_1.cpp:546-548, :806-821, :609");
    }

    [Test]
    public void AFailingModelLoadIsTriedOnceForItsGuide()
    {
        var g = new CubeCraftState.ConstructionGuide { Id = 7 };
        int tries = 0;
        for (int frame = 0; frame < 5; frame++)
            Assert.That(g.LoadModel<object>(() => { tries++; return null; }), Is.Null, $"frame {frame}");
        Assert.That((tries, g.ModelLoadFailed), Is.EqualTo((1, true)), "the empty load is not repeated each frame");

        var next = new CubeCraftState.ConstructionGuide { Id = 8 };
        var actor = new object();
        Assert.That(next.LoadModel(() => { tries++; return actor; }), Is.SameAs(actor), "a new guide tries again");
        Assert.That((tries, next.ModelLoadFailed), Is.EqualTo((2, false)));
    }
}

/// <summary>The guide model and the lift effect every data set has: FUN_1410a1ee0's kfm (cubecraft_1.cpp:546) and vfunc_11's
/// CommonResource key (:801-805).</summary>
[DataFixture]
public class ConstructionGuideDataTests
{
    [Test]
    [GameData]
    public void TheGuideModelAndItsLiftEffectAreInTheData()
    {
        var packs = TestData.Packs(DataSets.Dir());
        string kfm = CubeCraftState.ConstructionGuide.ModelKfm.ToLowerInvariant() + ".kfm";
        var found = new[] { "Resource/Model/Npc", "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" }
            .Select(a => packs.FindByFileName(a, kfm)).FirstOrDefault(e => e != null);
        Assert.That(found, Is.Not.Null, kfm);
        string fx = GameTables.Shared(packs, "en").CommonResource(CubeCraftState.ConstructionGuide.LiftEffectKey);
        Assert.That(fx, Is.Not.Empty);
    }
}
