using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The key prompts follow the game pad option (GetGamepadState(CGameOption)'s Use byte, CKeyTable::FUN_1414319f0): with it on
/// they name the pad's bindings, with it off the keyboard's. The npc talk window's button (FUN_14107dfa0,
/// cinematiccomponent.cpp:418-430), the cut scene skip key (uicutscenecinematic.cpp:193, :720) and the guide's sequence camera
/// skip key (guideaction.cpp:1167) go through the one route, <see cref="KeyTable.PromptPriority"/>. Sets the process-wide
/// option hook, so the fixture runs alone.
/// </summary>
[DataFixture]
[NonParallelizable]
public class GamepadPromptTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
        }
        return packs;
    }

    const int Guard = 11000349;
    bool pad;

    [SetUp]
    public void PadHook()
    {
        pad = false;
        KeyTable.GamepadUse = () => pad;
    }

    [TearDown]
    public void Unhook()
    {
        KeyTable.GamepadUse = null;
        KeyTable.Game = null;
    }

    /// <summary>The keyboard preset with the xbox pad table loaded (priority 2 rows), plain key names (feature 0xb5 off).</summary>
    static KeyTable PadKeys()
    {
        var keys = new KeyTable(Packs(), "en");
        Assert.That(keys.LoadDefaultPadKeys(1), Is.True, "the xbox pad table");
        return keys;
    }

    /// <summary>The talk window on button set 4 (a next page, s_quest_talk_progress, cinematiccomponent.cpp:457); the
    /// movie's next button label.</summary>
    static string NextLabel(KeyTable keys, bool ownModelKeys = true)
    {
        var (h, _) = Talk(keys, ownModelKeys);
        return Rt.ToString(h.Get(Button(h, "m_next"), "label"));
    }

    static object Button(UiHost h, string name) =>
        h.Get(h.Get(h.Invoke(h.Get(h.Entity, "m_container"), "getChildByName", "m_script"), "m_buttons"), name);

    static (UiHost, Ms2.Avm2.Flash.Player) Talk(KeyTable keys, bool ownModelKeys = true)
    {
        Packs();
        var c = new TalkCinematicController
        {
            Talking = true, TalkNpcId = Guard, Content = new() { Script = "Welcome to Tria." }, ButtonSet = 4,
            NpcName = _ => "Royal Guard", NpcIllust = _ => "", FileExists = _ => false,
            ClientWidth = 1280, ClientHeight = 720, MovieScale = 1.43,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1837; p.StageH = 1034;
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        if (ownModelKeys) model.Keys = keys;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60 && !c.IsLoaded; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return (h, p);
    }

    static void TextColours(AsDisplayObject d, List<uint> into)
    {
        if (d is AsTextField tf) into.Add(tf.textColor);
        if (d is AsContainer c) foreach (var child in c.Children) TextColours(child, into);
    }

    // The talk window's Close and Next buttons (CLIK Buttons on light grounds, uitalkcinematic): the label colour their up, down and disabled frames give
    // (#303030, #000000, #909090) is one a Kenney pad glyph beside it takes (PadPrompts.GlyphFollowsText), so the glyph never turns the pack's white
    // on the light button, a disabled one included
    /// <summary>The shortcut is looked for and set by CKeyTable::FUN_1414319f0's binding (uiclosetdialog.cpp:1093, :1340), the one
    /// its name is shown by.</summary>
    [Test]
    public void TheShortcutUsesTheBindingThePromptNames()
    {
        var was = KeyTable.GamepadUse;
        try
        {
            var c = new Hud.ClosetDialogController();
            KeyTable.GamepadUse = () => true;
            Assert.That((c.KeyLayout(), KeyTable.PromptPriority), Is.EqualTo((2, 2)));
            KeyTable.GamepadUse = () => false;
            Assert.That(c.KeyLayout(), Is.EqualTo(0));
        }
        finally { KeyTable.GamepadUse = was; }
    }

    [Test]
    [GameData]
    public void ThePadGlyphOnATalkButtonTakesItsLabelsColourInEveryState()
    {
        pad = true;
        var (h, p) = Talk(PadKeys());
        foreach (string name in new[] { "m_next", "m_end" })
        {
            var b = (AsMovieClip)Button(h, name);
            foreach (var (state, colour) in new[] { ("up", 0x303030u), ("down", 0x000000u), ("disabled", 0x909090u) })
            {
                b.gotoAndStop(state);
                var colours = new List<uint>();
                TextColours(b, colours);
                Assert.That(colours, Is.Not.Empty.And.All.EqualTo(colour), $"{name} {state}");
                Assert.That(PadPrompts.GlyphFollowsText(((colour >> 16) & 255) / 255f, ((colour >> 8) & 255) / 255f, (colour & 255) / 255f), Is.True, $"{name} {state}");
            }
            // the button's own route to its disabled look: enabled = false -> setState("disabled"), the label html in that frame's colour
            h.Set(b, "enabled", Rt.Box(false));
            p.Tick();
            Assert.That(Rt.ToNumber(h.Get(h.Get(b, "textField"), "textColor")), Is.EqualTo(0x909090), $"{name} disabled");
            Assert.That(Rt.ToString(h.Get(h.Get(b, "textField"), "htmlText")), Does.Contain("COLOR=\"#909090\""), $"{name} disabled label");
        }
    }

    [Test]
    [GameData]
    public void TheTalkButtonNamesThePadsNextKeyWhileThePadOptionIsOn()
    {
        var keys = PadKeys();
        string space = keys.GetKeyName(0x39);
        string padNext = keys.GetActionKeyName(KeyTable.InteractAction, 2);
        string text = GameTables.Shared(Packs(), "en").Common("s_quest_talk_progress");
        Assume.That(text, Does.Contain(space), "s_quest_talk_progress names the next key ($key:57$)");
        Assert.That(padNext, Is.Not.Empty.And.Not.EqualTo(space), "the xbox table binds the next action at priority 2");

        pad = false;
        string keyboard = NextLabel(keys);
        Assert.That(keyboard, Does.Contain(space), "keyboard: the next key's main binding (Space in DefaultKey.xml)");

        pad = true;
        string onPad = NextLabel(keys);
        Assert.That(onPad, Does.Not.Contain(space), "pad: the keyboard key's name is gone");
        Assert.That(onPad, Does.Contain(padNext), "pad: the pad's next key (GetActionKeyName(0x493e2, 2))");
    }

    [Test]
    [GameData]
    public void TheTalkWindowsOwnModelReadsTheGameKeyTable()
    {
        // the live talk window builds its own model (an empty key table); the button reads GetKeyTable(), the game's
        var keys = PadKeys();
        KeyTable.Game = keys;
        string padNext = keys.GetActionKeyName(KeyTable.InteractAction, 2);
        string keyboard = NextLabel(keys, ownModelKeys: false);
        Assert.That(keyboard, Does.Contain(keys.GetKeyName(0x39)), "keyboard: Space");
        pad = true;
        string onPad = NextLabel(keys, ownModelKeys: false);
        Assert.That(onPad, Does.Contain(padNext).And.Not.Contain(keys.GetKeyName(0x39)), "pad: the game table's pad next key");
    }

    [Test]
    [GameData]
    public void ARemappedNextKeyIsTheKeyboardPromptToo()
    {
        var keys = PadKeys();
        const int KeyF = 0x21;
        Assert.That(keys.SetBinding(KeyF, 1, KeyTable.InteractAction, 0, 0), Is.True, "F takes the next action's main binding");
        int bound = keys.FindKeyByActionAndPriority(KeyTable.InteractAction, 0);
        Assume.That(bound, Is.EqualTo(KeyF));
        string label = NextLabel(keys);
        Assert.That(label, Does.Contain(keys.GetKeyName(KeyF)), "GetActionKeyName(0x493e2, 0) replaces Space's name");
    }

    sealed class Pane : ICinematicPane
    {
        public string Key = "";
        public bool Loaded => true;
        public void SetCinematic(int id, string text) { }
        public void SetOpening(string text, bool isOpening) { }
        public void SetIntro(string text) { }
        public void SetScript(string name, string text, string illust, int align) { }
        public void HideScript() { }
        public void Close() { }
        public void SetSkip(bool on, string key, string label, bool skipVisible) => Key = key;
        public void SetSkipVisible(bool visible) { }
        public void SetCaption(CinematicPacket.Caption caption, string text1, string text2) { }
    }

    [Test]
    [GameData]
    public void TheCutSceneSkipKeyIsThePadsCancelKeyWhileThePadOptionIsOn()
    {
        var keys = PadKeys();
        KeyTable.Game = keys;
        string padCancel = keys.GetActionKeyName(KeyTable.CancelAction, 2);
        Assert.That(padCancel, Is.Not.Empty, "the xbox table binds the cancel action at priority 2");
        var pane = new Pane();
        var cine = new CutSceneCinematic { Pane = pane };
        cine.Apply(new CinematicPacket.SetSkip(1, ""));
        Assert.That(pane.Key, Is.EqualTo("$s_cutscene_skip_key"), "keyboard: the movie's own key text");
        pad = true;
        cine.Apply(new CinematicPacket.SetSkip(1, ""));
        Assert.That(pane.Key, Is.EqualTo(padCancel), "pad: GetActionKeyName(0x49409, 2)");
        Assert.That(keys.SkipKeyCap("x"), Is.EqualTo(padCancel));
        pad = false;
        Assert.That(keys.SkipKeyCap("x"), Is.EqualTo("x"));
    }

    sealed class World : GuideWorld
    {
        public KeyTable Keys;
        public CutSceneCinematic Cine;
        public override CutSceneCinematic Cinematic => Cine;
        public override int GamepadState => KeyTable.GamepadInUse ? 1 : 0;
        public override string ActionKeyName(int action, int priority) => Keys.GetActionKeyName(action, priority);
        public override string CommonString(int id) => id == 0x666 ? "keyboard cap" : "label";
    }

    [Test]
    [GameData]
    public void TheGuideCameraSkipKeyIsThePadsCancelKeyWhileThePadOptionIsOn()
    {
        var keys = PadKeys();
        var pane = new Pane();
        var w = new World { Keys = keys, Cine = new CutSceneCinematic { Pane = pane } };
        Assert.That(w.StartCinematicSkip(() => { }), Is.True);
        Assert.That(pane.Key, Is.EqualTo("keyboard cap"), "keyboard: common 0x666");
        pad = true;
        Assert.That(w.StartCinematicSkip(() => { }), Is.True);
        Assert.That(pane.Key, Is.EqualTo(keys.GetActionKeyName(KeyTable.CancelAction, 2)), "pad: GetActionKeyName(0x49409, 2)");
    }

    [Test]
    public void ThePromptPriorityIsTwoOnlyWithThePadOption()
    {
        pad = false;
        Assert.That(KeyTable.PromptPriority, Is.EqualTo(0));
        pad = true;
        Assert.That(KeyTable.PromptPriority, Is.EqualTo(2));
        KeyTable.GamepadUse = null;
        Assert.That(KeyTable.PromptPriority, Is.EqualTo(0), "no option hook: the keyboard");
    }
}
