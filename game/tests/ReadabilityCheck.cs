using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Display proof + material-count + frame-cost check (res://tests/readability_check.tscn) for combat readability options:
/// 1) Damage text scaling 100% / 150% / 200% (crisp build scale + stacking burst shots).
/// 2) Colour-blind presets (Off, Protanopia, Deuteranopia, Tritanopia, HighContrast) on 3 real boss telegraphs
///    (Devorak, Black Bean red/green/blue cubes, Blue Rook) + 5 damage grades (own hit, crit, incoming, heal, miss)
///    from the exact same camera, with Black Bean boss body, scenery floor and a player-owned (CasterMyPc = 1) effect
///    beside them to prove only enemy danger markers (OwnerKind 5/6) and damage grades change.
/// 3) Material count before/after (0 extra effect materials; 0 -> 5 shared damage grade materials).
/// 4) Save + reload persistence via ExperimentalOptions -> user://settings.cfg.
/// 5) Busy boss fight frame cost (wall, render CPU/GPU, DamageText and EffectInstance component ms + B/frame) Off vs active presets.
/// Pass `-- --out DIR` to save PNG shots. Quits 0 on pass, 1 on failure.
/// </summary>
public partial class ReadabilityCheck : Node3D
{
    const string NpcArchive = "Resource/Model/Npc";
    int failures;
    string outDir;

    void Fail(string what) { failures++; GD.Print("readability check: FAIL " + what); }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    Image Grab(string file)
    {
        var img = GetViewport().GetTexture().GetImage();
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
            img.SavePng(Path.Combine(outDir, file));
        }
        return img;
    }

    static double RegionDiffPercent(Image a, Image b, int x0, int y0, int x1, int y1)
    {
        int w = Math.Min(a.GetWidth(), b.GetWidth()), h = Math.Min(a.GetHeight(), b.GetHeight());
        x0 = Math.Clamp(x0, 0, w); x1 = Math.Clamp(x1, 0, w);
        y0 = Math.Clamp(y0, 0, h); y1 = Math.Clamp(y1, 0, h);
        long changed = 0, total = 0;
        for (int y = y0; y < y1; y += 2)
            for (int x = x0; x < x1; x += 2)
            {
                var ca = a.GetPixel(x, y);
                var cb = b.GetPixel(x, y);
                total++;
                if (MathF.Abs(ca.R - cb.R) > 0.02f || MathF.Abs(ca.G - cb.G) > 0.02f || MathF.Abs(ca.B - cb.B) > 0.02f)
                    changed++;
            }
        return total == 0 ? 0 : 100.0 * changed / total;
    }

    static int CountEffectMaterials(Node root, out int fxCount, out int dangerCount)
    {
        int mats = 0, fxLocal = 0, dangerLocal = 0;
        void Walk(Node n)
        {
            if (n is EffectInstance fx)
            {
                fxLocal++;
                if (fx.IsDanger) dangerLocal++;
                mats += fx.MaterialCount;
            }
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
        }
        Walk(root);
        fxCount = fxLocal;
        dangerCount = dangerLocal;
        return mats;
    }

    static void SetEffectsProcess(Node root, bool on)
    {
        if (root is EffectInstance fx) fx.SetProcess(on);
        for (int i = 0; i < root.GetChildCount(); i++) SetEffectsProcess(root.GetChild(i), on);
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--out") outDir = args[i + 1];

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        GetTree().Root.Size = new Vector2I(1280, 720);
        Engine.MaxFps = 0;

        // Neutral ambient lighting + dark slate scenery floor
        RenderingServer.GlobalShaderParameterSet("ms2_ambient", new Vector3(0.75f, 0.75f, 0.78f));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_color", new Vector3(0.85f, 0.85f, 0.85f));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_ambient", new Vector3(0.25f, 0.25f, 0.28f));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_specular", new Vector3(0.4f, 0.4f, 0.4f));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_dir", new Vector3(-0.3f, -0.85f, -0.4f).Normalized());
        RenderingServer.GlobalShaderParameterSet("ms2_fog", new Vector4(0, 100000, 0, 1));
        RenderingServer.GlobalShaderParameterSet("ms2_hfog", Vector3.Zero);
        RenderingServer.GlobalShaderParameterSet("ms2_fx_own", 0f);
        RenderingServer.GlobalShaderParameterSet("ms2_light_count", 0f);
        RenderingServer.GlobalShaderParameterSet("ms2_sun_shadow", 0f);

        Settings.DamageTextScale = 0;
        Settings.ColourBlind = ReadabilityOptions.ColourBlindMode.Off;
        RendererSettings.ApplyColourBlind();

        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var assets = new UiAssets(packs);
        var constants = Ms2.Ui.FeatureElements.Constants(packs);

        var env = new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.10f, 0.11f, 0.14f) } };
        AddChild(env);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 25, 0), LightEnergy = 1.1f });

        // Scenery floor (must remain 100% untouched by colour-blind presets)
        var floorMat = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.25f, 0.22f), Roughness = 0.9f };
        var floor = new MeshInstance3D { Name = "SceneryFloor", Mesh = new BoxMesh { Size = new Vector3(4000, 20, 4000), Material = floorMat }, Position = new Vector3(0, -10, 0) };
        AddChild(floor);

        // Camera framing the arena cleanly
        var cam = new Camera3D { Far = 100000, Fov = 46 };
        AddChild(cam);
        cam.LookAtFromPosition(new Vector3(0, 820, 1380), new Vector3(0, 90, 0));
        cam.Current = true;

        var player = new Player { ProcessMode = ProcessModeEnum.Disabled, Position = new Vector3(0, 0, 650) };
        player.AddToGroup(Player.Group);
        AddChild(player);

        // ---- Phase 1: Damage text 100% vs 150% vs 200% (crispness + stacking burst) ----
        await Frames(5);
        var dmg = new DamageText(assets, constants, new Vector2(1280, 720));
        AddChild(dmg);
        var targetNormalsNode = new Node3D { Position = new Vector3(-240, 120, 0) };
        var targetCritsNode = new Node3D { Position = new Vector3(240, 120, 0) };
        AddChild(targetNormalsNode);
        AddChild(targetCritsNode);
        var targetNormals = new DamageTarget(targetNormalsNode, () => targetNormalsNode.GlobalPosition, false);
        var targetCrits = new DamageTarget(targetCritsNode, () => targetCritsNode.GlobalPosition, false);

        float u = UiScale.For(new Vector2(1280, 720));
        var looks = new List<DamageText.ClipLook>();
        foreach (int step in new[] { 100, 150, 200 })
        {
            dmg.ClearAll();
            Settings.DamageTextScale = step == 100 ? 0 : step;
            // Spawn simultaneous normals on the left target and stacked crits on the right target
            dmg.OnPc(targetNormals, 12345, 0, true, user: false);
            dmg.OnPc(targetNormals, 23456, 0, true, user: false);
            dmg.OnPc(targetNormals, 34567, 0, true, user: false);
            dmg.OnPc(targetCrits, 88888, 1, true, user: false);
            dmg.OnPc(targetCrits, 99999, 1, true, user: false);
            dmg._Process(0.05);
            dmg._Process(0.05);
            dmg.ClipLooks(looks);
            double wantScale = u * MathF.Max(1f, step / 100f);
            bool scaleOk = looks.Count > 0 && looks.All(l => Math.Abs(l.AniScale - wantScale) < 1e-3 && Math.Abs(l.GlyphScaleMin - wantScale) < 1e-3);
            GD.Print($"readability check: scale {step}% -> {looks.Count} clips, buildScale {(looks.Count > 0 ? looks[0].AniScale : 0):0.###} (want {wantScale:0.###})");
            if (!scaleOk) Fail($"scale {step}%: buildScale mismatch (want {wantScale:0.###})");
            await Frames(3);
            Grab($"damage_scale_{step}.png");
        }
        Settings.DamageTextScale = 0;
        dmg.ClearAll();
        var target = targetNormals;

        // ---- Phase 2: 3 Real Boss Telegraphs + Boss Body + Scenery + Player Skill + 5 Damage Grades ----
        // Real Black Bean boss body at back-center (must stay 100% untouched!)
        Node3D bossBody = null;
        foreach (var entry in packs.List(NpcArchive))
        {
            if (!entry.ToLowerInvariant().Contains("23000089_b_blackbean") || !entry.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
            bossBody = builder.Build(ModelData.Load(NifFile.Load(spec, packs.Read(NpcArchive, entry))), "BlackBeanBody");
            break;
        }
        if (bossBody != null)
        {
            bossBody.Position = new Vector3(0, 0, -450);
            AddChild(bossBody);
        }
        else Fail("could not load Black Bean boss body model");

        var skills = new RegionSkills(packs, builder);
        AddChild(skills);

        static Xform At(float x, float y, float z, float s = 1f) =>
            new(new Vec3(x, y, z), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, s);

        // 1) Devorak (left): fire dark field cube + splash bomb ready notice (OwnerKind 6 = Boss)
        int hDev1 = skills.Spawn("npc/skill/devilhugeblue/eff_devilhugeblue_firedarkfield_cube.xml", At(-520, -100, 10, 1.35f), true, 1, SoundMusicEffectState.CasterBoss);
        int hDev2 = skills.Spawn("npc/skill/devilhugeblue/eff_devilhugeblue_ready_splashbomb_cube.xml", At(-520, 180, 10, 1.35f), true, 2, SoundMusicEffectState.CasterBoss);
        // 2) Black Bean (center): Red, Green, Blue cube telegraphs (OwnerKind 6 = Boss)
        int hBeanR = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_red.xml", At(-180, -80, 10, 1.25f), true, 3, SoundMusicEffectState.CasterBoss);
        int hBeanG = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_green.xml", At(0, -80, 10, 1.25f), true, 4, SoundMusicEffectState.CasterBoss);
        int hBeanB = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_blue.xml", At(180, -80, 10, 1.25f), true, 5, SoundMusicEffectState.CasterBoss);
        // 3) Blue Rook (right): cube attack + scatter range ground telegraph (OwnerKind 6 = Boss; fallback on GMS2 where Blue Rook is absent)
        int hRook1 = skills.Spawn("npc/skill/bluelukeball/eff_bluelukeball_attack_cube.xml", At(470, 220, 10, 1.35f), true, 6, SoundMusicEffectState.CasterBoss);
        int hRook2 = skills.Spawn("npc/skill/blueluke/eff_blueluke_scatter_range.xml", At(510, -170, 10, 0.72f), true, 7, SoundMusicEffectState.CasterBoss);
        bool hasBlueRook = hRook1 != 0 || hRook2 != 0;
        if (!hasBlueRook)
            hRook1 = skills.Spawn("npc/skill/devilhugeblue/eff_devilhugeblue_splashbomb_cube.xml", At(520, 0, 10, 1.25f), true, 6, SoundMusicEffectState.CasterBoss);
        // 4) Player-owned control effect (OwnerKind 1 = CasterMyPc): MUST STAY 100% UNTOUCHED!
        int hPlayerCtrl = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_red.xml", At(-420, -340, 10, 1.0f), true, 8, SoundMusicEffectState.CasterMyPc, danger: false);
        // 5) Friendly NPC control effect (OwnerKind 5 = CasterNpc, Friendly > 0 -> danger: false): MUST STAY 100% UNTOUCHED!
        int hFriendlyNpcCtrl = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_red.xml", At(0, -340, 10, 1.0f), true, 9, SoundMusicEffectState.CasterNpc, danger: false);

        GD.Print($"readability check: spawned telegraphs dev=({hDev1},{hDev2}) bean=({hBeanR},{hBeanG},{hBeanB}) rook=({hRook1},{hRook2}, blueRook={hasBlueRook}) playerCtrl={hPlayerCtrl} friendlyNpcCtrl={hFriendlyNpcCtrl}");
        if (hDev1 == 0 || hBeanR == 0 || hBeanG == 0 || hBeanB == 0 || hPlayerCtrl == 0 || hFriendlyNpcCtrl == 0)
            Fail("one or more telegraphs failed to spawn");

        // Pose all 5 damage grades across the top of the screen
        dmg.FloatForCheck(grade: 0, pc: false, value: 12345, scale: 1.35f);   // 0: Own normal hit
        dmg.FloatForCheck(grade: 1, pc: false, value: 98765, scale: 1.35f);   // 1: Crit
        dmg.FloatForCheck(grade: 0, pc: true, value: 4321, scale: 1.35f);     // 2: Incoming hit
        dmg.FloatForCheck(grade: 5, pc: true, value: 2500, scale: 1.35f);     // 3: Heal
        dmg.FloatForCheck(grade: 2, pc: false, value: 0, scale: 1.35f);       // 4: Miss
        dmg.PoseForCheck(0, 8, new Vector2(180, 105));
        dmg.PoseForCheck(1, 8, new Vector2(440, 105));
        dmg.PoseForCheck(2, 8, new Vector2(700, 105));
        dmg.PoseForCheck(3, 8, new Vector2(930, 105));
        dmg.PoseForCheck(4, 8, new Vector2(1130, 105));
        dmg.SetProcess(false);

        // Step effects forward to peak visibility, then freeze for exact pixel-locked same-camera shots
        await Frames(18);
        SetEffectsProcess(skills, false);
        await Frames(3);

        int baseFxMats = CountEffectMaterials(skills, out int fxCount, out int dangerCount);
        int baseDmgMats = dmg.SharedGradeMaterialCount;
        GD.Print($"readability check: BEFORE (Off) effectInstances={fxCount} (danger={dangerCount}), effectMaterials={baseFxMats}, damageGradeMaterials={baseDmgMats}");
        if (baseDmgMats != 0) Fail($"expected 0 damage grade materials when Off, got {baseDmgMats}");
        if (dangerCount == 0 || dangerCount >= fxCount) Fail($"expected both danger ({dangerCount}) and non-danger ({fxCount - dangerCount}) effects");

        Image offImg = null;
        var modes = new[]
        {
            (ReadabilityOptions.ColourBlindMode.Off, "preset_0_off.png"),
            (ReadabilityOptions.ColourBlindMode.Protanopia, "preset_1_protanopia.png"),
            (ReadabilityOptions.ColourBlindMode.Deuteranopia, "preset_2_deuteranopia.png"),
            (ReadabilityOptions.ColourBlindMode.Tritanopia, "preset_3_tritanopia.png"),
            (ReadabilityOptions.ColourBlindMode.HighContrast, "preset_4_high_contrast.png"),
        };

        // Project world control points to verify untouched boss body, player skill & friendly NPC regions precisely
        var bossScreen = cam.UnprojectPosition(new Vector3(0, 150, -450));
        var playerCtrlScreen = cam.UnprojectPosition(new Vector3(-420, 10, 340));
        var friendlyCtrlScreen = cam.UnprojectPosition(new Vector3(0, 10, 340));
        GD.Print($"readability check: screen anchors boss=({bossScreen.X:F0},{bossScreen.Y:F0}) playerCtrl=({playerCtrlScreen.X:F0},{playerCtrlScreen.Y:F0}) friendlyNpc=({friendlyCtrlScreen.X:F0},{friendlyCtrlScreen.Y:F0})");

        foreach (var (mode, file) in modes)
        {
            Settings.ColourBlind = mode;
            RendererSettings.ApplyColourBlind();
            await Frames(3);
            var img = Grab(file);
            int curFxMats = CountEffectMaterials(skills, out _, out _);
            int curDmgMats = dmg.SharedGradeMaterialCount;
            if (curFxMats != baseFxMats) Fail($"{mode}: effect material count changed {baseFxMats} -> {curFxMats}");
            int wantDmgMats = mode == ReadabilityOptions.ColourBlindMode.Off ? 0 : 5;
            if (curDmgMats != wantDmgMats) Fail($"{mode}: damage grade material count {curDmgMats}, want {wantDmgMats}");

            if (mode == ReadabilityOptions.ColourBlindMode.Off)
            {
                offImg = img;
                continue;
            }
            double dmgDiff = RegionDiffPercent(offImg, img, 80, 40, 1220, 175);
            double teleDiff = RegionDiffPercent(offImg, img, 120, 340, 1160, 620);
            double bossDiff = RegionDiffPercent(offImg, img, (int)bossScreen.X - 55, (int)bossScreen.Y - 55, (int)bossScreen.X + 55, (int)bossScreen.Y + 55);
            double sceneryDiff = RegionDiffPercent(offImg, img, 15, 650, 140, 710);
            double playerFxDiff = RegionDiffPercent(offImg, img, (int)playerCtrlScreen.X - 35, (int)playerCtrlScreen.Y - 35, (int)playerCtrlScreen.X + 35, (int)playerCtrlScreen.Y + 35);
            double friendlyFxDiff = RegionDiffPercent(offImg, img, (int)friendlyCtrlScreen.X - 35, (int)friendlyCtrlScreen.Y - 35, (int)friendlyCtrlScreen.X + 35, (int)friendlyCtrlScreen.Y + 35);
            GD.Print($"readability check: {mode,-12} fxMats={curFxMats} (delta {curFxMats - baseFxMats}) dmgMats={curDmgMats} | diff% dmg={dmgDiff:F2} telegraphs={teleDiff:F2} bossBody={bossDiff:F2} scenery={sceneryDiff:F2} playerSkill={playerFxDiff:F2} friendlyNpc={friendlyFxDiff:F2}");
            if (dmgDiff < 1.0) Fail($"{mode}: damage grades barely changed ({dmgDiff:F2}%)");
            if (teleDiff < 1.0) Fail($"{mode}: enemy telegraphs barely changed ({teleDiff:F2}%)");
            if (bossDiff > 0.0) Fail($"{mode}: boss body changed ({bossDiff:F2}%)");
            if (sceneryDiff > 0.0) Fail($"{mode}: scenery floor changed ({sceneryDiff:F2}%)");
            if (playerFxDiff > 0.0) Fail($"{mode}: player-owned skill effect changed ({playerFxDiff:F2}%)");
            if (friendlyFxDiff > 0.0) Fail($"{mode}: friendly NPC effect (OwnerKind 5, Friendly > 0) changed ({friendlyFxDiff:F2}%)");
        }

        // Verify toggling back to Off disposes all 5 shared damage grade ShaderMaterials (no resource leak)
        Settings.ColourBlind = ReadabilityOptions.ColourBlindMode.Off;
        RendererSettings.ApplyColourBlind();
        await Frames(2);
        int afterOffDmgMats = dmg.SharedGradeMaterialCount;
        GD.Print($"readability check: AFTER return to Off damageGradeMaterials={afterOffDmgMats}");
        if (afterOffDmgMats != 0) Fail($"expected 0 damage grade materials after returning to Off, got {afterOffDmgMats}");

        // Verify strip materials (Swoosh/Beam/Lightning) cache danger vs non-danger separately with cb_danger set only on danger
        var stripNormal = (ShaderMaterial)SwooshEffect.MaterialFor(null, 0, 1f, danger: false);
        var stripDanger = (ShaderMaterial)SwooshEffect.MaterialFor(null, 0, 1f, danger: true);
        if (ReferenceEquals(stripNormal, stripDanger) || (bool)stripNormal.GetShaderParameter("cb_danger") || !(bool)stripDanger.GetShaderParameter("cb_danger"))
            Fail("strip danger material gating invalid");

        // ---- Phase 3: Save + Reload persistence ----
        var exp = new ExperimentalOptions();
        exp.SaveChoices(new[]
        {
            new KeyValuePair<string, int>("damage_text_scale", 4), // 200%
            new KeyValuePair<string, int>("colour_blind", (int)ReadabilityOptions.ColourBlindMode.Protanopia),
        });
        var cfg = new ConfigFile();
        var err = cfg.Load(Settings.UserConfig);
        string savedScale = err == Error.Ok ? (string)cfg.GetValue("readability", "damage_text_scale", "") : "";
        string savedCb = err == Error.Ok ? (string)cfg.GetValue("readability", "colour_blind", "") : "";
        int parsedScale = ReadabilityOptions.ParseDamageTextScale(savedScale, out bool skOk);
        var parsedCb = ReadabilityOptions.ParseColourBlind(savedCb, out bool cbOk);
        GD.Print($"readability check: save+reload cfg err={err} scale='{savedScale}'->{parsedScale} (ok={skOk}) cb='{savedCb}'->{parsedCb} (ok={cbOk})");
        if (err != Error.Ok || !skOk || parsedScale != 200 || !cbOk || parsedCb != ReadabilityOptions.ColourBlindMode.Protanopia)
            Fail($"save+reload mismatch: err={err} scale={savedScale} cb={savedCb}");
        // Restore defaults cleanly
        exp.SaveChoices(new[]
        {
            new KeyValuePair<string, int>("damage_text_scale", 0),
            new KeyValuePair<string, int>("colour_blind", 0),
        });

        // ---- Phase 4: Busy boss fight frame cost (component ms + B/frame + ObjectCount) ----
        dmg.ClearAll();
        dmg.SetProcess(true);
        SetEffectsProcess(skills, true);
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);

        const int WarmFrames = 120, MeasureFrames = 240;
        var frameMs = new List<double>(MeasureFrames);
        var cpuMs = new List<double>(MeasureFrames);
        var gpuMs = new List<double>(MeasureFrames);
        var sw = new Stopwatch();

        foreach (var (label, scaleOverride, cbMode) in new[]
        {
            ("off_100%", 0, ReadabilityOptions.ColourBlindMode.Off),
            ("protanopia_200%", 200, ReadabilityOptions.ColourBlindMode.Protanopia),
            ("highcontrast_200%", 200, ReadabilityOptions.ColourBlindMode.HighContrast),
        })
        {
            Settings.DamageTextScale = scaleOverride;
            Settings.ColourBlind = cbMode;
            RendererSettings.ApplyColourBlind();
            dmg.ClearAll();
            // Pre-warm damage pools to >= measurement high-water mark (70 batches > 60 measured) across all 5 grades,
            // then expire them back into the pool so the measurement window exercises steady-state reuse (0 B/frame).
            for (int w = 0; w < 70; w++)
            {
                dmg.OnPc(target, 12345 + w, 0, true, user: false);
                dmg.OnPc(target, 67890 + w, 1, true, user: false);
                dmg.OnPc(target, 0, 2, true, user: false);
                dmg.OnPlayer(4321, 0);
                dmg.OnPlayer(1500, 5);
                dmg._Process(0.01);
            }
            for (int w = 0; w < 25; w++) dmg._Process(0.1);
            // Warm up GPU shaders and engine frame loop
            for (int f = 0; f < WarmFrames; f++) await Frames(1);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long bytes0 = GC.GetAllocatedBytesForCurrentThread();
            long obj0 = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            EffectInstance.Count = true;
            EffectInstance.CountBytes = 0; EffectInstance.CountTicks = 0; EffectInstance.CountInstances = 0;
            long dmgTicks = 0, dmgBytes = 0;
            frameMs.Clear(); cpuMs.Clear(); gpuMs.Clear();
            sw.Restart();
            for (int f = 0; f < MeasureFrames; f++)
            {
                if (f % 4 == 0)
                {
                    int batch = f / 4;
                    long b0 = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
                    dmg.OnPc(target, 12345 + batch, 0, true, user: false);
                    dmg.OnPc(target, 67890 + batch, 1, true, user: false);
                    dmg.OnPc(target, 0, 2, true, user: false);
                    dmg.OnPlayer(4321, 0);
                    dmg.OnPlayer(1500, 5);
                    dmgTicks += Stopwatch.GetTimestamp() - t0;
                    dmgBytes += GC.GetAllocatedBytesForCurrentThread() - b0;
                }
                await Frames(1);
                frameMs.Add(sw.Elapsed.TotalMilliseconds);
                cpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp));
                gpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp));
                sw.Restart();
            }
            EffectInstance.Count = false;
            long totalBytes = GC.GetAllocatedBytesForCurrentThread() - bytes0;
            long obj1 = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            double fxMsPerFrame = EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency / MeasureFrames;
            double dmgMsPerFrame = dmgTicks * 1000.0 / Stopwatch.Frequency / MeasureFrames;
            GD.Print($"readability perf [{label}]: {MeasureFrames}f | frame med {P(frameMs, 0.5):0.000} p95 {P(frameMs, 0.95):0.000} ms | " +
                     $"render cpu {P(cpuMs, 0.5):0.000} gpu {P(gpuMs, 0.5):0.000} ms | " +
                     $"fx {fxMsPerFrame:0.0000} ms/f ({EffectInstance.CountBytes / MeasureFrames} B/f, {EffectInstance.CountInstances / (double)MeasureFrames:0.0} inst/f) | " +
                     $"dmgSpawn {dmgMsPerFrame:0.0000} ms/f ({dmgBytes / MeasureFrames} B/f) | " +
                     $"main {totalBytes / MeasureFrames} B/f | ObjectCount {obj1} ({obj1 - obj0:+0;-0}) | dmgMats={dmg.SharedGradeMaterialCount}");
            if (dmgBytes / MeasureFrames > 0) Fail($"{label}: dmgSpawn allocated {dmgBytes / MeasureFrames} B/frame");
            int wantPerfMats = cbMode == ReadabilityOptions.ColourBlindMode.Off ? 0 : 5;
            if (dmg.SharedGradeMaterialCount != wantPerfMats) Fail($"{label}: dmgMats={dmg.SharedGradeMaterialCount}, want {wantPerfMats}");
        }

        Settings.DamageTextScale = 0;
        Settings.ColourBlind = ReadabilityOptions.ColourBlindMode.Off;
        RendererSettings.ApplyColourBlind();

        GD.Print($"readability check: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    static double P(List<double> l, double q)
    {
        var a = l.ToArray();
        Array.Sort(a);
        return a[Math.Min(a.Length - 1, (int)(q * a.Length))];
    }
}
