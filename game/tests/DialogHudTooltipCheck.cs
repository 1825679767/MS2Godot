using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Frame-by-frame check (res://tests/dialog_hud_tooltip.tscn) that clicking or hovering where HUD tooltip elements
/// sit (quick slots, buff icons, exp bar, minimap buttons, menu bar) while a full-screen/modal window hides or covers
/// the HUD (NPC talk, cutscene, loading screen, world map) never flashes a HUD tooltip. Also checks that a tooltip
/// open before the window hides the HUD is rolled out immediately, and that a mid-click hide still clears pressed
/// button state without flashing a tooltip. Quits with 0 when all pass, else 1.
/// </summary>
public partial class DialogHudTooltipCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DialogHudTooltipDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class DialogHudTooltipDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    NpcTalk talk;
    int wait, failures;
    bool started;

    // Frame-by-frame tooltip monitor: incremented every _Process frame where TooltipLayer has an open tooltip
    // while the monitored HUD view is hidden/suppressed.
    bool monitorTooltips;
    Func<bool> monitorActive;
    int monitoredFrameIdx;
    int monitoredTooltipFrames;
    int monitoredPeakOpen;
    int monitoredFirstFrame;
    int monitoredLastFrame;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);

    static object Call(object o, string name, params object[] args)
    {
        foreach (var m in o.GetType().GetMethods(Private))
            if (m.Name == name && m.GetParameters().Length == args.Length) return m.Invoke(o, args);
        throw new MissingMethodException(o.GetType().Name, name);
    }

    void Fail(string what) { failures++; GD.Print("dialog hud tooltip: FAIL " + what); }
    void Pass(string what) => GD.Print("dialog hud tooltip: OK " + what);

    void Finish()
    {
        FieldMoveCover.Lower();
        MovieLayerHost.Layers.LeaveTalk();
        MovieLayerHost.Layers.LeaveCutScene();
        GD.Print($"dialog hud tooltip: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static int OpenTooltipCount() => TooltipLayer.Instance?.Controller?.Open.Count ?? 0;

    static void SendMove(Vector2 pos) =>
        Input.ParseInputEvent(new InputEventMouseMotion { Position = pos, GlobalPosition = pos });

    static void SendButton(Vector2 pos, MouseButton button, bool pressed) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Position = pos, GlobalPosition = pos });

    /// <summary>Moves mouse to a neutral empty corner and waits for any hover tooltip to clear.</summary>
    async Task ClearHover()
    {
        SendMove(new Vector2(2, 2));
        await Frames(6);
        if (OpenTooltipCount() > 0)
        {
            TooltipLayer.Instance?.Controller?.DestroyTooltips();
            await Frames(2);
        }
    }

    /// <summary>Finds a visible interactive child inside <paramref name="root"/> whose viewport center opens a tooltip when hovered.</summary>
    async Task<(string Name, Vector2 Point)?> FindTooltipTarget(MovieDialog movie, AsDisplayObject root, Func<AsDisplayObject, bool> filter = null)
    {
        if (movie?.View == null || root == null) return null;
        var candidates = new List<(string Name, Vector2 Point, double Area)>();
        var xf = movie.View.GetGlobalTransformWithCanvas();
        var win = GetViewport().GetVisibleRect().Size;

        void Walk(AsDisplayObject o)
        {
            if (o == null || !o.IsVisible) return;
            if (o is AsInteractiveObject && (filter == null || filter(o)))
            {
                var b = o.GetBounds(null);
                if (b.W >= 6 && b.H >= 6 && b.W <= 1400 && b.H <= 400)
                {
                    var vp = xf * new Vector2((float)(b.X + b.W * 0.5), (float)(b.Y + b.H * 0.5));
                    if (vp.X >= 4 && vp.Y >= 4 && vp.X < win.X - 4 && vp.Y < win.Y - 4 && movie.View.HitsShapesAt(vp))
                        candidates.Add((string.IsNullOrEmpty(o.InstanceName) ? o.Class?.LocalName ?? "obj" : o.InstanceName, vp, b.W * b.H));
                }
            }
            if (o is AsContainer c)
                for (int i = c.Children.Count - 1; i >= 0; i--) Walk(c.Children[i]);
        }

        Walk(root);
        // Try smaller leaf controls first so we hit individual buttons/slots before outer wrappers.
        return await FirstWithTooltip(candidates.OrderBy(c => c.Area).Select(c => (c.Name, c.Point)));
    }

    /// <summary>The same for a part the engine draws: it is one sprite, and says itself what is under a point and where that stands.</summary>
    async Task<(string Name, Vector2 Point)?> FindTooltipTarget(MovieDialog movie, NativeHudPart part)
    {
        if (movie?.View == null || part == null) return null;
        var xf = movie.View.GetGlobalTransformWithCanvas();
        var win = GetViewport().GetVisibleRect().Size;
        var box = part.Root.GetBounds(part.Root);
        var found = new Dictionary<object, (string Name, Vector2 Point)>();
        for (double y = box.Y + 2; y < box.Y + box.H; y += 4)
            for (double x = box.X + 2; x < box.X + box.W; x += 4)
            {
                if (part.At(x, y) is not { } hit || found.ContainsKey(hit) || part.TooltipOf(hit) == null) continue;
                var (gx, gy) = part.Root.LocalToGlobal(x, y);
                var vp = xf * new Vector2((float)gx, (float)gy);
                if (vp.X >= 4 && vp.Y >= 4 && vp.X < win.X - 4 && vp.Y < win.Y - 4 && movie.View.HitsShapesAt(vp))
                    found.Add(hit, (hit.ToString(), vp));
            }
        return await FirstWithTooltip(found.Values);
    }

    /// <summary>The first of the places where the mouse opens a tooltip.</summary>
    async Task<(string Name, Vector2 Point)?> FirstWithTooltip(IEnumerable<(string Name, Vector2 Point)> candidates)
    {
        foreach (var cand in candidates)
        {
            await ClearHover();
            SendMove(cand.Point);
            // Wait up to 25 frames (~400ms) for both 0ms and 300ms onDelay tooltips.
            for (int f = 0; f < 25; f++)
            {
                await Frames(1);
                if (OpenTooltipCount() > 0)
                {
                    await ClearHover();
                    return (cand.Name, cand.Point);
                }
            }
        }
        await ClearHover();
        return null;
    }

    /// <summary>Adds a real buff icon with an icon/tooltip to MainPlayerInfo so the buff strip can be probed.</summary>
    void EnsureTestBuff(MainPlayerInfoController info, UiModel model)
    {
        if (info?.OwnBuffs == null || model?.Tables?.Additional == null) return;
        int endTick = unchecked((int)(Time.GetTicksMsec() + 600_000ul));
        info.AddCustomBuffEffect(MainPlayerInfoController.RevivalPenaltyBuffId, endTick);
    }

    sealed record HudProbe(string Label, MovieDialog Movie, string TargetName, Vector2 Point);

    /// <summary>Clicks (move, press, release) at <paramref name="pt"/> while counting every process frame that has any tooltip open.</summary>
    async Task<(int FlashFrames, int PeakOpen, int FirstFrame, int LastFrame)> ClickAndWatchFrames(Vector2 pt, MouseButton btn = MouseButton.Left, int watchFrames = 25, Func<bool> active = null)
    {
        await ClearHover();
        monitoredFrameIdx = 0;
        monitoredTooltipFrames = 0;
        monitoredPeakOpen = 0;
        monitoredFirstFrame = -1;
        monitoredLastFrame = -1;
        monitorActive = active;
        monitorTooltips = true;

        SendMove(pt);
        await Frames(2);
        SendButton(pt, btn, true);
        await Frames(1);
        SendButton(pt, btn, false);
        await Frames(watchFrames);

        monitorTooltips = false;
        monitorActive = null;
        return (monitoredTooltipFrames, monitoredPeakOpen, monitoredFirstFrame, monitoredLastFrame);
    }

    async Task<bool> Until(Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    async Task<bool> TalkReady()
    {
        await Frames(5);
        return await Until(() => Get(talk, "side") is TalkCinematicController { Talking: true } c
            && Get(c, "loaded") is true && Get(c, "shown") != null && Get(c, "talkComplete") is true, 1200);
    }

    async Task Run()
    {
        talk = NpcTalk.Current;
        var playerInfoMovie = Get(hud, "playerInfoMovie") as MovieDialog;
        var playerInfo = Get(hud, "playerInfo") as MainPlayerInfoController;
        var expBarMovie = Get(hud, "expBarMovie") as MovieDialog;
        var minimap = Get(hud, "minimap") as MovieDialog;
        var gameMenuMovie = Get(hud, "gameMenuMovie") as MovieDialog;
        var upperHud = Get(hud, "upperHud") as MovieDialog;
        var hudModel = Get(hud, "hudModel") as UiModel;

        if (playerInfoMovie == null || expBarMovie == null || minimap == null || gameMenuMovie == null || upperHud == null)
        {
            Fail("missing one or more HUD movies");
            Finish();
            return;
        }

        // Populate a visible buff icon on MainPlayerInfo
        EnsureTestBuff(playerInfo, hudModel);
        await Frames(10);

        // 1. Discover verified tooltip targets while the HUD is visible (baseline sanity check)
        var probes = new List<HudProbe>();

        var quickSlotRoot = playerInfo?.Host?.Child("m_slot") as AsDisplayObject;
        var quickSlotHit = await FindTooltipTarget(playerInfoMovie, quickSlotRoot);
        if (quickSlotHit is { } qs) probes.Add(new HudProbe("quick_slot", playerInfoMovie, qs.Name, qs.Point));
        else Fail("baseline: could not find a quick slot that opens a tooltip");

        var buffRoot = playerInfo?.Host?.Child("m_effectManager") as AsDisplayObject;
        var buffHit = await FindTooltipTarget(playerInfoMovie, buffRoot);
        if (buffHit is { } bf) probes.Add(new HudProbe("buff_icon", playerInfoMovie, bf.Name, bf.Point));
        else Fail("baseline: could not find a buff icon that opens a tooltip");

        var expHit = expBarMovie.Host?.Controller is ExpBarController { Native: { } bar } ? await FindTooltipTarget(expBarMovie, bar)
            : await FindTooltipTarget(expBarMovie, expBarMovie.Host?.Entity as AsDisplayObject);
        if (expHit is { } ex) probes.Add(new HudProbe("exp_bar", expBarMovie, ex.Name, ex.Point));
        else Fail("baseline: could not find an exp bar element that opens a tooltip");

        var miniHit = minimap.Host?.Controller is MinimapController { Native: { } map } ? await FindTooltipTarget(minimap, map)
            : await FindTooltipTarget(minimap, minimap.Host?.Entity as AsDisplayObject);
        if (miniHit is { } mm) probes.Add(new HudProbe("minimap_btn", minimap, mm.Name, mm.Point));
        else Fail("baseline: could not find a minimap button that opens a tooltip");

        var menuHit = await FindTooltipTarget(gameMenuMovie, gameMenuMovie.Host?.Entity as AsDisplayObject);
        if (menuHit is { } gm) probes.Add(new HudProbe("menu_bar", gameMenuMovie, gm.Name, gm.Point));
        else Fail("baseline: could not find a menu bar button that opens a tooltip");

        var upperHit = await FindTooltipTarget(upperHud, upperHud.Host?.Entity as AsDisplayObject);
        if (upperHit is { } uh) probes.Add(new HudProbe("upper_hud", upperHud, uh.Name, uh.Point));
        else GD.Print("dialog hud tooltip: note: no immediate upper_hud tooltip target found");

        foreach (var p in probes)
            GD.Print($"dialog hud tooltip: baseline {p.Label}: target={p.TargetName} at ({p.Point.X:0},{p.Point.Y:0})");

        if (probes.Count < 5)
        {
            Finish();
            return;
        }

        // Helper to sweep all HUD probes while a given modal/full-screen window is active.
        async Task SweepWindow(string winName, Func<Task> ensureOpen = null, Func<HudProbe, bool> isSuppressed = null)
        {
            foreach (var p in probes)
            {
                if (ensureOpen != null) await ensureOpen();
                var active = isSuppressed == null ? null : (Func<bool>)(() => isSuppressed(p));
                var (leftFrames, leftPeak, lf0, lf1) = await ClickAndWatchFrames(p.Point, MouseButton.Left, 25, active);
                if (ensureOpen != null) await ensureOpen();
                var (rightFrames, rightPeak, rf0, rf1) = await ClickAndWatchFrames(p.Point, MouseButton.Right, 10, active);
                int totalFrames = leftFrames + rightFrames;
                if (totalFrames > 0)
                    Fail($"sweep {winName} x {p.Label}: tooltip flashed on {totalFrames} frame(s) (left={leftFrames} peak={leftPeak} f={lf0}..{lf1}, right={rightFrames} peak={rightPeak} f={rf0}..{rf1})");
                else
                    Pass($"sweep {winName} x {p.Label}: 0 tooltip flashes");
            }
        }

        // 2. NPC talk (real NpcTalk.Start(npc) with TalkCinematic open on its canvas layer (UiCanvasOrder.Talk) + EnterTalk hiding HUD layers)
        var npc = (Get(talk, "npcs") as List<FieldNpcs.Placed>)?.FirstOrDefault(n => n.Row != null && !n.Mob);
        if (talk == null || npc == null)
        {
            Fail("no field npc for NPC talk repro");
        }
        else
        {
            async Task EnsureTalkOpen()
            {
                if (talk.Open && Get(talk, "window") != null) return;
                await ClearHover();
                await Until(() => talk.TalkIntervalElapsed, 1200);
                if (!talk.Start(npc)) { Fail("npc talk did not reopen"); return; }
                await TalkReady();
            }

            // 2a. Clean NPC talk open (mouse NOT over quick slot when talk starts) -> sweep every HUD tooltip element
            // Note: a left click at a HUD coordinate that overlaps TalkCinematic's own Close/Next button closes the talk;
            // EnsureTalkOpen reopens it before the next click, and monitorActive counts frames while the HUD view is hidden.
            await ClearHover();
            if (!talk.Start(npc)) Fail("npc talk did not start");
            else
            {
                await TalkReady();
                await SweepWindow("npc_talk", EnsureTalkOpen, p => !p.Movie.View.IsVisibleInTree());

                if (talk.Open)
                {
                    talk.End();
                    await Until(() => Get(talk, "window") == null, 300);
                    await Frames(5);
                }
            }

            // 2b. Hover-before-open: hover quick slot so tooltip opens, then start NPC talk -> tooltip must close immediately
            await Until(() => talk.TalkIntervalElapsed, 1200);
            var qsProbe = probes[0];
            await ClearHover();
            SendMove(qsProbe.Point);
            bool openedBefore = await Until(() => OpenTooltipCount() > 0, 25);
            if (!openedBefore) Fail("hover-before-talk: baseline quick slot tooltip did not open");
            else if (!talk.Start(npc)) Fail("hover-before-talk: npc talk did not start");
            else
            {
                await Frames(2);
                int stuckAfterOpen = OpenTooltipCount();
                if (stuckAfterOpen > 0) Fail($"hover-before-talk: tooltip remained open ({stuckAfterOpen}) after EnterTalk hid HUD");
                else Pass("hover-before-talk: quick slot tooltip closed immediately on EnterTalk");

                await TalkReady();
                talk.End();
                await Until(() => Get(talk, "window") == null, 300);
                await Frames(5);
            }
        }

        // 3. Cutscene (EnterCutScene hides HUD layers)
        {
            await ClearHover();
            MovieLayerHost.Layers.EnterCutScene();
            await Frames(3);
            await SweepWindow("cutscene");
            MovieLayerHost.Layers.LeaveCutScene();
            await Frames(5);

            var qsProbe = probes[0];
            await ClearHover();
            SendMove(qsProbe.Point);
            await Until(() => OpenTooltipCount() > 0, 25);
            MovieLayerHost.Layers.EnterCutScene();
            await Frames(2);
            if (OpenTooltipCount() > 0) Fail($"hover-before-cutscene: tooltip remained open ({OpenTooltipCount()}) after EnterCutScene");
            else Pass("hover-before-cutscene: quick slot tooltip closed immediately on EnterCutScene");
            MovieLayerHost.Layers.LeaveCutScene();
            await Frames(5);
        }

        // 4. Loading (FieldMoveCover.Raise() + LoadingMovie on CanvasLayer 100)
        {
            await ClearHover();
            // no loading screen stands behind this cover, and the client gives input back after 3 s of that: raised anew for each click
            await SweepWindow("loading", async () =>
            {
                FieldMoveCover.Lower();
                await ClearHover();
                await Frames(1);   // the watch has to see a frame without the cover, else it goes on counting
                FieldMoveCover.Raise();
                await Frames(5);
            });
            FieldMoveCover.Lower();
            await Frames(5);

            var qsProbe = probes[0];
            await ClearHover();
            SendMove(qsProbe.Point);
            await Until(() => OpenTooltipCount() > 0, 25);
            FieldMoveCover.Raise();
            await Frames(5);
            if (OpenTooltipCount() > 0) Fail($"hover-before-loading: tooltip remained open ({OpenTooltipCount()}) after FieldMoveCover.Raise");
            else Pass("hover-before-loading: quick slot tooltip closed immediately on FieldMoveCover.Raise");
            FieldMoveCover.Lower();
            await Frames(5);
        }

        // 5. WorldMap (does NOT hide HUD layers in the client; draws over HUD in CommonDepth.Dialog)
        // Verify that hovering/clicking HUD points covered by WorldMap never triggers a HUD movie hover or HUD tooltip.
        {
            hud.OpenWorldMapScripted();
            await Until(hud.WorldMapOpenScripted, 300);
            await Frames(15);
            var worldMap = Get(hud, "worldMap") as MovieDialog;
            if (worldMap == null || !MovieDialog.IsViewShown(worldMap))
            {
                Fail("world_map did not open");
            }
            else
            {
                foreach (var p in probes)
                {
                    if (!worldMap.View.HitsShapesAt(p.Point))
                    {
                        GD.Print($"dialog hud tooltip: sweep world_map x {p.Label}: point ({p.Point.X:0},{p.Point.Y:0}) not covered by WorldMap shapes (margin)");
                        continue;
                    }
                    // Count tooltips owned by the HUD movie by monitoring p.Movie.Host's tooltipIds table via reflection
                    var ownedField = typeof(UiHost).GetField("tooltipIds", Private);
                    int OwnedCount() => (ownedField?.GetValue(p.Movie.Host) as System.Collections.ICollection)?.Count ?? 0;

                    await ClearHover();
                    int peakOwned = 0;
                    SendMove(p.Point);
                    for (int f = 0; f < 3; f++) { await Frames(1); peakOwned = Math.Max(peakOwned, OwnedCount()); }
                    SendButton(p.Point, MouseButton.Left, true);
                    await Frames(1);
                    peakOwned = Math.Max(peakOwned, OwnedCount());
                    SendButton(p.Point, MouseButton.Left, false);
                    for (int f = 0; f < 15; f++) { await Frames(1); peakOwned = Math.Max(peakOwned, OwnedCount()); }
                    int hudTooltips = peakOwned;
                    if (hudTooltips > 0)
                        Fail($"sweep world_map x {p.Label}: covered HUD movie opened {hudTooltips} tooltip(s) under WorldMap");
                    else
                        Pass($"sweep world_map x {p.Label}: 0 HUD tooltips under WorldMap");
                }
                hud.CloseWorldMapScripted();
                await Frames(10);
            }
        }

        // 6. Mid-click hide: press Left button on visible buff icon, EnterTalk hides HUD mid-hold, release over quick slot
        // Must clear MouseDown (no stuck press) AND produce 0 tooltip flashes.
        {
            var qsProbe = probes[0];
            var bfProbe = probes[1];
            await ClearHover();
            SendMove(bfProbe.Point);
            await Frames(2);
            SendButton(bfProbe.Point, MouseButton.Left, true);
            await Frames(1);
            bool downBeforeHide = bfProbe.Movie.Player.MouseDown;
            MovieLayerHost.Layers.EnterTalk();
            await Frames(2);
            monitoredFrameIdx = 0;
            monitoredTooltipFrames = 0;
            monitoredPeakOpen = 0;
            monitoredFirstFrame = -1;
            monitoredLastFrame = -1;
            monitorTooltips = true;
            SendButton(qsProbe.Point, MouseButton.Left, false);
            await Frames(15);
            monitorTooltips = false;
            bool downAfterRelease = qsProbe.Movie.Player.MouseDown;
            MovieLayerHost.Layers.LeaveTalk();
            await Frames(5);
            if (!downBeforeHide) Fail("mid-click-hide: HUD view did not register press while visible");
            else if (downAfterRelease) Fail("mid-click-hide: HUD view stayed stuck with MouseDown=true after release");
            else if (monitoredTooltipFrames > 0) Fail($"mid-click-hide: release flashed tooltip on {monitoredTooltipFrames} frame(s) (f={monitoredFirstFrame}..{monitoredLastFrame})");
            else Pass("mid-click-hide: release cleared MouseDown cleanly with 0 tooltip flashes");
        }

        // 7. Stale MouseX/Y on unhide: hover quick slot -> EnterTalk -> move cursor away while hidden -> LeaveTalk
        // Wait >50 ms (8 frames) without moving the mouse: SampleMouseOver must sync MouseX/Y from the current cursor
        // position so no ghost tooltip pops up at the stale quick-slot coordinates.
        {
            var qsProbe = probes[0];
            await ClearHover();
            Input.WarpMouse(qsProbe.Point);
            SendMove(qsProbe.Point);
            bool opened = await Until(() => OpenTooltipCount() > 0, 25);
            if (!opened) Fail("stale-unhide: baseline quick slot tooltip did not open");
            else
            {
                MovieLayerHost.Layers.EnterTalk();
                await Frames(2);
                int afterHide = OpenTooltipCount();
                var away = new Vector2(640, 300);
                Input.WarpMouse(away);
                SendMove(away);
                await Frames(2);
                MovieLayerHost.Layers.LeaveTalk();
                int ghostFrames = 0;
                for (int f = 0; f < 10; f++)
                {
                    await Frames(1);
                    if (OpenTooltipCount() > 0) ghostFrames++;
                }
                if (afterHide > 0) Fail($"stale-unhide: tooltip stayed open ({afterHide}) on EnterTalk");
                else if (ghostFrames > 0) Fail($"stale-unhide: ghost tooltip appeared on {ghostFrames} frame(s) after LeaveTalk at stale coordinates");
                else Pass("stale-unhide: 0 ghost tooltips after LeaveTalk when cursor moved away while hidden");
            }
        }

        // 8. Reset paths: window focus loss (rolls out hover + releases held button) and mid-click FieldMoveCover.Raise
        {
            var qsProbe = probes[0];
            await ClearHover();
            Input.WarpMouse(qsProbe.Point);
            SendMove(qsProbe.Point);
            bool opened = await Until(() => OpenTooltipCount() > 0, 25);
            SendButton(qsProbe.Point, MouseButton.Left, true);
            await Frames(1);
            bool downBeforeFocusOut = qsProbe.Movie.Player.MouseDown;
            qsProbe.Movie.View.Notification((int)Node.NotificationApplicationFocusOut);
            await Frames(5);
            int tipsAfterFocusOut = OpenTooltipCount();
            bool downAfterFocusOut = qsProbe.Movie.Player.MouseDown;
            qsProbe.Movie.View.Notification((int)Node.NotificationApplicationFocusIn);
            await Frames(1);
            if (!opened) Fail("focus-loss: baseline quick slot tooltip did not open");
            else if (!downBeforeFocusOut) Fail("focus-loss: press did not set MouseDown");
            else if (tipsAfterFocusOut > 0 || downAfterFocusOut)
                Fail($"focus-loss: lingering state after FocusOut (tooltips={tipsAfterFocusOut}, mouseDown={downAfterFocusOut})");
            else Pass("focus-loss: FocusOut rolled out tooltip and cleared MouseDown");
        }
        {
            var qsProbe = probes[0];
            var bfProbe = probes[1];
            await ClearHover();
            Input.WarpMouse(bfProbe.Point);
            SendMove(bfProbe.Point);
            await Frames(2);
            SendButton(bfProbe.Point, MouseButton.Left, true);
            await Frames(1);
            bool downBeforeCover = bfProbe.Movie.Player.MouseDown;
            FieldMoveCover.Raise();
            await Frames(3);
            bool downUnderCover = bfProbe.Movie.Player.MouseDown;
            int tipsUnderCover = OpenTooltipCount();
            monitoredFrameIdx = 0;
            monitoredTooltipFrames = 0;
            monitoredPeakOpen = 0;
            monitoredFirstFrame = -1;
            monitoredLastFrame = -1;
            monitorTooltips = true;
            SendButton(qsProbe.Point, MouseButton.Left, false);
            await Frames(10);
            monitorTooltips = false;
            FieldMoveCover.Lower();
            await Frames(5);
            if (!downBeforeCover) Fail("mid-click-loading: HUD view did not register press");
            else if (downUnderCover || tipsUnderCover > 0)
                Fail($"mid-click-loading: held state not cleared under FieldMoveCover (mouseDown={downUnderCover}, tooltips={tipsUnderCover})");
            else if (monitoredTooltipFrames > 0)
                Fail($"mid-click-loading: release under FieldMoveCover flashed tooltip on {monitoredTooltipFrames} frame(s)");
            else Pass("mid-click-loading: FieldMoveCover.Raise cleared held press and tooltip cleanly");
        }

        // 9. Post-close regression: after all modals/overlays close, uncovered HUD tooltips and clicks still work cleanly
        {
            var qsProbe = probes[0];
            await ClearHover();
            Input.WarpMouse(qsProbe.Point);
            SendMove(qsProbe.Point);
            bool reopened = await Until(() => OpenTooltipCount() > 0, 25);
            SendButton(qsProbe.Point, MouseButton.Left, true);
            await Frames(1);
            bool downPostClose = qsProbe.Movie.Player.MouseDown;
            SendButton(qsProbe.Point, MouseButton.Left, false);
            await Frames(1);
            bool upPostClose = !qsProbe.Movie.Player.MouseDown;
            await ClearHover();
            bool closedPostClose = OpenTooltipCount() == 0;
            if (!reopened || !downPostClose || !upPostClose || !closedPostClose)
                Fail($"post-close: uncovered HUD interaction broken (reopened={reopened}, down={downPostClose}, up={upPostClose}, closed={closedPostClose})");
            else Pass("post-close: uncovered HUD tooltip hover and click work cleanly after all windows close");
        }

        // 10. Per-mouse-move cost over open 3D viewport with visible HUD views (MED-1 measurement)
        {
            await ClearHover();
            await Frames(2);
            const int MoveCount = 500;
            bool prevAccum = Input.UseAccumulatedInput;
            Input.UseAccumulatedInput = false;
            try
            {
                double mouseMs0 = As3View.MouseMs;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < MoveCount; i++)
                {
                    var pt = new Vector2(520 + (i % 200), 220 + ((i / 200) * 40));
                    SendMove(pt);
                    Input.FlushBufferedEvents();
                }
                double wallMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                double viewMs = As3View.MouseMs - mouseMs0;
                GD.Print($"dialog hud tooltip: move-perf {MoveCount} moves: wall={wallMs:F2} ms ({wallMs / MoveCount:F4} ms/move), As3View.MouseMs={viewMs:F2} ms ({viewMs / MoveCount:F4} ms/move)");
            }
            finally
            {
                Input.UseAccumulatedInput = prevAccum;
            }
        }

        Finish();
    }

    public override void _Process(double delta)
    {
        if (monitorTooltips && (monitorActive == null || monitorActive()))
        {
            monitoredFrameIdx++;
            int c = OpenTooltipCount();
            if (c > 0)
            {
                monitoredTooltipFrames++;
                if (monitoredFirstFrame < 0) monitoredFirstFrame = monitoredFrameIdx;
                monitoredLastFrame = monitoredFrameIdx;
                if (c > monitoredPeakOpen) monitoredPeakOpen = c;
            }
        }
        if (Time.GetTicksMsec() - startMs > 240_000) { Fail("timed out"); Finish(); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (++wait < 40) return;
        hud = h;
        started = true;
        _ = Run();
    }
}
