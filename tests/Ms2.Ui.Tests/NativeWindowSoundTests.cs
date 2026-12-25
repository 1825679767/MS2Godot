using Ms2.Audio;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Every window drawn by the engine names the sound of its parts: a part without one has to be in the list here.</summary>
public class NativeWindowSoundTests
{
    /// <summary>The parts that make no sound of their own in the movies' windows either (compared in the windows' own tests).</summary>
    static readonly Dictionary<string, string[]> Silent = new()
    {
        [nameof(BagWindow)] = new[] { "None", "Body", "DragBar", "Slot", "Track", "CandidateTrack", "Count", "Search" },
        [nameof(CharacterWindow)] = new[] { "None", "Body", "DragBar", "News", "Wedding", "Slot", "Avatar", "TitleTrack", "StatTrack",
            "StatPoint", "PointsLeft", "StatLine", "ItemLevel", "Attack", "Defense", "Job", "Level", "Trophies" },
        [nameof(CommunityWindow)] = new[] { "None", "Panel", "Bar", "ScrollTrack" },
        [nameof(CommunityQueryWindow)] = new[] { "None", "Panel", "Bar", "Name", "Memo" },
        [nameof(ChatWindow)] = new[] { "None", "Panel", "Bar", "Log", "ScrollThumb", "ScrollTrack", "Resize", "Input", "Preview" },
        [nameof(GroupChatWindow)] = new[] { "None", "Panel", "Bar", "Log", "ScrollThumb", "ScrollTrack", "MemberThumb", "MemberTrack",
            "Resize", "Input", "Member", "Preview" },
        [nameof(GroupChatBar)] = new[] { "None", "Ground", "Grip" },
        [nameof(PhoneChat)] = new[] { "None", "Panel", "Log", "Field", "List", "Line" },
        [nameof(StoreWindow)] = new[] { "None", "Body", "DragBar", "Slot", "Track", "CandidateTrack", "Count", "Search" },
        [nameof(ShopWindow)] = new[] { "None", "Body", "DragBar", "Track", "Search", "Truck", "Coins", "Figure", "Worn" },
        [nameof(BlackMarketWindow)] = new[] { "None", "Body", "Panel", "DragBar", "Row", "Slot", "SaleSlot", "Field", "MeratInfo", "ListTrack" },
        [nameof(QuestWindow)] = new[] { "None", "Panel", "Body", "DragBar", "ListTrack", "DetailTrack", "Detail", "Search", "Goal", "Reward", "Link" },
        [nameof(SkillWindow)] = new[] { "None", "Panel", "DragBar", "Point" },
        [nameof(GuildHouseWindow)] = new[] { "None", "Panel", "Bar", "Picture", "ScrollTrack" },
        [nameof(GuildWindow)] = new[] { "None", "Body", "DragBar", "Gauge", "Counts", "HousePicture", "Slot", "ScrollTrack", "Popup", "PopupBar", "Field", "PopupTrack", "MenuTrack" },
        [nameof(MailWindow)] = new[] { "None", "Body", "DragBar", "Paper", "TextTrack", "Slot", "Link" },
        [nameof(MailSendWindow)] = new[] { "None", "Body", "DragBar", "Receiver", "Title", "Content", "TextTrack" },
        [nameof(TradeWindow)] = new[] { "None", "Body", "DragBar", "Slot", "Meso" },
        [nameof(PartySearchWindow)] = new[] { "None", "Body", "DragBar", "Search", "Row", "Leader" },
        [nameof(PartyRegisterWindow)] = new[] { "None", "Body", "DragBar", "Title" },
        [nameof(TalkWindow)] = new[] { "None", "Panel", "Item", "ScrollTrack" },
        [nameof(MessageBoxWindow)] = new[] { "None", "Panel", "Slot", "Needed", "ScrollTrack", "Input" },
        [nameof(EnchantWindow)] = new[] { "None", "Body", "Item", "Catalyst", "ItemTrack", "CatalystTrack", "BagInfo", "StackInfo", "Chosen",
            "Outcome", "Equip", "Ingredient" },
        [nameof(RemakeWindow)] = new[] { "None", "Body", "Item", "ItemTrack", "Chosen", "Outcome", "Ingredient", "Option", "Kept" },
        [nameof(WorldMapWindow)] = new[] { "None", "Body", "Panel", "DragBar", "Map", "ListTrack", "Search", "Tickets", "Attack", "MissionPanel", "RewardSlot" },
    };

    /// <summary>The windows for fingers are apart: there a press may begin a swipe, so the tap clicks (<see cref="Phone.PhoneWindow.Click"/>).
    /// So is a stand-in inside a host, which shows nothing.</summary>
    internal static IEnumerable<Type> Windows() =>
        typeof(INativeWindow).Assembly.GetTypes().Where(t => typeof(INativeWindow).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false }
            && t.Namespace != typeof(Phone.PhoneWindow).Namespace && !typeof(Phone.PhoneWindow).IsAssignableFrom(t) && !t.IsNested);

    /// <summary>A window by its first constructor; one that asks for something (which data set) gets nothing, the sounds are the same.</summary>
    internal static INativeWindow New(Type type)
    {
        var made = type.GetConstructors()[0];
        return (INativeWindow)made.Invoke(made.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
    }

    [Test]
    public void EveryPartOfANativeWindowHasASoundOrAReason([ValueSource(nameof(Windows))] Type type)
    {
        var sounds = New(type).Sounds;
        Assert.That(sounds, Is.Not.Null);
        Assert.That(sounds.Silent.Keys, Is.EquivalentTo(Silent.GetValueOrDefault(type.Name, Array.Empty<string>())),
            "a part a player can press is silent: give it its sound, or list it here when the movie's is silent too");
        Assert.That(sounds.Silent.Values, Has.All.Not.Empty);
    }

    /// <summary>The engine's own controls that take the mouse without a sound: what they do has none in the movies either.</summary>
    static readonly Dictionary<string, string> SilentControls = new()
    {
        ["NScrollBar.cs"] = "the wheel, a press on the track and the thumb's drag; its arrows and its thumb are NButtons",
        ["NScrollingList.cs"] = "the wheel and the keys; its rows are NButtons",
        ["NWindow.cs"] = "the title bar's drag; its close button is an NButton",
    };

    /// <summary>A control that takes the mouse itself asks for its sound (NButton.Sound, which check boxes and list rows inherit),
    /// and none is switched off, unless it is in the list with its reason.</summary>
    [Test]
    public void EveryNativeControlHasASoundOrAReason()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game", "ui", "native"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the game's source");
        var takes = new List<string>(); var silent = new List<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(dir.FullName, "game", "ui", "native")))
        {
            string name = Path.GetFileName(f);
            if (!name.EndsWith(".cs") && !name.EndsWith(".tscn")) continue;
            string text = File.ReadAllText(f);
            Assert.That(System.Text.RegularExpressions.Regex.IsMatch(text, @"\bSound = (""""|null)"), Is.False, name + " switches a control's sound off");
            if (!text.Contains("void _GuiInput(") && !text.Contains(".GuiInput +=")) continue;
            takes.Add(name);
            if (!text.Contains("UiSound.Play(")) silent.Add(name);
        }
        Assert.That(takes, Does.Contain("NButton.cs").And.Contain("NMenuButton.cs"));
        Assert.That(silent, Is.EquivalentTo(SilentControls.Keys), "a control a player can press asks for no sound");
    }

    enum Part { None, Tab, Text, Own }

    [Test]
    public void APartClicksUnlessItIsNamedSilent()
    {
        var s = PressSounds.Of((Part.None, "no part"), (Part.Text, "a text")).With("own", Part.Own);
        Assert.That(Enum.GetValues<Part>().Select(p => s[(int)p]), Is.EqualTo(new[] { null, UiSound.ButtonClick, null, "own" }));
        Assert.That(UiSound.ButtonClick, Is.EqualTo("button_click"));
    }
}

/// <summary>Every sound the parts of the engine's windows ask for is there to be heard: a systemsound.xml row whose event has a wave,
/// for each gender, on each data set.</summary>
[DataFixture]
public class NativeWindowSoundRowTests
{
    [Test, GameData]
    public void EveryPressSoundOfANativeWindowPlays()
    {
        var d = DataSets.Dir();
        var soundDir = Path.Combine(d, "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore("no sound bank in the data set");
        var packs = TestData.Packs(d);
        var bank = new SoundLibrary(soundDir, Ms2.Formats.Pack.TablePath.Region(e => packs.Exists("Xml", e)) == "kr" ? 0 : 2);
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        var names = NativeWindowSoundTests.Windows().Select(t => NativeWindowSoundTests.New(t).Sounds)
            .Where(s => s != null).SelectMany(s => s.Names).Distinct().ToList();
        Assert.That(names, Does.Contain(UiSound.ButtonClick));
        var missing = from n in names from gender in new[] { 0, 1 }
                      let path = table.Resolve(n, gender, 1)
                      where path == null || bank.ResolveEvent(path) == null
                      select $"{n} ({gender}): {path ?? "no row"}";
        Assert.That(missing, Is.Empty);
        TestContext.Out.WriteLine("heard: " + string.Join(", ", names));
    }
}
