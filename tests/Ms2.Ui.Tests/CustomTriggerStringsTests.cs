using System.Text;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The custom trigger string events (GameEventCustomTriggerStringCli OnStart @0x140ce5f80 / vfunc_6 @0x140ce6080,
/// client/ms2/gameeventcli.cpp:1069-1094): <see cref="CustomTriggerStrings"/> writes each key's text into the trigger group's run
/// time map (CServerStringGroup::SetString @0x14087f0f0) and takes it out at the end (RemoveString @0x14087f140); the group's
/// GetString (@0x14087ede0) reads that map before the file. The Maple2 server's 4 KR rows (the reverse OX quiz host lines of map
/// 61000003, all ended) are injected here with English text. The class is new, so these do not compile on the old code; the old
/// session dropped the event and the trigger lines always showed the file's text.
/// </summary>
[DataFixture]
public class CustomTriggerStringsTests
{
    const string K0 = "61000003_ME_003__MAIN__0", K1 = "61000003_ME_003__MAIN__1";

    static GameEventMessage Msg(byte kind, params CustomTriggerStringEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    static CustomTriggerStringEvent Event(int id, params (string Key, string Text)[] s) =>
        new(id, s.Select(x => new KeyValuePair<string, string>(x.Key, x.Text)).ToList());

    [Test]
    public void AStartedEventOverridesItsKeysAndItsEndTakesThemOut()
    {
        var group = ServerStringGroup.CreateEmpty();
        var s = new CustomTriggerStrings();
        s.Attach(group, t => t);
        s.Apply(Msg(0, Event(581012, (K0, "Honest host\\nsays hello"), (K1, "Reverse quiz"))));
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo("Honest host\\nsays hello"));   // kept as sent: SetString does not unescape
        Assert.That(group.GetString($"${K1}$"), Is.EqualTo("Reverse quiz"));
        s.Apply(Removed(581012));
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo($"NO KEY : ${K0}$"));
        Assert.That(group.GetString($"${K1}$"), Is.EqualTo($"NO KEY : ${K1}$"));
    }

    [Test]
    public void TheTextIsReadThroughTheGameEventGroup()
    {
        var group = ServerStringGroup.CreateEmpty();
        var events = ServerStringGroup.CreateEmpty();
        events.SetString("ox_host", "Event host line");
        var s = new CustomTriggerStrings();
        s.Attach(group, t => events.GetString(t));
        s.Apply(Msg(0, Event(1, (K0, "$ox_host$"), (K1, "plain"))));
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo("Event host line"));
        Assert.That(group.GetString($"${K1}$"), Is.EqualTo("plain"));
    }

    [Test]
    public void EventsBeforeTheAttachAreAppliedAndClearTakesTheirKeysOut()
    {
        var s = new CustomTriggerStrings();
        s.Apply(Msg(0, Event(7, (K0, "early"))));
        var group = ServerStringGroup.CreateEmpty();
        s.Attach(group, t => t);
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo("early"));
        s.Clear();
        Assert.That(s.Held.Count, Is.Zero);
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo($"NO KEY : ${K0}$"));
    }

    [Test]
    public void AKeyTwoEventsSetIsTheLaterOnesAndTheFirstEndRemovesIt()
    {
        var group = ServerStringGroup.CreateEmpty();
        var s = new CustomTriggerStrings();
        s.Attach(group, t => t);
        s.Apply(Msg(0, Event(1, (K0, "first")), Event(2, (K0, "second"))));
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo("second"));       // SetAt: the last write wins
        s.Apply(Removed(1));
        Assert.That(group.GetString($"${K0}$"), Is.EqualTo($"NO KEY : ${K0}$"));   // RemoveString does not ask who set it
    }

    /// <summary>
    /// The whole list: the 7 keys the Maple2 server's rows name, in every trigger xml of the data set and in its trigger strings
    /// (KMS and GMS2: 7 of 7 in the file, all 7 shown by one trigger script). A started event's text replaces the file's for every
    /// key; its end gives the file's text back.
    /// </summary>
    [Test]
    [GameData]
    public void EveryKeyTheServerRowsNameReplacesTheFileTextWhileTheEventRuns()
    {
        string[] keys = { "0", "1", "6", "9", "11", "12", "13" };
        keys = keys.Select(k => "61000003_ME_003__MAIN__" + k).ToArray();
        using var data = new PackSet(DataSets.Dir());
        var group = GameTables.Shared(data, "en").TriggerStrings;
        var inFile = keys.Where(k => !group.GetString($"${k}$").StartsWith("NO KEY", StringComparison.Ordinal)).ToList();
        var used = new SortedSet<string>(StringComparer.Ordinal);
        int files = 0;
        foreach (var entry in data.List("Xml").Where(e => e.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase)))
        {
            var text = Encoding.UTF8.GetString(data.Read("Xml", entry));
            bool any = false;
            foreach (var k in keys)
                if (text.Contains($"${k}$", StringComparison.Ordinal)) { used.Add(k); any = true; }
            if (any) files++;
        }
        TestContext.WriteLine($"{DataSets.Name}: {inFile.Count}/7 keys in the trigger strings, {used.Count}/7 shown by {files} trigger files");
        // both data sets: every key is in the file and one trigger script (the reverse OX quiz host of map 61000003) shows all 7
        Assert.That(inFile, Is.EqualTo(keys));
        Assert.That(used, Is.EquivalentTo(keys));
        Assert.That(files, Is.EqualTo(1));
        var before = keys.ToDictionary(k => k, k => group.GetString($"${k}$"));
        var s = new CustomTriggerStrings();
        s.Attach(group, t => t);
        try
        {
            s.Apply(Msg(0, Event(581012, keys.Select(k => (k, "event " + k)).ToArray())));
            foreach (var k in keys) Assert.That(group.GetString($"${k}$"), Is.EqualTo("event " + k), k);
        }
        finally { s.Clear(); }
        foreach (var k in keys) Assert.That(group.GetString($"${k}$"), Is.EqualTo(before[k]), k);
    }
}
