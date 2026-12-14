using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/no_sequence_motion.tscn, game data): a skill's next motion without a sequence name enters the
/// skill state as the client does. MyPC::vfunc_102 (mypc.cpp:1213-1216) enters StateSkill for a level with a sequence name;
/// FUN_1417f0940 (stateskill.cpp:2206-2252) clears m_spNext and m_b48, and the empty name plays nothing, so FUN_1417ee120
/// (:2891-2894) waits in FUN_1417ef4a0 with the new record: no next cast, no 5 s end. Every level whose motion 0 has a sequence
/// the own body plays and whose motion 1 has none is listed; the first is cast offline from motion 0 and its sequence plays to
/// its end on the HUD's real path. Then the state's record is motion 1, the next press is cleared, the body holds, and over
/// the next frames no further cast is made. Before, the motion was cast again each frame and the old record stayed.
/// Run with `-- --options-file &lt;file&gt;`. Quits 0 when all hold, 1 on a failure, 2 without --options-file.
/// </summary>
public partial class NoSequenceMotionCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("no sequence motion: FAIL no --options-file after \"--\"");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new NoSequenceMotionDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class NoSequenceMotionDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    HudScene hud;
    Player player;
    CastRecord first;
    CastRecord entered;
    int ticks, step, wait, frames;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private).GetValue(hud);
    void Set(string name, object v) => typeof(HudScene).GetField(name, Private).SetValue(hud, v);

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
            case 1: WaitEnd(); break;
            case 2: Hold(); break;
        }
    }

    void Start()
    {
        player = Get<Player>("player");
        var tables = Get<Ms2.Ui.UiModel>("hudModel")?.Tables;
        if (player?.Anims == null || tables == null) { Check(false, "no player or tables"); Done(); return; }
        var found = new List<SkillLevelData>();
        foreach (var s in tables.Skills.Skills.Rows.OrderBy(s => s.Id))
            foreach (var lv in s.Levels.OrderBy(l => l.Level))
                if (lv.HasSequenceName && lv.Motions.Count >= 2 && !string.IsNullOrEmpty(lv.Motions[0].SequenceName)
                    && string.IsNullOrEmpty(lv.Motions[1].SequenceName))
                    found.Add(lv);
        GD.Print($"no sequence motion: {found.Count} levels with a motion 1 without a sequence: "
            + string.Join(", ", found.GroupBy(l => l.Skill.Id).Select(g => $"{g.Key} x{g.Count()}")));
        var pick = found.FirstOrDefault(l => player.Anims.Sequence(l.Motions[0].SequenceName) != null);
        Check(pick != null, "no such level whose motion 0 the own body plays");
        if (pick == null) { Done(); return; }
        var g = player.GlobalPosition;
        first = new CastRecord
        {
            Skill = pick.Skill, Level = pick, Motion = 0, CastId = Net.LiveSession.NewCastId(), Tick = Net.LiveSession.CastTick(),
            Position = new System.Numerics.Vector3(g.X, -g.Z, g.Y), Direction = new System.Numerics.Vector3(0, -1, 0),
            Rotation = new System.Numerics.Vector3(0, 0, player.FacingRotZ), HasSequence = true,
        };
        GD.Print($"no sequence motion: casting {pick.Skill.Id} level {pick.Level} motion 0 \"{pick.Motions[0].SequenceName}\"");
        typeof(HudScene).GetMethod("UseOwnRecord", Private).Invoke(hud, new object[] { player, first });
        Check(Get<CastRecord>("ownCast") == first && player.SkillSequence != null, "motion 0 did not start the skill state");
        if (Get<CastRecord>("ownCast") != first) { Done(); return; }
        step = 1;
    }

    void WaitEnd()
    {
        var c = Get<CastRecord>("ownCast");
        if (c != first || Get<bool>("ownEnded")) { entered = c; step = 2; frames = 0; return; }
        if (++frames > 900) { Check(false, "motion 0's sequence did not end in 900 frames"); Done(); }
    }

    void Hold()
    {
        var c = Get<CastRecord>("ownCast");
        if (frames == 0)
        {
            Check(c != null && c != first && c.Motion == 1 && c.Skill == first.Skill,
                $"after motion 0's end the state's record is {(c == null ? "none" : c == first ? "motion 0's still" : $"skill {c.Skill?.Id} motion {c.Motion}")}, not motion 1");
            Check(Get<CastRecord>("ownNext") == null, "the next press was not cleared");
            Check(!Get<bool>("ownEnded"), "the state is at its end (m_b48) without a sequence");
            Check(player.SkillSequenceHeld, "the body does not hold");
            entered = c;
        }
        else if (c != entered)
        {
            Check(false, $"frame {frames}: the state's record changed to {(c == null ? "none" : $"motion {c.Motion}")}: a cast again");
            Done();
            return;
        }
        if (++frames < 120) return;
        Check(player.SkillSequenceHeld, "the body left the hold with nothing cancelling it");
        ChargingRelease();
        GD.Print($"no sequence motion: record motion {entered?.Motion}, held {player.SkillSequenceHeld}, {(fails.Count == 0 ? "ok" : $"{fails.Count} FAIL")}");
        Done();
    }

    /// <summary>
    /// A charging level held without a sequence: m_b111 comes only from AnimActivated (stateskill.cpp:766), which the state
    /// never gets, so the key-up release (:698-714) does not run and the old body sequence is not sought. No level in the data
    /// is such, so the entered level's combo is made charging for one tick and put back.
    /// </summary>
    void ChargingRelease()
    {
        var lv = entered.Level;
        var field = typeof(SkillLevelData).GetField("combo", Private);
        var saved = field.GetValue(lv);
        var c = lv.Combo;
        lv.Combo = new SkillCombo
        {
            InputSkill = c.InputSkill, OutputSkill = c.OutputSkill, ComboSkill = c.ComboSkill, ChargingSkill = true,
            DisableChargingAttackSkipFrame = false, OriginSkill = c.OriginSkill,
        };
        var loop = Get<SkillLoop>("ownLoop");
        bool before = loop.Loop;
        typeof(HudScene).GetMethod("TickOwnSync", Private).Invoke(hud, null);
        bool after = loop.Loop;
        field.SetValue(lv, saved);
        Check(!before && !after, $"a charging level held without a sequence took the key-up release (loop {before} -> {after})");
        Check(player.SkillSequenceHeld, "the charging release let the body out of the hold");
        GD.Print($"no sequence motion: charging release loop {before} -> {after}");
    }

    void Done()
    {
        foreach (var f in fails) GD.Print("no sequence motion: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
