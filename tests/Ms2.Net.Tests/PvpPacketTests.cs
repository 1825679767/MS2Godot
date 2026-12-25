using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The Pvp packet (CSceneStateGame::OnPvp @0x141732350, scenestategame.cpp:4986) and PlayerKillNotice
/// (OnPlayerKillNotice @0x141733850, scenestategame.cpp:4344).
/// </summary>
public class PvpPacketTests {
    static ByteReader R(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    [Test]
    public void TheOpsAreTheClientsRecvOps() {
        Assert.That((ushort)Inbound.Pvp, Is.EqualTo(0xB6));
        Assert.That((ushort)Inbound.PlayerKillNotice, Is.EqualTo(0xA3));
        Assert.That(RcLane.Gms2Inbound(Inbound.Pvp), Is.EqualTo(0xB8));
        Assert.That(RcLane.Gms2Inbound(Inbound.PlayerKillNotice), Is.EqualTo(0xA5));
    }

    [Test]
    public void ModeDReadsTheObjectThePointTheTeamAndTheMode() {
        var m = PvpMessage.Read(R(w => { w.WriteByte((byte)'d'); w.WriteInt(77); w.WriteInt(102); w.WriteByte(3); w.WriteByte(10); }));
        Assert.That(m, Is.EqualTo(new PvpPointInfo(77, 102, 3, 10)));
    }

    [Test]
    public void ModeEReadsTheWinAndModeFNothing() {
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte((byte)'e'); w.WriteBool(true); })), Is.EqualTo(new PvpWinLose(true)));
        Assert.That(PvpMessage.Read(R(w => w.WriteByte((byte)'f'))), Is.EqualTo(new PvpClear()));
    }

    /// <summary>The whole list: CSceneStateGame::OnPvp (scenestategame.cpp:4986-5065: 'f' 'd' 'e' 'r' 'u' 4 9 10 11 12 0x11) and CPVPManager::OnMessage's
    /// three parts (pvpmanager.cpp:88: the timer 0x67-0x6a, the team tables 0x6b-0x71, the rank duel 0xe 0xf 0x10 0x12 0x13 0x16 0x17 0x19 0x1a-0x1f).
    /// Each is read into its own record with four bytes of body to spare; any other mode is a PvpOther.</summary>
    [Test]
    public void EveryModeTheClientHandlesHasAReader() {
        var handled = new List<int> { 'f', 'd', 'e', 'r', 'u', 4, 9, 10, 11, 12, 0x11, 0xe, 0xf, 0x10, 0x12, 0x13, 0x16, 0x17, 0x19 };
        handled.AddRange(Enumerable.Range(0x1a, 6));
        handled.AddRange(Enumerable.Range(0x67, 4));
        handled.AddRange(Enumerable.Range(0x6b, 7));
        Assert.That(handled.Count, Is.EqualTo(36), "list size");
        for (int mode = 0; mode < 256; mode++) {
            PvpMessage m;
            // A reader that stops short of the padding reports the left-over bytes (PacketLayoutException) and one that wants more
            // than the padding runs out of packet: either way the mode has a reader, which is what is checked.
            try { m = PvpMessage.Read(R(w => { w.WriteByte((byte)mode); for (int i = 0; i < 8; i++) w.WriteInt(0); })); }
            catch (Exception e) when (e is PacketLayoutException or IndexOutOfRangeException && handled.Contains(mode)) { continue; }
            if (handled.Contains(mode)) Assert.That(m, Is.Not.InstanceOf<PvpOther>(), $"mode 0x{mode:x}");
            else Assert.That(m, Is.EqualTo(new PvpOther((byte)mode)), $"mode 0x{mode:x}");
        }
    }

    [Test]
    public void AModeTheClientIgnoresLeavesItsBodyUnread() {
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x40); w.WriteInt(5); })), Is.EqualTo(new PvpOther(0x40)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x18); w.WriteInt(5); })), Is.EqualTo(new PvpOther(0x18)));
    }

    /// <summary>CSceneStateGame::OnPvp's 4, 9, 10, 11, 12 and 0x11 (scenestategame.cpp:5022-5065; guildmanager.cpp:1221).</summary>
    [Test]
    public void TheArenaModesReadTheirBodies() {
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(4); w.WriteLong(99); w.WriteUnicodeString("Guild"); })), Is.EqualTo(new PvpTargetGuild(99, "Guild")));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(9); w.WriteInt(3); })), Is.EqualTo(new PvpArenaRegistered(3)));
        Assert.That(PvpMessage.Read(R(w => w.WriteByte(10))), Is.EqualTo(new PvpArenaCancelled()));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(11); w.WriteInt(1); })), Is.EqualTo(new PvpArenaMatched(1)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x11); w.WriteInt(0); })), Is.EqualTo(new PvpArenaFieldResult(0)));
        var wait = (PvpWaitTimes)PvpMessage.Read(R(w => { w.WriteByte(12); w.WriteByte(2); w.WriteInt(1); w.WriteInt(90000); w.WriteInt(3); w.WriteInt(0); }));
        Assert.That(wait.Pairs, Is.EqualTo(new[] { new PvpPair(1, 90000), new PvpPair(3, 0) }));
        Assert.That(((PvpWaitTimes)PvpMessage.Read(R(w => { w.WriteByte(12); w.WriteByte(0); }))).Pairs, Is.Empty);
    }

    [Test]
    public void TheGuildBattleModesReadTheirBodies() {
        var r = (PvpGuildTeams)PvpMessage.Read(R(w => {
            w.WriteByte((byte)'r');
            w.WriteLong(1); w.WriteUnicodeString("A"); w.WriteUnicodeString("ma");
            w.WriteLong(2); w.WriteUnicodeString("B"); w.WriteUnicodeString("mb");
        }));
        Assert.That((r.A, r.B), Is.EqualTo((new PvpTeamGuild(1, "A", "ma"), new PvpTeamGuild(2, "B", "mb"))));
        var u = (PvpGuildBattleResult)PvpMessage.Read(R(w => {
            w.WriteByte((byte)'u');
            w.WriteUnicodeString("A"); w.WriteLong(1); w.WriteInt(10); w.WriteInt(3); w.WriteInt(4); w.WriteUnicodeString("ma");
            w.WriteUnicodeString("B"); w.WriteLong(2); w.WriteInt(5); w.WriteInt(6); w.WriteInt(7); w.WriteUnicodeString("mb");
            w.WriteInt(2);
        }));
        Assert.That((u.A, u.B, u.RewardCount), Is.EqualTo((new PvpResultGuild("A", 1, 10, 3, 4, "ma"), new PvpResultGuild("B", 2, 5, 6, 7, "mb"), 2)));
    }

    /// <summary>CPvpRankDuelComponent::OnMessage (pvprankduelcomponent.cpp:234-425).</summary>
    [Test]
    public void TheRankDuelModesReadTheirBodies() {
        Assert.That(PvpMessage.Read(R(w => w.WriteByte(0xe))), Is.EqualTo(new PvpRankDuelRegistered()));
        Assert.That(PvpMessage.Read(R(w => w.WriteByte(0xf))), Is.EqualTo(new PvpRankDuelUnregistered()));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x10); w.WriteBool(true); })), Is.EqualTo(new PvpRankDuelMatch(true)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x13); w.WriteBool(false); })), Is.EqualTo(new PvpRankDuelRelease(false)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x16); w.WriteInt(1); w.WriteInt(1500); w.WriteInt(1600); w.WriteInt(7); })),
            Is.EqualTo(new PvpRankDuelOwnRecord(1, 1500, 1600, 7)));
        Assert.That(PvpMessage.Read(R(w => w.WriteByte(0x19))), Is.EqualTo(new PvpRankDuelObserve()));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x1b); w.WriteInt(2); w.WriteInt(3); })), Is.EqualTo(new PvpRankDuelRound(2, 3)));
        foreach (byte mode in new byte[] { 0x1a, 0x1c, 0x1d, 0x1e, 0x1f })
            Assert.That(PvpMessage.Read(R(w => { w.WriteByte(mode); w.WriteInt(8); })), Is.EqualTo(new PvpRankDuelBanner(mode, 8)));
        var rec = (PvpRankDuelRecords)PvpMessage.Read(R(w => {
            w.WriteByte(0x17); w.WriteInt(2); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); w.WriteInt(5); w.WriteInt(6);
        }));
        Assert.That(rec.Rows, Is.EqualTo(new[] { new PvpDuelRecord(1, 2, 3), new PvpDuelRecord(4, 5, 6) }));
        var res = (PvpRankDuelResult)PvpMessage.Read(R(w => {
            w.WriteByte(0x12); w.WriteLong(11);
            w.WriteUnicodeString("L"); w.WriteLong(11); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4);
            w.WriteUnicodeString("R"); w.WriteLong(12); w.WriteInt(5); w.WriteInt(6); w.WriteInt(7); w.WriteInt(8);
        }));
        Assert.That((res.WinnerId, res.Left, res.Right), Is.EqualTo((11L, new PvpDuelSide("L", 11, 1, 2, 3, 4), new PvpDuelSide("R", 12, 5, 6, 7, 8))));
    }

    /// <summary>Unk_PvpEntryBlock::OnMessage (unit_14101b7f0_pvpteammembertables.cpp:60-200).</summary>
    [Test]
    public void TheTeamTableModesReadTheirBodies() {
        Assert.That(PvpMessage.Read(R(w => w.WriteByte(0x6b))), Is.EqualTo(new PvpTeamReset()));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x6c); w.WriteInt(3); w.WriteInt(4); })), Is.EqualTo(new PvpTeamScores(3, 4)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x6d); w.WriteLong(77); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); })), Is.EqualTo(new PvpTeamMemberRecord(77, 1, 2, 3)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x6e); w.WriteInt(1); w.WriteInt(6); })), Is.EqualTo(new PvpTeamResult(1, 6)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x6f); w.WriteInt(0); w.WriteInt(450); })), Is.EqualTo(new PvpTeamFlagGauge(0, 450)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x70); w.WriteInt(2); w.WriteInt(1); })), Is.EqualTo(new PvpTeamNotice(2, 1)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x71); w.WriteUnicodeString("Ann"); w.WriteByte(2); })), Is.EqualTo(new PvpTeamFlagNotice("Ann", 2)));
    }

    [Test]
    public void ANewModeWithTrailingBytesIsRefused() {
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(9); w.WriteInt(1); w.WriteByte(0); })), Throws.Exception);
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(10); w.WriteByte(0); })), Throws.Exception);
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(12); w.WriteByte(1); w.WriteInt(1); w.WriteInt(2); w.WriteByte(0); })), Throws.Exception);
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(0x71); w.WriteUnicodeString("A"); w.WriteByte(1); w.WriteByte(0); })), Throws.Exception);
    }

    /// <summary>A body one field short fails like the client's read past the end (CIOBuffer::Decode4/Decode8 throw): mode 4 without
    /// the name (guildmanager.cpp:1221), 9 without its i32 (scenestategame.cpp:5030), 0x16 with three of its four i32
    /// (pvprankduelcomponent.cpp OnMessage 0x16), 0x6c with one score (pvpteammembertables.cpp:104). Uses only the old reader's types.</summary>
    [Test]
    public void ANewModeOneFieldShortIsRefused() {
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(4); w.WriteLong(99); })), Throws.Exception);
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(9); })), Throws.Exception);
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(0x16); w.WriteInt(1); w.WriteInt(1500); w.WriteInt(1600); })), Throws.Exception);
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(0x6c); w.WriteInt(1); })), Throws.Exception);
    }

    /// <summary>UIPvPGuildTeamDialog::vfunc_79 (uipvpguildteamdialog.cpp:230-300): RecvOp 0x9A.</summary>
    [Test]
    public void TeamPvpReadsTheRoundAndTheResult() {
        Assert.That((ushort)Inbound.TeamPvp, Is.EqualTo(0x9A));
        Assert.That(RcLane.Gms2Inbound(Inbound.TeamPvp), Is.EqualTo(0x9C), "GMS2 TeamPvp follows MesoMarket 0x9B");
        var s = (TeamPvpRound)TeamPvpMessage.Read(R(w => {
            w.WriteByte((byte)'s'); w.WriteInt(2); w.WriteInt(1234); w.WriteInt(0); w.WriteInt(2); w.WriteLong(10); w.WriteLong(11);
            w.WriteLong(500); w.WriteInt(3); w.WriteLong(600); w.WriteInt(4);
        }));
        Assert.That((s.Round, s.EndTime, s.Unused, s.A, s.B), Is.EqualTo((2, 1234, 0, new TeamPvpScore(500, 3), new TeamPvpScore(600, 4))));
        Assert.That(s.CharacterIds, Is.EqualTo(new long[] { 10, 11 }));
        Assert.That(TeamPvpMessage.Read(R(w => { w.WriteByte((byte)'t'); w.WriteLong(0); })), Is.EqualTo(new TeamPvpResult(0)));
        Assert.That(TeamPvpMessage.Read(R(w => { w.WriteByte(7); w.WriteInt(1); })), Is.EqualTo(new TeamPvpOther(7)));
        Assert.That(() => TeamPvpMessage.Read(R(w => { w.WriteByte((byte)'t'); w.WriteLong(1); w.WriteByte(0); })), Throws.Exception);
    }

    /// <summary>CPVPManager::OnMessage's Unk_PvpTimer part (unit_141017950_pvprankinglist.cpp:143-201).</summary>
    [Test]
    public void TheRankingModesReadTheirBodies() {
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x67); w.WriteLong(1234567890123); w.WriteInt(-50); w.WriteInt(2); w.WriteInt(3); w.WriteInt(-1); })),
            Is.EqualTo(new PvpRankRow(1234567890123, -50, 2, 3, uint.MaxValue)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x68); w.WriteInt(4); })), Is.EqualTo(new PvpLastRank(4)));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x69); w.WriteInt(2423); w.WriteUnicodeString("Ann"); })), Is.EqualTo(new PvpKillNotice(2423, "Ann")));
        Assert.That(PvpMessage.Read(R(w => { w.WriteByte(0x6a); w.WriteLong(42); w.WriteInt(-2); })), Is.EqualTo(new PvpDamage(42, 0xFFFFFFFEu)));
    }

    [Test]
    public void ARankingBodyWithTrailingBytesIsRefused() =>
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte(0x68); w.WriteInt(1); w.WriteByte(0); })), Throws.Exception);

    [Test]
    public void ALongerPointBodyIsRefused() =>
        Assert.That(() => PvpMessage.Read(R(w => { w.WriteByte((byte)'d'); w.WriteInt(1); w.WriteInt(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(1); })), Throws.Exception);

    [Test]
    public void KillModeZeroReadsTheKillerAndTheVictim() {
        var m = PlayerKillNotice.Read(R(w => { w.WriteByte(0); w.WriteUnicodeString("Ann"); w.WriteUnicodeString("Bob"); }));
        Assert.That((m.Mode, m.Killer, m.Victim, m.Text), Is.EqualTo(((byte)0, "Ann", "Bob", (StringIdText)null)));
    }

    [Test]
    public void KillModeOneReadsAStringIdText() {
        var m = PlayerKillNotice.Read(R(w => { w.WriteByte(1); w.WriteBool(true); w.WriteInt(4); w.WriteInt(0x2a); w.WriteInt(1); w.WriteUnicodeString("Ann"); }));
        Assert.That(m.Mode, Is.EqualTo(1));
        Assert.That((m.Text.Formatted, m.Text.Kind, m.Text.Id, m.Text.Args), Is.EqualTo((true, 4, 0x2a, new[] { "Ann" })));
    }

    [Test]
    public void AnotherKillModeReadsOnlyTheMode() {
        var m = PlayerKillNotice.Read(R(w => { w.WriteByte(2); w.WriteInt(9); }));
        Assert.That((m.Mode, m.Text), Is.EqualTo(((byte)2, (StringIdText)null)));
    }

    /// <summary>The global ranking row has no fifth value (@0x1408cce40).</summary>
    [Test]
    public void TheGlobalRankingRowEndsAfterTheDeaths() {
        var r = R(w => { w.WriteByte(0x67); w.WriteLong(1234567890123); w.WriteInt(-50); w.WriteInt(2); w.WriteInt(3); });
        Assert.That(PvpMessage.Read(r, ProtocolProfile.Gms2), Is.EqualTo(new PvpRankRow(1234567890123, -50, 2, 3, 0)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    /// <summary>The length of a player's survival tail (Unk_PvpEntryBlock::OnMessage 0x76 of the global client); the Korean client does not know the mode.</summary>
    [Test]
    public void TheTailLengthIsTheGlobalClientsAlone() {
        static ByteReader Packet() => R(w => { w.WriteByte(0x76); w.WriteLong(1234567890123); w.WriteInt(3); });
        Assert.That(PvpMessage.Read(Packet(), ProtocolProfile.Gms2), Is.EqualTo(new PvpTailCount(1234567890123, 3)));
        Assert.That(PvpMessage.Read(Packet()), Is.EqualTo(new PvpOther(0x76)));
    }
}
