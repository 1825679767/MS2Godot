using System.Text.RegularExpressions;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Whole-list visibility gate checks for game/ui key, mouse, and pad handlers.
/// MovieDialog.LayerChanged (game/ui/MovieDialog.cs) hides the movie's As3View (View.Visible), keeping
/// MovieDialog.Visible as the controller's own state. Key/mouse/pad gates that check MovieDialog.IsVisibleInTree(),
/// MovieDialog.Visible, view.IsInsideTree(), or only open/controller flags without MovieDialog.IsViewShown() /
/// As3View.IsVisibleInTree() still fire when a CommonDepth layer is hidden (EnterTalk, EnterCutScene,
/// EnterUiHidden, CycleVisibleStep, BeautyShop, MiniGame).
/// </summary>
[DataFixture]
public class HudKeyVisibilityTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");
        return dir!.FullName;
    }

    static string MethodBody(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "missing method: " + signature);
        int brace = source.IndexOf('{', start);
        int arrow = source.IndexOf("=>", start, StringComparison.Ordinal);
        if (arrow >= 0 && (brace < 0 || arrow < brace))
        {
            int semi = source.IndexOf(';', arrow);
            Assert.That(semi, Is.GreaterThan(arrow), "missing expression terminator for " + signature);
            return source[start..(semi + 1)];
        }
        Assert.That(brace, Is.GreaterThan(start), "missing body brace for " + signature);
        int depth = 0;
        for (int i = brace; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) return source[start..(i + 1)];
        }
        Assert.Fail("unterminated body for " + signature);
        return "";
    }

    [Test]
    public void ChatMovieNodeAs3ViewAndFrontEndGatesCheckViewVisibilitySafely()
    {
        string root = RepoRoot();

        // Safe centralized helper on MovieDialog: null, IsInstanceValid on dialog and view, Loaded, IsVisibleInTree
        string movieDialog = File.ReadAllText(Path.Combine(root, "game", "ui", "MovieDialog.cs"));
        string helper = MethodBody(movieDialog, "public static bool IsViewShown(MovieDialog m)");
        Assert.That(helper, Does.Contain("IsInstanceValid(m)"));
        Assert.That(helper, Does.Contain("m.Loaded"));
        Assert.That(helper, Does.Contain("IsInstanceValid(v)"));
        Assert.That(helper, Does.Contain("v.IsVisibleInTree()"));

        // As3View._UnhandledInput gates mouse motion/buttons/wheel through ViewMouseGate + ViewShown() and key events on ViewShown()
        string as3View = File.ReadAllText(Path.Combine(root, "game", "ui", "As3View.cs"));
        string viewShownFn = MethodBody(as3View, "bool ViewShown()");
        Assert.That(viewShownFn, Does.Contain("IsVisibleInTree()"));
        Assert.That(viewShownFn, Does.Contain("canvasLayer.Visible"));
        Assert.That(as3View, Does.Contain("canvasLayer = GetCanvasLayerNode();"));
        string unhandled = MethodBody(as3View, "public override void _UnhandledInput(InputEvent ev)");
        int mouseCase = unhandled.IndexOf("case InputEventMouseButton mb:", StringComparison.Ordinal);
        int keyCase = unhandled.IndexOf("case InputEventKey k:", StringComparison.Ordinal);
        Assert.That(mouseCase, Is.GreaterThan(0));
        Assert.That(keyCase, Is.GreaterThan(mouseCase));
        Assert.That(unhandled[mouseCase..keyCase], Does.Contain("mouseGate.OnButton("),
            "As3View._UnhandledInput must route mouse buttons through ViewMouseGate so hidden/covered views ignore presses and unpressed releases");
        Assert.That(unhandled[mouseCase..keyCase], Does.Contain("DeliverCoveredRelease"),
            "As3View._UnhandledInput must deliver mid-click releases on hidden/covered views with covered=true");
        Assert.That(unhandled[keyCase..], Does.Contain("if (!ViewShown()) return;"),
            "As3View._UnhandledInput must gate key events on ViewShown()");

        string hud = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.cs"));
        string viewShown = MethodBody(hud, "static bool ViewShown(MovieDialog m)");
        Assert.That(viewShown, Does.Contain("MovieDialog.IsViewShown(m)"));
        string chatKey = MethodBody(hud, "static bool? ChatKey(");
        Assert.That(chatKey, Does.Contain("MovieDialog.IsViewShown(m)"), "HudScene.ChatKey must use MovieDialog.IsViewShown(m)");
        Assert.That(chatKey, Does.Not.Contain("m.IsVisibleInTree()"), "HudScene.ChatKey must not read m.IsVisibleInTree()");

        string palette = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.CubePalette.cs"));
        string cubeEnter = MethodBody(palette, "bool CubePaletteEnterKey(");
        Assert.That(cubeEnter, Does.Contain("ViewShown(cubePaletteMovie)"));
        string anyChat = MethodBody(palette, "bool AnyChatInputActive()");
        Assert.That(anyChat, Does.Contain("MovieDialog.IsViewShown(m)"), "AnyChatInputActive must use MovieDialog.IsViewShown(m)");

        string liveCombat = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.LiveCombat.cs"));
        string moviePoint = MethodBody(liveCombat, "public (Vector2? At, string Shown) MoviePointScripted(");
        Assert.That(moviePoint, Does.Contain("MovieDialog.IsViewShown(movie)"), "MoviePointScripted must use MovieDialog.IsViewShown(movie)");
        Assert.That(moviePoint, Does.Not.Contain("movie.IsVisibleInTree()"), "MoviePointScripted must not read movie.IsVisibleInTree()");

        string login = File.ReadAllText(Path.Combine(root, "game", "ui", "LoginScene.cs"));
        Assert.That(login, Does.Contain("MovieDialog.IsViewShown(serverListDialog)"), "LoginScene.ServerListOpen must use MovieDialog.IsViewShown");
        Assert.That(login, Does.Not.Contain("serverListDialog.Visible &&"), "LoginScene must not gate on serverListDialog.Visible");
        string loginInput = MethodBody(login, "public override void _Input(InputEvent e)");
        Assert.That(loginInput, Does.Contain("MovieDialog.IsViewShown(dialog)"), "LoginScene._Input must use MovieDialog.IsViewShown(dialog)");
        Assert.That(loginInput, Does.Not.Contain("!dialog.Visible"), "LoginScene._Input must not gate on dialog.Visible");

        string tooltip = File.ReadAllText(Path.Combine(root, "game", "ui", "TooltipLayer.cs"));
        Assert.That(tooltip, Does.Contain("public override void _Ready() => view?.SetProcessUnhandledInput(false);"),
            "TooltipLayer must disable view unhandled input in _Ready after Godot child _Ready re-enables it");
        string tooltipInput = MethodBody(tooltip, "public override void _Input(InputEvent e)");
        Assert.That(tooltipInput, Does.Contain("IsInstanceValid(view)"), "TooltipLayer._Input must guard IsInstanceValid(view)");
        Assert.That(tooltipInput, Does.Contain("view.IsVisibleInTree()"), "TooltipLayer._Input must check view.IsVisibleInTree()");
        Assert.That(tooltipInput, Does.Not.Contain("!view.IsInsideTree()"), "TooltipLayer._Input must not gate only on view.IsInsideTree()");

        string cursor = File.ReadAllText(Path.Combine(root, "game", "ui", "MouseCursorLayer.cs"));
        Assert.That(MethodBody(cursor, "public override void _Ready()"), Does.Contain("view?.SetProcessUnhandledInput(false);"),
            "MouseCursorLayer must disable view unhandled input in _Ready after Godot child _Ready re-enables it");

        string msgBox = File.ReadAllText(Path.Combine(root, "game", "ui", "MessageBoxLayer.cs"));
        Assert.That(msgBox, Does.Contain("view.TakesKeys = () => Drawn && !controller.DrawnNative;"), "MessageBoxLayer TakesKeys must check Drawn");
        string msgBoxNative = File.ReadAllText(Path.Combine(root, "game", "ui", "MessageBoxLayer.Native.cs"));
        Assert.That(msgBoxNative, Does.Contain("nativeView.TakesKeys = () => Drawn && controller.DrawnNative;"), "the native box's TakesKeys must check Drawn");
        string msgViewShown = MethodBody(msgBox, "bool ViewShown =>");
        Assert.That(msgViewShown, Does.Contain("BoxView is { } v").And.Contain("IsInstanceValid(v)").And.Contain("v.IsVisibleInTree()"));
        Assert.That(MethodBody(msgBox, "As3View BoxView =>"), Does.Contain("DrawnNative == true ? nativeView : view"));
        Assert.That(MethodBody(msgBox, "public override void _Input(InputEvent e)"), Does.Contain("!ViewShown"));
        Assert.That(MethodBody(msgBox, "public bool PadAction(long action)"), Does.Contain("!ViewShown"));

        string frontOpts = File.ReadAllText(Path.Combine(root, "game", "ui", "FrontEndOptions.cs"));
        Assert.That(MethodBody(frontOpts, "public bool IsViewShown =>"), Does.Contain("MovieDialog.IsViewShown(movie)"));
        Assert.That(MethodBody(frontOpts, "public override void _Input(InputEvent e)"), Does.Contain("if (!IsViewShown) return;"));
        Assert.That(MethodBody(frontOpts, "public override void _Process(double delta)"), Does.Contain("if (IsViewShown && dialog.IsEditingKey"));

        string frontPad = File.ReadAllText(Path.Combine(root, "game", "ui", "FrontEndPadLayer.cs"));
        string applyNav = MethodBody(frontPad, "void ApplyNavigation(Node scene, in FrontEndPad.Step s)");
        Assert.That(applyNav, Does.Contain("MessageBoxLayer.Instance?.Drawn == true"));
        Assert.That(applyNav, Does.Not.Contain("MessageBoxLayer.Instance?.Shown == true"));
        Assert.That(applyNav, Does.Contain("Options.IsViewShown: true"));
        Assert.That(applyNav, Does.Not.Contain("Options.IsOpen: true"));
        Assert.That(applyNav, Does.Contain("create.GuideMovieShown"));
        Assert.That(applyNav, Does.Not.Contain("create.GuideMovieOpen"));

        string lobby = File.ReadAllText(Path.Combine(root, "game", "ui", "LobbyFieldScene.cs"));
        Assert.That(MethodBody(lobby, "protected virtual bool TurnPressBlocked()"), Does.Contain("MessageBoxLayer.Instance?.Drawn == true"));

        string charList = File.ReadAllText(Path.Combine(root, "game", "ui", "CharacterListScene.cs"));
        Assert.That(MethodBody(charList, "public override void _Input(InputEvent e)"), Does.Contain("MovieDialog.IsViewShown(dialog)"));

        string guideMovie = File.ReadAllText(Path.Combine(root, "game", "ui", "create", "CharacterCreateScene.GuideMovie.cs"));
        Assert.That(MethodBody(guideMovie, "public bool GuideMovieShown =>"), Does.Contain("MovieDialog.IsViewShown(guideMovieDialog)"));
        string charCreate = File.ReadAllText(Path.Combine(root, "game", "ui", "create", "CharacterCreateScene.cs"));
        string charCreateInput = MethodBody(charCreate, "public override void _Input(InputEvent e)");
        Assert.That(charCreateInput, Does.Contain("MessageBoxLayer.Instance?.Drawn == true"));
        Assert.That(charCreateInput, Does.Contain("if (GuideMovieShown)"));
        Assert.That(charCreateInput, Does.Contain("MovieDialog.IsViewShown(createDialog)"));
    }

    [Test]
    public void EveryHudDialogKeyGateChecksViewVisibilityAndEscapeChainIsConsistent()
    {
        string root = RepoRoot();
        var cases = new (string File, string Method, string[] Required)[]
        {
            // Escape chain follows client UISwfEntityManager::FUN_1422d1c20 (vfunc_9() / EntityShown) consistently,
            // skipped only in SubSceneId.UiHidden across optionDialog, popupMenu, and DialogGates.EscapeKey.
            ("HudScene.cs", "public void Escape()", new[] { "CurrentSubScene != SubSceneId.UiHidden" }),
            ("HudScene.cs", "bool GroupInviteKeys(InputEventKey k)", new[] { "ViewShown(groupInviteMovie)" }),
            ("HudScene.cs", "bool DialogKeys(InputEvent e)", new[]
            {
                "CurrentSubScene != SubSceneId.UiHidden && k.Keycode == Key.Escape && !Ms2.Ui.InputBlock.TextFieldFocused() && popupMenu?.EscapeKey() == true",
                "ViewShown(closetMovie)",
                "ViewShown(worldMap)",
                "ViewShown(gameDictionaryMovie)",
                "ViewShown(gameRankingMovie)",
                "ViewShown(inventoryMovie)",
            }),
            ("HudScene.TalkPanelSetting.cs", "bool TalkPanelSettingKeys(InputEvent e)", new[] { "ViewShown(talkPanelSettingMovie)" }),
            ("HudScene.GamePadMenu.cs", "bool GamePadMenuInput(InputEvent e)", new[] { "GamePadMenuShown" }),
            ("HudScene.Pad.cs", "bool PadKeyPressed(int id)", new[] { "GamePadMenuShown", "Drawn: true" }),
            ("HudScene.CartoonBook.cs", "bool CartoonKeys(InputEvent e)", new[] { "ViewShown(cartoonMovie)" }),
            ("HudScene.Fishing.cs", "void TrackFishingKey(InputEvent e)", new[] { "ViewShown(fishingFloatMovie)" }),
            ("HudScene.TriggerEditor.cs", "void TriggerEditorKey(InputEvent e)", new[] { "ViewShown(triggerEditorMovie)" }),
            ("HudScene.FieldShortcuts.cs", "void MinimapKey(InputEvent e)", new[] { "ViewShown(minimap)" }),
            ("HudScene.FieldShortcuts.cs", "void MinimapPad(PadInput pad)", new[] { "ViewShown(minimap)", "GamePadMenuShown" }),
            ("HudScene.SkillCompact.cs", "bool SkillCompactKeys(InputEventKey k)", new[] { "ViewShown(skillCompactMovie)" }),
            ("HudScene.SkillCompact.cs", "bool OptionKeys(InputEventKey k)", new[] { "ViewShown(optionMovie)" }),
            ("HudScene.SkillCompact.cs", "void OptionPadKeys()", new[] { "ViewShown(optionMovie)" }),
            ("HudScene.SkillCompact.cs", "void SkillCompactPadKeys()", new[] { "ViewShown(skillCompactMovie)" }),
            ("HudScene.DynamicAction.cs", "bool DynamicActionKeys(InputEventKey k)", new[] { "ViewShown(dynamicActionMovie)" }),
            ("HudScene.CoupleAction.cs", "bool CoupleActionKeys(InputEventKey k)", new[] { "ViewShown(coupleActionMovie)" }),
            ("HudScene.ItemOptionCreate.cs", "bool ItemOptionCreateKeys(InputEventKey k, bool field)", new[] { "ViewShown(itemOptionCreateMovie)" }),
            ("HudScene.Achieve.cs", "bool AchieveKeys(InputEventKey k)", new[] { "ViewShown(achieveMovie)" }),
            ("HudScene.MailSend.cs", "bool MailSendKeys(InputEventKey k)", new[] { "ViewShown(mailSendMovie)" }),
            ("HudScene.BlackMarket.cs", "bool BlackMarketKeys(InputEventKey k)", new[] { "ViewShown(blackMarketMovie)" }),
            ("HudScene.Maid.cs", "bool MaidKeys(InputEventKey k)", new[] { "ViewShown(maidDialogMovie)" }),
            ("HudScene.Shop.cs", "bool ShopKeys(InputEventKey k)", new[] { "ViewShown(shopMovie)" }),
            ("HudScene.HomeAccess.cs", "bool HomeSummonKeys(InputEventKey k)", new[] { "ViewShown(homeSummonMovie)" }),
            ("HudScene.Apartment.cs", "bool ApartmentKeys(InputEventKey k)", new[] { "ViewShown(apartmentMovie)" }),
            ("HudScene.Community.cs", "bool CommunityKeys(InputEventKey k)", new[] { "ViewShown(communityQueryMovie)", "ViewShown(communityMovie)" }),
            ("HudScene.PartySearch.cs", "bool PartySearchKeys(InputEventKey k)", new[] { "ViewShown(partySearchRegisterMovie)", "ViewShown(partySearchMovie)" }),
            ("HudScene.MeratMarkets.cs", "bool MeratMarketKeys(InputEventKey k)", new[] { "ViewShown(meratRegisterMovie)", "ViewShown(blueprintMarketMovie)", "ViewShown(meratMarketMovie)" }),
        };

        foreach (var (file, method, required) in cases)
        {
            string src = File.ReadAllText(Path.Combine(root, "game", "ui", file));
            string body = MethodBody(src, method);
            foreach (string token in required)
                Assert.That(body, Does.Contain(token), $"{file} -> {method} must check {token}");
        }

        // Sweep every game/ui file: no MovieDialog variable should be checked with .IsVisibleInTree() directly (must go through MovieDialog.IsViewShown / View.IsVisibleInTree).
        var badDirectMovieCheck = new Regex(@"\b(movie|m|dialog|serverListDialog)\s*\.\s*IsVisibleInTree\s*\(", RegexOptions.Compiled);
        foreach (string path in Directory.GetFiles(Path.Combine(root, "game", "ui"), "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(path);
            Assert.That(badDirectMovieCheck.IsMatch(text), Is.False, Path.GetFileName(path) + " checks IsVisibleInTree() on a MovieDialog instead of its View");
        }
    }

    [Test]
    public void LayerHidesMatchEachGatedDialogLoadLayer()
    {
        var layers = new MovieLayers();
        var dialogLayer = CommonDepth.Dialog;
        var popupMenuLayer = CommonDepth.PopupMenu;
        var sceneLayer = CommonDepth.Scene;
        var modalLayer = CommonDepth.PopupModal;

        // EnterTalk hides Dialog (chat, cube palette, talk panel setting, gamepad menu, minimap, inventory, world map, etc.)
        // and PopupMenu, while keeping Scene (MaidDialog) and PopupModal (modal MessageBox) visible.
        layers.EnterTalk();
        Assert.That(layers.IsVisible(dialogLayer), Is.False, "EnterTalk hides CommonDepth.Dialog");
        Assert.That(layers.IsVisible(popupMenuLayer), Is.False, "EnterTalk hides CommonDepth.PopupMenu");
        Assert.That(layers.IsVisible(sceneLayer), Is.True, "EnterTalk keeps CommonDepth.Scene (MaidDialog)");
        Assert.That(layers.IsVisible(modalLayer), Is.True, "EnterTalk keeps CommonDepth.PopupModal (modal MessageBox)");
        layers.LeaveTalk();
        Assert.That(layers.IsVisible(dialogLayer), Is.True);
        Assert.That(layers.IsVisible(popupMenuLayer), Is.True);

        // EnterCutScene hides Dialog and PopupMenu, keeps PopupModal.
        layers.EnterCutScene();
        Assert.That(layers.IsVisible(dialogLayer), Is.False, "EnterCutScene hides CommonDepth.Dialog");
        Assert.That(layers.IsVisible(popupMenuLayer), Is.False, "EnterCutScene hides CommonDepth.PopupMenu");
        Assert.That(layers.IsVisible(modalLayer), Is.True, "EnterCutScene keeps CommonDepth.PopupModal");
        layers.LeaveCutScene();

        // EnterUiHidden (Ctrl+T) hides every layer including Scene and PopupModal, while InFieldScene stays true.
        layers.EnterUiHidden();
        Assert.That(layers.InFieldScene, Is.True, "InFieldScene stays true during UiHidden, so View visibility must gate keys");
        Assert.That(layers.IsVisible(dialogLayer), Is.False, "EnterUiHidden hides CommonDepth.Dialog");
        Assert.That(layers.IsVisible(sceneLayer), Is.False, "EnterUiHidden hides CommonDepth.Scene");
        Assert.That(layers.IsVisible(modalLayer), Is.False, "EnterUiHidden hides CommonDepth.PopupModal");
        layers.LeaveUiHidden();

        // CycleVisibleStep 1..3 hides Dialog, Scene, and PopupModal while InFieldScene stays true.
        Assert.That(layers.CycleVisibleStep(), Is.EqualTo(1));
        Assert.That(layers.InFieldScene, Is.True);
        Assert.That(layers.IsVisible(dialogLayer), Is.False, "VisibleStep 1 hides CommonDepth.Dialog");
        Assert.That(layers.IsVisible(sceneLayer), Is.False, "VisibleStep 1 hides CommonDepth.Scene");
        Assert.That(layers.IsVisible(modalLayer), Is.False, "VisibleStep 1 hides CommonDepth.PopupModal");
        layers.SetVisibleStep(0);
        Assert.That(layers.IsVisible(dialogLayer), Is.True);
    }
}
