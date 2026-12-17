using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_dash_cancel.tscn, game data) of the own player's dash cancel on the HUD's real cast path
/// (GitHub issue #197): Flame Wave (10300021) is cast, its cast effect (an attachToNode part kept by the skill state's tag
/// effect e0) comes on the body, then Teleport (10300081) is cast the other way. The client's CStateManager::ChangeState
/// (statemanager.cpp:291-316) runs the old StateSkill's vfunc_5 first, which releases the part to the world at its world
/// transform (stateskill.cpp:516-524, CNifEffect::vfunc_11 nifeffectparam.cpp:946-967), and only then the new state's
/// vfunc_4 turns the body and the effect objects to the new record (stateskill.cpp:442-450). So the part keeps the
/// rotation and place it was cast with, while the body turns and dashes away. Before, the body turned with the part still
/// on it and the part was released turned the other way.
/// The field's effect service is reached through a session whose remote layer sits on the field (the live path offline).
/// Run with `-- --options-file &lt;file&gt;`. Quits 0 when all hold, 1 on a failure, 2 without --options-file.
/// </summary>
public partial class OwnDashCancelCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("own dash cancel: FAIL no --options-file after \"--\"");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new OwnDashCancelDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class OwnDashCancelDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int FlameWave = 10300021, Teleport = 10300081;
    const float AngleTolerance = 0.01f;   // radians
    readonly List<string> fails = new();
    HudScene hud;
    Player player;
    LiveSession made;
    HashSet<EffectInstance> had;
    EffectInstance part;
    Transform3D cast;
    float castRotZ;
    int ticks, step, wait, frames;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private).GetValue(hud);

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; }
            else if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait > 0) { wait--; return; }
        switch (step)
        {
            case 0: Start(); break;
            case 1: WaitPart(); break;
            case 2: Dash(); break;
            case 3: After(); break;
        }
    }

    void Start()
    {
        player = Get<Player>("player");
        var tables = Get<Ms2.Ui.UiModel>("hudModel")?.Tables;
        var field = GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        if (player?.Anims == null || tables == null || field == null) { Check(false, "no player, tables or field"); Done(); return; }
        if (LiveSession.Instance == null)
        {
            made = new LiveSession();
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, made);
        }
        var session = LiveSession.Instance;
        var remoteField = typeof(LiveSession).GetField("remote", Private)!;
        if (remoteField.GetValue(session) == null)
            remoteField.SetValue(session, new RemoteLayer(field, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), field.Packs), 1));
        foreach (var seq in new[] { "Wizard_FlameWave_A", "Wizard_Teleport_A" })
            Check(player.Anims.Sequence(seq) != null, $"the own body has no {seq}");
        if (fails.Count > 0) { Done(); return; }
        castRotZ = player.FacingRotZ;
        had = new HashSet<EffectInstance>(PartsOn(player.CasterVisual));
        Use(FlameWave, castRotZ);
        Check(Get<CastRecord>("ownCast")?.Skill?.Id == FlameWave, "Flame Wave did not enter the skill state");
        step = 1;
    }

    void WaitPart()
    {
        foreach (var e in PartsOn(player.CasterVisual)) if (!had.Contains(e)) { part = e; break; }
        if (part == null)
        {
            if (++frames > 300) { Check(false, "Flame Wave's cast effect did not come on the body in 300 frames"); Done(); }
            return;
        }
        cast = part.GlobalTransform;
        GD.Print($"own dash cancel: Flame Wave part on the body at {cast.Origin}, x {cast.Basis.X}, z {cast.Basis.Z}, body rotZ {player.FacingRotZ}");
        step = 2;
    }

    void Dash()
    {
        var bodyAt = player.GlobalPosition;
        Use(Teleport, castRotZ + 180f);
        Check(Get<CastRecord>("ownCast")?.Skill?.Id == Teleport, "Teleport did not enter the skill state");
        Check(Mathf.Abs(Mathf.Wrap(player.FacingRotZ - (castRotZ + 180f), -180f, 180f)) < 1f,
            $"the body did not turn to the dash's rotation: {player.FacingRotZ} (cast {castRotZ})");
        if (!GodotObject.IsInstanceValid(part) || part.IsQueuedForDeletion())
        {
            Check(false, "the dash stopped Flame Wave's cast effect instead of releasing it");
            Done();
            return;
        }
        Check(!player.CasterVisual.IsAncestorOf(part), "Flame Wave's cast effect is still on the body after the dash");
        var now = part.GlobalTransform;
        GD.Print($"own dash cancel: after the dash cast the part is at {now.Origin}, x {now.Basis.X}, z {now.Basis.Z}, body rotZ {player.FacingRotZ}");
        Same(now, "at the dash cast");
        bodyStart = bodyAt;
        frames = 0;
        step = 3;
    }

    Vector3 bodyStart;

    void After()
    {
        float moved = player.GlobalPosition.DistanceTo(bodyStart);
        if (++frames < 240 && moved < 1f) return;   // the dash moves the body at its key, frames after the cast
        Check(moved >= 1f, $"the body did not dash in {frames} frames ({moved:0.00})");
        if (GodotObject.IsInstanceValid(part) && !part.IsQueuedForDeletion())
        {
            var now = part.GlobalTransform;
            GD.Print($"own dash cancel: {frames} frames on the part is at {now.Origin}, x {now.Basis.X}, z {now.Basis.Z}; the body dashed {moved:0.00}");
            Same(now, $"{frames} frames after the dash");
        }
        Done();
    }

    void Same(Transform3D now, string when)
    {
        float turned = Mathf.Max(now.Basis.X.AngleTo(cast.Basis.X), now.Basis.Z.AngleTo(cast.Basis.Z));
        Check(turned < AngleTolerance, $"{when} Flame Wave's cast effect turned by {Mathf.RadToDeg(turned):0.0} degrees with the body");
        Check(now.Origin.DistanceTo(cast.Origin) < 0.01f, $"{when} Flame Wave's cast effect moved: {cast.Origin} -> {now.Origin}");
    }

    void Use(int skillId, float rotZ)
    {
        var tables = Get<Ms2.Ui.UiModel>("hudModel").Tables;
        var skill = tables.Skills.Skills.Rows.First(s => s.Id == skillId);
        var level = skill.Levels.OrderBy(l => l.Level).First();
        var g = player.GlobalPosition;
        float rad = Mathf.DegToRad(rotZ);
        var r = new CastRecord
        {
            Skill = skill, Level = level, Motion = 0, CastId = LiveSession.NewCastId(), Tick = LiveSession.CastTick(),
            Position = new System.Numerics.Vector3(g.X, -g.Z, g.Y), Direction = new System.Numerics.Vector3(Mathf.Sin(rad), -Mathf.Cos(rad), 0),
            Rotation = new System.Numerics.Vector3(0, 0, rotZ), HasSequence = true,
        };
        typeof(HudScene).GetMethod("UseOwnRecord", Private).Invoke(hud, new object[] { player, r });
    }

    static List<EffectInstance> PartsOn(Node n, List<EffectInstance> into = null)
    {
        into ??= new();
        if (n == null) return into;
        foreach (var c in n.GetChildren())
        {
            if (c is EffectInstance e && GodotObject.IsInstanceValid(e) && !e.IsQueuedForDeletion()) into.Add(e);
            PartsOn(c, into);
        }
        return into;
    }

    void Done()
    {
        foreach (var f in fails) GD.Print("own dash cancel: FAIL " + f);
        GD.Print(fails.Count == 0 ? "own dash cancel: ok" : $"own dash cancel: {fails.Count} FAILED");
        if (made != null) typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        step = 99;
    }
}
