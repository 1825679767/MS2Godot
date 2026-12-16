using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Display proof, zero-overhead check, colour-blind check, and 20-AoE GPU/CPU benchmark
/// (res://tests/aoe_telegraph_check.tscn, KMS and GMS2 data) for the Experimental Combat option
/// <see cref="Settings.AoeTelegraphProjection"/>:
/// <list type="number">
/// <item>Option OFF zero-overhead proof: spawning boss/hostile/friendly/player region skills creates 0 projector nodes,
/// 0 extra materials, and 0 projector per-frame work; live toggle ON/OFF applies at once and restores original NIFs.</item>
/// <item>Stepped terrain &amp; water-edge proof (150-unit MS2 cubic blocks + staircase + depth-writing water): same-camera
/// comparison of original clipped NIF (Option OFF) vs terrain-conforming projected telegraph (Option ON), plus detonation
/// fill ring progression (0% -&gt; 50% -&gt; 90% -&gt; gone on PlayHit/cancel) and all 5 colour-blind presets.</item>
/// <item>20 overlapping boss AoEs benchmark: component CPU ms, render CPU/GPU ms, wall ms, draw calls, extra materials,
/// and managed B/frame for Option OFF vs Option ON (depth-tested MultiMesh) vs 20 Godot Decal nodes.</item>
/// </list>
/// Pass <c>-- --out DIR</c> to save PNG screenshots. Quits 0 on pass, 1 on failure.
/// </summary>
public partial class AoeTelegraphCheck : Node3D
{
    int failures;
    string outDir;
    uint simTick = 100_000;

    void Fail(string what) { failures++; GD.PrintErr("aoe telegraph check: FAIL " + what); }
    void Check(bool ok, string what) { if (!ok) Fail(what); }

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

    static int CountEffectMaterials(Node root)
    {
        int mats = 0;
        void Walk(Node n)
        {
            if (n is EffectInstance fx) mats += fx.MaterialCount;
            for (int i = 0; i < n.GetChildCount(); i++) Walk(n.GetChild(i));
        }
        Walk(root);
        return mats;
    }

    static StaticBody3D AddCube(Node parent, Vector3 center, Vector3 size, Color color, bool water = false)
    {
        var body = new StaticBody3D { Position = center, CollisionLayer = 1u, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        var mat = new StandardMaterial3D
        {
            AlbedoColor = color,
            Roughness = water ? 0.25f : 0.85f,
            ShadingMode = water ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
        };
        var mesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size, Material = mat },
            Layers = LampShadows.StaticLayers,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        body.AddChild(mesh);
        parent.AddChild(body);
        return body;
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { Fail($"{e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        GD.Print(failures == 0 ? "aoe telegraph check: ok" : $"aoe telegraph check: {failures} FAILED");
        int code = failures == 0 ? 0 : 1;
        GetTree().Quit(code);
    }

    async System.Threading.Tasks.Task Run()
    {
        string outDirLocal = null;
        bool fast = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) outDirLocal = args[++i];
            else if (args[i] == "--fast") fast = true;
        }
        outDir = outDirLocal;

        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        GetTree().Root.Size = new Vector2I(1280, 720);
        Engine.MaxFps = 0;

        // Standard neutral lighting uniforms (matching ReadabilityCheck)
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

        Settings.AoeTelegraphProjection = false;
        Settings.ColourBlind = ReadabilityOptions.ColourBlindMode.Off;
        RendererSettings.ApplyColourBlind();

        var env = new WorldEnvironment
        {
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.14f, 0.18f, 0.22f) },
        };
        AddChild(env);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, 25, 0), LightEnergy = 1.15f });

        // Build stepped MS2 cubic terrain matching map 2000004 water-edge blocks + staircase (1 cube = 150 units)
        var terrain = new Node3D { Name = "SteppedTerrain" };
        AddChild(terrain);
        var waterCol = new Color(0.16f, 0.56f, 0.64f);
        var grassCol = new Color(0.30f, 0.54f, 0.22f);
        var stoneCol = new Color(0.42f, 0.44f, 0.46f);
        // Water basin floor (top y = 0)
        AddCube(terrain, new Vector3(0, -75, 0), new Vector3(3600, 150, 3600), waterCol, water: true);
        // Elevated grass bank on left/back (top y = +150, 1 full cube above water edge, as on map 2000004)
        AddCube(terrain, new Vector3(-375, 75, -150), new Vector3(600, 150, 900), grassCol);
        AddCube(terrain, new Vector3(-150, 75, -450), new Vector3(450, 150, 450), grassCol);
        // Second-tier grass ledge (top y = +300)
        AddCube(terrain, new Vector3(-525, 150, -450), new Vector3(300, 300, 300), grassCol * 0.9f);
        // Stepped stone staircase on the right (y = +50, +100, +150, +200)
        AddCube(terrain, new Vector3(300, 25, -50), new Vector3(150, 50, 600), stoneCol);
        AddCube(terrain, new Vector3(450, 50, -50), new Vector3(150, 100, 600), stoneCol * 0.95f);
        AddCube(terrain, new Vector3(600, 75, -50), new Vector3(150, 150, 600), stoneCol * 0.90f);
        AddCube(terrain, new Vector3(750, 100, -50), new Vector3(150, 200, 600), stoneCol * 0.85f);

        var cam = new Camera3D { Far = 100000, Fov = 46 };
        AddChild(cam);
        cam.LookAtFromPosition(new Vector3(80, 920, 1280), new Vector3(40, 80, -40));
        cam.Current = true;

        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var st = SkillTable.For(packs);
        var skills = new RegionSkills(packs, builder);
        AddChild(skills);
        skills.ViewerOf = () => System.Numerics.Vector3.Zero;
        skills.ServerTickOf = () => simTick;
        // Owner ids: 100 = Boss (kind 6), 101 = Hostile NPC (kind 5, hostile), 102 = Friendly NPC (kind 5, friendly), 103 = Own PC (kind 1)
        skills.ObjectKindOf = id => id switch
        {
            100 => SoundMusicEffectState.CasterBoss,
            101 => SoundMusicEffectState.CasterNpc,
            102 => SoundMusicEffectState.CasterNpc,
            103 => SoundMusicEffectState.CasterMyPc,
            _ => 0,
        };
        skills.IsHostileOwnerOf = id => id is 100 or 101;

        await Frames(4);

        // Pick real onGround boss skills present in both KMS and GMS2 (plus Blue Rook 50003510 on KMS)
        int circleSkill = 50001378;   // Miniblackbean onGround cylinder r=450
        int cubeSkill = st.RegionMotion(50003510, 1) != null ? 50003510 : 99999703;   // Blue Rook 150x150 or Black Bean 90x90 onGround box
        int timedCircleSkill = 99999888;   // Papulatus PalmLaser onGround cylinder r=200
        Check(st.RegionMotion(circleSkill, 1) != null, $"missing {circleSkill}");
        Check(st.RegionMotion(cubeSkill, 1) != null, $"missing {cubeSkill}");
        Check(st.RegionMotion(timedCircleSkill, 1) != null, $"missing {timedCircleSkill}");

        // Non-square rotated Box (50001222: w=2200, depth=3700, zRot=-45) and Frustum basis orthogonality & axis length check
        var rectMotion = st.RegionMotion(50001222, 1);
        RegionTelegraphFootprint rectFp = default;
        Check(rectMotion != null && RegionTelegraphFootprint.TryFromRange(rectMotion.AttackRange, out rectFp), "50001222 footprint missing");
        var frustumRange = new SkillRegionRange(3, 400f, 150f, 120f, 260f, 0f, 100f, 0f, 0f, 0f, 0f, 0f);
        Check(RegionTelegraphFootprint.TryFromRange(frustumRange, out var frustumFp), "Frustum footprint missing");
        foreach (var (name, fp) in new[] { ("Box50001222", rectFp), ("Frustum", frustumFp) })
        {
            foreach (float yaw in new[] { 45f, 90f })
            {
                var b = AoeTelegraphProjector.BuildBoxBasis(yaw, fp.Width, 320f, fp.Depth);
                float cosXZ = MathF.Abs(b.X.Normalized().Dot(b.Z.Normalized()));
                float lenX = b.X.Length();
                float lenZ = b.Z.Length();
                Check(cosXZ < 1e-4f, $"{name} yaw={yaw} sheared: |cos(X,Z)|={cosXZ:F5}");
                Check(MathF.Abs(lenX - fp.Width) < 1e-1f, $"{name} yaw={yaw} X len={lenX:F2} != Width {fp.Width:F2}");
                Check(MathF.Abs(lenZ - fp.Depth) < 1e-1f, $"{name} yaw={yaw} Z len={lenZ:F2} != Depth {fp.Depth:F2}");
            }
        }

        // =========================================================================
        // PART 1: Option OFF zero-overhead proof + live toggle ON/OFF proof
        // =========================================================================
        // Spawn: Boss circle across water-edge/grass step, Boss timed circle on staircase, Hostile NPC box,
        // Friendly NPC box (must stay untouched), Player box (must stay untouched)
        // Note: MS2 coords (x, y, z) -> Godot (x, z, -y)
        skills.Apply(new RegionSkillMessage.Add(1, 100, (int)simTick, new[] { new System.Numerics.Vector3(-120, 80, 10) }, circleSkill, 1, 0, 0));
        skills.Apply(new RegionSkillMessage.Add(2, 100, (int)(simTick + 2000), new[] { new System.Numerics.Vector3(460, 50, 120) }, timedCircleSkill, 1, 0, 0));
        skills.Apply(new RegionSkillMessage.Add(3, 101, (int)(simTick + 2000), new[] { new System.Numerics.Vector3(160, -280, 10) }, cubeSkill, 1, 0, 0));
        skills.Apply(new RegionSkillMessage.Add(4, 102, (int)simTick, new[] { new System.Numerics.Vector3(-420, -420, 10) }, cubeSkill, 1, 0, 0));
        skills.Apply(new RegionSkillMessage.Add(5, 103, (int)simTick, new[] { new System.Numerics.Vector3(520, -420, 10) }, cubeSkill, 1, 0, 0));

        await Frames(4);

        Check(skills.Projector == null, "Option OFF must not create AoeTelegraphProjector");
        int offChildren = skills.GetChildCount();
        int offFxMats = CountEffectMaterials(skills);
        Check(offChildren > 0, "Option OFF must still spawn original EffectInstances");
        // Verify all original onGround EffectInstances are visible when Option OFF
        int visibleFxOff = 0;
        for (int i = 0; i < skills.GetChildCount(); i++)
            if (skills.GetChild(i) is EffectInstance fx && fx.Visible) visibleFxOff++;
        Check(visibleFxOff == offChildren, $"Option OFF: expected all {offChildren} effects visible, got {visibleFxOff}");

        // Capture Option OFF shot on stepped terrain (original clipped NIF)
        var shotOff = Grab("01_stepped_off.png");

        // Toggle Option ON live (applies at once!)
        Settings.AoeTelegraphProjection = true;
        Settings.NotifyCombatOptionsChanged();
        await Frames(3);

        Check(skills.Projector != null, "Live toggle ON must create AoeTelegraphProjector");
        if (skills.Projector != null)
        {
            Check(skills.Projector.ActiveRegionCount == 3, $"Expected 3 enemy regions projected (boss+boss+hostile), got {skills.Projector.ActiveRegionCount}");
            Check(skills.Projector.ActiveInstanceCount == 3, $"Expected 3 projected instances, got {skills.Projector.ActiveInstanceCount}");
            Check(skills.Projector.MaterialCount == 1, $"Expected 1 shared projection material, got {skills.Projector.MaterialCount}");
            Check(MathF.Abs(skills.Projector.FillProgressOf(1) - (-1f)) < 1e-3f, "Region 1 (no start delay) must not have a fill ring");
            Check(skills.Projector.FillProgressOf(2) >= 0f && skills.Projector.FillProgressOf(2) < 0.1f, $"Region 2 fill at t=0 expected ~0, got {skills.Projector.FillProgressOf(2)}");
        }
        // Verify friendly NPC (4) and own player (5) EffectInstances remained visible and untouched!
        Check(skills.Objects.Objects.TryGetValue(4, out var friendlyObj) && friendlyObj.Effects.Count > 0, "Friendly region missing");
        Check(skills.Objects.Objects.TryGetValue(5, out var playerObj) && playerObj.Effects.Count > 0, "Player region missing");

        var shotOn0 = Grab("02_stepped_on_fill0.png");
        double offVsOnDiff = RegionDiffPercent(shotOff, shotOn0, 200, 120, 1080, 560);
        GD.Print($"aoe telegraph check: stepped OFF vs ON diff = {offVsOnDiff:F2}%");
        Check(offVsOnDiff > 1.0, $"Expected visible stepped-terrain projection difference OFF vs ON, got {offVsOnDiff:F2}%");

        // =========================================================================
        // PART 2: Detonation fill ring progression (50% -> 90% -> gone on PlayHit)
        // =========================================================================
        simTick = 101_000;   // 50% of 2000ms window
        await Frames(3);
        if (skills.Projector != null)
            Check(MathF.Abs(skills.Projector.FillProgressOf(2) - 0.5f) < 0.02f, $"Expected 50% fill, got {skills.Projector.FillProgressOf(2)}");
        var shotFill50 = Grab("03_stepped_on_fill50.png");

        simTick = 101_800;   // 90% of 2000ms window
        await Frames(3);
        if (skills.Projector != null)
            Check(MathF.Abs(skills.Projector.FillProgressOf(2) - 0.9f) < 0.02f, $"Expected 90% fill, got {skills.Projector.FillProgressOf(2)}");
        var shotFill90 = Grab("04_stepped_on_fill90.png");

        double fill50Vs90 = RegionDiffPercent(shotFill50, shotFill90, 560, 160, 1120, 560);
        GD.Print($"aoe telegraph check: fill 50% vs 90% diff = {fill50Vs90:F2}%");
        Check(fill50Vs90 > 0.25, $"Expected visible fill ring progression 50% -> 90%, got {fill50Vs90:F2}%");

        // Detonate region 2 via PlayHit -> fill ring must disappear immediately
        skills.PlayHit(2);
        await Frames(2);
        if (skills.Projector != null)
            Check(skills.Projector.FillProgressOf(2) < 0f, $"Fill ring did not clear on detonation (got {skills.Projector.FillProgressOf(2)})");
        // Unrelated [combat] option save while ON must NOT re-project already-projected regions or resurrect cleared fill ring
        Settings.NotifyCombatOptionsChanged();
        await Frames(2);
        if (skills.Projector != null)
            Check(skills.Projector.FillProgressOf(2) < 0f, $"Unrelated CombatOptionsChanged re-projected region 2 (fill={skills.Projector.FillProgressOf(2)})");
        var shotDet = Grab("05_stepped_on_detonated.png");

        // =========================================================================
        // PART 3: Colour-blind presets on projected telegraphs
        // =========================================================================
        // Keep fill at 50% on region 3 so both fill ring & base zone are tested under every CB preset
        simTick = 101_000;
        await Frames(2);
        var shotCbBase = Grab("06_cb_off.png");
        foreach (var mode in new[]
        {
            ReadabilityOptions.ColourBlindMode.Protanopia,
            ReadabilityOptions.ColourBlindMode.Deuteranopia,
            ReadabilityOptions.ColourBlindMode.Tritanopia,
            ReadabilityOptions.ColourBlindMode.HighContrast,
        })
        {
            Settings.ColourBlind = mode;
            RendererSettings.ApplyColourBlind();
            await Frames(3);
            var cbShot = Grab($"06_cb_{ReadabilityOptions.ColourBlindName(mode)}.png");
            double teleDiff = RegionDiffPercent(shotCbBase, cbShot, 260, 140, 980, 560);
            double skyDiff = RegionDiffPercent(shotCbBase, cbShot, 0, 0, 260, 60);
            GD.Print($"aoe telegraph check: colour-blind {mode,-12} telegraphDiff={teleDiff:F2}% skyDiff={skyDiff:F2}%");
            Check(teleDiff > 0.5, $"Colour-blind {mode} did not remap projected telegraph ({teleDiff:F2}%)");
            Check(skyDiff < 0.05, $"Colour-blind {mode} affected background sky ({skyDiff:F2}%)");
        }
        Settings.ColourBlind = ReadabilityOptions.ColourBlindMode.Off;
        RendererSettings.ApplyColourBlind();

        // Live end-to-end rotated non-square box (50001222: 2200x3700, zRot=-45) and rangeOffset (60085031: off=(0,300)) checks
        skills.Apply(new RegionSkillMessage.Add(6, 100, (int)simTick, new[] { new System.Numerics.Vector3(0, 0, 10) }, 50001222, 1, RotY: 90f, RotX: 0f));
        skills.Apply(new RegionSkillMessage.Add(7, 100, (int)simTick, new[] { new System.Numerics.Vector3(0, 0, 10) }, 60085031, 1, RotY: 0f, RotX: 0f));
        await Frames(2);
        Check(skills.Projector != null, "Projector missing during live box/offset checks");
        if (skills.Projector != null)
        {
            Check(skills.Projector.TryGetRegionBox(6, out var b6), "Rotated non-square box 50001222 was not projected");
            Check(MathF.Abs(b6.Basis.X.Normalized().Dot(b6.Basis.Z.Normalized())) < 1e-4f, "Live 50001222 box basis is sheared");
            Check(MathF.Abs(b6.Basis.X.Length() - 2200f) < 1e-1f, $"Live 50001222 Width={b6.Basis.X.Length():F2} != 2200");
            Check(MathF.Abs(b6.Basis.Z.Length() - 3700f) < 1e-1f, $"Live 50001222 Depth={b6.Basis.Z.Length():F2} != 3700");
            Check(skills.Projector.TryGetRegionBox(7, out var b7), "Offset cylinder 60085031 was not projected");
            Check(MathF.Abs(b7.Origin.Z - (-300f)) < 1e-1f, $"Live 60085031 Z={b7.Origin.Z:F2} != -300 (MS2 rangeOffset.Y=+300)");
        }

        // Non-region kept onGround effect whose randomIndex collides with projected region 1 must NOT be suppressed
        int countBeforeCollide = skills.GetChildCount();
        int collideHandle = skills.Spawn(st.RegionMotion(cubeSkill, 1).MotionEffect,
            RegionSkillObject.PointTransform(new Vec3(-600, -420, 10), 0, 0), false, randomIndex: 1);
        Check(collideHandle != 0, "Non-region Spawn failed");
        int collideVisible = 0, collideTotal = 0;
        for (int i = countBeforeCollide; i < skills.GetChildCount(); i++)
            if (skills.GetChild(i) is EffectInstance cfx && cfx.IsOnGround)
            {
                collideTotal++;
                if (cfx.Visible) collideVisible++;
            }
        Check(collideTotal > 0 && collideVisible == collideTotal,
            $"Non-region Spawn with randomIndex=1 was wrongly suppressed ({collideVisible}/{collideTotal} visible)");
        skills.FadeOut(collideHandle, 0f);
        await Frames(2);

        // Live toggle OFF -> zero leftover projector nodes/materials, original NIFs restored!
        Settings.AoeTelegraphProjection = false;
        Settings.NotifyCombatOptionsChanged();
        await Frames(3);
        Check(skills.Projector == null, "Live toggle OFF did not free AoeTelegraphProjector");
        int visibleAfterToggleOff = 0;
        for (int i = 0; i < skills.GetChildCount(); i++)
            if (skills.GetChild(i) is EffectInstance fx && fx.Visible) visibleAfterToggleOff++;
        Check(visibleAfterToggleOff == skills.GetChildCount(), $"Toggle OFF did not restore all EffectInstance visibility ({visibleAfterToggleOff}/{skills.GetChildCount()})");

        // Clean up part 1-3 regions
        for (int rid = 1; rid <= 7; rid++) skills.Apply(new RegionSkillMessage.Remove(rid));
        await Frames(40);

        if (fast) return;

        // =========================================================================
        // PART 4: 1 Typical AoE and 20 Overlapping Boss AoEs Benchmark (OFF vs Projected MultiMesh vs Godot Decals)
        // =========================================================================
        var vpRid = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vpRid, true);

        async System.Threading.Tasks.Task<(double CompMs, double RenderCpuMs, double RenderGpuMs, double WallMs, double DrawCalls, double BytesPerFrame, int ExtraNodes, int ExtraMats)> Measure(string label, int count, bool projOn, bool decalsOn)
        {
            Settings.AoeTelegraphProjection = projOn;
            Settings.NotifyCombatOptionsChanged();
            await Frames(2);

            simTick = 200_000;
            var rng = new Random(42);
            var decalNodes = new List<Decal>();
            ImageTexture decalTex = null;

            if (decalsOn)
            {
                var img = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8);
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        float dx = (x + 0.5f) / 32f - 1f, dy = (y + 0.5f) / 32f - 1f;
                        float r = MathF.Sqrt(dx * dx + dy * dy);
                        if (r <= 1f)
                            img.SetPixel(x, y, r >= 0.85f ? new Color(1f, 0.35f, 0.2f, 0.9f) : new Color(0.95f, 0.24f, 0.16f, 0.25f));
                    }
                decalTex = ImageTexture.CreateFromImage(img);
            }

            for (int i = 0; i < count; i++)
            {
                float ox = count == 1 ? 0f : (float)(rng.NextDouble() * 480.0 - 240.0);
                float oy = count == 1 ? 0f : (float)(rng.NextDouble() * 480.0 - 240.0);
                int sid = (i & 1) == 0 ? circleSkill : cubeSkill;
                skills.Apply(new RegionSkillMessage.Add(1000 + i, 100, (int)(simTick + 4000),
                    new[] { new System.Numerics.Vector3(ox, oy, 10) }, sid, 1, RotY: (i * 18) % 360, RotX: 0));
                if (decalsOn)
                {
                    var dec = new Decal
                    {
                        Position = new Vector3(ox, 40f, -oy),
                        Size = (i & 1) == 0 ? new Vector3(900, 340, 900) : new Vector3(150, 340, 150),
                        TextureEmission = decalTex,
                        EmissionEnergy = 1.0f,
                        CullMask = LampShadows.StaticLayer,
                    };
                    AddChild(dec);
                    decalNodes.Add(dec);
                }
            }

            // Warm-up 30 frames
            for (int f = 0; f < 30; f++) { simTick += 16; await Frames(1); }

            int extraNodes = (skills.Projector != null ? 2 : 0) + decalNodes.Count;   // projector + MultiMeshInstance3D, or N Decals
            int extraMats = (skills.Projector?.MaterialCount ?? 0) + (decalsOn ? 1 : 0);

            const int N = 120;
            double compSum = 0, cpuSum = 0, gpuSum = 0, drawsSum = 0;
            var wallSw = Stopwatch.StartNew();
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var sw = new Stopwatch();
            for (int f = 0; f < N; f++)
            {
                simTick += 16;
                sw.Restart();
                skills._Process(0.016);
                sw.Stop();
                compSum += sw.Elapsed.TotalMilliseconds;
                await Frames(1);
                cpuSum += RenderingServer.ViewportGetMeasuredRenderTimeCpu(vpRid);
                gpuSum += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vpRid);
                drawsSum += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            }
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            wallSw.Stop();

            for (int i = 0; i < count; i++) skills.Apply(new RegionSkillMessage.Remove(1000 + i));
            foreach (var d in decalNodes) { RemoveChild(d); d.QueueFree(); }
            decalTex?.Dispose();
            Settings.AoeTelegraphProjection = false;
            Settings.NotifyCombatOptionsChanged();
            await Frames(40);

            double compMs = compSum / N, cpuMs = cpuSum / N, gpuMs = gpuSum / N, wallMs = wallSw.Elapsed.TotalMilliseconds / N;
            double draws = drawsSum / N, bpf = (double)(allocAfter - allocBefore) / N;
            GD.Print($"aoe bench [{label,-24}]: comp={compMs:F4} ms | renderCPU={cpuMs:F3} ms | renderGPU={gpuMs:F3} ms | wall={wallMs:F3} ms | draws={draws:F1} | B/f={bpf:F0} | extraNodes={extraNodes} extraMats={extraMats}");
            return (compMs, cpuMs, gpuMs, wallMs, draws, bpf, extraNodes, extraMats);
        }

        var b1Off = await Measure("1 AoE Option OFF", 1, projOn: false, decalsOn: false);
        var b1Proj = await Measure("1 AoE Projected ON", 1, projOn: true, decalsOn: false);
        var b1Decal = await Measure("1 AoE Godot Decal", 1, projOn: false, decalsOn: true);
        var bOff = await Measure("20 AoE Option OFF", 20, projOn: false, decalsOn: false);
        var bProj = await Measure("20 AoE Projected ON", 20, projOn: true, decalsOn: false);
        var bDecal = await Measure("20 AoE Godot Decals", 20, projOn: false, decalsOn: true);

        Check(b1Off.ExtraNodes == 0 && b1Off.ExtraMats == 0, "Bench 1 OFF must have 0 extra nodes and 0 extra materials");
        Check(b1Proj.ExtraMats == 1, $"Bench 1 Projected ON must use 1 shared material (got {b1Proj.ExtraMats})");
        Check(bOff.ExtraNodes == 0 && bOff.ExtraMats == 0, "Bench 20 OFF must have 0 extra nodes and 0 extra materials");
        Check(bProj.ExtraMats == 1, $"Bench 20 Projected ON must use 1 shared material (got {bProj.ExtraMats})");
        Check(bProj.CompMs < 0.5, $"Projected component CPU ms too high: {bProj.CompMs:F4} ms");
    }
}
