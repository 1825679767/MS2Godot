using System.Numerics;
using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// StateUseFurniture (state 0x29; stateusefurnituredata.cpp:167-358): the enter (vfunc_4), the seated pose on the bone
/// (vfunc_3, :237-275), the own PC's input (vfunc_8, :287-315), the exit (vfunc_5, :318-358) and MyPC::SendFunctionCube's
/// mode 5 (mypc.cpp:2835-2856).
/// </summary>
public class UseFurnitureStateTests
{
    static ObjectData BedObject() => ObjectData.Parse(XDocument.Parse("""
        <ms2>
          <FunctionCube ControlType="Switch" StateChangeAction="ActionKey" DefaultState="0">
            <firstPCAnimation firstAnimation="Lie_A" firstPCBone="Seat01" firstEmotionID="Sleep" firstEffectStart="eff_start.nif" firstEffectEnd="eff_end.nif"
                              firstUsePCMove="1" firstPCTranslation="10,0,25" firstPCRotation="0,0,15" />
          </FunctionCube>
        </ms2>
        """), 5001);

    static FunctionCubes MakeCubes(out string key, Vector3 pos, float rotDeg = 90f)
    {
        var cubes = new FunctionCubes();
        var cellKey = CubeCell.Key(2, 3, 1);
        var placed = cubes.Place(cellKey, itemSubtype: 5, BedObject(), itemId: 50400100, owner: 100, pos, rotDeg);
        key = placed!.Id;
        return cubes;
    }

    // The client's column form (counter-clockwise, v' = M v): EulerToMatrix(e) = Rx(e.x) * Ry(e.y) * Rz(e.z)
    // (statecoupleemotion.cpp:1034-1042), computed in double apart from the port's System.Numerics.
    static double[,] Rx(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new[,] { { 1, 0, 0 }, { 0, c, -s }, { 0, s, c } }; }
    static double[,] Ry(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new[,] { { c, 0, s }, { 0, 1, 0 }, { -s, 0, c } }; }
    static double[,] Rz(double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new[,] { { c, -s, 0 }, { s, c, 0 }, { 0, 0, 1 } }; }
    static double[,] Mul(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                for (int k = 0; k < 3; k++)
                    r[i, j] += a[i, k] * b[k, j];
        return r;
    }

    /// <summary>vfunc_3 (:237-275) in the column form: <c>kRot = B * EulerToMatrix(rot)</c>, the unit columns its axes,
    /// <c>pos = bone + axisY * -t.y + axisX * t.x + axisZ * t.z</c>.</summary>
    static Vector3 ClientPose(Vector3 bone, double[,] boneRot, Vector3 t, Vector3 rotDeg)
    {
        var m = Mul(boneRot, Mul(Rx(rotDeg.X), Mul(Ry(rotDeg.Y), Rz(rotDeg.Z))));
        double x = bone.X + m[0, 0] * t.X - m[0, 1] * t.Y + m[0, 2] * t.Z;
        double y = bone.Y + m[1, 0] * t.X - m[1, 1] * t.Y + m[1, 2] * t.Z;
        double z = bone.Z + m[2, 0] * t.X - m[2, 1] * t.Y + m[2, 2] * t.Z;
        return new Vector3((float)x, (float)y, (float)z);
    }

    static void AssertNear(Vector3 got, Vector3 want, float tol = 1e-3f)
    {
        Assert.That(got.X, Is.EqualTo(want.X).Within(tol), "x");
        Assert.That(got.Y, Is.EqualTo(want.Y).Within(tol), "y");
        Assert.That(got.Z, Is.EqualTo(want.Z).Within(tol), "z");
    }

    static Ms2.Formats.Model.Xform X(double x, double y, double z, params double[] r) =>
        new(new Ms2.Formats.Model.Vec3(x, y, z), r.Length == 9 ? r : new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, 1);

    /// <summary>A NIF with a scene root lifted 10 up and a bone "Ride_A" 5 along X, turned 90 degrees about X.</summary>
    static Ms2.Formats.Model.ModelData RideModel() => new()
    {
        RootName = "Scene Root",
        RootLocal = X(0, 0, 10),
        Bones =
        {
            new Ms2.Formats.Model.ModelBone { Name = "Dummy01", FileName = "Dummy01", World = X(1, 1, 1) },
            // Name made unique per model; the lookup compares the file's name (GetObjectByName)
            new Ms2.Formats.Model.ModelBone { Name = "Ride_A#1", FileName = "Ride_A", World = X(5, 0, 0, 1, 0, 0, 0, 0, -1, 0, 1, 0) },
        },
    };

    [Test]
    public void ModelBoneIsPlacedByTheCubeAndTheSceneRoot()
    {
        // the cube turned 90 degrees about Z at (100, 200, 0)
        var placement = X(100, 200, 0, 0, -1, 0, 1, 0, 0, 0, 0, 1);
        var find = UseFurnitureState.FindModelBone(RideModel(), placement, "Ride_A", out var pos, out var rot);
        Assert.That(find, Is.EqualTo(UseFurnitureState.BoneFind.Found));
        AssertNear(pos, new Vector3(100f, 205f, 10f));
        // row i = the image of axis i: Rz(90) * Rx(90) takes X to Y, Y to Z and Z to X
        AssertNear(UseFurnitureState.Row(rot, 0), Vector3.UnitY);
        AssertNear(UseFurnitureState.Row(rot, 1), Vector3.UnitZ);
        AssertNear(UseFurnitureState.Row(rot, 2), Vector3.UnitX);
        AssertNear(Vector3.TransformNormal(Vector3.UnitX, rot), Vector3.UnitY);
        Assert.That(rot.Translation, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void ModelBoneLookupMissesAndTheSceneRoot()
    {
        var placement = X(100, 200, 0);
        Assert.That(UseFurnitureState.FindModelBone(RideModel(), placement, "Ride_B", out _, out _), Is.EqualTo(UseFurnitureState.BoneFind.NoBone));
        Assert.That(UseFurnitureState.FindModelBone(RideModel(), placement, "Ride_A#1", out _, out _), Is.EqualTo(UseFurnitureState.BoneFind.NoBone),
            "the port's unique name is not the file's");
        Assert.That(UseFurnitureState.FindModelBone(null, placement, "Ride_A", out _, out _), Is.EqualTo(UseFurnitureState.BoneFind.NoNode));
        // GetObjectByName tests the scene root itself first
        Assert.That(UseFurnitureState.FindModelBone(RideModel(), placement, "Scene Root", out var pos, out var rot), Is.EqualTo(UseFurnitureState.BoneFind.Found));
        AssertNear(pos, new Vector3(100f, 200f, 10f));
        Assert.That(rot, Is.EqualTo(Matrix4x4.Identity));
    }

    #region the review's cases (compile on the first port, fail at run time on it)

    [Test]
    public void PoseRotatesTheTranslationByPitchAndRollToo()
    {
        // firstPCRotation (90, 90, 0) and firstPCTranslation (100, 0, 0) on an unturned bone: the client's axisX is
        // Rx(90) * Ry(90) * (1, 0, 0) = (0, 1, 0), so the PC sits 100 along +Y
        var (pos, _) = UseFurnitureState.ComputeBonePose(Vector3.Zero, 0f, new Vector3(100f, 0f, 0f), new Vector3(90f, 90f, 0f));
        AssertNear(pos, new Vector3(0f, 100f, 0f));
    }

    [Test]
    public void PoseWithPitchOnATurnedBoneMatchesTheClientColumnForm()
    {
        var bone = new Vector3(300f, 450f, 150f);
        var t = new Vector3(10f, 5f, 25f);
        var rot = new Vector3(20f, 10f, 15f);
        const float boneYaw = 30f;
        var (pos, _) = UseFurnitureState.ComputeBonePose(bone, boneYaw, t, rot);
        AssertNear(pos, ClientPose(bone, Rz(boneYaw), t, rot));
    }

    [Test]
    public void EnterWithoutTheCubeSendsNoModeFiveAndPlaysNoEndEffect()
    {
        // vfunc_5 (:323-347): the end effect, the mode 5 and the restore only with m_spCube (FindCube at the enter)
        var cubes = MakeCubes(out _, new Vector3(300f, 450f, 150f));
        var st = new UseFurnitureState();
        st.Enter("9_9_9", cubes, new Vector3(1f, 2f, 3f));
        var exit = st.Exit(isOwnPc: true);
        Assert.That(exit.WasActive, Is.True);
        Assert.That(exit.HadCube, Is.False);
        Assert.That(exit.SendEndPacket, Is.False);
        Assert.That(exit.EndEffect, Is.EqualTo(""));
    }

    [Test]
    public void ASecondEnterKeepsTheFirstSavedPosition()
    {
        // CStateManager::ChangeState unforced (statemanager.cpp:297): a PC already in 0x29 does not enter it again
        var cubes = MakeCubes(out string key, new Vector3(300f, 450f, 150f));
        var st = new UseFurnitureState();
        var first = new Vector3(100f, 200f, 150f);
        st.Enter(key, cubes, first);
        st.Enter(key, cubes, new Vector3(300f, 450f, 175f));
        Assert.That(st.SavedPosition, Is.EqualTo(first));
        Assert.That(st.Exit(isOwnPc: true).RestorePosition, Is.EqualTo(first));
    }

    [Test]
    public void TheChannelLeaveModeFiveIsNotSentAgainByTheExit()
    {
        // MyPC::SendFunctionCube (mypc.cpp:2835-2856) sends the leave's mode 5; the state's exit after it sends none
        var cubes = MakeCubes(out string key, new Vector3(300f, 450f, 150f));
        var st = new UseFurnitureState();
        st.Enter(key, cubes, new Vector3(100f, 200f, 150f));
        Assert.That(st.BuildChannelLeavePacket(), Is.Not.Null);
        var exit = st.Exit(isOwnPc: true);
        Assert.That(exit.WasActive, Is.True);
        Assert.That(exit.SendEndPacket, Is.False);
    }

    #endregion

    [Test]
    public void OwnEnterReadsFirstAnimation()
    {
        var cubes = MakeCubes(out string key, new Vector3(300f, 450f, 150f), 90f);
        var st = new UseFurnitureState();
        var saved = new Vector3(100f, 200f, 150f);

        var enter = st.Enter(key, cubes, saved);
        Assert.That(enter.Entered, Is.True);
        Assert.That(enter.HasCube, Is.True);
        Assert.That(st.Active, Is.True);
        Assert.That(st.FurnitureKey, Is.EqualTo(key));
        Assert.That(st.SavedPosition, Is.EqualTo(saved));
        Assert.That(st.BoneName, Is.EqualTo("Seat01"));
        Assert.That(st.UsePcMove, Is.True);
        Assert.That(st.Translation, Is.EqualTo(new Vector3(10f, 0f, 25f)));
        Assert.That(st.RotationDeg, Is.EqualTo(new Vector3(0f, 0f, 15f)));
        Assert.That(st.EndEffect, Is.EqualTo("eff_end.nif"));
        Assert.That(enter.Animation, Is.EqualTo("Lie_A"));
        Assert.That(enter.EmotionId, Is.EqualTo("Sleep"));
        Assert.That(enter.StartEffect, Is.EqualTo("eff_start.nif"));

        var again = st.Enter(key, cubes, Vector3.Zero);
        Assert.That(again.Entered, Is.False);
        Assert.That(again.StartEffect, Is.EqualTo(""));
    }

    [Test]
    public void PoseOnABoneMatrixMatchesTheClientAndItsEulerRebuildsTheRotation()
    {
        // a bone turned about all three axes
        var bone = new Vector3(-40f, 12f, 300f);
        var t = new Vector3(-7f, 30f, 11f);
        var rot = new Vector3(-35f, 25f, 120f);
        const float Rad = MathF.PI / 180f;
        var boneRow = Matrix4x4.CreateRotationZ(70f * Rad) * Matrix4x4.CreateRotationY(-15f * Rad) * Matrix4x4.CreateRotationX(40f * Rad);
        var boneCol = Mul(Rx(40), Mul(Ry(-15), Rz(70)));

        var pose = UseFurnitureState.ComputeBonePose(bone, boneRow, t, rot);
        AssertNear(pose.Position, ClientPose(bone, boneCol, t, rot));

        // kDir (FUN_140a0b1f0) is the euler whose EulerToMatrix is kRot
        var e = pose.EulerDeg;
        var back = Mul(Rx(e.X), Mul(Ry(e.Y), Rz(e.Z)));
        var want = Mul(boneCol, Mul(Rx(rot.X), Mul(Ry(rot.Y), Rz(rot.Z))));
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                Assert.That(back[i, j], Is.EqualTo(want[i, j]).Within(1e-4), $"m{i}{j}");
    }

    [Test]
    public void EulerOfAZRotationIsItsYaw()
    {
        var pose = UseFurnitureState.ComputeBonePose(new Vector3(300f, 450f, 150f), 90f, new Vector3(10f, 0f, 25f), new Vector3(0f, 0f, 15f));
        Assert.That(pose.EulerDeg.X, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(pose.EulerDeg.Y, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(pose.EulerDeg.Z, Is.EqualTo(105f).Within(1e-3f));
        float rad = 105f * (MathF.PI / 180f);
        AssertNear(pose.Position, new Vector3(300f + 10f * MathF.Cos(rad), 450f + 10f * MathF.Sin(rad), 175f));
    }

    [Test]
    public void OwnInputFollowsTheClientOrder()
    {
        // vfunc_8 (:287-315): up, down, jump on the ground, move, the crawl key, else the skill poll
        var cubes = MakeCubes(out string key, new Vector3(300f, 450f, 150f));
        var st = new UseFurnitureState();
        Assert.That(st.CheckOwnInput(true, true, true, true, true, true), Is.EqualTo(UseFurnitureState.OwnInput.None));
        st.Enter(key, cubes, Vector3.Zero);
        Assert.That(st.CheckOwnInput(true, true, true, true, true, true), Is.EqualTo(UseFurnitureState.OwnInput.TakeUp));
        Assert.That(st.CheckOwnInput(false, true, true, true, true, true), Is.EqualTo(UseFurnitureState.OwnInput.TakeDown));
        Assert.That(st.CheckOwnInput(false, false, true, true, true, true), Is.EqualTo(UseFurnitureState.OwnInput.Jump));
        // the jump needs the ground (FUN_141671a30)
        Assert.That(st.CheckOwnInput(false, false, false, true, true, true), Is.EqualTo(UseFurnitureState.OwnInput.Move));
        Assert.That(st.CheckOwnInput(false, false, false, true, false, true), Is.EqualTo(UseFurnitureState.OwnInput.Crawl));
        Assert.That(st.CheckOwnInput(false, false, false, true, false, false), Is.EqualTo(UseFurnitureState.OwnInput.CastPoll));
        Assert.That(st.CheckOwnInput(false, false, true, false, false, false), Is.EqualTo(UseFurnitureState.OwnInput.CastPoll));
    }

    [Test]
    public void ExitWithTheCubeRestoresStopsAndSendsModeFiveOnce()
    {
        var cubes = MakeCubes(out string key, new Vector3(300f, 450f, 150f));
        var saved = new Vector3(120f, 240f, 150f);
        var st = new UseFurnitureState();
        st.Enter(key, cubes, saved);
        st.ActiveEffectHandle = 77;
        var exit = st.Exit(isOwnPc: true);
        Assert.That((exit.WasActive, exit.HadCube, exit.SendEndPacket, exit.CubeKey, exit.StopEffectHandle, exit.EndEffect, exit.RestorePosition),
            Is.EqualTo((true, true, true, key, 77, "eff_end.nif", saved)));
        Assert.That(st.Active, Is.False);
        Assert.That(st.ActiveEffectHandle, Is.Zero);

        // the exit runs once: a second teardown (death, field leave, relogin) is a no-op
        var again = st.Exit(isOwnPc: true);
        Assert.That((again.WasActive, again.SendEndPacket, again.StopEffectHandle), Is.EqualTo((false, false, 0)));

        // a remote PC's exit never sends the own PC's mode 5, its end effect still plays
        st.Enter(key, cubes, saved);
        var remote = st.Exit(isOwnPc: false);
        Assert.That((remote.WasActive, remote.HadCube, remote.SendEndPacket, remote.EndEffect), Is.EqualTo((true, true, false, "eff_end.nif")));

        // a new entry after the leave's mode 5 sends its own again
        st.Enter(key, cubes, saved);
        st.BuildChannelLeavePacket();
        st.Exit(isOwnPc: true);
        st.Enter(key, cubes, saved);
        Assert.That(st.Exit(isOwnPc: true).SendEndPacket, Is.True);
    }

    [Test]
    public void ChannelLeavePacketIsModeFiveWithTheKey()
    {
        var cubes = MakeCubes(out string key, new Vector3(300f, 450f, 150f));
        var st = new UseFurnitureState();
        Assert.That(st.BuildChannelLeavePacket(), Is.Null);
        st.Enter(key, cubes, Vector3.Zero);
        var pkt = st.BuildChannelLeavePacket();
        Assert.That(pkt, Is.Not.Null);
        var w = new ByteWriter();
        pkt!.Write(w);
        var br = new ByteReader(w.ToArray());
        Assert.That(br.ReadByte(), Is.EqualTo(5));
        Assert.That(br.ReadInt(), Is.EqualTo(1));
        Assert.That(br.ReadUnicodeString(), Is.EqualTo(key));
        Assert.That(br.ReadByte(), Is.EqualTo(1));
    }

    // StateUseFurniture::AnimActivated (:361-375) and vfunc_3's sync (:212-229): the PC's sequence takes the cube's time once
    // after the furniture sequence activated, which is at its transition's end (NiActorManager.cpp:498-507).

    static UseFurnitureState Entered()
    {
        var cubes = MakeCubes(out var key, new Vector3(300f, 450f, 150f));
        var st = new UseFurnitureState();
        st.Enter(key, cubes, new Vector3(100f, 200f, 150f));
        return st;
    }

    [Test]
    public void ActivationWaitsForTheTransitionEnd()
    {
        var st = Entered();
        st.AnimationStarted("Lie_A", now: 10, transitionSeconds: 0.1);
        st.TickActivation(10.05, "Lie_A", transitionRuns: false);
        Assert.That(st.PhaseSyncPending, Is.False, "the transition still runs");
        st.TickActivation(10.2, "Lie_A", transitionRuns: true);
        Assert.That(st.PhaseSyncPending, Is.False, "a held BLEND destination is not active yet");
        st.TickActivation(10.2, "Lie_A", transitionRuns: false);
        Assert.That(st.PhaseSyncPending, Is.True);
        Assert.That(st.ActivationPending, Is.False);
    }

    [Test]
    public void ActivationComparesTheNameCaseSensitive()
    {
        var st = Entered();
        st.AnimationStarted("lie_a", 0, 0);
        st.TickActivation(0, "lie_a", false);
        Assert.That(st.PhaseSyncPending, Is.False, "UfEqual compares with the case kept (triggeractioncli.cpp:1381-1386)");
    }

    [Test]
    public void AnotherSequenceCancelsTheActivation()
    {
        var st = Entered();
        st.AnimationStarted("Lie_A", 0, 0.1);
        st.TickActivation(0.05, "Emotion_Dance_A", false);
        Assert.That(st.ActivationPending, Is.False);
        st.TickActivation(1, "Lie_A", false);
        Assert.That(st.PhaseSyncPending, Is.False);
    }

    [Test]
    public void SyncTakesTheCubeTimeOnce()
    {
        var st = Entered();
        st.AnimationStarted("Lie_A", 0, 0);
        st.TickActivation(0, "Lie_A", false);
        int calls = 0;
        bool NoActor(string k, out double t) { calls++; t = 0; return false; }
        bool Playing(string k, out double t) { calls++; t = 1.25; return true; }
        Assert.That(st.TakePhaseSync(NoActor, out _), Is.False);
        Assert.That(st.PhaseSyncPending, Is.True, "a cube with no actor keeps the sync pending");
        Assert.That(st.TakePhaseSync(Playing, out double seconds), Is.True);
        Assert.That(seconds, Is.EqualTo(1.25));
        Assert.That(st.TakePhaseSync(Playing, out _), Is.False, "m_n64 = 0 after the sync");
        Assert.That(calls, Is.EqualTo(2));
    }

    [Test]
    public void ExitAndEnterClearTheSync()
    {
        var st = Entered();
        st.AnimationStarted("Lie_A", 0, 0);
        st.TickActivation(0, "Lie_A", false);
        st.Exit(isOwnPc: true);
        Assert.That(st.PhaseSyncPending, Is.False);
        st.AnimationStarted("Lie_A", 0, 0);
        Assert.That(st.ActivationPending, Is.False, "outside the state nothing starts");
        var cubes = MakeCubes(out var key, new Vector3(300f, 450f, 150f));
        st.Enter(key, cubes, Vector3.Zero);
        st.AnimationStarted("Lie_A", 0, 0.5);
        st.Exit(isOwnPc: true);
        st.Enter(key, cubes, Vector3.Zero);
        Assert.That(st.ActivationPending || st.PhaseSyncPending, Is.False, "m_n64 = 0 at the entry (:170)");
    }

    [Test]
    public void NoCubeNoSync()
    {
        var st = new UseFurnitureState();
        st.Enter("9_9_9", new FunctionCubes(), Vector3.Zero);
        st.AnimationStarted("Lie_A", 0, 0);
        st.TickActivation(0, "Lie_A", false);
        Assert.That(st.PhaseSyncPending, Is.False);
    }

    [TestCase(0.5, 2.0, true, 0.5)]
    [TestCase(5.5, 2.0, true, 1.5)]
    [TestCase(5.5, 2.0, false, 2.0)]
    [TestCase(-1.0, 2.0, true, 0.0)]
    [TestCase(1.0, 0.0, true, 0.0)]
    public void SequenceTimeWrapsALoopAndClampsAClamp(double seconds, double length, bool loop, double want) =>
        Assert.That(UseFurnitureState.SequenceTimeAt(seconds, length, loop), Is.EqualTo(want).Within(1e-9));

}

/// <summary>The use-move furniture NIFs' <c>firstPCBone</c> as <see cref="UseFurnitureState.FindModelBone"/> finds it in the data.</summary>
[DataFixture]
public class UseFurnitureBoneDataTests
{
    [TestCase("common/functobj/ke_functobj_bath_a01/ke_functobj_bath_a01.nif", "Ride_A")]
    [TestCase("common/functobj/ke_functobj_massage_a01/ke_functobj_massage_a01.nif", "Ride_A")]
    [TestCase("common/functobj/ke_functobj_shower_a01/ke_functobj_shower_a01.nif", "ch_position")]
    [GameData]
    public void FurnitureNifHasItsPcBone(string entry, string bone)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        if (!packs.Exists("Resource/Model/Map", entry)) Assert.Ignore($"{entry} is not in this data set");
        var md = Ms2.Formats.Model.ModelData.Load(Ms2.Formats.Nif.NifFile.Load(new Ms2.Formats.Nif.NifSpec(nx), packs.Read("Resource/Model/Map", entry)));
        var placement = new Ms2.Formats.Model.Xform(new Ms2.Formats.Model.Vec3(300, 450, 150), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, 1);
        Assert.That(UseFurnitureState.FindModelBone(md, placement, bone, out _, out _), Is.EqualTo(UseFurnitureState.BoneFind.Found));
    }
}
