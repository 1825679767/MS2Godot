using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The animated ugc banners (co_fi_funct_board_e01/e02, drawn as props: FieldBuilder.DrawnElsewhere) follow
/// UgcBannerObject::SetVisible (ugcbannerobject.cpp:38-45) as the static ones do, over every banner field of the data
/// (MS2_CHECK_FIELD picks one field), wired as Field.cs wires them (FieldBannerDraws, then UseProps):
/// <list type="number">
/// <item>Every placed banner is built, one loaded hidden too (FieldBuilder), and starts as its load IsVisible says.</item>
/// <item>A FieldBanner hide (mode 1) hides the animated banner's prop node and puts its colliders in group 5; a show brings
/// both back.</item>
/// </list>
/// </summary>
public partial class BannerPropVisibilityCheck : Node
{
    static readonly int OnlyField = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD"), out int f) ? f : 0;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"banner prop visibility check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails.Take(60)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var table = new FieldBannerTable(packs);
        var fields = OnlyField != 0 ? new List<int> { OnlyField } : table.All.Select(b => b.Field).Distinct().OrderBy(x => x).ToList();
        var use = typeof(FieldBannerDraws).GetMethod("UseProps");
        if (use == null) fails.Add("FieldBannerDraws has no UseProps: an animated banner keeps its load IsVisible");
        int placed = 0, animated = 0, loadedHidden = 0, toggled = 0;
        foreach (int field in fields)
        {
            var fd = FieldData.FindById(packs, field);
            if (fd?.XBlock == null) continue;
            var map = FieldMap.Load(packs, flats, fd.XBlock);
            var props = new FieldProps(builder) { Clock = () => 0 };
            var fb = new FieldBuilder(packs, assets, builder) { DrawsInstance = props.TakesModel };
            foreach (var _ in fb.BuildSteps(map)) { }
            // the session's registry (LiveSession.AttachUgcBanners: the MS2UccProp entities with their load IsVisible)
            var registry = new UgcBannerRegistry();
            var objects = new List<UgcBannerObject>();
            foreach (var e in map.Entities)
            {
                if (!FieldBuilder.IsUgcBanner(e)) continue;
                var pos = new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
                objects.Add(new UgcBannerObject((uint)e.Number(UgcBannerObject.BannerIdProperty, 0), e.Raw?.Id ?? "", pos, e.Bool("IsVisible", true),
                    (ushort)Math.Clamp((int)e.Number("PropCollisionGroup", 0), 0, ushort.MaxValue)));
            }
            registry.Rebuild(objects);
            var draws = new FieldBannerDraws(registry, fb.BannerMeshDraws, fb.BannerOutlineDraws, fb.BannerColliders);
            use?.Invoke(draws, new object[] { props, fb.DrawnElsewhere });
            props.Entities.AddRange(fb.DrawnElsewhere);
            var root = props.Build();
            var elsewhere = fb.DrawnElsewhere.ToHashSet();
            foreach (var e in map.Entities)
            {
                if (!FieldBuilder.IsUgcBanner(e)) continue;
                placed++;
                bool load = e.Bool("IsVisible", true);
                if (!load) loadedHidden++;
                bool anim = elsewhere.Contains(e);
                bool statics = fb.BannerMeshDraws.ContainsKey(e);
                if (!anim && !statics)
                {
                    if (fb.BannerColliders.ContainsKey(e) || HasModel(e)) fails.Add($"{fd.XBlock} banner {e.Raw?.Id} ({e.ModelName}, load {load}): not built");
                    continue;
                }
                if (!anim) continue;
                animated++;
                string id = e.Raw?.Id;
                uint bannerId = (uint)e.Number(UgcBannerObject.BannerIdProperty, 0);
                if (props.Shown(e) != load || draws.Shown(id) != load)
                    fails.Add($"{fd.XBlock} banner {id}: load IsVisible {load}, prop shown {props.Shown(e)}, banner shown {draws.Shown(id)}");
                if (registry.Find(bannerId)?.EntityId != id) continue;   // a banner id two entities share: the registry keeps one
                foreach (bool to in new[] { false, true, false, true })
                {
                    registry.Apply(new FieldBannerPacket(1, new[] { (bannerId, to) }));
                    bool groupOk = draws.ColliderGroup(id) is var g && (g == -1 || (to ? g != UgcBannerObject.HiddenCollisionGroup : g == UgcBannerObject.HiddenCollisionGroup));
                    if (props.Shown(e) != to || draws.Shown(id) != to || !groupOk)
                        fails.Add($"{fd.XBlock} banner {id} set {to}: prop shown {props.Shown(e)}, banner shown {draws.Shown(id)}, group {draws.ColliderGroup(id)}");
                }
                toggled++;
            }
            draws.Detach();
            root?.QueueFree();
        }
        GD.Print($"banner prop visibility check: {fields.Count} fields, {placed} banners placed, {animated} animated, {loadedHidden} loaded hidden, {toggled} animated toggled");
        if (OnlyField == 0 && (animated < 40 || toggled < 40)) fails.Add($"only {animated} animated banners ({toggled} toggled)");
    }

    static bool HasModel(FieldEntity e) => Ms2.Ui.FieldCollision.NifLlid(e) != null;
}
