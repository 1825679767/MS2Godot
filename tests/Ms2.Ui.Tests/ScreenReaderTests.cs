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
        using (var xr = System.Xml.XmlReader.Create(new MemoryStream(packs.Read("Xml", $"string/{Ms2.Formats.World.GameStrings.Folder(packs, "en")}/korflash.xml"))))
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
        c.Characters.Add(new LobbyCharacterRow("Hero", 1, 10, "Lv. 1", "", "2026/11/18", "Tria", "1"));
        var h = Open(c, 1920, 1080, 60);
        var (intro, items, r) = Read(h.Player);
        AllNamed(intro, items);
        Assert.That(items[0].Role, Is.EqualTo(ReaderRole.ListItem));
        Assert.That(items[0].Name, Does.StartWith("Hero, ").And.Contain("Lv. 1").And.Contain("Tria"), "a row reads its character");
        Assert.That(r.Checked(items[0]), Is.True, "the chosen character's row is selected");
        Assert.That(items.Count(i => i.Role == ReaderRole.ListItem), Is.GreaterThan(1), "the empty slots are rows too");
        // the row's own buttons say which row they act on
        foreach (var b in items.Skip(1).TakeWhile(i => i.Role == ReaderRole.Button))
            Assert.That(b.Name, Does.StartWith("Hero: "));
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
        // a list longer than its frame is read whole (the rows below are scrolled to); the frame's buttons stay last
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

    // out of a text field the keyboard keys are the field's: the pad steps
    static void PadTo(ScreenReaderFocus f, ReaderItem to)
    {
        for (int i = 0; i < f.Items.Count && f.Current != to; i++) f.Key(ReaderKey.Next, from: KeyFrom.Pad);
        Assert.That(f.Current, Is.SameAs(to));
    }

    /// <summary>A movie text as the reader speaks it: translated by the string table, its first line.</summary>
    static string Spoken(Player p, string raw)
    {
        var t = raw.StartsWith('$') ? p.Translate?.Invoke(raw) ?? raw : raw;
        var line = HtmlText.Parse(t, true, '\n', literalNewLines: true).Text.Split('\n', '\r').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return TtsSpeaker.PlainText(line);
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
    public void NextScrollsARowIntoView()
    {
        Data();
        var (h, _) = GameOptionTests.Load(7);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        int first = f.Items.ToList().FindIndex(i => i.Clipped);
        Assert.That(first, Is.GreaterThan(0), "the sound list is longer than its frame");
        var row = f.Items[first];
        var clip = row.Clip;
        Assert.That(clip.IsEmpty, Is.False, "the frame it lies outside of");
        MoveTo(f, f.Items[first - 1].Name);
        int items = f.ItemsVersion;
        Assert.That(f.Key(ReaderKey.Next), Is.True);
        Assert.That(f.Current.Target, Is.SameAs(row.Target), "the next row, not the frame's buttons");
        Assert.That(f.Current.Clipped, Is.False, "scrolled into its frame");
        var b = row.Target.GetBounds(null);
        Assert.That(clip.Contains(b.X + b.W / 2, b.Y + b.H / 2), Is.True, "it is shown now");
        Assert.That(f.ItemsVersion, Is.GreaterThan(items), "the window was read again");
        Assert.That(said[^1].Item1, Does.StartWith(f.Current.Name));
        // and back up: the rows above scroll back in
        for (int i = 0; i < f.Items.Count; i++) { f.Key(ReaderKey.Previous); Assert.That(f.Current.Clipped, Is.False, f.Current.Name); }
    }

    [Test]
    [GameData]
    public void NextVisitsEveryRowOfATab([Values(1, 2, 3, 4, 5, 6, 7, 8)] int tab)
    {
        Data();
        var (h, _) = GameOptionTests.Load(tab);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        var all = f.Items.Select(i => i.Target).ToList();
        var names = f.Items.Select(i => i.Name).ToList();
        var seen = new HashSet<AsInteractiveObject>();
        for (int i = 0; i < all.Count; i++)
        {
            Assert.That(f.Key(ReaderKey.Next), Is.True);
            Assert.That(f.Current.Clipped, Is.False, f.Current.Name + " is focused while scrolled out");
            seen.Add(f.Current.Target);
        }
        var missed = all.Select((t, i) => (t, i)).Where(x => !seen.Contains(x.t)).Select(x => names[x.i]).ToList();
        Assert.That(missed, Is.Empty, "every row is reached");
        Assert.That(seen.Count, Is.EqualTo(all.Count));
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

    // ---- text fields keep their keys ---------------------------------------------------------------------------------------

    [Test]
    [GameData]
    public void AClickedFieldKeepsItsKeysAndTheReaderFollows()
    {
        var h = Open(new LoginDialogController());
        var p = h.Player;
        var said = new List<(string, bool)>();
        var f = Focus(p, said);
        var lockButton = f.Items[1];
        var password = f.Items[2];
        PadTo(f, lockButton);
        // the user clicks into the password field: the movie's text focus is there
        var pw = f.Reader.InputField(password);
        var b = pw.GetBounds(null);
        p.Click(b.X + b.W / 2, b.Y + b.H / 2);
        p.Tick();   // the component hands the text focus to its inner field on the next frame
        Assert.That(p.Focus, Is.SameAs(pw), "the click focused the field");
        foreach (var k in new[] { ReaderKey.Activate, ReaderKey.Next, ReaderKey.Previous, ReaderKey.Increase, ReaderKey.Decrease })
            Assert.That(f.Key(k, typing: true), Is.False, k + " goes to the field");
        Assert.That(f.Current, Is.SameAs(password), "the reader follows the click");
        Assert.That(p.Focus, Is.SameAs(pw), "the field keeps the text focus");
        Assert.That(said.Any(l => l.Item1.StartsWith(password.Name)), Is.True, "the field is read as the reader moves there");
        Assert.That(f.Key(ReaderKey.Repeat, typing: true), Is.True, "Repeat stays the reader's");
        // a pad still moves the reader out of the field
        Assert.That(f.Key(ReaderKey.Next, typing: true, from: KeyFrom.Pad), Is.True);
        Assert.That(f.Current, Is.Not.SameAs(password));
        Assert.That(p.Focus, Is.Not.SameAs(pw), "leaving the field drops its text focus");
    }

    [Test]
    [GameData]
    public void AnotherFieldTypingTakesNoReaderKeys()
    {
        var h = Open(new LoginDialogController());
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        PadTo(f, f.Items[1]);
        Assert.That(h.Player.Focus, Is.Null, "no movie field has the keyboard");
        var at = f.Current;
        said.Clear();
        // the chat line (a field outside the window) has the keyboard
        foreach (var k in new[] { ReaderKey.Activate, ReaderKey.Next, ReaderKey.Previous, ReaderKey.Increase, ReaderKey.Decrease, ReaderKey.Repeat })
            Assert.That(f.Key(k, typing: true), Is.False, k + " goes to the field");
        Assert.That(f.Current, Is.SameAs(at));
        Assert.That(said, Is.Empty);
    }

    [Test]
    [GameData]
    public void TabInAFieldFollowsTheMoviesOwnOrder()
    {
        var login = new LoginDialogController();
        var h = Open(login);
        var p = h.Player;
        var said = new List<(string, bool)>();
        var f = Focus(p, said);
        var id = f.Items[0];
        Assert.That(f.Current, Is.SameAs(id));
        Assert.That(p.Focus, Is.SameAs(f.Reader.InputField(id)), "the first field takes the text focus");
        // Tab is the window's (the game sends it to the movie's onTabKey): its own field order, the id, then the password
        Assert.That(f.Key(ReaderKey.Next, typing: true, from: KeyFrom.Tab), Is.False);
        login.TabKey();
        for (int i = 0; i < 3; i++) { p.Tick(); f.Tick(); }
        Assert.That(f.Current, Is.Not.SameAs(id), "the reader moved with the movie's Tab");
        Assert.That(f.Current.Role, Is.EqualTo(ReaderRole.TextInput), "the movie's Tab goes to the password field");
        Assert.That(p.Focus, Is.SameAs(f.Reader.InputField(f.Current)));
        // a Tab the movie does not take: the reader moves on by itself
        var was = f.Current;
        Assert.That(f.Key(ReaderKey.Next, typing: true, from: KeyFrom.Tab), Is.False);
        for (int i = 0; i < 3; i++) f.Tick();
        Assert.That(f.Current, Is.Not.SameAs(was));
    }

    [Test]
    public void PadButtonsAreReaderKeys()
    {
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.DpadDown), Is.EqualTo(ReaderKey.Next));
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.DpadUp), Is.EqualTo(ReaderKey.Previous));
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.DpadRight), Is.EqualTo(ReaderKey.Increase));
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.DpadLeft), Is.EqualTo(ReaderKey.Decrease));
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.South), Is.EqualTo(ReaderKey.Activate));
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.North), Is.EqualTo(ReaderKey.Repeat));
        Assert.That(ScreenReaderFocus.OfPad(GamePadKeys.L1), Is.Null);
    }

    [Test]
    [GameData]
    public void InTheFieldANoticeLeavesTheMovementKeys()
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
            var ask = MessageBoxQueue.Create(0x1a, "Do you want to leave?", null, "");
            ask.SetButtonPreset(1);
            MessageBoxQueue.Show(ask);
            for (int i = 0; i < 30; i++) h.Player.Tick();
            Assert.That(ScreenReaderFocus.MoveKeysStayInGame(c, inField: true, engaged: false), Is.False, "a box waiting for an answer takes the keys");
            var f = new ScreenReaderFocus();
            Assert.That(f.PadKeyFor(GamePadKeys.North, c, inField: true, engaged: false), Is.EqualTo(ReaderKey.Repeat), "the pad reads a box waiting for an answer");
            c.CloseBox();
            MessageBoxQueue.Clear(0);
            var notice = MessageBoxQueue.Create(0, "A notice beside play", null, "");
            notice.Modaless = true;
            MessageBoxQueue.Show(notice);
            for (int i = 0; i < 30; i++) h.Player.Tick();
            Assert.That(ScreenReaderFocus.MoveKeysStayInGame(c, inField: true, engaged: false), Is.True, "a notice leaves them to the character");
            foreach (var b in new[] { GamePadKeys.North, GamePadKeys.South, GamePadKeys.DpadDown, GamePadKeys.DpadLeft })
                Assert.That(f.PadKeyFor(b, c, inField: true, engaged: false), Is.Null, b + ": a notice leaves the pad to the character");
            Assert.That(f.PadKeyFor(GamePadKeys.North, c, inField: true, engaged: true), Is.EqualTo(ReaderKey.Repeat), "stepped in");
            Assert.That(ScreenReaderFocus.MoveKeysStayInGame(c, inField: true, engaged: true), Is.False, "stepped in by Ctrl+Tab");
            Assert.That(ScreenReaderFocus.MoveKeysStayInGame(c, inField: false, engaged: false), Is.False, "out of the field nothing moves");
        }
        finally
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = null;
            MessageBoxData.CommonByKey = common;
        }
    }

    [Test]
    [GameData]
    public void SpaceInTalkTurnsThePageUnlessOnAChoice()
    {
        var (h, p) = Talk();
        var f = Focus(p, new List<(string, bool)>());
        var talk = (TalkCinematicController)h.Controller;
        Assert.That(f.Current.Role, Is.EqualTo(ReaderRole.RadioButton));
        Assert.That(f.SpaceIsTheMovies(talk), Is.False, "on a choice Space picks it");
        Assert.That(f.PadKeyFor(GamePadKeys.South, talk, inField: true, engaged: false), Is.EqualTo(ReaderKey.Activate), "on a choice the pad's A picks it");
        while (f.Current.Role == ReaderRole.RadioButton) f.Key(ReaderKey.Next);
        Assert.That(f.SpaceIsTheMovies(talk), Is.True, "elsewhere Space is the movie's next page");
        Assert.That(f.PadKeyFor(GamePadKeys.South, talk, inField: true, engaged: false), Is.Null, "and so is the pad's A");
        Assert.That(f.PadKeyFor(GamePadKeys.DpadDown, talk, inField: true, engaged: false), Is.EqualTo(ReaderKey.Next), "the D-pad still moves the reader");
        Assert.That(f.SpaceIsTheMovies(new MessageBoxController()), Is.False, "only talk");
    }

    // ---- the window moves, changes, is idle --------------------------------------------------------------------------------

    [Test]
    [GameData]
    public void PressingAfterTheWindowMovedHitsTheControl()
    {
        Data();
        var (h, host) = GameOptionTests.Load(2);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        var box = f.Items.First(i => i.Role == ReaderRole.CheckBox && !i.Clipped);
        MoveTo(f, box.Name);
        AsDisplayObject top = box.Target;
        while (top.Parent != null && !ReferenceEquals(top.Parent, h.Player.Stage)) top = top.Parent;
        // dragged by its title bar
        top.x += 300; top.y += 120;
        for (int i = 0; i < 3; i++) { host.Dialog.Update(); h.Player.Tick(); }
        var was = f.Reader.Checked(box).Value;
        Assert.That(f.Key(ReaderKey.Activate), Is.True);
        for (int i = 0; i < 3; i++) { host.Dialog.Update(); h.Player.Tick(); }
        Assert.That(f.Reader.Checked(box), Is.EqualTo(!was), "the press found the moved check box");
        // the poll takes the new places (the accessibility tree's bounds)
        for (int i = 0; i < ScreenReaderFocus.PollFrames; i++) f.Tick();
        var live = box.Target.GetBounds(null);
        Assert.That(f.Current.Bounds.X, Is.EqualTo(live.X).Within(0.5));
        Assert.That(f.Current.Bounds.Y, Is.EqualTo(live.Y).Within(0.5));
    }

    [Test]
    [GameData]
    public void TheFocusedControlShowsItsHoverLook()
    {
        Data();
        var (h, _) = GameOptionTests.Load(2);
        Korflash(h.Player);
        var p = h.Player;
        var said = new List<(string, bool)>();
        var f = Focus(p, said);
        var box = f.Items.First(i => i.Role == ReaderRole.CheckBox && !i.Clipped);
        MoveTo(f, box.Name);
        AsDisplayObject under = p.MouseTarget(p.MouseX, p.MouseY);
        while (under != null && !ReferenceEquals(under, box.Target)) under = under.Parent;
        Assert.That(under, Is.SameAs(box.Target), "the mouse is over the focused control");
        // the window is left: the mouse leaves the control (no hover look stays behind)
        f.Close();
        under = p.MouseTarget(p.MouseX, p.MouseY);
        while (under != null && !ReferenceEquals(under, box.Target)) under = under.Parent;
        Assert.That(under, Is.Null);
    }

    [Test]
    [GameData]
    public void PressingATabKeepsTheFocusOnIt()
    {
        Data();
        var (h, host) = GameOptionTests.Load(1);
        Korflash(h.Player);
        var said = new List<(string, bool)>();
        var f = Focus(h.Player, said);
        var tab = f.Items.Last(i => i.Role == ReaderRole.Tab && f.Reader.Checked(i) == false);
        MoveTo(f, tab.Name);
        int items = f.ItemsVersion;
        Assert.That(f.Key(ReaderKey.Activate), Is.True);
        for (int i = 0; i < 3; i++) { host.Dialog.Update(); h.Player.Tick(); }
        for (int i = 0; i < ScreenReaderFocus.PollFrames; i++) f.Tick();
        Assert.That(f.ItemsVersion, Is.GreaterThan(items), "the tab's page is read");
        Assert.That(f.Current.Target, Is.SameAs(tab.Target), "the focus stays on the pressed tab");
        Assert.That(f.Reader.Checked(f.Current), Is.True);
    }

    [Test]
    [GameData]
    public void TheFirstFocusSkipsADisabledControl()
    {
        Data();
        var (h, _) = GameOptionTests.Load(7);
        Korflash(h.Player);
        var p = h.Player;
        var r = new UiReader(p);
        var items = new List<ReaderItem>();
        r.Read(p.Stage, items);
        var first = items[0];
        if (first.Target is AsSimpleButton sb) sb.enabled = false;
        else p.RT.SetProperty(first.Target, Name.Public("enabled"), false);
        Assert.That(r.Enabled(first), Is.False);
        var f = Focus(p, new List<(string, bool)>());
        Assert.That(f.Current.Target, Is.Not.SameAs(first.Target));
        Assert.That(f.Reader.Enabled(f.Current), Is.True);
    }

    // a plain SimpleButton (no readable window has one) added on top of the window, drawn 40x40 at x, y
    static AsSimpleButton PlainButton(Player p, double x, double y)
    {
        var face = (AsSprite)p.RT.GetClass("flash.display.Sprite").Construct();
        face.graphics.beginFill(0xffffff); face.graphics.drawRect(0, 0, 40, 40);
        var b = (AsSimpleButton)p.RT.GetClass("flash.display.SimpleButton").Construct();
        b.upState = face; b.hitTestState = face;
        b.x = x; b.y = y;
        p.Stage.addChild(b);
        return b;
    }

    /// <summary>A listener that counts its calls (a click the movie saw).</summary>
    sealed class Counter : AsFunction
    {
        public int Calls;
        public Counter(Runtime rt) { Init(rt.FunctionClass); }
        public override object Call(object self, object[] args) { Calls++; return null; }
    }

    [Test]
    [GameData]
    public void APlainButtonReadsItsEnabledState()
    {
        var (_, p) = Talk();
        var sb = PlainButton(p, 4, 4);
        var r = new UiReader(p);
        var items = new List<ReaderItem>();
        r.Read(p.Stage, items);
        var it = items.Single(i => ReferenceEquals(i.Target, sb));
        Assert.That(it.Role, Is.EqualTo(ReaderRole.Button));
        Assert.That(r.Enabled(it), Is.True);
        sb.enabled = false;
        Assert.That(r.Enabled(it), Is.False, "enabled off");
        sb.enabled = true;
        sb.mouseEnabled = false;
        Assert.That(r.Enabled(it), Is.False, "mouseEnabled off");
    }

    [Test]
    [GameData]
    public void ADisabledControlIsNotPressed()
    {
        var (_, p) = Talk();
        var sb = PlainButton(p, 4, 4);
        var clicks = new Counter(p.RT);
        sb.addEventListener("click", clicks);
        sb.enabled = false;
        var said = new List<(string Text, bool Cut)>();
        var f = Focus(p, said);
        for (int i = 0; i < f.Items.Count && !ReferenceEquals(f.Current?.Target, sb); i++) f.Key(ReaderKey.Previous);
        Assert.That(f.Current?.Target, Is.SameAs(sb));
        var line = said[^1];
        int count = said.Count;
        Assert.That(f.Key(ReaderKey.Activate), Is.True, "the key is the reader's");
        p.Tick();
        Assert.That(clicks.Calls, Is.Zero, "the movie saw no click");
        Assert.That(said.Count, Is.EqualTo(count + 1), "read once more");
        Assert.That(said[^1], Is.EqualTo((line.Text, true)), "the control is read again (it says it is disabled)");
        // the same control enabled is pressed: the listener sees it
        sb.enabled = true;
        Assert.That(f.Key(ReaderKey.Activate), Is.True);
        p.Tick();
        Assert.That(clicks.Calls, Is.EqualTo(1), "an enabled control is clicked");
    }

    // the window's static texts (not inside any control): what Beside may name a control from
    static IEnumerable<AsTextField> FreeTexts(AsDisplayObject o, IReadOnlyList<ReaderItem> items)
    {
        if (!o.IsVisible || items.Any(i => ReferenceEquals(i.Target, o))) yield break;
        if (o is AsTextField tf) { yield return tf; yield break; }
        if (o is AsContainer c) foreach (var k in c.Children) if (k != null) foreach (var t in FreeTexts(k, items)) yield return t;
    }

    [Test]
    [GameData]
    public void ASliderIsNamedByTheTextBesideIt()
    {
        Data();
        var (h, _) = GameOptionTests.Load(7);
        Korflash(h.Player);
        var (_, items, _) = Read(h.Player);
        var slider = Find(items, "m_mainSoundStep");
        Assert.That(slider.Role, Is.EqualTo(ReaderRole.Slider));
        var texts = FreeTexts(h.Player.Stage, items).Select(t => Spoken(h.Player, t.text)).ToList();
        Assert.That(texts, Does.Contain(slider.Name), "the slider's name is a text of the window outside it");
    }

    [Test]
    [GameData]
    public void AnIconIsNamedByItsTooltip()
    {
        Data();
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        var h = Open(new GameMenuController { Table = GameMenuTable.Load(packs, model.IsFeatureEnabled) });
        var (_, items, _) = Read(h.Player);
        var rt = h.Player.RT;
        int byTooltip = 0;
        foreach (var it in items)
        {
            var tip = rt.GetProperty(it.Target, Name.Public("_tooltipData"));
            if (tip == null || rt.GetProperty(tip, Name.Public("text")) is not string t || t.Length == 0 || t[0] == '#') continue;
            if (Spoken(h.Player, t) == it.Name && it.Target is AsContainer c && !HasText(c)) byTooltip++;
        }
        Assert.That(byTooltip, Is.GreaterThan(0), "an icon without a caption is named by its tooltip: " + string.Join(", ", items.Select(i => i.Name)));
    }

    static bool HasText(AsContainer c)
    {
        foreach (var k in c.Children)
            if (k is AsTextField tf && tf.IsVisible && !string.IsNullOrWhiteSpace(tf.text) || k is AsContainer kc && kc.IsVisible && HasText(kc)) return true;
        return false;
    }

    /// <summary>
    /// The reader over an idle window while its movie runs (its animations: a glowing frame, sparkles): over
    /// <see cref="ScreenReaderFocus.PollFrames"/> x 20 frames the reader allocates nothing and reads nothing again.
    /// </summary>
    static void Idle(Player p, Action tick)
    {
        var said = new List<(string, bool)>();
        var f = Focus(p, said);
        for (int i = 0; i < 60; i++) { tick(); f.Tick(); }
        int items = f.ItemsVersion;
        said.Clear();
        // the movie's own bytes are left out; the window runs again, since a compile inside one reads as the reader's bytes
        long reader = Ms2Godot.Tests.Alloc.Least(() =>
        {
            long movie = 0;
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < ScreenReaderFocus.PollFrames * 20; i++)
            {
                long m0 = GC.GetAllocatedBytesForCurrentThread();
                tick();
                movie += GC.GetAllocatedBytesForCurrentThread() - m0;
                f.Tick();
            }
            return GC.GetAllocatedBytesForCurrentThread() - b0 - movie;
        });
        Assert.That(reader, Is.Zero, "the reader's bytes over an idle window");
        Assert.That(f.ItemsVersion, Is.EqualTo(items), "the window is not read again");
        Assert.That(said, Is.Empty);
    }

    /// <summary>Sets a component's own field (as its setter would, without the setter's redraw).</summary>
    static void SetField(AsDisplayObject o, string local, object v)
    {
        var b = o.Traits?.FindAny(local);
        Assert.That(b?.Kind, Is.EqualTo(BindingKind.Slot), local);
        o.Slots[b.Slot] = v;
    }

    static object GetField(AsDisplayObject o, string local) => o.Slots[o.Traits.FindAny(local).Slot];

    static AsTextField InnerText(AsContainer c)
    {
        foreach (var k in c.Children)
            if (k is AsTextField { IsVisible: true } tf && !string.IsNullOrEmpty(tf.text)) return tf;
            else if (k is AsContainer kc && kc.IsVisible && InnerText(kc) is { } t) return t;
        return null;
    }

    [Test]
    [GameData]
    public void TheSignatureSeesEachChange()
    {
        Data();
        var (h, _) = GameOptionTests.Load(7);
        Korflash(h.Player);
        var p = h.Player;
        var (_, items, r) = Read(p);
        ulong last = r.Signature(p.Stage);
        Assert.That(r.Signature(p.Stage), Is.EqualTo(last), "the same window, the same signature");
        void Changed(string what)
        {
            ulong now = r.Signature(p.Stage);
            Assert.That(now, Is.Not.EqualTo(last), what);
            last = now;
        }
        var check = items.First(i => i.Role is ReaderRole.CheckBox or ReaderRole.RadioButton).Target;
        SetField(check, "_selected", GetField(check, "_selected") is not true);
        Changed("a check box ticked");
        var button = items.First(i => i.Role == ReaderRole.Button && i.Target.Traits?.FindAny("_label") is { Kind: BindingKind.Slot }
            && GetField(i.Target, "_label") is string).Target;
        SetField(button, "_label", GetField(button, "_label") + "x");
        Changed("a button's label");
        var slider = Find(items, "m_mainSoundStep").Target;
        SetField(slider, "_value", Rt.ToNumber(GetField(slider, "_value")) + 1);
        Changed("a slider's value");
        var inner = items.Select(i => i.Target is AsContainer c ? InnerText(c) : null).First(t => t != null);
        inner.text += "x";
        Changed("a text inside a control");

        // a plain button in a scroll view (its mask)
        var view = (AsSprite)p.RT.GetClass("flash.display.Sprite").Construct();
        var mask = (AsSprite)p.RT.GetClass("flash.display.Sprite").Construct();
        mask.graphics.beginFill(0xffffff); mask.graphics.drawRect(0, 0, 100, 100);
        view.x = 4; view.y = 4;
        view.addChild(mask);
        view.mask = mask;
        p.Stage.addChild(view);
        var sb = PlainButton(p, 0, 0);
        view.addChild(sb);
        var (_, withButton, _) = Read(p);
        Assert.That(withButton.Single(i => ReferenceEquals(i.Target, sb)).Clipped, Is.False);
        last = r.Signature(p.Stage);
        mask.y = 200;   // the view scrolled: the button stays, its row is out of view
        var (_, scrolled, _) = Read(p);
        Assert.That(scrolled.Single(i => ReferenceEquals(i.Target, sb)).Clipped, Is.True);
        Changed("a row scrolled out of view");
        mask.y = 0;
        Changed("the row back in view");
        sb.enabled = false;
        Changed("a plain button disabled");
        sb.enabled = true;
        Changed("enabled again");
        sb.mouseEnabled = false;
        Changed("a plain button taking no mouse");
        sb.mouseEnabled = true;
        Changed("taking the mouse again");
        sb.x += 10;
        Changed("a control moved");
    }

    [Test]
    [GameData]
    public void IdleOptionsCostNothing([Values(1, 2, 3, 4, 5, 6, 7, 8)] int tab)
    {
        Data();
        var (h, host) = GameOptionTests.Load(tab);
        Korflash(h.Player);
        Idle(h.Player, () => { host.Dialog.Update(); h.Player.Tick(); });
    }

    [Test]
    [GameData]
    public void IdleCharacterSelectCostsNothing()
    {
        var c = new CharacterListController();
        c.Characters.Add(new LobbyCharacterRow("Hero", 1, 10, "Lv. 1", "", "2026/11/18", "Tria", "1"));
        var h = Open(c, 1920, 1080, 60);
        Idle(h.Player, () => h.Player.Tick());
    }

    [Test]
    [GameData]
    public void IdleLoginCostsNothing()
    {
        var h = Open(new LoginDialogController());
        Idle(h.Player, () => h.Player.Tick());
    }

    [Test]
    [GameData]
    public void IdleTalkCostsNothing()
    {
        var (_, p) = Talk();
        Idle(p, () => p.Tick());
    }

    [Test]
    [GameData]
    public void IdleMessageBoxCostsNothing()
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
            MessageBoxQueue.Show(box);
            for (int i = 0; i < 30; i++) h.Player.Tick();
            Idle(h.Player, () => h.Player.Tick());
        }
        finally
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = null;
            MessageBoxData.CommonByKey = common;
        }
    }
}
