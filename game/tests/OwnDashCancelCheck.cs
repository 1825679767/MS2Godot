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
/// Two more cuts on the same path: a hit and a cast in one frame, before the HUD's frame ran the hit's exit (a bag item's
/// skill in StateHit): the hit's exit is the one that runs (vfunc_5(0xd), stateskill.cpp:517-519), so the part stops rather
/// than being released, as it would at the hit. And a record whose sequence was cut the same way, then a cast whose sequence
/// the body lacks (neither state enters): the old record is exited once and is no longer the state's.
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
    const ulong PartLifeMs = 1400;        // Flame Wave's cast effect lasts 1.5 s
    enum Step { Start, Dash, AfterDash, Hit, CutCast, Cut, Finished }
    readonly List<string> fails = new();
    HudScene hud;
    Player player;
    LiveSession made;
    HashSet<EffectInstance> had;
    EffectInstance part;
    Transform3D cast;
    Vector3 bodyStart;
    float castRotZ;
    ulong castMs;
    int ticks, wait, frames;
    Step step;
    bool casting;   // Flame Wave was cast for the step, its part not found yet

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
        if (step == Step.Finished) return;
        if (step == Step.Start) { Start(); return; }
        if (casting) { WaitPart(); return; }
        switch (step)
        {
            case Step.Dash: Dash(); break;
            case Step.AfterDash: After(); break;
            case Step.Hit: HitThenCast(); break;
            case Step.CutCast: CastFlameWave(Step.Cut); break;
            case Step.Cut: CutThenCast(); break;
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
        CastFlameWave(Step.Dash);
    }

    /// <summary>Casts Flame Wave the way the body faces; <paramref name="next"/> runs once its part is on the body.</summary>
    void CastFlameWave(Step next)
    {
        castRotZ = player.FacingRotZ;
        castMs = Time.GetTicksMsec();
        had = new HashSet<EffectInstance>(PartsOn(player.CasterVisual));
        part = null;
        frames = 0;
        Use(FlameWave, castRotZ);
        Check(Get<CastRecord>("ownCast")?.Skill?.Id == FlameWave, $"Flame Wave did not enter the skill state ({next})");
        step = next;
        casting = true;
    }

    void WaitPart()
    {
        foreach (var e in PartsOn(player.CasterVisual)) if (!had.Contains(e)) { part = e; break; }
        if (part == null)
        {
            if (++frames > 300) { Check(false, $"Flame Wave's cast effect did not come on the body in 300 frames ({step})"); Done(); }
            return;
        }
        cast = part.GlobalTransform;
        casting = false;
        if (step == Step.Dash)
            GD.Print($"own dash cancel: Flame Wave part on the body at {cast.Origin}, x {cast.Basis.X}, z {cast.Basis.Z}, body rotZ {player.FacingRotZ}");
    }

    bool Alive(EffectInstance e) => GodotObject.IsInstanceValid(e) && !e.IsQueuedForDeletion();

    void Dash()
    {
        var bodyAt = player.GlobalPosition;
        Use(Teleport, castRotZ + 180f);
        Check(Get<CastRecord>("ownCast")?.Skill?.Id == Teleport, "Teleport did not enter the skill state");
        Check(Mathf.Abs(Mathf.Wrap(player.FacingRotZ - (castRotZ + 180f), -180f, 180f)) < 1f,
            $"the body did not turn to the dash's rotation: {player.FacingRotZ} (cast {castRotZ})");
        if (!Alive(part))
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
        step = Step.AfterDash;
    }

    void After()
    {
        float moved = player.GlobalPosition.DistanceTo(bodyStart);
        if (!Alive(part))
        {
            // the part lasts 1.5 s and the dash moves the body well inside it; a frame hitch under load can outlast it, and
            // then there is nothing left to compare (the comparison at the dash cast above ran)
            ulong ms = Time.GetTicksMsec() - castMs;
            Check(ms >= PartLifeMs, $"Flame Wave's cast effect was gone {frames} frames into the dash ({moved:0.00} dashed, {ms} ms after the cast)");
            if (ms < PartLifeMs) { Done(); return; }
            GD.Print($"own dash cancel: the part ended at its time ({ms} ms) before the dash moved the body {frames} frames on; no later comparison");
            CastFlameWave(Step.Hit);
            return;
        }
        if (++frames < 240 && moved < 1f) return;   // the dash moves the body at its key, frames after the cast
        Check(moved >= 1f, $"the body did not dash in {frames} frames ({moved:0.00})");
        var now = part.GlobalTransform;
        GD.Print($"own dash cancel: {frames} frames on the part is at {now.Origin}, x {now.Basis.X}, z {now.Basis.Z}; the body dashed {moved:0.00}");
        Same(now, $"{frames} frames after the dash");
        CastFlameWave(Step.Hit);
    }

    /// <summary>A hit cuts Flame Wave and, in the same frame before the HUD's frame ran the hit's exit, Teleport is cast (a
    /// bag item's skill in StateHit): the exit that runs is the hit's, which stops the part (0xd), not a skill change's.</summary>
    void HitThenCast()
    {
        var old = Get<CastRecord>("ownCast");
        player.EnterHit(new StateHitData { Duration = 0.3f }, true);
        Check(player.State == Player.MoveState.Hit && player.SkillSequence == null, $"the hit did not cut Flame Wave (state {player.State})");
        Use(Teleport, castRotZ + 180f);
        Check(Get<CastRecord>("ownCast")?.Skill?.Id == Teleport, "Teleport did not enter the skill state from the hit");
        Check(old?.Ended == true, "the hit's Flame Wave record was not ended");
        bool stopped = !Alive(part);
        Check(stopped, $"a hit then a cast in one frame released Flame Wave's cast effect (still {(part.IsInsideTree() && player.CasterVisual.IsAncestorOf(part) ? "on the body" : "in the world")}) instead of stopping it as the hit does");
        GD.Print($"own dash cancel: hit then cast in one frame: Flame Wave's part {(stopped ? "stopped" : "kept")}, the new state {Get<CastRecord>("ownCast")?.Skill?.Id}");
        wait = 90;   // the hit and the dash end
        step = Step.CutCast;
    }

    /// <summary>Flame Wave's sequence is cut (as by a hit or a death before the HUD's frame), then a cast whose sequence the
    /// body lacks: neither the new state nor the held one enters, and the old record is exited once and left.</summary>
    void CutThenCast()
    {
        var old = Get<CastRecord>("ownCast");
        player.CancelSkillSequence();
        var tables = Get<Ms2.Ui.UiModel>("hudModel").Tables;
        int tried = 0;
        bool used = false;
        int usedId = 0;
        foreach (var skill in tables.Skills.Skills.Rows)
        {
            if (skill.IsEmotion || skill.ActionKind != 0 || !skill.Levels.Any()) continue;
            var level = skill.Levels.OrderBy(l => l.Level).First();
            if (!level.HasSequenceName || level.Motions.Count == 0 || string.IsNullOrEmpty(level.Motions[0].SequenceName)) continue;
            if (player.Anims.Sequence(level.Motions[0].SequenceName) != null) continue;
            if (++tried > 50) break;
            if (Use((int)skill.Id, castRotZ)) { used = true; usedId = (int)skill.Id; break; }
        }
        Check(used, $"no skill without the body's sequence could be cast ({tried} tried)");
        var now = Get<CastRecord>("ownCast");
        Check(now == null, $"the cut Flame Wave record is still the state's after a cast that entered no state (skill {usedId}): {now?.Skill?.Id}");
        Check(old?.Ended == true, "the cut Flame Wave record was not ended");
        GD.Print($"own dash cancel: cut then a cast without the body's sequence (skill {usedId}): the state's record {(now == null ? "none" : now.Skill.Id.ToString())}");
        Done();
    }

    void Same(Transform3D now, string when)
    {
        float turned = Mathf.Max(now.Basis.X.AngleTo(cast.Basis.X), now.Basis.Z.AngleTo(cast.Basis.Z));
        Check(turned < AngleTolerance, $"{when} Flame Wave's cast effect turned by {Mathf.RadToDeg(turned):0.0} degrees with the body");
        Check(now.Origin.DistanceTo(cast.Origin) < 0.01f, $"{when} Flame Wave's cast effect moved: {cast.Origin} -> {now.Origin}");
    }

    bool Use(int skillId, float rotZ)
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
        return (bool)typeof(HudScene).GetMethod("UseOwnRecord", Private).Invoke(hud, new object[] { player, r });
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
        if (step == Step.Finished) return;
        foreach (var f in fails) GD.Print("own dash cancel: FAIL " + f);
        GD.Print(fails.Count == 0 ? "own dash cancel: ok" : $"own dash cancel: {fails.Count} FAILED");
        if (made != null)
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            made.Free();
            made = null;
        }
        step = Step.Finished;
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
