using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The game menu (uigamemenudialog) run by its own ActionScript with UIGameMenuDialog's C++ side (needs MS2_DATA).</summary>
[DataFixture]
public partial class GameMenuTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static UiModel NewModel(string language = "en") => new(GameTables.Shared(Packs(), language)) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };
    static bool FeatureOn(int id) => NewModel().IsFeatureEnabled(id);

    /// <summary>The menu on the <paramref name="language"/> strings; <paramref name="retext"/> (key, text) may give a string
    /// another text.</summary>
    static (UiHost, GameMenuController) Load(UiModel model = null, Func<GameMenuDef, bool> enabledBy = null, string language = "en",
        Func<string, string, string> retext = null)
    {
        var c = new GameMenuController { Table = GameMenuTable.Load(Packs(), FeatureOn) };
        if (enabledBy != null) c.EnabledBy = enabledBy;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var strs = new Dictionary<string, string>();
        using (var xr = System.Xml.XmlReader.Create(new MemoryStream(Packs().Read("Xml", $"string/{Ms2.Formats.World.GameStrings.Folder(Packs(), language)}/korflash.xml"))))
            while (xr.Read())
                if (xr.NodeType == System.Xml.XmlNodeType.Element && xr.Name == "key" && xr.GetAttribute("id") is { } id && xr.GetAttribute("value") is { } v)
                    strs[id] = v.Replace("\\n", "\n");
        p.Translate = k => strs.TryGetValue(k, out var t) ? retext?.Invoke(k, t) ?? t : k;
        var h = new UiHost(p, c, model ?? NewModel(language));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c);
    }

    [Test]
    public void AMarkedMenuRefreshesOnceOnItsNextFrame()
    {
        var c = new GameMenuController();
        Assert.That(c.Update(), Is.False, "vfunc_15: not dirty");
        c.MarkDirty();
        c.MarkDirty();
        Assert.That(c.Update(), Is.True, "m_nDirty: RefreshMenu");
        Assert.That(c.Update(), Is.False, "m_nDirty cleared");
    }

    [Test]
    [GameData]
    public void TableHasTheGameMenuSet()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        var top = t.TopItems().Select(i => (t.Find(i.Id)?.Name, i.Col, i.Row)).ToList();
        TestContext.WriteLine(string.Join(", ", top));
        Assert.That(top.Take(6), Is.EqualTo(new[]
        {
            ("charactergroup", 0, 0), ("contentsgroup", 1, 0), ("gamegroup", 2, 0), ("communitygroup", 3, 0), ("home", 4, 0), ("option", 5, 0),
        }));
        Assert.That(t.FindTopId(9), Is.EqualTo(1001), "the inventory is in the character group");
        Assert.That(t.IsChild(9), Is.True);
        Assert.That(t.IsChild(22), Is.False);
    }

    [Test]
    [GameData]
    public void EntriesAreBuiltByTheMovie()
    {
        var (h, c) = Load();
        var menus = h.Child("m_menus");
        var names = Enumerable.Range(0, (int)Rt.ToNumber(h.Get(menus, "numChildren")))
            .Select(i => Rt.ToString(h.Get(h.Invoke(menus, "getChildAt", i), "name"))).ToList();
        TestContext.WriteLine(string.Join(", ", names));
        Assert.That(names, Does.Contain("charactergroup").And.Contain("home").And.Contain("option"));
        // addChildAt(entry, 0): the first entry ends up last
        Assert.That(names.Last(), Is.EqualTo("charactergroup"));
        var group = h.Invoke(menus, "getChildByName", "charactergroup");
        Assert.That(Rt.ToNumber(h.Get(group, "x")), Is.EqualTo(0));
        Assert.That(Rt.ToNumber(h.Get(group, "y")), Is.EqualTo(120));
        var button = h.Invoke(group, "getChildByName", "m_button");
        var dp = h.Get(button, "dataProvider");
        int n = (int)Rt.ToNumber(h.Get(dp, "length"));
        var kids = Enumerable.Range(0, n).Select(i => Rt.ToString(h.Get(h.Invoke(dp, "requestItemAt", i), "name"))).ToList();
        TestContext.WriteLine("character group: " + string.Join(", ", kids));
        Assert.That(kids, Does.Contain("inven").And.Contain("skillbook").And.Contain("characterinfo"));
        var home = h.Invoke(menus, "getChildByName", "home");
        Assert.That(Rt.ToNumber(h.Get(home, "x")), Is.EqualTo(4 * 56));
        Assert.That(Rt.ToString(h.Get(h.Invoke(home, "getChildByName", "m_button"), "m_layerName")), Is.EqualTo("home"));
        // setMenuTag: the caption in the tag, bottom-aligned (TextFieldEx.setVerticalAlign). FUN_14193a7b0 gives a top entry
        // its caption only with feature 0xc4 (MainMenuText) on: KR 1; GMS2 (NA 99) has icons only
        var tag = (Ms2.Avm2.Flash.AsTextField)h.Get(group, "tag");
        string caption = h.Player.Translate(c.Table.Find(1001).Label);
        Assert.That(caption, Is.Not.Empty.And.Not.StartWith("$"), "the character group's caption is in the data's strings");
        Assert.That(tag.Text, Is.EqualTo(FeatureOn(0xc4) ? caption : ""));
        Assert.That(tag.VerticalAlign, Is.EqualTo("bottom"));
    }

    [Test]
    [GameData]
    public void ButtonLabelsDefaultToTheDataSet()
    {
        // with "Show button labels" unset the data set decides, as the client does (feature 0xc4 MainMenuText,
        // featuremanager.cpp:522): KMS data has it on (captions), GMS2 data off (icons only)
        var model = NewModel();
        model.MenuButtonLabels = () => null;
        Assert.That(model.MenuLabelsShown(), Is.EqualTo(DataSets.HoldsKmsData), DataSets.Name);
        var (h, c) = Load(model);
        var tag = (AsTextField)h.Get(h.Invoke(h.Child("m_menus"), "getChildByName", "charactergroup"), "tag");
        Assert.That(tag.Text, Is.EqualTo(DataSets.HoldsKmsData ? h.Player.Translate(c.Table.Find(1001).Label) : ""));
    }

    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void ShowButtonLabelsOptionOverridesTheDataSet(bool on)
    {
        // the option forces the top entries' captions either way on both data sets, and a change applies at once:
        // RefreshMenu rebuilds the entries with the new captions (and FitTags sizes them)
        bool? option = on;
        var model = NewModel();
        model.MenuButtonLabels = () => option;
        var (h, c) = Load(model);
        string caption = h.Player.Translate(c.Table.Find(1001).Label);
        AsTextField Tag() => (AsTextField)h.Get(h.Invoke(h.Child("m_menus"), "getChildByName", "charactergroup"), "tag");
        Assert.That(Tag().Text, Is.EqualTo(on ? caption : ""));
        option = !on;
        c.RefreshMenu();
        Assert.That(Tag().Text, Is.EqualTo(on ? "" : caption), "toggled: the menu follows at once");
        option = null;
        c.RefreshMenu();
        Assert.That(Tag().Text, Is.EqualTo(FeatureOn(UiModel.MainMenuTextFeature) ? caption : ""), "unset: the data set's again");
    }

    [Test]
    [GameData]
    public void CaptionWordsFitTheirTagLine()
    {
        // the 56 px tag line was made for the kr captions: an English word wider than the line was broken inside the word
        // ("Characte / r"); every caption now takes the one size the longest word fits in, and a one-word caption stays on one line
        var (h, _) = Load();
        var sizes = TagSizes(h, oneLine: FeatureOn(0xc4));
        if (!FeatureOn(0xc4)) Assert.That(sizes, Is.Empty, "feature 0xc4 off: icons only");
        else Assert.That(sizes.Distinct().Count(), Is.EqualTo(1), "one caption size on the bar");
    }

    [Test]
    [GameData]
    public void KrCaptionsKeepTheMovieSize()
    {
        // the tag line was made for the kr captions: every one fits it, so none is made smaller
        Assume.That(Packs().Exists("Xml", "string/kr/korflash.xml"), "no kr string table");
        Assume.That(FeatureOn(0xc4), "feature 0xc4 off: icons only");
        var (h, _) = Load(language: "kr");
        var captions = ((AsContainer)h.Child("m_menus")).Children.OfType<AsContainer>()
            .SelectMany(e => e.Children.OfType<AsTextField>().Where(t => t.InstanceName == "tag").Select(t => t.text));
        Assume.That(captions.Any(t => t.Any(ch => ch >= 0xAC00 && ch <= 0xD7A3)), "the kr string table holds no Hangul captions (an English one)");
        var sizes = TagSizes(h, oneLine: false);
        Assert.That(sizes, Is.Not.Empty);
        Assert.That(sizes, Is.All.EqualTo(MovieTagSize), "kr captions keep the movie's size");
    }

    [Test]
    [GameData]
    public void KanaAndKanjiCaptionsBreakBetweenCharacters()
    {
        // the formatter breaks a line between two kana or kanji (IsLineBreakOpportunityAt, WWT_All): a ten-character caption
        // wraps where the line ends, so it does not make the bar's captions smaller. Taken as one word, as the space split
        // took it, it made every caption shrink to the smallest size
        Assume.That(FeatureOn(0xc4), "feature 0xc4 off: icons only");
        var (h, _) = Load(retext: Captions("\u30AD\u30E3\u30E9\u30AF\u30BF\u30FC\u60C5\u5831\u7BA1\u7406", "\u5009\u5EAB"));
        var sizes = TagSizes(h, oneLine: false);
        Assert.That(sizes, Is.All.EqualTo(MovieTagSize), "the captions keep the movie's size");
    }

    [Test]
    [GameData]
    public void HangulWrapsByWords()
    {
        // WWT_All holds WWT_NoHangulWrap (IsAsianChar @0x142614650 leaves Hangul out): a Hangul word is not broken between
        // its syllables, so a five-syllable caption is one word the bar's size is fitted to, as an English word is
        Assume.That(FeatureOn(0xc4), "feature 0xc4 off: icons only");
        var (h, _) = Load(retext: Captions("\uCE90\uB9AD\uD130\uC815\uBCF4", "\uAC00\uBC29"));
        var sizes = TagSizes(h, oneLine: true);
        Assert.That(sizes.Distinct().Count(), Is.EqualTo(1), "one caption size on the bar");
        Assert.That(sizes[0], Is.LessThan(MovieTagSize), "the five-syllable word is fitted to the line");
    }

    /// <summary>The tag fields' text size in the movie (uigamemenudialog's tag).</summary>
    const double MovieTagSize = 13;

    /// <summary>Gives the first top entry's caption <paramref name="first"/> and every other one <paramref name="rest"/>.</summary>
    static Func<string, string, string> Captions(string first, string rest)
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        var labels = t.TopItems().Select(i => t.Find(i.Id)?.Label).Where(l => l != null).ToList();
        return (k, text) => k == labels[0] ? first : labels.Contains(k) ? rest : text;
    }

    /// <summary>Every caption's size; each word (what no line breaks inside) fits the tag's line at it, and with
    /// <paramref name="oneLine"/> a one-word caption is on one line.</summary>
    static List<double> TagSizes(UiHost h, bool oneLine)
    {
        var menus = (AsContainer)h.Child("m_menus");
        var sizes = new List<double>();
        foreach (var entry in menus.Children.OfType<AsContainer>())
            if (entry.Children.OfType<AsTextField>().FirstOrDefault(t => t.InstanceName == "tag") is { } tag && tag.text.Length > 0)
            {
                var f = (AsTextFormat)h.Invoke(tag, "getTextFormat");
                double size = Rt.ToNumber(f.size);
                sizes.Add(size);
                var words = WordWrapRules.Unbreakable(tag.text).ToList();
                foreach (var word in words)
                    Assert.That(TextMeasure.Width(Rt.ToString(f.font), size, word), Is.LessThanOrEqualTo(tag.width - 4),
                        $"{entry.InstanceName}: '{word}' at {size}");
                if (oneLine && words.Count == 1)
                    Assert.That(tag.numLines, Is.EqualTo(1), $"{entry.InstanceName}: '{tag.text}' on one line");
                TestContext.WriteLine($"{entry.InstanceName} '{tag.text}' {size} wordWrap {tag.wordWrap} lines {tag.numLines}");
            }
        return sizes;
    }

    [Test]
    [GameData]
    public void ClickingAnEntryTogglesItsDialog()
    {
        var (h, c) = Load();
        int toggled = 0; GameMenuDef action = null;
        c.ToggleDialog += id => toggled = id;
        c.MenuAction += d => action = d;
        Assert.That(c.OnCallback("inven", Array.Empty<object>()), Is.True);
        Assert.That(toggled, Is.EqualTo(0x4e2d));
        Assert.That(c.OnCallback("home", Array.Empty<object>()), Is.True);
        Assert.That(action?.Action, Is.EqualTo("FUN_14193b750"));
        Assert.That(c.OnCallback("ugcshop_event", Array.Empty<object>()), Is.True);
        Assert.That(action?.Id, Is.EqualTo(15));
        Assert.That(c.OnCallback("nosuchentry", Array.Empty<object>()), Is.False);
    }

    /// <summary>uigamemenudialog.cpp:905-920: a pick raises SelectGameMenu with the entry's id after its action or window, for the
    /// entries below 0x41 only; the movie's buttons and unknown names raise none.</summary>
    [Test]
    [GameData]
    public void PickingAnEntryRaisesTheGuideTriggerAfterItsAction()
    {
        var (_, c) = Load();
        var log = new List<string>();
        c.ToggleDialog += _ => log.Add("open");
        c.MenuAction += _ => log.Add("open");
        c.SelectTrigger = id => log.Add("trigger " + id);
        int low = 0, high = 0;
        for (int id = 1; id < 0x100; id++)
        {
            if (c.Table.Find(id) is not { } def || c.Table.FindByName(def.Name)?.Id != id) continue;
            log.Clear();
            Assert.That(c.OnCallback(def.Name + "_event", Array.Empty<object>()), Is.True, def.Name);
            var want = new List<string>();
            if (def.Action != null || def.UiId != 0) want.Add("open");
            if (id < 0x41) { want.Add("trigger " + id); low++; } else high++;
            Assert.That(log, Is.EqualTo(want), $"{id} {def.Name}");
        }
        TestContext.WriteLine($"{low} entries below 0x41, {high} others");
        Assert.That(low, Is.GreaterThan(20));
        log.Clear();
        c.OnCallback("nosuchentry", Array.Empty<object>());
        c.OnCallback("onquest", Array.Empty<object>());
        Assert.That(log, Is.EqualTo(new[] { "open" }), "only the quest button's window");
    }

    /// <summary>Entry 0x14's (characterability) m_notifyUp on its top entry's button. Where the menu has no entry 0x14 (its
    /// child needs feature CharacterAbility: KR 15, GMS2's NA 99), whether any top entry's m_notifyUp shows.</summary>
    static bool AbilityUp(UiHost h, GameMenuController c)
    {
        var t = c.Table;
        var menus = h.Child("m_menus");
        if (t.FindTopId(0x14) == 0)
        {
            Assert.That(LobbyFeatures.IsEnabledByName(Packs(), "CharacterAbility"), Is.False, "no entry 0x14: the feature is off");
            return t.TopItems().Select(i => t.Find(i.Id)?.Name).Where(n => n != null).Select(n => h.Invoke(menus, "getChildByName", n))
                .Where(e => !Rt.IsNullish(e)).Any(e => Rt.ToBoolean(h.Get(h.Get(h.Invoke(e, "getChildByName", "m_button"), "m_notifyUp"), "visible")));
        }
        string top = t.Find(t.FindTopId(0x14)).Name;
        var button = h.Invoke(h.Invoke(menus, "getChildByName", top), "getChildByName", "m_button");
        return Rt.ToBoolean(h.Get(h.Get(button, "m_notifyUp"), "visible"));
    }

    /// <summary>The menu has the character ability entry (0x14).</summary>
    static bool HasAbilityEntry(GameMenuController c) => c.Table.FindTopId(0x14) != 0;

    /// <summary>Entry 7's (option) m_notifyRedCircle on its top entry's button.</summary>
    static bool OptionRedCircle(UiHost h, GameMenuController c)
    {
        string top = c.Table.Find(c.Table.FindTopId(7)).Name;
        var button = h.Invoke(h.Invoke(h.Child("m_menus"), "getChildByName", top), "getChildByName", "m_button");
        return Rt.ToBoolean(h.Get(h.Get(button, "m_notifyRedCircle"), "visible"));
    }

    [Test]
    [GameData]
    public void TheAgreementReminderRaisesTheOptionEntrysRedCircle()
    {
        var (h, c) = Load();
        string top = c.Table.Find(c.Table.FindTopId(7)).Name;
        var button = h.Invoke(h.Invoke(h.Child("m_menus"), "getChildByName", top), "getChildByName", "m_button");
        if (!h.Has(button, "setNotifyRedCircle"))
        {
            // the GMS2 movie's SystemDropdown has no red circle (no setNotifyRedCircle, no m_notifyRedCircle): the flag is
            // kept and sent to nothing
            Assert.That(Rt.IsNullish(h.Get(button, "m_notifyRedCircle")), Is.True);
            c.SetNotifyRedCircle7Flag(true);
            c.RefreshMenu();
            for (int i = 0; i < 5; i++) h.Player.Tick();
            Assert.That(h.RT.Errors, Is.Empty);
            return;
        }
        Assert.That(OptionRedCircle(h, c), Is.False, "built without the reminder");
        c.SetNotifyRedCircle7Flag(true);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(OptionRedCircle(h, c), Is.True);
        c.RefreshMenu();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(OptionRedCircle(h, c), Is.True, "RefreshMenu sends the kept flag again");
        c.SetNotifyRedCircle7Flag(false);
        Assert.That(OptionRedCircle(h, c), Is.False);
    }

    [Test]
    [GameData]
    public void HasSeesTheMoviesOwnMethodsOnly()
    {
        var (h, c) = Load();
        string top = c.Table.Find(c.Table.FindTopId(7)).Name;
        var button = h.Invoke(h.Invoke(h.Child("m_menus"), "getChildByName", top), "getChildByName", "m_button");
        Assert.That(h.Has(button, "setNotifyUp"), Is.True, "a method every movie has");
        Assert.That(h.Has(button, "setNoSuchMethod"), Is.False);
    }

    static UiModel LevelSixty()
    {
        var m = NewModel();
        m.HasLocalPlayer = true;
        m.Player.Level = 60;
        return m;
    }

    static CharacterAbilityTable OneAbility() => CharacterAbilityTable.Load(
        System.Xml.Linq.XDocument.Parse("<ms2><category id='1' name='a' tooltip='b'/></ms2>"),
        System.Xml.Linq.XDocument.Parse("<ms2><ability id='10' categoryID='1' requireLevel='50'/></ms2>"), _ => true, k => k);

    [Test]
    [GameData]
    public void AbilityStateSetAfterTheBuildRaisesTheMark()
    {
        var model = LevelSixty();
        var (h, c) = Load(model);
        Assert.That(AbilityUp(h, c), Is.False, "built without the ability state");
        int quest = (int)model.Tables.CharacterAbilityOpenQuestID;
        c.SetCharacterAbility(OneAbility(), new CharacterAbilityData(), id => id == quest);
        Assert.That(AbilityUp(h, c), Is.EqualTo(HasAbilityEntry(c)), "the mark, where the menu has the entry");
        var learned = new CharacterAbilityData();
        learned.Ids.Add(10);
        c.SetCharacterAbility(OneAbility(), learned, id => id == quest);
        Assert.That(AbilityUp(h, c), Is.False, "every ability learned");
    }

    [Test]
    [GameData]
    public void TheOpenQuestsRewardRaisesTheMark()
    {
        var model = LevelSixty();
        var (h, c) = Load(model);
        int quest = (int)model.Tables.CharacterAbilityOpenQuestID;
        var rewarded = new HashSet<int>();
        c.SetCharacterAbility(OneAbility(), new CharacterAbilityData(), rewarded.Contains);
        Assert.That(AbilityUp(h, c), Is.False);
        rewarded.Add(quest);
        c.OnQuestRewarded(quest + 1);
        Assert.That(AbilityUp(h, c), Is.False, "another quest's reward leaves the mark");
        c.OnQuestRewarded(quest);
        Assert.That(AbilityUp(h, c), Is.EqualTo(HasAbilityEntry(c)), "the mark, where the menu has the entry");
    }

    [Test]
    [GameData]
    public void TheRewardRecountsTheLearningQuestOnlyWithALocalPlayer()
    {
        var model = NewModel();
        var (h, c) = Load(model);
        var asked = new List<int>();
        c.NotifyCount = id => { asked.Add(id); return 0; };
        c.OnQuestRewarded(1);
        Assert.That(asked, Is.Empty, "no local player");
        model.HasLocalPlayer = true;
        c.OnQuestRewarded(1);
        Assert.That(asked, Is.EqualTo(new[] { 0x4f18 }));
    }

    /// <summary>
    /// The game scene's HUD set waits for the local player (CUIService::FUN_141ad9e50, uiservice.cpp:722-738): a character
    /// already at the job change level at login gets the jobchange entry (54) from the menu's first RefreshMenu, because the
    /// menu opens at the MyPC's OnObjectCreated, after its level and job are read. Opened before the MyPC (the HUD's own
    /// load, the old order) the first RefreshMenu has no player, lists no entry 54, and nothing later refreshes it.
    /// </summary>
    [Test]
    [GameData]
    public void TheMenuOpensWithTheLocalPlayerSoItsFirstBuildListsTheJobChange()
    {
        bool player = false;
        bool canChangeJob(GameMenuDef d) => d.EnabledBy == "UIChangeJobDialog::CanChangeJob" && player;   // a level 60 first job

        var open = new GameSceneHudOpen(false);
        GameMenuController menu = null;
        open.Open(() => menu = Load(enabledBy: canChangeJob).Item2);
        Assert.That(menu, Is.Null, "no local player: the set waits");
        player = true;
        open.OnLocalPlayerCreated();
        Assert.That(menu, Is.Not.Null);
        Assert.That(menu.Listed, Does.Contain(54), "the first RefreshMenu sees the MyPC");
        bool late = false;
        open.Open(() => late = true);
        Assert.That(late, Is.True, "with a local player a dialog of the set opens at once");

        player = false;
        var early = Load(enabledBy: canChangeJob).Item2;   // the old order: built at the HUD's load
        player = true;
        Assert.That(early.Update(), Is.False, "no dirty mark: the menu is not built again");
        Assert.That(early.Listed, Does.Not.Contain(54));
    }

    /// <summary>The pssbshop entry (id 59, ToggleShopTab(9), uigamemenudialog.cpp:2209) is registered (RegisterDefs,
    /// gameeventmanagercli.cpp:990) but no menu set of table/gamemenu.xml lists PssbShop, and the dialog adds only the
    /// set's items (FUN_14193a140 walks GetTopItems and their children, uigamemenudialog.cpp:1590-1633). So the client never
    /// shows it on this data, and neither does ours.</summary>
    [Test]
    [GameData]
    public void TheSystemShopEntryIsInNoMenuSetSoTheMenuNeverShowsIt()
    {
        const int PssbShop = 59;
        // The raw table first: no menu or child of any menu set names PssbShop, whatever its locale or feature, so no
        // feature or locale switch can bring the entry in (LoadXml @0x140cf6ef0 reads only these elements).
        var raw = GameStrings.Parse(Packs().Read("Xml", "table/gamemenu.xml"));
        var named = raw.Descendants().Where(e => e.Name.LocalName is "menu" or "child")
            .Where(e => string.Equals((string)e.Attribute("id"), "PssbShop", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.ToString(System.Xml.Linq.SaveOptions.DisableFormatting)).ToList();
        Assert.That(raw.Descendants().Count(e => e.Name.LocalName == "menu"), Is.GreaterThan(0), "the table has menus");
        Assert.That(named, Is.Empty, "no gamemenu.xml element names PssbShop");
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        Assert.That(t.Find(PssbShop)?.Action, Is.EqualTo(GameMenuActions.ToggleSystemShop), "the definition is registered");
        for (int set = 0; set < 4; set++)
            Assert.That(t.TopItems(set).Where(i => i.HasId(PssbShop)), Is.Empty, $"menu set {set} lists no PssbShop item");
        var (_, c) = Load();
        Assert.That(c.Listed, Is.Not.Empty.And.Not.Contain(PssbShop), "the built menu has no system shop entry");
    }
}
