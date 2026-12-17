using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Look;
using Ms2Godot.Net;
using Ms2Godot.Ui.Create;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/face_rest_views.tscn) of the face at rest on the bodies the views build without a field pc: the
/// character create preview (CreateLook.Build), the fitting doll (FittingDollLayer, spawned wearing the face and again when the
/// face item is put on) and the body EquipApplier dresses for character select and the UGC edit preview (both attach the same
/// <see cref="FaceRest"/> after the dress). The client puts the face item's emotion group on with the item (CEquipItem::FUN_1411dd150,
/// equipitem.cpp:472-480 -> PCBase::FUN_14166f380), so the face rests on the group's "default" texture layer from the first
/// frame; a body without it draws the face mesh's own texture (other eyes, brows and liner).
/// For each face item (itemmodel 103) on each body gender it fits, each view: after up to three frames the mesh the "default"
/// texture animation targets draws one of its frames. Counted apart: faces whose rest frame is the mesh's own texture and faces
/// with no shown target mesh (the client finds no node to draw on). Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0
/// when every face holds in every view, else 1.
/// </summary>
public partial class FaceRestViewsCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"face rest views: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    PackSet packs;
    ModelBuilder builder;
    EmotionTable emotions;
    int checks, layered, ownFrame, noTarget;

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var started = DateTime.UtcNow;
        packs = PackSet.Shared(Settings.DataDir);
        var files = new ItemFiles(packs);
        builder = ModelBuilder.Ui(packs, Settings.NifXml);
        emotions = new EmotionTable(packs, EmotionTable.Item);
        var palettes = ColorPalettes.Of(packs);
        int GenderOf(int id)
        {
            var e = files.Item(id);
            var limit = e?.Element("environment")?.Element("limit") ?? e?.Descendants("limit").FirstOrDefault();
            return int.TryParse((string)limit?.Attribute("genderLimit"), out int g) ? g : 2;
        }
        var faces = files.Models(103).Select(e => (int)e.Attribute("id")).Distinct().OrderBy(i => i).ToList();
        if (faces.Count == 0) fails.Add("no face in itemmodel 103");

        // the fitting doll layer on the scene: one doll per body gender, the face put on after the spawn
        var dolls = new FittingDollStore();
        var layer = new FittingDollLayer(this, builder, dolls);
        dolls.ResolveDollItem = id => (id - 900000, false, Array.Empty<int>(), default, "");
        long nextDoll = 1;

        foreach (int gender in new[] { 0, 1 })
        {
            string who = gender == 0 ? "male" : "female";
            var fit = faces.Where(f => GenderOf(f) is var g && (g == 2 || g == gender)).ToList();
            foreach (int f in fit)
            {
                string at = $"{who} face {f}";
                // character create
                var create = new CreateLook(packs, palettes, "ko") { Gender = gender };
                create.Items[EquipSlot.FA] = f;
                var (cv, _) = create.Build(builder);
                AddChild(cv);
                await Check(fails, $"{at} create", cv, f, gender);
                cv.QueueFree();

                // the dressed body character select and the UGC preview build
                var vis = builder.Build(builder.LoadModel($"{who}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}"), gender == 0 ? "Male" : "Female");
                var md = builder.LoadModel($"{who}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
                var equip = new EquipApplier(packs, builder) { Palettes = palettes };
                equip.Apply(vis, md, gender, new List<EquipItem> { new() { Id = f, Uid = 1, Slot = EquipSlot.FA, Amount = 1 } }, null, null);
                FaceRest.Attach(vis, builder, packs, gender, equip.FaceItem(vis));
                AddChild(vis);
                await Check(fails, $"{at} dressed body", vis, f, gender);
                vis.QueueFree();

                // fitting doll: spawned wearing it, and again when put on a bare doll
                long uid = nextDoll++;
                dolls.Apply(new FittingDollMessage.Spawn((int)uid, uid, 900000 + gender, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, false, Array.Empty<FittingDollMessage.DollItem>()));
                dolls.Apply(new FittingDollMessage.Equip(uid, new FittingDollMessage.DollItem(uid, (byte)EquipSlot.FA,
                    new EquipItem { Id = f, Uid = uid, Slot = EquipSlot.FA, Amount = 1 })));
                var doll = layer.GetNodeOrNull<Node3D>($"FittingDoll_{uid}");
                if (doll == null) fails.Add($"{at} doll: no doll node");
                else await Check(fails, $"{at} doll", doll, f, gender);
                dolls.Apply(new FittingDollMessage.Remove((int)uid));
                await Frame();
            }
        }
        GD.Print($"face rest views: {checks} views, {layered} with the rest layer drawn, {ownFrame} whose rest frame is the mesh's own texture, "
                 + $"{noTarget} with no target mesh, {(DateTime.UtcNow - started).TotalSeconds:F0} s");
        if (checks == 0) fails.Add("no view checked");
    }

    async System.Threading.Tasks.Task Check(List<string> fails, string at, Node3D root, int face, int gender)
    {
        var group = emotions.Group((uint)FaceEmotion.FaceItem(face, true, packs, gender));
        var ani = group?.Find("default")?.Texture;
        if (ani == null || ani.Frames.Count == 0) { fails.Add($"{at}: no \"default\" texture animation in the face item's emotion group"); return; }
        var frames = ani.Frames.Select(fr => builder.TextureEntry(EmotionTextureFrame.Archive, fr.BaseEntry(group.ItemCode)))
            .Where(t => t != null).ToHashSet();
        List<MeshInstance3D> target = null;
        Texture2D drawn = null, own = null;
        for (int k = 0; k < FrameLimit; k++)
        {
            await Frame();
            target = root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
                .Where(m => m.IsVisibleInTree() && m.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
                            && (m.HasMeta("mesh") ? (string)m.GetMeta("mesh") == ani.Target : m.Name.ToString() == ani.Target)).ToList();
            drawn = target.Count == 0 ? null : BaseTex(target[0].GetActiveMaterial(0));
            own = target.Count == 0 ? null : BaseTex(target[0].Mesh?.SurfaceGetMaterial(0));
            if (target.Count == 0 || (drawn != null && frames.Contains(drawn))) break;
        }
        checks++;
        if (target.Count == 0) noTarget++;
        else if (frames.Count == 0) fails.Add($"{at}: none of the \"default\" frames is in the data");
        else if (drawn == null || !frames.Contains(drawn))
            fails.Add($"{at}: {target[0].Name} draws {TexName(drawn)}, not a \"default\" frame (own {TexName(own)})");
        else if (drawn == own) ownFrame++;
        else layered++;
    }

    const int FrameLimit = 3;

    static Texture2D BaseTex(Material m) => m is ShaderMaterial sm ? sm.GetShaderParameter(ShaderParam.BaseTex).As<Texture2D>() : null;

    static string TexName(Texture2D t) => t == null ? "none" : t.ResourceName.Length > 0 ? t.ResourceName
        : t.ResourcePath.Length > 0 ? t.ResourcePath : $"texture #{t.GetInstanceId()}";

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
