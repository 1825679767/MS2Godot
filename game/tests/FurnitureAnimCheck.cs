using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Guide;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2.Net.Packets;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/furniture_anim.tscn) of the whole furniture list: every object whose FunctionCube has a
/// <c>firstPCAnimation firstAnimation</c> (the cubes FunctionCube mode 6 puts into StateUseFurniture 0x29), on a male and a
/// female own pc. StateUseFurniture::vfunc_4 (stateusefurnituredata.cpp:188-190) plays the name through PCBase::PlayAnimation
/// (CAnimationManager::PlayAnimation, animationmanager.cpp:238-290), so after <see cref="Player.EnterUseFurniture"/> the body
/// must play that sequence: the clip of the body's kf named in lower case, playing, and still playing after the state's
/// frame (no state animation overrides it). A name whose kf the body lacks is a failure too (every listed name has one in
/// both data sets). Then, per entry:
/// <list type="bullet">
/// <item>the phase sync (AnimActivated :361-375, vfunc_3 :212-229): once the entry's transition is over the sequence
/// activates; when its kf name is the data's (case kept) the next frame takes the cube's time (a stand-in cube clock) once,
/// with 0 B allocated on the frames after;</item>
/// <item>the same name played again changes nothing (animationmanager.cpp:274-275: no second activation);</item>
/// <item>the leave rests the face only through StateIdle's entry (stateidle.cpp:190): one rest on a leave to idle, none on
/// a leave to walk (vfunc_5, :318-358, has no rest).</item>
/// </list>
/// Runs on the data set of MS2_DATA. Quits with 0 when every entry holds.
/// </summary>
public partial class FurnitureAnimCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    int frames;

    const float Dt = 1f / 60;
    const double CubeTime = 0.37;   // the stand-in cube sequence's time
    static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo GameTime = typeof(Player).GetField("gameTime", Private);
    static readonly MethodInfo TickBlendHold = typeof(Player).GetMethod("TickBlendHold", Private);
    static readonly MethodInfo SyncPhase = typeof(Player).GetMethod("SyncFurniturePhase", Private);
    static readonly MethodInfo EnterState = typeof(Player).GetMethod("Enter", Private, new[] { typeof(Player.MoveState) });
    int cubeTimeCalls, nameMatches, synced, walkLeaves;
    long maxSyncBytes;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
    }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        SetProcess(false);
        int checkedCount = 0;
        try
        {
            var objects = FurnitureObjects();
            if (objects.Count == 0) fails.Add("no object with a firstAnimation");
            foreach (byte gender in new byte[] { 0, 1 })
                checkedCount += CheckBody(gender, objects);
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        GD.Print($"furniture anim: {checkedCount} entries, {(fails.Count == 0 ? "ok" : $"FAIL {fails.Count}\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>Every object/%08d.xml whose FunctionCube names a first animation, in id order.</summary>
    List<ObjectData> FurnitureObjects()
    {
        var list = new List<ObjectData>();
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("object/", StringComparison.OrdinalIgnoreCase)
                     && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            var stem = e.Substring("object/".Length, e.Length - "object/".Length - ".xml".Length);
            if (!uint.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out uint id)) continue;
            var obj = ObjectData.Load(packs, id);
            if (obj != null && obj.Cube.Enabled && !string.IsNullOrEmpty(obj.Cube.FirstAnimation?.Animation)) list.Add(obj);
        }
        return list;
    }

    int CheckBody(byte gender, List<ObjectData> objects)
    {
        var look = new CharacterLook(0, "", gender, 10, Array.Empty<EquipItem>(), default);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs, other: look);
        var pc = Player.Create(visual, anim, faceGrids);
        pc.Gender = gender;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.SetFace(Ms2Godot.Look.FaceTexture.For(visual, builder, packs, pc.Gender));
        if (pc.FaceEmotion == null) fails.Add($"{gender}: no face for the leave's rest check");
        pc.FurnitureCubeTime = (string key, out double t) => { cubeTimeCalls++; t = CubeTime; return true; };
        var sync = SyncPhase.CreateDelegate<Action>(pc);
        var update = typeof(Player).GetMethod("UpdateAnimation", BindingFlags.Instance | BindingFlags.NonPublic);
        string body = gender == 0 ? "male" : "female";
        var cubes = new FunctionCubes();
        int n = 0, cell = 1;
        foreach (var obj in objects)
        {
            string name = obj.Cube.FirstAnimation.Animation;
            string what = $"{body} object {obj.Id} {name}";
            n++;
            if (!BodySequences.Exists(packs, bodyDir, name)) { fails.Add($"{what}: the body has no kf"); continue; }
            var cube = cubes.Place(cell++, 0, obj, (int)obj.Id, 1, System.Numerics.Vector3.Zero);
            if (cube == null) { fails.Add($"{what}: no function cube placed"); continue; }
            if (!pc.EnterUseFurniture(cube.Id, cubes)) { fails.Add($"{what}: did not enter StateUseFurniture"); continue; }
            string want = name.ToLowerInvariant();
            bool started = pc.Furniture.ActivationPending;   // before the state's frame, which may already activate it
            if (pc.Anim.CurrentAnimation != want || !pc.Anim.IsPlaying())
                fails.Add($"{what}: plays '{pc.Anim.CurrentAnimation}' (playing {pc.Anim.IsPlaying()}), want '{want}'");
            else
            {
                pc.Anim.Advance(1f / 60);
                update.Invoke(pc, null);
                if (pc.Anim.CurrentAnimation != want)
                    fails.Add($"{what}: replaced by '{pc.Anim.CurrentAnimation}' on the state's frame");
                else
                {
                    CheckPhaseSync(pc, sync, what, name, want, started);
                    CheckPlayAgain(pc, what, name, want);
                }
            }
            int rests = pc.FaceRests;
            pc.LeaveUseFurniture();
            if (pc.State != Player.MoveState.Idle) fails.Add($"{what}: did not leave StateUseFurniture");
            if (pc.FaceRests != rests + 1) fails.Add($"{what}: the leave to idle rested the face {pc.FaceRests - rests} times, want 1 (StateIdle's entry)");
            // a leave to walk: StateUseFurniture::vfunc_5 has no rest, the furniture's face stays
            if (!pc.EnterUseFurniture(cube.Id, cubes)) { fails.Add($"{what}: did not enter StateUseFurniture again"); continue; }
            rests = pc.FaceRests;
            EnterState.Invoke(pc, new object[] { Player.MoveState.Walk });
            if (pc.State != Player.MoveState.Walk) fails.Add($"{what}: did not leave to walk");
            else if (pc.FaceRests != rests) fails.Add($"{what}: the leave to walk rested the face");
            else walkLeaves++;
            EnterState.Invoke(pc, new object[] { Player.MoveState.Idle });
            // the idle state's frame plays its own sequence, as between two uses in game (the next object may name the
            // same sequence, which is a new play then)
            pc.Anim.Advance(Dt);
            update.Invoke(pc, null);
            if (pc.Anim.CurrentAnimation == want) fails.Add($"{what}: idle kept the furniture sequence");
        }
        GD.Print($"{body}: {nameMatches} kf names equal to the data's (case kept), {synced} synced to the cube's time, {walkLeaves} walk leaves kept the face, max {maxSyncBytes} B over 60 frames after the sync");
        nameMatches = synced = walkLeaves = 0;
        RemoveChild(pc);
        pc.QueueFree();
        return n;
    }

    /// <summary>One frame of the parts the phase sync reads: the clock, the BLEND hold, the clip, the state's sync.</summary>
    void Frame(Player pc, Action sync)
    {
        GameTime.SetValue(pc, (double)GameTime.GetValue(pc) + Dt);
        TickBlendHold.Invoke(pc, new object[] { Dt });
        pc.Anim.Advance(Dt);
        sync();
    }

    /// <summary>AnimActivated at the transition's end, then vfunc_3's sync once on the next frame (stateusefurnituredata.cpp:
    /// 212-229, 361-375).</summary>
    void CheckPhaseSync(Player pc, Action sync, string what, string name, string key, bool started)
    {
        var st = pc.Furniture;
        if (!started) { fails.Add($"{what}: the furniture sequence did not start an activation"); return; }
        int f = 0;
        while (st.ActivationPending && f++ < 120) Frame(pc, sync);
        if (st.ActivationPending) { fails.Add($"{what}: no activation after 2 s"); return; }
        bool match = string.Equals(pc.Anims.SequenceName(key), name, StringComparison.Ordinal);
        if (match) nameMatches++;
        if (st.PhaseSyncPending != match) { fails.Add($"{what}: activated sync {st.PhaseSyncPending}, want {match} (kf name '{pc.Anims.SequenceName(key)}')"); return; }
        int calls = cubeTimeCalls;
        Frame(pc, sync);
        if (!match) { if (cubeTimeCalls != calls) fails.Add($"{what}: the cube's time was read without an activation"); return; }
        double len = pc.Anim.CurrentAnimationLength;
        bool loop = pc.Anim.GetAnimation(key).LoopMode != Animation.LoopModeEnum.None;
        double wantPos = UseFurnitureState.SequenceTimeAt(CubeTime, len, loop);
        if (cubeTimeCalls != calls + 1 || st.PhaseSyncPending) fails.Add($"{what}: the sync read the cube {cubeTimeCalls - calls} times, pending {st.PhaseSyncPending}");
        else if (Math.Abs(pc.Anim.CurrentAnimationPosition - wantPos) > 1e-3) fails.Add($"{what}: at {pc.Anim.CurrentAnimationPosition:0.###} s after the sync, want the cube's {wantPos:0.###}");
        else synced++;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++) sync();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        maxSyncBytes = Math.Max(maxSyncBytes, bytes);
        if (bytes != 0) fails.Add($"{what}: {bytes} B over 60 frames after the sync");
        if (cubeTimeCalls != calls + 1) fails.Add($"{what}: the cube's time read again after the sync");
    }

    /// <summary>CAnimationManager::PlayAnimation with the sequence already the target returns false without a play
    /// (animationmanager.cpp:274-275): no second activation, the clip's time kept.</summary>
    void CheckPlayAgain(Player pc, string what, string name, string key)
    {
        double pos = pc.Anim.CurrentAnimationPosition;
        string again = pc.PlayFurnitureAnimation(name);
        if (again != key) fails.Add($"{what}: the second play gave '{again}'");
        if (pc.Furniture.ActivationPending || pc.Furniture.PhaseSyncPending) fails.Add($"{what}: the second play of the playing sequence activated it again");
        if (Math.Abs(pc.Anim.CurrentAnimationPosition - pos) > 1e-6 || !pc.Anim.IsPlaying()) fails.Add($"{what}: the second play moved the clip");
    }
}
