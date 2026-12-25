using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2Godot.Tests;

/// <summary>Godot-bound code cannot run in the test host, so these read the game sources and fail when the wiring of a reviewed
/// cost fix is reverted: the helper tests prove the helper, these prove the game still calls it in the right order.</summary>
public class WiringGuardTests
{
    static string Source(string rel)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, rel);
            if (File.Exists(p)) return Regex.Replace(File.ReadAllText(p), @"\s+", " ");
        }
        Assert.Fail("source not found above the test directory: " + rel);
        return null;
    }

    /// <summary>NotifyRemoveGameObject (worldservice_1.cpp:3214): the field's npc removal goes to the session's handler. The handler itself,
    /// and a player's removal, run in res://tests/talk_side_wiring.tscn; this line needs a field built from a server's entry.</summary>
    [Test]
    public void TheFieldsNpcRemovalGoesToTheSessionsHandler() =>
        Assert.That(Source("game/net/LiveSession.cs"), Does.Contain("remote.NpcRemoved = OnNpcRemoved;"));

    [Test]
    public void As3ViewSkipsAnUnchangedChildOrderAndRemembersAChangedOne()
    {
        var s = Source("game/ui/As3View.cs");
        Assert.That(s, Does.Match(@"applied\.IsApplied\(into, want\)\) return; applied\.Set\(into, want\);"),
            "the sync must return before touching the node tree when the order is already applied, and record it otherwise");
        Assert.That(s, Does.Contain("var wanted = applied.Rent();"), "the per-container list is rented");
        Assert.That(s, Does.Contain("applied.Return(wanted);"), "and given back");
        Assert.That(s, Does.Contain("clipped = applied.Rent()"), "clip lists are rented too");
        Assert.That(s, Does.Contain("applied.Return(kids);"));
    }

    [Test]
    public void CoveredMovesAndRetestsCarryTheHeldModifierKeys()
    {
        // the client's mouse events all read its one keyboard state (GetKeyModifiers, sfr_as3_17.cpp:7049); a view that did not
        // get the InputEventMouse must not keep the Shift, Control and Alt keys of its own last event
        var s = Source("game/ui/As3View.cs");
        Assert.That(s, Does.Contain("v.Player.ModifierKeys(mm.ShiftPressed, mm.CtrlPressed, mm.AltPressed); v.Player.MouseMove(p.X, p.Y, covered: true);"),
            "a covered view gets the move's modifier keys before the move");
        Assert.That(s, Does.Contain("Player.ModifierKeys(Input.IsKeyPressed(Key.Shift), Input.IsKeyPressed(Key.Ctrl), Input.IsKeyPressed(Key.Alt)); Player.MouseRetest(covered);"),
            "the frame retest reads the keys held now");
    }

    [Test]
    public void As3ViewHidesAHolderThatDrawsNothing()
    {
        var s = Source("game/ui/As3View.cs");
        Assert.That(s, Does.Contain("case AsContainer c: e.Show.Draws = SyncChildren("), "a container draws when a child it was given draws");
        Assert.That(s, Does.Contain("draws |= se.Show.Draws;"), "a button draws when a state draws");
        Assert.That(s, Does.Contain("default: e.Show.Draws = e.Content != null; break;"), "any other object draws its own content");
        Assert.That(s, Does.Match(@"default: e\.Show\.Draws = e\.Content != null; break; \} //[^;]*if \(e\.Show\.Update\(\)\) \{ Checked\(true, ""visible"", e\); e\.Holder\.Visible = e\.Show\.Shown; \}"),
            "the holder's visibility is set after its children are given");
        Assert.That(s, Does.Contain("draws |= e.Show.Draws;"), "SyncChildren adds up its children");
        Assert.That(s, Does.Not.Contain("e.Holder.Visible = e.Visible"), "no holder visibility from the object alone");
    }

    [Test]
    public void As3ViewAsksTheMousePositionOnceAFrame()
    {
        var s = Source("game/ui/As3View.cs");
        Assert.That(s, Does.Contain("if (frame != mouseFrame || vp != mouseViewport) { mousePosition = vp.GetMousePosition();"),
            "the position is asked again only in a new process frame or for another viewport");
        int sample = s.IndexOf("void SampleMouseOver()", StringComparison.Ordinal);
        int next = s.IndexOf("bool CoveredAt(", sample, StringComparison.Ordinal);
        Assert.That(sample, Is.GreaterThan(-1));
        Assert.That(next, Is.GreaterThan(sample));
        string body = s.Substring(sample, next - sample);
        Assert.That(body, Does.Contain("var mp = MousePosition(vp);"), "the hover sample reads the frame's cached position once");
        Assert.That(body, Does.Contain("var p = StagePoint(mp);"), "the hover sample converts that frame position to stage units");
    }

    [Test]
    public void As3ViewHolderNameTableStopsGrowingAtItsCap()
    {
        var s = Source("game/ui/As3View.cs");
        Assert.That(s, Does.Contain("internal const int HolderNameCap = 4096;"));
        Assert.That(s, Does.Contain("if (holderNames.Count < HolderNameCap) holderNames[name] = sn;"),
            "a name past the cap is not stored (AS3 sets instance names at runtime)");
        Assert.That(s, Does.Not.Match(@"holderNames\[name\] = sn = "), "no unconditional store");
    }

    /// <summary>Both openers that no click asks for test the device: the server's question and the key reset.</summary>
    [Test]
    public void TheKeyLayoutQuestionTestsTheDevice()
    {
        foreach (string file in new[] { "game/ui/HudScene.KeySettingSelect.cs", "game/ui/GameOptionHost.cs" })
            Assert.That(Source(file), Does.Match(@"AsksByItself\((hudModel\.)?IsFeatureEnabled\(0xaf\), TouchDisplay\.Device\)"), file);
    }

    [Test]
    public void HudFeedsFieldNameBannerOnFieldEntry()
    {
        // CUIService::FUN_141adba40 (uiservice.cpp:1346-1360), WorldService::LoadMap (worldservice_1.cpp:3301, 3317):
        // field entry resolves FieldData and map name by map ID (not shared xblock), waits for FieldEntryAnswered on a
        // live session so LoadUgcMap populates the house name, and feeds UISystemText::ShowMessage(name, 7, 0).
        var hud = Source("game/ui/HudScene.cs");
        var fc = Source("game/scripts/world/FieldContents.cs");
        int show = hud.IndexOf("internal void ShowFieldNameOnEntry()", StringComparison.Ordinal);
        int mapName = hud.IndexOf("string MapName()", show, StringComparison.Ordinal);
        Assert.That(show, Is.GreaterThan(-1));
        Assert.That(mapName, Is.GreaterThan(show));
        string body = hud.Substring(show, mapName - show);
        Assert.That(body, Does.Contain("if (live != null && !live.FieldEntryAnswered) return;"), "live field entry waits for ResponseFieldEnter / LoadUgcMap so house names arrive");
        Assert.That(body, Does.Contain("FieldData.FindById(assets.Packs, fid)"), "resolves FieldData by live.FieldId before falling back to xblock");
        Assert.That(body, Does.Contain(".MapName(fd.Id)"), "resolves map name directly from fd.Id without a second xblock lookup");
        Assert.That(body, Does.Contain("SystemText.ShowFieldNameOnEntry("));
        Assert.That(hud, Does.Contain("fieldNamePending = true;"));
        Assert.That(fc, Does.Contain("ShowFieldNameOnEntry();"));
    }

    [Test]
    public void MovieDialogDestroysOwnedTooltipsOnExitTree()
    {
        // TooltipLayer sits under GetTree().Root and outlives scene changes; leaving the tree without Host.Unload()
        // must still destroy any tooltips this MovieDialog's UiHost created in CommonTooltip.
        var md = Source("game/ui/MovieDialog.cs");
        int exitTree = md.IndexOf("public override void _ExitTree()", StringComparison.Ordinal);
        Assert.That(exitTree, Is.GreaterThan(-1));
        int nextField = md.IndexOf("UiStage stage;", exitTree, StringComparison.Ordinal);
        Assert.That(nextField, Is.GreaterThan(exitTree));
        string body = md.Substring(exitTree, nextField - exitTree);
        Assert.That(body, Does.Contain("Host?.DestroyOwnedTooltips();"), "MovieDialog._ExitTree must release host-owned tooltips");
    }

    [Test]
    public void As3ViewGatesWheelBehindHitTestAndSendsUnitDelta()
    {
        // GFxMovieEventHandler (gfxmovieeventhandler.cpp:190-199, 447-452), GFxMovieMain::vfunc_30 (gfxmoviemain.cpp:240-245),
        // InputEventsQueue::AddMouseWheel (sfr_gfx_06f.cpp:104): every wheel notch is ±1 and hits only the view under the pointer.
        var s = Source("game/ui/As3View.cs");
        Assert.That(s, Does.Not.Contain("Player.Wheel(3)"), "UI wheel notch must be ±1, not 3");
        Assert.That(s, Does.Not.Contain("Player.Wheel(-3)"), "UI wheel notch must be ±1, not -3");
        int wheelBranch = s.IndexOf("mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown", StringComparison.Ordinal);
        Assert.That(wheelBranch, Is.GreaterThan(0), "wheel branch handles WheelUp/WheelDown together");
        int allows = s.IndexOf("if (!mouseGate.AllowsWheel(shown, inClip, occluded)) return;", wheelBranch, StringComparison.Ordinal);
        Assert.That(allows, Is.GreaterThan(wheelBranch), "wheel branch gates on visibility, clip rect, and occlusion");
        int guard = s.IndexOf("if (!overWheel)", allows, StringComparison.Ordinal);
        Assert.That(guard, Is.GreaterThan(allows), "wheel branch must check !overWheel");
        int stageWheel = s.IndexOf("Player.WheelStage(", guard, StringComparison.Ordinal);
        Assert.That(stageWheel, Is.GreaterThan(guard), "outside wheel forwards stage-only wheel to stage listeners (PopupMenu, ServerListDialog)");
        int nonConsumeReturn = s.IndexOf("return;", stageWheel, StringComparison.Ordinal);
        int dispatch = s.IndexOf("Ms2.Ui.UiScrollPolicy.DispatchWheel(Player, mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1, Settings.UiScrollSpeed);", wheelBranch, StringComparison.Ordinal);
        Assert.That(s.Substring(guard, nonConsumeReturn - guard), Does.Contain("mb.Pressed && Player.Stage.hasEventListener(\"mouseWheel\")"),
            "stage wheel forwarding is gated on visible view with a stage mouseWheel listener");
        Assert.That(dispatch, Is.GreaterThan(nonConsumeReturn),
            "UiScrollPolicy.DispatchWheel must run only when over, after the !overWheel return, passing unit notch ±1 before the scroll-speed policy");

        // Verify UiScrollPolicy itself preserves the client's ±1 unit delta at default scroll speed.
        Assert.That(UiScrollOptions.DefaultStep, Is.EqualTo(1), "default UI scroll speed must stay at 1 line (unit delta)");
        var policy = Source("src/Ms2.Ui/UiScrollPolicy.cs");
        Assert.That(policy, Does.Not.Contain("player.Wheel(3)"));
        Assert.That(policy, Does.Not.Contain("player.Wheel(-3)"));
        Assert.That(policy, Does.Contain("int dir = sign > 0 ? 1 : -1;"));
        Assert.That(policy, Does.Contain("int steps = linesPerNotch <= 1 ? 1 : EffectiveSteps(target, linesPerNotch);"));
        Assert.That(policy, Does.Contain("player.Wheel(dir);"));

        var rt = new Runtime();
        var layout = new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        var deltas = new List<int>();
        p.Stage.addEventListener("mouseWheel", new AsPlainFunction(rt, new NativeMethod("wheel", (_, a) =>
        {
            if (a.Length > 0 && a[0] is AsMouseEvent me) deltas.Add(me.delta);
            return Rt.Undef;
        })));
        Assert.That(UiScrollPolicy.DispatchWheel(p, 1, UiScrollOptions.DefaultStep), Is.EqualTo(1));
        Assert.That(UiScrollPolicy.DispatchWheel(p, -1, UiScrollOptions.DefaultStep), Is.EqualTo(1));
        Assert.That(deltas, Is.EqualTo(new[] { 1, -1 }), "UiScrollPolicy must deliver unit ±1 wheel delta at default speed");
    }

    [Test]
    public void As3ViewUsesImmediateCachedHitForMotionOcclusion()
    {
        // CUIService::FUN_141aec760 (uiservice.cpp:2896-2910) polls HitTest every 50 ms only for 3D world input gating
        // (AnyMouseOverUi); inter-dialog occlusion inside main.gfx is immediate on every WM_MOUSEMOVE.
        var s = Source("game/ui/As3View.cs");
        int unhandled = s.IndexOf("public override void _UnhandledInput(InputEvent ev)", StringComparison.Ordinal);
        int motion = s.IndexOf("case InputEventMouseMotion mm:", unhandled, StringComparison.Ordinal);
        int button = s.IndexOf("case InputEventMouseButton mb:", motion, StringComparison.Ordinal);
        Assert.That(unhandled, Is.GreaterThan(0));
        Assert.That(motion, Is.GreaterThan(unhandled));
        Assert.That(button, Is.GreaterThan(motion));
        string block = s.Substring(motion, button - motion);
        int visGuard = block.IndexOf("if (!shown) { hitResult = false; hitMarks = -1; return; }", StringComparison.Ordinal);
        int cachedHit = block.IndexOf("bool over = CachedHitShapes(p);", StringComparison.Ordinal);
        Assert.That(visGuard, Is.GreaterThan(-1), "hidden As3Views must not hit-test or occlude visible dialogs below");
        Assert.That(block.Substring(0, visGuard), Does.Contain("bool shown = ViewShown();"), "visibility guard uses ViewShown()");
        Assert.That(cachedHit, Is.GreaterThan(visGuard), "visibility guard must run before CachedHitShapes(p)");
        Assert.That(block, Does.Contain("if (over) CoverBelow(mm);"), "CoverBelow uses immediate hit result");
        Assert.That(block, Does.Contain("if (!over) return;"), "input-handled gate uses immediate hit result");
        Assert.That(block, Does.Not.Contain("if (MouseOverUi)"), "motion occlusion must not depend on the 50 ms-stale MouseOverUi");
        Assert.That(block, Does.Not.Contain("if (!MouseOverUi)"), "motion handled gate must not depend on the 50 ms-stale MouseOverUi");
        Assert.That(s, Does.Contain("if (now - lastMouseTest <= 50) return;"), "50 ms cadence stays for MouseOverUi / AnyMouseOverUi");
        Assert.That(s, Does.Contain("what == NotificationVisibilityChanged && !retired && !ViewShown()) HiddenNow();"), "hiding a live view runs its hidden work at once; a retired view (hidden once at its release) is skipped");
        int hiddenNow = s.IndexOf("void HiddenNow()", StringComparison.Ordinal);
        int hideReleased = s.IndexOf("internal void HideReleased(bool wasShown)", hiddenNow + 1, StringComparison.Ordinal);
        Assert.That(hiddenNow, Is.GreaterThan(-1));
        Assert.That(hideReleased, Is.GreaterThan(hiddenNow));
        Assert.That(s.Substring(hiddenNow, hideReleased - hiddenNow), Does.Contain("MouseOverUi = false; hitResult = false; hitMarks = -1;"), "the hidden work clears MouseOverUi and hitResult immediately");
        Assert.That(s.Substring(hideReleased), Does.Contain("if (wasShown) HiddenNow();"), "a release of a shown view runs the hidden work once");
        Assert.That(s, Does.Contain("if (!ViewShown() || !InClip(viewport)) { hitResult = false; hitMarks = -1; return false; }"), "HitsShapesAt clears cached hitResult when hidden or outside ClipRect");
        Assert.That(s, Does.Contain("v.CachedHitShapes(v.StagePoint(mp))"), "CoveredAt refreshes the cached shape test rather than reading a 50 ms-stale hitResult");
    }

    [Test]
    public void DummyAnchorAsksTheMemoBeforeTheMatricesAndStoresTheAnswer()
    {
        var s = Source("game/scripts/world/DummyAnchor.cs");
        int get = s.IndexOf("memo.TryGet(rows, name, rootName, at, out var r)", StringComparison.Ordinal);
        int find = s.IndexOf("DummyWorld.FindPoint(", StringComparison.Ordinal);
        int set = s.IndexOf("memo.Set(rows, name, rootName, at, r);", StringComparison.Ordinal);
        Assert.That(get, Is.GreaterThan(-1), "the memo lookup");
        Assert.That(find, Is.GreaterThan(get), "the matrices are walked only after a memo miss");
        Assert.That(set, Is.GreaterThan(find), "and the answer, a miss included, is stored");
        Assert.That(s, Does.Contain("memos.GetValue(model"), "one memo per model");
    }

    [Test]
    public void FieldProcessUpdatesBackdropWithoutALocalPlayer()
    {
        var s = Source("game/scripts/Field.cs");
        int proc = s.IndexOf("public override void _Process(double delta)", StringComparison.Ordinal);
        Assert.That(proc, Is.GreaterThan(-1));
        string body = s.Substring(proc);
        int upd = body.IndexOf("backdrop?.Update(camera, player);", StringComparison.Ordinal);
        int ret = body.IndexOf("if (player == null) return;", StringComparison.Ordinal);
        Assert.That(upd, Is.GreaterThan(-1), "Field._Process must update the backdrop");
        Assert.That(ret, Is.GreaterThan(upd), "backdrop.Update must run before the null-player early return (GFxMovieBackground::vfunc_8)");
    }

    [Test]
    public void FieldBackdropValidatesBeforeViewportAndCachesContentAndPosition()
    {
        var s = Source("game/scripts/FieldBackdrop.cs");
        int upd = s.IndexOf("public void Update(Camera3D camera, Node3D player)", StringComparison.Ordinal);
        Assert.That(upd, Is.GreaterThan(-1));
        string body = s.Substring(upd);
        int valid = body.IndexOf("IsInstanceValid(rect)", StringComparison.Ordinal);
        int vp = body.IndexOf("rect.GetViewportRect()", StringComparison.Ordinal);
        Assert.That(valid, Is.GreaterThan(-1));
        Assert.That(vp, Is.GreaterThan(valid), "IsInstanceValid(rect) must run before rect.GetViewportRect()");
        Assert.That(body, Does.Not.Contain("rect.Size"), "Update must use cached content size instead of reading rect.Size each frame");
        Assert.That(s, Does.Contain("FieldBackground.ResizeNoScroll(content.X, content.Y,"), "ResizeNoScroll must pass the bitmap's current width and height");
        Assert.That(s, Does.Contain("if (pos == appliedPos) return;"), "rect.Position must only be written when it changes");
    }

    [Test]
    public void FieldTriggersDropsStaleDrawsWhenLaterEntityReplacesId()
    {
        var s = Source("game/scripts/world/FieldTriggers.cs");
        Assert.That(s, Does.Contain("else meshes.Remove(id);"), "a later entity with the same id must drop an earlier entity's draws");
    }

    /// <summary>SetHdr @0x14125e300 (gameoptionstruct.cpp:2081-2090) reaches the running field: the option dialog's switch
    /// calls Field.ApplyHdr, which switches the bloom step and the glow click (SetSoftParticlesOption, applyeffect.cpp:488-490)
    /// and rescales the lights (ScaleLightIntensity, ms2lightservice.cpp:395-403).</summary>
    [Test]
    public void OptionHdrSwitchReachesTheRunningField()
    {
        var h = Source("game/ui/GameOptionHost.cs");
        Assert.That(h, Does.Contain("Field.Active?.ApplyHdr(state);"), "SetHdr must apply the switch to the running field");
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Contain("bloom.ConvertOnly = !hdrOn;"), "HDR off: the bloom step only converts the frame out");
        Assert.That(f, Does.Contain("glow?.SetActive(hdrOn);"), "HDR off: the glow click stops drawing and processing");
        Assert.That(f, Does.Contain("FieldLights.Rescale(k);"), "the switch rescales the point and spot lights");
        Assert.That(f, Does.Contain("SetSunAndAmbient(k);"), "the switch rescales the ambient and sun dimmers");
        var g = Source("game/scripts/GlowPass.cs");
        Assert.That(g, Does.Contain("SetProcess(active);"), "a switched-off glow pass must not run its _Process");
        var l = Source("game/scripts/FieldLights.cs");
        Assert.That(l, Does.Contain("PutLight(i, current.Lights[i], scale * (current.Lights[i].Night ? nightLamps : fieldBoost), true);"),
            "Rescale re-puts the field lights' columns (the HDR scale times the cycle's factor: the night lamps' share for a night lamp, the lamp boost for the field's own)");
        Assert.That(l, Does.Contain("Refresh();"), "Rescale re-puts the effect lights' columns too (they are scaled as well)");
        Assert.That(l, Does.Contain("PutColourRows(data, w, i, l, scale);"), "every put light carries the HDR scale");
        Assert.That(f, Does.Not.Contain("bloom.Glow = hdrOn"), "Glow stays set: the render thread reads it");
    }
    [Test]
    public void RegionSkillLightPartsGoThroughTheFieldLights()
    {
        var r = Source("game/scripts/world/RegionSkills.cs");
        Assert.That(r, Does.Contain("part.Type == \"light\" && part.Light != null"), "an effect xml's light part is played");
        Assert.That(r, Does.Contain("l.Light = FieldLights.Start(l.Param, l.Pos);"), "it starts at its delay as CombatLayer's lights");
        Assert.That(r, Does.Contain("FieldLights.End(l.Light);"), "its end frees the effect light slot");
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Contain("FieldLights.Clear();"), "a field's build drops the previous field's light set (tests/field_lights_swap.tscn)");
        Assert.That(f, Does.Contain("FieldLights.Clear(lightSet);"), "a leaving field drops its own light set");
    }
    /// <summary>CameraMgr::FUN_140af1de0 (camera.cpp:1687-1706) hands the shaken eye to the running mode's vfunc_3: the trigger
    /// camera's own modes and the home and tool modes show it, the local mode places its next camera at once, and the home mode
    /// (CCameraMode::vfunc_3, no m_f0) does not snap the shown camera.</summary>
    [Test]
    public void EveryCameraModeTakesTheShake()
    {
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Not.Contain("the shakes only run their time"));
        Assert.That(f, Does.Contain("if (Net.CameraShakes.Apply(camera, Net.CameraShakes.Now)) TriggerCamera.Local?.PlaceNext();"),
            "the lock, fly-by, action, local and look-center modes show the shake; the local mode takes its placed camera next");
        int home = f.IndexOf("void UpdateHomeCamera(double dt)", StringComparison.Ordinal);
        Assert.That(home, Is.GreaterThan(-1));
        int end = f.IndexOf("void Shake()", home, StringComparison.Ordinal);
        string body = f.Substring(home, end - home);
        Assert.That(body, Does.Contain("Net.CameraShakes.Apply(camera, Net.CameraShakes.Now);"), "the home mode shows the shake");
        Assert.That(body, Does.Not.Contain("Shake();"), "the home mode's vfunc_3 clears no m_f0: no snap");
        int free = f.IndexOf("void UpdateFreeCamera(", StringComparison.Ordinal);
        Assert.That(free, Is.GreaterThan(-1));
        Assert.That(f.Substring(free, home - free), Does.Contain("Net.CameraShakes.Apply(camera, Net.CameraShakes.Now);"), "the tool mode shows the shake");
    }

    /// <summary>The home camera copies the mode left's farthest zoom (cameramode.cpp:84-88, :285): the free or trigger camera's after
    /// a guide Focus under it (OtherModeFarthest), cleared when the follow or home mode is current.</summary>
    [Test]
    public void TheHomeCameraCopiesTheFreeOrTriggerCamerasFarthestZoom()
    {
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Not.Contain("ours has none and passes the follow camera's"));
        Assert.That(f, Does.Contain("homeCamera.Enter(pend.Offset, pend.Up, target, otherModeFarthest.Copy(homeCameraOn ? homeCamera.MaxZoom : null, zoom.MaxZoom));"));
        Assert.That(f, Does.Contain("focus.ApplyZoom(step, zoom.Setting.Distance, zoom, homeCameraOn ? homeCamera : null, follow, otherModeFarthest);"));
        Assert.That(f, Does.Contain("if (CameraModeType == World.TriggerCamera.Target) otherModeFarthest.Clear();"));
        Assert.That(f, Does.Contain("otherModeFarthest.Clear(); // SetMode(2)"));
    }

    [Test]
    public void TheLocalModesMoveInputTakesTheModesShownRotationNotTheCameraMovePath()
    {
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Not.Contain("what the client's move input reads of the camera in the local mode"));
        Assert.That(f, Does.Contain("camera.GlobalTransform = s.Transform(); modeShown = camera.GlobalBasis;"));
        Assert.That(f, Does.Contain("if (triggerCameraYaw && modeShown is { } shownBasis)"));
        Assert.That(f, Does.Contain("var f = -shownBasis.Z;"));
        int read = f.IndexOf("if (triggerCameraYaw && modeShown is { } shownBasis)");
        Assert.That(read, Is.GreaterThan(f.IndexOf("if (TriggerCamera?.MoveOn == true) MoveCamera((float)delta);")), "read after the path frame, from the basis kept before it");
        Assert.That(Source("game/scripts/Player.cs"), Does.Contain("ProcessPriority = -1;"), "the player steps before the field: the last frame's rotation");
    }

    [Test]
    public void TheCameraMovePathHangsUnderTheCameraTargetsModel()
    {
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Not.Contain("takes no path here"));
        Assert.That(f, Does.Not.Contain("player == null || CameraOffOwnPlayer || p == null"), "an off-own-player target no longer drops the path");
        Assert.That(f, Does.Contain("Ms2.Ui.CameraMoveTarget.Of(cameraTargetNone, npcId, cameraTargetOther != null) switch"));
        Assert.That(f, Does.Contain("Ms2.Ui.CameraMoveTarget.Kind.Npc => ObjectModel?.Invoke(npcId),"));
        Assert.That(f, Does.Contain("Ms2.Ui.CameraMoveTarget.Kind.Other => cameraTargetOther.Model?.Invoke(),"));
        // camera.cpp:2230-2233: a target with no model root starts no path (no fallback to the Y-up node, the path is Z-up).
        Assert.That(f, Does.Contain("var model = Net.EffectAttach.SkeletonOf(root)?.GetParentOrNull<Node3D>();"));
        Assert.That(f, Does.Not.Contain("SkeletonOf(root)?.GetParentOrNull<Node3D>() ?? root"));
        Assert.That(f, Does.Contain("if (model == null) return false;"));
        Assert.That(Source("game/net/RemoteLayer.LocalCamera.cs"), Does.Contain("is { Placeholder: false, Body: { } npc }"), "a placeholder npc has no model");
        Assert.That(Source("game/net/RemoteLayer.LocalCamera.cs"), Does.Contain("field.ObjectModel = ModelOf;"));
        Assert.That(Source("game/ui/HudScene.Observe.cs"), Does.Contain("Model = () => Ms2Godot.Net.LiveSession.Instance?.PcOf(id)?.Visual"));
        Assert.That(Source("game/net/LiveSession.Ride.cs"), Does.Contain("Model = () => remote?.RideeOf(ownerId)?.Visual"));
        Assert.That(Source("game/net/LiveSession.CubeLift.cs"), Does.Contain("Model = () => constructionGuides?.RootOf(g)"));
    }

    /// <summary>The changeCameraAngle key (uiscenegame.cpp:1455-1461, camera.cpp:1241-1248) flips the toggle, and the follow,
    /// home and local modes' vfunc_11 (targetcameramode.cpp:402-408, homecameramode.cpp:355-360) take m_ac / m_a4 while it is on.</summary>
    [Test]
    public void TheChangeCameraAngleKeyFlipsTheToggleAndTheModesTakeItsFov()
    {
        var hud = Source("game/ui/HudScene.FieldShortcuts.cs");
        Assert.That(hud, Does.Contain("if (CameraAngleToggle.IsKey(hudModel.Keys, key))"), "the bound key is read through the key table");
        Assert.That(hud, Does.Contain("f.ChangeCameraAngle();"));
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Not.Contain("the m_ac branch (CameraMgr::FUN_140af01d0, the changeCameraAngle toggle m_240, camera.cpp:1241-1248, 1440-1445) is not ported"));
        int change = f.IndexOf("public void ChangeCameraAngle()", StringComparison.Ordinal);
        Assert.That(change, Is.GreaterThan(-1));
        string body = f.Substring(change, f.IndexOf("void ApplyCameraOption(", change, StringComparison.Ordinal) - change);
        Assert.That(body, Does.Contain("Ms2.Ui.CameraAngleToggle.Flips(camera != null && player != null, true, CameraModeType)"), "the follow mode only");
        Assert.That(body, Does.Contain("cameraAngleOn = !cameraAngleOn;"));
        Assert.That(body, Does.Contain("((World.ILocalCameraFollow)this).Retarget(null);"), "vfunc_33's vfunc_10: the re-target");
        int follow = f.IndexOf("void SetFollowFov(float fov, float unoffsetFov)", StringComparison.Ordinal);
        Assert.That(follow, Is.GreaterThan(-1));
        Assert.That(f.Substring(follow, 140), Does.Contain("fov = Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, fov);"), "the follow and home fov");
        Assert.That(f, Does.Contain("tc.SetTargetModeFov(Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, fov))"), "the local, boss target and look-center modes' inherited vfunc_11");
        Assert.That(f, Does.Contain("if (cameraAngleOn) tc.SetTargetModeFov(Ms2.Ui.CameraAngleToggle.Fov);"), "the option save on those modes");
        Assert.That(f, Does.Contain("float unoffsetFov = Ms2.Formats.Options.CameraOptions.FieldFov(fieldData, camOption, MouseMode);"), "the field load base fov (FUN_140aeb070)");
        Assert.That(f, Does.Contain("modeFov = Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, Ms2.Formats.Options.CameraOptions.ApplyExtraFov(unoffsetFov, Settings.CameraFovOffset));"), "the field load applies CameraAngleToggle on top of field fov + extra offset (FUN_140aeb070)");
    }

    /// <summary>The boss target and look-center modes are the client's current mode as the local one is: they take the player's zoom
    /// options, the fov and speed options, a new target, and give the fog bias.</summary>
    [Test]
    public void TheBossAndLookCenterModesTakeTheOptionsAndTheTarget()
    {
        var f = Source("game/scripts/Field.cs");
        Assert.That(f, Does.Contain("move.Y, move.Z, Settings.CameraZoomNoStop, zoom.ZoomOutScale);"), "the zoom options");
        Assert.That(f, Does.Contain("tc.ApplyOption(fov, looseFinal, looseNow, looseUpdate);"), "the option save (gameoption.cpp:512-528)");
        Assert.That(f, Does.Contain("{ LookCenterMode: { } lookCenter } => lookCenter.Setting.Fov"), "the current fov");
        Assert.That(f, Does.Contain("else TriggerCamera?.RetargetMode();"), "SetCameraTarget (vfunc_24)");
        Assert.That(f, Does.Contain("if (TriggerCamera.ModeDistance is { } bias) SetFogBias(bias);"), "the fog bias (camera.cpp:828-829)");
        var tc = Source("game/scripts/world/TriggerCamera.cs");
        foreach (var call in new[] { "lookCenter.SetFov(fov)", "boss.SetFov(fov)", "lookCenter.ApplyOption(fov, looseFinal, looseNow, looseUpdate)",
                     "boss.ApplyOption(fov, looseFinal, looseNow, looseUpdate)", "lookCenter.Retarget(localTarget?.Position, yaw, height,", "mode == LookCenter ? lookCenter.Distance : null" })
            Assert.That(tc, Does.Contain(call));
    }

    /// <summary>Leaving a field or character between FieldAddUser and TryBindPlayer must clear selfAddAt alongside
    /// bindPending in DropOwnPc so OwnMs2Position never leaks the previous field's position; and ConstructUgcDistance
    /// must read through SalePosts.ReadConstructUgcDistance so a null Constants() does not latch 0f.</summary>
    [Test]
    public void DropOwnPcClearsPendingAddUserPositionAndConstructUgcDistanceDoesNotLatchZero()
    {
        var live = Source("game/net/LiveSession.cs");
        int start = live.IndexOf("void DropOwnPc(", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(-1));
        int end = live.IndexOf("void OnRequestFieldEnter(", start, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(start));
        string dropBody = live[start..end];
        Assert.That(dropBody, Does.Contain("bindPending = false;"), "DropOwnPc clears bindPending");
        Assert.That(dropBody, Does.Contain("selfAddAt = null;"), "DropOwnPc must clear selfAddAt so a leave before bind does not leak the old field position into OwnMs2Position");

        var interact = Source("game/net/LiveSession.Interact.cs");
        Assert.That(interact, Does.Contain("float ConstructUgcDistance() => Ms2.Ui.SalePosts.ReadConstructUgcDistance(ref constructUgcDistance, Constants);"),
            "ConstructUgcDistance must use ReadConstructUgcDistance so null Constants() does not permanently latch 0f");
    }
}
