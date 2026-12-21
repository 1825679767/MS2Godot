using Ms2.Formats.Pack;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The game pad kind (CMS2InputService::DetectGamePad @0x140d8be40) and its key table users: the pad default files
/// (FUN_141429e60, keytable.cpp:500-565) and the HUD key text (FUN_141431820, keytable.cpp:2478). Ids and structure only.</summary>
[DataFixture]
public class PadKindTests
{
    static KeyTable Keys()
    {
        var d = DataSets.Dir();
        return new KeyTable(new PackSet(d), "en");
    }

    [TestCase(true, true, true, true, PadKinds.XInput)]
    [TestCase(true, true, false, true, PadKinds.Dual)]
    [TestCase(true, true, false, false, PadKinds.None)]
    [TestCase(false, true, true, true, PadKinds.None)]
    [TestCase(true, false, true, true, PadKinds.None)]
    public void DetectFollowsTheClientsOrder(bool enabled, bool feature, bool xinput, bool di, int expect) =>
        Assert.That(PadKinds.Detect(enabled, feature, xinput, di), Is.EqualTo(expect));

    [Test]
    [GameData]
    public void KeyTextIsEmptyWhileThePadIsNotInUse()
    {
        var k = Keys();
        Assert.That(k.GamepadKeyText(0x96, false, 2), Is.EqualTo(""));
        Assert.That(k.GamepadKeyText(0x96, false, 1), Is.EqualTo(""));
    }

    [Test]
    [GameData]
    public void DualPadReadsTheShoulderKeysAsL1L2R1R2AndNothingElse()
    {
        var k = Keys();
        Assert.That(new[] { 0x96, 0x97, 0x98, 0x99 }.Select(x => k.GamepadKeyText(x, true, 2)), Is.EqualTo(new[] { "L1", "L2", "R1", "R2" }));
        Assert.That(k.GamepadKeyText(0x9a, true, 2), Is.EqualTo(""));
    }

    [Test]
    [GameData]
    public void OtherPadsReadTheKeysOwnName()
    {
        var k = Keys();
        Assert.That(k.GamepadKeyText(0x96, true, 1), Is.EqualTo(k.GetKeyName(0x96)));
        Assert.That(k.GamepadKeyText(0x96, true, 0), Is.EqualTo(k.GetKeyName(0x96)));
    }

    [TestCase(1)]
    [TestCase(2)]
    [GameData]
    public void PadDefaultsTouchOnlyPadKeysAndAreSentToTheServer(int kind)
    {
        var k = Keys();
        var before = k.SnapshotBindings().ToDictionary(b => b.Key);
        int sent = 0;
        k.KeysSentToServer += _ => sent++;
        if (!k.LoadDefaultPadKeys(kind)) Assert.Fail("the pad default file is not in the pack");
        Assert.That(sent, Is.EqualTo(1));
        foreach (var b in k.SnapshotBindings())
            if (!KeyTable.IsGamepadKey(b.Key))
                Assert.That((b.Type, b.Code, b.Priority), Is.EqualTo((before[b.Key].Type, before[b.Key].Code, before[b.Key].Priority)), $"key {b.Key:x}");
        Assert.That(k.SnapshotBindings().Any(b => KeyTable.IsGamepadKey(b.Key) && b.Type != 0), "the file binds some pad key");
    }

    static bool AnyPadKeyBound(KeyTable k) => k.SnapshotBindings().Any(b => KeyTable.IsGamepadKey(b.Key) && b.Type != 0);

    [Test]
    [GameData]
    public void TheServersDefaultFlagLoadsThePadFileOnlyWithTheFeatureOn()
    {
        var off = Keys();
        off.Apply(UiFixture.NewCharacterKeyTable());
        var on = Keys();
        int kind = -1;
        on.Apply(UiFixture.NewCharacterKeyTable(), () => { kind = 2; return kind; });
        Assert.That(kind, Is.EqualTo(2), "the kind is asked once the defaults load");
        Assert.That(AnyPadKeyBound(on), "pad keys bound from the pad file");
        Assert.That(on.SnapshotBindings().Count(b => KeyTable.IsGamepadKey(b.Key) && b.Type != 0),
            Is.GreaterThan(off.SnapshotBindings().Count(b => KeyTable.IsGamepadKey(b.Key) && b.Type != 0)));
    }

    [Test]
    [GameData]
    public void EnablingThePadLoadsItsFileOnlyWhileNoKeyCarriesThePadMarker()
    {
        var k = Keys();
        int sent = 0; k.KeysSentToServer += _ => sent++;
        Assert.That(k.FindKeyByActionAndPriority(KeyTable.PadMarkerAction, 2), Is.EqualTo(0), "the keyboard defaults carry no pad marker");
        Assert.That(k.LoadDefaultPadKeysIfUnset(1), Is.True);
        Assert.That(sent, Is.EqualTo(1));
        Assert.That(k.FindKeyByActionAndPriority(KeyTable.PadMarkerAction, 2), Is.Not.EqualTo(0), "the pad file binds the marker action");
        Assert.That(k.LoadDefaultPadKeysIfUnset(1), Is.False, "the marker is set now: nothing loads again");
        Assert.That(sent, Is.EqualTo(1));
    }

    [TestCase("s_gamepad_notice_search_gamepad")]
    [TestCase("s_gameoption_input_reset_message")]
    [GameData]
    public void TheBoxTextsAreInTheCommonStringTable(string key)
    {
        var d = DataSets.Dir();
        Assert.That(new Ms2.Formats.World.GameStrings(new PackSet(d), "en").Common()(key), Is.Not.Null.And.Not.Empty);
    }

    [Test]
    [GameData]
    public void TheFirstDefaultTableSendsTheKeysOnceWhenTheHandlerIsSubscribedBeforeIt()
    {
        var k = Keys();
        int sent = 0; k.KeysSentToServer += _ => sent++;
        k.Apply(UiFixture.NewCharacterKeyTable(), () => 1);
        Assert.That(sent, Is.EqualTo(1), "the pad load sends once (keytable.cpp:560)");
        var off = Keys(); sent = 0; off.KeysSentToServer += _ => sent++;
        off.Apply(UiFixture.NewCharacterKeyTable());
        Assert.That(sent, Is.EqualTo(0), "no pad load, nothing sent");
    }
    // Godot's joypad names are SDL's gamepad names (drivers/sdl/joypad_sdl.cpp: SDL_GetGamepadName). The client's DetectGamePad takes
    // an XInput pad (kind 1) first, else the DirectInput8 one (kind 2): Steam Input's virtual pad is an XInput pad on Windows, and the
    // Steam Controller / Deck have the Xbox face layout; Linux's xpad driver names unmapped Xbox pads "... X-Box ... pad"; the
    // PlayStation pads and generic ones (SDL names them by VID/PID) are kind 2
    [TestCase("PS4 Controller", PadKinds.Dual)]
    [TestCase("PS5 Controller", PadKinds.Dual)]
    [TestCase("DualSense Wireless Controller", PadKinds.Dual)]
    [TestCase("DualSense Edge Wireless Controller", PadKinds.Dual)]
    [TestCase("Sony Interactive Entertainment Wireless Controller", PadKinds.Dual)]
    [TestCase("Nintendo Switch Pro Controller", PadKinds.Dual)]
    [TestCase("0x2dc8/0x6001", PadKinds.Dual)]
    [TestCase("Xbox 360 Controller", PadKinds.XInput)]
    [TestCase("Xbox Series X Controller", PadKinds.XInput)]
    [TestCase("XInput Controller", PadKinds.XInput)]
    [TestCase("Steam Virtual Gamepad", PadKinds.XInput)]
    [TestCase("Steam Controller", PadKinds.XInput)]
    [TestCase("Steam Deck", PadKinds.XInput)]
    [TestCase("Microsoft X-Box 360 pad", PadKinds.XInput)]
    [TestCase("Microsoft X-Box One pad", PadKinds.XInput)]
    [TestCase("Generic X-Box pad", PadKinds.XInput)]
    public void SdlPadNamesGiveTheClientsPadKind(string name, int kind) =>
        Assert.That(new PadKindCache(() => new[] { name }).Kind, Is.EqualTo(kind), name);

    // The first login's default load (OnKeyTable mode 0) took the pad kind of that moment; the table went to the server (mode 2) and
    // comes back with the next login's KeyTable packet
    static Ms2.Net.Packets.ServerKeyTable SavedTable(int kindAtFirstLogin)
    {
        var first = Keys();
        first.Apply(UiFixture.NewCharacterKeyTable(), () => kindAtFirstLogin);
        var saved = new Ms2.Net.Packets.ServerKeyTable();
        saved.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(0, false, first.SnapshotBindings(), 0,
            System.Array.Empty<System.Collections.Generic.IReadOnlyList<(int, Ms2.Net.Packets.QuickSlotEntry)>>())));
        return saved;
    }

    static KeyTable SavedAndLoggedInAgain(int kindAtFirstLogin)
    {
        var saved = SavedTable(kindAtFirstLogin);
        var next = Keys();
        next.Apply(saved, () => kindAtFirstLogin);
        Assert.That(next.FindKeyByActionAndPriority(KeyTable.PadMarkerAction, 2), Is.Not.EqualTo(0), "the saved table has pad rows");
        return next;
    }

    const long Jump = 0x493e1, Interact = 0x493e2, Triangle300033 = 0x49401, Cancel = 0x49409;

    // GitHub issue #128: the pad option was off (or no pad found) at the first login, so the Xbox file loaded and was saved; with a
    // PlayStation pad on, the table read on the PlayStation layout put cancel on the Cross, jump on the Square and interact on the
    // Circle, with the Circle drawn in the interact prompt. Turning the pad on with the PlayStation pad must give the PlayStation
    // file: Square interacts and is drawn, Cross jumps, Circle cancels
    [TestCase(PadKinds.None)]
    [TestCase(PadKinds.XInput)]
    [GameData]
    public void PlayStationPadOverAnUnchangedXboxTableTakesThePlayStationFile(int kindAtFirstLogin)
    {
        var k = SavedAndLoggedInAgain(kindAtFirstLogin);
        Assert.That(k.GetKeyAction(GamePadKeys.KeyOfButton(2, PadKinds.Dual)), Is.EqualTo(Jump), "before: the Xbox rows, Square jumps");
        int sent = 0; k.KeysSentToServer += _ => sent++;
        Assert.That(k.LoadDefaultPadKeysIfUnset(PadKinds.Dual), Is.True, "the PlayStation file loads");
        Assert.That(sent, Is.EqualTo(1), "and goes to the server");
        k.PadFeature = () => true;
        k.PadKind = () => PadKinds.Dual;
        AssertFace(k, PadKinds.Dual, "dual", Jump, Cancel, Interact, Triangle300033);
        Assert.That(k.LoadDefaultPadKeysIfUnset(PadKinds.Dual), Is.False, "the PlayStation rows are kept");
    }

    // A KeyTable packet in the game scene (OnKeyTable mode 0 after the build, the HUD's key table watch) applies the saved rows again;
    // the scene's pad check follows it as at the build: with a PlayStation pad and the pad option on, the Xbox rows of a table saved
    // while no pad was found give the PlayStation file; with the pad option off the saved rows stay as they came
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void LateKeyTableInTheSceneGetsTheScenesPadCheck(bool padOn)
    {
        var saved = SavedTable(PadKinds.None);
        var k = Keys();
        int sent = 0; k.KeysSentToServer += _ => sent++;
        k.ApplyInScene(saved, () => PadKinds.Dual, padOn ? () => PadKinds.Dual : null);
        k.PadFeature = () => true;
        k.PadKind = () => PadKinds.Dual;
        if (padOn)
        {
            Assert.That(sent, Is.EqualTo(1), "the PlayStation file goes to the server");
            AssertFace(k, PadKinds.Dual, "dual", Jump, Cancel, Interact, Triangle300033);
        }
        else
        {
            Assert.That(sent, Is.EqualTo(0), "pad option off: nothing loads");
            Assert.That(k.GetKeyAction(GamePadKeys.KeyOfButton(2, PadKinds.Dual)), Is.EqualTo(Jump), "the saved Xbox rows stay");
        }
    }

    // The mirror case: PlayStation rows saved, an Xbox pad on afterwards takes the Xbox file (its face rows on the Xbox layout)
    [Test]
    [GameData]
    public void XboxPadOverAnUnchangedPlayStationTableTakesTheXboxFile()
    {
        var k = SavedAndLoggedInAgain(PadKinds.Dual);
        Assert.That(k.LoadDefaultPadKeysIfUnset(PadKinds.XInput), Is.True);
        k.PadFeature = () => true;
        k.PadKind = () => PadKinds.XInput;
        AssertFace(k, PadKinds.XInput, "xbox", Jump, Cancel, Interact, Triangle300033);
    }

    // The Xbox path stays as it was: Xbox rows with an Xbox pad, or with no pad found, load nothing and send nothing
    [TestCase(PadKinds.XInput, PadKinds.XInput)]
    [TestCase(PadKinds.None, PadKinds.XInput)]
    [TestCase(PadKinds.None, PadKinds.None)]
    [TestCase(PadKinds.Dual, PadKinds.Dual)]
    [TestCase(PadKinds.Dual, PadKinds.None)]
    [GameData]
    public void MatchingOrUnknownPadKindLeavesTheSavedTable(int kindAtFirstLogin, int padKind)
    {
        var k = SavedAndLoggedInAgain(kindAtFirstLogin);
        var before = k.SnapshotBindings();
        int sent = 0; k.KeysSentToServer += _ => sent++;
        Assert.That(k.LoadDefaultPadKeysIfUnset(padKind), Is.False);
        Assert.That(sent, Is.EqualTo(0));
        Assert.That(k.SnapshotBindings(), Is.EqualTo(before));
    }

    // A face row the player changed is theirs: a layout row (the face buttons and their shoulder combos) that holds neither file's
    // row keeps every row
    [Test]
    [GameData]
    public void ChangedFaceRowIsLeftWithAPlayStationPad()
    {
        var k = SavedAndLoggedInAgain(PadKinds.None);
        Assert.That(k.TryGetBinding(GamePadKeys.South, out var b), Is.True);
        k.SetBinding(GamePadKeys.South, b.Type, Triangle300033, b.Slot, b.Priority);
        var before = k.SnapshotBindings();
        var lines = new List<string>();
        k.PadCheckLog = lines.Add;
        Assert.That(k.LoadDefaultPadKeysIfUnset(PadKinds.Dual), Is.False);
        Assert.That(k.SnapshotBindings(), Is.EqualTo(before));
        Assert.That(lines, Is.EqualTo(new[] { "pad keys: pad kind 2 (dual), rows changed by the player, kept" }));
    }

    // GitHub issue #128: the Xbox rows with another pad key the player changed (North) still get the PlayStation face rows with a
    // PlayStation pad, and the change stays (the whole-table check before left every row, so Cross cancelled and Square jumped)
    [Test]
    [GameData]
    public void XboxFaceRowsMoveWhileAnotherChangedPadKeyStays()
    {
        var k = SavedAndLoggedInAgain(PadKinds.None);
        Assert.That(k.TryGetBinding(GamePadKeys.North, out var b), Is.True);
        k.SetBinding(GamePadKeys.North, b.Type, Interact, b.Slot, b.Priority);
        var lines = new List<string>();
        k.PadCheckLog = lines.Add;
        Assert.That(k.LoadDefaultPadKeysIfUnset(PadKinds.Dual), Is.True, "the face rows load");
        Assert.That(lines, Is.EqualTo(new[] { "pad keys: pad kind 2 (dual), rows xbox layout (other keys changed), the pad file's rows loaded" }));
        Assert.That(k.GetKeyAction(GamePadKeys.North), Is.EqualTo(Interact), "the player's North stays");
        Assert.That(k.GetKeyAction(GamePadKeys.KeyOfButton(0, PadKinds.Dual)), Is.EqualTo(Jump), "Cross jumps");
        Assert.That(k.GetKeyAction(GamePadKeys.KeyOfButton(2, PadKinds.Dual)), Is.EqualTo(Interact), "Square interacts");
        Assert.That(k.GetKeyAction(GamePadKeys.KeyOfButton(1, PadKinds.Dual)), Is.EqualTo(Cancel), "Circle cancels");
        Assert.That(k.PadLayoutKind(), Is.EqualTo(PadKinds.Dual), "every layout row, the shoulder combos too");
    }

    // The face buttons after the login default load of each kind: SDL JoyButton (0 south, 1 east, 2 west, 3 north) -> key slot ->
    // the default file's action -> the prompt's icon. DualShock: Cross 0 jump dual_b, Circle 1 cancel dual_x, Square 2 interact
    // dual_a, Triangle 3 300033 dual_y (the dual icons are the four positions: a left, b bottom, x right, y top); Xbox: A 0 jump
    // xbox_a, B 1 cancel xbox_b, X 2 interact xbox_x, Y 3 300033 xbox_y
    [TestCase(PadKinds.Dual, "dual")]
    [TestCase(PadKinds.XInput, "xbox")]
    [GameData]
    public void FaceButtonsReadTheDefaultActionsAndDrawTheirIcons(int kind, string layout)
    {
        var k = Keys();
        k.Apply(UiFixture.NewCharacterKeyTable(), () => kind);
        k.PadFeature = () => true;
        k.PadKind = () => kind;
        AssertFace(k, kind, layout, Jump, Cancel, Interact, Triangle300033);
    }

    // The pad key rebinding of the options' input pages (the third key column, CGameOptionInputDefault's FUN_141252700 through
    // BindEdited): a pad key the player moved goes to the server with the page's save (SendKeysToServer) and comes back with the
    // next login's KeyTable packet; the scene's pad check keeps it with either pad kind
    [TestCase(PadKinds.XInput)]
    [TestCase(PadKinds.Dual)]
    [GameData]
    public void APadKeyRebindIsSavedAndKeptAtTheNextLogin(int padAtNextLogin)
    {
        var k = Keys();
        k.Apply(UiFixture.NewCharacterKeyTable(), () => PadKinds.XInput);
        int old = k.FindKeyByActionAndPriority(Jump, 2);
        Assert.That(old, Is.EqualTo(GamePadKeys.South), "the Xbox file: jump on the south button");
        int type = k.SnapshotBindings().First(b => b.Key == old).Type;
        Assert.That(k.BindEdited(GamePadKeys.DpadUp, type, Jump, 2, old), Is.True);
        System.Collections.Generic.IReadOnlyList<Ms2.Net.Packets.KeyBinding> sent = null;
        k.KeysSentToServer += b => sent = b;
        Assert.That(k.SendKeysToServer(), Is.True, "the page's save sends the changed table");
        Assert.That(sent, Is.Not.Null);
        Assert.That(sent.Single(b => b.Key == GamePadKeys.DpadUp), Is.EqualTo(new Ms2.Net.Packets.KeyBinding(GamePadKeys.DpadUp, type, Jump, 0, 2)));

        var saved = new Ms2.Net.Packets.ServerKeyTable();
        saved.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(0, false, sent, 0,
            System.Array.Empty<System.Collections.Generic.IReadOnlyList<(int, Ms2.Net.Packets.QuickSlotEntry)>>())));
        var next = Keys();
        next.Apply(saved, () => padAtNextLogin);
        next.LoadDefaultPadKeysIfUnset(padAtNextLogin);
        Assert.That(next.GetKeyAction(GamePadKeys.DpadUp), Is.EqualTo(Jump), "the moved key is read back");
        if (padAtNextLogin == PadKinds.XInput)
            Assert.That(next.SnapshotBindings().Where(b => KeyTable.IsGamepadKey(b.Key)).OrderBy(b => b.Key),
                Is.EqualTo(sent.Where(b => KeyTable.IsGamepadKey(b.Key)).OrderBy(b => b.Key)), "every pad row as saved");
    }

    static void AssertFace(KeyTable k, int kind, string layout, long south, long east, long west, long north)
    {
        var want = new[] { south, east, west, north };
        var icons = kind == PadKinds.Dual ? new[] { "b", "x", "a", "y" } : new[] { "a", "b", "x", "y" };
        for (int button = 0; button < 4; button++)
        {
            int key = GamePadKeys.KeyOfButton(button, kind);
            Assert.That(k.GetKeyAction(key), Is.EqualTo(want[button]), $"{layout} JoyButton {button} (key {key:x}) action");
            Assert.That(k.GetKeyName(key), Does.StartWith($"<Img Src='export_icon_key_{layout}_{icons[button]}'"), $"{layout} JoyButton {button} icon");
            Assert.That(k.FindKeyByActionAndPriority(want[button], 2), Is.EqualTo(key), $"the prompt of action {want[button]} names JoyButton {button}");
        }
    }
}
