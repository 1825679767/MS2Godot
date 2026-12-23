using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The DungeonHelp packet (UIMessengerBrowser::FUN_141a23060, uimessenger.cpp:3003): a party looks for a helper (mode 0) or for
/// members (mode 1); and the 10 seconds it gives the own party (CPartyManager::SetPartyDeadline, partymanager.cpp:1625).</summary>
public class DungeonHelpPacketTests {
    static ByteReader R(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    static void Party(ByteWriter w) { w.WriteInt(77); w.WriteUnicodeString("Lead"); w.WriteLong(5); w.WriteLong(6); w.WriteInt(23000); w.WriteByte(3); }

    [Test]
    public void TheOpcodeOfBothProtocols() {
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.DungeonHelp), Is.EqualTo((ushort) 0x109));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.DungeonHelp), Is.EqualTo((ushort) 0x10B));
    }

    [Test]
    public void ModeZeroReadsTheParty() =>
        Assert.That(DungeonHelpMessage.Read(R(w => { w.WriteByte(0); Party(w); })), Is.EqualTo(new DungeonHelpHelper(77, "Lead", 5, 6, 23000, 3)));

    [Test]
    public void ModeOneReadsTheNeededHelpersThenMembersBeforeTheParty() =>
        Assert.That(DungeonHelpMessage.Read(R(w => { w.WriteByte(1); w.WriteByte(1); w.WriteByte(2); Party(w); })),
            Is.EqualTo(new DungeonHelpMember(1, 2, 77, "Lead", 5, 6, 23000, 3)));

    [Test]
    public void AnotherModeReadsNoMoreAndGivesNothing() =>
        Assert.That(DungeonHelpMessage.Read(R(w => { w.WriteByte(2); w.WriteInt(1); })), Is.Null);

    [Test]
    public void ALongerBodyIsRefused() =>
        Assert.That(() => DungeonHelpMessage.Read(R(w => { w.WriteByte(0); Party(w); w.WriteByte(9); })), Throws.TypeOf<PacketLayoutException>());

    [Test]
    public void TheDeadlineIsTenSecondsForTheOwnPartyOnly() {
        var book = new PartyBook();
        var me = new PartyUser { AccountId = 111, CharacterId = 11, Name = "Me", MapId = 2000001, Level = 30, Channel = 1, JobGroup = 50, Job = 500, MaxHp = 10, Hp = 10 };
        book.Apply(new PartyInfo(false, 9, 11, new[] { new PartyInfoMember(false, me) }, false, 0), 11, false);
        Assert.That(book.PartyDeadlineRemaining(1000), Is.Zero);
        book.SetPartyDeadline(8, 1000);
        Assert.That(book.PartyDeadlineRemaining(1000), Is.Zero, "another party's id");
        book.SetPartyDeadline(9, 1000);
        Assert.That((book.PartyDeadlineRemaining(1000), book.PartyDeadlineRemaining(10999), book.PartyDeadlineRemaining(11001)), Is.EqualTo((10000, 1, 0)));
        // the ticks are unsigned: past the signed range the time left stays right
        book.SetPartyDeadline(9, int.MaxValue - 1000);
        Assert.That(book.PartyDeadlineRemaining(int.MaxValue), Is.EqualTo(9000));
    }
}
