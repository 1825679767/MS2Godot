using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The drawn side of the field's lifts (CLiftableObject, liftableobject.cpp): the server's Liftable states (OnLiftable,
/// scenestategame.cpp:11941, applied by <see cref="LiftableObjects.Apply"/>) set each field lift's active flag
/// (<see cref="LiftableObjects.ActiveSet"/>). SetActive(0), a lift picked up (state 1), fades the entity's alpha 1 to 0
/// over 500 ms and then hides it (:386-390, the timer :313-321); SetActive(1), states 0 and 2, shows it at alpha 1 at
/// once (:375-381). A lift whose entity is removed (Liftable mode 4, DestroyLiftByName, worldservice_1.cpp:4451-4456; or
/// a list that no longer names it, scenestategame.cpp:11973-11991) is hidden at once (<see cref="LiftableObjects.Removed"/>).
/// Each lift entity's instances (drawn and shadow-only, FieldBuilder.LiftableMeshDraws) form one
/// <see cref="TriggerFade.Target"/> in a <see cref="TriggerFade"/> of its own. Nothing runs per frame unless a fade does.
/// The quest effect (<see cref="LiftableObjects.QuestEffectSet"/>, SetEffectEnabled @0x141447910, liftableobject.cpp:242-263) plays
/// CommonResource EFFECT_LIFTABLE_QUEST_EFFECT (+0x350) as a kept effect through the field's effect service, at the lift
/// entity's place, while <see cref="LiftableObjects.UpdateConditions"/> keeps it on (<see cref="Bind"/>).
/// SetState also moves the entity's colliders (CPhysXHelper::SetEntityCollisionGroup, liftableobject.cpp:298-305): to
/// group 9 for states 0 and 2, to group 5 for state 1. A PC's moves meet groups 0x399 (pc.cpp:804-805), so a picked-up
/// lift stops blocking the way. Its own body (FieldBuilder.LiftableColliders) switches with one layer set per state, none
/// per frame. A removed lift's entity goes, and its colliders with it.
/// The action key's highlight (<see cref="LiftableObjects.HighlightSet"/>) outlines the lift's drawn instances
/// (<see cref="DrawsOf"/>, world/FieldInteractDraws.HighlightLift). A lift whose model animates itself is drawn by
/// world/FieldProps (<see cref="UseProps"/>): its target is the props node, which the fade and the outline reach the same way.
/// A lift bound to a placed cube is drawn, faded and collided by world/FieldCubes (FieldCubes.Lifts.cs); its quest effect plays from here.
/// STILL-OPEN: the entity's shadow, which the fade drops with the instances here; a lift entity's attached nifs (AttachedObjects, which the client hangs under
/// the entity's scene graph, so SetActive(0) hides them too) are not bound to its target: no MS2Liftable entity carries
/// AttachedObjects on KMS or GMS2 (0 of the 22 entries, Ms2.Formats.Tests AttachedObjectsTests' carriers line).
/// </summary>
public sealed class FieldLiftables
{
    readonly Dictionary<string, (int Id, TriggerFade.Target Target)> targets = new(System.StringComparer.Ordinal);
    readonly Dictionary<string, FieldBuilder.TriggerCollider> colliders = new(System.StringComparer.Ordinal);
    readonly Dictionary<string, List<(MultiMesh Mm, int Index, Transform3D Xf)>> drawn = new(System.StringComparer.Ordinal);
    readonly Dictionary<string, FieldEntity> propEntities = new(System.StringComparer.Ordinal);
    readonly LiftableObjects lifts;
    bool following;
    int nextId;

    /// <summary>The node that runs the fades, in the tree with the field.</summary>
    public readonly TriggerFade Fader = new() { Name = "LiftableFade" };

    public int Count => targets.Count;

    public FieldLiftables(LiftableObjects lifts, IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> meshDraws,
                          IReadOnlyDictionary<FieldEntity, List<FieldBuilder.FadeDraw>> fadeDraws,
                          IReadOnlyDictionary<FieldEntity, FieldBuilder.TriggerCollider> liftColliders = null)
    {
        this.lifts = lifts;
        if (liftColliders != null)
            foreach (var (e, c) in liftColliders)
                if (!string.IsNullOrEmpty(e.Raw?.Id) && c.Body != null) colliders[e.Raw.Id.ToLowerInvariant()] = c;
        int id = 0;
        foreach (var (e, draws) in meshDraws)
        {
            // the lift's name: the entity's lowercased DataFileID (BindEntity, liftableobject.cpp:186-191)
            string name = e.Raw?.Id;
            if (draws.Count == 0 || string.IsNullOrEmpty(name)) continue;
            var t = new TriggerFade.Target();
            foreach (var (mm, i) in draws) t.All.Add((mm, i, InstanceRows.Transform(mm, i)));
            var outline = new List<(MultiMesh, int, Transform3D)>();
            if (fadeDraws.TryGetValue(e, out var fades))
            {
                t.Draws.AddRange(fades);
                foreach (var d in fades) outline.Add((d.Mm, d.Index, InstanceRows.Transform(d.Mm, d.Index)));
            }
            targets[name.ToLowerInvariant()] = (id++, t);
            drawn[name.ToLowerInvariant()] = outline;
        }
        nextId = id;
        if (lifts == null || targets.Count + colliders.Count == 0) return;
        Follow();
        // states the session applied before this field was drawn (its entities attach during the field load)
        foreach (var (name, (_, t)) in targets)
            if (lifts.Find(name) is { HasEntity: true, Active: false }) TriggerFade.Switch(t, false);
        // (a lift still active may be one no state has reached yet, whose entity keeps its load group: Init's SetState(0)
        // runs before BindEntity, liftableobject.cpp:167-175)
        foreach (var (name, c) in colliders)
            if (lifts.Find(name) is { HasEntity: true, Active: false }) c.SetGroup(LiftedGroup);
    }

    void Follow()
    {
        if (following) return;
        following = true;
        lifts.ActiveSet += OnActive;
        lifts.Removed += OnRemoved;
    }

    /// <summary>
    /// The lifts whose model animates itself, drawn by world/FieldProps (FieldBuilder.DrawnElsewhere): each one's target is
    /// its props node, so SetActive(0) fades and hides that node as it does a lift's instances (TriggerFade's prop fade), and
    /// <see cref="PropEntityOf"/> gives the action key's outline the node's entity. 14 of KMS's 481 map lifts.
    /// </summary>
    public void UseProps(FieldProps props, IEnumerable<FieldEntity> drawnByProps)
    {
        if (props == null || drawnByProps == null) return;
        int added = 0;
        foreach (var e in drawnByProps)
        {
            if (!FieldBuilder.IsLiftable(e) || string.IsNullOrEmpty(e.Raw?.Id)) continue;
            string name = e.Raw.Id.ToLowerInvariant();
            if (targets.ContainsKey(name)) continue;
            var t = new TriggerFade.Target { Props = props, PropEntity = e };
            targets[name] = (nextId++, t);
            propEntities[name] = e;
            added++;
            if (lifts?.Find(name) is { HasEntity: true, Active: false }) TriggerFade.Switch(t, false);
        }
        if (added > 0 && lifts != null) Follow();
    }

    /// <summary>The entity of a lift drawn by world/FieldProps (<see cref="UseProps"/>); null for none.</summary>
    public FieldEntity PropEntityOf(string name) => name != null && propEntities.TryGetValue(name, out var e) ? e : null;

    /// <summary>SetState's groups (liftableobject.cpp:298-305): states 0 and 2 put the entity in group 9, state 1 in group 5.</summary>
    public const int ActiveGroup = 9, LiftedGroup = 5;

    /// <summary>The collision group the lift's own body is in (null: it has none).</summary>
    public int? Group(string name) => name != null && colliders.TryGetValue(name, out var c) ? c.Body.Group : null;

    /// <summary>Whether the lift's own body is in the world (it has a layer).</summary>
    public bool Collides(string name) => name != null && colliders.TryGetValue(name, out var c) && c.Body.CollisionLayer != 0;

    /// <summary>The lift's drawn instances (no shadow-only ones) at their load transform, which the action key's highlight
    /// outlines; null for no lift of that name.</summary>
    public IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)> DrawsOf(string name) =>
        name != null && drawn.TryGetValue(name, out var d) ? d : null;

    /// <summary>Stops following the session's states (the field leaves).</summary>
    public void Detach()
    {
        if (lifts == null) return;
        if (following) { lifts.ActiveSet -= OnActive; lifts.Removed -= OnRemoved; following = false; }
        lifts.QuestEffectSet -= OnQuestEffect;
    }

    IRegionSkillEffects effects;
    string questEffect;
    readonly Dictionary<string, int> questHandles = new(System.StringComparer.Ordinal);

    /// <summary>The field's effect service and CommonResource's EFFECT_LIFTABLE_QUEST_EFFECT: the quest effects that run play
    /// now, and later ones follow <see cref="LiftableObjects.QuestEffectSet"/>.</summary>
    public void Bind(IRegionSkillEffects service, string effectXml)
    {
        if (lifts == null || service == null || string.IsNullOrEmpty(effectXml)) return;
        effects = service;
        questEffect = effectXml;
        lifts.QuestEffectSet += OnQuestEffect;
        foreach (var l in lifts.All)
            if (l.EffectOn) OnQuestEffect(l.Name, true);
    }

    void OnQuestEffect(string name, bool on)
    {
        if (questHandles.Remove(name, out int h) && h != 0) effects.FadeOut(h, 0);
        if (!on) { GD.Print($"live: lift {name} quest effect off"); return; }
        var l = lifts.Find(name);
        if (l == null) return;
        // The client attaches the effect to the entity's node (SetEffectEnabled @0x141447910 -> FUN_141b6efc0), so it takes
        // the entity's rotation and scale as well as its position.
        var rot = l.Entity?.RotationDeg ?? default;
        float scale = l.Entity != null ? (float)l.Entity.Scale : 1;
        int spawned = effects.Spawn(questEffect, new Xform(l.Position,
            DummyWorld.EulerXyz(rot.X, rot.Y, rot.Z), scale <= 0 ? 1 : scale), false, 0);
        if (spawned != 0) questHandles[name] = spawned;
        GD.Print($"live: lift {name} quest effect {(spawned != 0 ? "on" : "not spawned")}");
    }

    /// <summary>Whether the lift's entity is drawn (null: no drawn instances).</summary>
    public bool? Shown(string name) => name != null && targets.TryGetValue(name, out var t) ? t.Target.Shown : null;

    void OnActive(string name, bool active)
    {
        // SetEntityCollisionGroup(entity, 9 or 5, 0, 1) before SetActive (liftableobject.cpp:298-305)
        if (colliders.TryGetValue(name, out var c)) c.SetGroup(active ? ActiveGroup : LiftedGroup);
        if (!targets.TryGetValue(name, out var t)) return;
        GD.Print($"live: lift {name} {(active ? "shown" : "fades out")}");
        if (active) Fader.Stop(t.Id, t.Target, true);
        else Fader.FadeEntity(t.Id, t.Target, false, 0.5f);
    }

    /// <summary>Whether a lift of the field was destroyed: its drawing and its collision are gone for good, so the field
    /// cannot be kept over a channel change.</summary>
    public bool RemovedAny { get; private set; }

    /// <summary>The lifts as the field's load left them, before the same entities are attached again (a channel change that
    /// keeps the map, <see cref="Field.ResetForChannel"/>): shown, in their load collision group, no quest effect.</summary>
    public void ResetToLoad()
    {
        foreach (int h in questHandles.Values)
            if (h != 0) effects.FadeOut(h, 0);
        questHandles.Clear();
        foreach (var (id, t) in targets.Values)
            if (!t.Shown || Fader.Fading(id)) Fader.Stop(id, t, true);
        foreach (var c in colliders.Values)
            if (c.Body.Group != c.Group) c.SetGroup(c.Group);
    }

    void OnRemoved(string name)
    {
        RemovedAny = true;
        // the entity is destroyed (DestroyLiftByName, worldservice_1.cpp:4451-4456): its actors leave the scene
        if (colliders.Remove(name, out var c)) c.SetOn(false);
        drawn.Remove(name);
        propEntities.Remove(name);
        if (!targets.Remove(name, out var t)) return;
        GD.Print($"live: lift {name} removed");
        Fader.Stop(t.Id, t.Target, false);
    }
}
