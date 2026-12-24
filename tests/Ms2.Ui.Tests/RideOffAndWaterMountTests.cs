using System;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Mount ride-off follow-up dispatch (MyPC::vfunc_121 cases 1, 6, 0x19, mypc.cpp:3374-3445),
/// water mount checks (MyPC::FUN_1415271e0, mypc.cpp:4946-4959), and CanUseItem checks in UseRideeItem
/// (unit_140d1ae30_itemfunctiondispatch.cpp:430-490, mypc.cpp:4643, :4676).
/// </summary>
public sealed class RideOffAndWaterMountTests
{
    [Test]
    public void RideOffFollowUpDispatchesSkillGlideAndTakeLrAndSkipsZeroTargets()
    {
        RideOffUseSkill gotSkill = null;
        RideOffUseGlideItem gotGlide = null;
        RideOffTakeLR gotLr = null;

        // Case 1: RideOffUseSkill (mypc.cpp:3374-3390)
        var skill = new RideOffUseSkill(0, 10200001, true, 0x1e);
        Assert.That(RideOff.DispatchFollowUp(skill, s => gotSkill = s, g => gotGlide = g, lr => gotLr = lr), Is.True);
        Assert.That(gotSkill, Is.SameAs(skill));
        Assert.That(gotGlide, Is.Null);
        Assert.That(gotLr, Is.Null);

        // Zero skill id is ignored (:3377)
        gotSkill = null;
        Assert.That(RideOff.DispatchFollowUp(new RideOffUseSkill(0, 0, false, 0), s => gotSkill = s, null, null), Is.False);
        Assert.That(gotSkill, Is.Null);

        // Case 0x19: RideOffUseGlideItem (mypc.cpp:3391-3401)
        var glide = new RideOffUseGlideItem(0, 99887766L, true, 0x20);
        Assert.That(RideOff.DispatchFollowUp(glide, s => gotSkill = s, g => gotGlide = g, lr => gotLr = lr), Is.True);
        Assert.That(gotGlide, Is.SameAs(glide));

        gotGlide = null;
        Assert.That(RideOff.DispatchFollowUp(new RideOffUseGlideItem(0, 0, false, 0), null, g => gotGlide = g, null), Is.False);
        Assert.That(gotGlide, Is.Null);

        // Case 6: RideOffTakeLR (mypc.cpp:3439-3445)
        var lr = new RideOffTakeLR(0, 1, RideOff.LadderType);
        Assert.That(RideOff.DispatchFollowUp(lr, s => gotSkill = s, g => gotGlide = g, x => gotLr = x), Is.True);
        Assert.That(gotLr, Is.SameAs(lr));

        gotLr = null;
        Assert.That(RideOff.DispatchFollowUp(new RideOffTakeLR(0, 1, 0), null, null, x => gotLr = x), Is.False);
        Assert.That(gotLr, Is.Null);

        // Case 0x12 (18): RideOffActionAutoClimb (mypc.cpp:3522-3528)
        int autoClimbs = 0;
        Assert.That(RideOff.DispatchFollowUp(new RideOffAction(RideOff.AutoClimbActionType, 1), null, null, null, () => autoClimbs++), Is.True);
        Assert.That(autoClimbs, Is.EqualTo(1));
        Assert.That(RideOff.DispatchFollowUp(new RideOffAction(RideOff.AutoClimbActionType, 1), null, null, null), Is.False);
    }

    [Test]
    public void WaterMountCheckMatchesClientRules()
    {
        // Off water: always allowed (mypc.cpp:4950)
        Assert.That(RideItemUse.SkillUsable(onWater: false, enableSwim: false, rideType: RideOff.TypeDefault, hasWaterEventBuff: false), Is.True);
        // On water with default non-swim mount and no buff: refused
        Assert.That(RideItemUse.SkillUsable(onWater: true, enableSwim: false, rideType: RideOff.TypeDefault, hasWaterEventBuff: false), Is.False);
        // On water with enableSwim (CRideeData +0x88, :4952): allowed
        Assert.That(RideItemUse.SkillUsable(onWater: true, enableSwim: true, rideType: RideOff.TypeDefault, hasWaterEventBuff: false), Is.True);
        // On water with Battle (1) or Object (2) mount (CRideeData +0x38, :4954): allowed
        Assert.That(RideItemUse.SkillUsable(onWater: true, enableSwim: false, rideType: RideOff.TypeBattle, hasWaterEventBuff: false), Is.True);
        Assert.That(RideItemUse.SkillUsable(onWater: true, enableSwim: false, rideType: RideOff.TypeObject, hasWaterEventBuff: false), Is.True);
        // On water with event buff type 3 (:4956): allowed
        Assert.That(RideItemUse.SkillUsable(onWater: true, enableSwim: false, rideType: RideOff.TypeDefault, hasWaterEventBuff: true), Is.True);
        // the global client's Mushking Royale fields do not count that buff, only the mount itself
        Assert.That(RideItemUse.SkillUsable(true, false, RideOff.TypeDefault, hasWaterEventBuff: true, survivalField: true), Is.False);
        Assert.That(RideItemUse.SkillUsable(true, true, RideOff.TypeDefault, hasWaterEventBuff: false, survivalField: true), Is.True);
        Assert.That(RideItemUse.SkillUsable(false, false, RideOff.TypeDefault, hasWaterEventBuff: false, survivalField: true), Is.True);
    }

    [Test]
    public void CanUseItemChecksCooldownLevelJobGenderAndOrder()
    {
        static RideItemUse.CanUseFacts Passing() => new()
        {
            ItemUsable = true, LevelAllowed = true, JobAllowed = true, GenderAllowed = true,
        };

        var f = Passing();
        Assert.That(RideItemUse.CanUseItem(f, out int id, out string key, out bool box), Is.True);
        Assert.That((id, key, box), Is.EqualTo((0, (string)null, false)));

        // Cooldown checked first (0x55); every refusal but the level's is an OK box (FUN_140d73bc0)
        f.Cooling = true;
        Assert.That(RideItemUse.CanUseItem(f, out id, out key, out box), Is.False);
        Assert.That((id, key, box), Is.EqualTo((RideItemUse.CooldownNotice, (string)null, true)));

        // Unusable non-expired -> 0xea; expired -> 0xe1
        f = Passing(); f.ItemUsable = false;
        Assert.That(RideItemUse.CanUseItem(f, out id, out _, out _), Is.False);
        Assert.That(id, Is.EqualTo(RideItemUse.UnusableNotice));
        f.Expired = true;
        Assert.That(RideItemUse.CanUseItem(f, out id, out _, out _), Is.False);
        Assert.That(id, Is.EqualTo(RideItemUse.ExpiredNotice));

        // Level (notice), Job, Gender (0x2d), Owner bind (0xfe): boxes
        f = Passing(); f.LevelAllowed = false;
        Assert.That(RideItemUse.CanUseItem(f, out id, out key, out box), Is.False);
        Assert.That((id, key, box), Is.EqualTo((0, RideItemUse.LevelKey, false)));

        f = Passing(); f.JobAllowed = false;
        Assert.That(RideItemUse.CanUseItem(f, out id, out key, out box), Is.False);
        Assert.That((id, key, box), Is.EqualTo((0, RideItemUse.JobKey, true)));

        f = Passing(); f.GenderAllowed = false;
        Assert.That(RideItemUse.CanUseItem(f, out id, out key, out box), Is.False);
        Assert.That((id, key, box), Is.EqualTo((RideItemUse.GenderNotice, (string)null, true)));

        f = Passing(); f.BindRefused = true;
        Assert.That(RideItemUse.CanUseItem(f, out id, out key, out box), Is.False);
        Assert.That((id, key, box), Is.EqualTo((RideItemUse.BindNotice, (string)null, true)));
    }

    [Test]
    public void RideChecksAllocateZeroBytesPerCall()
    {
        var skill = new RideOffUseSkill(0, 10200001, true, 0);
        var autoClimb = new RideOffAction(RideOff.AutoClimbActionType, 1);
        int hits = 0;
        Action<RideOffUseSkill> onSkill = _ => hits++;
        Action onClimb = () => hits++;
        var f = new RideItemUse.CanUseFacts { ItemUsable = true, LevelAllowed = true, JobAllowed = true, GenderAllowed = true };

        // Warm-up JIT, then take the least of up to 5 windows (handles Release OSR 24 B compile alloc)
        RideOff.DispatchFollowUp(skill, onSkill, null, null, onClimb);
        RideOff.DispatchFollowUp(autoClimb, onSkill, null, null, onClimb);
        RideItemUse.SkillUsable(true, true, 0, false);
        RideItemUse.CanUseItem(f, out _, out _, out _);

        long allocated = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                RideOff.DispatchFollowUp(skill, onSkill, null, null, onClimb);
                RideOff.DispatchFollowUp(autoClimb, onSkill, null, null, onClimb);
                RideItemUse.SkillUsable(true, false, RideOff.TypeBattle, false);
                RideItemUse.CanUseItem(f, out _, out _, out _);
            }
        });
        Assert.That(hits, Is.GreaterThanOrEqualTo(2002));
        Assert.That(allocated, Is.EqualTo(0L), "mount ride-off & water checks must allocate 0 bytes");
    }
}
