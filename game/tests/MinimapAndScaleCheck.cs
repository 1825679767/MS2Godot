using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check scene (res://tests/minimap_and_scale.tscn): verifies minimap Tab toggle &amp; mouse-wheel zoom options, first-run
/// 1440p/4K UI scale suggestion + one-time dismissible banner, and clickable text link hover cursor &amp; underline feedback
/// (including real TextNode 0 B hit-testing and mouse-exit/focus-out restore) in the running HUD (offline).
/// NOTE: Deletes <c>user://settings.cfg</c> to test fresh-install scale detection, so always run with an isolated
/// <c>XDG_DATA_HOME</c>. Optionally saves before/after screenshots with --shot-dir DIR --tag TAG.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class MinimapAndScaleCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MinimapAndScaleDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>Driver at the tree root that outlives the scene change to hud.tscn.</summary>
public partial class MinimapAndScaleDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> bad = new();
    string shotDir, tag = "run";
    bool run4kOnly;
    HudScene hud;

    static object GetField(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);

    void Fail(string what) { bad.Add(what); GD.Print("minimap/scale check: FAIL " + what); }

    void Shot(string name)
    {
        if (string.IsNullOrEmpty(shotDir) || DisplayServer.GetName() == "headless") return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        string path = System.IO.Path.Combine(shotDir, $"{tag}_{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print("shot " + path);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task<bool> Until(Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    public override void _Ready()
    {
        Settings.OriginalInventory = true;      // the link step reads the chat movie's own text field
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            else if (args[i] == "--tag") tag = args[i + 1];
        }
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--4k-only") run4kOnly = true;
        CallDeferred(nameof(Run));
    }

    async void Run()
    {
        try
        {
            if (!await Until(() => (hud = GetTree().CurrentScene as HudScene) != null
                && GetField(hud, "minimap") is MovieDialog { Loaded: true }
                && GetField(hud, "minimapSide") is MinimapController, 360))
            {
                Fail("HUD / minimap did not load in time");
                Finish();
                return;
            }
            MouseCursorLayer.Ensure(this);
            await Frames(15);

            var minimap = (MovieDialog)GetField(hud, "minimap");
            var minimapSide = (MinimapController)GetField(hud, "minimapSide");
            await Until(() => MouseCursorLayer.Cursor != null, 120);
            await Frames(8);

            if (!run4kOnly)
            {
                await CheckMinimap(minimap, minimapSide);
                await CheckLinkHover();
            }
            await CheckFirstRunScale();
        }
        catch (Exception ex)
        {
            Fail("exception: " + ex);
        }
        Finish();
    }

    void Finish()
    {
        bool ok = bad.Count == 0;
        GD.Print("minimap/scale check: " + (ok ? "PASS" : "FAIL (" + string.Join("; ", bad) + ")"));
        GetTree().Quit(ok ? 0 : 1);
    }

    async System.Threading.Tasks.Task CheckMinimap(MovieDialog minimap, MinimapController c)
    {
        var view = minimap.View;
        var host = c.Host;
        var maxPanel = host.Child("m_maxpanel") as AsDisplayObject;
        if (maxPanel == null) { Fail("minimap m_maxpanel missing"); return; }

        // Ensure field image loaded for Tab large map
        if (c.CurrentZoom <= 0) Fail("minimap initial zoom invalid");
        double w0 = Rt.ToNumber(host.Get(host.Entity, "m_windowWidth"));
        double h0 = Rt.ToNumber(host.Get(host.Entity, "m_windowHeight"));

        // Find viewport coordinates over the visible minimap window centre (m_maxpanel bounds are the unmasked full map)
        var entityObj = (AsDisplayObject)host.Entity;
        var (gx, gy) = entityObj.LocalToGlobal(w0 * 0.5, h0 * 0.5);
        var mp = view.GetGlobalTransformWithCanvas() * new Vector2((float)gx, (float)gy);
        SendMouseMove(mp);
        await Frames(2);

        Shot("p5_before_initial");

        // Retail default: wheel up 3x resizes frame, zoom stays 1.0
        for (int i = 0; i < 3; i++)
        {
            SendWheel(mp, MouseButton.WheelUp);
            await Frames(2);
        }
        await Frames(4);
        double hRetail = Rt.ToNumber(host.Get(host.Entity, "m_windowHeight"));
        if (!(hRetail > h0 + 20)) Fail($"retail wheel did not resize minimap frame ({h0} -> {hRetail})");
        if (Math.Abs(c.CurrentZoom - 1.0) > 0.05) Fail($"retail wheel changed zoom ({c.CurrentZoom})");
        Shot("p5_before_wheel_resize");

        // Reset frame size back to initial before enabling P5
        for (int i = 0; i < 4; i++) { SendWheel(mp, MouseButton.WheelDown); await Frames(1); }
        await Frames(4);
        double wReset = Rt.ToNumber(host.Get(host.Entity, "m_windowWidth"));
        double hReset = Rt.ToNumber(host.Get(host.Entity, "m_windowHeight"));
        var (gx2, gy2) = entityObj.LocalToGlobal(wReset * 0.5, hReset * 0.5);
        mp = view.GetGlobalTransformWithCanvas() * new Vector2((float)gx2, (float)gy2);
        SendMouseMove(mp);
        await Frames(2);

        // Enable both P5 options live via Settings + MinimapOptionsChanged
        Settings.MinimapWheelZoom = true;
        Settings.MinimapTabToggle = true;
        Settings.NotifyMinimapOptionsChanged();
        await Frames(2);

        // Wheel up 3x: zoom 1.0 -> 1.75, frame stays compact
        for (int i = 0; i < 3; i++)
        {
            SendWheel(mp, MouseButton.WheelUp);
            await Frames(2);
        }
        await Frames(4);
        double hZoom = Rt.ToNumber(host.Get(host.Entity, "m_windowHeight"));
        double wZoom = Rt.ToNumber(host.Get(host.Entity, "m_windowWidth"));
        if (Math.Abs(c.CurrentZoom - 1.75) > 0.05) Fail($"wheel zoom expected 1.75, got {c.CurrentZoom}");
        if (Math.Abs(hZoom - hReset) > 1.0 || Math.Abs(wZoom - wReset) > 1.0)
            Fail($"wheel zoom resized frame ({wReset}x{hReset} -> {wZoom}x{hZoom})");
        Shot("p5_after_wheel_zoom");

        // Tab toggle: press + release keeps large map open; Esc closes it; fine zoom 1.75 preserved
        SendKey(Key.Tab, true);
        await Frames(2);
        SendKey(Key.Tab, false);
        await Frames(4);
        if (!c.TabHeld) Fail("Tab toggle mode did not keep large map open after release");
        Shot("p5_after_tab_toggle");

        SendKey(Key.Escape, true);
        await Frames(2);
        SendKey(Key.Escape, false);
        await Frames(4);
        if (c.TabHeld) Fail("Escape did not close toggled large minimap");
        if (Math.Abs(c.CurrentZoom - 1.75) > 0.05) Fail($"Tab open/close lost fine zoom ({c.CurrentZoom})");

        // Restore options back to defaults
        Settings.MinimapWheelZoom = false;
        Settings.MinimapTabToggle = false;
        Settings.NotifyMinimapOptionsChanged();
        await Frames(2);
    }

    async System.Threading.Tasks.Task CheckLinkHover()
    {
        var cursor = MouseCursorLayer.Cursor;
        if (cursor == null) { Fail("MouseCursorLayer not ready"); return; }

        // Open a chat messenger window (always loaded in HUD) and inject a clickable item link
        var messengers = GetField(hud, "messengers") as System.Collections.IList;
        if (messengers == null || messengers.Count == 0) { Fail("no messenger window in HUD"); return; }
        var pair = messengers[0];
        var movie = (MovieDialog)pair.GetType().GetField("Item1")!.GetValue(pair);
        var side = (MessengerController)pair.GetType().GetField("Item2")!.GetValue(pair);
        if (movie?.View == null || side?.Host == null) { Fail("messenger view missing"); return; }

        // Append a line with plain text followed by a clickable event link
        side.AppendLine("<font size='13'>Plain text <a href='event:itemTooltip,100'><font color='#4CE8FF'>[Clickable Item Link]</font></a> end</font>", MessengerController.Social);
        await Frames(6);

        // Locate the chat log TextField with links
        AsTextField linkField = FindLinkField(movie.Player.Stage);
        if (linkField == null) { Fail("no link-bearing TextField found in messenger"); return; }
        var text = linkField.Text ?? "";
        int plainIdx = text.IndexOf("Plain", StringComparison.Ordinal);
        int linkIdx = text.IndexOf("[Clickable", StringComparison.Ordinal);
        if (plainIdx < 0 || linkIdx < 0) { Fail($"expected link text not found in chat field: '{text}'"); return; }

        var plainRect = linkField.getCharBoundaries(plainIdx + 1);
        var linkRect = linkField.getCharBoundaries(linkIdx + 4);
        if (plainRect == null || linkRect == null) { Fail("char boundaries null in chat field"); return; }

        // Compute scroll offset matching AsTextField.EventLinkAt
        double shift = 0;
        if (linkField.FirstShownLine > 0)
        {
            int line = 0, firstChar = 0;
            for (int k = 0; k < text.Length && line < linkField.FirstShownLine; k++)
                if (text[k] is '\n' or '\r') { line++; firstChar = k + 1; }
            if (firstChar < text.Length && linkField.getCharBoundaries(0) is { } top0 && linkField.getCharBoundaries(firstChar) is { } topN)
                shift = topN.y - top0.y;
        }

        Vector2 ToViewport(double lx, double ly)
        {
            var (gx, gy) = linkField.LocalToGlobal(lx, ly - shift);
            return movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)gx, (float)gy);
        }

        // Hover plain text -> Hand cursor, no hover underline
        var vpPlain = ToViewport(plainRect.x + 2, plainRect.y + plainRect.height * 0.5);
        SendMouseMove(vpPlain);
        await Frames(5);
        if (cursor.GetCursorType() != (int)CursorDelegate.Hand)
            Fail($"plain text cursor expected Hand (0), got {cursor.GetCursorType()}");
        if (CursorDelegate.HoveredLink.Field != null)
            Fail("HoveredLink should be null over plain text");
        Shot("p15_link_before_plain");

        // Find an exact hit point on the link using TextFieldGlyphAt/LinkRunHit (handles exact wrapped TextNode coordinates)
        Vector2? vpLink = null;
        double hitLx = 0, hitLy = 0;
        int hitBegin = 0, hitEnd = 0;
        for (double y = 4; y < linkField.height && vpLink == null; y += 4)
            for (double x = 4; x < linkField.width && vpLink == null; x += 6)
                if (CursorDelegate.TryEventLinkSpanAt(linkField, x, y, out hitBegin, out hitEnd))
                {
                    hitLx = x; hitLy = y;
                    var (gx, gy) = linkField.LocalToGlobal(x, y);
                    vpLink = movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)gx, (float)gy);
                }
        if (vpLink == null) { Fail("could not locate clickable link run hit in chat TextNode"); return; }

        // Hover the link -> Interact cursor + HoveredLink span + TextNode underline
        await Hover(vpLink.Value, () => cursor.GetCursorType() == (int)CursorDelegate.Interact);
        if (cursor.GetCursorType() != (int)CursorDelegate.Interact)
            Fail($"link hover cursor expected Interact (11), got {cursor.GetCursorType()}");
        if (cursor.HintVisible)
            Fail("Interact cursor hint pill should be hidden on link hover");
        if (CursorDelegate.HoveredLink.Field != linkField)
            Fail("HoveredLink did not track chat link field");
        var tn = FindTextNodeWithHover(movie.View);
        if (tn == null) Fail("no TextNode received hover underline");
        Shot("p15_link_after_hover");

        // HIGH-2: Window mouse-exit and focus-out must restore Hand cursor and clear hover underline
        movie.View._Notification((int)Node.NotificationWMMouseExit);
        await Frames(2);
        if (cursor.GetCursorType() != (int)CursorDelegate.Hand || CursorDelegate.HoveredLink.Field != null || (tn != null && tn.HasHoverUnderline))
            Fail("NotificationWMMouseExit did not restore Hand cursor and clear link hover");

        await Hover(vpLink.Value, () => cursor.GetCursorType() == (int)CursorDelegate.Interact);
        if (cursor.GetCursorType() != (int)CursorDelegate.Interact || tn?.HasHoverUnderline != true)
            Fail("re-hovering link after mouse exit did not restore Interact/underline");
        movie.View._Notification((int)Node.NotificationWMWindowFocusOut);
        await Frames(2);
        if (cursor.GetCursorType() != (int)CursorDelegate.Hand || CursorDelegate.HoveredLink.Field != null || (tn != null && tn.HasHoverUnderline))
            Fail("NotificationWMWindowFocusOut did not restore Hand cursor and clear link hover");

        // HIGH-3: Real TextNode 0 B allocation guard across 30+ link spans via real FieldText -> TextNode.GlyphUtf16At and RangeHit
        if (tn != null && tn.Label != null)
        {
            var manySpans = new List<(int Begin, int End)>(40);
            for (int k = 0; k < 40; k++) manySpans.Add((k * 10, k * 10 + 5));
            manySpans.Add((hitBegin, hitEnd));
            manySpans.Sort((a, b) => a.Begin.CompareTo(b.Begin));
            long leastSpan = long.MaxValue;
            for (int pass = 0; pass < 4; pass++)
            {
                long b0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++)
                    CursorDelegate.TryEventLinkSpanInList(linkField, manySpans, hitLx, hitLy, out _, out _);
                leastSpan = Math.Min(leastSpan, GC.GetAllocatedBytesForCurrentThread() - b0);
            }
            if (leastSpan != 0)
                Fail($"real TextNode TryEventLinkSpanInList allocated {leastSpan} B across 100 calls (expected 0 B)");

            var labelPt = new Vector2((float)hitLx, (float)hitLy);
            long leastRange = long.MaxValue;
            for (int pass = 0; pass < 4; pass++)
            {
                long b0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++)
                    tn.RangeHit(labelPt, hitBegin, hitEnd);
                leastRange = Math.Min(leastRange, GC.GetAllocatedBytesForCurrentThread() - b0);
            }
            if (leastRange != 0)
                Fail($"real TextNode.RangeHit allocated {leastRange} B across 100 calls (expected 0 B)");
            GD.Print($"minimap/scale check: real TextNode hit alloc span={leastSpan}B range={leastRange}B");
        }

        // Move back to plain text -> Hand cursor + underline cleared
        SendMouseMove(vpPlain);
        await Frames(4);
        if (cursor.GetCursorType() != (int)CursorDelegate.Hand)
            Fail($"returning to plain text expected Hand (0), got {cursor.GetCursorType()}");
        if (tn != null && tn.HasHoverUnderline)
            Fail("TextNode hover underline did not clear");
    }

    async System.Threading.Tasks.Task CheckFirstRunScale()
    {
        // Use a clean settings.cfg state in this isolated user:// dir
        string cfgPath = ProjectSettings.GlobalizePath(Settings.UserConfig);
        if (System.IO.File.Exists(cfgPath)) System.IO.File.Delete(cfgPath);
        Settings.UiScale = 100;
        UiScale.SetExtraScale(100);
        Settings.FirstRunUiScaleSuggested = 0;
        await Frames(6);
        Shot("p15_scale_before_100");

        // Existing GameOption.xml must NOT be modified
        int blocked = Settings.ApplyFirstRunUiScale(3840, 2160, 1.0f, hasGameOptionFile: true, persist: true);
        if (blocked != 0 || Settings.UiScale != 100)
            Fail($"existing GameOption.xml was modified: {blocked}, UiScale={Settings.UiScale}");

        // Fresh install at 1080p stays 100%
        int hd = Settings.ApplyFirstRunUiScale(1920, 1080, 1.0f, hasGameOptionFile: false, persist: true);
        if (hd != 0 || Settings.UiScale != 100)
            Fail($"fresh 1080p changed scale: {hd}, UiScale={Settings.UiScale}");

        // Fresh install at 4K sets 150%, writes settings.cfg, and displays the one-time banner
        int fourK = Settings.ApplyFirstRunUiScale(3840, 2160, 1.0f, hasGameOptionFile: false, persist: true);
        if (fourK != 150 || Settings.UiScale != 150 || UiScale.ExtraScalePercent != 150)
            Fail($"fresh 4K expected 150%, got {fourK} (Settings={Settings.UiScale}, UiScale={UiScale.ExtraScalePercent})");
        var banner = FirstRunScaleBanner.Ensure(this);
        await Frames(8);
        if (banner == null || !banner.Shown) Fail("FirstRunScaleBanner did not show on fresh 4K suggestion");
        // HIGH-1: banner layer must stay strictly below the talk (UiCanvasOrder.Talk), MessageBoxLayer and MouseCursorLayer
        var msgLayer = MessageBoxLayer.Ensure(this);
        var curLayer = MouseCursorLayer.Instance;
        if (banner != null && banner.Layer >= (msgLayer?.Layer ?? UiCanvasOrder.MessageBox))
            Fail($"FirstRunScaleBanner layer ({banner.Layer}) must be below MessageBoxLayer ({msgLayer?.Layer ?? UiCanvasOrder.MessageBox})");
        if (banner != null && banner.Layer >= UiCanvasOrder.Talk)
            Fail($"FirstRunScaleBanner layer ({banner.Layer}) must be below the talk ({UiCanvasOrder.Talk})");
        if (banner != null && curLayer != null && banner.Layer >= curLayer.Layer)
            Fail($"FirstRunScaleBanner layer ({banner.Layer}) must be below MouseCursorLayer ({curLayer.Layer})");
        Shot("p15_scale_after_150_banner");
        if (banner != null) await CheckBannerTexts(banner);

        // LOW-3: ClickKeep dismisses banner, persists 150% in settings.cfg, and blocks re-suggestion
        banner?.ClickKeep();
        await Frames(4);
        if (Settings.UiScale != 150 || UiScale.ExtraScalePercent != 150 || Settings.FirstRunUiScaleSuggested != 0)
            Fail($"Keep button did not retain 150% (Settings={Settings.UiScale}, UiScale={UiScale.ExtraScalePercent})");
        var checkCfg = new ConfigFile();
        if (checkCfg.Load(Settings.UserConfig) != Error.Ok || (int)checkCfg.GetValue("render", "ui_scale", 0) != 150)
            Fail("Keep did not persist ui_scale=150 in settings.cfg");
        int afterKeep = Settings.ApplyFirstRunUiScale(3840, 2160, 1.0f, hasGameOptionFile: false, persist: true);
        if (afterKeep != 0 || Settings.UiScale != 150)
            Fail($"existing settings.cfg after Keep was altered on second run: {afterKeep}");

        // Re-trigger fresh 4K to also verify Use 100% restores retail scale and blocks re-suggestion
        if (System.IO.File.Exists(cfgPath)) System.IO.File.Delete(cfgPath);
        Settings.UiScale = 100;
        UiScale.SetExtraScale(100);
        int fourK2 = Settings.ApplyFirstRunUiScale(3840, 2160, 1.0f, hasGameOptionFile: false, persist: true);
        if (fourK2 != 150) Fail($"fresh 4K second pass expected 150%, got {fourK2}");
        var banner2 = FirstRunScaleBanner.Ensure(this);
        await Frames(6);
        banner2?.ClickUseClassic();
        await Frames(6);
        if (Settings.UiScale != 100 || UiScale.ExtraScalePercent != 100)
            Fail($"Use 100% button failed (Settings={Settings.UiScale}, UiScale={UiScale.ExtraScalePercent})");
        int second = Settings.ApplyFirstRunUiScale(3840, 2160, 1.0f, hasGameOptionFile: false, persist: true);
        if (second != 0 || Settings.UiScale != 100)
            Fail($"existing settings.cfg was overwritten on second run: {second}");
    }

    /// <summary>The banner's texts are the ones of the player's language, also of one chosen while it is up, and stay in the window.</summary>
    async System.Threading.Tasks.Task CheckBannerTexts(FirstRunScaleBanner banner)
    {
        int was = GameOptions.Language;
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var offered = typeof(GameOptions).GetField("offered", BindingFlags.Static | BindingFlags.NonPublic);
        var ask = typeof(GameOptions).GetField("askLanguage", BindingFlags.Static | BindingFlags.NonPublic);
        var before = (offered.GetValue(null), ask.GetValue(null));
        ask.SetValue(null, false);
        // the languages with texts in the data, not only the ones its region offers
        offered.SetValue(null, Enumerable.Range(0, 8).Where(
            l => packs.List("Xml").Any(e => e.StartsWith($"string/{Ms2.Formats.Options.GameOptionLocale.StringDirectory(l)}/korflash.xml", StringComparison.OrdinalIgnoreCase))).ToArray());
        foreach (int language in (int[])offered.GetValue(null))
        {
            if (!GameOptions.SwitchLanguageNow(language)) { Fail($"the language {language} is not used"); continue; }
            await Frames(3);
            var words = UiAssets.Shared(packs);
            string said = string.Join(" | ", banner.Texts);
            GD.Print($"first-run banner language {language}: {banner.Box} {said}");
            if (said.Contains('$') || said.Contains('{') || !said.Contains("150") || banner.Texts[1] != words.Str("$s_ms2godot_scale_keep")) Fail($"banner in language {language}: {said}");
            if (!GetViewport().GetVisibleRect().Encloses(banner.Box)) Fail($"banner in language {language}: {banner.Box} is not whole in the window");
            Shot($"p15_scale_banner_{language}");
        }
        GameOptions.SwitchLanguageNow(was);
        offered.SetValue(null, before.Item1);
        ask.SetValue(null, before.Item2);
        await Frames(3);
    }

    static AsTextField FindLinkField(AsDisplayObject o)
    {
        if (o is AsTextField tf && CursorDelegate.HasEventLinks(tf)) return tf;
        if (o is AsContainer c)
            for (int i = 0; i < c.numChildren; i++)
                if (FindLinkField(c.getChildAt(i)) is { } hit) return hit;
        return null;
    }

    static TextNode FindTextNodeWithHover(Node n)
    {
        if (n is TextNode tn && tn.HasHoverUnderline) return tn;
        for (int i = 0; i < n.GetChildCount(); i++)
            if (FindTextNodeWithHover(n.GetChild(i)) is { } hit) return hit;
        return null;
    }

    static void SendWheel(Vector2 pos, MouseButton btn)
    {
        Input.ParseInputEvent(new InputEventMouseButton { Position = pos, GlobalPosition = pos, ButtonIndex = btn, Pressed = true });
        Input.ParseInputEvent(new InputEventMouseButton { Position = pos, GlobalPosition = pos, ButtonIndex = btn, Pressed = false });
    }

    /// <summary>Holds the mouse at <paramref name="pos"/> until <paramref name="reached"/>, at most 60 frames: the display's
    /// own pointer may send a motion between two frames too (the window opens under it), which takes the hover away.</summary>
    async System.Threading.Tasks.Task Hover(Vector2 pos, Func<bool> reached)
    {
        for (int i = 0; i < 60; i++)
        {
            SendMouseMove(pos);
            await Frames(2);
            if (reached()) return;
        }
    }

    static void SendMouseMove(Vector2 pos) =>
        Input.ParseInputEvent(new InputEventMouseMotion { Position = pos, GlobalPosition = pos });

    static void SendKey(Key key, bool pressed) =>
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
}
