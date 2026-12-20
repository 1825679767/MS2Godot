using System.Text.RegularExpressions;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>GameEventManagerCli::Create (@0x140cebb30, gameeventmanagercli.cpp:248-257) finds the event class through
/// CreateClassObject (@0x1401f7f50, commonfiles/classobject.cpp:24-30), a case-insensitive map, and keeps the name as sent. The
/// Maple2 server sends SaleUgcDesign and RPS; the old code matched names by case, took the two as unknown and dropped the rest
/// of the list. The test sends other names in another case too.</summary>
public class GameEventNameCaseTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    [Test] public void ANameInAnotherCaseReadsTheSameBodyAndKeepsItsSentName()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(3);
        w.WriteUnicodeString("GuildChampionShip"); w.WriteInt(41);
        w.WriteUnicodeString("saleremake"); w.WriteInt(42); w.WriteInt(3000); w.WriteByte(2);
        w.WriteUnicodeString("FINISHPAYBACK"); w.WriteInt(43);
        var m = GameEventMessage.Read(Reader(w));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Names, Is.EqualTo(new[] { (41, "GuildChampionShip"), (42, "saleremake"), (43, "FINISHPAYBACK") }));
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[] { new GameRuleSaleEvent(GameRuleSaleKind.Remake, 42, 3000, 2) }));
        Assert.That(m.EventContexts, Is.EqualTo(new object[] { new FinishPaybackEvent(43) }));
    }

    [Test] public void AnUnknownNameStillEndsTheList()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("NewUser"); w.WriteInt(41);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(43);
        var m = GameEventMessage.Read(Reader(w));
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Names, Is.Empty);
    }

    /// <summary>The name list covers every case label of ReadBody, once, and no two labels differ only by case.</summary>
    [Test] public void TheNameListIsEveryCaseLabelOfReadBody()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "MS2Godot.sln above the test output");
        string src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Ms2.Net", "Packets", "GameEvent.cs"));
        int start = src.IndexOf("internal static bool ReadBody(", StringComparison.Ordinal);
        int end = src.IndexOf("default:", start, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0));
        var labels = Regex.Matches(src[start..end], "case \"([A-Za-z0-9_]+)\"").Select(x => x.Groups[1].Value).ToList();
        Assert.That(labels, Is.Unique);
        Assert.That(GameEventMessage.BodyNames, Is.EquivalentTo(labels));
        Assert.That(GameEventMessage.BodyNames.Select(n => n.ToLowerInvariant()), Is.Unique);
    }
}
