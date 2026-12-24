using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The on-screen keyboard platform dispatch (<see cref="OskPlatform"/>): which keyboard each platform gets (the display
/// server's own on android/web, Steam's floating keyboard on Linux when Steam asks for it, none on Windows or desktop Linux
/// outside Steam or headless), the steam:// links SDL3's X11 driver uses, and that a link goes out once per focus change,
/// never per frame.
/// </summary>
public class OskPlatformTests
{
    static Func<string, string> Env(params (string Name, string Value)[] vars) => name =>
    {
        foreach (var (n, v) in vars) if (n == name) return v;
        return null;
    };

    [Test]
    public void EachPlatformGetsItsKeyboard()
    {
        var none = Env();
        var deck = Env(("SteamDeck", "1"));
        var bigPicture = Env(("SDL_ENABLE_STEAM_SCREEN_KEYBOARD", "1"));
        var offOnDeck = Env(("SDL_ENABLE_STEAM_SCREEN_KEYBOARD", "0"), ("SteamDeck", "1"));
        var falseWord = Env(("SteamDeck", "false"));

        // android / web: the display server has its own keyboard, on any OS flag and with or without Steam
        Assert.That(OskPlatform.Choose(nativeSupported: true, isLinux: false, headless: false, none), Is.EqualTo(OskPath.Native));
        Assert.That(OskPlatform.Choose(true, true, false, deck), Is.EqualTo(OskPath.Native));
        // Linux under Steam (Deck, Big Picture / Game Mode): Steam's keyboard
        Assert.That(OskPlatform.Choose(false, true, false, deck), Is.EqualTo(OskPath.Steam));
        Assert.That(OskPlatform.Choose(false, true, false, bigPicture), Is.EqualTo(OskPath.Steam));
        // an explicit SDL_ENABLE_STEAM_SCREEN_KEYBOARD=0 wins over SteamDeck=1; "false" is false (SDL_GetStringBoolean)
        Assert.That(OskPlatform.Choose(false, true, false, offOnDeck), Is.EqualTo(OskPath.None));
        Assert.That(OskPlatform.Choose(false, true, false, falseWord), Is.EqualTo(OskPath.None));
        // desktop Linux outside Steam, Windows (even with the variables), headless runs: none
        Assert.That(OskPlatform.Choose(false, true, false, none), Is.EqualTo(OskPath.None));
        Assert.That(OskPlatform.Choose(false, false, false, deck), Is.EqualTo(OskPath.None));
        Assert.That(OskPlatform.Choose(false, true, true, deck), Is.EqualTo(OskPath.None));
        Assert.That(OskPlatform.Choose(true, false, true, none), Is.EqualTo(OskPath.None));
    }

    [Test]
    public void SteamLinksAreSdlsForm()
    {
        Assert.That(OskPlatform.SteamOpenUrl(10, 20, 300, 40, 0),
            Is.EqualTo("steam://open/keyboard?XPosition=10&YPosition=20&Width=300&Height=40&Mode=0"));
        Assert.That(OskPlatform.SteamOpenUrl(-5, 7, -1, 0, 3),
            Is.EqualTo("steam://open/keyboard?XPosition=-5&YPosition=7&Width=0&Height=0&Mode=3"));
        Assert.That(OskPlatform.SteamCloseUrl, Is.EqualTo("steam://close/keyboard"));

        Assert.That(OskPlatform.DigitsOnly("0-9"), Is.True);
        Assert.That(OskPlatform.DigitsOnly("0123456789"), Is.True);
        Assert.That(OskPlatform.DigitsOnly(null), Is.False);
        Assert.That(OskPlatform.DigitsOnly(""), Is.False);
        Assert.That(OskPlatform.DigitsOnly("^0-9"), Is.False);
        Assert.That(OskPlatform.DigitsOnly("A-Za-z0-9"), Is.False);
        Assert.That(OskPlatform.DigitsOnly("-"), Is.False);
    }

    [TestCase("0-9 \\,^ ", true)]
    [TestCase("0-9", true)]
    [TestCase("0-9,", true)]
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("^0-9", false)]
    [TestCase("^ ", false)]
    [TestCase(", ", false)]
    [TestCase("A-Za-z0-9", false)]
    public void Money_fields_take_the_number_keyboard_of_the_device(string restrict, bool amount) =>
        Assert.That(OskPlatform.AmountOnly(restrict), Is.EqualTo(amount));

    [Test]
    public void Steams_keyboard_for_a_money_field_stays_the_text_one()
    {
        var target = PadVirtualKeyboard.ForTextField(Field(Movie(), "1,000", restrict: "0-9 \\,^ "));
        Assert.That((target.Amount, target.Numeric, OskPlatform.SteamMode(target)), Is.EqualTo((true, false, 0)));
    }

    static Player Movie()
    {
        var layout = new JsonObject
        {
            ["movie"] = "t",
            ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(),
            ["root"] = new JsonObject(),
        };
        return new Player(new Runtime(), layout);
    }

    static AsTextField Field(Player p, string text, bool password = false, bool multiline = false, string restrict = null)
    {
        var tf = (AsTextField)p.RT.GetClass("flash.text.TextField").Construct();
        tf.type = "input";
        tf.text = text;
        tf.displayAsPassword = password;
        tf.multiline = multiline;
        tf.restrict = restrict;
        p.Stage.addChild(tf);
        return tf;
    }

    [Test]
    public void SteamLinkGoesOutOncePerFocusNeverPerFrame()
    {
        var links = new List<string>();
        var osk = new PadVirtualKeyboard(
            t => links.Add(OskPlatform.SteamOpenUrl(100, 200, 160, 20, OskPlatform.SteamMode(t))),
            () => links.Add(OskPlatform.SteamCloseUrl));

        var p = Movie();
        var id = Field(p, "hero");
        var pw = Field(p, "hunter2", password: true);
        var chat = Field(p, "hi", multiline: true);
        var count = Field(p, "1", restrict: "0-9");

        void Frames(int n, bool pad, AsTextField focus)
        {
            for (int i = 0; i < n; i++) osk.Sync(pad, focus, () => PadVirtualKeyboard.ForTextField(focus));
        }

        Frames(120, false, id);                     // keyboard/mouse session: nothing
        Assert.That(links, Is.Empty);
        Frames(120, true, id);                      // pad focus on the id field: one open, single line
        Frames(120, true, pw);                      // the password field: one open, single line, no text in the link
        Frames(120, true, chat);                    // chat: multiple lines
        Frames(120, true, count);                   // a count field (restrict 0-9): numeric pad
        Frames(120, true, null);                    // blur: one close
        Frames(120, false, null);                   // pad gone with nothing shown: nothing

        Assert.That(links, Is.EqualTo(new[]
        {
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=0",
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=0",
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=1",
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=3",
            "steam://close/keyboard",
        }));
        Assert.That(links.Exists(l => l.Contains("hunter2", StringComparison.Ordinal)), Is.False, "field text never goes into a link");
        Assert.That(PadVirtualKeyboard.ForTextField(pw).Password, Is.True, "the field keeps its own mask");
    }

    [Test]
    public void TabGapKeepsSteamKeyboardOpenBlurAndPadLossCloseIt()
    {
        int shows = 0, hides = 0;
        var steam = new PadVirtualKeyboard(_ => shows++, () => hides++, hideGraceFrames: 3);
        var p = Movie();
        var id = Field(p, "hero");
        var pw = Field(p, "hunter2", password: true);
        Func<PadVirtualKeyboard.Target> read = () => PadVirtualKeyboard.ForTextField(id);

        steam.Sync(true, id, read);
        steam.Sync(true, null, read);               // Tab: one frame with no focus
        steam.Sync(true, pw, read);                 // the next field: one more open, no close in between
        Assert.That((shows, hides), Is.EqualTo((2, 0)));

        for (int i = 0; i < 3; i++) steam.Sync(true, null, read);
        Assert.That((hides, steam.Shown), Is.EqualTo((0, true)), "inside the grace");
        steam.Sync(true, null, read);               // a real blur: closes after the grace
        for (int i = 0; i < 60; i++) steam.Sync(true, null, read);
        Assert.That((shows, hides, steam.Shown), Is.EqualTo((2, 1, false)));

        steam.Sync(true, id, read);
        steam.Sync(false, id, read);                // the pad stops being used: closes at once
        Assert.That((shows, hides, steam.Shown), Is.EqualTo((3, 2, false)));

        // the display server's own keyboard (no grace) keeps hiding on the first blurred frame
        int nativeHides = 0;
        var native = new PadVirtualKeyboard(_ => { }, () => nativeHides++);
        native.Sync(true, id, read);
        native.Sync(true, null, read);
        Assert.That(nativeHides, Is.EqualTo(1));
    }

    [Test]
    public void SouthReopensSteamKeyboardOncePerPressOnTheSameFieldOnly()
    {
        var links = new List<string>();
        var osk = new PadVirtualKeyboard(
            t => links.Add(OskPlatform.SteamOpenUrl(100, 200, 160, 20, OskPlatform.SteamMode(t))),
            () => links.Add(OskPlatform.SteamCloseUrl), hideGraceFrames: 3);
        var p = Movie();
        var id = Field(p, "hero");
        var pw = Field(p, "hunter2", password: true);
        Func<PadVirtualKeyboard.Target> readId = () => PadVirtualKeyboard.ForTextField(id);
        Func<PadVirtualKeyboard.Target> readPw = () => PadVirtualKeyboard.ForTextField(pw);

        // nothing shown yet: a press sends nothing (Sync opens on the focus)
        Assert.That(osk.Reopen(id, readId), Is.False);
        osk.Sync(true, id, readId);
        Assert.That(links, Has.Count.EqualTo(1));

        // Steam's keyboard closed itself (its Enter / close button); the field keeps focus, so frames send nothing
        for (int i = 0; i < 120; i++) osk.Sync(true, id, readId);
        Assert.That(links, Has.Count.EqualTo(1), "no link per frame");

        // each South press: one open link, the keyboard stays shown for the same field, no close
        Assert.That(osk.Reopen(id, readId), Is.True);
        for (int i = 0; i < 120; i++) osk.Sync(true, id, readId);
        Assert.That(osk.Reopen(id, readId), Is.True);
        Assert.That(links, Has.Count.EqualTo(3));
        Assert.That((osk.Shown, osk.ShownOwner), Is.EqualTo((true, (object)id)));

        // a press while another field has focus (or none) sends nothing; Sync opens the new field once
        Assert.That(osk.Reopen(pw, readPw), Is.False);
        Assert.That(osk.Reopen(null, readPw), Is.False);
        osk.Sync(true, pw, readPw);
        Assert.That(links, Has.Count.EqualTo(4));

        // a press inside the Tab grace (focus empty) sends nothing and the blur still closes after the grace
        for (int i = 0; i < 2; i++) osk.Sync(true, null, readPw);
        Assert.That(osk.Reopen(null, readPw), Is.False);
        for (int i = 0; i < 2; i++) osk.Sync(true, null, readPw);
        Assert.That(links, Is.EqualTo(new[]
        {
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=0",
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=0",
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=0",
            "steam://open/keyboard?XPosition=100&YPosition=200&Width=160&Height=20&Mode=0",
            "steam://close/keyboard",
        }));
        Assert.That(links.Exists(l => l.Contains("hunter2", StringComparison.Ordinal)), Is.False);
    }
}
