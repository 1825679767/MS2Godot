using System;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/camera_option.tscn) of the camera option page (CGameOptionCamera) on the field camera,
/// through the page's own save (CGameOptionCamera::vfunc_10 @0x141248f10, gameoption.cpp:501-535) and the option file:
/// <list type="bullet">
/// <item>the fov step (s_gameoption_cameraFovStep, the farthest view): the camera's fov is the field's camera fov times
/// step / 100 held to 0.7 .. 1.3 (WorldService::FUN_141bcfc50, worldservice_1.cpp:5815-5827) at once on the save, and the
/// drawn frustum and the blocked check's near plane follow it; with click-to-move on the mouse mode's step is the one
/// (GetCameraFovStep @0x14125b6e0, CMouseController::SetEnabled @0x140ad20f0);</item>
/// <item>the camera speed step: the follow camera's loose is the CameraFinalLoose / CameraCurrentLoose /
/// CameraUpdateLoose constants times step / 100 (gameoption.cpp:513-517, camera.cpp:1838-1842);</item>
/// <item>background transparency: off stops the camera fade (BGTransparencyMgr::SetUserFlags, gameoption.cpp:534;
/// vfunc_1 returns at flags 0, bgtransparencymgr.cpp:378-380);</item>
/// <item>the stored block is applied again by the field load (CameraMgr::FUN_140aeb070 camera.cpp:906-925,
/// FUN_140aec4c0 camera.cpp:1823-1856, MyPC::vfunc_10 mypc.cpp:1001-1002): a reload of the field (phase "set") and a new
/// process on the written option file (phase "restart") keep all three.</item>
/// </list>
///   godot-mono --headless --path . res://tests/camera_option.tscn -- --options-file &lt;fresh file&gt; --field 52000100_qd --no-npcs
///   godot-mono --headless --path . res://tests/camera_option.tscn -- --options-file &lt;same file&gt; --field 52000100_qd --no-npcs --camopt-phase restart
/// --options-file is a user argument (after "--"): the check saves the option file, so it quits with 2 without one rather
/// than write the shared user file.
/// Field 52000100 has camera fov 40. Quits with 0 when it holds, 1 when not, 2 when the field does not load in time.
/// </summary>
public partial class CameraOptionCheck : Node
{
    const int LoadFrames = 60 * 300;
    const float FieldFov = 40f;   // 52000100_qd's <fov value>
    const int SetFov = 70, SetLoose = 20, SetVibrateStrength = 60;   // what phase "set" leaves in the option files
    int frames, fails, stage;
    bool restart;
    Field first;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineUserArgs();
        bool optionsFile = false;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--camopt-phase") restart = args[i + 1] == "restart";
            if (args[i] == "--options-file") optionsFile = true;
        }
        if (!optionsFile)
        {
            GD.Print("camera option: FAIL no --options-file after \"--\": the check would write the shared user option file");
            SetProcess(false);
            GetTree().Quit(2);
            return;
        }
        CallDeferred(MethodName.Move);   // stay on the root across the scene change
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    void Check(bool ok, string what)
    {
        GD.Print($"camera option: {(ok ? "ok" : "FAIL")} {what}");
        if (!ok) fails++;
    }

    static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.001f;

    public override void _Process(double delta)
    {
        if (!(Field.LoadComplete && GetTree().CurrentScene is Field field) || (stage == 1 && field == first))
        {
            if (++frames > LoadFrames) { GD.Print("camera option: FAIL the field did not load"); GetTree().Quit(2); }
            return;
        }
        frames = 0;
        if (restart) { Loaded(field, "restart"); Finish(); return; }
        if (stage == 0)
        {
            first = field;
            OnPage(field);
            stage = 1;
            GetTree().ReloadCurrentScene();   // the field load again, on the stored block
            return;
        }
        Loaded(field, "field reload");
        Finish();
    }

    void Finish()
    {
        GD.Print(fails == 0 ? "camera option: PASS" : $"camera option: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    static float LooseFinal(Field f) => ((World.ILocalCameraFollow)f).LocalPrev.LooseFinal;

    static float LooseConst(Field f) => Ms2.Ui.FeatureElements.Constants(f.Packs).Float("CameraFinalLoose", 0.08f);

    /// <summary>Phase "set": a fresh option file (steps at 100, transparency on), then each option through the page's save.</summary>
    void OnPage(Field field)
    {
        var cam = GetViewport().GetCamera3D();
        float loose0 = LooseConst(field);
        var stored = GameOptions.Current.CameraOption;
        Check(stored.CameraFovStep == 100 && stored.CameraLooseStep == 100 && stored.BgTransparency,
              $"fresh option file: fov step {stored.CameraFovStep}, speed step {stored.CameraLooseStep}, transparency {stored.BgTransparency}");
        Check(Near(cam.Fov, FieldFov), $"fov at load {cam.Fov}, the field's {FieldFov} at step 100");
        Check(Near(LooseFinal(field), loose0), $"loose at load {LooseFinal(field)}, CameraFinalLoose {loose0} at step 100");

        var host = new GameOptionHost(this, field.Packs, s => s);
        var page = (CameraOptionPage)new GameOptionDialog(host).Page(1);
        page.Open(0);

        foreach (int step in new[] { 70, 130, 50, 150 })
        {
            page.State.CameraFovStep = step;
            page.Save();
            float want = FieldFov * Math.Clamp(step / 100f, 0.7f, 1.3f);
            float size = 2f * cam.Near * Mathf.Tan(Mathf.DegToRad(want) * 0.5f);
            float half = field.BlockedCheckHalfExtents().Y, wantHalf = cam.Near * Mathf.Tan(Mathf.DegToRad(want));
            Check(Near(cam.Fov, want) && Near(cam.Size, size) && Near(half, wantHalf),
                  $"fov step {step}: fov {cam.Fov} (want {want}), frustum height {cam.Size:F4} (want {size:F4}), blocked check half height {half:F4} (want {wantHalf:F4})");
        }

        page.State.CameraFovStep = SetFov;
        page.Save();
        if (field.GetNodeOrNull("MouseMove") != null) Check(false, "click-to-move is on before the mouse mode check");
        field.SetMouseControl(true);
        if (field.GetNodeOrNull("MouseMove") != null)   // Field.SetMouseControl's click-to-move node: a player to move
        {
            float wantMouse = FieldFov * Math.Clamp(page.State.CameraFovStepMouseMode / 100f, 0.7f, 1.3f);
            Check(Near(cam.Fov, wantMouse), $"click-to-move on: fov {cam.Fov}, the mouse mode step {page.State.CameraFovStepMouseMode}'s {wantMouse}");
            field.SetMouseControl(false);
            Check(Near(cam.Fov, FieldFov * SetFov / 100f), $"click-to-move off: fov {cam.Fov}, step {SetFov}'s {FieldFov * SetFov / 100f}");
            LockTakesMouseFov(field, wantMouse);
        }
        else GD.Print("camera option: (no player on this field: the mouse mode step not checked)");

        foreach (int step in new[] { 20, 120, SetLoose })
        {
            page.State.CameraLooseStep = step;
            page.Save();
            Check(Near(LooseFinal(field), loose0 * step / 100f), $"speed step {step}: loose {LooseFinal(field)} (want {loose0 * step / 100f})");
        }

        page.State.BgTransparency = false;
        page.Save();
        field.Fade.TestNow();
        Check(field.Fade.Flags == 0 && field.Fade.Faded == 0, $"transparency off: fade flags {field.Fade.Flags}, faded {field.Fade.Faded}");
        page.State.BgTransparency = true;
        page.Save();
        Check(field.Fade.Flags == 1, $"transparency on: fade flags {field.Fade.Flags}");
        page.State.BgTransparency = false;
        // 0% <-> vibrateEffect off round trip preserves remembered non-zero strength (60%) in user://settings.cfg
        page.ShakeStrength = SetVibrateStrength;
        page.Save();
        Check(GameOptions.Current.CameraOption.VibrateEffect && Settings.CameraShakeStrength == SetVibrateStrength
              && Near(Net.CameraShakes.Effects.Strength, SetVibrateStrength / 100f),
              $"vibrateStrength {SetVibrateStrength}: vibrateEffect={GameOptions.Current.CameraOption.VibrateEffect}, cfg={Settings.CameraShakeStrength}, live={Net.CameraShakes.Effects.Strength}");
        page.ShakeStrength = 0;
        page.Save();
        Check(!GameOptions.Current.CameraOption.VibrateEffect && Settings.CameraShakeStrength == SetVibrateStrength
              && Near(Net.CameraShakes.Effects.Strength, 0f),
              $"vibrateStrength 0%: vibrateEffect={GameOptions.Current.CameraOption.VibrateEffect}, kept cfg={Settings.CameraShakeStrength}, live={Net.CameraShakes.Effects.Strength}");
        page.SetVibrateEnabled(true);
        page.Save();
        Check(GameOptions.Current.CameraOption.VibrateEffect && page.ShakeStrength == SetVibrateStrength
              && Near(Net.CameraShakes.Effects.Strength, SetVibrateStrength / 100f),
              $"vibrateStrength restored: vibrateEffect={GameOptions.Current.CameraOption.VibrateEffect}, strength={page.ShakeStrength}, live={Net.CameraShakes.Effects.Strength}");

        host.SaveGameSettings();   // UIGameOptionDialog::FUN_141943ec0: the pages save, then the option file is written
        Check(GameOptions.Current.CameraOption.CameraFovStep == SetFov && Settings.CameraShakeStrength == SetVibrateStrength,
              $"stored fov step {GameOptions.Current.CameraOption.CameraFovStep}, vibrateStrength {Settings.CameraShakeStrength}");

        // Settings.ReloadFromDisk() (used by Settings Import) must clear the cached cameraShakeStrength and re-sync live shakes
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        cfg.SetValue("camera", "shake_strength", 40);
        cfg.Save(Settings.UserConfig);
        Settings.ReloadFromDisk();
        Check(Settings.CameraShakeStrength == 40 && Near(Net.CameraShakes.Effects.Strength, 0.4f),
              $"ReloadFromDisk: cfg={Settings.CameraShakeStrength} (want 40), live={Net.CameraShakes.Effects.Strength} (want 0.4)");
        Settings.SaveCameraShakeStrength(SetVibrateStrength);
        Net.CameraShakes.SyncOption();

        // MS2_CAMERA_SHAKE_STRENGTH env override locks the Camera tab slider and refuses writes to user://settings.cfg
        string prevEnv = System.Environment.GetEnvironmentVariable("MS2_CAMERA_SHAKE_STRENGTH");
        try
        {
            System.Environment.SetEnvironmentVariable("MS2_CAMERA_SHAKE_STRENGTH", "80");
            Settings.ReloadCameraShakeStrength();
            Check(host.CameraShakeStrengthLock != null && Settings.CameraShakeStrength == 80,
                  $"env lock: reason='{host.CameraShakeStrengthLock}', value={Settings.CameraShakeStrength}");
            host.SaveCameraShakeStrength(20, 20);
            Check(Settings.CameraShakeStrength == 80, $"env lock refused overwrite: cfg={Settings.CameraShakeStrength}");
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("MS2_CAMERA_SHAKE_STRENGTH", prevEnv);
            Settings.ReloadCameraShakeStrength();
            Net.CameraShakes.SyncOption();
        }
    }

    /// <summary>A running lock mode (CameraMgr::ChangeMode(4), camera.cpp:928-944) with its own fov takes the mouse-mode fov
    /// change itself (FUN_140ad4ff0 -> CCameraMode::vfunc_11, cameramode.cpp:157-164), both ways, and the follow mode keeps it
    /// for its return.</summary>
    void LockTakesMouseFov(Field field, float wantMouse)
    {
        var tc = field.TriggerCamera;
        if (tc == null) { Check(false, "lock mode: the field has no trigger camera"); return; }
        tc.SetSetting(tc.Current);
        tc.SetMode(World.TriggerCamera.Lock, false);
        tc.SetActiveFov(33f);
        Check(tc.RunsModeSetting && Near(tc.Current.Fov, 33f), $"lock mode: running {tc.RunsModeSetting}, fov {tc.Current.Fov} (want 33)");
        field.SetMouseControl(true);
        Check(Near(tc.Current.Fov, wantMouse) && Near(tc.Shown?.Fov ?? 0f, wantMouse),
              $"lock mode, click-to-move on: the lock's fov {tc.Current.Fov}, shown {tc.Shown?.Fov} (want {wantMouse})");
        field.SetMouseControl(false);
        float back = FieldFov * SetFov / 100f;
        Check(Near(tc.Current.Fov, back), $"lock mode, click-to-move off: the lock's fov {tc.Current.Fov} (want {back})");
        tc.SetMode(World.TriggerCamera.Target, false);
        Check(!tc.RunsModeSetting, "lock mode ended");
    }

    /// <summary>A field load on the stored block: fov step 70, speed step 20, transparency off.</summary>
    void Loaded(Field field, string what)
    {
        var cam = GetViewport().GetCamera3D();
        var stored = GameOptions.Current.CameraOption;
        Check(stored.CameraFovStep == SetFov && stored.CameraLooseStep == SetLoose && !stored.BgTransparency
              && stored.VibrateEffect && Settings.CameraShakeStrength == SetVibrateStrength,
              $"{what}: stored fov step {stored.CameraFovStep}, speed step {stored.CameraLooseStep}, transparency {stored.BgTransparency}, vibrateEffect {stored.VibrateEffect}, shakeStrength {Settings.CameraShakeStrength}");
        Check(Near(Net.CameraShakes.Effects.Strength, SetVibrateStrength / 100f), $"{what}: shake strength {Net.CameraShakes.Effects.Strength}");
        float want = FieldFov * SetFov / 100f;
        Check(Near(cam.Fov, want), $"{what}: fov {cam.Fov} (want {want})");
        Check(Near(field.BlockedCheckHalfExtents().Y, cam.Near * Mathf.Tan(Mathf.DegToRad(want))), $"{what}: blocked check half height {field.BlockedCheckHalfExtents().Y:F4}");
        float loose = LooseConst(field) * SetLoose / 100f;
        Check(Near(LooseFinal(field), loose), $"{what}: loose {LooseFinal(field)} (want {loose})");
        Check(field.Fade.Flags == 0, $"{what}: fade flags {field.Fade.Flags}");
    }
}
