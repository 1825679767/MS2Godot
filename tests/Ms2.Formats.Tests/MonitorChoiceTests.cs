using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

public class MonitorChoiceTests
{
    [Test]
    public void ParseAndFormatRoundTripPrimaryAndIndices()
    {
        Assert.That(MonitorChoice.Parse(null, out bool k0), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(k0, Is.True);
        Assert.That(MonitorChoice.Parse("primary", out bool k1), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(k1, Is.True);
        Assert.That(MonitorChoice.Parse("default", out bool k2), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(k2, Is.True);
        Assert.That(MonitorChoice.Parse("-1", out bool k3), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(k3, Is.True);
        Assert.That(MonitorChoice.Parse("0", out bool k4), Is.EqualTo(0));
        Assert.That(k4, Is.True);
        Assert.That(MonitorChoice.Parse("2", out bool k5), Is.EqualTo(2));
        Assert.That(k5, Is.True);
        Assert.That(MonitorChoice.Parse("bogus", out bool k6), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(k6, Is.False);
        Assert.That(MonitorChoice.Parse("-5", out bool k7), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(k7, Is.False);

        Assert.That(MonitorChoice.Format(MonitorChoice.Primary), Is.EqualTo("primary"));
        Assert.That(MonitorChoice.Format(0), Is.EqualTo("0"));
        Assert.That(MonitorChoice.Format(1), Is.EqualTo("1"));
    }

    [Test]
    public void ResolvePicksConfiguredMonitorOrFallsBackToPrimaryWhenDisconnected()
    {
        Assert.That(MonitorChoice.Resolve(MonitorChoice.Primary, 2, 0), Is.EqualTo(0));
        Assert.That(MonitorChoice.Resolve(MonitorChoice.Primary, 2, 1), Is.EqualTo(1));
        Assert.That(MonitorChoice.Resolve(1, 2, 0), Is.EqualTo(1));
        Assert.That(MonitorChoice.Resolve(0, 2, 1), Is.EqualTo(0));
        Assert.That(MonitorChoice.Resolve(3, 2, 1), Is.EqualTo(1), "disconnected monitor falls back to primary");
        Assert.That(MonitorChoice.Resolve(1, 0, 0), Is.EqualTo(0), "zero screens returns 0 safely");
    }

    [Test]
    public void BuildRowsListsPrimaryFirstThenEachConnectedMonitor()
    {
        var rows = MonitorChoice.BuildRows(new[]
        {
            new MonitorInfo(0, 2560, 1440, true),
            new MonitorInfo(1, 1920, 1080, false),
        });
        Assert.That(rows, Is.EqualTo(new[]
        {
            ("Primary (Default)", MonitorChoice.Primary),
            ("Monitor 1 (2560x1440, Primary)", 0),
            ("Monitor 2 (1920x1080)", 1),
        }));
    }

    [Test]
    public void StartupDisplayFileWritesInitialScreenOnlyWhenMonitorChosen()
    {
        string primary = StartupDisplayFile.Render(1, 1280, 720, 0, true, 1920, 1080, windows: false);
        Assert.That(primary, Does.Contain("window/size/initial_position_type=1\n"));
        Assert.That(primary, Does.Not.Contain("initial_screen="));

        string second = StartupDisplayFile.Render(2, 1920, 1080, 0, true, 1920, 1080, windows: false, initialScreen: 1);
        Assert.That(second, Does.Contain("window/size/initial_position_type=3\n"));
        Assert.That(second, Does.Contain("window/size/initial_screen=1\n"));
    }

    sealed class MonitorStore : IExperimentalStore
    {
        public int Monitor = MonitorChoice.Primary;
        public string MonitorLock;
        public readonly List<string> Saved = new();
        public bool Get(string key) => false;
        public string Lock(string key) => key == "monitor" ? MonitorLock : null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public IReadOnlyList<(string Label, int Index)> Choices(string key) => key == "monitor"
            ? MonitorChoice.BuildRows(new[] { new MonitorInfo(0, 2560, 1440, true), new MonitorInfo(1, 1920, 1080, false) })
            : null;
        public int GetChoice(string key) => key == "monitor" ? Monitor : MonitorChoice.Primary;
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var (k, v) in values) { if (k == "monitor") Monitor = v; Saved.Add($"{k}={v}"); }
        }
    }

    [Test]
    public void GraphicsTabShowsMonitorChoiceSavesCancelsAndResets()
    {
        var store = new MonitorStore { Monitor = 1 };
        var slice = new OwnOptionSlice(OwnOptionTab.Graphics, store);
        Assert.That(slice.HasChoice("monitor"), Is.True);
        Assert.That(slice.Rows.Any(r => r.Kind == OwnRowKind.Choice && r.Name == "m_monitor"), Is.True);
        Assert.That(slice.ChoiceValue("monitor"), Is.EqualTo(1));
        slice.ResetToDefaults();
        Assert.That(slice.ChoiceValue("monitor"), Is.EqualTo(MonitorChoice.Primary));
        Assert.That(slice.HasChanges(), Is.EqualTo(1));
        slice.DropChanges();
        Assert.That(slice.ChoiceValue("monitor"), Is.EqualTo(1));
        Assert.That(slice.HasChanges(), Is.Zero);
        slice.ResetToDefaults();
        slice.Save();
        Assert.That(store.Saved, Is.EqualTo(new[] { "monitor=-1" }));
        Assert.That(store.Monitor, Is.EqualTo(MonitorChoice.Primary));
        Assert.That(slice.HasChanges(), Is.Zero);

        // Locked monitor (env or local.cfg) is never reset or written.
        store.Monitor = 1;
        store.MonitorLock = "Set by the environment (MS2_MONITOR).";
        store.Saved.Clear();
        slice.ResetLoaded();
        Assert.That(slice.ChoiceValue("monitor"), Is.EqualTo(1));
        slice.ResetToDefaults();
        Assert.That(slice.ChoiceValue("monitor"), Is.EqualTo(1));
        slice.Save();
        Assert.That(store.Saved, Is.Empty);
    }

    [Test]
    public void WindowsSecondaryMonitorAvoidsPrimarySetDisplayMode()
    {
        Assert.That(MonitorChoice.UsesNativeModeChange(0, 0), Is.True);
        Assert.That(MonitorChoice.UsesNativeModeChange(1, 0), Is.False);
        Assert.That(MonitorChoice.UsesNativeModeChange(0, 1), Is.False);
        Assert.That(MonitorChoice.UsesNativeModeChange(1, 1), Is.True);
        string root = "";
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) { root = d.FullName; break; }
        Assert.That(root, Is.Not.Empty);
        var src = File.ReadAllText(Path.Combine(root, "game/scripts/ScreenMode.cs"));
        Assert.That(src, Does.Contain("MonitorChoice.UsesNativeModeChange(target, DisplayServer.GetPrimaryScreen())"));
    }

    [Test]
    public void ScreenModeAndStartupDisplayUseChosenMonitor()
    {
        string gameDir = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
            { gameDir = Path.Combine(d.FullName, "game"); break; }
        if (gameDir == null) Assert.Ignore("source tree not found");

        string screenMode = File.ReadAllText(Path.Combine(gameDir, "scripts", "ScreenMode.cs"));
        string startup = File.ReadAllText(Path.Combine(gameDir, "scripts", "StartupDisplay.cs"));
        string exp = File.ReadAllText(Path.Combine(gameDir, "ui", "ExperimentalOptions.cs"));
        Assert.That(screenMode, Does.Contain("MonitorChoice.Resolve(Settings.Monitor"));
        Assert.That(screenMode, Does.Contain("w.CurrentScreen = "));
        Assert.That(screenMode, Does.Contain("public static void SetMonitor(int monitor)"));
        Assert.That(startup, Does.Contain("ScreenMode.Screen"));
        Assert.That(exp, Does.Contain("ScreenMode.SetMonitor("));
    }
}
