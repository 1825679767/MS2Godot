#if MS2_TESTHOOKS
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>What the live fight step (LiveSession.TouchRuns) reads: the quick slots' state and where the round buttons are.</summary>
public partial class HudScene
{
    internal bool TouchUpScripted => touchUp;
    internal bool TouchKeysHeldScripted => touchKeys.Any;
    internal int FightJobScripted => hudModel.Player.SubJob;
    internal TouchReader TouchReaderScripted => touchReader;

    /// <summary>Quick slot i holds a skill that can be used now (no refusal reason, no cooldown), read the same way with the touch
    /// controls on or off; its skill, aim kind and the key a keyboard uses it with (null: no keyboard key).</summary>
    internal bool FightSlotScripted(int i, out uint skill, out TouchSkill kind, out Key? key)
    {
        (skill, kind, key) = (0, default, null);
        var e = playerInfo.ShownEntry(i);
        if (e.SkillId == 0 || e.ItemId != 0) return false;
        var w = RefreshSlotWorld();
        skill = SkillSlotState.EffectiveSkillIdOf(w, (uint)e.SkillId);
        if (skill == 0 || w.Tables.GetSkillData(skill) is not { } s) return false;
        kind = TouchSkills.Of(s, w.Jobs.SkillLevel(skill), hudModel.Tables.MagicPaths);
        key = GodotKeyOfId(FindTouchKey(KeyTable.FirstQuickSlotAction + i, true));
        return playerInfo.SlotReason(i) == SlotDisableReason.None && w.CooldownRemain(skill, 1) <= 0f;
    }

    internal Key? FightAttackKeyScripted => GodotKeyOfId(FindTouchKey(KeyActionAttack, true));

    /// <summary>A round button's middle and the direction outward from the arc there, in viewport pixels.</summary>
    internal (Vector2 At, Vector2 Out) TouchPlaceScripted(TouchButton b)
    {
        var at = new Vector2(touchLayout.X(b), touchLayout.Y(b));
        var away = at - new Vector2(touchLayout.PivotPxX, touchLayout.PivotPxY);
        return (at, b == touchLayout.Pivot ? new Vector2(touchLayout.Mirrored ? 1f : -1f, -1f).Normalized() : away.Normalized());
    }

    internal int TouchTargetScripted => touchTarget;

    /// <summary>A monster on the screen: the middle of its body and half its width, in viewport pixels; false when it is not listed.</summary>
    internal bool TouchBodyScripted(int id, out Vector2 at, out float half)
    {
        (at, half) = (default, 0f);
        if (FrameCamera() is not { } cam) return false;
        foreach (ref readonly var c in TouchEnemies())
        {
            if (c.Id != id) continue;
            SkillHit.BodyLine(c, out var low, out var high);
            var middle = TouchWorld((low + high) / 2f);
            at = cam.UnprojectPosition(middle);
            half = at.DistanceTo(cam.UnprojectPosition(middle + cam.GlobalBasis.X * Mathf.Max(c.Body.Extents.X, c.Body.Extents.Y)));
            return true;
        }
        return false;
    }

    internal float TouchMmScripted => touchLayout.PxPerMm;
}
#endif
