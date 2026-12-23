using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The session's field rewards (<see cref="FieldRewardBook"/>): a snapshot, its updates, the countdown and the ways it ends.</summary>
public class FieldRewardBookTests
{
    internal static FieldRewardMessage Snapshot(int rotation, params (int Map, int Drops, FieldRewardItem[] Items)[] fields)
    {
        var m = new FieldRewardMessage { Kind = FieldRewardMessage.Snapshot, Rotation = rotation, SecondsLeft = 100, NextRefillSeconds = 10, Refills = 3, Refilled = 2 };
        foreach (var (map, drops, items) in fields)
        {
            var f = new FieldRewardField { MapId = map, DropsLeft = drops };
            f.Items.AddRange(items);
            m.Fields.Add(f);
        }
        return m;
    }

    internal static FieldRewardMessage Update(int rotation, int map, int item, int amount, int drops) =>
        new() { Kind = FieldRewardMessage.Update, Rotation = rotation, MapId = map, ItemId = item, Amount = amount, DropsLeft = drops };

    static (FieldRewardBook Book, List<int> Changes) Filled()
    {
        var b = new FieldRewardBook { Clock = () => 0 };
        b.Apply(Snapshot(7, (1, 40, new FieldRewardItem[] { new(10, 1, 5, 0), new(11, 2, 6, 0) }), (2, 3, Array.Empty<FieldRewardItem>())));
        var changes = new List<int>();
        b.Changed += changes.Add;
        return (b, changes);
    }

    [Test]
    public void AnUpdateChangesOneItemAndTheDropsOfItsField()
    {
        var (b, changes) = Filled();
        b.Apply(Update(7, 1, 11, 2, 39));
        Assert.That(b.Find(1).Items.Select(i => i.Amount), Is.EqualTo(new[] { 5, 2 }));
        Assert.That(b.Find(1).DropsLeft, Is.EqualTo(39));
        Assert.That(b.Find(2).DropsLeft, Is.EqualTo(3));
        Assert.That(changes, Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void AnUpdateOfSomethingTheSnapshotLacksChangesNothing()
    {
        var (b, changes) = Filled();
        b.Apply(Update(8, 1, 11, 2, 39));
        b.Apply(Update(7, 3, 11, 2, 39));
        b.Apply(Update(7, 1, 12, 2, 39));
        Assert.That(b.Find(1).Items.Select(i => i.Amount), Is.EqualTo(new[] { 5, 6 }));
        Assert.That(b.Find(1).DropsLeft, Is.EqualTo(40));
        Assert.That(changes, Is.Empty);
        Assert.That(() => new FieldRewardBook().Apply(Update(7, 1, 11, 2, 39)), Throws.Nothing, "no snapshot yet");
    }

    [Test]
    public void TheSecondsRunDownFromTheSnapshotToZero()
    {
        long now = 5000;
        var b = new FieldRewardBook { Clock = () => now };
        Assert.That(b.SecondsLeft, Is.Zero);
        b.Apply(Snapshot(1));
        Assert.That((b.SecondsLeft, b.NextRefillSeconds, b.Refills, b.Refilled), Is.EqualTo((100, 10, 3, 2)));
        now += 4500;
        Assert.That((b.SecondsLeft, b.NextRefillSeconds), Is.EqualTo((96, 6)));
        now += 1_000_000;
        Assert.That((b.SecondsLeft, b.NextRefillSeconds), Is.EqualTo((0, 0)));
    }

    [Test]
    public void AClearMessageEmptiesItOnce()
    {
        var (b, changes) = Filled();
        b.Apply(new FieldRewardMessage { Kind = FieldRewardMessage.Clear });
        Assert.That(b.Fields, Is.Empty);
        Assert.That(b.Find(1), Is.Null);
        b.Clear();
        Assert.That(changes, Is.EqualTo(new[] { -1 }), "one change, none for an empty book");
    }

    // ---- the ways the game connection ends (game/net), one per path

    [TestCase("LiveSession.Quit.cs", "void LeaveGame()", "\n    }\n", TestName = "LeavingTheGameDropsTheFieldRewards")]
    [TestCase("LiveSession.Migration.cs", "void OnGameToGame(", "\n    }\n", TestName = "AServerMoveDropsTheFieldRewards")]
    [TestCase("LiveSession.cs", "if (game.IsDrained)", "\n", TestName = "ALostConnectionDropsTheFieldRewards")]
    [TestCase("LiveSession.FrontEnd.cs", "void HandOverFailed()", "\n    }\n", TestName = "AFailedHandOverDropsTheFieldRewards")]
    [TestCase("LiveSession.SessionReset.cs", "r.Register(nameof(FieldRewards)", "\n", TestName = "ASessionResetDropsTheFieldRewards")]
    public void EndOfTheConnection(string file, string from, string to)
    {
        string s = File.ReadAllText(Path.Combine(GameDir(), "net", file)).Replace("\r\n", "\n");
        int a = s.IndexOf(from, StringComparison.Ordinal);
        Assert.That(a, Is.GreaterThanOrEqualTo(0), from + " not found");
        int b = s.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        Assert.That(s[a..b], Does.Contain("FieldRewards.Clear()"));
    }

    /// <summary>The HUD goes without unloading its open windows; the session's book outlives it and must not hold the window's controller.</summary>
    [Test]
    public void TheHudsEndStopsTheWindowFromListening()
    {
        string s = File.ReadAllText(Path.Combine(GameDir(), "ui", "HudScene.cs")).Replace("\r\n", "\n");
        int a = s.IndexOf("public override void _ExitTree()", StringComparison.Ordinal);
        Assert.That(a, Is.GreaterThan(0));
        Assert.That(s[a..s.IndexOf("\n    }\n", a, StringComparison.Ordinal)], Does.Contain("fieldRewards?.Unwatch()"));
    }

    /// <summary>Between two servers there is no game connection; a menu made again then keeps the entry of the server that was left, so
    /// the move notes that server's answer while its connection is still there.</summary>
    [Test]
    public void AServerMoveNotesTheLeftServerBeforeItsConnectionGoes()
    {
        string s = File.ReadAllText(Path.Combine(GameDir(), "net", "LiveSession.Migration.cs")).Replace("\r\n", "\n");
        int a = s.IndexOf("void OnGameToGame(", StringComparison.Ordinal);
        string body = s[a..s.IndexOf("\n    }\n", a, StringComparison.Ordinal)];
        int noted = body.IndexOf("leftExtendedServer = ExtendedServer;", StringComparison.Ordinal);
        Assert.That(noted, Is.GreaterThan(0));
        Assert.That(noted, Is.LessThan(body.IndexOf("game = null;", StringComparison.Ordinal)));
    }

    [Test]
    public void OnlyAnExtendedServersPacketFillsIt()
    {
        string s = File.ReadAllText(Path.Combine(GameDir(), "net", "LiveSession.cs"));
        int a = s.IndexOf("DialectExtension.FieldRewardsOp", StringComparison.Ordinal);
        Assert.That(a, Is.GreaterThan(0));
        Assert.That(s[a..s.IndexOf('\n', a)], Does.Contain("&& game.Profile.ExtendedValues"));
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Ui")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
