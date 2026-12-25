using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The saved options reach the first window and the first sound: the project names the settings override file the game writes
/// (the engine reads it before it creates its window), every save of the options keeps it up to date, and the game's start
/// applies the window, the renderer and the sound buses from the options before the first screen. These are the sites of the
/// game project (the engine's own start-up is not run here; game/tests/StartupDisplayCheck.cs proves the first window).
/// </summary>
public class StartupSettingsSiteTests
{
    static string Game
    {
        get
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                    return Path.Combine(d.FullName, "game");
            throw new DirectoryNotFoundException("game/");
        }
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(Game, file)).Replace("\r\n", "\n");

    [Test]
    public void TheProjectNamesTheFileTheGameWrites()
    {
        var project = Read("project.godot");
        var written = Regex.Match(Read("scripts/StartupDisplay.cs"), "const string File = \"(user://[^\"]+)\"").Groups[1].Value;
        Assert.That(written, Does.StartWith("user://"));
        Assert.That(project, Does.Contain($"config/project_settings_override=\"{written}\""));
    }

    [Test]
    public void TheEditorBinaryReadsAndWritesNoStartupFile()
    {
        // every development run of the project is a run of the editor binary on one shared user folder: a startup file one run
        // wrote must not set the window mode, vsync and multisampling of the next
        var project = Read("project.godot");
        int application = project.IndexOf("[application]", StringComparison.Ordinal);
        int next = project.IndexOf("\n[", application + 1, StringComparison.Ordinal);
        Assert.That(project[application..next], Does.Contain("config/project_settings_override.editor=\"\""), "the engine reads no override under the editor feature");
        var applies = Regex.Match(Read("scripts/StartupDisplay.cs"), @"static bool Applies =>[^;]*;").Value;
        Assert.That(applies, Does.Contain("!OS.HasFeature(\"editor\")"), "the game writes the file only from an exported build");
    }

    [Test]
    public void TheGameWritesTheStartupFileInOneRename()
    {
        var write = Read("scripts/StartupDisplay.cs");
        Assert.That(write, Does.Contain("StartupDisplayFile.WriteAtomic("));
        Assert.That(write, Does.Not.Contain("File.WriteAllText("), "a second client could read the file half written");
    }

    [Test]
    public void EverySaveOfTheOptionsKeepsTheStartupWindowCurrent()
    {
        var options = Read("scripts/GameOptions.cs");
        int save = options.IndexOf("public static void Save(", StringComparison.Ordinal);
        Assert.That(save, Is.GreaterThanOrEqualTo(0));
        int end = options.IndexOf("\n    }\n", save, StringComparison.Ordinal);
        Assert.That(options[save..end], Does.Contain("StartupDisplay.Write("), "Save() writes the startup window file");
        Assert.That(Read("scripts/ScreenMode.cs"), Does.Contain("StartupDisplay.Write("), "the start writes it for a file an older build saved");
    }

    [Test]
    public void TheStartAppliesTheOptionsBeforeTheFirstScreen()
    {
        var flow = Read("flow/GameFlow.cs");
        int ready = flow.IndexOf("public override void _Ready()", StringComparison.Ordinal);
        string body = flow[ready..];
        int load = body.IndexOf("GameOptions.Load();", StringComparison.Ordinal);
        int window = body.IndexOf("ScreenMode.ApplyAtStartup();", StringComparison.Ordinal);
        int renderer = body.IndexOf("RendererSettings.ApplyAtStartup();", StringComparison.Ordinal);
        int sound = body.IndexOf("SoundBuses.ApplyAtStartup();", StringComparison.Ordinal);
        int firstUi = body.IndexOf("Ui.MessageBoxLayer.Ensure(this);", StringComparison.Ordinal);
        Assert.That(new[] { load, window, renderer, sound, firstUi }, Is.Ordered.Ascending.And.All.GreaterThanOrEqualTo(0),
            "GameFlow._Ready: options, window, renderer, sound buses, then the first layers");
    }
}
