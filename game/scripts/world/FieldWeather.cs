using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The field's weather: the sky object of a "weather" part in the field's map effect (fielddata &lt;ui mapEffectId&gt;, e.g.
/// BG/weather/Eff_Snow.xml with fallType 1). CEffectService::vfunc_1 starts the map effect on field entry; its WeatherEffect
/// (weathereffectparam.cpp:57) calls CEffectService::SetSkyObject(fallType), which attaches the preloaded nif of that index
/// (CEffectService::OnInit, effectservice.cpp:2263-2285: CommonResource weatherSnowSoft .. weatherLeafFall, index 1..7) to the
/// world effect root. Each tick FUN_1411aab90 (effectservice.cpp:2443) puts it 1500 units ahead of the camera, translation
/// only, so the systems keep the world axes and fall straight down whichever way the camera looks.
/// Run-time weather overrides from FieldProperty 7 (FieldPropertyWeatherCli, fieldpropertycli.cpp:197-199;
/// CEffectService::FUN_1411a7e80, effectservice.cpp:1934-1966) swap this node via <see cref="Field.ApplyWeatherProperty"/>; the
/// game-event field effect that replaces mapEffectId (CGameEventValueFieldEffect) swaps it via <see cref="Field.ApplyAreaEffect"/>.
/// The map effect's other parts (monochrome, postShimmer, screenMasking) are played by <see cref="RegionSkills.PlayAreaEffect"/>.
/// The flakes, drops and leaves stay where they are in the world when the camera moves: every system of the seven files has
/// "World Space" on (EffectInstance.KeepWorld), but the heavy rain's splashes (Blizzard02), which ride along in the client too.
/// The rain drop system that SetSkyObject turns on for fallType 3-4 (SetRainEnabled, effectservice.cpp:1898-1910) is
/// <see cref="FieldRain"/>, a node of its own in world space.
/// </summary>
public sealed partial class FieldWeather : Node3D
{
    /// <summary>CommonResource keys of SetSkyObject's indexes 1..7 (CommonResource +0x208..+0x238, commonresource.cpp:146-152).</summary>
    static readonly string[] SkyKeys = { "weatherSnowSoft", "weatherSnowHeavy", "weatherRainSoft", "weatherRainHeavy", "weatherSandstorm", "weatherCherryBlossom", "weatherLeafFall" };
    const string EffectArchive = "Resource/Model/Effect";
    const float AheadOfCamera = 1500f;   // FUN_1411aab90 fDistance

    /// <summary>The weather of a map effect, or null when it has no weather part with a sky object.</summary>
    public static FieldWeather Create(PackSet packs, ModelBuilder builder, string mapEffectId, RainCubeHeights heights = null, Func<Vector3?> player = null)
    {
        if (string.IsNullOrEmpty(mapEffectId)) return null;
        var part = new EffectTable(packs).Get(mapEffectId)?.LastOrDefault(p => p.Type == "weather");
        if (part == null || part.FallType < 1 || part.FallType > SkyKeys.Length) return null;
        var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        string path = tables.CommonResource(SkyKeys[part.FallType - 1]);
        const string prefix = "./Data/" + EffectArchive + "/";
        if (!path.Replace('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string entry = path.Replace('\\', '/')[prefix.Length..].ToLowerInvariant();
        try
        {
            if (!packs.Exists(EffectArchive, entry)) { GD.PushWarning($"weather {mapEffectId}: no {entry}"); return null; }
            var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, EffectArchive, entry), started: false);
            var w = new FieldWeather { Name = "FieldWeather" };
            w.AddChild(new EffectInstance(scene, builder, 1e7f, 0, cycleLit: true) { Name = "Sky" });
            // SetSkyObject's SetRainEnabled(nIndex >= 3 && nIndex <= 4) (effectservice.cpp:1898)
            if (RainDropRule.Enabled(part.FallType) && heights != null && player != null
                && FieldRain.Create(builder, heights, player, tables.CommonResource("rainDropPath")) is { } rain)
            {
                w.Rain = rain;
                w.AddChild(rain);
            }
            GD.Print($"field weather: {mapEffectId} fallType {part.FallType} {entry}, {scene.Systems.Count} systems");
            return w;
        }
        catch (Exception ex) { GD.PushWarning($"weather {entry}: {ex.Message}"); return null; }
    }

    /// <summary>The rain drop system of a rain sky object (SetRainEnabled), or null.</summary>
    public FieldRain Rain { get; private set; }

    public override void _Ready() => TopLevel = true;

    public override void _Process(double delta)
    {
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        var t = cam.GlobalTransform;
        Position = t.Origin - t.Basis.Z * AheadOfCamera;
    }
}
