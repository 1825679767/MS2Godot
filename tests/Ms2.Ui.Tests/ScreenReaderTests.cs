using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The menu screen reader (<see cref="UiReader"/>, <see cref="ScreenReaderFocus"/>) on the pilot windows, each run by
/// its own ActionScript: the names, roles and reading order of their controls, and moving and pressing with the reader keys.</summary>
[NonParallelizable]
[DataFixture]
public class ScreenReaderTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static Dictionary<string, string> strings { get => stringsBySet.Value; set => stringsBySet.Value = value; }
    static readonly PerDataSet<Dictionary<string, string>> stringsBySet = new();

    static void Data()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
        var strs = new Dictionary<string, string>();
        using (var xr = System.Xml.XmlReader.Create(new MemoryStream(packs.Read("Xml", "string/en/korflash.xml"))))
            while (xr.Read())
                if (xr.NodeType == System.Xml.XmlNodeType.Element && xr.Name == "key" && xr.GetAttribute("id") is { } id && xr.GetAttribute("value") is { } v)
                    strs[id] = v.Replace("\\n", "\n");
        strings = strs;
    }

    // the game's movie translator (As3View reads korflash): a key it does not hold stays as it is
    static void Korflash(Player p)
    {
        var strs = strings;
        p.Translate = k => strs.TryGetValue(k, out var t) ? t : null;
    }

    static UiHost Open(UiController c, int w = 1280, int h = 720, int ticks = 30)
    {
        Data();
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = w; p.StageH = h;
        Korflash(p);
        var host = new UiHost(p, c, new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) });
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < ticks; i++) p.Tick();
        return host;
    }

    /// <summary>The reader's lines for a window: the intro, then each control as spoken.</summary>
    static (string Intro, List<ReaderItem> Items, UiReader Reader) Read(Player p, AsDisplayObject root = null)
    {
        var r = new UiReader(p);
        var items = new List<ReaderItem>();
        var intro = r.Read(root ?? p.Stage, items);
        Dump(intro, items.Select((it, i) => r.Describe(it, i, items.Count) + (it.Clipped ? " [clipped]" : "")).ToList());
        return (intro, items, r);
    }

    static void Dump(string intro, List<string> lines)
    {
        var name = TestContext.CurrentContext.Test.Name;
        var text = $"==== {name}\nintro: {intro}\n" + string.Concat(lines.Select(l => "  " + l + "\n"));
        TestContext.WriteLine(text);
        if (Environment.GetEnvironmentVariable("MS2_READER_DUMP") is { Length: > 0 } path) File.AppendAllText(path, text);
    }

    /// <summary>A string-table text as the reader speaks it (its first line, markup and spaces collapsed).</summary>
    static string T(string key)
    {
        Assert.That(strings.TryGetValue(key, out var v), Is.True, key + " missing from the string table");
        var line = HtmlText.Parse(v, true, '\n', literalNewLines: true).Text.Split('\n').Select(l => l.Trim()).First(l => l.Length > 0);
        return TtsSpeaker.PlainText(line);
    }

    /// <summary>The instance name of a control (a bare text field is named by its component).</summary>
    static string Who(ReaderItem it) => it.Target is AsTextField tf && tf.Parent is { } box && string.IsNullOrEmpty(tf.name) ? box.name : it.Target.name;

    static ReaderItem Find(List<ReaderItem> items, string instance)
    {
        var it = items.FirstOrDefault(i => Who(i) == instance || i.Target.Parent?.name == instance && i.Target is AsTextField);
        Assert.That(it, Is.Not.Null, instance + " not read: " + string.Join(", ", items.Select(Who)));
        return it;
    }

    /// <summary>Every control has a spoken name that is not a string key, an instance name or an object.</summary>
    static void AllNamed(string intro, List<ReaderItem> items)
    {
        Assert.That(items, Is.Not.Empty);
        foreach (var it in items)
        {
            Assert.That(it.Name, Is.Not.Empty, Who(it) + " has no name");
            Assert.That(it.Name, Does.Not.StartWith("$").And.Not.StartWith("m_").And.Not.Contain("[object").And.Not.Contain("undefined"), Who(it));
        }
        Assert.That(intro, Does.Not.Contain("$s_").And.Not.Contain("m_").And.Not.Contain("[object"));
    }

    static List<ReaderRole> Roles(List<ReaderItem> items) => items.Select(i => i.Role).ToList();

    [Test]
    [GameData]
    public void LoginReadsItsFields()
    {
        var h = Open(new LoginDialogController());
        var (intro, items, r) = Read(h.Player);
        AllNamed(intro, items);
        Assert.That(Roles(items), Is.EqualTo(new[] { ReaderRole.TextInput, ReaderRole.Button, ReaderRole.TextInput, ReaderRole.CheckBox, ReaderRole.Button, ReaderRole.Button }));
        Assert.That(Find(items, "m_login").Name, Is.EqualTo(T("$s_login_msg_login")));
        var pw = items[2];
        Assert.That(r.InputField(pw).displayAsPassword, Is.True, "the second field is the password");
        r.InputField(pw).text = "abc";
        Assert.That(r.Value(pw), Is.EqualTo("3 characters"), "a password is read as its length");
    }

    [Test]
    [GameData]
    public void CharacterSelectReadsItsButtons()
    {
        var c = new CharacterListController();
        c.Characters.Add(new LobbyCharacterRow("Ari", 1, 10, "Lv. 1", "", "2026/11/18", "Tria", "1"));
        var h = Open(c, 1920, 1080, 60);
        var (intro, items, r) = Read(h.Player);
        AllNamed(intro, items);
        Assert.That(items[0].Role, Is.EqualTo(ReaderRole.ListItem));
        Assert.That(items[0].Name, Does.StartWith("Ari, ").And.Contain("Lv. 1").And.Contain("Tria"), "a row reads its character");
        Assert.That(r.Checked(items[0]), Is.True, "the chosen character's row is selected");
        Assert.That(items.Count(i => i.Role == ReaderRole.ListItem), Is.GreaterThan(1), "the empty slots are rows too");
        // the row's own buttons say which row they act on
        foreach (var b in items.Skip(1).TakeWhile(i => i.Role == ReaderRole.Button))
            Assert.That(b.Name, Does.StartWith("Ari: "));
        Assert.That(Find(items, "m_serverlist").Name, Is.EqualTo(T("$s_charselect_select_server")));
    }

    [Test]
    [GameData]
    public void GameMenuReadsItsIcons()
    {
        Data();
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        var c = new GameMenuController { Table = GameMenuTable.Load(packs, model.IsFeatureEnabled) };
        var h = Open(c);
        var (intro, items, _) = Read(h.Player);
        AllNamed(intro, items);
        Assert.That(items.Count, Is.GreaterThanOrEqualTo(8));
        Assert.That(items.All(i => i.Role == ReaderRole.Button), Is.True);
        // each icon is named by its own caption or tooltip, so no two read the same
        Assert.That(items.Select(i => i.Name).Distinct().Count(), Is.EqualTo(items.Count), string.Join(", ", items.Select(i => i.Name)));
    }

    [Test]
    [GameData]
    public void SystemMenuReadsItsButtons()
    {
        var h = Open(new SystemMenuController { MapType = 0, ChannelWord = "Ch.", CurrentChannel = 1, Channels = new[] { new ChannelRow(1) } }, ticks: 10);
        var (intro, items, _) = Read(h.Player);
        AllNamed(intro, items);
        Assert.That(intro, Is.Not.Empty, "the menu's title");
        Assert.That(items.Count, Is.GreaterThanOrEqualTo(5));
        Assert.That(items.All(i => i.Role == ReaderRole.Button), Is.True);
        Assert.That(items.Select(i => i.Name).Distinct().Count(), Is.EqualTo(items.Count));
        // top to bottom
        for (int i = 1; i < items.Count; i++) Assert.That(items[i].Bounds.Y, Is.GreaterThanOrEqualTo(items[i - 1].Bounds.Y));
    }

    [Test]
    [GameData]
    public void OptionsReadEveryTab([Values(1, 2, 3, 4, 5, 6, 7, 8)] int tab)
    {
        Data();
        var (h, _) = GameOptionTests.Load(tab);
        Korflash(h.Player);
        var (intro, items, r) = Read(h.Player);
        AllNamed(intro, items);
        Assert.That(intro, Does.StartWith(T("$s_gameoption_title")));
        Assert.That(items.Count(i => i.Role == ReaderRole.Tab), Is.GreaterThanOrEqualTo(5));
        Assert.That(items.Count(i => i.Role == ReaderRole.Tab && r.Checked(i) == true), Is.InRange(1, 2), "the open tab (and its sub tab)");
        Assert.That(items[0].Name, Is.EqualTo(T("$s_common_close")), "the title bar's close cross");
        foreach (var s in items.Where(i => i.Role == ReaderRole.Slider))
        {
            var range = r.Range(s).Value;
            Assert.That(range.Max, Is.GreaterThan(range.Min), s.Name);
            Assert.That(range.Value, Is.InRange(range.Min, range.Max), s.Name);
        }
        var named = items.Where(i => i.Role is ReaderRole.CheckBox or ReaderRole.Slider or ReaderRole.DropDown).Select(i => i.Name).ToList();
        Assert.That(named.Distinct().Count(), Is.EqualTo(named.Count), "each setting has its own name: " + string.Join(", ", named));
        // a list scrolled out of its frame is read but skipped by next / previous; the frame's buttons stay last
        Assert.That(items.Last().Role, Is.EqualTo(ReaderRole.Button));
        Assert.That(items.Last().Clipped, Is.False);
    }

    [Test]
    [GameData]
    public void MessageBoxReadsItsTextAndButtons()
    {
        Data();
        var common = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = new GameStrings(packs, "en").Common();
        try
        {
            var c = new MessageBoxController();
            var h = Open(c, ticks: 10);
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = c;
            var box = MessageBoxQueue.Create(0x1a, "Do you want to leave?", null, "");
            box.SetButtonPreset(1);
            box.SetCheckbox0("Don't ask again", false);
            MessageBoxQueue.Show(box);
            for (int i = 0; i < 30; i++) h.Player.Tick();
            var (intro, items, r) = Read(h.Player);
            AllNamed(intro, items);
            Assert.That(intro, Does.Contain("Do you want to leave?"), "the message is the window's intro");
            Assert.That(Roles(items), Is.EqualTo(new[] { ReaderRole.CheckBox, ReaderRole.Button, ReaderRole.Button }));
            Assert.That(items[0].Name, Is.EqualTo("Don't ask again"));
            Assert.That(r.Checked(items[0]), Is.False);
        }
        finally
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = null;
            MessageBoxData.CommonByKey = common;
        }
    }

    static (UiHost, Player) Talk()
    {
        Data();
        var (h, _, p, _) = TalkCinematicTests.Load(new TalkCinematicController.TalkContent
        {
            Script = "Welcome to Tria. How may I help you?",
            Distractors = { ("Sell me on this Tria business.", true), ("Hey there.", true) },
        }, 9);
        Korflash(p);
        // the window fades in
        for (int i = 0; i < 60; i++) p.Tick();
        return (h, p);
    }

    [Test]
    [GameData]
    public void TalkReadsTheScriptAndChoices()
    {
        var (_, p) = Talk();
        var (intro, items, _) = Read(p);
        AllNamed(intro, items);
        Assert.That(intro, Does.EndWith("Welcome to Tria. How may I help you?"), "the npc's name, then the script");
        Assert.That(intro.Length, Is.GreaterThan("Welcome to Tria. How may I help you?".Length), "the npc's name comes first");
        Assert.That(Roles(items), Is.EqualTo(new[] { ReaderRole.RadioButton, ReaderRole.RadioButton, ReaderRole.Button, ReaderRole.Button }));
        Assert.That(items[0].Name, Is.EqualTo("Sell me on this Tria business."));
        Assert.That(items[1].Name, Is.EqualTo("Hey there."));
        Assert.That(items[2].Name, Is.Not.EqualTo(items[3].Name), "close and next");
    }

    // ---- focus -------------------------------------------------------------------------------------------------------------

    static ScreenReaderFocus Focus(Player p, List<(string Text, bool Cut)> said)
    {
        var f = new ScreenReaderFocus { Speak = (t, cut) => said.Add((t, cut)) };
        f.Open(new UiReader(p), p.Stage);
        return f;
    }

    static void MoveTo(ScreenReaderFocus f, string name)
    {
        for (int i = 0; i < f.Items.Count && f.Current?.Name != name; i++) f.Key(ReaderKey.Next);
        Assert.That(f.Current?.Name, Is.EqualTo(name));
    }

    [Test]
    [GameData]
    public void FocusOpensOnTheIntroAndTheFirstControl()
    {
        var (_, p) = Talk();
        var said = new List<(string, bool)>();
        var f = Focus(p, said);
        Assert.That(f.Current, Is.SameAs(f.Items[0]));
        Assert.That(said, Has.Count.EqualTo(1));
        Assert.That(said[0].Item1, Does.StartWith(f.Intro + ". " + f.Items[0].Name));
        Assert.That(said[0].Item2, Is.True, "a new window cuts off what was being read");
        f.Key(ReaderKey.Previous);
        Assert.That(f.Current, Is.SameAs(f.Items[^1]), "previous from the first control wraps to the last");
        f.Key(ReaderKey.Next);
        Assert.That(f.Current, Is.SameAs(f.Items[0]));
        f.Key(ReaderKey.Repeat);
        Assert.That(said[^1].Item1, Does.StartWith(f.Intro));
    }

    [Test]
    [GameData]
    public void NextSkipsControlsScrolledOutOfTheirFrame()
    {
        Data();
        var (h, _) = GameOptionTests.Load(7);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        Assert.That(f.Items.Any(i => i.Clipped), Is.True, "the sound list is longer than its frame");
        var seen = new List<ReaderItem>();
        for (int i = 0; i < f.Items.Count; i++) { f.Key(ReaderKey.Next); seen.Add(f.Current); }
        Assert.That(seen.Any(i => i.Clipped), Is.False);
        Assert.That(seen.Distinct().Count(), Is.EqualTo(f.Items.Count(i => !i.Clipped)), "every control in view is reached");
        for (int i = 0; i < f.Items.Count; i++) { f.Key(ReaderKey.Previous); Assert.That(f.Current.Clipped, Is.False); }
    }

    [Test]
    [GameData]
    public void SliderStepsChangeTheSetting()
    {
        Data();
        var (h, host) = GameOptionTests.Load(7);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        var slider = Find(f.Items.ToList(), "m_mainSoundStep");
        var apply = f.Items[^2];
        Assert.That(f.Reader.Enabled(apply), Is.False, "nothing to apply yet");
        MoveTo(f, slider.Name);
        var before = f.Reader.Range(slider).Value;
        Assert.That(before.Value, Is.LessThan(before.Max), "room to step up");
        Assert.That(f.Key(ReaderKey.Increase), Is.True);
        var after = f.Reader.Range(slider).Value;
        Assert.That(after.Value, Is.EqualTo(before.Value + before.Step));
        Assert.That(said[^1].Item1, Is.EqualTo(f.Reader.Value(slider)), "the new value is read");
        for (int i = 0; i < 3; i++) { host.Dialog.Update(); h.Player.Tick(); }
        Assert.That(f.Reader.Enabled(apply), Is.True, "the movie took the change (its Apply button lights)");
        // the reader presses Apply and the stored option has the new volume
        MoveTo(f, apply.Name);
        Assert.That(f.Key(ReaderKey.Activate), Is.True);
        for (int i = 0; i < 3; i++) { host.Dialog.Update(); h.Player.Tick(); }
        Assert.That(host.Opt.SoundOption.MainSoundStep, Is.EqualTo((int)after.Value));
    }

    [Test]
    [GameData]
    public void PressingACheckBoxReadsItsNewState()
    {
        Data();
        var (h, host) = GameOptionTests.Load(2);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        var box = f.Items.First(i => i.Role == ReaderRole.CheckBox && !i.Clipped);
        MoveTo(f, box.Name);
        var was = f.Reader.Checked(box).Value;
        said.Clear();
        Assert.That(f.Key(ReaderKey.Activate), Is.True);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(f.Reader.Checked(box), Is.EqualTo(!was), "the press reached the check box");
        // the poll sees the movie changed and reads the window again
        for (int i = 0; i < ScreenReaderFocus.PollFrames; i++) f.Tick();
        Assert.That(said, Has.Count.EqualTo(1));
        Assert.That(said[0].Item1, Does.Contain(was ? ", not checked" : ", checked"));
        Assert.That(f.Current, Is.SameAs(box), "the focus stays on the pressed control");
    }

    [Test]
    [GameData]
    public void AnUnchangedWindowIsNotReadAgain()
    {
        var (_, p) = Talk();
        var said = new List<(string, bool)>();
        var f = Focus(p, said);
        // nothing changed: the poll reads nothing and allocates nothing
        for (int i = 0; i < ScreenReaderFocus.PollFrames * 2; i++) f.Tick();
        said.Clear();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < ScreenReaderFocus.PollFrames * 20; i++) f.Tick();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - bytes, Is.Zero, "an unchanged window costs no allocation");
        Assert.That(said, Is.Empty);
    }
}
