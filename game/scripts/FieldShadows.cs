using System.Xml.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2Godot;

/// <summary>
/// The shadow option level of the field and what it turns on. The level is the larger of the graphics option's
/// shadowLevel and the field's &lt;shadow optionHighLevel&gt; (FUN_140ae1c10, breakableobject.cpp:92-95: DAT_1439f8208 from
/// CMainSystem::ApplyFrameLimit mainsystem.cpp:587-591, DAT_143ae2960 from FUN_141610450 unit_14160fb10.cpp:280-286).
/// The thresholds come from Table/graphicOption.xml's &lt;shadow&gt; rows (CGraphicOptionTable).
/// </summary>
public static class FieldShadows
{
    sealed class Entry
    {
        public Node3D Owner, Model;
        public string Kind;
        public float Radius, Lift;
        public CollisionObject3D Exclude;
        public bool Visible = true, Enabled = true, ForcedOff;
    }

    static GraphicOptionTable table;
    static int fieldHigh;
    static readonly List<Entry> entries = new();

    /// <summary>The shadow level of the field being built or running.</summary>
    public static int Level { get; private set; } = 2;

    /// <summary>Sets <see cref="Level"/> for a field (its fielddata optionHighLevel, 0 without one) and clears the
    /// previous field's character shadow registrations.</summary>
    public static void Begin(PackSet packs, int fieldHighLevel)
    {
        table ??= packs.Exists("Xml", "table/graphicoption.xml")
            ? GraphicOptionTable.Parse(PackXml.Parse(packs.Read("Xml", "table/graphicoption.xml")))
            : new GraphicOptionTable();
        fieldHigh = fieldHighLevel;
        entries.Clear();
        Level = Math.Max(GameOptions.Current.GraphicOption.ShadowLevel, fieldHighLevel);
    }

    /// <summary>Clears registered character/NPC/mount shadow entries when leaving a field.</summary>
    public static void Clear() => entries.Clear();

    /// <summary>Live shadow-level change on the active field (CMainSystem::ApplyFrameLimit @0x141474450 ->
    /// SetFrameLimit @0x141610410 -> FUN_141610490 @0x141610490): updates <see cref="Level"/> and refreshes every
    /// registered character/NPC/mount's simple blob shadow and real shadow casters. Returns whether the effective
    /// level changed.</summary>
    public static bool ApplyLevel(PackSet packs, int optionLevel)
    {
        if (table == null && packs != null)
            table = packs.Exists("Xml", "table/graphicoption.xml")
                ? GraphicOptionTable.Parse(PackXml.Parse(packs.Read("Xml", "table/graphicoption.xml")))
                : new GraphicOptionTable();
        int next = Math.Max(optionLevel, fieldHigh);
        if (next == Level) return false;
        Level = next;
        bool blobLoaded = false;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Owner == null || !GodotObject.IsInstanceValid(e.Owner))
            {
                entries.RemoveAt(i);
                continue;
            }
            bool wantSimple = SimpleShadow(e.Kind);
            var existing = e.Owner.GetNodeOrNull<BlobShadow>(ShadowNode);
            if (wantSimple)
            {
                if (existing == null)
                {
                    if (!blobLoaded && packs != null) { BlobShadow.Load(packs); blobLoaded = true; }
                    existing = BlobShadow.Add(e.Owner, e.Radius, e.Lift, e.Exclude);
                }
                if (existing != null)
                {
                    existing.Off = !e.Visible;
                    existing.Enabled = e.Enabled;
                }
            }
            else if (existing != null)
            {
                e.Owner.RemoveChild(existing);
                existing.QueueFree();
            }
            if (e.Model != null && GodotObject.IsInstanceValid(e.Model) && !e.ForcedOff)
            {
                if (RealShadow(e.Kind)) On(e.Model);
                else Off(e.Model);
            }
        }
        return true;
    }

    static Entry FindByOwner(Node3D owner)
    {
        if (owner == null) return null;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Owner == null || !GodotObject.IsInstanceValid(e.Owner)) { entries.RemoveAt(i); continue; }
            if (ReferenceEquals(e.Owner, owner)) return e;
        }
        return null;
    }

    static Entry FindByModel(Node3D model)
    {
        if (model == null) return null;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (e.Owner == null || !GodotObject.IsInstanceValid(e.Owner)) { entries.RemoveAt(i); continue; }
            if (ReferenceEquals(e.Model, model)) return e;
        }
        return null;
    }

    /// <summary>The sun casts shadows and the field's objects are casters: level &gt;= GetShadowOption(5), mapObject
    /// (MS2LightService::UpdateLightShadow ms2lightservice.cpp:356-385; WorldService::FUN_141bbd490 worldservice_1.cpp:3412-3432
    /// clears an entity's casters below it, SetShadowEnabled worldservice_1.cpp:6990-7005).</summary>
    public static bool MapObjects => Level >= (table?.ShadowOption(GraphicOptionTable.MapObject) ?? 5);

    /// <summary>The kind's simple ground shadow shows: GetShadowOptionOffset &lt;= level &lt; GetShadowOption ("visible",
    /// CObjectShadow's update @0x1416105c0, unit_14160fb10.cpp:310-333; at or above GetShadowOption the real shadow
    /// replaces it).</summary>
    public static bool SimpleShadow(string kind) =>
        table != null && Level >= table.ShadowOptionOffset(kind) && Level < table.ShadowOption(kind);

    /// <summary>The kind's model casts the sun's shadow: level &gt;= GetShadowOption. CObjectShadow's update pushes its "shown"
    /// state (true only from that level, UpdateVisibility unit_14160fb10.cpp:310-333) to the owner's scene node as the caster
    /// flag (UpdateShadow unit_14160fb10.cpp:238-243, FUN_141567540 unit_141567000.cpp:229-262), and a new shadow starts dirty
    /// (unit_14160fb10.cpp:411), so below that level the character casts nothing even with the sun's shadow on.</summary>
    public static bool RealShadow(string kind) => Level >= (table?.ShadowOption(kind) ?? 5);

    /// <summary>The client's CObjectShadow for a character of the kind (MyPC::vfunc_49 kind 0, PC::vfunc_49 kind 1,
    /// CNpc::vfunc_49 kind 2/3): the simple shadow under <paramref name="owner"/> where <see cref="SimpleShadow"/> holds, and the
    /// model's meshes kept out of the sun's shadow below <see cref="RealShadow"/>. Call after the model is complete (equips
    /// included). FUN_141567540 skips nodes tagged "NoShadow", which keep their own flag; a loaded NIF has no caster mark, so
    /// that flag is off (ModelMesh.NoShadow) and clearing every mesh here gives the same result.</summary>
    public static void Character(Node3D owner, Node3D model, string kind, float radius, float lift, CollisionObject3D exclude = null)
    {
        Entry entry = null;
        if (owner != null)
        {
            entry = FindByOwner(owner);
            if (entry == null) entries.Add(entry = new Entry { Owner = owner });
            entry.Model = model;
            entry.Kind = kind;
            entry.Radius = radius;
            entry.Lift = lift;
            entry.Exclude = exclude;
            entry.ForcedOff = false;
        }
        if (SimpleShadow(kind) && owner != null)
        {
            var blob = owner.GetNodeOrNull<BlobShadow>(ShadowNode) ?? BlobShadow.Add(owner, radius, lift, exclude);
            if (blob != null && entry != null) { blob.Off = !entry.Visible; blob.Enabled = entry.Enabled; }
        }
        ModelCasters(model, kind);
    }

    /// <summary>The model part of <see cref="Character"/> alone: its meshes kept out of the sun's shadow below
    /// <see cref="RealShadow"/>, for a body built again under an owner that has its simple shadow.</summary>
    public static void ModelCasters(Node3D model, string kind)
    {
        if (model != null)
        {
            var entry = FindByModel(model) ?? (model.GetParent() is Node3D p ? FindByOwner(p) : null);
            if (entry != null) { entry.Model = model; entry.Kind = kind; entry.ForcedOff = false; }
            if (!RealShadow(kind)) Off(model);
            else if (model.HasMeta(CastersOffMeta)) On(model);
        }
        RtAmbientOcclusion.AddBody(model);   // its capsule in the ray traced ambient occlusion (nothing with the option off)
    }

    /// <summary>SetShadowCaster(model, false) (CNpc::FUN_1410932c0(false), unit_14108e1e0_npcactorandvibrate.cpp:1141-1146):
    /// the model's meshes out of the sun's shadow.</summary>
    public static void CastersOff(Node3D model)
    {
        if (model != null)
        {
            if (FindByModel(model) is { } entry) entry.ForcedOff = true;
            Off(model);
        }
        RtAmbientOcclusion.RemoveBody(model);
    }

    /// <summary>A model whose casters were cleared (<see cref="ModelCasters"/> below the level, <see cref="CastersOff"/>) keeps
    /// them cleared on the parts built again later (EquipApplier.Apply/Reapply call this when their mesh changes end): the
    /// client's casters are cleared on the whole model (SetShadowCaster @0x141567330), new parts included, while here a
    /// rebuilt part (a cap put on or off rebuilds the hair, ears and face too) came back casting with its shadow-only twin
    /// shown, and a body twin hidden before came back with the body's shown state.</summary>
    public static void Recast(Node3D model)
    {
        if (model == null) return;
        if (model.HasMeta(CastersOffMeta)) NoCasters(model);
        else if (ShadowDisabledAbove(model)) Hold(model);
    }

    /// <summary>A node at or above <paramref name="n"/> had <see cref="SetShadowEnabled"/>(false).</summary>
    internal static bool ShadowDisabledAbove(Node n)
    {
        for (; n != null; n = n.GetParent())
            if (n.HasMeta(ShadowOffMeta)) return true;
        return false;
    }

    /// <summary>A model at or above <paramref name="n"/> had its casters cleared (<see cref="ModelCasters"/> below the level,
    /// <see cref="CastersOff"/>).</summary>
    internal static bool CastersClearedAbove(Node n)
    {
        for (; n != null; n = n.GetParent())
            if (n.HasMeta(CastersOffMeta)) return true;
        return false;
    }

    static void Off(Node3D model)
    {
        model.SetMeta(CastersOffMeta, true);
        NoCasters(model);
    }

    static void On(Node3D model)
    {
        if (model.HasMeta(CastersOffMeta)) model.RemoveMeta(CastersOffMeta);
        RestoreCasters(model);
        if (ShadowDisabledAbove(model)) Hold(model);   // its owner's shadow is disabled: still nothing cast
    }

    static readonly StringName CastersOffMeta = "casters_off";
    static readonly StringName OrigCastMeta = "ms2_orig_cast_shadow";
    static readonly StringName ShadowHiddenMeta = "ms2_shadow_twin_hidden";

    /// <summary>The name <see cref="BlobShadow.Add"/> gives the shadow node under its owner.</summary>
    public const string ShadowNode = "Shadow";

    /// <summary>GameObject::SetShadowVisible on <paramref name="owner"/>: its simple shadow off or on (nothing without one).</summary>
    public static void SetShadowVisible(Node3D owner, bool shown)
    {
        if (FindByOwner(owner) is { } e) e.Visible = shown;
        if (owner?.GetNodeOrNull<BlobShadow>(ShadowNode) is { } s) s.Off = !shown;
    }

    /// <summary>GameObject::vfunc_31 on <paramref name="owner"/> (gameobject.cpp:638, SetEnabled @0x14160fe10,
    /// unit_14160fb10.cpp:186-190; PC::vfunc_31 pc.cpp:1160-1169 forces it off in state 0x3f): its simple shadow enabled or
    /// not, and its sun shadow with it. UpdateVisibility (unit_14160fb10.cpp:310-333) makes "shown" need the enabled flag, and
    /// UpdateShadow (unit_14160fb10.cpp:238-262) pushes "shown" to the owner's scene and its shown equip models as the caster
    /// flag (FUN_141567540, unit_141567000.cpp:229-262): off clears every caster, on sets them again. Here the meshes under
    /// the owner keep their own setting while it is off and get it back when it comes on; a model whose casters are off for
    /// the level (<see cref="ModelCasters"/>, <see cref="CastersOff"/>) stays off, as "shown" is false there either way.</summary>
    public static void SetShadowEnabled(Node3D owner, bool enabled)
    {
        if (owner == null) return;
        if (FindByOwner(owner) is { } e) e.Enabled = enabled;
        if (owner.GetNodeOrNull<BlobShadow>(ShadowNode) is { } s) s.Enabled = enabled;
        if (owner.HasMeta(ShadowOffMeta) != enabled) return;   // unchanged (SetEnabled sets dirty only on a change)
        if (enabled)
        {
            owner.RemoveMeta(ShadowOffMeta);
            Release(owner, false);
        }
        else
        {
            owner.SetMeta(ShadowOffMeta, true);
            Hold(owner);
        }
    }

    static readonly StringName ShadowOffMeta = "shadow_off";
    /// <summary>A mesh's own cast setting, kept while its owner's shadow is disabled.</summary>
    internal static readonly StringName HeldCastMeta = "held_cast";

    /// <summary>The meshes under <paramref name="n"/> out of the sun's shadow for <see cref="SetShadowEnabled"/>(false), each
    /// one's setting kept to give back (a shadow-only twin hidden, as in <see cref="NoCasters"/>).</summary>
    static void Hold(Node n)
    {
        if (n is GeometryInstance3D g && !g.HasMeta(HeldCastMeta))
        {
            var cast = g.CastShadow;
            if (cast == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
            {
                if (g.Visible) { g.SetMeta(HeldCastMeta, (int)cast); g.Visible = false; }
            }
            else if (cast != GeometryInstance3D.ShadowCastingSetting.Off)
            {
                g.SetMeta(HeldCastMeta, (int)cast);
                g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }
        foreach (var c in n.Kids()) Hold(c);
    }

    /// <summary>Gives back what <see cref="Hold"/> kept, except under a model whose casters are off for the level.</summary>
    static void Release(Node n, bool levelOff)
    {
        levelOff |= n.HasMeta(CastersOffMeta);
        if (n is GeometryInstance3D g && g.HasMeta(HeldCastMeta))
        {
            var cast = (GeometryInstance3D.ShadowCastingSetting)(int)g.GetMeta(HeldCastMeta);
            g.RemoveMeta(HeldCastMeta);
            if (!levelOff)
            {
                if (cast == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) g.Visible = true;
                else g.CastShadow = cast;
            }
            // Off for the level: the level's own record takes it, so a live level rise (On) gives it back.
            else if (cast == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) g.SetMeta(ShadowHiddenMeta, true);
            else if (!g.HasMeta(OrigCastMeta)) g.SetMeta(OrigCastMeta, (int)cast);
        }
        foreach (var c in n.Kids()) Release(c, levelOff);
    }

    /// <summary>An npc's row: CNpc::vfunc_49 (unit_14108e1e0_npcactorandvibrate.cpp:2240-2249) takes bossMonster when IsBoss
    /// (CNpc::IsBoss = CNpcData::IsBoss), else monster; its shadow is sized by the model's shadowScale and lifted 1.</summary>
    public static string NpcKind(Ms2.Formats.World.NpcRow row) => row.IsBoss ? GraphicOptionTable.BossMonster : GraphicOptionTable.Monster;

    /// <summary>Below the level the client clears the model's shadow casters (SetShadowCaster @0x141567330,
    /// unit_141567000.cpp:184-224): nothing of it goes into the shadow, and what it draws stays as drawn. A shadow-only twin
    /// (ModelBuilder.Attached's "_shadow" mesh of a blended mesh) draws nothing but its shadow, so it is
    /// hidden: with its cast set Off it was drawn in colour with its caster material, the opaque form of the mesh's own
    /// texture (a face item's default face drawn under the face layer: eyes and brows of another face over the shown one).
    /// Original cast settings are recorded in metadata so raising the shadow level live restores them without enabling
    /// meshes that never cast (NoShadow, glow twins, culled blended meshes).</summary>
    static void NoCasters(Node n)
    {
        if (n is GeometryInstance3D g)
        {
            if (g.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
            {
                if (g.Visible)
                {
                    g.Visible = false;
                    g.SetMeta(ShadowHiddenMeta, true);
                }
            }
            else if (g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
            {
                if (!g.HasMeta(OrigCastMeta)) g.SetMeta(OrigCastMeta, (int)g.CastShadow);
                g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) NoCasters(n.GetChild(i));
    }

    static void RestoreCasters(Node n)
    {
        if (n is GeometryInstance3D g)
        {
            if (g.HasMeta(ShadowHiddenMeta))
            {
                g.RemoveMeta(ShadowHiddenMeta);
                if (g.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) g.Visible = true;
            }
            else if (g.HasMeta(OrigCastMeta))
            {
                var orig = (GeometryInstance3D.ShadowCastingSetting)g.GetMeta(OrigCastMeta).AsInt32();
                g.RemoveMeta(OrigCastMeta);
                g.CastShadow = orig;
            }
        }
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) RestoreCasters(n.GetChild(i));
    }
}
