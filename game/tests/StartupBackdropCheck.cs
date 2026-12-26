using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/startup_backdrop.tscn): verifies StartupBackdrop and its 3D StartupLogoCube
/// across setup-form (no data), UI-build progress (determinate), and pipeline warm-up (indeterminate)
/// modes, tip presence iff packs are present, tip rotation timer (~8 s), single cover texture load shared
/// across screens, bottom-anchored bar with tip above it, layout preservation across window resizes
/// (1280x720, 2560x1440, 1024x768), rest-pose alignment against the flat cover, idle motion, and
/// ObjectCount cleanup when leaving the scene.
/// Optional: -- --shot-dir &lt;dir&gt; saves UI-build/warm-up shots; -- --cube-dir &lt;dir&gt; saves flat vs 3D
/// rest-pose shots and an 8-frame idle motion sequence.
/// </summary>
public partial class StartupBackdropCheck : Control
{
    static readonly double[] MotionTimes = { 0.0, 0.9, 1.75, 2.6, 3.5, 4.4, 5.25, 6.15 };

    readonly List<Vector2I> sizes = new();
    string shotDir, cubeDir;
    PackSet packs;
    StartupBackdrop primary, warmup, cleanupProbe;
    TextureRect flatRef;
    int failures;
    int step; // 1 = size/mode loop, 2 = flat ref, 3 = rest pose, 4 = 8-frame motion, 5 = object count cleanup
    int waitFrames;
    int sizeIndex;
    int modeStep;
    int motionIdx;
    double objBaseline;
    double objWhileAlive;
    Image flatImg, restImg, prevMotionImg, handoffSetupImg, handoffWarmupImg;

    public override void _Ready()
    {
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            if (args[i] == "--cube-dir") cubeDir = args[i + 1];
        }

        var screen = DisplayServer.GetName() == "headless"
            ? new Vector2I(2560, 1440)
            : DisplayServer.ScreenGetSize(DisplayServer.GetPrimaryScreen());

        sizes.Add(new Vector2I(Math.Min(1280, screen.X), Math.Min(720, screen.Y)));
        if (screen.X >= 2560 && screen.Y >= 1440)
            sizes.Add(new Vector2I(2560, 1440));
        else if (screen.X >= 1600 && screen.Y >= 900)
            sizes.Add(new Vector2I(Math.Min(1920, screen.X), Math.Min(1080, screen.Y)));
        sizes.Add(new Vector2I(Math.Min(1024, screen.X), Math.Min(768, screen.Y)));

        if (Settings.Ready)
            packs = PackSet.Shared(Settings.DataDir);
        else
            Fail("Settings.Ready is false (set MS2_DATA and MS2_NIFXML)");

        SetAnchorsPreset(LayoutPreset.FullRect);

        // 1. Setup-form (no data) mode: flat cover shown, no 3D cube, bottom band hidden, no tip, no processing
        primary = new StartupBackdrop(showProgress: false);
        AddChild(primary);

        Check(primary.Cover.Texture != null, "cover texture loaded");
        Check(primary.Cover.StretchMode == TextureRect.StretchModeEnum.KeepAspectCovered, "cover uses KeepAspectCovered");
        Check(primary.LogoCube == null, "no 3D cube on first-run form");
        Check(!primary.BottomBand.Visible, "bottom band hidden on first-run form");
        Check(!primary.TipLabel.Visible && string.IsNullOrEmpty(primary.TipLabel.Text), "no tip shown before data is set");
        Check(!primary.IsProcessing(), "backdrop does not process when no tips are active");
        Check(!primary.StepTips(10.0), "advancing timer without data produces no tip");

        // 2. UI-build mode with packs: nocube backdrop + 3D cube + bottom band + rotating tips
        primary.ShowProgress("Building the UI from your client's movies (first launch with this client)...", indeterminate: false);
        primary.SetProgress(0.45);
        primary.SetTipPacks(packs);
        int loadsAfterUiBuild = StartupBackdrop.CoverLoadCount;

        Check(primary.BottomBand.Visible, "bottom band visible during UI build");
        Check(!primary.ProgressBar.Indeterminate, "UI build bar is determinate");
        primary.SetProgress(-1);
        Check(primary.ProgressBar.Indeterminate && !primary.ProgressBar.ShowPercentage, "a step without a known part shows no percentage");
        primary.SetProgress(0.45);
        Check(!primary.ProgressBar.Indeterminate && primary.ProgressBar.ShowPercentage && primary.ProgressBar.Value > 0.4, "the next step's part is shown again");
        Check(primary.TipLabel.Visible && !string.IsNullOrEmpty(primary.TipLabel.Text), "tip shown when packs are present");
        Check(primary.IsProcessing(), "tip rotation processing active when packs are present");
        if (DisplayServer.GetName() != "headless")
            Check(primary.LogoCube != null && primary.LogoCube.CubeMeshNode != null, "3D logo cube created for loading backdrop");

        string firstTip = primary.TipLabel.Text;
        Check(!primary.StepTips(4.0), "tip does not rotate at 4.0 s");
        Check(primary.TipLabel.Text == firstTip, "tip unchanged before 8.0 s");
        Check(primary.StepTips(4.5), "tip rotates once elapsed crosses 8.0 s");
        Check(!string.IsNullOrEmpty(primary.TipLabel.Text), "rotated tip is non-empty");
        Check(primary.TipLabel.Text != firstTip, "rotated tip differs from initial tip");

        // Clearing packs hides tip again and stops processing
        primary.SetTipPacks(null);
        Check(!primary.TipLabel.Visible && string.IsNullOrEmpty(primary.TipLabel.Text), "clearing packs hides and clears tip");
        Check(!primary.IsProcessing(), "clearing packs stops tip rotation processing");
        primary.SetTipPacks(packs);

        // 3. Warm-up mode: second StartupBackdrop shares the already-loaded nocube cover texture (single texture load)
        // and inherits primary's live cube motion clock while primary is still in-tree (SetupScreen -> PipelineWarmup handoff).
        if (primary.LogoCube != null)
            primary.LogoCube.SetElapsed(2.2);
        warmup = new StartupBackdrop(showProgress: true, continueCubeMotion: true);
        warmup.ShowProgress(PipelineWarmup.LabelText + " 4 s\nCompiling the field's graphics: 12 frames so far", indeterminate: true);
        warmup.SetTipPacks(packs);
        warmup.Visible = false;
        AddChild(warmup);

        Check(ReferenceEquals(primary.Cover.Texture, warmup.Cover.Texture), "setup and warmup share the same cover Texture2D instance");
        Check(StartupBackdrop.CoverLoadCount == loadsAfterUiBuild, $"nocube cover texture loaded once (count={StartupBackdrop.CoverLoadCount}, expected {loadsAfterUiBuild})");
        Check(warmup.ProgressBar.Indeterminate, "warmup progress bar is indeterminate");
        Check(!PipelineWarmup.LabelText.Contains("computer"), "the warm-up's text fits a phone too");
        SetupLinesInEveryLanguage(warmup.PhaseLabel);
        warmup.SetProgress(0.3);
        Check(!warmup.ProgressBar.Indeterminate && warmup.ProgressBar.ShowPercentage && Math.Abs(warmup.ProgressBar.Value - 0.3) < 0.001, "a known part fills the bar");
        warmup.SetProgress(-1);
        Check(warmup.ProgressBar.Indeterminate && !warmup.ProgressBar.ShowPercentage, "a step that cannot tell its part leaves the bar running");
        Check(warmup.TipLabel.Visible && !string.IsNullOrEmpty(warmup.TipLabel.Text), "warmup shows tip when packs are present");
        if (DisplayServer.GetName() != "headless")
        {
            Check(warmup.LogoCube != null, "3D logo cube present on warmup backdrop");
            Check(Math.Abs(warmup.LogoCube.ElapsedSeconds - 2.2) < 0.01,
                $"warmup cube inherits live elapsed time while setup backdrop is still in-tree (got {warmup.LogoCube.ElapsedSeconds:F3}, expected 2.200)");
        }

        if (shotDir != null) System.IO.Directory.CreateDirectory(shotDir);
        if (cubeDir != null) System.IO.Directory.CreateDirectory(cubeDir);

        _ = Start();
    }

    async System.Threading.Tasks.Task Start()
    {
        try { await SameSizeInWindowPixels(); }
        catch (Exception e) { Fail(e.ToString()); }
        ApplyNextSizeAndMode();
    }

    /// <summary>The status lines of the first start, as each language has them: the font has every letter, and a line takes at
    /// most two rows of a small phone's width.</summary>
    void SetupLinesInEveryLanguage(Label label)
    {
        Font font = label.GetThemeFont("font");
        int size = label.GetThemeFontSize("font_size");
        var languages = new System.Collections.Generic.List<(string Folder, System.Collections.Generic.IReadOnlyDictionary<string, string> Rows)>
            { ("en", Ms2.Formats.World.GameStrings.OwnFlashText), ("kr", Ms2.Formats.World.OwnKoreanText.Rows) };
        foreach (var (folder, rows) in Ms2.Formats.World.OwnPhoneText.Languages) languages.Add((folder, rows));
        int lines = 0;
        foreach (var (folder, rows) in languages)
            foreach (var (key, text) in rows)
            {
                if (!key.StartsWith(Ms2.Formats.World.SetupTexts.Prefix, StringComparison.Ordinal)) continue;
                lines++;
                string shown = text.Replace("{0}", "1234") + " 123 s", missing = "";
                foreach (var rune in shown.EnumerateRunes()) if (!font.HasChar(rune.Value)) missing += rune;
                if (missing != "") Fail($"{folder} {key}: the font lacks {missing}");
                float wide = font.GetStringSize(shown, HorizontalAlignment.Left, -1, size).X;
                if (wide > 2 * 560) Fail($"{folder} {key}: {wide:0} wide");
            }
        Check(lines == 8 * 15, $"status lines of the first start in eight languages ({lines})");
    }

    /// <summary>The play scene opens under the warm-up's cover and lays out in window pixels: the cover's text and bar keep
    /// their part of the screen, on a phone, a PC and a 4:3 window.</summary>
    async System.Threading.Tasks.Task SameSizeInWindowPixels()
    {
        primary.Visible = false;
        foreach (var (design, pixels) in new[] { (new Vector2(1560, 720), new Vector2(3120, 1440)), (new Vector2(1280, 720), new Vector2(1920, 1080)),
                                                 (new Vector2(1280, 960), new Vector2(1024, 768)) })
        {
            var cover = new StartupBackdrop(showProgress: true, continueCubeMotion: true);
            cover.ShowProgress(PipelineWarmup.LabelText + "\n" + PipelineWarmup.FieldText);
            cover.SetTipSource(() => "A tip.");
            AddChild(cover);
            async System.Threading.Tasks.Task<(float Text, float Bar, float Width)> Part(Vector2 canvas)
            {
                cover.FitTo(canvas);
                for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                cover.LogoCube?.UpdateLayoutIfNeeded();
                VerifyLayout(cover, $"in window pixels {canvas}", canvas);
                return (cover.PhaseLabel.GetGlobalRect().Size.Y / canvas.Y, cover.ProgressBar.GetGlobalRect().Size.Y / canvas.Y, cover.ProgressBar.GetGlobalRect().Size.X / canvas.X);
            }
            var a = await Part(design);
            var b = await Part(pixels);
            Check(a.Text > 0.03f && Math.Abs(a.Text - b.Text) < 0.002f && Math.Abs(a.Bar - b.Bar) < 0.002f && Math.Abs(a.Width - b.Width) < 0.002f,
                $"the cover keeps its size when the window's scale goes off, {design} to {pixels} ({a} and {b})");
            RemoveChild(cover);
            cover.QueueFree();
        }
    }

    void ApplyNextSizeAndMode()
    {
        if (sizeIndex >= sizes.Count)
        {
            StartRestComparison();
            return;
        }
        var target = sizes[sizeIndex];
        SetWindowSize(target);
        primary.Visible = modeStep == 0;
        warmup.Visible = modeStep == 1;
        step = 1;
        waitFrames = 5;
    }

    void StartRestComparison()
    {
        if (DisplayServer.GetName() == "headless")
        {
            StartCleanupCheck();
            return;
        }
        SetWindowSize(new Vector2I(1280, 720));
        primary.Visible = false;
        warmup.Visible = false;

        flatRef = new TextureRect
        {
            Texture = StartupBackdrop.LoadCoverTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        };
        flatRef.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(flatRef);
        step = 2;
        waitFrames = 5;
    }

    void StartCleanupCheck()
    {
        flatImg?.Dispose(); flatImg = null;
        restImg?.Dispose(); restImg = null;
        prevMotionImg?.Dispose(); prevMotionImg = null;
        handoffSetupImg?.Dispose(); handoffSetupImg = null;
        handoffWarmupImg?.Dispose(); handoffWarmupImg = null;

        if (flatRef != null) { flatRef.QueueFree(); flatRef = null; }
        if (primary != null) { primary.QueueFree(); primary = null; }
        if (warmup != null) { warmup.QueueFree(); warmup = null; }

        step = 5;
        waitFrames = 4; // let primary/warmup finish freeing before measuring baseline
    }

    void SetWindowSize(Vector2I target)
    {
        if (DisplayServer.GetName() == "headless") return;
        var win = GetWindow();
        win.Mode = Window.ModeEnum.Windowed;
        win.Size = target;
        win.Position = Vector2I.Zero;
    }

    public override void _Process(double delta)
    {
        if (step == 0) return;
        if (--waitFrames > 0) return;

        if (step == 1)
        {
            var active = modeStep == 0 ? primary : warmup;
            string modeName = modeStep == 0 ? "uibuild" : "warmup";
            var target = sizes[sizeIndex];
            var vpSize = GetViewportRect().Size;

            VerifyLayout(active, $"{modeName}@{target.X}x{target.Y}", vpSize);

            if (shotDir != null && DisplayServer.GetName() != "headless")
            {
                using var img = GetViewport().GetTexture().GetImage();
                if (img != null)
                    img.SavePng(System.IO.Path.Combine(shotDir, $"{modeName}-{target.X}x{target.Y}.png"));
            }

            modeStep++;
            if (modeStep > 1) { modeStep = 0; sizeIndex++; }
            ApplyNextSizeAndMode();
            return;
        }

        if (step == 2)
        {
            flatImg = GetViewport().GetTexture().GetImage();
            if (cubeDir != null && flatImg != null)
                flatImg.SavePng(System.IO.Path.Combine(cubeDir, "flat-1280x720.png"));
            flatRef.QueueFree();
            flatRef = null;

            primary.Visible = true;
            primary.BottomBand.Visible = false;
            primary.LogoCube.SetProcess(false);
            primary.LogoCube.SetElapsed(0.0);
            step = 3;
            waitFrames = 4;
            return;
        }

        if (step == 3)
        {
            restImg = GetViewport().GetTexture().GetImage();
            if (cubeDir != null && restImg != null)
                restImg.SavePng(System.IO.Path.Combine(cubeDir, "rest-1280x720.png"));

            if (flatImg != null && restImg != null)
            {
                var (fullMean, cubeMean, bgMean) = CompareRestVsFlat(flatImg, restImg);
                GD.Print($"startup_backdrop: rest vs flat diff (0..255): full_mean={fullMean:F2}, cube_mean={cubeMean:F2}, outside_cube_mean={bgMean:F2}");
                Check(bgMean < 1.0, $"outside cube matches flat cover exactly (bgMean={bgMean:F2})");
                Check(cubeMean < 12.0, $"3D cube at rest matches painted splash cube closely (cubeMean={cubeMean:F2})");
            }

            motionIdx = 0;
            primary.LogoCube.SetElapsed(MotionTimes[0]);
            step = 4;
            waitFrames = 3;
            return;
        }

        if (step == 4)
        {
            var frame = GetViewport().GetTexture().GetImage();
            if (cubeDir != null && frame != null)
                frame.SavePng(System.IO.Path.Combine(cubeDir, $"motion-{motionIdx}.png"));
            if (motionIdx > 0 && prevMotionImg != null && frame != null)
            {
                double diff = CubeBoxDiff(prevMotionImg, frame);
                Check(diff > 0.5, $"motion frame {motionIdx} (t={MotionTimes[motionIdx]:F2}s) differs from previous frame (diff={diff:F2})");
            }
            prevMotionImg?.Dispose();
            prevMotionImg = frame;

            motionIdx++;
            if (motionIdx < MotionTimes.Length)
            {
                primary.LogoCube.SetElapsed(MotionTimes[motionIdx]);
                waitFrames = 3;
                return;
            }

            // Handoff snap check: freeze primary mid-sway (t=2.2s), capture last setup frame, then construct a fresh
            // warmup backdrop with continueCubeMotion:true while primary is still in-tree and compare first warmup frame.
            warmup.QueueFree();
            warmup = null;
            primary.LogoCube.SetProcess(false);
            primary.LogoCube.SetElapsed(2.2);
            primary.Visible = true;
            primary.BottomBand.Visible = false;
            step = 45;
            waitFrames = 4;
            return;
        }

        if (step == 45)
        {
            handoffSetupImg = GetViewport().GetTexture().GetImage();
            if (cubeDir != null && handoffSetupImg != null)
                handoffSetupImg.SavePng(System.IO.Path.Combine(cubeDir, "handoff-setup-1280x720.png"));

            // Construct warmup with continueCubeMotion:true while primary is STILL in-tree (exact SetupScreen->PipelineWarmup order)
            warmup = new StartupBackdrop(showProgress: true, continueCubeMotion: true);
            warmup.BottomBand.Visible = false;
            AddChild(warmup);
            warmup.LogoCube.SetProcess(false);
            Check(Math.Abs(warmup.LogoCube.ElapsedSeconds - 2.2) < 0.01,
                $"handoff warmup cube clock matches setup cube (got {warmup.LogoCube.ElapsedSeconds:F3}, expected 2.200)");
            primary.Visible = false;
            warmup.Visible = true;
            step = 46;
            waitFrames = 4;
            return;
        }

        if (step == 46)
        {
            handoffWarmupImg = GetViewport().GetTexture().GetImage();
            if (cubeDir != null && handoffWarmupImg != null)
                handoffWarmupImg.SavePng(System.IO.Path.Combine(cubeDir, "handoff-warmup-1280x720.png"));
            if (handoffSetupImg != null && handoffWarmupImg != null)
            {
                double diff = CubeBoxDiff(handoffSetupImg, handoffWarmupImg);
                GD.Print($"startup_backdrop: handoff setup->warmup cube diff (0..255)={diff:F4}");
                Check(diff < 0.5, $"setup->warmup handoff has no cube snap (cube diff={diff:F4})");
            }
            StartCleanupCheck();
            return;
        }

        if (step == 5)
        {
            // Force GC to drop any freed managed wrappers from previous steps, then let Godot drain its unref queue
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            step = 55;
            waitFrames = 3;
            return;
        }

        if (step == 55)
        {
            objBaseline = Performance.GetMonitor(Performance.Monitor.ObjectCount);
            cleanupProbe = new StartupBackdrop(showProgress: true);
            cleanupProbe.ShowProgress("Cleanup probe...", indeterminate: true);
            AddChild(cleanupProbe);
            step = 6;
            waitFrames = 4;
            return;
        }

        if (step == 6)
        {
            objWhileAlive = Performance.GetMonitor(Performance.Monitor.ObjectCount);
            Check(objWhileAlive > objBaseline, $"ObjectCount rose while StartupBackdrop alive ({objBaseline} -> {objWhileAlive})");
            cleanupProbe.QueueFree();
            cleanupProbe = null;
            step = 7;
            waitFrames = 4;
            return;
        }

        if (step == 7)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            step = 8;
            waitFrames = 3; // let Godot drain deferred RefCounted unrefs on the main thread
            return;
        }

        if (step == 8)
        {
            double objAfter = Performance.GetMonitor(Performance.Monitor.ObjectCount);
            GD.Print($"startup_backdrop: ObjectCount baseline={objBaseline}, alive={objWhileAlive}, after_free={objAfter}");
            Check(objAfter <= objBaseline, $"ObjectCount returned to baseline after freeing StartupBackdrop (baseline={objBaseline}, after={objAfter})");
            Finish();
        }
    }

    static (double FullMean, double CubeMean, double BgMean) CompareRestVsFlat(Image a, Image b)
    {
        int w = Math.Min(a.GetWidth(), b.GetWidth());
        int h = Math.Min(a.GetHeight(), b.GetHeight());
        var box = StartupCubePose.ComputeBox(w, h);
        int bx0 = Math.Max(0, (int)MathF.Floor(box.X));
        int by0 = Math.Max(0, (int)MathF.Floor(box.Y));
        int bx1 = Math.Min(w, (int)MathF.Ceiling(box.X + box.Size));
        int by1 = Math.Min(h, (int)MathF.Ceiling(box.Y + box.Size));

        double fullSum = 0, cubeSum = 0, bgSum = 0;
        long fullN = 0, cubeN = 0, bgN = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var ca = a.GetPixel(x, y);
                var cb = b.GetPixel(x, y);
                double d = (Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B)) * (255.0 / 3.0);
                fullSum += d; fullN++;
                if (x >= bx0 && x < bx1 && y >= by0 && y < by1) { cubeSum += d; cubeN++; }
                else { bgSum += d; bgN++; }
            }
        }
        return (fullSum / Math.Max(1, fullN), cubeSum / Math.Max(1, cubeN), bgSum / Math.Max(1, bgN));
    }

    static double CubeBoxDiff(Image a, Image b)
    {
        int w = Math.Min(a.GetWidth(), b.GetWidth());
        int h = Math.Min(a.GetHeight(), b.GetHeight());
        var box = StartupCubePose.ComputeBox(w, h);
        int bx0 = Math.Max(0, (int)MathF.Floor(box.X));
        int by0 = Math.Max(0, (int)MathF.Floor(box.Y));
        int bx1 = Math.Min(w, (int)MathF.Ceiling(box.X + box.Size));
        int by1 = Math.Min(h, (int)MathF.Ceiling(box.Y + box.Size));
        double sum = 0;
        long n = 0;
        for (int y = by0; y < by1; y += 2)
        {
            for (int x = bx0; x < bx1; x += 2)
            {
                var ca = a.GetPixel(x, y);
                var cb = b.GetPixel(x, y);
                sum += (Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B)) * (255.0 / 3.0);
                n++;
            }
        }
        return sum / Math.Max(1, n);
    }

    void VerifyLayout(StartupBackdrop bd, string label, Vector2 vpSize)
    {
        var coverRect = bd.Cover.GetGlobalRect();
        Check(Math.Abs(coverRect.Size.X - vpSize.X) <= 2f && Math.Abs(coverRect.Size.Y - vpSize.Y) <= 2f,
            $"{label}: cover fills viewport ({coverRect.Size} vs {vpSize})");

        if (bd.LogoCube != null)
        {
            var expected = StartupCubePose.ComputeBox(vpSize.X, vpSize.Y);
            var cubeRect = bd.LogoCube.DisplayRect.GetGlobalRect();
            Check(Math.Abs(cubeRect.Position.X - expected.X) <= 2f && Math.Abs(cubeRect.Position.Y - expected.Y) <= 2f && Math.Abs(cubeRect.Size.X - expected.Size) <= 2f,
                $"{label}: 3D cube box aligned ({cubeRect} vs ({expected.X:F1},{expected.Y:F1},{expected.Size:F1}))");

            // Projected cube silhouette must stay strictly inside the viewport horizontally (incl. 4:3) and above the progress bar
            float cubeCx = cubeRect.Position.X + cubeRect.Size.X * 0.5f;
            float cubeCy = cubeRect.Position.Y + cubeRect.Size.Y * 0.5f;
            float halfW = (float)(0.7072 / StartupCubePose.OrthoSize) * cubeRect.Size.X;
            float halfH = (float)(StartupCubePose.IsoEdgeProjected / StartupCubePose.OrthoSize) * cubeRect.Size.Y;
            Check(cubeCx - halfW >= 20f && cubeCx + halfW <= vpSize.X - 20f,
                $"{label}: 3D cube silhouette inside viewport X ([{cubeCx - halfW:F1}, {cubeCx + halfW:F1}] in [0, {vpSize.X:F1}])");
            Check(cubeCy + halfH < bd.ProgressBar.GetGlobalRect().Position.Y,
                $"{label}: 3D cube bottom ({cubeCy + halfH:F1}) clears progress bar ({bd.ProgressBar.GetGlobalRect().Position.Y:F1})");
        }

        var bandRect = bd.BottomBand.GetGlobalRect();
        Check(Math.Abs(bandRect.Position.X) <= 2f && Math.Abs(bandRect.Size.X - vpSize.X) <= 2f,
            $"{label}: bottom band spans viewport width ({bandRect} vs {vpSize})");
        Check(Math.Abs(bandRect.End.Y - vpSize.Y) <= 2f,
            $"{label}: bottom band anchored to bottom edge (endY={bandRect.End.Y:F1}, vpH={vpSize.Y:F1})");

        var tipRect = bd.TipLabel.GetGlobalRect();
        var phaseRect = bd.PhaseLabel.GetGlobalRect();
        var barRect = bd.ProgressBar.GetGlobalRect();

        Check(tipRect.Size.Y > 0 && phaseRect.Size.Y > 0 && barRect.Size.Y > 0,
            $"{label}: tip/phase/bar have non-zero height");
        Check(tipRect.Position.Y < phaseRect.Position.Y && phaseRect.Position.Y < barRect.Position.Y,
            $"{label}: vertical order tip ({tipRect.Position.Y:F1}) < phase ({phaseRect.Position.Y:F1}) < bar ({barRect.Position.Y:F1})");
        Check(barRect.Position.Y > vpSize.Y * 0.70f,
            $"{label}: progress bar sits near bottom (y={barRect.Position.Y:F1}, vpH={vpSize.Y:F1})");
        Check(tipRect.Position.X >= 0 && tipRect.End.X <= vpSize.X + 1f && barRect.End.Y <= vpSize.Y + 1f,
            $"{label}: controls stay inside viewport bounds");
    }

    void Check(bool ok, string msg)
    {
        if (!ok) Fail(msg);
    }

    void Fail(string msg)
    {
        failures++;
        GD.Print($"startup_backdrop: FAIL {msg}");
    }

    void Finish()
    {
        step = 0;
        GD.Print($"startup_backdrop: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
