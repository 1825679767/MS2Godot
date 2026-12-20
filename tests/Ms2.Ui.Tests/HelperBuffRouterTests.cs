using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>OnBuff's owner routing to the own pc's, the own mount's and the own guide's lists (FUN_141bd1200,
/// scenestategame.cpp:7591-7603), and each helper list's own AdditionalCliList::Update (additionalcli_2.cpp:447-453): its keep
/// effects on its own actor, its stun latch, and FUN_140972770's alpha and hide reason 3 on its own body.</summary>
[TestFixture]
public class HelperBuffRouterTests
{
    const int Self = 5, RideeId = 77, GuideId = 88;

    sealed class Service : IBuffMotionEffects
    {
        public readonly List<string> Calls = new();
        int next = 1;
        public int Keep(string effect, int ownerId, int casterId) { Calls.Add($"keep {effect} on {ownerId}"); return next++; }
        public void Insert(string effect, int ownerId, int casterId) => Calls.Add($"insert {effect} on {ownerId}");
        public void Stop(int id) => Calls.Add($"stop {id}");
        public bool OwnerShown(int ownerId) => true;
    }

    sealed class Body : IBuffBody
    {
        public readonly List<string> Calls = new();
        public bool Dead;
        public bool IsPc => false;
        public bool IsLocalPlayer => false;
        public bool IsDead => Dead;
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) => Calls.Add($"shadow {on}");
        public void SetListHidden(bool hidden) { }
        public void SetHideReason3(bool on) => Calls.Add($"hide3 {on}");
        public void SetAlpha(float alpha) => Calls.Add($"alpha {alpha}");
        public void RemoveTracked() => Calls.Add("untrack");
        public float Scale = 1f;
        public void SetScale(float multiplier, float dt) => Scale = multiplier;
    }

    static readonly AdditionalLevelData Keep = new() { Level = 1, KeepEffect = "keep.xml" };
    static readonly AdditionalLevelData Stun = new() { Level = 1, Stun = 1 };
    static readonly AdditionalLevelData Invisible = new() { Level = 1, AlphaBlending = 0f, Hide = 1 };
    static readonly AdditionalLevelData Faded = new() { Level = 1, AlphaBlending = 0.5f };
    static readonly AdditionalLevelData Grow = new() { Level = 1, Scale = 0.5f };
    static AdditionalLevelData Level(uint id, ushort level) => id switch { 1 => Keep, 2 => Stun, 3 => Invisible, 4 => Faded, 5 => Grow, _ => null };

    static BuffPacket Add(int owner, int key, uint id) => new(BuffPacket.Add, owner, key, owner, 0, new BuffState(0, 100000, id, 1, 1, 1), 0);

    /// <summary>The session's wiring: the own list and each helper list play through their own effect host and body.</summary>
    sealed class Session
    {
        public readonly Service OwnFx = new(), RideeFx = new(), GuideFx = new();
        public readonly Body RideeBody = new(), GuideBody = new();
        public readonly AdditionalBuffList Own;
        public readonly HelperBuffRouter Router;
        public int Made;
        public Session()
        {
            Own = new AdditionalBuffList(Level) { Effects = OwnFx };
            Router = new HelperBuffRouter
            {
                NewList = (kind, id) =>
                {
                    Made++;
                    return new AdditionalBuffList(Level)
                    {
                        Effects = kind == HelperBuffRouter.Owner.Ridee ? RideeFx : GuideFx,
                        Body = kind == HelperBuffRouter.Owner.Ridee ? RideeBody : GuideBody,
                    };
                },
            };
        }

        /// <summary>LiveSession's OnBuff branch: Route, then the own list, a helper list or nothing (another actor's).</summary>
        public HelperBuffRouter.Owner Receive(BuffPacket b, int ridee = RideeId, int guide = GuideId)
        {
            var kind = HelperBuffRouter.Route(b.OwnerObjectId, Self, ridee, guide);
            if (kind == HelperBuffRouter.Owner.Own) Own.Apply(b);
            else if (kind != HelperBuffRouter.Owner.Other) Router.Apply(kind, b);
            return kind;
        }

        public void Frame(bool rideeMayEnter = true)
        {
            Own.UpdateEffects();
            Router.Sync(RideeId, GuideId);
            Router.Update(rideeMayEnter, 0.1f);
        }
    }

    [Test]
    public void RouteFindsTheActorByTheOwnerId()
    {
        Assert.That(HelperBuffRouter.Route(Self, Self, RideeId, GuideId), Is.EqualTo(HelperBuffRouter.Owner.Own));
        Assert.That(HelperBuffRouter.Route(RideeId, Self, RideeId, GuideId), Is.EqualTo(HelperBuffRouter.Owner.Ridee));
        Assert.That(HelperBuffRouter.Route(GuideId, Self, RideeId, GuideId), Is.EqualTo(HelperBuffRouter.Owner.Guide));
        Assert.That(HelperBuffRouter.Route(1234, Self, RideeId, GuideId), Is.EqualTo(HelperBuffRouter.Owner.Other));
        // no mount and no guide: their ids are 0, and a packet owned by 0 is nobody's helper
        Assert.That(HelperBuffRouter.Route(0, Self, 0, 0), Is.EqualTo(HelperBuffRouter.Owner.Other));
    }

    [Test]
    public void AMountBuffGoesToTheMountsListAndItsKeepEffectPlaysOnTheMountNotTheOwnPc()
    {
        var s = new Session();
        Assert.That(s.Receive(Add(RideeId, 10, 1)), Is.EqualTo(HelperBuffRouter.Owner.Ridee));
        s.Frame();
        Assert.That(s.Own.Find(10), Is.Null, "the own list never takes a mount's buff");
        Assert.That(s.Router.Ridee?.Find(10), Is.Not.Null);
        Assert.That(s.RideeFx.Calls, Is.EqualTo(new[] { $"keep keep.xml on {RideeId}" }), "UpdateEffects of the mount's list, on the mount");
        Assert.That(s.OwnFx.Calls, Is.Empty);
        Assert.That(s.GuideFx.Calls, Is.Empty);
    }

    [Test]
    public void AGuideBuffGoesToTheGuidesListAndItsKeepEffectPlaysOnTheGuide()
    {
        var s = new Session();
        Assert.That(s.Receive(Add(GuideId, 10, 1)), Is.EqualTo(HelperBuffRouter.Owner.Guide));
        s.Frame();
        Assert.That(s.Own.Find(10), Is.Null);
        Assert.That(s.Router.Guide?.Find(10), Is.Not.Null);
        Assert.That(s.GuideFx.Calls, Is.EqualTo(new[] { $"keep keep.xml on {GuideId}" }));
        Assert.That(s.OwnFx.Calls, Is.Empty);
        Assert.That(s.RideeFx.Calls, Is.Empty);
    }

    [Test]
    public void AnotherActorsBuffMakesNoList()
    {
        var s = new Session();
        Assert.That(s.Receive(Add(1234, 10, 1)), Is.EqualTo(HelperBuffRouter.Owner.Other));
        Assert.That(s.Router.Apply(HelperBuffRouter.Owner.Other, Add(1234, 10, 1)), Is.Null);
        Assert.That(s.Router.Apply(HelperBuffRouter.Owner.Own, Add(Self, 10, 1)), Is.Null, "the own pc's list is not the router's");
        s.Frame();
        Assert.That(s.Made, Is.EqualTo(0));
        Assert.That(s.Router.Ridee, Is.Null);
        Assert.That(s.Router.Guide, Is.Null);
        Assert.That(s.RideeFx.Calls.Concat(s.GuideFx.Calls).Concat(s.OwnFx.Calls), Is.Empty);
    }

    [Test]
    public void NoListNoWork()
    {
        var s = new Session();
        s.Router.Update(true, 0.1f);
        s.Router.Sync(0, 0);
        Assert.That(s.Made, Is.EqualTo(0));
        Assert.That(s.RideeBody.Calls, Is.Empty);
        Assert.That(s.Router.RideeStunned(RideeId), Is.False);
        Assert.That(s.Router.GuideStunned(GuideId), Is.False);
    }

    [Test]
    public void TheMountsStunLatchesOnItsOwnListAndOnlyForThatMount()
    {
        var s = new Session();
        s.Receive(Add(RideeId, 10, 2));
        s.Frame();
        Assert.That(s.Router.RideeStunned(RideeId), Is.True);
        Assert.That(s.Router.RideeStunned(RideeId + 1), Is.False, "another mount's id does not read this list");
        Assert.That(s.Own.IsStunned, Is.False);
    }

    [Test]
    public void ADeadRiderKeepsTheMountsStunFromLatching()
    {
        var s = new Session();
        s.Receive(Add(RideeId, 10, 2));
        s.Frame(rideeMayEnter: false);
        Assert.That(s.Router.RideeStunned(RideeId), Is.False);
    }

    [Test]
    public void AnAlphaZeroBuffHidesTheMountByReasonThreeAndItsShadow()
    {
        var s = new Session();
        s.Receive(Add(RideeId, 10, 3));
        s.Frame();
        Assert.That(s.RideeBody.Calls, Is.EqualTo(new[] { "shadow False", "hide3 True" }));
        Assert.That(s.GuideBody.Calls, Is.Empty);
    }

    [Test]
    public void AFadeBuffSetsTheMountsAlphaEvenWhileTheRiderIsDead()
    {
        // FUN_140972770 skips a dead owner only for the MyPC or a PC (additionalcli_2.cpp:1019-1041); the ridee is neither
        var s = new Session();
        s.RideeBody.Dead = true;
        s.Receive(Add(RideeId, 10, 4));
        s.Frame();
        Assert.That(s.RideeBody.Calls, Is.EqualTo(new[] { "shadow True", "untrack", "hide3 False", "alpha 0.5" }));
    }

    [Test]
    public void AScaleBuffScalesTheGuideBody()
    {
        var s = new Session();
        s.Receive(Add(GuideId, 10, 5));
        s.Frame();
        Assert.That(s.GuideBody.Scale, Is.EqualTo(1.5f), "PCBase::vfunc_52's multiplier from the guide's own list");
        Assert.That(s.RideeBody.Scale, Is.EqualTo(1f));
    }

    [Test]
    public void ANewMountIdDropsTheOldListAndStopsItsKeepEffect()
    {
        var s = new Session();
        s.Receive(Add(RideeId, 10, 1));
        s.Frame();
        s.RideeFx.Calls.Clear();
        s.Router.Sync(RideeId + 1, GuideId);   // the ride swapped (a backstop for a missed drop)
        Assert.That(s.Router.Ridee, Is.Null);
        Assert.That(s.RideeFx.Calls, Is.EqualTo(new[] { "stop 1" }), "ClearAll of the old ridee's list");
        Assert.That(s.Router.RideeStunned(RideeId), Is.False);
    }

    [Test]
    public void AnotherMountsBuffStartsANewList()
    {
        var s = new Session();
        s.Receive(Add(RideeId, 10, 1));
        s.Frame();
        var first = s.Router.Ridee;
        s.RideeFx.Calls.Clear();
        s.Receive(Add(RideeId + 1, 11, 2), ridee: RideeId + 1);
        Assert.That(s.Router.Ridee, Is.Not.SameAs(first));
        Assert.That(s.Router.RideeId, Is.EqualTo(RideeId + 1));
        Assert.That(s.Router.Ridee.Find(10), Is.Null, "the old mount's buff is not carried over");
        Assert.That(s.RideeFx.Calls, Is.EqualTo(new[] { "stop 1" }));
    }

    [Test]
    public void TheDropsClearEachListAndTheFieldDropClearsBoth()
    {
        var s = new Session();
        s.Receive(Add(RideeId, 10, 1));
        s.Receive(Add(GuideId, 10, 1));
        s.Frame();
        s.RideeFx.Calls.Clear(); s.GuideFx.Calls.Clear();
        s.Router.DropRidee();
        Assert.That(s.Router.Ridee, Is.Null);
        Assert.That(s.Router.Guide, Is.Not.Null);
        Assert.That(s.RideeFx.Calls, Is.EqualTo(new[] { "stop 1" }));
        s.Router.DropGuide();
        Assert.That(s.Router.Guide, Is.Null);
        Assert.That(s.GuideFx.Calls, Is.EqualTo(new[] { "stop 1" }));

        s.Receive(Add(RideeId, 12, 1));
        s.Receive(Add(GuideId, 12, 1));
        s.Router.DropAll();
        Assert.That(s.Router.Ridee, Is.Null);
        Assert.That(s.Router.Guide, Is.Null);
    }
}
