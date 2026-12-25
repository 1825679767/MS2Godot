using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The placed cubes that are lifts (Cube field4c, a lift put down again): <see cref="CubeLifts"/> binds each to its
/// CLiftableObject, whose state then moves and draws the cube's entity as a field lift's (world/FieldLiftables): SetState 0 and 2
/// put it in collision group 9 and show it at once, 1 puts it in group 5 and fades it out in 500 ms (liftableobject.cpp:292-311,
/// :375-392). A lift destroyed by name takes the cube's entity (DestroyLiftByName, worldservice_1.cpp:4451-4456).
/// </summary>
public sealed partial class FieldCubes
{
    /// <summary>SetActive(0)'s fade (liftableobject.cpp:386-390), seconds.</summary>
    const float LiftFade = 0.5f;

    TriggerFade lifted;   // the node that runs the fades, made with the lifts
    CubeLifts cubeLifts;
    int nextLift;

    void AttachLifts()
    {
        if (Lifts == null) return;
        AddChild(lifted = new TriggerFade { Name = "LiftFade" });
        cubeLifts = new CubeLifts(cells, Lifts, ActionDistanceOf);
        Lifts.ActiveSet += OnLiftActive;
        Lifts.CubeDestroyed += OnLiftDestroyed;
    }

    void DetachLifts()
    {
        if (cubeLifts == null) return;
        cubeLifts.Detach();
        cubeLifts = null;
        Lifts.ActiveSet -= OnLiftActive;
        Lifts.CubeDestroyed -= OnLiftDestroyed;
    }

    /// <summary>ActionDistance of the entity the item's cube makes (its install preset, else MS2CubeProp), 150 without one.</summary>
    float ActionDistanceOf(int itemId)
    {
        string preset = itemOf(itemId)?.InstallPreset;
        string model = string.IsNullOrEmpty(preset) ? "MS2CubeProp" : preset;
        if (flats.Get(model) is not { } flat) return CubeLifts.DefaultRange;
        return (float)new FieldEntity { Raw = new XEntity { Id = model, ModelName = model }, Flat = flat }.Number("ActionDistance", CubeLifts.DefaultRange);
    }

    // the cube's draws as one fade target, in its lift's state now (a cube made again by a turn, or standing before the layer)
    void AddLift(int key, Placed p, List<FieldBuilder.FadeDraw> draws)
    {
        var t = new TriggerFade.Target();
        if (p.ByProps) { t.Props = Props; t.PropEntity = p.Entity; }
        else if (draws != null)
            foreach (var d in draws)
            {
                t.Draws.Add(d);
                t.All.Add((d.Mm, d.Index, InstanceRows.Transform(d.Mm, d.Index)));
            }
        p.Lift = t;
        p.LiftId = nextLift++;
        if (cubeLifts?.NameAt(key) is { } name && Lifts.Find(name) is { CubeKey: not null, Active: false })
        {
            p.StateGroup = FieldLiftables.LiftedGroup;
            TriggerFade.Switch(t, false);
        }
    }

    void OnLiftActive(string name, bool active)
    {
        if (Lifts.Find(name)?.CubeKey is not { } key || !placed.TryGetValue(key, out var p) || p.Lift == null) return;
        p.StateGroup = active ? FieldLiftables.ActiveGroup : FieldLiftables.LiftedGroup;
        ApplyPlaced(p);
        if (active)
        {
            lifted.Stop(p.LiftId, p.Lift, true);
            // a hidden draw has no box, so one keyed while it was hidden takes its key anew
            if (p.Sorted != null && Sort != null) foreach (var o in p.Sorted) Sort.Moved(o);
        }
        else lifted.FadeEntity(p.LiftId, p.Lift, false, LiftFade);
    }

    void OnLiftDestroyed(int key)
    {
        if (!placed.TryGetValue(key, out var p) || p.Lift == null) return;
        p.StateGroup = FieldLiftables.LiftedGroup;
        ApplyPlaced(p);
        lifted.Stop(p.LiftId, p.Lift, false);
    }

    /// <summary>For the scene check: the lift cube at the key is drawn (null: no lift's cube there).</summary>
    public bool? LiftShown(int key) => placed.TryGetValue(key, out var p) && p.Lift != null ? p.Lift.Shown && !lifted.Fading(p.LiftId) : null;
    /// <summary>For the scene check: the lift cube at the key fades out.</summary>
    public bool LiftFading(int key) => placed.TryGetValue(key, out var p) && p.Lift != null && lifted.Fading(p.LiftId);
}
