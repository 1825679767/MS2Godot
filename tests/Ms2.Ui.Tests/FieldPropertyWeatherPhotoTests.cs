using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// FieldProperty 7 (weather, FieldPropertyWeatherCli fieldpropertycli.cpp:197-199; CEffectService::FUN_1411a7e80
/// effectservice.cpp:1934-1966) and FieldProperty 11 (photo studio, FieldPropertyPhotoStudioCli fieldpropertycli.cpp:248-250;
/// UIPhotoStudioMenuDialog 0x4f8f uiphotostudiomenudialog.cpp:1-135).
/// </summary>
[DataFixture]
public class FieldPropertyWeatherPhotoTests
{
    [Test]
    public void FieldPropertiesAppliesWeatherAndPhotoStudioAndFiresEvents()
    {
        Assert.That(FieldProperties.Applies(7), Is.True);
        Assert.That(FieldProperties.Applies(11), Is.True);

        var fp = new FieldProperties();
        var weathers = new List<byte>();
        var studios = new List<bool>();
        fp.WeatherApplied += weathers.Add;
        fp.PhotoStudioApplied += studios.Add;

        fp.Apply(new FieldPropertyMessage.Add(new FieldProperty.Weather(3)));
        Assert.That(fp.Weather, Is.EqualTo(3));
        fp.Apply(new FieldPropertyMessage.Remove(7));
        Assert.That(fp.Weather, Is.EqualTo(0));

        fp.Apply(new FieldPropertyMessage.Add(new FieldProperty.PhotoStudio(true)));
        Assert.That(fp.IsPhotoStudio, Is.True);
        fp.Apply(new FieldPropertyMessage.Remove(11));
        Assert.That(fp.IsPhotoStudio, Is.False);

        // Clear unapplies both
        fp.Apply(new FieldPropertyMessage.Add(new FieldProperty.Weather(6)));
        fp.Apply(new FieldPropertyMessage.Add(new FieldProperty.PhotoStudio(true)));
        fp.Clear();

        Assert.That(weathers, Is.EqualTo(new byte[] { 3, 0, 6, 0 }));
        Assert.That(studios, Is.EqualTo(new[] { true, false, true, false }));
    }

    [Test]
    public void PhotoStudioMenuDialogControllerMatchesClientCallbacks()
    {
        var calls = new List<(string Name, object[] Args)>();
        var freeChanges = new List<bool>();
        int shots = 0;
        var btn = new object();
        object lastSelected = null;

        var ctrl = new PhotoStudioMenuDialogController
        {
            IsFreeCameraMode = () => false,
            FreeCameraChanged = freeChanges.Add,
            ScreenshotRequested = () => shots++,
            CallMovie = (name, args) => calls.Add((name, args)),
            ChildButton = name => name == "m_freeCamera" ? btn : null,
            SetMember = (_, member, value) => { if (member == "selected") lastSelected = value; },
        };

        Assert.That(ctrl.Movie, Is.EqualTo("uihomemenudialog"));
        Assert.That(ctrl.TypeName, Is.EqualTo("HomeMenuDialog"));

        ctrl.OnLoadComplete();
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(calls[0].Name, Is.EqualTo("setState"));
        Assert.That(calls[0].Args, Is.EqualTo(new object[] { "other" }));
        Assert.That(lastSelected, Is.EqualTo(false));

        Assert.That(ctrl.OnCallback("OnScreenshot", Array.Empty<object>()), Is.True);
        Assert.That(shots, Is.EqualTo(1));

        Assert.That(ctrl.OnCallback("OnFreeCamera", Array.Empty<object>()), Is.True);
        Assert.That(ctrl.FreeCamera, Is.True);
        Assert.That(ctrl.OnCallback("OnFreeCamera", Array.Empty<object>()), Is.True);
        Assert.That(ctrl.FreeCamera, Is.False);
        Assert.That(freeChanges, Is.EqualTo(new[] { true, false }));

        ctrl.SetFreeCamera(true);
        ctrl.Close();
        Assert.That(ctrl.FreeCamera, Is.False);
    }

    [Test]
    public void PhotoStudioInitialFreeCameraStateSyncsWithFirstToggle()
    {
        var freeChanges = new List<bool>();
        var btn = new object();
        object lastSelected = null;

        var ctrl = new PhotoStudioMenuDialogController
        {
            IsFreeCameraMode = () => true,
            FreeCameraChanged = freeChanges.Add,
            CallMovie = (_, _) => { },
            ChildButton = name => name == "m_freeCamera" ? btn : null,
            SetMember = (_, member, value) => { if (member == "selected") lastSelected = value; },
        };

        ctrl.OnLoadComplete();
        Assert.That(lastSelected, Is.EqualTo(true));
        Assert.That(ctrl.FreeCamera, Is.True);

        // First click when already active must toggle OFF, not redundantly ON
        Assert.That(ctrl.OnCallback("OnFreeCamera", Array.Empty<object>()), Is.True);
        Assert.That(ctrl.FreeCamera, Is.False);
        Assert.That(freeChanges, Is.EqualTo(new[] { false }));
    }

    /// <summary>
    /// OnLoadComplete's setState("other") (uiphotostudiomenudialog.cpp:71) narrows the menu bar and invalidates the stage; the
    /// client's Advance that ran the load ends with the render events (MovieRoot::AdvanceFrame, sfr_gfx_01i.cpp:4108) before
    /// its draw, so the bar is re-aligned to its narrow width before it first shows, not one movie frame later.
    /// </summary>
    [Test, GameData]
    public void PhotoStudioMenuIsAlignedBeforeItsFirstFrame()
    {
        var c = new PhotoStudioMenuDialogController();
        var h = HudTests.Load(c, HudTests.Model(), ticks: 0);
        Assert.That(h.RT.Errors, Is.Empty);
        var e = (Ms2.Avm2.Flash.AsDisplayObject)h.Entity;
        double first = e.x, w = Ms2.Avm2.Rt.ToNumber(h.Get(e, "width"));
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(first, Is.EqualTo(e.x).Within(0.01), "the first drawn place is the settled one");
        Assert.That(first, Is.EqualTo((1920 - w) / 2).Within(1), "centred by the narrow \"other\" width");
    }

    /// <summary>Every weather type 1..7 maps to a CommonResource key whose XML exists and holds a weather part on both data sets.</summary>
    [Test, GameData]
    public void EveryWeatherTypeResolvesToAnEffectXmlWithWeatherPart()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var effects = new EffectTable(packs);
        Assert.That(FieldProperties.WeatherEffectKey(0), Is.Null);
        Assert.That(FieldProperties.WeatherEffectKey(8), Is.Null);
        for (byte w = 1; w <= 7; w++)
        {
            string key = FieldProperties.WeatherEffectKey(w);
            Assert.That(key, Is.Not.Null, $"weather {w}");
            string xml = tables.CommonResource(key);
            Assert.That(xml, Is.Not.Empty, $"{DataSets.Var} weather {w} ({key})");
            var parts = effects.Get(xml);
            Assert.That(parts, Is.Not.Null, $"{DataSets.Var} weather {w} ({xml}) missing from EffectTable");
            Assert.That(parts.Any(p => p.Type == "weather" && p.FallType is >= 1 and <= 7), Is.True,
                $"{DataSets.Var} weather {w} ({xml}) has no weather part");
        }
    }
}
