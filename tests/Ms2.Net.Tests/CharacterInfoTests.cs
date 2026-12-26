using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class CharacterInfoTests {
    static ByteReader R(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    [Test] public void AttributePointModesAreTheStatPointManagersLoads() {
        var stats = AttributePointMessage.Read(R(w => { w.WriteByte(1); w.WriteInt(20); w.WriteInt(2); w.WriteByte(0); w.WriteInt(3); w.WriteByte(4); w.WriteInt(5); }));
        var extra = AttributePointMessage.Read(R(w => { w.WriteByte(0); w.WriteInt(25); w.WriteInt(1); w.WriteInt(2); w.WriteInt(7); }));
        Assert.That(AttributePointMessage.Read(R(w => w.WriteByte(2))), Is.Null);
        var b = new StatPointBook(); int changed = 0; b.Changed += () => changed++;
        b.Apply(stats);
        Assert.That((b.Total, b.Used, b.Remaining), Is.EqualTo((20, 8, 12)));
        Assert.That(b.GetStatPoints(4), Is.EqualTo(5)); Assert.That(b.GetStatPoints(1), Is.Zero);
        b.Apply(extra);                                                     // LoadExtra keeps the used points
        Assert.That((b.Total, b.Used, b.Remaining), Is.EqualTo((25, 8, 17)));
        Assert.That(b.GetExtra(2), Is.EqualTo(7u)); Assert.That(b.GetStatPoints(4), Is.EqualTo(5));
        Assert.That(changed, Is.EqualTo(2));
        Assert.That(StatPointBook.CostIds, Is.EqualTo(new[] { 0, 1, 2, 3, 4, 0x11 }));
    }

    static byte[] Bytes(Ms2.Net.Wire.IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    /// <summary>The global RequestAdd (@0x1406babf0 in its exe) writes the mode and the stat only, and one packet is one point.</summary>
    [Test] public void AGlobalStatPointRequestNamesTheStatOnly() {
        static byte[] As(Ms2.Net.Wire.IOutPacket p, ProtocolProfile profile) {
            var w = new ByteWriter();
            if (p is Ms2.Net.Wire.IProfileOutPacket q) q.Write(w, profile); else p.Write(w);
            return w.Buffer.AsSpan(0, w.Length).ToArray();
        }
        var three = new AttributePointAddRequest(0x11, 3);
        Assert.That(three.For(ProtocolProfile.Gms2).Select(p => As(p, ProtocolProfile.Gms2)),
            Is.EqualTo(new[] { new byte[] { 2, 0x11 }, new byte[] { 2, 0x11 }, new byte[] { 2, 0x11 } }), "three held points");
        Assert.That(new AttributePointAddRequest(0, 1).For(ProtocolProfile.Gms2).Select(p => As(p, ProtocolProfile.Gms2)),
            Is.EqualTo(new[] { new byte[] { 2, 0 } }), "a tap");
        Assert.That(three.For(ProtocolProfile.Kms2525).Select(p => As(p, ProtocolProfile.Kms2525)),
            Is.EqualTo(new[] { new byte[] { 2, 0x11, 3, 0, 0, 0 } }), "the Korean packet carries the points");
    }

    [Test] public void StatPointRequestsAreTheStatPointManagersSends() {
        // RequestAdd / RequestReset (statpointmanager.cpp:124-151): SendOp AttributePoint, mode 2 u8 stat i32 amount, mode 3 alone
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.AttributePoint), Is.EqualTo((ushort)0x9A));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.AttributePoint), Is.EqualTo((ushort)0x99));
        var b = new StatPointBook();
        Assert.That(b.RequestAdd(0, 1, 100, out bool over), Is.Null, "no points remaining: nothing");
        Assert.That(over, Is.False);
        Assert.That(b.RequestReset(), Is.Null, "no points used: nothing");
        b.Apply(new AttributePointMessage.Stats(15, new (byte, int)[] { (0, 5), (0x11, 7) }));
        var add = b.RequestAdd(0x11, 2, 50, out over);
        Assert.That(over, Is.False);
        Assert.That(add.Op, Is.EqualTo(Outbound.AttributePoint));
        Assert.That(Bytes(add), Is.EqualTo(new byte[] { 2, 0x11, 2, 0, 0, 0 }));
        Assert.That(b.RequestAdd(0, 1, 6, out over), Is.Not.Null, "5 + 1 is not above the cap 6");
        Assert.That(b.RequestAdd(0, 2, 6, out over), Is.Null, "5 + 2 is above the cap 6");
        Assert.That(over, Is.True);
        Assert.That(b.RequestAdd(1, 1, 0, out over), Is.Null, "a stat without a cap");
        Assert.That(over, Is.True);
        Assert.That(Bytes(b.RequestReset()), Is.EqualTo(new byte[] { 3 }));
        Assert.That(StatPointBook.CostIds.Select(id => StatPointBook.PointValue(id, 2)), Is.EqualTo(new ulong[] { 2, 2, 2, 2, 20, 6 }));
        Assert.That(StatPointBook.PointValue(5, 2), Is.Zero);
    }

    [Test] public void OwnStatRaisesOtherStatsOnlyForStatsOtherThanHealthSpiritStamina() {
        // CSceneStateGame::OnStat (scenestategame.cpp:9446-9491): bOther, the listeners' vfunc_oa0_2, only when a stat other
        // than 4, 7 and 10 changed one of its three values
        var me = new MyCharacter(); int other = 0; me.OtherStatsChanged += () => other++;
        me.Apply(new PlayerStat(1, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 100, 90, 80 }, [PlayerStat.Spirit] = new long[] { 1, 1, 1 }, [PlayerStat.Stamina] = new long[] { 2, 2, 2 } }));
        Assert.That(other, Is.Zero);
        me.Apply(new PlayerStat(1, new Dictionary<byte, long[]> { [0] = new long[] { 10, 0, 10 } }));
        Assert.That(other, Is.EqualTo(1));
        me.Apply(new PlayerStat(1, new Dictionary<byte, long[]> { [0] = new long[] { 10, 0, 10 } }));
        Assert.That(other, Is.EqualTo(1), "the same values: no change");
    }

    [Test] public void UserEnvTitleModesAndHomeCommend() {
        Assert.That(UserEnvMessage.Read(R(w => { w.WriteByte(0); w.WriteInt(10000001); })), Is.EqualTo(new UserEnvMessage.TitleAdded(10000001)));
        Assert.That(UserEnvMessage.Read(R(w => { w.WriteByte(1); w.WriteInt(9); w.WriteInt(10000002); })), Is.EqualTo(new UserEnvMessage.TitleChanged(9, 10000002)));
        var list = (UserEnvMessage.Titles) UserEnvMessage.Read(R(w => { w.WriteByte(2); w.WriteInt(2); w.WriteInt(5); w.WriteInt(6); }));
        Assert.That(list.Ids, Is.EqualTo(new uint[] { 5, 6 }));
        Assert.That(UserEnvMessage.Read(R(w => { w.WriteByte(4); w.WriteInt(0); })), Is.EqualTo(new UserEnvMessage.Templates(new List<int>())).Using<UserEnvMessage.Templates>((a, b) => a.Ids.SequenceEqual(b.Ids)));
        Assert.That(HomeCommend.Read(R(w => { w.WriteByte(1); w.WriteInt(9); w.WriteLong(1700000000); w.WriteInt(4); w.WriteInt(250); })),
            Is.EqualTo(new HomeCommend(9, 1700000000, 4, 250)));
        Assert.That(HomeCommend.Read(R(w => { w.WriteByte(0); w.WriteLong(1); w.WriteLong(2); })), Is.Null);
    }

    [Test] public void SeenDyingIsSetByTheDyingAndClearedByTheTombsBreakAndANewPc() {
        // PC m_nFF4: set by PC::vfunc_137 (pc.cpp:4595-4597), cleared by FUN_14165d550 (pc.cpp:3506) and a new MyPC (pc.cpp:640)
        FieldAddUser Add(long hp) { var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } }; u.Stats[0].Health = 500; u.Stats[2].Health = hp; return u; }
        var me = new MyCharacter();
        me.Apply(Add(0));
        Assert.That((me.Dead, me.SeenDying), Is.EqualTo((true, false)), "added dead: the dying did not run");
        me.Die(9);
        Assert.That((me.State, me.SeenDying), Is.EqualTo((0xc, true)), "a DeadUser on a player added dead runs the dying (state 0)");
        me.TombBroken();
        Assert.That(me.SeenDying, Is.False, "the tomb's break");
        me.Die(9);
        Assert.That(me.SeenDying, Is.False, "already in the death state: vfunc_137 does nothing");

        me.Apply(Add(480));
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 500, 400, 0 } }));
        me.Die(8);
        Assert.That(me.SeenDying, Is.False, "another object");
        me.Die(9);
        Assert.That(me.SeenDying, Is.True);
        me.Apply(Add(0));
        Assert.That(me.SeenDying, Is.False, "a new field's FieldAddUser makes a new MyPC");

        me.Apply(Add(480));
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 500, 400, 0 } }));
        me.ApplyUserState(9, 12);
        Assert.That((me.State, me.SeenDying), Is.EqualTo((0xc, false)), "user state 12 enters the death state before vfunc_137");
    }

    [Test] public void TheOwnDyingRaisesThePvpSlowMotionHookOncePerDying() {
        // PC::vfunc_137 (pc.cpp:4595-4606): the dying (not in the death state, no health) starts the PvP slow motion for the
        // own pc as for any pc; user state 12 enters the death state first (scenestategame.cpp:5765-5768), so no dying runs
        FieldAddUser Add(long hp) { var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } }; u.Stats[0].Health = 500; u.Stats[2].Health = hp; return u; }
        var me = new MyCharacter();
        int dying = 0; me.Dying = () => dying++;
        me.Apply(Add(480));
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 500, 400, 0 } }));
        me.Die(8);
        Assert.That(dying, Is.Zero, "another object");
        me.Die(9);
        Assert.That(dying, Is.EqualTo(1), "the dying");
        me.Die(9);
        Assert.That(dying, Is.EqualTo(1), "already in the death state: vfunc_137 does nothing");

        me.Apply(Add(480));
        me.Die(9);
        Assert.That(dying, Is.EqualTo(1), "health left: no dying");
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 500, 400, 0 } }));
        me.ApplyUserState(9, 12);
        Assert.That(dying, Is.EqualTo(1), "user state 12: the death state is entered before vfunc_137");
    }

    [Test] public void TheDeadStateIsTheOwnPlayersPackets() {
        Assert.That(DeadUser.Read(R(w => { w.WriteInt(9); w.WriteByte(1); w.WriteByte(7); })), Is.EqualTo(new DeadUser(9, true)), "trailing bytes ignored");
        Assert.That(Revival.Read(R(w => { w.WriteInt(9); w.WriteByte(2); })), Is.EqualTo(new Revival(9, 2)));

        var me = new MyCharacter();
        Assert.That((me.Dead, me.Die(9)), Is.EqualTo((false, false)), "before the own FieldAddUser: no local player");
        var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[1].Health = 400; u.Stats[2].Health = 480;
        me.Apply(u);
        Assert.That((me.Dead, me.Stats2[PlayerStat.Health], me.Stats0[PlayerStat.Health]), Is.EqualTo((false, 480L, 500L)), "FieldAddUser's health kinds");
        Assert.That(me.Die(9), Is.False, "health left: PC::vfunc_137 does nothing");
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 500, 400, 0 } }));
        int changed = 0; me.Changed += () => changed++;
        Assert.That((me.Die(8), me.Dead), Is.EqualTo((false, false)), "another object");
        Assert.That((me.Die(9), me.Dead, changed), Is.EqualTo((true, true, 1)), "no current health: dead");
        Assert.That((me.Die(9), changed), Is.EqualTo((false, 1)), "already in the death state");
        Assert.That((me.Revive(8), me.Dead), Is.EqualTo((false, true)), "another object's revival");
        Assert.That((me.Revive(9), me.Dead, changed), Is.EqualTo((true, false, 2)));
        Assert.That(me.Revive(9), Is.False, "not dead: nothing changes");
        Assert.That((me.State, me.Die(9)), Is.EqualTo((0x18, true)), "in the revival state: dies again");
        Assert.That(me.State, Is.EqualTo(0xc));

        u.Stats[2].Health = 0;
        me.Apply(u);
        Assert.That((me.Dead, me.State), Is.EqualTo((true, 0)), "a FieldAddUser with no current health: dead (scenestategame.cpp:11185)");
        Assert.That((me.Die(9), me.State), Is.EqualTo((false, 0xc)), "already dead: MyPC::vfunc_137 enters the death state");
        u.Stats[2].Health = 10;
        me.Apply(u);
        Assert.That(me.Dead, Is.False);
    }

    [Test] public void TheOwnHeadGuildNameFollowsTheFieldAddUserThenTheGuildPackets() {
        // PC::vfunc_129 (pc.cpp:1511): the own FieldAddUser's guild name (scenestategame.cpp:11148), then CGuildManager's
        // 0x4d / 0x4e by name (guildmanager.cpp:3108 / :3121, WorldService::FUN_141bd1420 finds the own PC too) and the
        // rename (:2211); PC::vfunc_125's info (m_3f8, pc.cpp:4147) reads it
        var me = new MyCharacter();
        Assert.That(me.ApplyHeadGuildName("a", "G"), Is.False, "before the own FieldAddUser: no local player");
        me.Apply(new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a", GuildName = "G" } });
        Assert.That((me.GuildName, me.ToPcInfo(0).GuildName), Is.EqualTo(("G", "G")), "the own FieldAddUser's");
        int changed = 0; me.Changed += () => changed++;
        Assert.That((me.ApplyHeadGuildName("b", "X"), me.GuildName, changed), Is.EqualTo((false, "G", 0)), "another player's name");
        Assert.That((me.ApplyHeadGuildName("A", "X"), me.GuildName), Is.EqualTo((false, "G")), "the name match is exact");
        Assert.That((me.ApplyHeadGuildName("a", "H"), me.GuildName, me.ToPcInfo(0).GuildName, changed), Is.EqualTo((true, "H", "H", 1)),
            "0x4d (a join, a rename) on the own name");
        Assert.That((me.ApplyHeadGuildName("a", "H"), changed), Is.EqualTo((true, 1)), "the same name again: no change");
        Assert.That((me.ApplyHeadGuildName("a", ""), me.GuildName, me.ToPcInfo(0).GuildName, changed), Is.EqualTo((true, "", "", 2)),
            "0x4e (a leave, a break) on the own name");
        me.Apply(new FieldAddUser { ObjectId = 10, User = new UserBlock { Name = "a", GuildName = "J" } });
        Assert.That(me.GuildName, Is.EqualTo("J"), "the next own FieldAddUser's again");
    }

    [Test] public void UserStateEntersTheStateBeforeTheDie() {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 0;
        me.Apply(u);
        me.Revive(9);
        Assert.That((me.Dead, me.State), Is.EqualTo((false, 0x18)));
        int changed = 0; me.Changed += () => changed++;
        Assert.That((me.ApplyUserState(9, 12), me.Dead, me.State, changed), Is.EqualTo((false, false, 0xc, 0)),
            "vfunc_59(12) enters the death state first, so vfunc_137 does not set the dead flag");
        Assert.That((me.Die(9), me.Dead), Is.EqualTo((false, false)), "a DeadUser after it: already in the death state");
        Assert.That((me.ApplyUserState(9, 1), me.State), Is.EqualTo((false, 0xc)), "no health: vfunc_124 stops the idle state");
        Assert.That((me.ApplyUserState(9, 0x3f), me.State), Is.EqualTo((false, 0x3f)), "the observer state always passes");
        Assert.That((me.Die(9), me.Dead, me.State, changed), Is.EqualTo((true, true, 0xc, 1)), "out of the death state: a DeadUser dies");
        Assert.That((me.ApplyUserState(9, 0x18), me.State), Is.EqualTo((false, 0x18)), "the revival state passes while dead");
        Assert.That((me.ApplyUserState(9, 1), me.State), Is.EqualTo((false, 0x18)), "dead: the idle state is stopped");
        Assert.That((me.ApplyUserState(9, 0x23), me.State), Is.EqualTo((false, 0x18)), "0x23 is not registered");
        me.Revive(9);
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [PlayerStat.Health] = new long[] { 500, 400, 300 } }));
        Assert.That((me.ApplyUserState(9, 1), me.State), Is.EqualTo((false, 1)), "alive with health: the idle state passes");
        Assert.That((me.ApplyUserState(8, 12), me.State), Is.EqualTo((false, 1)), "another object");
    }

    [Test] public void TheServersFallIsLeftOnceTheBodyStands() {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 500;
        me.Apply(u);
        Assert.That((me.ApplyUserState(9, 5), me.State), Is.EqualTo((false, 5)), "the field entry's fall");
        Assert.That((me.LeaveFallOnGround(false), me.State), Is.EqualTo((false, 5)), "in the air: still falling");
        Assert.That((me.LeaveFallOnGround(true), me.State), Is.EqualTo((true, 0)), "on the ground: land, then the body's own state");
        me.ApplyUserState(9, 0x18);
        Assert.That((me.LeaveFallOnGround(true), me.State), Is.EqualTo((false, 0x18)), "only the fall is left on the ground");
    }

    [Test] public void AServerStateIsLeftWhenTheBodyEntersAnotherState() {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 9, User = new UserBlock { Name = "a" } };
        u.Stats[0].Health = 500; u.Stats[2].Health = 500;
        me.Apply(u);
        me.ApplyUserState(9, 0x1f);
        Assert.That((me.LeaveForBodyState(0x1f), me.State), Is.EqualTo((false, 0x1f)), "the body enters the fall damage itself");
        Assert.That((me.LeaveForBodyState(1), me.State), Is.EqualTo((true, 0)), "its sequence ended: StateIdle replaces it");
        Assert.That((me.LeaveForBodyState(2), me.State), Is.EqualTo((false, 0)), "the body's own state: nothing to leave");
        me.ApplyUserState(9, 0xb);
        Assert.That((me.LeaveForBodyState(2), me.State), Is.EqualTo((true, 0)), "a walk the input starts leaves the emotion");
        me.ApplyUserState(9, 1);
        Assert.That((me.LeaveForBodyState(6), me.State), Is.EqualTo((false, 1)), "the server's idle is the body's own state");
    }

    /// <summary>The own gear score is the own proxy's m_c8 (PC::vfunc_125 into PCInfo m_3c8): the proxy of the own object id
    /// (FindProxyObject(GetObjectId()), pc.cpp:4138), set by AddPlayer, changed by update flag 0x20 (scenestategame.cpp:11373-11389),
    /// unchanged by an update without the flag or for another proxy, 0 once the proxy is removed.</summary>
    [Test] public void TheOwnGearScoreFollowsTheOwnProxy() {
        var me = new MyCharacter();
        Assert.That(me.GearScore, Is.Zero, "before the own FieldAddUser");
        me.Apply(new FieldAddUser { ObjectId = 9, User = new UserBlock { CharacterId = 2, GearScore = 999 } });
        Assert.That(me.GearScore, Is.Zero, "the user block's own gear score is not the proxy's");
        me.Apply(new ProxyGameObj { Command = 3, ObjectId = 9, CharacterId = 2, GearScore = 353 });
        me.Apply(new ProxyGameObj { Command = 3, ObjectId = 71, CharacterId = 3, GearScore = 1 });
        Assert.That((me.GearScore, me.ToPcInfo(0).GearScore), Is.EqualTo((353u, 353u)));
        me.Apply(new ProxyGameObj { Command = 5, ObjectId = 9, UpdateFlags = 0x20, UpdateGearScore = 420 });
        Assert.That(me.GearScore, Is.EqualTo(420u));
        me.Apply(new ProxyGameObj { Command = 5, ObjectId = 71, UpdateFlags = 0x20, UpdateGearScore = 5000 });
        me.Apply(new ProxyGameObj { Command = 5, ObjectId = 9, UpdateFlags = 4, UpdateGearScore = 7 });
        Assert.That(me.GearScore, Is.EqualTo(420u), "another proxy, or an update without flag 0x20");
        me.Apply(new ProxyGameObj { Command = 5, ObjectId = 99, UpdateFlags = 0x20, UpdateGearScore = 8 });
        me.Apply(new ProxyGameObj { Command = 4, ObjectId = 9 });
        Assert.That(me.GearScore, Is.Zero);
    }

    /// <summary>After a field change the own proxy is the one of the new object id: the earlier field's own proxy (never removed for
    /// the player who left) is not read, for the gear score or the trophy count.</summary>
    [Test] public void TheOwnProxyIsTheOneOfTheOwnObjectIdAfterAFieldChange() {
        var me = new MyCharacter();
        var user = new UserBlock { CharacterId = 2 };
        me.Apply(new FieldAddUser { ObjectId = 9, User = user });
        me.Apply(new ProxyGameObj { Command = 3, ObjectId = 9, CharacterId = 2, GearScore = 100, AchievementCombat = 1 });
        me.Apply(new FieldAddUser { ObjectId = 30, User = user });                 // the next field: a new object id
        Assert.That((me.GearScore, me.ToPcInfo(0).Trophy), Is.EqualTo((0u, 0)), "the new field's own proxy has not come yet");
        me.Apply(new ProxyGameObj { Command = 3, ObjectId = 30, CharacterId = 2, GearScore = 250, AchievementCombat = 5 });
        Assert.That((me.GearScore, me.ToPcInfo(0).Trophy), Is.EqualTo((250u, 5)));
    }

    [Test] public void TheRecordIsTheOwnPlayersPackets() {
        var me = new MyCharacter();
        Assert.That(me.ToPcInfo(0), Is.Null, "before the own FieldAddUser");
        var user = new UserBlock { AccountId = 1, CharacterId = 2, Name = "Tester", Gender = 1, Level = 30, JobCode = 10, Job = 110,
            GuildName = "Guild", Motto = "hello", Picture = "pic", PrestigeLevel = 12 };
        long now = new DateTimeOffset(2026, 11, 18, 3, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long sameMonth = new DateTimeOffset(2026, 11, 2, 3, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        me.Apply(new FieldAddUser { ObjectId = 9, User = user, Title = 10000002, HomeCommendMonth = sameMonth, HomeCommendMonthly = 3, HomeCommendPoint = 40 });
        me.Apply(new PlayerStat(9, new Dictionary<byte, long[]> { [4] = new long[] { 500, 400, 480 }, [0x14] = new long[] { 30, 20, 31 } }));
        me.Apply(new UserEnvMessage.Titles(new uint[] { 10000002, 10000005 }));
        me.Apply(new UserEnvMessage.TitleChanged(8, 1));                    // another player's
        me.Apply(new ProxyGameObj { Command = 3, ObjectId = 9, CharacterId = 2, AchievementCombat = 1, AchievementAdventure = 2, AchievementLifestyle = 4 });
        var i = me.ToPcInfo(now);
        Assert.That(i.IsLocal, Is.True);
        Assert.That((i.Level, i.JobGroup, i.SubJob, i.Gender, i.Title), Is.EqualTo(((ushort) 30, 10, 110, (byte) 1, 10000002)));
        Assert.That((i.Name, i.GuildName, i.Motto, i.Picture, i.PrestigeLevel), Is.EqualTo(("Tester", "Guild", "hello", "pic", 12)));
        Assert.That((i.Stats0[4], i.Stats1[4], i.Stats2[4], i.Stats2[0x14]), Is.EqualTo((500L, 400L, 480L, 31L)));
        Assert.That(i.Titles, Is.EqualTo(new uint[] { 10000002, 10000005 }));
        Assert.That(i.Trophy, Is.EqualTo(7));
        Assert.That((i.HomeCommendPoint, i.HomeCommendMonthly), Is.EqualTo((40, 3)));
        me.Apply(new ProxyGameObj { Command = 4, ObjectId = 9 });
        Assert.That(me.ToPcInfo(now).Trophy, Is.Zero, "no proxy: FindProxyObject finds none");
        // another calendar month resets the count (PC::GetMonthlyCount)
        long nextMonth = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.That(me.ToPcInfo(nextMonth).HomeCommendMonthly, Is.Zero);
        Assert.That(me.HomeCommendMonth, Is.EqualTo(nextMonth));
        me.Apply(new HomeCommend(9, nextMonth, 6, 41));
        Assert.That(me.ToPcInfo(nextMonth).HomeCommendMonthly, Is.EqualTo(6));
        me.Apply(new UserEnvMessage.TitleChanged(9, 10000005));
        Assert.That(me.ToPcInfo(nextMonth).Title, Is.EqualTo(10000005));
    }

    [Test]
    public void CodiLayerComesFromTheOwnFieldAddUser()
    {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 1, User = new UserBlock { Name = "a" }, SkinTabStart = 0, SkinTabEnd = 0 };
        me.Apply(u);
        var info = me.ToPcInfo(1000);
        Assert.That(info.GetCodiPeriodState(true, 1000), Is.EqualTo(4), "never started");
        Assert.That(info.GetCodiPeriodState(false, 1000), Is.EqualTo(0), "feature 0x8e off");
        Assert.That(info.CodiItems, Is.Zero);
        u.SkinTabStart = 500; u.SkinTabEnd = 0; u.Outfit2.Add(new EquipItem { Id = 11300001 });
        me.Apply(u);
        info = me.ToPcInfo(1000);
        Assert.That(info.GetCodiPeriodState(true, 1000), Is.EqualTo(2), "no end");
        Assert.That(info.CodiItems, Is.EqualTo(1));
        u.SkinTabEnd = 2000; me.Apply(u);
        Assert.That(me.ToPcInfo(1000).GetCodiPeriodState(true, 1000), Is.EqualTo(1));
        Assert.That(me.ToPcInfo(2000).GetCodiPeriodState(true, 2000), Is.EqualTo(3), "ended");
    }

    [Test]
    public void TheRecordCarriesTheOwnEquipsOutfitsAndBadges()
    {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 1, User = new UserBlock { Name = "a" } };
        u.Equips.Add(new EquipItem { Id = 15000001 });
        u.Outfit2.Add(new EquipItem { Id = 11300001 });
        u.Badges.Add(new EquipItem { Id = 70200001, GemType = 3 });
        me.Apply(u);
        var i = me.ToPcInfo(0);
        Assert.That(i.Equips.Select(e => e.Id), Is.EqualTo(new[] { 15000001 }));
        Assert.That(i.Outfit2.Select(e => e.Id), Is.EqualTo(new[] { 11300001 }));
        Assert.That(i.Gems.Single().GemType, Is.EqualTo((byte)3));
        u.Equips.Clear(); me.Apply(u);
        Assert.That(me.ToPcInfo(0).Equips, Is.Empty, "a later FieldAddUser replaces the lists");
    }

    [Test]
    public void EachOwnPutOnOrOffCallSignalsWithOrWithoutAListChange()
    {
        // MyPC::vfunc_127 / vfunc_128 (mypc.cpp:4882-4905) take DAT_143aea120 again on every call, the preset branch or not;
        // OnItemPutOn (scenestategame.cpp:3080-3100) returns first for another pc, kind 6 and an item id without data
        // (CItem::FUN_140523c40); OnItemPutOff (:3144) for an uid the pc does not wear (FUN_141655b80)
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 1, User = new UserBlock { Name = "a" } };
        u.Equips.Add(new EquipItem { Id = 15000001, Uid = 11, Slot = EquipSlot.RH });
        u.Equips.Add(new EquipItem { Id = 50000001, Uid = 12, Slot = EquipSlot.CL });
        me.Apply(u);
        int calls = 0, lists = 0;
        var takenOff = new List<long>();
        me.PutOnOrOff += () => calls++;
        me.EquipChanged += () => lists++;
        me.OwnItemTakenOff += takenOff.Add;      // MyPC::vfunc_128's ExcludeFromAutoEquip, the preset branch only (mypc.cpp:4900-4903)
        Func<int, int?> layer = id => id == 15000001 || id == 15000002 ? 0 : null;
        Func<int, bool> known = id => id != 1;
        Assert.That(me.Apply(new ItemPutOn(1, 0, new EquipItem { Id = 15000002, Uid = 13, Slot = EquipSlot.RH }), layer, known), Is.True);
        Assert.That((calls, lists), Is.EqualTo((1, 1)), "a worn item");
        Assert.That(me.Apply(new ItemPutOn(1, 0, new EquipItem { Id = 50000002, Uid = 14, Slot = EquipSlot.CL }), layer, known), Is.False);
        Assert.That((calls, lists), Is.EqualTo((2, 1)), "an item without a model preset: the lists stay, the rate is taken again");
        me.Apply(new ItemPutOn(7, 0, new EquipItem { Id = 15000002, Uid = 15 }), layer, known);
        me.Apply(new ItemPutOn(1, 3, new EquipItem { Id = 15000002, Uid = 15 }), layer, known);
        me.Apply(new ItemPutOn(1, 0, new EquipItem { Id = 1, Uid = 15 }), layer, known);
        Assert.That(calls, Is.EqualTo(2), "another pc, a kind above 2, an unknown item id");
        Assert.That(me.Apply(new ItemPutOff(1, 12), layer), Is.False);
        Assert.That((calls, lists), Is.EqualTo((3, 1)), "a worn uid without a preset");
        Assert.That(me.Apply(new ItemPutOff(1, 13), layer), Is.True);
        Assert.That((calls, lists), Is.EqualTo((4, 2)));
        me.Apply(new ItemPutOff(1, 99), layer);
        me.Apply(new ItemPutOff(7, 12), layer);
        Assert.That(calls, Is.EqualTo(4), "an uid not worn, another pc");
        Assert.That(takenOff, Is.EqualTo(new long[] { 13 }), "only the item with a model preset taken off is excluded from the auto-equip");
    }

    /// <summary>OnItemPutOnOrOff mode 5 (scenestategame.cpp:2588-2603): the hub's vfunc_22 only for the own PC wearing the uid.</summary>
    [Test]
    public void AMovedWornItemRaisesTheItemEventOnlyForAnOwnWornUid()
    {
        var me = new MyCharacter();
        var moved = new List<long>();
        me.OwnWornItemMoved += e => moved.Add(e.Uid);
        Assert.That(me.Apply(new ItemPutOnOrOff.MoveWorn(1, 11, 1, 0)), Is.False, "no own pc yet");
        var u = new FieldAddUser { ObjectId = 1, User = new UserBlock { Name = "a" } };
        u.Equips.Add(new EquipItem { Id = 15000001, Uid = 11, Slot = EquipSlot.RH });
        me.Apply(u);
        Assert.That(me.Apply(new ItemPutOnOrOff.MoveWorn(7, 11, 1, 0)), Is.False, "another pc");
        Assert.That(me.Apply(new ItemPutOnOrOff.MoveWorn(1, 99, 1, 0)), Is.False, "an uid not worn");
        Assert.That(me.Apply(new ItemPutOnOrOff.MoveWorn(1, 11, (byte)EquipSlot.LH, 0)), Is.True);
        Assert.That(moved, Is.EqualTo(new long[] { 11 }));
        Assert.That(me.Equips.Single().Slot, Is.EqualTo(EquipSlot.LH), "FUN_1411e4150 moves the worn item to the target slot");
    }

    [Test]
    public void MoveWornReportsMovedFlagSwapsAndFiresEquipChanged()
    {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 1, User = new UserBlock { Name = "a" } };
        u.Equips.Add(new EquipItem { Id = 15000001, Uid = 11, Slot = EquipSlot.RH });
        u.Equips.Add(new EquipItem { Id = 15000002, Uid = 12, Slot = EquipSlot.LH });
        me.Apply(u);
        int equipChanges = 0;
        var moved = new List<long>();
        me.EquipChanged += () => equipChanges++;
        me.OwnWornItemMoved += e => moved.Add(e.Uid);
        Assert.That(me.Apply(new ItemPutOnOrOff.MoveWorn(1, 11, (byte)EquipSlot.LH, 0), null, out bool swapped), Is.True);
        Assert.That((swapped, equipChanges), Is.EqualTo((true, 1)));
        Assert.That(me.Equips.Single(e => e.Uid == 11).Slot, Is.EqualTo(EquipSlot.LH));
        Assert.That(me.Equips.Single(e => e.Uid == 12).Slot, Is.EqualTo(EquipSlot.RH));
        // out-of-range slot: FUN_1411e4150 skips the move, hub vfunc_22 still fires (scenestategame.cpp:2601-2603)
        Assert.That(me.Apply(new ItemPutOnOrOff.MoveWorn(1, 11, 20, 0), null, out bool invalidMoved), Is.True);
        Assert.That((invalidMoved, equipChanges, moved.Count, me.Equips.Single(e => e.Uid == 11).Slot), Is.EqualTo((false, 1, 2, EquipSlot.LH)));
    }

    /// <summary>The item event hub's vfunc_20 (scenestategame.cpp:3117) follows PC::vfunc_127 for the own PC only.</summary>
    [Test]
    public void TheOwnPutOnRaisesTheItemEventWithTheItemOnly()
    {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 1, User = new UserBlock { Name = "a" } };
        me.Apply(u);
        var seen = new List<int>();
        me.OwnItemPutOn += i => seen.Add(i.Id);
        Func<int, int?> layer = id => id == 15000002 ? 0 : null;
        Func<int, bool> known = id => id != 1;
        me.Apply(new ItemPutOn(1, 0, new EquipItem { Id = 15000002, Uid = 13, Slot = EquipSlot.RH }), layer, known);
        me.Apply(new ItemPutOn(1, 0, new EquipItem { Id = 50000002, Uid = 14, Slot = EquipSlot.CL }), layer, known);
        me.Apply(new ItemPutOn(7, 0, new EquipItem { Id = 15000002, Uid = 15 }), layer, known);
        me.Apply(new ItemPutOn(1, 3, new EquipItem { Id = 15000002, Uid = 15 }), layer, known);
        me.Apply(new ItemPutOn(1, 0, new EquipItem { Id = 1, Uid = 15 }), layer, known);
        Assert.That(seen, Is.EqualTo(new[] { 15000002, 50000002 }), "an item without a preset too; not another pc, kind 3, unknown id");
    }

    [Test] public void TheOwnPetChangeKeepsTheItemAndTheFieldPetAndSaysSo() {
        // OnPetSummoned / OnPetUnsummoned (petmanager.cpp:797-830): the pet item (kept when the response names none), the field
        // pet's object id and the summoned uid; each takes the worn abilities again (CEquipment::FUN_1411e7660)
        var me = new MyCharacter(); int changed = 0; me.PetChanged += () => changed++;
        var pet = new EquipItem { Id = 60000001, Uid = 9 };
        me.SetPet(true, pet, 41, 9);
        Assert.That((me.Pet, me.PetObjectId, me.PetUid, changed), Is.EqualTo((pet, 41, 9L, 1)));
        me.SetPet(false, null, 42, 9);
        Assert.That((me.Pet, me.PetObjectId, changed), Is.EqualTo((pet, 42, 2)), "no replacement: the item stays");
        me.SetPet(true, null, 0, 0);
        Assert.That((me.Pet, me.PetObjectId, me.PetUid, changed), Is.EqualTo(((EquipItem)null, 0, 0L, 3)));
    }

    [Test] public void ARemadeOrEvolvedSummonedPetItemReplacesTheOwnPetAndSaysSo() {
        // TabContentsPetRemakeOption::ApplyRemadeItem (:1210-1217) and PetEvolutionPetEnchant::OnEvolutionSuccess (:651-656): when the
        // equipped pet item has the uid, PC::SetPetItem takes the new item and CEquipment::FUN_1411e7660 takes the worn abilities again
        var me = new MyCharacter(); int changed = 0; me.PetChanged += () => changed++;
        Assert.That(me.ReplacePetItem(new EquipItem { Id = 60000001, Uid = 9 }), Is.False, "no pet summoned");
        Assert.That(changed, Is.EqualTo(0));
        var pet = new EquipItem { Id = 60000001, Uid = 9 };
        me.SetPet(true, pet, 41, 9);
        changed = 0;
        Assert.That(me.ReplacePetItem(new EquipItem { Id = 60000001, Uid = 10 }), Is.False, "another pet's uid");
        Assert.That((me.Pet, changed), Is.EqualTo((pet, 0)));
        var remade = new EquipItem { Id = 60000002, Uid = 9 };
        Assert.That(me.ReplacePetItem(remade), Is.True);
        Assert.That((me.Pet, me.PetObjectId, me.PetUid, changed), Is.EqualTo((remade, 41, 9L, 1)), "the field pet and the summoned uid stay");
    }

    [Test] public void TheUsedInteractObjectsAreTheListTheServerSent() {
        // UserEnv mode 4 (scenestategame.cpp:4459-4468) replaces the used telescopes and collections
        var me = new MyCharacter();
        me.Apply(new UserEnvMessage.Templates(new List<int> { 5, 6, 6 }));
        Assert.That(me.UsedInteractIds, Is.EquivalentTo(new[] { 5, 6 }));
        me.UsedInteractIds.Add(7);
        me.Apply(new UserEnvMessage.Templates(new List<int> { 8 }));
        Assert.That(me.UsedInteractIds, Is.EquivalentTo(new[] { 8 }));
    }
}
