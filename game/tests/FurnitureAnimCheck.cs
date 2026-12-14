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
/// female own pc. StateUseFurniture::vfunc_4 (stateusefurnituredata.cpp:186-188) plays the name through PCBase::PlayAnimation
/// (CAnimationManager::PlayAnimation, animationmanager.cpp:238-290), so after <see cref="Player.EnterUseFurniture"/> the body
/// must play that sequence: the clip of the body's kf named in lower case, playing, and still playing after the state's
/// frame (no state animation overrides it). A name whose kf the body lacks is a failure too (every listed name has one in
/// both data sets). Runs on the data set of MS2_DATA. Quits with 0 when every entry holds.
/// </summary>
public partial class FurnitureAnimCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    int frames;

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
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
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
            if (pc.Anim.CurrentAnimation != want || !pc.Anim.IsPlaying())
                fails.Add($"{what}: plays '{pc.Anim.CurrentAnimation}' (playing {pc.Anim.IsPlaying()}), want '{want}'");
            else
            {
                pc.Anim.Advance(1f / 60);
                update.Invoke(pc, null);
                if (pc.Anim.CurrentAnimation != want)
                    fails.Add($"{what}: replaced by '{pc.Anim.CurrentAnimation}' on the state's frame");
            }
            pc.LeaveUseFurniture();
            if (pc.State != Player.MoveState.Idle) fails.Add($"{what}: did not leave StateUseFurniture");
        }
        RemoveChild(pc);
        pc.QueueFree();
        return n;
    }
}
