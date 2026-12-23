using System.IO;
using System.Linq;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The kept log of a crashed run without what is private in it (<see cref="CrashLogText"/>): players attach the file to a public
/// issue. The lines have the form the game, the engine and the .NET runtime write; every name in them is made up.
/// </summary>
public class CrashLogTextTests
{
    static CrashLogText Filter => new("somebody", "their-pc", "/opt/somebody");

    static string Line(string line, string learn = null)
    {
        var f = Filter;
        if (learn != null) f.Learn(learn);
        return f.Line(line);
    }

    [TestCase("live: 2 character(s): Aria, Boro", "party member Aria joined, Boro left", "party member <character> joined, <character> left")]
    [TestCase("live: character created: Aria id 77", "Aria's pet", "<character>'s pet")]
    [TestCase("live: FieldAddUser object 5 SELF char 77 'Aria' pos (1, 2, 3)", "whisper to Aria", "whisper to <character>")]
    [TestCase("[2026-12-22 18:00:00.123] live: 1 character(s): Aria", "Ariadne stays, Aria goes", "Ariadne stays, <character> goes")]
    public void AnOwnCharactersNameIsAMark(string learn, string line, string want) => Assert.That(Line(line, learn), Is.EqualTo(want));

    [TestCase("live: GameToLogin to play.example.test:4711", "socket to play.example.test closed")]
    [TestCase("live: GameToGame connects to 192.0.2.7:4712, field 2", "192.0.2.7 is gone")]
    [TestCase("SocketException (111): Connection refused Unspecified/play.example.test:4711", "again play.example.test:4711")]
    public void AServerIsAMark(string learn, string line)
    {
        Assert.That(Line(line, learn), Does.Not.Contain("example.test").And.Not.Contain("192.0.2.7"));
        Assert.That(Line(learn, learn), Does.Not.Contain("example.test").And.Not.Contain("192.0.2.7"), "the line that tells it");
    }

    [Test]
    public void TheUserTheComputerAndTheHomeFolderAreMarks()
    {
        string s = Line("Failed to open /opt/somebody/My Games/data.m2d for Somebody on their-pc (somebodyelse)");
        Assert.That(s, Does.Contain("data.m2d").And.Contain("<user>").And.Contain("<computer>").And.Contain("somebodyelse"));
        Assert.That(s, Does.Not.Contain("/opt/somebody").And.Not.Contain("Somebody on").And.Not.Contain("their-pc"));
    }

    [TestCase("login ticket=abcdef0123456789", null)]
    [TestCase("password hunter2", null)]
    [TestCase("Unhandled exception. System.FormatException: bad token abcdef0123456789", "Unhandled exception. System.FormatException (message left out)")]
    [TestCase("ERROR: password hunter2", "ERROR: (message left out)")]
    [TestCase(" ---> System.Exception: the password hunter2 is wrong", " ---> System.Exception (message left out)")]
    [TestCase("   at Game.Net.Login(String password, CancellationToken token)", "   at Game.Net.Login(String password, CancellationToken token)")]
    [TestCase("live: the map 2000062 is loaded", "live: the map 2000062 is loaded")]
    public void ACredentialGoesAndTheKindOfErrorStays(string line, string want) => Assert.That(Line(line), Is.EqualTo(want));

    [TestCase("Unhandled exception. System.Collections.Generic.KeyNotFoundException: The given key 'Aria of Henesys' was not present in the dictionary.",
        "Unhandled exception. System.Collections.Generic.KeyNotFoundException: The given key '<text>' was not present in the dictionary.")]
    [TestCase("System.ArgumentNullException: Value cannot be null. (Parameter 'source')", "System.ArgumentNullException: Value cannot be null. (Parameter 'source')")]
    [TestCase("System.TypeLoadException: Could not load type 'Game.Field.Actor'", "System.TypeLoadException: Could not load type 'Game.Field.Actor'")]
    public void AValueQuotedInAnExceptionsMessageIsAMark(string line, string want) => Assert.That(Filter.Words(line), Is.EqualTo(want));

    [Test]
    public void ANameIsTakenOutOfTheLinesBeforeTheOneThatTellsItToo()
    {
        string log = Filter.Log("saved for Aria\nlive: 1 character(s): Aria\npassword hunter2\nthe end");
        Assert.That(log, Is.EqualTo("saved for <character>\nlive: 1 character(s): <character>\nthe end"));
        Assert.That(Filter.Log("live: back at character select, 2 character(s)\nselect"), Does.EndWith("\nselect"), "the count alone names nobody");
    }

    [Test]
    public void OfALongLogTheStartAndTheEndAreRead()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, string.Concat(Enumerable.Range(0, 1000).Select(i => $"line {i:D4}\n")));   // 10 bytes each
            string text = CrashLogText.Read(path, 100, 200);
            Assert.That(text, Does.StartWith("line 0000\n").And.EndWith("line 0999\n").And.Contain("left out here"));
            Assert.That(text.Length, Is.LessThan(400));
            Assert.That(CrashLogText.Read(path, 5000, 5000), Has.Length.EqualTo(10000), "a log that fits is whole");
        }
        finally { File.Delete(path); }
    }
}
