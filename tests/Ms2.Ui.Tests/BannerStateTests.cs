using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PC state 0x3b StateBanner (client/ms2/statebannerdata.cpp, 0x140b7edf0-0x140b7f690), its UserSync round-trip
/// through RemotePcStates (StateBannerData::vfunc_1/vfunc_2), whole-list microgame partner-state validation
/// (Couple Dance 0x45 and RPS 0x3c), and FUN_140b73bc0 join checks.
/// </summary>
public class BannerStateTests
{
    sealed class RemoteBody : IRemotePc
    {
        public Vector3 Position { get; set; }
        public float RotationZ { get; set; }
        public bool OnGround => true;
        public bool OnWater => false;
        public bool Rising => false;
        public float JumpApexTime => 0.35f;
        public int FallTimeMs => 0;
        public bool InAirFor(int ms) => false;
        public bool Jumping => false;
        public void StopJump() { }
        public void ClearHits() { }
        public void StartJump(float height, Vector3 dir, float speed) { }
        public void SetVelocity(Vector3 v) { }
        public void Move(Vector3 move, float dt, bool keepDrift, bool noVelocity, uint exclude) { }
        public void LandRefresh() { }
        public void RefreshGround() { }
        public void PlayEffects(string action) { }
        public bool IsAction(int action) => false;
        public bool HasAction(int action) => true;
        public bool PlayAction(int action, float rate, bool restart, bool setNameFirst = false) => true;
        public float Gait(float speed, float run, float walk, out bool isRun) { isRun = false; return 1f; }
        public float WalkSpeed => 120f;
        public float RunSpeed => 350f;
        public float SwimSpeed => 350f;
        public bool WaterRunner => false;
        public float RowRunSpeed => 350f;
        public float RunXSpeed => 520f;
        public float MoveSpeedRate => 1f;
        public float ScaleAnimRate => 1f;
        public float AnimSpeed { get; set; } = 1f;
        public float Gravity => -3460.2074f;
        public float JumpHeight => 100f;
        public float AirSpeedScale => 1f;
        public float TurnSpeed => 1800f;
        public bool BattleStance => false;
        public bool CarriesGuide2 => false;
        public HoldTarget FindHoldTarget(int id, string node) => default;
        public HoldTarget FindGrabTarget(int id, string node) => default;
        public bool PlaySequence(string name, float rate) => true;
        public void SeekCast(float time) { }
        public bool Pushed => false;
        public float CastKeyTime(string key) => -1f;
        public bool LedgeAhead(Vector3 dir, float dist, float height, float up) => false;
    }

    static SyncRecord MakeRecord(byte state, byte sub, string anim = null)
    {
        var s = new StateSync
        {
            State = state,
            SubState = sub,
            SyncNumber = 0x7fffffff,
            Unknown1 = 2,
        };
        if (anim != null)
        {
            s.Flags |= StateSync.Flag.Animation;
            s.AnimationName = anim;
        }
        return SyncRecord.From(s);
    }

    static SyncRecord BannerRecord(BannerState banner) =>
        MakeRecord(BannerState.StateId, (byte)banner.Sub, banner.SyncAnimation);

    [Test]
    public void EnterSubChangesAndExitFollowStateBannerRules()
    {
        var st = new BannerState();
        Assert.That(st.Active, Is.False);
        Assert.That(st.Enter(0), Is.False, "null/zero payload returns false so caller exits to StateIdle");
        Assert.That(st.Enter(-1), Is.False);
        Assert.That(st.Active, Is.False);

        // MicrogameManagerCli sub 0 (RPS) -> banner id 1, sub 0x97
        Assert.That(st.Enter(BannerState.BannerRps, BannerState.SubShow), Is.True);
        Assert.That((st.Active, st.BannerId, st.Sub, st.SyncAnimation, st.ShownBanner),
            Is.EqualTo((true, 1, BannerState.SubShow, "1", 1)));

        // StateBanner::vfunc_2 (@0x140b7eff0): 0x98 hides once, 0x97 shows again
        Assert.That(st.SetSub(BannerState.SubHide), Is.True);
        Assert.That((st.Sub, st.ShownBanner), Is.EqualTo((BannerState.SubHide, 0)));
        Assert.That(st.SetSub(BannerState.SubHide), Is.False, "duplicate sub is a no-op");
        Assert.That(st.SetSub(BannerState.SubShow), Is.True);
        Assert.That((st.Sub, st.ShownBanner), Is.EqualTo((BannerState.SubShow, 1)));

        // StateBanner::vfunc_4 (@0x140b7f080) pushes the banner id whatever the sub: an Enter with 0x98 still shows it,
        // only a following SetSub (vfunc_2's switch) hides it
        Assert.That(st.Enter(BannerState.BannerRps, BannerState.SubHide), Is.True);
        Assert.That((st.Sub, st.ShownBanner), Is.EqualTo((BannerState.SubHide, 1)));
        Assert.That(st.SetSub(BannerState.SubShow), Is.True);
        Assert.That(st.ShownBanner, Is.EqualTo(1));

        // MicrogameManagerCli sub 0xd (Couple Dance) -> banner id 2, sub 0x97
        Assert.That(st.Enter(BannerState.BannerCoupleDance, BannerState.SubShow), Is.True);
        Assert.That((st.BannerId, st.SyncAnimation, st.ShownBanner), Is.EqualTo((2, "2", 2)));

        // StateBanner::vfunc_5 (@0x140b7f150): exit clears state and banner
        st.Exit();
        Assert.That((st.Active, st.BannerId, st.Sub, st.SyncAnimation, st.ShownBanner),
            Is.EqualTo((false, 0, 0, "", 0)));
    }

    [TestCase(BannerState.BannerCoupleDance, MicroGameCoupleDanceState.StateId)]
    [TestCase(BannerState.BannerRps, MicroGameRpsState.StateId)]
    public void BannerStateSyncRoundTripsToRemotePcAndPassesPartnerChecks(int bannerId, int gameStateId)
    {
        // Local partner enters StateBanner (0x3b) and sends StateSync with m_str70 = banner id.
        var localBanner = new BannerState();
        Assert.That(localBanner.Enter(bannerId, BannerState.SubShow), Is.True);

        var remote = new RemotePcStates(new RemoteBody());
        var bannerEvents = new List<int>();
        remote.BannerChanged = bannerEvents.Add;
        remote.Spawn();
        remote.Update(0.5f);

        // Partner receives 0x3b StateSync before accepting the request.
        remote.Push(BannerRecord(localBanner));
        remote.Update(0.1f);
        Assert.That(remote.Cur, Is.EqualTo(BannerState.StateId));
        Assert.That(remote.BannerId, Is.EqualTo(bannerId));
        Assert.That(bannerEvents, Is.EqualTo(new[] { bannerId }));

        // Challenger enters Couple Dance (0x45) or RPS (0x3c) while partner is still in StateBanner (0x3b).
        if (gameStateId == MicroGameCoupleDanceState.StateId)
        {
            var dance = new MicroGameCoupleDanceState();
            dance.Enter(partner: 1001, sub: MicroGameCoupleDanceState.SubWaiting);
            Assert.That(dance.PartnerValid(remote.Cur), Is.True, "partner in 0x3b must pass FUN_140b89ed0");

            // Partner transitions directly 0x3b -> 0x45 (accepting request); banner drops and partner stays valid.
            remote.Push(MakeRecord(MicroGameCoupleDanceState.StateId, MicroGameCoupleDanceState.SubWaiting));
            remote.Update(0.1f);
            Assert.That(remote.Cur, Is.EqualTo(MicroGameCoupleDanceState.StateId));
            Assert.That(bannerEvents, Is.EqualTo(new[] { bannerId, 0 }));
            Assert.That(dance.PartnerValid(remote.Cur), Is.True, "partner in 0x45 must pass FUN_140b89ed0");

            // Partner leaving to Idle (1) fails partner check.
            remote.Push(MakeRecord((byte)RemotePcStates.StateIdle, 1));
            remote.Update(0.1f);
            Assert.That(dance.PartnerValid(remote.Cur), Is.False, "partner in Idle must fail FUN_140b89ed0");
        }
        else
        {
            var rps = new MicroGameRpsState();
            rps.Enter(partner: 1001, sub: MicroGameRpsState.SubWaiting);
            Assert.That(rps.CheckPartner(remote.Cur, hasTicket: true), Is.EqualTo(MicroGameRpsState.PartnerCheck.Stay),
                "partner in 0x3b must pass FUN_140b88290");

            // Partner transitions directly 0x3b -> 0x3c (accepting request); banner drops and partner stays valid.
            remote.Push(MakeRecord(MicroGameRpsState.StateId, MicroGameRpsState.SubWaiting));
            remote.Update(0.1f);
            Assert.That(remote.Cur, Is.EqualTo(MicroGameRpsState.StateId));
            Assert.That(bannerEvents, Is.EqualTo(new[] { bannerId, 0 }));
            Assert.That(rps.CheckPartner(remote.Cur, hasTicket: true), Is.EqualTo(MicroGameRpsState.PartnerCheck.Stay),
                "partner in 0x3c must pass FUN_140b88290");

            // Partner leaving to Idle (1) fails partner check.
            remote.Push(MakeRecord((byte)RemotePcStates.StateIdle, 1));
            remote.Update(0.1f);
            Assert.That(rps.CheckPartner(remote.Cur, hasTicket: true), Is.EqualTo(MicroGameRpsState.PartnerCheck.Leave),
                "partner in Idle must fail FUN_140b88290");
        }
    }

    [Test]
    public void CanJoinMicroGameMatchesClientStateAndModeGates()
    {
        // FUN_140b73bc0 (mentoringmanager.cpp:538-556): only Idle(1), Walk(2), Land(4) outside cube/mount/beautyshop.
        Assert.That(BannerState.CanJoinMicroGame(1, false, false, false), Is.True);
        Assert.That(BannerState.CanJoinMicroGame(2, false, false, false), Is.True);
        Assert.That(BannerState.CanJoinMicroGame(4, false, false, false), Is.True);
        Assert.That(BannerState.CanJoinMicroGame(5, false, false, false), Is.False, "Fall refused");
        Assert.That(BannerState.CanJoinMicroGame(6, false, false, false), Is.False, "Jump refused");
        Assert.That(BannerState.CanJoinMicroGame(BannerState.StateId, false, false, false), Is.False, "already in StateBanner");
        Assert.That(BannerState.CanJoinMicroGame(MicroGameRpsState.StateId, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(MicroGameCoupleDanceState.StateId, false, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(1, inCubeMode: true, false, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(1, false, onWater: true, false), Is.False);
        Assert.That(BannerState.CanJoinMicroGame(1, false, false, inBeautyShop: true), Is.False);
    }

    [Test]
    public void PerFrameBannerChecksAllocateZeroBytes()
    {
        var st = new BannerState();
        st.Enter(BannerState.BannerCoupleDance, BannerState.SubShow);
        BannerState.CanJoinMicroGame(1, false, false, false);
        BannerState.FormatBannerId(BannerState.BannerRps);

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 200; i++)
            {
                _ = BannerState.CanJoinMicroGame(1, false, false, false);
                _ = BannerState.FormatBannerId(BannerState.BannerCoupleDance);
                _ = BannerState.FormatBannerId(BannerState.BannerRps);
            }
        });
        Assert.That(bytes, Is.Zero, "per-frame banner sync checks must not allocate");
    }
}
