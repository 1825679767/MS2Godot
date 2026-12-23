using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Field check (res://tests/kfm_model_root.tscn): the ghost stump boss (npc 24000409) in his own dungeon, field 02000290, at the
/// place and height the server sends him. His kfm's model root is Point01, so his sequences leave its parent at the height the
/// nif gives it, 73.94 (KfAnimation.On), and his bats fly by the nif's own controllers beside them (FreeControllers).
/// On both routes (the skeleton's and the bake's): the parent of his root is 73.94 above his feet times his scale while
/// he plays, his ten bats all move, and go on doing so when he plays another sequence. Args after `--`: --field
/// 02000290_bf, --dir SHOTDIR for one picture a route from the same camera. Quits with 0 when all hold, else 1; 2 when the
/// field does not load in time.
/// </summary>
public partial class KfmModelRootCheck : Node
{
    const int LoadFrames = 60 * 300, NpcId = 24000409;
    const float Height = 73.94f;
    int frames;
    string dir = "";
    Field field;
    NpcLayer npcs;
    bool running;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--dir") dir = args[i + 1];
        if (dir.Length > 0) DirAccess.MakeDirRecursiveAbsolute(dir);
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    public override void _Process(double delta)
    {
        frames++;
        npcs?.Process((float)delta);
        if (running) return;
        if (Field.LoadComplete && GetTree().CurrentScene is Field f) { field = f; running = true; _ = Run(); }
        else if (frames > LoadFrames) { GD.Print("kfm model root: FAIL the field did not load"); GetTree().Quit(2); }
    }

    async System.Threading.Tasks.Task Wait(double seconds)
    {
        ulong until = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        do await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); while (Time.GetTicksMsec() < until);
    }

    async System.Threading.Tasks.Task Run()
    {
        try
        {
            var cam = new Camera3D { Fov = 40, Far = 20000, Near = 10 };
            field.AddChild(cam);
            // MS2 (3600, 10350): in front of the boss (he faces MS2 -Y), a little above the floor
            var at = new Vector3(3600, 5249, -10350);
            cam.LookAtFromPosition(at + new Vector3(250, 420, 1500), at + new Vector3(0, 330, 0));
            cam.MakeCurrent();
            await Route(false, at, "skeleton");
            await Route(true, at, "bake");
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print(fails.Count == 0 ? "kfm model root: ok" : "kfm model root: FAIL " + string.Join("; ", fails));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Route(bool baked, Vector3 at, string route)
    {
        Settings.BakedNpcAnimation = baked;
        var packs = PackSet.Shared(Settings.DataDir);
        var host = new Node3D { Name = "Boss_" + route };
        field.AddChild(host);
        npcs = new NpcLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), new NpcTable(packs), host);
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = 1, NpcId = NpcId, Position = new System.Numerics.Vector3(3600, 10350, 5249) }));
        await Wait(1);
        for (int i = 0; i < 60 && baked && npcs.PendingBakes > 0; i++) await Wait(1);
        await Wait(3);
        var sk = host.FindChildren("*", "Skeleton3D", true, false).OfType<Skeleton3D>().FirstOrDefault(s => s.FindBone("Main_Point01") >= 0);
        Check(sk != null, $"{route}: no body");
        if (sk == null) return;
        Check((BakedPlayer.Of(sk) != null) == baked, $"{route}: the body is not on this route");
        foreach (var seq in new[] { "Idle_A", "Attack_Idle_A" })
        {
            string played = npcs.PlaySequence(1, seq);
            if (played == null) { fails.Add($"{route}: {seq} did not play"); continue; }
            await Wait(0.6);
            var bats = Enumerable.Range(0, sk.GetBoneCount()).Where(b => sk.GetBoneName(b).StartsWith("Bat", StringComparison.Ordinal) && sk.GetBoneName(b).Contains("_Main_Point")).ToList();
            var first = Poses(sk, bats);
            float y = Poses(sk, [sk.FindBone("Main_Point01")])[0].Y, scale = sk.GlobalBasis.Scale.X;
            float up = (y - at.Y) / scale;
            if (seq == "Idle_A" && dir.Length > 0)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, $"stump_{route}.png"));
            }
            await Wait(0.35);
            var then = Poses(sk, bats);
            int moving = 0;
            for (int i = 0; i < bats.Count; i++) if (first[i].DistanceTo(then[i]) > 5f) moving++;
            GD.Print($"{route} {seq}: root's parent {up:0.0} model units over the feet, scale {scale:0.##}, {moving} of {bats.Count} bats moved in 0.35 s");
            // the packet's height is drawn 4 up (CNpc::ApplySyncBlock)
            Check(Math.Abs(up - Height) < 5f, $"{route} {seq}: root's parent {up:0.0} over the feet, not {Height}");
            Check(bats.Count == 10 && moving == 10, $"{route} {seq}: {moving} of {bats.Count} bats moved");
        }
        host.QueueFree();
        npcs = null;
        await Wait(0.2);
    }

    static List<Vector3> Poses(Skeleton3D sk, List<int> bones)
    {
        World.OffscreenAnimation.SettleSkeleton(sk);
        return bones.Select(b => (sk.GlobalTransform * sk.GetBoneGlobalPose(b)).Origin).ToList();
    }
}
