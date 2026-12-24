using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The draws of the portals the server spawns (WorldService::RegisterPortal's spawned types, worldservice_1.cpp:9024-9112):
/// each gets an entity made from its template, with the packet's model as its NifAsset (<see cref="SpawnedPortalModel"/>),
/// at the packet's Position and Rotation. Both templates carry the EffectMesh mixin, so the model plays as a looping effect,
/// like the xblock portals' (FieldEffects.Build). It is shown and hidden by the portal's shown flag (CPortal::SetShown,
/// portal.cpp:420-464), faded over 500 ms when remaining time drops under 500 ms (CPortal::UpdateTooltip, portal.cpp:258-264),
/// moved on FieldPortal mode 3 (CPortal::FUN_14169cc70) and freed on mode 1 (RemoveFieldObject,
/// worldservice_1.cpp:4054-4079). Nothing runs per frame here.
/// </summary>
public sealed class SpawnedPortalDraws
{
    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly FlatLibrary flats;
    readonly AssetIndex assets;
    readonly Node3D parent;
    readonly Dictionary<LivePortal, EffectInstance> draws = new();
    // loaded scenes by archive and entry: the same entry name may sit in more than one model archive
    readonly Dictionary<(string Archive, string Entry), EffectScene> scenes = new();
    LivePortals bound;
    int n;

    public SpawnedPortalDraws(PackSet packs, ModelBuilder builder, FlatLibrary flats, AssetIndex assets, Node3D parent)
    {
        this.packs = packs;
        this.builder = builder;
        this.flats = flats;
        this.assets = assets;
        this.parent = parent;
    }

    /// <summary>The portals drawn now.</summary>
    public int Count => draws.Count;

    /// <summary>The session's registered portals: the spawned ones drawn now, then each one added, moved, shown or removed.</summary>
    public void Bind(LivePortals portals)
    {
        Detach();
        if (portals == null) return;
        bound = portals;
        foreach (var p in portals.All) Add(p);
        portals.Added += Add;
        portals.Removed += Remove;
        portals.ShownChanged += Show;
        portals.Moved += Move;
        portals.FadeStarted += Fade;
    }

    /// <summary>Stops following the portals and frees the draws (the field leaves).</summary>
    public void Detach()
    {
        if (bound != null)
        {
            bound.Added -= Add;
            bound.Removed -= Remove;
            bound.ShownChanged -= Show;
            bound.Moved -= Move;
            bound.FadeStarted -= Fade;
        }
        bound = null;
        foreach (var fx in draws.Values)
            if (GodotObject.IsInstanceValid(fx)) fx.QueueFree();
        draws.Clear();
    }

    void Add(LivePortal p)
    {
        if (!SpawnedPortalModel.Draws(p) || draws.ContainsKey(p)) return;
        var (archive, entry) = SpawnedPortalModel.Resolve(packs, flats, assets, p);
        if (entry == null) return;
        try
        {
            if (!scenes.TryGetValue((archive, entry), out var scene))
                scenes[(archive, entry)] = scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, archive, entry), started: false);
            var fx = new EffectInstance(scene, builder, 1e7f, n, cycleLit: true) { Name = "SpawnedPortal_" + p.Id };
            // CPortal::FUN_14169c280 @0x14169c280 -> ApplyMinimapTexture @0x14169ba90 (portal.cpp:198-240, 301-319;
            // GMS2 @0x140bc6140 -> @0x140bc5b60): swap Theme_Image_Plane's base map to the target field's minimap texture.
            if (SpawnedPortalModel.ResolveMinimapImage(packs, p) is { } minimapEntry
                && builder.TextureEntry(SpawnedPortalModel.ImageArchive, minimapEntry) is { } minimapTex)
                fx.SetMeshBaseTexture(SpawnedPortalModel.ThemeImagePlaneName, minimapTex);
            n++;
            Place(fx, p);
            parent.AddChild(fx);
            draws[p] = fx;
            FieldEffects.Show(fx, p.Shown);
        }
        catch (Exception ex) { GD.PushWarning($"spawned portal {p.Id} {entry}: {ex.Message}"); }
    }

    void Remove(LivePortal p)
    {
        if (!draws.Remove(p, out var fx)) return;
        if (GodotObject.IsInstanceValid(fx)) fx.QueueFree();
    }

    void Show(LivePortal p)
    {
        if (draws.TryGetValue(p, out var fx)) FieldEffects.Show(fx, p.Shown);
    }

    void Move(LivePortal p)
    {
        if (draws.TryGetValue(p, out var fx) && GodotObject.IsInstanceValid(fx)) Place(fx, p);
    }

    void Fade(LivePortal p)
    {
        if (draws.TryGetValue(p, out var fx) && GodotObject.IsInstanceValid(fx))
            fx.StartFadeOut(PortalTooltip.FadeDurationSeconds);
    }

    // the entity's transform from its Position, Rotation (degrees, X then Y then Z, as FieldEntity.Transform) and Scale
    // (CPortal::FUN_14169d3a0 @0x14169d3a0, portal.cpp:535-545; GMS2 @0x140bc61a6 in @0x140bc6140: type 0x10 scales by 1.5)
    static void Place(EffectInstance fx, LivePortal p)
    {
        const double d2r = Math.PI / 180;
        var r = p.Rotation;
        var q = Quat.FromAxis(0, r.X * d2r) * Quat.FromAxis(1, r.Y * d2r) * Quat.FromAxis(2, r.Z * d2r);
        fx.Position = FieldBuilder.ToGodotPoint(p.Position);
        fx.FileSpace = ModelBuilder.ToGodot(new Xform(new Vec3(0, 0, 0), q.ToMatrix(), SpawnedPortalModel.Scale(p)));
    }
}
