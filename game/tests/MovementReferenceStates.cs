using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>What the state courses of <see cref="MovementReferenceCheck"/> add: the body with its sequences, ladders, cubes to climb, moving
/// blocks, and what a skill or the server starts (dash, glide, hit).</summary>
public partial class MovementReferenceCheck
{
    readonly List<(double At, string[] Line)> acts = new();
    readonly List<string[]> markerLines = new();
    readonly Dictionary<string, StaticBody3D> markerBodies = new();
    GlideData glideRow;
    float face;
    ulong frame;
    int acted;
    double heldTo = double.MaxValue;
    Action<Player.MoveState> enter;

    /// <summary>The own body of the data with its action table, as <see cref="ClimbTopHitchCheck"/> builds it.</summary>
    Player DataBody()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        var body = Player.Create(visual, anim, faceGrids);
        body.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        if (System.Environment.GetEnvironmentVariable("MS2_MOVE_BLENDS") == "1") PrintBlends(body.Anims);
        return body;
    }

    /// <summary>The body's transitions between the sequences 0 to 43 that are not its default one: what the reference's own table holds.</summary>
    static void PrintBlends(ActionAnims anims)
    {
        GD.Print($"blend default {anims.DefaultTransition?.Type} {anims.DefaultTransition?.Duration}");
        for (int a = 0; a <= 43; a++)
            for (int b = 0; b <= 43; b++)
                if (a != b && anims.Transition(anims.Name((ActionAnims.Act)a), anims.Name((ActionAnims.Act)b)) is { } t
                    && (t.Type != anims.DefaultTransition?.Type || Math.Abs(t.Duration - anims.DefaultTransition.Duration) > 1e-4f))
                    GD.Print($"blend {a} {b} {t.Type} {t.Duration}");
    }

    void ClearStates()
    {
        pc.Climbs = new Climbables();
        pc.Cubes = new CubeGrid();
        pc.Platforms = null;
        markerLines.Clear();
        markerBodies.Clear();
    }

    bool WorldLine(string[] t)
    {
        switch (t[0])
        {
            case "ladder":
                pc.Climbs.All.Add(new Climbables.Climb { Name = "ladder" + pc.Climbs.All.Count, Position = Up(F(t[1]), F(t[2]), F(t[3])), YawDeg = F(t[4]), Extrude = F(t[5]), Usable = true });
                return true;
            case "rope":
                pc.Climbs.All.Add(new Climbables.Climb { Name = "rope" + pc.Climbs.All.Count, Position = Up(F(t[1]), F(t[2]), F(t[3])), IsRope = true, Usable = true });
                return true;
            case "cube":
                float x = F(t[1]) * MoveConfig.CubeSize, y = F(t[2]) * MoveConfig.CubeSize, z = (F(t[3]) - 1) * MoveConfig.CubeSize;
                pc.Cubes.Cells.AddMapCube(CubeGrid.Key(new Vector3(x, y, z)), new System.Numerics.Vector3(x, y, z));
                return true;
            case "gliderow":
                glideRow = new GlideData
                {
                    HorizontalVelocity = F(t[1]), HorizontalAccelerate = F(t[2]), GlideHorizontalAccelerateLimit = F(t[3]), VerticalVelocity = F(t[4]),
                    VerticalAccelerate = F(t[5]), GlideVerticalAccelerateLimit = F(t[6]), Gravity = F(t[7]), VerticalVibrateAmplitude = F(t[8]),
                    VerticalVibrateFrequency = F(t[9]), HeightLimit = F(t[10]), OnGroundDisable = true,
                };
                return true;
            case "marker":
                var body = Body(0);
                var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(F(t[4]), F(t[6]), F(t[5])) } };
                shape.SetMeta(FieldBuilder.BreakableMeta, "marker" + markerLines.Count);
                body.AddChild(shape);
                body.Position = Up(F(t[1]), F(t[2]), F(t[3]) + F(t[6]) / 2);
                markerBodies["marker" + markerLines.Count] = body;
                markerLines.Add(t);
                return true;
            case "seq": return true;
        }
        return false;
    }

    void PlaceStates()
    {
        pc.SetRotZ(face);
        pc.Push.Reset();
        frame = 1;
        acted = 0;
        heldTo = double.MaxValue;
        enter ??= typeof(Player).GetMethod("Enter", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(Player.MoveState) }).CreateDelegate<Action<Player.MoveState>>(pc);
        for (int i = 0; i < 2; i++) pc.Anim.Advance(1);
        if (markerLines.Count == 0) return;
        // the blocks from their start, as BreakableObjects.Attach sets a marker up from its entity's properties
        var markers = pc.Platforms = new BreakableObjects();
        var moving = (List<BreakableObjects.Marker>)typeof(BreakableObjects).GetField("moving", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(markers);
        markers.Moved = m => markerBodies[m.Name].Position = Up((float)m.Position.X, (float)m.Position.Y, (float)m.Position.Z + (float)m.Size.Z / 2);
        markers.Moved += m => markerBodies[m.Name].ForceUpdateTransform();
        for (int i = 0; i < markerLines.Count; i++)
        {
            var t = markerLines[i];
            var m = markers.AddMarker("marker" + i, 2);
            void Set(string name, object value) => typeof(BreakableObjects.Marker).GetProperty(name).SetValue(m, value);
            var at = new Vec3(F(t[1]), F(t[2]), F(t[3]));
            Set("Size", new Vec3(F(t[4]), F(t[5]), F(t[6])));
            Set("Position", at);
            Set("PosBase", at);
            Set("MoveDir", new Vec3(F(t[7]), F(t[8]), F(t[9])));
            Set("Speed", F(t[10]));
            Set("WaitStart", F(t[11]) / 1000);
            Set("MoveTime", F(t[12]) / 1000);
            Set("WaitEnd", F(t[13]) / 1000);
            Set("Physics", true);
            Set("HasBox", true);
            moving.Add(m);
            markers.Moved(m);
        }
        markers.UpdateOnce(frame++, 0, 0);
    }

    /// <summary>The frame's blocks, before the pc moves, then what a skill or the server starts in it.</summary>
    void BeforeStep(double at, double dt)
    {
        int now = (int)((at + dt) * 1000 + .001);
        if (at >= heldTo - 1e-6)
        {
            heldTo = double.MaxValue;
            enter(Player.MoveState.Idle);
        }
        pc.Platforms?.UpdateOnce(frame++, now, now);
        for (; acted < acts.Count && at >= acts[acted].At - 1e-6; acted++)
        {
            var t = acts[acted].Line;
            if (t[2] == "dash") pc.StartDash();
            else if (t[2] == "glide") pc.StartGlide(1, 1, glideRow);
            else if (t[2] == "edge") pc.StartClimbSkill();
            else if (t[2] == "held")
            {
                // a cut scene's emotion without a sequence: the body is held where it is until the state changes
                pc.EnterTriggerEmotion(new Ms2.Ui.Guide.TriggerEmotionData(Array.Empty<string>(), 0, 0, 0, false));
                heldTo = at + F(t[3]);
            }
            else if (t[2] == "hit")
            {
                // x y distance seconds curve up fall pause down
                pc.EnterHit(new StateHitData { SpeedRate = 1, PauseTime = F(t[10]), Distance = F(t[5]) / 100, Duration = F(t[6]), UpDistance = F(t[8]), Down = int.Parse(t[11]) }, true);
                pc.Push.Reset();
                pc.Push.Dir = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(F(t[3]), F(t[4]), 0));
                pc.Push.Speed = F(t[5]) / 100;
                pc.Push.Duration = F(t[6]);
                pc.Push.Lift = F(t[8]) != 0;
                pc.Push.Fall = int.Parse(t[9]);
                pc.Push.SetCurve(int.Parse(t[7]));
            }
        }
    }
}
