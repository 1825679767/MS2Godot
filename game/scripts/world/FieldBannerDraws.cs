using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.World;

/// <summary>
/// The drawn side of the field's ugc banners (UgcBannerObject, ugcbannerobject.cpp:18-68): the session's banner registry
/// (<see cref="UgcBannerRegistry"/>, WorldService m_708) applies the FieldBanner states (worldservice_1.cpp:8595-8635), and
/// each change runs UgcBannerObject::SetVisible (ugcbannerobject.cpp:38-45): FUN_140b60e10 sets the entity's IsVisible
/// (0xa0b6b179), which shows or hides its draws at once, and FUN_140b60e40 (unit_140b602f0_gamerankingitemtail.cpp:109-121)
/// sets its collision group, PropCollisionGroup (0xada5c5d2) when shown and 5 when hidden, on an entity with physics
/// props. Each banner entity's instances (drawn and shadow-only, FieldBuilder.BannerMeshDraws) form one
/// <see cref="TriggerFade.Target"/>, and its colliders a body of their own (FieldBuilder.BannerColliders). The drawn
/// instances at their load transforms (FieldBuilder.BannerOutlineDraws) are what the RegistUgcAction highlight outlines
/// (<see cref="DrawsOf"/>). Nothing runs per frame.
/// </summary>
public sealed class FieldBannerDraws
{
    sealed class Banner
    {
        public int BannerId;
        public TriggerFade.Target Target;
        public FieldBuilder.TriggerCollider Collider;
        public int DefaultGroup;
        public List<(MultiMesh Mm, int Index, Transform3D Xf)> Drawn;
    }

    readonly Dictionary<string, Banner> banners = new(StringComparer.Ordinal);
    readonly UgcBannerRegistry registry;

    /// <summary>The banner entities drawn in this field.</summary>
    public int Count => banners.Count;

    public FieldBannerDraws(UgcBannerRegistry registry,
                            IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> meshDraws,
                            IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index, Transform3D Xf)>> outlineDraws,
                            IReadOnlyDictionary<FieldEntity, FieldBuilder.TriggerCollider> colliders)
    {
        this.registry = registry;
        var entities = new HashSet<FieldEntity>(meshDraws.Keys);
        entities.UnionWith(colliders.Keys);
        foreach (var e in entities)
        {
            // the entity's name, as the registry keeps it (UgcBannerObject's entity, WorldService::RebuildUgcBanners)
            string id = e.Raw?.Id;
            if (string.IsNullOrEmpty(id)) continue;
            var b = new Banner
            {
                BannerId = (int)e.Number(UgcBannerObject.BannerIdProperty, 0),
                Target = new TriggerFade.Target(),
            };
            if (meshDraws.TryGetValue(e, out var draws))
                foreach (var (mm, i) in draws) b.Target.All.Add((mm, i, InstanceRows.Transform(mm, i)));
            if (outlineDraws.TryGetValue(e, out var drawn)) b.Drawn = drawn;
            if (colliders.TryGetValue(e, out var tc)) { b.Collider = tc; b.DefaultGroup = tc.Group; }
            banners[id] = b;
            if (!LoadShown(e, id)) Set(b, false);
        }
        if (registry != null) registry.VisibilityChanged += OnVisibility;
    }

    // the load state: the registry's object when the session indexed the field already, else the entity's IsVisible
    // (UgcBannerObject::Init reads it, ugcbannerobject.cpp:60-68)
    bool LoadShown(FieldEntity e, string id)
    {
        bool shown = e.Bool("IsVisible", true);
        if (registry != null)
            foreach (var o in registry.All)
                if (string.Equals(o.EntityId, id, StringComparison.Ordinal)) { shown = o.Visible; break; }
        return shown;
    }

    /// <summary>
    /// The banners whose model animates itself are drawn by <paramref name="props"/> (FieldBuilder.DrawnElsewhere,
    /// co_fi_funct_board_e01/e02), not in a MultiMesh: SetVisible's FUN_140b60e10 sets the entity's IsVisible whatever draws
    /// its scene graph, so each becomes a fade target on its prop (TriggerFade.Target.Props) and shows or hides the prop's
    /// node. FieldBuilder builds them whatever their load IsVisible; one loaded hidden starts hidden here.
    /// </summary>
    public void UseProps(FieldProps props, IEnumerable<FieldEntity> drawnByProps)
    {
        foreach (var e in drawnByProps)
        {
            if (!FieldBuilder.IsUgcBanner(e)) continue;
            string id = e.Raw?.Id;
            if (string.IsNullOrEmpty(id)) continue;
            if (!banners.TryGetValue(id, out var b))
                banners[id] = b = new Banner { BannerId = (int)e.Number(UgcBannerObject.BannerIdProperty, 0), Target = new TriggerFade.Target() };
            b.Target.Props = props;
            b.Target.PropEntity = e;
            if (!LoadShown(e, id)) Set(b, false);
        }
    }

    /// <summary>Stops following the session's banner states (the field leaves).</summary>
    public void Detach()
    {
        if (registry != null) registry.VisibilityChanged -= OnVisibility;
    }

    /// <summary>The banner entity's drawn instances at their load transforms (the highlight's outline); null for none.</summary>
    public IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)> DrawsOf(string entityId) =>
        entityId != null && banners.TryGetValue(entityId, out var b) ? b.Drawn : null;

    /// <summary>Whether the banner entity is shown now (null: not a banner of this field).</summary>
    public bool? Shown(string entityId) => entityId != null && banners.TryGetValue(entityId, out var b) ? b.Target.Shown : null;

    /// <summary>The banner entity's collider group now (-1: no collider).</summary>
    public int ColliderGroup(string entityId) =>
        entityId != null && banners.TryGetValue(entityId, out var b) && b.Collider != null ? b.Collider.Body.Group : -1;

    /// <summary>Picks the nearest visible MS2UccProp banner hit by a world ray (uipartydialog.cpp:3866-3890,
    /// FUN_141a8b460: checks model 0xc7f9dd65 entities' meshes and reads property 0x819a96c0 UccID). The ray comes in
    /// Godot world axes; the drawn transforms are field space (MS2 axes, under the rotated Visuals node), so the ray is
    /// turned into MS2 axes first. Tests each drawn mesh's transformed AABB first; any shown banner's mesh hit counts, its
    /// UccID 0 included (FUN_141a8b460 reads the property with 0 as the default). Only banners with no drawn instances here
    /// (animated ones drawn outside static batches) fall back to <see cref="UgcBannerRegistry.TryPickBanner"/>, so a ray
    /// beside a drawn poster picks nothing.</summary>
    public bool TryPickBanner(Vector3 rayOrigin, Vector3 rayDir, out int bannerId)
    {
        bannerId = 0;
        var o = FieldPortals.ToMs2(rayOrigin);
        var d = FieldPortals.ToMs2(rayDir);
        var mo = new Vector3((float)o.X, (float)o.Y, (float)o.Z);
        var md = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
        float bestT = float.PositiveInfinity;
        foreach (var b in banners.Values)
        {
            if (!b.Target.Shown || b.Drawn == null) continue;
            for (int i = 0; i < b.Drawn.Count; i++)
            {
                var (mm, _, xf) = b.Drawn[i];
                var mesh = mm?.Mesh;
                if (mesh == null) continue;
                var inv = xf.AffineInverse();
                var localOrigin = inv * mo;
                var localDir = inv.Basis * md;
                if (!RayHitsAabb(mesh.GetAabb(), localOrigin, localDir, out float localT)) continue;
                float t = (xf * (localOrigin + localDir * localT) - mo).Dot(md);
                if (t >= 0f && t < bestT)
                {
                    bestT = t;
                    bannerId = b.BannerId;
                }
            }
        }
        if (bestT < float.PositiveInfinity) return true;
        if (registry == null) return false;
        return registry.TryPickBanner(new System.Numerics.Vector3(mo.X, mo.Y, mo.Z),
            new System.Numerics.Vector3(md.X, md.Y, md.Z), out bannerId, hasDrawnMeshes);
    }

    // the banners the slab test above already tried: the registry's stand-in pick skips them (the client picks meshes only)
    Func<string, bool> hasDrawnMeshesFn;
    Func<string, bool> hasDrawnMeshes => hasDrawnMeshesFn ??= id => banners.TryGetValue(id, out var b) && b.Drawn != null;

    static bool RayHitsAabb(Aabb box, Vector3 origin, Vector3 dir, out float t)
    {
        t = 0f;
        float tMin = 0f, tMax = float.PositiveInfinity;
        var min = box.Position;
        var max = box.End;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = dir[axis], bMin = min[axis], bMax = max[axis];
            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < bMin || o > bMax) return false;
                continue;
            }
            float invD = 1f / d;
            float t1 = (bMin - o) * invD;
            float t2 = (bMax - o) * invD;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }
        t = tMin;
        return true;
    }

    void OnVisibility(UgcBannerObject o)
    {
        if (o != null && banners.TryGetValue(o.EntityId, out var b)) Set(b, o.Visible);
    }

    // UgcBannerObject::SetVisible (ugcbannerobject.cpp:38-45): the draws (FUN_140b60e10) and the collision group
    // (FUN_140b60e40: PropCollisionGroup shown, 5 hidden)
    static void Set(Banner b, bool visible)
    {
        if (b.Target.All.Count > 0 || b.Target.Props != null) TriggerFade.Switch(b.Target, visible);
        else b.Target.Shown = visible;
        b.Collider?.SetGroup(visible ? b.DefaultGroup : UgcBannerObject.HiddenCollisionGroup);
    }
}
