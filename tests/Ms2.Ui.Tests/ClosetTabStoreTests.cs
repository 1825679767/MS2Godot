using System.IO;
using System.Text.RegularExpressions;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The closet's tabs for the game session (<see cref="ClosetTabStore"/>, UIClosetDialog's m_tabs in uiclosetdialog.cpp)
/// and where the game holds them.</summary>
public class ClosetTabStoreTests
{
    const int Key = ClosetDialogController.FirstKeyId;

    static WardrobeTab Tab(int index, int key = 0, string name = "t", bool item = true) =>
        new(index, 1, key, name, item ? new[] { new WardrobeSlot(51, 11400001, 8, 1) } : System.Array.Empty<WardrobeSlot>());

    /// <summary>RequestById (@0x140be1910) and SendApply (@0x140be0f50, uiclosetdialog.cpp:1490-1513): every refusal sends nothing.</summary>
    [Test]
    public void AShortcutPutsItsTabOnOrSendsNothing()
    {
        var s = new ClosetTabStore();
        s.Receive(Tab(0));
        s.Receive(Tab(1, Key + 2));
        s.Receive(Tab(2, Key + 3, item: false));
        var sent = new List<IOutPacket>();
        int notices = 0;
        bool Ask(int id, bool battle = false) => s.RequestById(id, battle, () => notices++, sent.Add);

        Assert.That(Ask(Key + 5), Is.False, "no tab has the id");
        Assert.That(Ask(0), Is.False, "id 0 is a tab without a shortcut");
        Assert.That(Ask(Key + 5, battle: true), Is.False);
        Assert.That(notices, Is.Zero, "no tab, no notice");
        Assert.That(Ask(Key + 3), Is.False, "a tab without items");
        Assert.That(Ask(Key + 3, battle: true), Is.False);
        Assert.That(notices, Is.EqualTo(1), "the battle state is asked before the items");
        Assert.That(Ask(Key + 2, battle: true), Is.False);
        Assert.That((notices, sent.Count), Is.EqualTo((2, 0)));

        Assert.That(Ask(Key + 2), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.ApplyTab(1, 1) }));
    }

    [Test]
    public void NamesFollowTheKeyIdAndTheServersTabReplacesItsIndex()
    {
        var s = new ClosetTabStore();
        s.Receive(Tab(4, Key, "four"));
        s.Receive(Tab(1, Key + 1, "one"));
        Assert.That(s.All.Select(t => t.Index), Is.EqualTo(new[] { 1, 4 }), "in index order");
        Assert.That((s.NameOf(Key), s.NameOf(Key + 1), s.NameOf(Key + 2)), Is.EqualTo(("four", "one", "")));
        s.Receive(Tab(4, 0, "new"));
        Assert.That((s.Find(0), s.NameOf(0)), Is.EqualTo(((ClosetTab)null, "")), "id 0 is no shortcut (FindTab, uiclosetdialog.cpp:1473)");
        Assert.That((s.Count, s.NameOf(Key), s.At(4).Name), Is.EqualTo((2, "", "new")));
    }

    [Test]
    public void TabsPastTheTableLimitAreDropped()
    {
        var s = new ClosetTabStore();
        s.Receive(Tab(0));
        s.Receive(Tab(7));
        s.Limit = 5;
        Assert.That(s.All.Select(t => t.Index), Is.EqualTo(new[] { 0 }));
        Assert.That(s.Receive(Tab(5)), Is.False);
        Assert.That(s.Receive(Tab(-1)), Is.False);
        Assert.That(s.Receive(Tab(4)), Is.True);
    }

    /// <summary>ResetTabs (@0x140be18a0) from the end of the game scene (uiscenegame.cpp:211-230): the next character starts empty.</summary>
    [Test]
    public void TheSessionResetEmptiesTheTabs()
    {
        var s = new ClosetTabStore { Limit = 5 };
        for (int cycle = 0; cycle < 2; cycle++)
        {
            Assert.That(s.Receive(Tab(0, Key, "mine")), Is.True);
            s.Clear();
            Assert.That((s.Count, s.NameOf(Key), s.At(0)), Is.EqualTo((0, "", (ClosetTab)null)));
        }
        Assert.That(Source("net", "LiveSession.SessionReset.cs"), Does.Contain("ClosetTabs.Clear()"));
    }

    /// <summary>UISceneGame::vfunc_49 (uiscenegame.cpp:211-230) runs at the return to character select too, which keeps the session:
    /// the server sends the next character's own tabs only, so one left there kept its name, shortcut and items.</summary>
    [Test]
    public void TheReturnToCharacterSelectEmptiesTheTabs()
    {
        string quit = Source("net", "LiveSession.Quit.cs").Replace("\r\n", "\n");
        var leave = Regex.Match(quit, @"void LeaveCharacter\(\)\n    \{\n(?<b>.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.That(leave.Success, "LiveSession.LeaveCharacter not found");
        Assert.That(leave.Groups["b"].Value, Does.Match(@"(?m)^\s+ClosetTabs\.Clear\(\);"));
    }

    /// <summary>The session holds the tabs, the HUD reads their names for its whole life, and the window works on the session's
    /// objects.</summary>
    [Test]
    public void TheGameKeepsTheTabsInTheSession()
    {
        Assert.That(Source("net", "LiveSession.Closet.cs"), Does.Match(@"readonly [\w.]*ClosetTabStore ClosetTabs = new\(\);"));
        string closet = Source("ui", "HudScene.Closet.cs");
        Assert.That(closet, Does.Contain("c.Store = live.ClosetTabs;"));
        Assert.That(closet, Does.Contain("ClosetTabName = live.ClosetTabs.NameOf;"));
        Assert.That(closet, Does.Not.Contain("ClosetTabName = null"), "closing the window keeps the names");
        Assert.That(Regex.Matches(Source("ui", "HudScene.cs"), @"^\s+WireClosetTabs\(\);", RegexOptions.Multiline), Has.Count.EqualTo(1));
    }

    /// <summary>The scene's shortcut row works without the window: the key route (keyboard and pad) asks for the closet's action
    /// and puts the session's tab on.</summary>
    [Test]
    public void TheKeyRouteAsksTheSessionsTabs()
    {
        string keys = Source("ui", "HudScene.FieldShortcuts.cs");
        int body = keys.IndexOf("bool FieldShortcutKeyId(int key)", System.StringComparison.Ordinal);
        Assert.That(body, Is.Positive);
        Assert.That(keys[body..keys.IndexOf("\n    }", body, System.StringComparison.Ordinal)], Does.Contain("FieldShortcuts.ClosetTabOfKey(hudModel.Keys, key, hudModel.IsFeatureEnabled)"));
        Assert.That(Source("ui", "HudScene.Closet.cs"), Does.Contain("live.ClosetTabs.RequestById(keyId, live.SelfInBattle,"));
    }

    static string Source(string folder, string file)
    {
        for (var d = new DirectoryInfo(System.AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return File.ReadAllText(Path.Combine(d.FullName, "game", folder, file));
        Assert.Ignore("source tree not found");
        return null!;
    }
}
