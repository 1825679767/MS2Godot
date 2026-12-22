using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
/// Display proof + 10-player material-count + frame-cost check (res://tests/effect_opacity_check.tscn) for party and
/// other-player skill effect opacity options (Experimental -> Combat):
/// 1) Spawns Black Bean boss body + boss telegraph (CasterBoss, Full), own skill effect (CasterMyPc, Full), 10 party
///    players casting real DPS region effects + shared swoosh materials (Party), 1 non-party player DPS effect
///    (OtherPlayer), and Priest Sanctuary + Holy Symbol support zones (PartySupport).
/// 2) Verifies 0 per-effect material duplication before/after across 100% -> 25% -> 0%, 1 shared SwooshEffect material
///    across all 10 party players, and 0 new visual nodes/materials when spawning 10 more party DPS casts at 0% while
///    support zones still spawn normally.
/// 3) Captures same-camera pixel-locked shots proving party/other DPS effects dim monotonically (100% > 25% > 0%),
///    boss body, boss telegraph, own effect, scenery, and party support zones stay 0.00% diff when KeepPartySupportZones
///    is on, and support zones dim when KeepPartySupportZones is toggled off.
/// 4) Verifies save + reload persistence through ExperimentalOptions -> user://settings.cfg [combat].
/// 5) Measures busy boss fight frame cost (wall, render CPU/GPU, EffectInstance component ms + B/frame + ObjectCount)
///    at 100% default vs 25% dim vs 0% hide (skipping newly spawned party DPS effects).
/// Pass `-- --out DIR` to save PNG shots. Quits 0 on pass, 1 on failure.
/// </summary>
public partial class EffectOpacityCheck : Node3D
{
    const string NpcArchive = "Resource/Model/Npc";
    /// <summary>Effect steps of 1/60 s before the shots: 0.4 s, when all of them are visible and none reaches another's region.</summary>
    const int ShotSteps = 24;
    int failures;
    string outDir;

    void Fail(string what) { failures++; GD.Print("effect opacity check: FAIL " + what); }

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

    /// <summary>Waits until two shots in a row are the same picture (the first frames still load), at most 120 pairs.</summary>
    async System.Threading.Tasks.Task<bool> PictureSettled()
    {
        byte[] last = null;
        for (int i = 0; i < 120; i++)
        {
            await Frames(3);
            using var img = GetViewport().GetTexture().GetImage();
            byte[] now = img.GetData();
            if (last != null && now.AsSpan().SequenceEqual(last))
            {
                GD.Print($"effect opacity check: picture settled after {i + 1} shots");
                return true;
            }
            last = now;
        }
        return false;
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

    static double RegionMeanLuma(Image img, int x0, int y0, int x1, int y1)
    {
        int w = img.GetWidth(), h = img.GetHeight();
        x0 = Math.Clamp(x0, 0, w); x1 = Math.Clamp(x1, 0, w);
        y0 = Math.Clamp(y0, 0, h); y1 = Math.Clamp(y1, 0, h);
        double sum = 0;
        long total = 0;
        for (int y = y0; y < y1; y += 2)
            for (int x = x0; x < x1; x += 2)
            {
                var c = img.GetPixel(x, y);
                sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
                total++;
            }
        return total == 0 ? 0 : sum / total;
    }

    static int CountEffectMaterials(Node root, out int fxCount, out int partyCount, out int supportCount)
    {
        int mats = 0, fxLocal = 0, partyLocal = 0, supLocal = 0;
        void Walk(Node n)
        {
            if (n is EffectInstance fx)
            {
                fxLocal++;
                if (fx.OpacityGroup == EffectOpacityGroup.Party) partyLocal++;
                if (fx.OpacityGroup == EffectOpacityGroup.PartySupport) supLocal++;
                mats += fx.MaterialCount;
            }
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
        }
        Walk(root);
        fxCount = fxLocal;
        partyCount = partyLocal;
        supportCount = supLocal;
        return mats;
    }

    static void SetEffectsProcess(Node root, bool on)
    {
        if (root is EffectInstance fx) fx.SetProcess(on);
        for (int i = 0; i < root.GetChildCount(); i++) SetEffectsProcess(root.GetChild(i), on);
    }

    static void StepEffects(Node root, double dt)
    {
        if (root is EffectInstance fx && !fx.Finished) fx._Process(dt);
        for (int i = 0; i < root.GetChildCount(); i++) StepEffects(root.GetChild(i), dt);
    }

    static string FirstMotionEffect(SkillTable table, int skillId, string fallback)
    {
        var mo = table.RegionMotion(skillId, 1) ?? table.Motion(skillId, 1, 0);
        return !string.IsNullOrEmpty(mo?.MotionEffect) ? mo.MotionEffect : fallback;
    }

    static Xform At(float x, float y, float z, float s = 1f) =>
        new(new Vec3(x, y, z), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, s);

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--out") outDir = args[i + 1];

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        GetTree().Root.Size = new Vector2I(1280, 720);
        Engine.MaxFps = 0;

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

        Settings.ColourBlind = ReadabilityOptions.ColourBlindMode.Off;
        RendererSettings.ApplyColourBlind();
        Settings.PartyEffectOpacity = 100;
        Settings.OtherEffectOpacity = 100;
        Settings.KeepPartySupportZones = true;
        RendererSettings.ApplyEffectOpacity();

        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var skillTable = SkillTable.For(packs);

        var env = new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.10f, 0.11f, 0.14f) } };
        AddChild(env);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 25, 0), LightEnergy = 1.1f });

        // Dark slate arena floor (must stay 0.00% diff)
        var floorMat = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.20f, 0.22f), Roughness = 0.9f };
        var floor = new MeshInstance3D { Name = "SceneryFloor", Mesh = new BoxMesh { Size = new Vector3(4000, 20, 4000), Material = floorMat }, Position = new Vector3(0, -10, 0) };
        AddChild(floor);

        var cam = new Camera3D { Far = 100000, Fov = 46 };
        AddChild(cam);
        cam.LookAtFromPosition(new Vector3(0, 820, 1400), new Vector3(0, 80, 0));
        cam.Current = true;

        var player = new Player { ProcessMode = ProcessModeEnum.Disabled, Position = new Vector3(0, 0, 680) };
        player.AddToGroup(Player.Group);
        AddChild(player);

        // Real Black Bean boss body at back-center (must stay 100% untouched)
        Node3D bossBody = null;
        foreach (var entry in packs.List(NpcArchive))
        {
            if (!entry.ToLowerInvariant().Contains("23000089_b_blackbean") || !entry.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
            bossBody = builder.Build(ModelData.Load(NifFile.Load(spec, packs.Read(NpcArchive, entry))), "BlackBeanBody");
            break;
        }
        if (bossBody != null)
        {
            bossBody.Position = new Vector3(0, 0, -560);
            AddChild(bossBody);
        }
        else Fail("could not load Black Bean boss body model");

        var skills = new RegionSkills(packs, builder);
        AddChild(skills);

        // Resolve real DPS and support zone effects from SkillTable (works on both KMS and GMS2)
        string dpsFire = FirstMotionEffect(skillTable, 10300012, "npc/skill/blackbean/eff_blackbean_cubeskill_blue.xml");
        string dpsIce = FirstMotionEffect(skillTable, 10300142, "npc/skill/blackbean/eff_blackbean_cubeskill_green.xml");
        string supSanctuary = FirstMotionEffect(skillTable, 10400062, "npc/skill/blackbean/eff_blackbean_cubeskill_green.xml");
        string supHoly = FirstMotionEffect(skillTable, 10400052, supSanctuary);

        // Verify SkillTable classifies our chosen effects accurately
        if (!skillTable.IsSupportRegion(10400062, 1) || !skillTable.IsSupportRegion(10400052, 1))
            Fail("SkillTable failed to classify Sanctuary/Holy Symbol as support regions");
        if (skillTable.IsSupportRegion(10300012, 1) || skillTable.IsSupportRegion(10300142, 1))
            Fail("SkillTable misclassified Fire Tornado/Ice Strike as support regions");

        // 1) Boss telegraph (CasterBoss, Full): far left-back — MUST STAY 100% UNTOUCHED
        int hBoss = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_red.xml", At(-580, 290, 10, 1.35f), true, 1,
            SoundMusicEffectState.CasterBoss, danger: true, opacityGroup: EffectOpacityGroup.Full);

        // 2) Own player skill effect (CasterMyPc, Full): far front-left — MUST STAY 100% UNTOUCHED
        int hOwn = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_blue.xml", At(-580, -360, 10, 1.25f), true, 2,
            SoundMusicEffectState.CasterMyPc, danger: false, opacityGroup: EffectOpacityGroup.Full);

        // 3) Party Support Zone (Priest Sanctuary + Holy Symbol, PartySupport): far front-right — MUST STAY 100% BRIGHT WHEN PROTECTED
        int hSup1 = skills.Spawn(supSanctuary, At(540, -340, 10, 1.0f), true, 3,
            SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.PartySupport);
        int hSup2 = skills.Spawn(supHoly, At(540, -340, 14, 0.9f), true, 4,
            SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.PartySupport);

        // 4) Non-party other player DPS (OtherPlayer): far right-back — controlled by OtherEffectOpacity
        int hOther = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_green.xml", At(580, 290, 10, 1.35f), true, 5,
            SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.OtherPlayer);

        // 5) 10 party players casting real DPS skills clustered in the center boss arena (Party)
        // Use bright additive + alpha-blended skills (Fire Tornado + Ice Strike) compactly scaled so control boxes stay unoccluded
        string[] partyFx = { dpsFire, dpsIce };
        var partyHandles = new List<int>(10);
        for (int p = 0; p < 10; p++)
        {
            float px = -140f + (p % 5) * 70f;
            float py = -60f + (p / 5) * 90f;
            string fxXml = partyFx[p % partyFx.Length];
            int h = skills.Spawn(fxXml, At(px, py, 10, 0.48f), true, 100 + p,
                SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.Party);
            partyHandles.Add(h);
        }
        // Also ensure at least one always-visible alpha+additive party cube in the center for exact deterministic luma check
        int hPartyCube = skills.Spawn("npc/skill/blackbean/eff_blackbean_cubeskill_red.xml", At(0, -10, 10, 1.25f), true, 200,
            SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.Party);
        partyHandles.Add(hPartyCube);

        GD.Print($"effect opacity check: spawned boss={hBoss} own={hOwn} sup=({hSup1},{hSup2}) other={hOther} party10=[{string.Join(",", partyHandles)}]");
        if (hBoss == 0 || hOwn == 0 || hSup1 == 0 || hOther == 0 || hPartyCube == 0 || partyHandles.Contains(0))
            Fail("one or more test effects failed to spawn");

        // Verify 10 party players sharing SwooshEffect material allocate ONE single ShaderMaterial (0 per-player duplication)
        var swooshMats = new HashSet<ShaderMaterial>();
        for (int p = 0; p < 10; p++)
            swooshMats.Add((ShaderMaterial)SwooshEffect.MaterialFor(null, 0, 1f, danger: false, opacityGroup: EffectOpacityGroup.Party));
        var swooshOwn = (ShaderMaterial)SwooshEffect.MaterialFor(null, 0, 1f, danger: false, opacityGroup: EffectOpacityGroup.Full);
        var swooshSup = (ShaderMaterial)SwooshEffect.MaterialFor(null, 0, 1f, danger: false, opacityGroup: EffectOpacityGroup.PartySupport);
        int swooshGroup = -1;
        foreach (var m in swooshMats) swooshGroup = (int)m.GetShaderParameter("fx_opacity_group");
        GD.Print($"effect opacity check: 10-player swoosh shared materials={swooshMats.Count} (want 1); partyGroup={swooshGroup}");
        if (swooshMats.Count != 1) Fail($"10 party players produced {swooshMats.Count} swoosh materials (want 1)");
        if (swooshGroup != (int)EffectOpacityGroup.Party)
            Fail("party swoosh material missing fx_opacity_group=Party");
        if ((int)swooshOwn.GetShaderParameter("fx_opacity_group") != (int)EffectOpacityGroup.Full)
            Fail("own swoosh material missing fx_opacity_group=Full");
        if ((int)swooshSup.GetShaderParameter("fx_opacity_group") != (int)EffectOpacityGroup.PartySupport)
            Fail("support swoosh material missing fx_opacity_group=PartySupport");

        // Stop the effects' own ticking before the first frame and step them to a fixed moment, 0.4 s: with frames of real
        // time a slow machine took the shots later, when a party effect crosses the boss region (about 0.8 s, and again
        // after 1.7 s) or the party cluster is as bright at 25% as at 100%.
        SetEffectsProcess(skills, false);
        for (int i = 0; i < ShotSteps; i++) StepEffects(skills, 1 / 60.0);
        if (!await PictureSettled()) Fail("the frozen scene still changes from frame to frame");

        int baseMats = CountEffectMaterials(skills, out int baseFx, out int basePartyFx, out int baseSupFx);
        GD.Print($"effect opacity check: BEFORE (100% default, 10 party players) effectInstances={baseFx} (party={basePartyFx}, support={baseSupFx}), effectMaterials={baseMats}");
        if (basePartyFx < 10) Fail($"expected >= 10 party EffectInstances, got {basePartyFx}");
        if (baseSupFx < 1) Fail($"expected >= 1 support EffectInstance, got {baseSupFx}");

        // Project world positions to screen boxes for exact pixel verification
        // Note: RegionSkills converts Gamebryo (x, y, z) -> Godot (x, z, -y)
        var bossBodyPt = cam.UnprojectPosition(new Vector3(0, 170, -560));
        var bossFxPt = cam.UnprojectPosition(new Vector3(-580, 15, -290));
        var ownFxPt = cam.UnprojectPosition(new Vector3(-580, 15, 360));
        var supFxPt = cam.UnprojectPosition(new Vector3(580, 15, 340));
        var otherFxPt = cam.UnprojectPosition(new Vector3(580, 15, -290));
        var partyCenterPt = cam.UnprojectPosition(new Vector3(0, 15, 10));
        GD.Print($"effect opacity check: screen anchors bossBody=({bossBodyPt.X:F0},{bossBodyPt.Y:F0}) bossFx=({bossFxPt.X:F0},{bossFxPt.Y:F0}) own=({ownFxPt.X:F0},{ownFxPt.Y:F0}) support=({supFxPt.X:F0},{supFxPt.Y:F0}) other=({otherFxPt.X:F0},{otherFxPt.Y:F0}) party=({partyCenterPt.X:F0},{partyCenterPt.Y:F0})");

        // ---- Phase 1: Same-camera shots + pixel verification + 0 material delta ----
        var presets = new[]
        {
            ("100_default", 100, 100, true, "opacity_100_default.png"),
            ("25_party_keep_support", 25, 25, true, "opacity_25_party_keep_support.png"),
            ("0_party_keep_support", 0, 0, true, "opacity_0_party_keep_support.png"),
            ("25_party_match_support", 25, 25, false, "opacity_25_party_match_support.png"),
        };

        Image baseImg = null;
        double luma100 = 0, luma25 = 0, luma0 = 0;

        foreach (var (label, partyPct, otherPct, keepSup, file) in presets)
        {
            Settings.PartyEffectOpacity = partyPct;
            Settings.OtherEffectOpacity = otherPct;
            Settings.KeepPartySupportZones = keepSup;
            RendererSettings.ApplyEffectOpacity();
            await Frames(3);
            var img = Grab(file);

            int curMats = CountEffectMaterials(skills, out int curFx, out _, out _);
            if (curMats != baseMats) Fail($"{label}: material count changed {baseMats} -> {curMats} (must be 0 delta)");

            double partyLuma = RegionMeanLuma(img, (int)partyCenterPt.X - 180, (int)partyCenterPt.Y - 90, (int)partyCenterPt.X + 180, (int)partyCenterPt.Y + 90);
            if (baseImg == null)
            {
                baseImg = img;
                luma100 = partyLuma;
                GD.Print($"effect opacity check: {label,-24} mats={curMats} (delta 0) fx={curFx} partyLuma={partyLuma:F4}");
                continue;
            }
            if (label == "25_party_keep_support") luma25 = partyLuma;
            if (label == "0_party_keep_support") luma0 = partyLuma;

            double partyDiff = RegionDiffPercent(baseImg, img, (int)partyCenterPt.X - 150, (int)partyCenterPt.Y - 75, (int)partyCenterPt.X + 150, (int)partyCenterPt.Y + 75);
            double otherDiff = RegionDiffPercent(baseImg, img, (int)otherFxPt.X - 45, (int)otherFxPt.Y - 45, (int)otherFxPt.X + 45, (int)otherFxPt.Y + 45);
            double supDiff = RegionDiffPercent(baseImg, img, (int)supFxPt.X - 45, (int)supFxPt.Y - 45, (int)supFxPt.X + 95, (int)supFxPt.Y + 65);
            double bossBodyDiff = RegionDiffPercent(baseImg, img, (int)bossBodyPt.X - 40, (int)bossBodyPt.Y - 45, (int)bossBodyPt.X + 40, (int)bossBodyPt.Y + 25);
            double bossFxDiff = RegionDiffPercent(baseImg, img, (int)bossFxPt.X - 40, (int)bossFxPt.Y - 40, (int)bossFxPt.X + 40, (int)bossFxPt.Y + 40);
            double ownFxDiff = RegionDiffPercent(baseImg, img, (int)ownFxPt.X - 45, (int)ownFxPt.Y - 45, (int)ownFxPt.X + 45, (int)ownFxPt.Y + 45);
            double sceneryDiff = RegionDiffPercent(baseImg, img, 15, 650, 140, 710);

            GD.Print($"effect opacity check: {label,-24} mats={curMats} (delta {curMats - baseMats}) partyLuma={partyLuma:F4} | diff% party={partyDiff:F2} other={otherDiff:F2} support={supDiff:F2} bossBody={bossBodyDiff:F2} bossFx={bossFxDiff:F2} own={ownFxDiff:F2} scenery={sceneryDiff:F2}");

            if (partyDiff < 2.0) Fail($"{label}: party DPS cluster barely changed ({partyDiff:F2}%)");
            if (otherDiff < 2.0) Fail($"{label}: other-player DPS barely changed ({otherDiff:F2}%)");
            if (bossBodyDiff > 0.0) Fail($"{label}: boss body changed ({bossBodyDiff:F2}%)");
            if (bossFxDiff > 0.0) Fail($"{label}: boss telegraph changed ({bossFxDiff:F2}%)");
            if (ownFxDiff > 0.0) Fail($"{label}: own player skill changed ({ownFxDiff:F2}%)");
            if (sceneryDiff > 0.0) Fail($"{label}: scenery floor changed ({sceneryDiff:F2}%)");
            if (keepSup && supDiff > 0.0) Fail($"{label}: party support zone changed when protection ON ({supDiff:F2}%)");
            if (!keepSup && supDiff < 1.0) Fail($"{label}: party support zone did not dim when protection OFF ({supDiff:F2}%)");
        }

        if (!(luma100 > luma25 && luma25 > luma0))
            Fail($"expected monotonic party luma drop 100%({luma100:F4}) > 25%({luma25:F4}) > 0%({luma0:F4})");

        // ---- Phase 2: 0% spawn skip proof (10 more party DPS casts spawn 0 nodes / 0 materials; support still spawns) ----
        Settings.PartyEffectOpacity = 0;
        Settings.OtherEffectOpacity = 0;
        Settings.KeepPartySupportZones = true;
        RendererSettings.ApplyEffectOpacity();

        int matsBeforeSkip = CountEffectMaterials(skills, out int fxBeforeSkip, out _, out _);
        for (int p = 0; p < 10; p++)
        {
            int h = skills.Spawn(partyFx[p % partyFx.Length], At(-200 + p * 40, 60, 10, 1.0f), true, 300 + p,
                SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.Party);
            if (h == 0) Fail($"0% party skip returned handle 0 on cast {p} (would cause RegionSkillObject retry loop)");
        }
        int matsAfterSkip = CountEffectMaterials(skills, out int fxAfterSkip, out _, out _);
        GD.Print($"effect opacity check: 0% skip 10 new party DPS casts -> fx delta={fxAfterSkip - fxBeforeSkip}, mat delta={matsAfterSkip - matsBeforeSkip}");
        if (fxAfterSkip != fxBeforeSkip || matsAfterSkip != matsBeforeSkip)
            Fail($"0% party casts allocated nodes/materials: fx +{fxAfterSkip - fxBeforeSkip}, mats +{matsAfterSkip - matsBeforeSkip}");

        int hSupAtZero = skills.Spawn(supSanctuary, At(260, -290, 10, 1.0f), true, 400,
            SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.PartySupport);
        int matsAfterSupAtZero = CountEffectMaterials(skills, out int fxAfterSupAtZero, out _, out _);
        GD.Print($"effect opacity check: 0% new support zone spawn -> handle={hSupAtZero}, fx delta={fxAfterSupAtZero - fxAfterSkip}, mat delta={matsAfterSupAtZero - matsAfterSkip}");
        if (hSupAtZero == 0 || fxAfterSupAtZero <= fxAfterSkip)
            Fail("party support zone failed to spawn while party opacity is 0% and KeepPartySupportZones=true");
        skills.FadeOut(hSupAtZero, 0);
        await Frames(2);

        // Verify skipped 0% looping kept effect still records looping.Add(handle) so Release stops it cleanly
        var fxTable = new EffectTable(packs);
        string loopXml = null;
        foreach (string cand in new[] { supSanctuary, supHoly, dpsFire, dpsIce, "npc/skill/blackbean/eff_blackbean_cubeskill_red.xml" })
        {
            var pts0 = fxTable.Get(cand);
            if (pts0 == null) continue;
            foreach (var pt in pts0) if (pt.Loop) { loopXml = cand; break; }
            if (loopXml != null) break;
        }
        int hSkipLoop = loopXml != null ? skills.Spawn(loopXml, At(0, 120, 10, 1.0f), true, 401,
            SoundMusicEffectState.CasterOtherPc, danger: false, opacityGroup: EffectOpacityGroup.Party) : 0;
        bool skipLoopTracked = hSkipLoop != 0 && skills.IsLooping(hSkipLoop);
        if (hSkipLoop != 0) skills.Release(hSkipLoop);
        bool skipLoopCleared = hSkipLoop != 0 && !skills.IsKept(hSkipLoop) && !skills.IsLooping(hSkipLoop);
        GD.Print($"effect opacity check: 0% skipped looping xml='{loopXml}' handle={hSkipLoop} isLooping={skipLoopTracked} releasedClean={skipLoopCleared}");
        if (loopXml == null || hSkipLoop == 0 || !skipLoopTracked || !skipLoopCleared)
            Fail($"0% skipped looping effect tracking invalid (xml={loopXml}, h={hSkipLoop}, loop={skipLoopTracked}, cleared={skipLoopCleared})");

        // Verify path-tracer glow light sampling scales linearly with opacity and returns false at 0%
        EffectInstance.GlowPacks = packs;
        Settings.PartyEffectOpacity = 100; Settings.OtherEffectOpacity = 100; Settings.KeepPartySupportZones = true;
        EffectGlow.IGlowing glowing = null;
        EffectGlow.Source s100 = default;
        void FindGlowingPartyFx(Node n)
        {
            if (glowing != null) return;
            if (n is EffectInstance ei && ei.OpacityGroup == EffectOpacityGroup.Party && ei is EffectGlow.IGlowing g
                && g.Sample(out var sample) && sample.R + sample.G + sample.B > 0f)
            {
                glowing = g;
                s100 = sample;
                return;
            }
            for (int i = 0; i < n.GetChildCount(); i++) FindGlowingPartyFx(n.GetChild(i));
        }
        for (int tries = 0; tries < 20 && glowing == null; tries++)
        {
            FindGlowingPartyFx(skills);
            if (glowing == null) await Frames(2);
        }
        if (glowing != null)
        {
            Settings.PartyEffectOpacity = 25;
            bool g25 = glowing.Sample(out var s25);
            Settings.PartyEffectOpacity = 0;
            bool g0 = glowing.Sample(out _);
            double r100 = s100.R + s100.G + s100.B, r25 = s25.R + s25.G + s25.B;
            GD.Print($"effect opacity check: PT glow Sample 100%=True({r100:F3}) 25%={g25}({r25:F3}) 0%={g0}");
            if (!g25 || g0 || !(r100 > 0 && Math.Abs(r25 / r100 - 0.25) < 0.02))
                Fail($"PT glow opacity scaling invalid: 100%=True({r100:F3}) 25%={g25}({r25:F3}) 0%={g0}");
        }
        else Fail("could not find glowing party EffectInstance for PT glow check");
        EffectInstance.GlowPacks = null;

        // Verify mid-fight party join/leave updates active effect's fx_opacity_group in place with 0 material delta
        int CountGroup(EffectOpacityGroup grp)
        {
            int c = 0;
            void Walk(Node n)
            {
                if (n is EffectInstance ei && ei.OpacityGroup == grp) c++;
                for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
            }
            Walk(skills);
            return c;
        }
        int matsBeforeSwap = CountEffectMaterials(skills, out _, out _, out _);
        int otherBefore = CountGroup(EffectOpacityGroup.OtherPlayer);
        skills.SetOpacityGroup(hPartyCube, EffectOpacityGroup.OtherPlayer);
        int matsAfterSwap = CountEffectMaterials(skills, out _, out _, out _);
        int otherAfter = CountGroup(EffectOpacityGroup.OtherPlayer);
        skills.SetOpacityGroup(hPartyCube, EffectOpacityGroup.Party);
        int otherRestored = CountGroup(EffectOpacityGroup.OtherPlayer);
        GD.Print($"effect opacity check: mid-fight party swap mats={matsBeforeSwap}->{matsAfterSwap} (delta {matsAfterSwap - matsBeforeSwap}) otherFx={otherBefore}->{otherAfter}->{otherRestored}");
        if (otherAfter <= otherBefore || otherRestored != otherBefore || matsAfterSwap != matsBeforeSwap)
            Fail($"mid-fight SetOpacityGroup failed (otherFx {otherBefore}->{otherAfter}->{otherRestored}, mats {matsBeforeSwap}->{matsAfterSwap})");

        // ---- Phase 3: Save + Reload persistence via ExperimentalOptions -> user://settings.cfg [combat] ----
        var exp = new ExperimentalOptions();
        exp.SaveChoices(new[]
        {
            new KeyValuePair<string, int>("party_effect_opacity", 3), // 25%
            new KeyValuePair<string, int>("other_effect_opacity", 5), // 0%
            new KeyValuePair<string, int>("party_support_zones", 1),  // match
        });
        var cfg = new ConfigFile();
        var err = cfg.Load(Settings.UserConfig);
        string savedParty = err == Error.Ok ? (string)cfg.GetValue("combat", "party_effect_opacity", "") : "";
        string savedOther = err == Error.Ok ? (string)cfg.GetValue("combat", "other_effect_opacity", "") : "";
        string savedSup = err == Error.Ok ? (string)cfg.GetValue("combat", "party_support_zones", "") : "";
        int pParsed = EffectOpacityOptions.ParseOpacity(savedParty, out bool pOk);
        int oParsed = EffectOpacityOptions.ParseOpacity(savedOther, out bool oOk);
        bool sParsed = EffectOpacityOptions.ParseKeepSupportZones(savedSup, out bool sOk);
        GD.Print($"effect opacity check: save+reload cfg err={err} party='{savedParty}'->{pParsed}({pOk}) other='{savedOther}'->{oParsed}({oOk}) support='{savedSup}'->{sParsed}({sOk})");
        if (err != Error.Ok || !pOk || pParsed != 25 || !oOk || oParsed != 0 || !sOk || sParsed)
            Fail($"save+reload mismatch: err={err} party={savedParty} other={savedOther} sup={savedSup}");
        // Restore defaults cleanly
        exp.SaveChoices(new[]
        {
            new KeyValuePair<string, int>("party_effect_opacity", 0),
            new KeyValuePair<string, int>("other_effect_opacity", 0),
            new KeyValuePair<string, int>("party_support_zones", 0),
        });

        // ---- Phase 4: Busy boss fight frame cost (10 party players casting, component ms + B/frame + ObjectCount) ----
        // Advance looping particle pools past their one-time clone/buffer ramp before steady-state measurement. A particle
        // buffer doubles once, when its live count passes its size, and how high the count goes depends on the step length:
        // on real frame times a loaded machine moved that one growth into a measured window. So the effects stay on the
        // check's own clock here too, one step of 1/60 s per drawn frame, and the ramp ends in this loop.
        const double Step = 1 / 60.0;
        for (int w = 0; w < 600; w++) StepEffects(skills, Step);
        async Task SteppedFrames(int n) { for (int i = 0; i < n; i++) { StepEffects(skills, Step); await Frames(1); } }
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);

        const int WarmFrames = 120, MeasureFrames = 240;
        var frameMs = new List<double>(MeasureFrames);
        var cpuMs = new List<double>(MeasureFrames);
        var gpuMs = new List<double>(MeasureFrames);
        var sw = new Stopwatch();

        foreach (var (label, partyPct, otherPct, keepSup, respawnAtZero) in new[]
        {
            ("default_100%", 100, 100, true, false),
            ("dim_25%_keep_support", 25, 25, true, false),
            ("hide_0%_keep_support", 0, 0, true, true),
        })
        {
            Settings.PartyEffectOpacity = partyPct;
            Settings.OtherEffectOpacity = otherPct;
            Settings.KeepPartySupportZones = keepSup;
            RendererSettings.ApplyEffectOpacity();
            if (respawnAtZero)
            {
                // Fade out the 10 pre-existing party effects so 0% measures steady-state with party DPS skipped
                foreach (int h in partyHandles) skills.FadeOut(h, 0);
                partyHandles.Clear();
                await SteppedFrames(4);
            }
            await SteppedFrames(WarmFrames);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long bytes0 = GC.GetAllocatedBytesForCurrentThread();
            long obj0 = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            EffectInstance.Count = true;
            EffectInstance.CountBytes = 0; EffectInstance.CountTicks = 0; EffectInstance.CountInstances = 0;
            frameMs.Clear(); cpuMs.Clear(); gpuMs.Clear();
            sw.Restart();
            for (int f = 0; f < MeasureFrames; f++)
            {
                StepEffects(skills, Step);
                await Frames(1);
                frameMs.Add(sw.Elapsed.TotalMilliseconds);
                cpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp));
                gpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp));
                sw.Restart();
            }
            EffectInstance.Count = false;
            long totalBytes = GC.GetAllocatedBytesForCurrentThread() - bytes0;
            long obj1 = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            int perfMats = CountEffectMaterials(skills, out int perfFx, out _, out _);
            double fxMsPerFrame = EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency / MeasureFrames;
            GD.Print($"effect opacity perf [{label}]: {MeasureFrames}f | frame med {P(frameMs, 0.5):0.000} p95 {P(frameMs, 0.95):0.000} ms | " +
                     $"render cpu {P(cpuMs, 0.5):0.000} gpu {P(gpuMs, 0.5):0.000} ms | " +
                     $"fx {fxMsPerFrame:0.0000} ms/f ({EffectInstance.CountBytes / MeasureFrames} B/f, {EffectInstance.CountInstances / (double)MeasureFrames:0.0} inst/f) | " +
                     $"main {totalBytes / MeasureFrames} B/f | ObjectCount {obj1} ({obj1 - obj0:+0;-0}) | fxNodes={perfFx} fxMats={perfMats}");
            if (EffectInstance.CountBytes / MeasureFrames > 0)
                Fail($"{label}: EffectInstance allocated {EffectInstance.CountBytes / MeasureFrames} B/frame");
        }

        Settings.PartyEffectOpacity = 100;
        Settings.OtherEffectOpacity = 100;
        Settings.KeepPartySupportZones = true;
        RendererSettings.ApplyEffectOpacity();

        GD.Print($"effect opacity check: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    static double P(List<double> l, double q)
    {
        var a = l.ToArray();
        Array.Sort(a);
        return a[Math.Min(a.Length - 1, (int)(q * a.Length))];
    }
}
