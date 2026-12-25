using Ms2.Ui.Launch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The launcher's saved server list and address rules, with no Godot: the store the launcher screen edits
/// (user://servers.json in the game).
/// The addresses in these tests are from the reserved documentation ranges, so nothing here can reach a real server.
/// </summary>
public class ServerListTests
{
    static readonly ServerEntry Reserved = new("Reserved", "192.0.2.1", 6553);

    string dir;

    [SetUp]
    public void SetUp() => dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "launcher-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
    }

    string StorePath => Path.Combine(dir, ServerList.DefaultFileName);

    [Test]
    public void SavedListComesBackInOrder()
    {
        var list = new ServerList();
        Assert.That(list.Add("Reserved A", "192.0.2.1:6553", out string problem), Is.True, problem);
        Assert.That(list.Add("Reserved B", "198.51.100.7:1", out problem), Is.True, problem);
        Assert.That(list.Save(StorePath, out problem), Is.True, problem);

        var loaded = ServerList.Load(StorePath);
        Assert.That(loaded.Count, Is.EqualTo(2));
        Assert.That(loaded.Entries[0].Name, Is.EqualTo("Reserved A"));
        Assert.That(loaded.Entries[0].Address, Is.EqualTo("192.0.2.1:6553"));
        Assert.That(loaded.Entries[1].Host, Is.EqualTo("198.51.100.7"));
        Assert.That(loaded.Entries[1].Port, Is.EqualTo(1));
    }

    [Test]
    public void EditAndRemoveChangeTheSavedFile()
    {
        var list = new ServerList();
        Assert.That(list.Add("Old", "192.0.2.1:1", out _), Is.True);
        Assert.That(list.Edit(0, "New", "192.0.2.9:65535", out string problem), Is.True, problem);
        Assert.That(list.Save(StorePath, out problem), Is.True, problem);
        var loaded = ServerList.Load(StorePath);
        Assert.That(loaded.Count, Is.EqualTo(1));
        Assert.That(loaded.Entries[0].Name, Is.EqualTo("New"));
        Assert.That(loaded.Entries[0].Port, Is.EqualTo(65535));

        Assert.That(loaded.RemoveAt(0), Is.True);
        Assert.That(loaded.Save(StorePath, out problem), Is.True, problem);
        Assert.That(ServerList.Load(StorePath).Count, Is.EqualTo(0));
    }

    /// <summary>A newer version may keep more in the file: this one gives it back, also after a name or an address was changed.</summary>
    [Test]
    public void WhatTheFileHoldsBesideIsWrittenBack()
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(StorePath, """{"later":[1,2],"servers":[{"name":"A","address":"192.0.2.1:6553","files":{"path":"x"}},{"name":"B","address":"192.0.2.2:6553"}]}""");
        var list = ServerList.Load(StorePath);
        Assert.That(list.Edit(0, "A2", "192.0.2.9:6553", out string problem), Is.True, problem);
        Assert.That(list.Add("C", "192.0.2.3:6553", out problem), Is.True, problem);
        list.Use(0, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Assert.That(list.Save(StorePath, out problem), Is.True, problem);
        Assert.That(ServerList.Load(StorePath).Save(StorePath, out problem), Is.True, problem);

        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(StorePath));
        Assert.That(file["later"].ToJsonString(), Is.EqualTo("[1,2]"));
        Assert.That((string)file["servers"][0]["name"], Is.EqualTo("A2"));
        Assert.That((string)file["servers"][0]["address"], Is.EqualTo("192.0.2.9:6553"));
        Assert.That((string)file["servers"][0]["files"]["path"], Is.EqualTo("x"));
        Assert.That(file["servers"][1].AsObject(), Has.Count.EqualTo(2));
        Assert.That(file["servers"].AsArray(), Has.Count.EqualTo(3));
    }

    /// <summary>A row a newer version wrote in another form is not shown, and is still in the file after this one saved.</summary>
    [Test]
    public void RowsAndValuesOfANewerVersionStayInTheFile()
    {
        Directory.CreateDirectory(dir);
        string[] strange =
        {
            "{\"name\":\"six\",\"address\":\"[2001:db8::1]:6553\"}", "{\"name\":7,\"address\":\"192.0.2.7:6553\"}", "{\"group\":\"friends\",\"servers\":[]}", "\"text\"", "null",
        };
        File.WriteAllText(StorePath, "{\"servers\":[" + strange[0] + ",{\"name\":\"A\",\"address\":\"192.0.2.1:6553\",\"game\":\"third\",\"last_used\":\"week 3\"}," + string.Join(',', strange.Skip(1)) + "]}");
        var list = ServerList.Load(StorePath);
        Assert.That(list.Entries.Select(e => e.Name), Is.EqualTo(new[] { "A" }));
        Assert.That(list.Add("B", "192.0.2.2:6553", out _), Is.True);
        Assert.That(list.Edit(0, "A2", "192.0.2.1:6553", out _), Is.True);
        for (int i = 0; i < 2; i++) Assert.That(list.Save(StorePath, out _), Is.True);

        var rows = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(StorePath))["servers"].AsArray();
        Assert.That(rows.Skip(2).Select(r => r?.ToJsonString() ?? "null"), Is.EqualTo(strange));
        Assert.That(((string)rows[0]["name"], (string)rows[0]["game"], (string)rows[0]["last_used"]), Is.EqualTo(("A2", "third", "week 3")));
    }

    static ServerList Three(string path)
    {
        var list = new ServerList();
        foreach (int i in new[] { 1, 2, 3 }) list.Add("S" + i, $"192.0.2.{i}:6553", out _);
        list.Save(path, out _);
        return list;
    }

    static string All(string path) => string.Join(", ", ServerList.Load(path).Entries.Select(e => e.Name + "=" + e.Address[8..^5]));

    /// <summary>Two clients on one machine: each keeps what the other one wrote.</summary>
    [Test]
    public void TwoClientsDoNotUndoEachOthersChanges()
    {
        Three(StorePath);
        var (a, b) = (ServerList.Load(StorePath), ServerList.Load(StorePath));
        a.Add("of a", "192.0.2.11:6553", out _);
        a.Edit(0, "S1 by a", "192.0.2.1:6553", out _);
        a.RemoveAt(2);
        a.Save(StorePath, out _);
        b.Add("of b", "192.0.2.12:6553", out _);
        b.Edit(1, "S2", "192.0.2.22:6553", out _);
        b.Save(StorePath, out _);
        Assert.That(All(StorePath), Is.EqualTo("S1 by a=1, S2=22, of b=12, of a=11"));
        a.Save(StorePath, out _);
        Assert.That(All(StorePath), Is.EqualTo("S1 by a=1, S2=22, of a=11, of b=12"), "the other way too: nothing is lost, each has its own new ones first");
    }

    [Test]
    public void TheLastConnectionOfEitherClientCounts()
    {
        Three(StorePath);
        var (a, b) = (ServerList.Load(StorePath), ServerList.Load(StorePath));
        var noon = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        a.Use(1, noon.AddHours(1));
        a.Learn(1, ServerKind.Korean);
        a.Save(StorePath, out _);
        b.Use(0, noon);
        b.Learn(0, ServerKind.Global);
        b.Save(StorePath, out _);
        var now = ServerList.Load(StorePath);
        Assert.That((now.LastUsed, now.Entries[0].LastUsed, now.Entries[0].Kind, now.Entries[1].Kind), Is.EqualTo((1, noon, ServerKind.Global, ServerKind.Korean)));
    }

    /// <summary>The same address twice, once with another name: a change of one row leaves the other.</summary>
    [Test]
    public void TheSameAddressTwiceIsTwoRows()
    {
        var list = Three(StorePath);
        list.Add("S1 again", "192.0.2.1:6553", out _);
        list.Save(StorePath, out _);
        var other = ServerList.Load(StorePath);
        other.Edit(3, "renamed", "192.0.2.1:6553", out _);
        other.Save(StorePath, out _);
        list.RemoveAt(0);
        list.Save(StorePath, out _);
        Assert.That(All(StorePath), Is.EqualTo("S2=2, S3=3, renamed=1"));
    }

    /// <summary>The other client's file is broken when this one saves: this list goes in, and a copy of the broken one stays.</summary>
    [Test]
    public void AFileThatBrokeMeanwhileIsKeptAside()
    {
        var list = Three(StorePath);
        File.WriteAllText(StorePath, "{ \"servers\": [");
        list.RemoveAt(0);
        Assert.That(list.Save(StorePath, out _), Is.True);
        Assert.That(All(StorePath), Is.EqualTo("S2=2, S3=3"));
        Assert.That(Directory.GetFiles(dir).Select(File.ReadAllText), Has.Some.EqualTo("{ \"servers\": ["));
    }

    [Test]
    public void ANameIsOneLine()
    {
        Assert.That(ServerAddress.TryName(" a\nb\tc\u2028d\u202ee ", out string name, out _), Is.True);
        Assert.That(name, Is.EqualTo("a b c d e"));
        Assert.That(ServerAddress.TryName("\n\u202e", out _, out string problem), Is.False);
        Assert.That(problem, Is.EqualTo(LaunchText.NoName));
    }

    [Test]
    public void MissingFileIsAnEmptyList()
    {
        var list = ServerList.Load(StorePath);
        Assert.That(list.Count, Is.EqualTo(0));
        Assert.That(list.Save(StorePath, out string problem), Is.True, problem);
        Assert.That(ServerList.Load(StorePath).Count, Is.EqualTo(0));
    }

    [Test]
    public void BrokenFileIsAnEmptyListAndNeverThrows()
    {
        Directory.CreateDirectory(dir);
        foreach (string text in new[] { "", "{", "{ \"servers\": 4 }", "[1,2,3]", "{\"servers\":[{\"name\":\"x\"}]}" })
        {
            File.WriteAllText(StorePath, text);
            var list = ServerList.Load(StorePath);
            Assert.That(list.Count, Is.EqualTo(0), text);
        }
        // a list with one good row and one whose address no longer parses keeps only the good row
        File.WriteAllText(StorePath, "{\"servers\":[{\"name\":\"Good\",\"address\":\"192.0.2.1:2\"},{\"name\":\"Bad\",\"address\":\"nope\"}]}");
        var mixed = ServerList.Load(StorePath);
        Assert.That(mixed.Count, Is.EqualTo(1));
        Assert.That(mixed.Entries[0].Name, Is.EqualTo("Good"));
    }

    [Test]
    public void AddRejectsAnUnusableEntryAndKeepsTheList()
    {
        var list = new ServerList();
        Assert.That(list.Add("", "192.0.2.1:1", out string problem), Is.False);
        Assert.That(problem, Is.Not.Empty);
        Assert.That(list.Add("Name", "nope", out problem), Is.False);
        Assert.That(problem, Is.Not.Empty);
        Assert.That(list.Count, Is.EqualTo(0));

        Assert.That(list.Add("Name", "192.0.2.1:1", out _), Is.True);
        Assert.That(list.Edit(0, "Name", "192.0.2.1:0", out problem), Is.False);
        Assert.That(problem, Is.Not.Empty);
        Assert.That(list.Entries[0].Address, Is.EqualTo("192.0.2.1:1"), "the rejected edit changes nothing");
    }

    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("hostonly", false)]
    [TestCase("hostonly:", false)]
    [TestCase(":80", false)]
    [TestCase("192.0.2.1:0", false)]
    [TestCase("192.0.2.1:65536", false)]
    [TestCase("192.0.2.1:-1", false)]
    [TestCase("192.0.2.1:8x", false)]
    [TestCase("192.0.2.1:1:2", false)]
    [TestCase("ho st:80", false)]
    [TestCase("192.0.2.1:1", true)]
    [TestCase(" 192.0.2.1:65535 ", true)]
    [TestCase("name.example:80", true)]
    public void AddressValidation(string text, bool ok)
    {
        bool parsed = ServerAddress.TryParse(text, out string host, out int port, out string problem);
        Assert.That(parsed, Is.EqualTo(ok), text);
        if (ok)
        {
            Assert.That(problem, Is.Null);
            Assert.That(host, Is.Not.Empty);
            Assert.That(port, Is.InRange(1, 65535));
        }
        else
        {
            Assert.That(problem, Is.Not.Empty, "a rejected address says what is wrong");
            Assert.That(host, Is.Empty);
            Assert.That(port, Is.Zero);
        }
    }
}
