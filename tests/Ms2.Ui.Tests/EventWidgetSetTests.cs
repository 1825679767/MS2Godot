using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIEventWidgetDialog::FUN_140c59350 at every field entry (CUIService::FUN_141ad9e50(0x620001d), uiservice.cpp:777) over the
/// burning widget: a field entry opens the kinds not open whose event is on (<see cref="EventWidgetSet.ToOpen"/>), so an event
/// that starts in a field shows its widget at the next entry. The HUD used to decide this once, when it was built, so a burning
/// event added afterwards never opened its widget; the call site test fails on that code.
/// </summary>
[DataFixture]
public class EventWidgetSetTests
{
    const long Me = BurningLevelupTests.Me;

    [Test]
    [GameData]
    public void EachFieldEntryOpensTheWidgetsNotOpenWhoseEventIsOn()
    {
        var model = new UiModel(GameTables.Shared(TestData.Packs(DataSets.Dir()), "en")) { HasLocalPlayer = true };
        var events = new BurningLevelupEvents();
        var values = BurningLevelupTests.Values();
        var open = new HashSet<Type>();
        BurningEventWidgetController Candidate() =>
            new(model) { Events = events, Values = () => values, CharacterId = () => Me, SendClaim = _ => { } };
        List<EventWidgetController> Entry()
        {
            var opened = EventWidgetSet.ToOpen(new EventWidgetController[] { Candidate() }, open.Contains);
            foreach (var c in opened) open.Add(c.GetType());
            return opened;
        }

        Assert.That(Entry(), Is.Empty, "entry 1: no event");

        // the event arrives in the field and the value picks this character (GameEvent kind 1, GameEventUserValue)
        events.Apply(BurningLevelupTests.Msg(1, BurningLevelupTests.Event(1, 101)));
        values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(2000, 101, Me.ToString(), BurningLevelupTests.Now + 100) }));
        var second = Entry();
        Assert.That(second.Select(c => c.GetType()), Is.EqualTo(new[] { typeof(BurningEventWidgetController) }), "entry 2: the event is on");

        Assert.That(Entry(), Is.Empty, "entry 3: the widget is open, no second one");

        open.Remove(typeof(BurningEventWidgetController));     // Unloaded: the widget closed
        Assert.That(Entry(), Has.Count.EqualTo(1), "entry 4: it opens again");

        open.Clear();
        values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(0x7d2, 101, "1", BurningLevelupTests.Now + 100) }));
        Assert.That(Entry(), Is.Empty, "the reward taken: the event's widget stays closed");
    }
}

/// <summary>The HUD's field entry (WorldLoadComplete) runs the event widget open, and that open goes through
/// <see cref="EventWidgetSet.ToOpen"/>.</summary>
public class EventWidgetFieldEntrySiteTests
{
    static string Body(string src, string signature)
    {
        int at = src.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), signature);
        int open = src.IndexOf('{', at), depth = 0;
        for (int i = open; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}' && --depth == 0) return src[open..(i + 1)];
        }
        Assert.Fail("no body for " + signature);
        return null;
    }

    [Test]
    public void TheFieldEntryOpensTheEventWidgets()
    {
        string root = null;
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null && root == null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) root = d.FullName;
        Assert.That(root, Is.Not.Null, "MS2Godot.sln");
        string hud = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.cs"));
        Assert.That(Body(hud, "void WorldLoadComplete()"), Does.Contain("OpenEventWidgets();"), "uiservice.cpp:777 at every field entry");
        Assert.That(Body(hud, "void OpenEventWidgets()"), Does.Contain("EventWidgetSet.ToOpen("));
    }
}
