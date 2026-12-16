using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/startup_backdrop.tscn): verifies StartupBackdrop across setup-form (no data),
/// UI-build progress (determinate), and pipeline warm-up (indeterminate) modes, tip presence iff packs are
/// present, tip rotation timer (~8 s), single cover texture load shared across screens, bottom-anchored bar
/// with tip above it, and layout preservation across window resizes (1280x720, 2560x1440, 1024x768).
/// Optional: -- --shot-dir &lt;dir&gt; saves rendered screenshots for each mode and size into &lt;dir&gt;.
/// </summary>
public partial class StartupBackdropCheck : Control
{
    readonly List<Vector2I> sizes = new();
    string shotDir;
    PackSet packs;
    StartupBackdrop primary, warmup;
    int failures;
    int phase;
    int waitFrames;
    int sizeIndex;
    int modeStep; // 0 = ui-build, 1 = warmup

    public override void _Ready()
    {
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--shot-dir") shotDir = args[i + 1];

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

        // 1. Setup-form (no data) mode: cover shown, bottom band hidden, no tip, no processing
        primary = new StartupBackdrop(showProgress: false);
        AddChild(primary);
        int loadsAfterPrimary = StartupBackdrop.CoverLoadCount;

        Check(primary.Cover.Texture != null, "cover texture loaded");
        Check(primary.Cover.StretchMode == TextureRect.StretchModeEnum.KeepAspectCovered, "cover uses KeepAspectCovered");
        Check(!primary.BottomBand.Visible, "bottom band hidden on first-run form");
        Check(!primary.TipLabel.Visible && string.IsNullOrEmpty(primary.TipLabel.Text), "no tip shown before data is set");
        Check(!primary.IsProcessing(), "backdrop does not process when no tips are active");
        Check(!primary.StepTips(10.0), "advancing timer without data produces no tip");

        // 2. UI-build mode with packs: bottom band visible, tip shown and rotates on ~8 s timer
        primary.ShowProgress("Building the UI from your client's movies (first launch with this client)...", indeterminate: false);
        primary.SetProgress(0.45);
        primary.SetTipPacks(packs);

        Check(primary.BottomBand.Visible, "bottom band visible during UI build");
        Check(!primary.ProgressBar.Indeterminate, "UI build bar is determinate");
        Check(primary.TipLabel.Visible && !string.IsNullOrEmpty(primary.TipLabel.Text), "tip shown when packs are present");
        Check(primary.IsProcessing(), "tip rotation processing active when packs are present");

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

        // 3. Warm-up mode: second StartupBackdrop shares the already-loaded cover texture (single texture load)
        warmup = new StartupBackdrop(showProgress: true);
        warmup.ShowProgress("Preparing the graphics for this computer (once)... 4 s\nCompiling the field's graphics: 12 frames so far", indeterminate: true);
        warmup.SetTipPacks(packs);
        warmup.Visible = false;
        AddChild(warmup);

        Check(ReferenceEquals(primary.Cover.Texture, warmup.Cover.Texture), "setup and warmup share the same cover Texture2D instance");
        Check(StartupBackdrop.CoverLoadCount == loadsAfterPrimary, $"cover texture loaded once (count={StartupBackdrop.CoverLoadCount}, expected {loadsAfterPrimary})");
        Check(warmup.ProgressBar.Indeterminate, "warmup progress bar is indeterminate");
        Check(warmup.TipLabel.Visible && !string.IsNullOrEmpty(warmup.TipLabel.Text), "warmup shows tip when packs are present");

        if (shotDir != null)
            System.IO.Directory.CreateDirectory(shotDir);

        ApplyNextSizeAndMode();
    }

    void ApplyNextSizeAndMode()
    {
        if (sizeIndex >= sizes.Count)
        {
            Finish();
            return;
        }
        var target = sizes[sizeIndex];
        if (DisplayServer.GetName() != "headless")
        {
            var win = GetWindow();
            win.Mode = Window.ModeEnum.Windowed;
            win.Size = target;
            win.Position = Vector2I.Zero;
        }
        primary.Visible = modeStep == 0;
        warmup.Visible = modeStep == 1;
        phase = 1;
        waitFrames = 5;
    }

    public override void _Process(double delta)
    {
        if (phase == 0) return;
        if (--waitFrames > 0) return;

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
        if (modeStep > 1)
        {
            modeStep = 0;
            sizeIndex++;
        }
        ApplyNextSizeAndMode();
    }

    void VerifyLayout(StartupBackdrop bd, string label, Vector2 vpSize)
    {
        var coverRect = bd.Cover.GetGlobalRect();
        Check(Math.Abs(coverRect.Size.X - vpSize.X) <= 2f && Math.Abs(coverRect.Size.Y - vpSize.Y) <= 2f,
            $"{label}: cover fills viewport ({coverRect.Size} vs {vpSize})");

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
        phase = 0;
        GD.Print($"startup_backdrop: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
