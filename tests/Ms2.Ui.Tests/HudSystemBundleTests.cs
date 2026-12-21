using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The HUD / system / guide / notice movies of the HUD, system, guide and notice bundle, each run by its own ActionScript (needs MS2_DATA).</summary>
[DataFixture]
public class HudSystemBundleTests
{
    static void Click(UiHost h, object target) =>
        h.Player.Call(target, "dispatchEvent", new object[] { h.RT.GetClass("flash.events.Event").Construct("buttonClick", false, false) });

    // GetInputDeviceName (@0x141900b70, uicommon.cpp:1398-1412) with GetPadFamily (@0x140d8c660, ms2inputservice.cpp:852-857)
    [TestCase(PadKinds.None, false, "keyboard")]
    [TestCase(PadKinds.None, true, "mouse")]
    [TestCase(PadKinds.XInput, false, "xbox")]
    [TestCase(PadKinds.XInput, true, "xbox")]
    [TestCase(PadKinds.Dual, true, "dualshock")]
    [TestCase(PadKinds.Steam, false, "xbox")]   // GetPadFamily folds kind 3 into 1, so "steam" is never named
    public void InputDeviceNameFollowsThePadFamilyThenTheMouseMode(int padKind, bool mouse, string name) =>
        Assert.That(PadKinds.InputDeviceName(padKind, mouse), Is.EqualTo(name));

    // UIUpperHudDialog::OnLoadComplete (uiupperhuddialog.cpp:272-273) + OnKeyboardGuideClick (:513-516): ToggleDialog(0x4f0f)
    [Test]
    [GameData]
    public void UpperHudKeyboardGuideButtonTogglesTheKeyboardGuide()
    {
        var c = new UpperHudController();
        int toggles = 0;
        c.ToggleKeyboardGuide += () => toggles++;
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        var button = h.Child("m_keyboardGuideButton");
        Assert.That(button, Is.Not.Null);
        Click(h, button);
        Assert.That(toggles, Is.EqualTo(1));
    }

    // UIKeyboardGuideDialog::OnLoadComplete (@0x140f840e0, uikeyboardguidedialog.cpp:41-46): guideType(GetInputDeviceName())
    [TestCase("keyboard")]
    [TestCase("mouse")]
    [TestCase("xbox")]
    [TestCase("dualshock")]
    [GameData]
    public void KeyboardGuideShowsTheDeviceSheet(string device)
    {
        var c = new KeyboardGuideDialogController { DeviceName = () => device };
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(c.GuideType, Is.EqualTo(device));
        var texts = new List<string>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsTextField t) texts.Add(t.Text);
            if (o is AsContainer ct) foreach (var k in ct.Children) Walk(k);
        }
        Walk(h.Player.Root);
        // the movie's guideType shows the device's sheet: its title key is s_<device>_guide_title
        Assert.That(texts, Does.Contain("$s_" + device + "_guide_title"));
    }

    // UIConstructHelpDialog::OnLoadComplete (@0x141906000, uiconstructhelpdialog.cpp:69-78): setMode(!plotMode) once the service exists
    [TestCase(true, false)]
    [TestCase(false, true)]
    [GameData]
    public void ConstructHelpSetsTheModeFromThePlotMode(bool plot, bool mode)
    {
        var c = new ConstructHelpDialogController { PlotMode = () => plot };
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(c.Mode, Is.EqualTo(mode));
    }

    [Test]
    [GameData]
    public void ConstructHelpWithoutTheServiceKeepsTheMovieAsLoaded()
    {
        var c = new ConstructHelpDialogController();   // PlotMode null: the early return (:72-73)
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(c.Mode, Is.Null);
    }

    // vfunc_28 (@0x141906140, :93-100): FUN_1418fc760's OnGameExit / OnGameOption
    [Test]
    public void ConstructHelpAnswersGameExitAndGameOption()
    {
        var c = new ConstructHelpDialogController();
        int exit = 0, option = 0;
        c.GameExit += () => exit++;
        c.GameOption += () => option++;
        Assert.That(c.OnCallback("OnGameExit", System.Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("OnGameOption", System.Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("OnOther", System.Array.Empty<object>()), Is.False);
        Assert.That((exit, option), Is.EqualTo((1, 1)));
    }

    // vfunc_43 (@0x1419061b0, :114-131): the owner of a home field with no visitor gets (0, 0x21) added to the top right place,
    // everyone else (-300, 0); ASDisplayObject::vfunc_2 mode 6 is (stage width - width, 0)
    [TestCase(true, 0, 0x21)]
    [TestCase(false, -300, 0)]
    [GameData]
    public void ConstructHelpIsPlacedTopRightByTheHomeOwner(bool ownEmpty, int dx, int dy)
    {
        var c = new ConstructHelpDialogController { PlotMode = () => false, ServiceReady = () => true, OwnHomeWithoutVisitors = () => ownEmpty };
        Assert.That(c.Placement, Is.EqualTo((dx, dy)));
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        c.Layout(h.Player.StageW, h.Player.StageH);
        int w = (int)Rt.ToNumber(h.Get(h.Entity, "width"));
        Assert.That(w, Is.GreaterThan(0), "the build HUD has a size");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "x")), Is.EqualTo((int)h.Player.StageW - w + dx), "top right, plus dx");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(dy), "top, plus dy");
    }

    // vfunc_43 (:117-119): no cube map service, no placement
    [Test]
    [GameData]
    public void ConstructHelpWithoutTheServiceIsNotPlaced()
    {
        var c = new ConstructHelpDialogController { PlotMode = () => false, OwnHomeWithoutVisitors = () => true };
        var h = HudTests.Load(c, HudTests.Model());
        object x = h.Get(h.Entity, "x"), y = h.Get(h.Entity, "y");
        c.Layout(h.Player.StageW, h.Player.StageH);
        Assert.That((Rt.ToNumber(h.Get(h.Entity, "x")), Rt.ToNumber(h.Get(h.Entity, "y"))), Is.EqualTo((Rt.ToNumber(x), Rt.ToNumber(y))));
    }

    // MyPC::vfunc_135 (@0x1415238d0, mypc.cpp:1364-1397): OpenDialog / CloseDialog(0x4e85) when IsInCubeMode changed and the craft mode is not 2
    [Test]
    public void CubeModeChangeOpensAndClosesTheBuildHud()
    {
        var s = new CubeCraftState();
        s.NewPc();
        Assert.That(s.ConstructHelpShown, Is.False);
        s.Set(1, 0, null, false);
        Assert.That(s.ConstructHelpShown, Is.True);
        s.Set(1, 2, null, false);       // no change: stays
        Assert.That(s.ConstructHelpShown, Is.True);
        s.Set(0, 2, null, false);       // changed, but craft mode 2: not touched
        Assert.That(s.ConstructHelpShown, Is.True);
        s.Set(0, 0, null, false);       // already out of the mode: no change, stays
        Assert.That(s.ConstructHelpShown, Is.True);
        s.Set(1, 0, null, false);
        s.Set(0, 1, null, false);
        Assert.That(s.ConstructHelpShown, Is.False);
    }

    // MyPC::vfunc_135 (mypc.cpp:1385-1396): PlaySystemSound("ugc_changeMode") after the open, ("ugc_EndMode") after the close,
    // on the same change test; nothing otherwise
    [Test]
    public void CubeModeChangePlaysTheEnterAndLeaveSounds()
    {
        var s = new CubeCraftState();
        s.NewPc();
        Assert.That(s.Set(1, 0, null, false), Is.EqualTo("ugc_changeMode"));
        Assert.That(s.Set(1, 0, null, false), Is.Null, "no change");
        Assert.That(s.Set(0, 2, null, false), Is.Null, "leaving with craft mode 2 plays nothing");
        Assert.That(s.Set(1, 0, null, false), Is.EqualTo("ugc_changeMode"));
        Assert.That(s.Set(0, 1, null, false), Is.EqualTo("ugc_EndMode"));
        Assert.That(s.Set(1, 0, null, true), Is.Null, "a dead pc's mode does not change");
    }

    // MS2InputService::GetGamePadButtonIndex (@0x140d8b300): key 0x92 + NiInputGamePad::Button; Godot's SDL buttons by place
    [TestCase(11, 0x92)] [TestCase(12, 0x93)] [TestCase(13, 0x94)] [TestCase(14, 0x95)]
    [TestCase(9, 0x96)] [TestCase(10, 0x98)]
    [TestCase(3, 0x9a)] [TestCase(0, 0x9b)] [TestCase(2, 0x9c)] [TestCase(1, 0x9d)]
    [TestCase(7, 0x9e)] [TestCase(8, 0x9f)] [TestCase(6, 0xa0)] [TestCase(4, 0xa1)]
    [TestCase(5, 0)] [TestCase(15, 0)]
    public void PadButtonsMapToTheKeyTableSlots(int button, int key) => Assert.That(GamePadKeys.KeyOfButton(button), Is.EqualTo(key));

    // NiInputGamePad::UpdateAnalogButton (@0x141d07150): the XInput trigger byte at or above ms_iDefaultAnalogThreshold (.data
    // 0x1439fae7c = 32) holds L2/R2 down, a new press only from up; below it releases. Godot's TriggerLeft/Right are axes 4 and 5.
    [Test]
    public void TriggersPressL2AndR2AtTheClientsAnalogThreshold()
    {
        Assert.That(GamePadKeys.AnalogThreshold, Is.EqualTo(32));
        var t = new GamePadKeys.Triggers();
        Assert.That(t.Motion(4, 31 / 255f), Is.EqualTo(0), "31 is under the threshold");
        Assert.That(t.Motion(4, 32 / 255f), Is.EqualTo(GamePadKeys.L2), "32 presses");
        Assert.That(t.Motion(4, 1f), Is.EqualTo(0), "still down: no second press");
        Assert.That(t.Motion(4, 31 / 255f), Is.EqualTo(0), "released");
        Assert.That(t.Motion(4, 32 / 255f), Is.EqualTo(GamePadKeys.L2), "pressed again after the release");
        Assert.That(t.Motion(5, 0.5f), Is.EqualTo(GamePadKeys.R2), "the right trigger is its own button");
        Assert.That(t.Motion(5, 0.6f), Is.EqualTo(0));
        Assert.That(t.Motion(0, 1f), Is.EqualTo(0), "a stick axis is no key");
        t.Reset();
        Assert.That(t.Motion(5, 0.6f), Is.EqualTo(GamePadKeys.R2), "a reset trigger presses again");
        Assert.That((GamePadKeys.L2, GamePadKeys.R2), Is.EqualTo((0x97, 0x99)));
    }

    // vfunc_13 (@0x140c1b230): the d-pad keys move the cursor, a key bound to 0x493e2 clicks; the default pad files bind it to X on
    // the Xbox sheet and to the south button (cross) on the PS sheet, DefaultKey.xml to Space
    [TestCase(1, GamePadKeys.West, GamePadKeys.South)]
    [TestCase(2, GamePadKeys.South, GamePadKeys.West)]
    [GameData]
    public void GamePadMenuClicksOnTheKeyBoundToTheMenuAction(int padKind, int bound, int other)
    {
        var m = HudTests.Model();
        m.Keys = new KeyTable(TestData.Packs(DataSets.Dir()), "en");
        Assert.That(m.Keys.LoadDefaultPadKeys(padKind), Is.True);
        long clock = 1000;
        GamePadMenuController Make() => new() { Table = GameMenuTable.Load(TestData.Packs(DataSets.Dir()), m.IsFeatureEnabled), EnabledBy = _ => true, Clock = () => clock };
        GamePadMenuController Open()
        {
            var c = Make();
            var h = HudTests.Load(c, m);
            for (int steps = 0; c.PendingMenus.Count > 0 && steps < 100; steps++) { clock += GamePadMenuController.MoveMs; c.Tick(clock); }
            for (int i = 0; i < 30; i++) h.Player.Tick();
            Assert.That(h.RT.Errors, Is.Empty);
            return c;
        }
        Assert.That(Make().KeyPressed(bound), Is.False, "nothing before the movie");
        // the click runs the row and closes the bar (vfunc_28); the ctor has no SetTweenEnabled (m_c4 0), so it closes at once
        var clicked = Open();
        Assert.That(clicked.KeyPressed(bound), Is.True, "the pad's bound key clicks");
        Assert.That(clicked.IsClosed, Is.True, "the clicked row closed the bar at once");
        Assert.That(clicked.KeyPressed(bound), Is.False, "a closed bar takes nothing (vfunc_55)");
        var bar = Open();
        Assert.That(bar.KeyPressed(other), Is.False, "the other face button is not the menu action on this sheet");
        Assert.That(bar.KeyPressed(0x1c), Is.False, "Enter is not bound to it");
        Assert.That(bar.KeyPressed(GamePadKeys.DpadDown), Is.True, "the d-pad steps the cursor");
        Assert.That(bar.IsClosed, Is.False);
        Assert.That(Open().KeyPressed(0x39), Is.True, "Space, DefaultKey.xml's row of the action");
        bar.Close();
        Assert.That(bar.IsClosed, Is.True, "no close tween (m_c4 0)");
        Assert.That(bar.KeyPressed(bound), Is.False, "a closed bar takes nothing (vfunc_55)");
    }

    // UIIGuideMovieDialog::OnLoadComplete (@0x1412c3c80, unit_1412c3ac0_uiiguide-moviedialog.cpp:74-79): initData(charCreateGuideMoviePath)
    [TestCase("video/guide.usm")]
    [TestCase("")]
    [GameData]
    public void GuideMovieSendsTheConstantsPathToInitData(string path)
    {
        var c = new GuideMovieDialogController { MoviePath = () => path };
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(c.Path, Is.EqualTo(path));
        Assert.That(c.TypeName, Is.EqualTo("GuideMovieDialog"));
        // the movie makes its VideoPlayer from a path only
        for (int i = 0; i < 60; i++) h.Player.Tick();
        // the show event the movie's visible raises pops the dialog up: the VideoPlayer is made and plays the path
        var mp = h.Get(h.Entity, "m_moviePlayer");
        Assert.That(mp is Ms2.Avm2.AsObject, Is.EqualTo(path != ""));
        Assert.That(h.Get(h.Entity, "m_moviePath")?.ToString() ?? "", Is.EqualTo(path));
    }

    // vfunc_69 (@0x1412c3c20): Esc invokes onEscapeKey on the movie; vfunc_13 (@0x1412c3d60) takes key 0x1c
    [Test]
    [GameData]
    public void GuideMovieEscapeAsksTheMovieAndEnterIsTaken()
    {
        var c = new GuideMovieDialogController();
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.EscapeKey(), Is.True);
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That(h.RT.Errors, Is.Empty);
        TestContext.WriteLine("after esc: [" + string.Join(", ", h.Calls) + "] closed " + c.IsClosed);
        Assert.That(c.TakesKey(0x1c), Is.True);
        Assert.That(c.TakesKey(0x1d), Is.False);
        Assert.That(c.TypeId, Is.EqualTo(0x4ea7));
    }

    // UIIGuideMovieDialog is a UIModalDialog (unit_1412c3ac0_uiiguide-moviedialog.cpp:31, above CommonDepth.Scene) opened during
    // UICharacterCreateDialog::OnShow (uicameraeditdialog.cpp:1290): it must sit on a modal layer above the customize dialog.
    [Test]
    public void GuideMovieOpensOnModalLayerAboveCharacterCreate()
    {
        var c = new GuideMovieDialogController();
        Assert.That(c.LoadLayer, Is.GreaterThan(CommonDepth.Scene));
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var src = File.ReadAllText(Path.Combine(root, "game", "ui", "create", "CharacterCreateScene.GuideMovie.cs"));
        Assert.That(src, Does.Not.Contain("layer.AddChild(m);"), "must not share layer where BuildCreate adds createDialog afterwards");
        Assert.That(src, Does.Contain("Layer = layer.Layer + 1").And.Contain("guideMovieLayer.AddChild(m);"));
    }

    // UIBuildBtnGuide::ShowGuide (@0x1418dcde0, uibuildbtnguide.cpp:72-83): setKey + showGuide once per changed guide
    [Test]
    [GameData]
    public void BuildBtnGuideSendsTheKeyOnceForEachChangedGuide()
    {
        var c = new BuildBtnGuideController { InstallKeyName = () => "F" };
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(BuildBtnGuideController.UiId, Is.EqualTo(0x4e7f));
        Assert.That(c.TypeName, Is.EqualTo("BuildBtnGuideAni"));
        c.ShowGuide(0);                      // m_70 is 0 after load: nothing
        c.ShowGuide(1);
        c.ShowGuide(1);                      // unchanged: nothing
        c.ShowGuide(2);
        Assert.That(c.Guide, Is.EqualTo(2));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    // UIBuildBtnGuide is a UIHeadUpDisplay (uibuildbtnguide.h:7): m_2c = 8 (uiheadupdisplay.cpp:33), no UIDialog paths
    [Test]
    [GameData]
    public void BuildBtnGuideIsAHeadUpDisplayNotADialog()
    {
        var c = new BuildBtnGuideController();
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(c.IsDialogEntity, Is.False, "no dialog close-all, Esc walk, drag bar or tween");
        Assert.That(c.LoadLayer, Is.EqualTo(CommonDepth.Damage));
        Assert.That(h.Player.HostLayer, Is.EqualTo(CommonDepth.Damage), "its movie is hosted in the head-up layer");
        var list = new UiController[] { c };
        Assert.That(DialogGates.AnyDialogShown(list), Is.False, "no open dialog for the HUD gates");
        Assert.That(DialogGates.AnyClosable(list), Is.False, "close-all does not count it");
    }

    // UILoginNotice::OnLoadComplete (@0x140ea61d0) ends with SendNoticeDialog (@0x140ea64e0); OnClickCreateButton (@0x140ea6540) opens 0x4eea and closes
    [Test]
    [GameData]
    public void LoginNoticeSendsTheShownByteOnLoadAndTheCreateButtonOpensTheCreateDialog()
    {
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var opened = new List<int>();
        var c = new LoginNoticeController { Send = sent.Add };
        c.OpenDialog += opened.Add;
        var h = HudTests.Load(c, HudTests.Model());
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(LoginNoticeController.UiId, Is.EqualTo(0x4f2a));
        Assert.That(c.TypeName, Is.EqualTo("LoginNotice"));
        Assert.That(sent, Is.EqualTo(new[] { new Ms2.Net.Packets.NoticeDialogShown() }));
        var create = h.Child("m_createButton");
        Assert.That(create, Is.Not.Null);
        Click(h, create);
        Assert.That(opened, Is.EqualTo(new[] { 0x4eea }));
        Assert.That(h.RT.Errors, Is.Empty);          // vfunc_67's startClose ran on the movie (the tween closes it later)
    }
    // UIGamePadMenuDialog (uigamepadmenudialog.cpp): OnLoadComplete @0x140c1af40 -> UpdateAlignment @0x140c1b550, vfunc_72 @0x140c1b400
    // hands one menu per 50 ms to the movie (FUN_140c1b620 -> addMenuEntity), then moveMenu on the first page; vfunc_28 @0x140c1afc0
    // runs the clicked entry and closes
    [Test]
    [GameData]
    public void GamePadMenuHandsItsMenusToTheMovieOneByOneAndAnEntryClickRunsItAndCloses()
    {
        var m = HudTests.Model();
        var table = GameMenuTable.Load(TestData.Packs(DataSets.Dir()), m.IsFeatureEnabled);
        long clock = 1000;
        var c = new GamePadMenuController { Table = table, EnabledBy = _ => true, Clock = () => clock };
        var ran = new List<GameMenuDef>();
        var toggled = new List<int>();
        c.MenuAction += ran.Add;
        c.ToggleDialog += toggled.Add;
        var h = HudTests.Load(c, m);
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(GamePadMenuController.UiId, Is.EqualTo(0x4f63));
        Assert.That(c.TypeName, Is.EqualTo("GamePadMenuDialog"));
        Assert.That(c.IsClosed, Is.False);
        int queued = c.PendingMenus.Count;
        Assert.That(queued, Is.GreaterThan(0), "the gamePad set's top menus are queued by UpdateAlignment");
        int steps = 0;
        while (c.PendingMenus.Count > 0 && steps++ < 100) { clock += GamePadMenuController.MoveMs; c.Tick(clock); }
        Assert.That(c.PendingMenus.Count, Is.EqualTo(0));
        Assert.That(steps, Is.EqualTo(queued), "one menu per timer step");
        Assert.That(c.Pages.Count, Is.GreaterThan(0));
        for (int i = 0; i < 30; i++) h.Player.Tick();
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(h.Child("m_menus") is AsContainer { Children.Count: > 0 }, Is.True, "addMenuEntity built the drop-downs");
        // the cursor wraps at both ends of the pages and rows (MoveCursor @0x140c1c530)
        int pages = c.Pages.Count;
        c.MoveCursor(0x95);
        Assert.That(c.Page, Is.EqualTo(pages > 1 ? 1 : 0));
        c.MoveCursor(0x94);
        Assert.That(c.Page, Is.EqualTo(0));
        c.MoveCursor(0x94);
        Assert.That(c.Page, Is.EqualTo(pages - 1));
        Assert.That(c.KeyPressed(0x91), Is.False);
        Assert.That(h.RT.Errors, Is.Empty);
        // a name the table knows runs its m_onClick or toggles its dialog, then the bar closes; "OnMove" does neither
        Assert.That(c.OnCallback("OnMove", System.Array.Empty<object>()), Is.True);
        Assert.That(c.IsClosed, Is.False);
        var entry = table.TopItems(GamePadMenuController.MenuSet).SelectMany(t => t.Children.Prepend(t))
            .Select(i => table.Find(i.Id)).First(d => d != null && d.Action == null && d.UiId != 0);
        Assert.That(c.OnCallback(entry.Name + "_event", System.Array.Empty<object>()), Is.True);
        Assert.That(toggled, Is.EqualTo(new[] { entry.UiId }));
        Assert.That(c.PendingMenus.Count, Is.EqualTo(0));
        Assert.That(c.OnCallback("no_such_menu", System.Array.Empty<object>()), Is.False);
        for (int i = 0; i < 120; i++) h.Player.Tick();
        Assert.That(c.IsClosed, Is.True);
    }
}
