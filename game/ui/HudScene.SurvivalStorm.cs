using System;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// The storm's field effects and minimap markers (MushkingUI::StormFx_*, the restored client's survivalstormfx.cpp): the storm
/// manager's <see cref="SurvivalStormFx"/> puts its zone nifs (Eff_Survival_Storm_A01 / A02, the shrink B01) on the field as
/// effect instances and its two markers on the open minimap. The field's children go with a field change, as the client's
/// effect root drops its children (CEffectService::DetachAllChildren); a new minimap starts with no storm markers, as the
/// restore forgets the markers of a replaced minimap dialog.
/// </summary>
public partial class HudScene
{
    StormFxField stormFxField;
    StormMarkersOnMinimap stormFxMarkers;

    void WatchSurvivalStormFx(SurvivalStormFx fx)
    {
        fx.Field = stormFxField ??= new StormFxField(this);
        fx.Markers = stormFxMarkers ??= new StormMarkersOnMinimap(this);
    }

    void UnwatchSurvivalStormFx(SurvivalStormFx fx)
    {
        if (fx.Field == stormFxField) fx.Field = null;
        if (fx.Markers == stormFxMarkers) fx.Markers = null;
    }

    /// <summary>The effect root: Godot effect instances on the field, at the server point (x, y, z) with a uniform scale.</summary>
    sealed class StormFxField : IStormFxField
    {
        readonly HudScene hud;
        ModelBuilder builder;
        public StormFxField(HudScene hud) => this.hud = hud;

        public object Attach(string nifPath, bool shrink)
        {
            var field = hud.field ??= FindField(hud);
            if (field == null || ItemData.ModelPackEntry(nifPath) is not var (pack, entry)) return null;
            entry = entry.ToLowerInvariant();
            try
            {
                builder ??= new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), hud.assets.Packs)
                {
                    TextureArchives = new[] { "Resource/Model/Effect", ModelBuilder.TextureArchive },
                };
                if (!hud.assets.Packs.Exists(pack, entry)) { GD.PushWarning("storm: no " + nifPath); return null; }
                // CNifLoadingService::Load gives a clone that starts nothing (TimeCtl.Runs); B01 alone then has all its
                // controllers started (StartAnimations(0) and Update(0)). It stays until it is detached
                var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, hud.assets.Packs, pack, entry), started: shrink);
                var fx = new Net.EffectInstance(scene, builder, 1e7f, 1) { Name = shrink ? "SurvivalStormShrink" : "SurvivalStorm", FileSpace = Transform3D.Identity };
                // readable: a zone re-added under its id comes before the old node is detached, and a clash would otherwise rename
                // it to an @-name the checks do not see
                field.AddChild(fx, forceReadableName: true);
                return fx;
            }
            catch (Exception e)
            {
                GD.PushWarning($"storm: {nifPath}: {e.Message}");
                return null;
            }
        }

        public void Place(object node, Vec3 pos, float? scale)
        {
            if (node is not Node3D n || !IsInstanceValid(n)) return;
            n.Position = FieldBuilder.ToGodotPoint(pos);
            if (scale is float s) n.Scale = new Vector3(s, s, s);
        }

        public void Detach(object node)
        {
            if (node is not Node n || !IsInstanceValid(n)) return;
            // out of the tree now, not at the end of the frame
            n.GetParent()?.RemoveChild(n);
            n.QueueFree();
        }

        public bool IsAttached(object node) => node is Node n && IsInstanceValid(n) && n.IsInsideTree() && !n.IsQueuedForDeletion();
    }

    /// <summary>UIMinimapDialog's storm markers: the minimap open now (FindObject 0x4e29), none while it is closed.</summary>
    sealed class StormMarkersOnMinimap : IStormMarkers
    {
        readonly HudScene hud;
        public StormMarkersOnMinimap(HudScene hud) => this.hud = hud;
        public void AddStormMarker(string name, int radius, Vec3 pos) => hud.minimapSide?.AddStormMarker(name, radius, pos);
        public void UpdateStormMarker(string name, int radius, Vec3 pos) => hud.minimapSide?.UpdateStormMarker(name, radius, pos);
        public void RefreshStormMarker(string name) => hud.minimapSide?.RefreshStormMarker(name);
        public void RemoveStormMarker(string name) => hud.minimapSide?.RemoveStormMarker(name);
    }

    /// <summary>The storm effect nodes on the field now, for checks: (name, server-space position, scale).</summary>
    internal string StormFxSummary()
    {
        var f = field ?? FindField(this);
        if (f == null) return "no field";
        var sb = new System.Text.StringBuilder();
        foreach (var c in f.Kids())
            if (c is Node3D n && n.Name.ToString().StartsWith("SurvivalStorm", StringComparison.Ordinal) && !n.IsQueuedForDeletion())
                sb.Append($"{n.Name} at ({n.Position.X:0}, {-n.Position.Z:0}, {n.Position.Y:0}) scale {n.Scale.X:0.###}; ");
        var names = minimapSide?.StormMarkerNames;
        sb.Append("markers [");
        if (names != null)
            foreach (var m in names)
                if (minimapSide.StormMarkerOf(m) is { } v) sb.Append($"{m} r {v.Radius} ");
        return sb.Append(']').ToString();
    }
}
