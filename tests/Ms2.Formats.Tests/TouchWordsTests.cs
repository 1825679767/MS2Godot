using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The words for a finger in place of the client's mouse and key words (<see cref="TouchWords"/>).</summary>
[DataFixture]
public class TouchWordsTests
{
    [TestCase("Double-click to open.", "Touch and hold to open.")]
    [TestCase("You can right-click the item to equip it.", "You can touch and hold the item to equip it.")]
    [TestCase("Use the mouse wheel to zoom.", "Use two fingers to zoom.")]
    [TestCase("<font color='#ffd200'>Right-click</font> to use", "<font color='#ffd200'>Touch and hold</font> to use")]
    [TestCase("Line one\\nLeft-click to select", "Line one\\nTap to select")]
    [TestCase("Doppelklicke, um es zu öffnen.", "Lange tippen, um es zu öffnen.")]
    [TestCase("Clique duas vezes para abrir.", "Toque e segure para abrir.")]
    [TestCase("Clique no item com o botão direito para usar.", "Toque e segure no item para usar.")]
    [TestCase("Passe o mouse sobre o ícone.", "Toque e segure o ícone.")]
    [TestCase("With the click of a mouse", "With a tap")]
    [TestCase("Double-click and open the window.", "Touch and hold to open the window.")]
    [TestCase("Move it by left-clicking and dragging.", "Move it by dragging.")]
    [TestCase("Mit einem Linksklick bearbeiten", "Durch Tippen bearbeiten")]
    [TestCase("durch Linksklick und Ziehen", "durch Ziehen")]
    [TestCase("ダブルクリックまたは右クリックで開きます。", "長押しで開きます。")]
    [TestCase("アイコンにマウスカーソルを乗せれば", "アイコンを長押しすれば")]
    [TestCase("双击或右击打开", "长按打开")]
    [TestCase("把鼠标移到道具图标上即可查看", "长按道具图标即可查看")]
    [TestCase("鼠标移动至图章上方可查看", "长按图章可查看")]
    [TestCase("ダブルクリックで開きます。", "長押しで開きます。")]
    [TestCase("双击打开", "长按打开")]
    [TestCase("\uB9C8\uC6B0\uC2A4 \uC62C\uB824 \uBA54\uB274 \uD3BC\uCE58\uAE30", "\uB20C\uB7EC\uC11C \uBA54\uB274 \uD3BC\uCE58\uAE30")]
    [TestCase("\uC6B0\uD074\uB9AD \uB610\uB294 \uB4DC\uB798\uADF8\uD574\uC11C\\n\uBB34\uAE30 \uC2AC\uB86F\uC5D0 \uC7A5\uCC29\uD558\uAE30", "\uAE38\uAC8C \uB204\uB974\uAC70\uB098 \uB4DC\uB798\uADF8\uD574\uC11C\\n\uBB34\uAE30 \uC2AC\uB86F\uC5D0 \uC7A5\uCC29\uD558\uAE30")]
    [TestCase("\uC544\uC774\uD15C\uC744 \uB354\uBE14\uD074\uB9AD \uD6C4, \uC120\uD0DD\uD55C\uB2E4", "\uC544\uC774\uD15C\uC744 \uAE38\uAC8C \uB204\uB978 \uD6C4, \uC120\uD0DD\uD55C\uB2E4")]
    [TestCase("\uC544\uC774\uD15C\uC744 \uB354\uBE14\uD074\uB9AD\uD55C \uD6C4, \uC120\uD0DD\uD55C\uB2E4", "\uC544\uC774\uD15C\uC744 \uAE38\uAC8C \uB204\uB978 \uD6C4, \uC120\uD0DD\uD55C\uB2E4")]
    [TestCase("\uC544\uC774\uD15C\uC744 \uB354\uBE14\uD074\uB9AD\uD558\uACE0 \uC120\uD0DD\uD558\uBA74", "\uC544\uC774\uD15C\uC744 \uAE38\uAC8C \uB204\uB974\uACE0 \uC120\uD0DD\uD558\uBA74")]
    [TestCase("\uC544\uC774\uCF58\uC5D0 \uB9C8\uC6B0\uC2A4 \uCEE4\uC11C\uB97C \uC62C\uB9AC\uBA74", "\uC544\uC774\uCF58\uC744 \uAE38\uAC8C \uB204\uB974\uBA74")]
    [TestCase("\uB9C8\uC6B0\uC2A4 \uC88C\uD074\uB9AD \uD6C4 \uB4DC\uB798\uADF8\uD558\uBA74", "\uB204\uB978 \uD6C4 \uB4DC\uB798\uADF8\uD558\uBA74")]
    [TestCase("\uB9C8\uC6B0\uC2A4\uB85C \uB4DC\uB798\uADF8\uD574\uC11C \\n\uC544\uC774\uD15C \uC62C\uB9AC\uAE30", "\uB4DC\uB798\uADF8\uD574\uC11C \\n\uC544\uC774\uD15C \uC62C\uB9AC\uAE30")]
    [TestCase("\uB9C8\uC6B0\uC2A4\uD720\uC744 \uC870\uC815\uD558\uBA74", "\uB450 \uC190\uAC00\uB77D\uC73C\uB85C \uC870\uC815\uD558\uBA74")]
    [TestCase("Right-click on a character to trade.", "Touch and hold a character to trade.")]
    [TestCase("Klicke mit rechts auf seinen Charakter.", "Tippe lange auf seinen Charakter.")]
    [TestCase("\uCE90\uB9AD\uD130\uB97C \uC6B0\uD074\uB9AD > 2", "\uCE90\uB9AD\uD130\uB97C \uAE38\uAC8C \uB204\uB974\uAE30 > 2")]
    public void MouseWordsBecomeAFingers(string text, string want) => Assert.That(TouchWords.Swapped(text), Is.EqualTo(want));

    /// <summary>Texts without a mouse word, and those that ask for what no finger does, are the same string: never half swapped.</summary>
    [TestCase("")]
    [TestCase("A mouse lives in this wheel house.")]
    [TestCase("Shift + left-click to link the item, right-click to use it.")]
    [TestCase("\uC88C\uCE21 \uC2A4\uD2F1\uC744 \uB354\uBE14\uD074\uB9AD")]
    [TestCase("Double-click the left stick to run.")]
    [TestCase("左スティックのダブルクリック")]
    [TestCase("Equip it by right-clicking along with the skin tab shortcut.")]
    [TestCase("<FONT color='#FFD200'>[{0}]</FONT> + <FONT color='#FFFFFF'>Mouse <FONT color='#FFD200'>right-click</FONT> to equip to the Skin tab.</FONT>")]
    [TestCase("\uC7A5\uCC29 \uB2E8\uCD95\uD0A4\uC640 \uD568\uAED8 \uC6B0\uD074\uB9AD\uD558\uBA74")]
    public void OtherTextsStay(string text) => Assert.That(TouchWords.Swapped(text), Is.SameAs(text));

    /// <summary>A guide's sentence names the touch button or the stick in place of the key; the caps show the action's own name.</summary>
    [TestCase("While moving, press the [[keyAction:jump]] button to jump forward", "While moving, press the [[keyText:<jump>]] button to jump forward")]
    [TestCase("Press the [[keyAction:get]] key to pick up the $item:30000439$", "Press the [[keyText:<get>]] button to pick up the $item:30000439$")]
    [TestCase("Press 2 directional keys at the same time to move diagonally.", "Push the stick between two directions to move diagonally.")]
    [TestCase("Use your directional keys [[keyAction:moveUp]][[keyAction:moveLeft]][[keyAction:moveDown]][[keyAction:moveRight]] to move where the arrow is pointing.", "Use the stick [[keyText:Up]][[keyText:Left]][[keyText:Down]][[keyText:Right]] to move where the arrow is pointing.")]
    [TestCase("Press the [[keyAction:moveUp]] key to climb the ladder.", "Push the stick [[keyText:Up]] to climb the ladder.")]
    [TestCase("Press [[keyAction:install]] or Furnish to switch to Build Mode", "Press Furnish to switch to Build Mode")]
    [TestCase("Press the [[keyText:Esc]] key and close the portrait camera window.", "Press the [[keyText:X]] button and close the portrait camera window.")]
    [TestCase("Bewege dich mithilfe der Richtungstasten [[keyAction:moveUp]][[keyAction:moveLeft]][[keyAction:moveDown]][[keyAction:moveRight]] vor dem Schrank.", "Bewege dich mit dem Stick [[keyText:Up]][[keyText:Left]][[keyText:Down]][[keyText:Right]] vor dem Schrank.")]
    [TestCase("Drücke beim Bewegen [[keyAction:jump]], um zu springen.", "Drücke beim Bewegen [[keyText:<jump>]], um zu springen.")]
    [TestCase("Use [[keyAction:moveUp]][[keyAction:moveLeft]][[keyAction:moveDown]][[keyAction:moveRight]] para se mover", "Use o analógico [[keyText:Up]][[keyText:Left]][[keyText:Down]][[keyText:Right]] para se mover")]
    [TestCase("方向キー [[keyAction:moveUp]][[keyAction:moveLeft]][[keyAction:moveDown]][[keyAction:moveRight]] を使って矢印方向に移動する", "スティック[[keyText:Up]][[keyText:Left]][[keyText:Down]][[keyText:Right]] を使って矢印方向に移動する")]
    [TestCase("按方向键[[keyAction:moveUp]][[keyAction:moveLeft]][[keyAction:moveDown]][[keyAction:moveRight]]移动到箭头所指位置", "使用摇杆[[keyText:Up]][[keyText:Left]][[keyText:Down]][[keyText:Right]]移动到箭头所指位置")]
    [TestCase("\uBC29\uD5A5\uD0A4 [[keyAction:moveUp]][[keyAction:moveLeft]][[keyAction:moveDown]][[keyAction:moveRight]] \uC774\uC6A9\uD574 \uD654\uC0B4\uD45C\uAC00 \uAC00\uB9AC\uD0A4\uB294 \uACF3\uC73C\uB85C \uC774\uB3D9\uD558\uAE30", "\uC2A4\uD2F1 [[keyText:Up]][[keyText:Left]][[keyText:Down]][[keyText:Right]] \uC774\uC6A9\uD574 \uD654\uC0B4\uD45C\uAC00 \uAC00\uB9AC\uD0A4\uB294 \uACF3\uC73C\uB85C \uC774\uB3D9\uD558\uAE30")]
    [TestCase("[[keyAction:moveUp]]\uD0A4\uB97C \uB20C\uB7EC \uC0AC\uB2E4\uB9AC \uC62C\uB77C\uAC00\uAE30", "\uC2A4\uD2F1\uC744 [[keyText:Up]] \uCABD\uC73C\uB85C \uBC00\uC5B4 \uC0AC\uB2E4\uB9AC \uC62C\uB77C\uAC00\uAE30")]
    public void AGuidesSentenceNamesTheButton(string text, string want) => Assert.That(TouchWords.GuideSwapped(text, name => "<" + name + ">"), Is.EqualTo(want));

    /// <summary>A sentence with a key no finger has, a pad's sentence, the key to a door, and an action the key settings have no
    /// name for: the same string, never half changed.</summary>
    [TestCase("When you're in danger, press the [[keyAction:actionSlot9]] key to use your item.")]
    [TestCase("After pressing the [[keyAction:gamePadMouseMode]] button and switching to mouse mode, use the right joystick to equip your weapon")]
    [TestCase("Press [[keyAction:jump]], then [[keyAction:actionSlot1]].")]
    [TestCase("Find the key to the suite.")]
    [TestCase("[[icon:questaccept]]Go through the [[icon:portal_arrow]] portal")]
    [TestCase("")]
    public void OtherGuideTextsStay(string text) => Assert.That(TouchWords.GuideSwapped(text, name => "<" + name + ">"), Is.SameAs(text));

    [Test]
    public void AnActionWithoutANameKeepsItsKey()
    {
        const string text = "Hop with the [[keyAction:jump]] key.";
        Assert.That(TouchWords.GuideSwapped(text, _ => ""), Is.SameAs(text));
        Assert.That(TouchWords.GuideSwapped(text, name => "<" + name + ">"), Is.EqualTo("Hop with the [[keyText:<jump>]] button."));
    }

    /// <summary>The caps have the names of the key settings' language: after a change of it a known sentence is made again.</summary>
    [Test]
    public void AGuidesCapsFollowTheLanguage()
    {
        const string text = "Press the [[keyAction:jump]] button to hop";
        Assert.That(TouchWords.GuideSwapped(text, name => "a " + name), Does.Contain("[[keyText:a jump]]"));
        Assert.That(TouchWords.GuideSwapped(text, name => "b " + name), Does.Contain("[[keyText:b jump]]"));
    }

    [TestCase("$s_tooltip_minimap_worldmap", "<FONT size='15' >World Map [M]</FONT>\\nView it.", "<FONT size='15' >World Map</FONT>\\nView it.")]
    [TestCase("s_accept", "Accept\\n($key:57$)|Decline\\n($key:1$)", "Accept|Decline")]
    [TestCase("s_quit", "Quit:$key:1$", "Quit")]
    [TestCase("s_warehouse_accept", "Accept\\n(Space)|Decline\\n(ESC)", "Accept|Decline")]
    [TestCase("s_other", "Accept\\n(Space)", "Accept\\n(Space)")]
    [TestCase("$s_mouse_guide_left", "Left-click", "Left-click")]
    [TestCase("$s_cameraedit_desc_char_rightclick", "Rotate with the right mouse button", "Drag to rotate.")]
    [TestCase("$s_cameraedit_desc_char_wheel", "滚轮缩放", "用双指放大或缩小。")]
    public void ATextKnownByItsKey(string key, string text, string want) => Assert.That(TouchWords.Swapped(key, text, "en"), Is.EqualTo(want));

    /// <summary>A key's text is kept with the text it was made from: after a change of language it is made again.</summary>
    [Test]
    public void AKeysTextFollowsTheLanguage()
    {
        const string key = "$s_cameraedit_desc_custom_wheel";
        Assert.That(TouchWords.Swapped(key, "Mouse wheel", "en"), Is.EqualTo("Use two fingers to change the size."));
        Assert.That(TouchWords.Swapped(key, "Mausrad", "de"), Does.StartWith("Größe"));
        Assert.That(TouchWords.Swapped(key, "Mouse wheel", "en"), Is.EqualTo("Use two fingers to change the size."));
    }

    [TestCase("Press the X key while atop your mount.", true)]
    [TestCase("Press Tab to enlarge the minimap.", true)]
    [TestCase("The table is stable.", false)]
    public void ASentenceNamesAKey(string text, bool names) => Assert.That(TouchWords.NamesKey(text), Is.EqualTo(names));

    /// <summary>A pad's stick is meant, not the letters inside an item's name.</summary>
    [Test]
    public void ANameThatHoldsTheWordStickIsSwapped() =>
        Assert.That(TouchWords.Swapped("ミスティック箱をダブルクリック"), Is.EqualTo("ミスティック箱を長押し"));

    sealed class OwnCopy : System.Runtime.Loader.AssemblyLoadContext { }

    /// <summary>A PC asks "was it a finger?" for its first text: that does not build the hundred rules (0.8 MB, 20 to 55 ms).</summary>
    [Test]
    public void AskingForTheSwitchBuildsNoRules()
    {
        // a copy of the assembly of our own: nothing in it has run yet
        var words = new OwnCopy().LoadFromAssemblyPath(typeof(TouchWords).Assembly.Location).GetType(typeof(TouchWords).FullName!)!;
        var shown = words.GetMethod(nameof(TouchWords.Shown), new[] { typeof(string) })!.CreateDelegate<Func<string, string>>();
        long before = GC.GetAllocatedBytesForCurrentThread();
        string text = shown("Double-click to open.");
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(text, Is.EqualTo("Double-click to open."));
        Assert.That(bytes, Is.LessThan(100_000));
    }

    /// <summary>A tooltip asks again for each part it draws: a text already known costs nothing.</summary>
    [Test]
    public void AKnownTextAllocatesNothing()
    {
        const string text = "Double-click to open this one.", key = "$s_known_text";
        TouchWords.Swapped(text); TouchWords.Swapped(key, text, "en");
        long least = long.MaxValue;
        for (int t = 0; t < 5; t++)      // another fixture may empty the memory in between
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) { TouchWords.Swapped(text); TouchWords.Swapped(key, text, "en"); }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.Zero);
    }

    // what a table's reader puts in later, and the tags: the same before and after
    static readonly Regex Marks = new(@"\{\d+\}|\[\[[^\]]*\]\]|\$(?!key:)[A-Za-z]+(?::[^$]*)?\$|<[^<>]*>");
    static readonly string[] Tables = { "korflash", "stringcommon", "koritemdescription", "loadingdescription", "stringguide", "stringmail", "script" };

    /// <summary>Every text the rule reaches, in one language: a changed text names no mouse any more and has all its tags and marks;
    /// one that still names the mouse is about the mouse, asks for more than a finger does, or is one of a few not known.</summary>
    [GameData]
    [TestCase("en")]
    [TestCase("de")]
    [TestCase("pt")]
    [TestCase("jp")]
    [TestCase("cn")]
    [TestCase("kr")]
    public void EveryTextOfTheData(string language)
    {
        var packs = new PackSet(DataSets.Dir());
        // without its folder the tables hand out the English texts: that would test English again
        if (!packs.Exists("Xml", $"string/{language}/korflash.xml")) Assert.Ignore($"this data set has no {language} texts");
        var text = new GameStrings(packs, language);
        var seen = new HashSet<string>();
        var bad = new List<string>();
        var unknown = new List<string>();
        int swapped = 0;
        foreach (var table in Tables)
            foreach (var row in text.Rows(table))
            {
                var key = ((string)row.Attribute("key") ?? (string)row.Attribute("id") ?? (string)row.Attribute("name") ?? "").TrimStart('$');
                foreach (var a in row.Attributes())
                {
                    if (a.Value.Length < 4 || !seen.Add(key + "\t" + a.Value)) continue;
                    var shown = TouchWords.Swapped(key, a.Value, language);
                    if (ReferenceEquals(shown, a.Value) || shown == a.Value)
                    {
                        if (TouchWords.NamesMouse(shown) && !TouchWords.Stays(key) && !TouchWords.AsksForMore(shown)) unknown.Add($"{table} {key}: {shown}");
                        continue;
                    }
                    swapped++;
                    if (TouchWords.NamesMouse(shown)) bad.Add($"{table} {key} names the mouse: {shown}");
                    if (shown.Contains("$key:")) bad.Add($"{table} {key} names a key: {shown}");
                    // a sentence of ours has no colours
                    if (!TouchWords.HasOwn(key) && !Marks.Matches(shown).Select(m => m.Value).SequenceEqual(Marks.Matches(a.Value).Select(m => m.Value)))
                        bad.Add($"{table} {key} lost a mark: {a.Value} -> {shown}");
                }
            }
        if (seen.Count == 0) Assert.Ignore($"this data set has no {language} texts");
        TestContext.Out.WriteLine($"{language}: {seen.Count} texts, {swapped} swapped, {unknown.Count} not known");
        foreach (var u in unknown) TestContext.Out.WriteLine("  " + u);
        Assert.That(bad, Is.Empty);
        Assert.That(swapped, Is.GreaterThan(20));
        Assert.That(unknown, Is.Empty);
    }
}

/// <summary>What the tables hand out while the last input was a finger: the switch is one for the whole process.</summary>
[TestFixture, NonParallelizable]
public class TouchWordsSwitchTests
{
    [TearDown]
    public void Off() => TouchWords.On = false;

    [Test]
    public void OnlyWhileAFingerWasLast()
    {
        const string text = "Double-click to open.";
        Assert.That(TouchWords.Shown(text), Is.SameAs(text));
        Assert.That(TouchWords.Shown("$s_x", text, "en"), Is.SameAs(text));
        TouchWords.On = true;
        Assert.That(TouchWords.Shown(text), Is.EqualTo("Touch and hold to open."));
        TouchWords.On = false;
        Assert.That(TouchWords.Shown(text), Is.SameAs(text));
    }

    [Test]
    public void AGuidesSentenceOnlyWhileAFingerWasLast()
    {
        const string text = "Press the [[keyAction:jump]] key to jump.";
        Assert.That(TouchWords.GuideShown(text, _ => "Jump"), Is.SameAs(text));
        TouchWords.On = true;
        Assert.That(TouchWords.GuideShown(text, _ => "Jump"), Is.EqualTo("Press the [[keyText:Jump]] button to jump."));
        TouchWords.On = false;
        Assert.That(TouchWords.GuideShown(text, _ => "Jump"), Is.SameAs(text));
    }

    [Test]
    public void ACommonTextDropsItsKeyForAFinger()
    {
        var rows = new Dictionary<string, string> { ["s_accept"] = "Accept\\n($key:57$)" };
        var common = GameStrings.Common(rows, new Dictionary<string, string> { ["57"] = "Space" });
        Assert.That(common("s_accept"), Is.EqualTo("Accept\n(Space)"));
        TouchWords.On = true;
        Assert.That(common("s_accept"), Is.EqualTo("Accept"));
        Assert.That(rows["s_accept"], Is.EqualTo("Accept\\n($key:57$)"), "the table is as read");
        TouchWords.On = false;
        Assert.That(common("s_accept"), Is.EqualTo("Accept\n(Space)"));
    }

    [Test]
    public void ATipAboutAKeyGivesWay()
    {
        var tips = new LoadingTipTable(new[]
        {
            ("0-0-0-0-0-0", "0-0-0-0-0-0", "Press the X key to jump."),
            ("0-0-0-0-0-0", "0-0-0-0-0-0", "Shift + right-click an item to link it."),
            ("0-0-0-0-0-0", "0-0-0-0-0-0", "Double-click a box to open it."),
        });
        HashSet<string> Picked() => Enumerable.Range(0, 60).Select(i => tips.Pick(new Random(i))).ToHashSet();
        Assert.That(Picked(), Has.Count.EqualTo(3));
        TouchWords.On = true;
        Assert.That(Picked(), Is.EquivalentTo(new[] { "Touch and hold a box to open it." }));
    }

    /// <summary>With no other tip to pick the first one is shown.</summary>
    [Test]
    public void TheOnlyTipStays()
    {
        TouchWords.On = true;
        var tips = new LoadingTipTable(new[] { ("0-0-0-0-0-0", "0-0-0-0-0-0", "Press the X key to jump.") });
        Assert.That(tips.Pick(new Random(1)), Is.EqualTo("Press the X key to jump."));
    }
}
