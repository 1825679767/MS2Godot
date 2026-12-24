using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/magic_control_steer.tscn): the ion cannon's guide (skill 10600211, the data set's
/// magicControl row) steered by the local player's move input under a turned camera. StateSkillMagicControl::vfunc_3
/// (stateskillmagiccontrol.cpp:83-100) moves it along CalcMoveDirectionNoYaw of the input (<see cref="Player.SteerDirection"/>),
/// at the row's moveSpeed, never past its maxDistance; the cast's arrow magic (tag = the cast id) follows it each frame and
/// allocates nothing while it does. A row without a maxDistance (the KMS data) keeps the guide at its create point
/// (vfunc_125 returns). Quits with 0 when all hold, else 1.
/// </summary>
public partial class MagicControlSteerCheck : Node
{
    const uint IonCannon = 10600211;
    const long Tag = 0x5501;
    const int Me = 42;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static readonly HitCandidate[] Objects =
    {
        new() { Id = Me, Position = System.Numerics.Vector3.Zero, Body = SkillHit.PlayerBody(System.Numerics.Vector3.Zero, 0), IsOwner = true, Kind = HitKind.Pc, Team = 1, Hp = 1 },
    };

    public override void _Ready()
    {
        var tables = GameTables.Shared(PackSet.Shared(Settings.DataDir), "en");
        var skill = tables.Skills.GetSkillData(IonCannon);
        if (skill == null) { Done("no skill 10600211"); return; }
        SkillAttackData attack = null;
        byte mo = 0, k = 0;
        var level = System.Linq.Enumerable.First(skill.Levels);
        for (int m = 0; m < level.Motions.Count && attack == null; m++)
            for (int a = 0; a < level.Motions[m].Attacks.Count; a++)
                if (level.Motions[m].Attacks[a].MagicPathId != 0) { attack = level.Motions[m].Attacks[a]; mo = (byte)m; k = (byte)a; break; }
        if (attack == null) { Done("no magic path attack"); return; }

        // the camera turned 90 degrees: "forward" (input y 1) is the camera's flat forward, (-sin, 0, -cos) in Godot axes
        var player = new Player { CameraYaw = Mathf.Pi / 2 };
        var at = new System.Numerics.Vector3(100, 200, 30);
        var guides = new SkillMagicGuides();
        var magic = new GuideMagic(Tag, (int)skill.Id, (short)level.Level, mo, k, new List<(long, byte)> { (0x7701, 0) });
        var g = guides.Create(7, Me, true, at, new System.Numerics.Vector3(0, 1, 0), magic, skill, out _);
        var magics = new OwnTagMagics { Guides = guides };
        int t = 1000;
        Check(magics.Add(skill, attack, new CastRecord { CastId = Tag, Position = at },
            new List<SkillDamageTarget> { new(0x7701, 0, 0, System.Array.Empty<SkillDamageLink>()) }, t, tables.MagicPaths,
            _ => System.Numerics.Vector3.Zero, ownerId: Me, objects: Objects) == 1, "the arrow magic is made");
        var owner = new MagicOwner(System.Numerics.Vector3.Zero, 0, true, false, false, Pc: true);

        var fwd = player.SteerDirection(new Vector2(0, 1));
        // Godot forward (-1, 0, 0) at yaw 90 is game (-1, 0, 0) (game = (gx, -gz, gy))
        Check(System.MathF.Abs(fwd.X + 1f) < 1e-4f && System.MathF.Abs(fwd.Y) < 1e-4f && fwd.Z == 0f, $"steer forward under a 90 degree camera: {fwd}");

        long bytes = 0;
        int frames = 0;
        for (int i = 0; i < 60; i++)   // 1 s at 60 fps
        {
            t += 16;
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            g.Step(player.SteerDirection(new Vector2(0, 1)), new System.Numerics.Vector3(0, 1, 0), 1f / 60f);
            magics.Tick(t, 0, owner, Objects, null, null, null, () => 0, null);
            if (i >= 10) { bytes += System.GC.GetAllocatedBytesForCurrentThread() - before; frames++; }
        }
        var moved = g.Position - at;
        bool moves = skill.MagicControlMaxDistance > 0;
        if (moves)
        {
            Check(System.MathF.Abs(moved.X + skill.MagicControlMoveSpeed * 60f / 60f) < 2f && System.MathF.Abs(moved.Y) < 1e-2f && moved.Z == 0f,
                $"1 s forward at {skill.MagicControlMoveSpeed}: moved {moved}");
        }
        else Check(moved == System.Numerics.Vector3.Zero, $"no maxDistance: the guide stays (moved {moved})");
        // the drawn scene effect (what the field shows) is at the guide
        var scene = new List<MagicSceneEffect>();
        magics.SceneEffects(scene);
        Check(magics.Count == 1, $"the magic stays while its guide does ({magics.Count})");
        // GMS2: the row's start offset, half a turn round for this shot (the turn of the fire, 0x1414609e0), from the guide, at the height it was fired at (here from the zero node)
        var row = tables.MagicPaths.Get((uint)attack.MagicPathId, 0);
        var on = attack.Gms2Row ? new System.Numerics.Vector3(g.Position.X - row.FireOffset.X, g.Position.Y - row.FireOffset.Y, row.FireOffset.Z) : g.Position;
        if (scene.Count > 0) Check(System.Numerics.Vector3.Distance(scene[0].At, on) < 1e-2f, $"the magic's effect on the guide: {scene[0].At} vs {on}");
        else Check(OwnTagMagics.MagicEffect(attack).Length == 0, "the arrow's scene effect is shown");
        player.Free();
        GD.Print($"magic control steer: data {Settings.DataDir}, speed {skill.MagicControlMoveSpeed}, maxDistance {skill.MagicControlMaxDistance}, " +
            $"moved {moved.Length():F0}, {bytes} B over {frames} steered frames");
        Check(bytes == 0, $"steering allocates {bytes} B over {frames} frames");
        Done(null);
    }

    void Done(string fatal)
    {
        if (fatal != null) fails.Add(fatal);
        GD.Print(fails.Count == 0 ? "magic control steer: ok" : "magic control steer: FAIL");
        foreach (var f in fails) GD.Print("  " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
