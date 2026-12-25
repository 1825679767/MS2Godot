using System;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/settings_file.tscn): what a save of one value does to user://settings.cfg when the file is
/// missing, whole, cut off, damaged in the middle, filled with NUL bytes or not readable. Uses the real
/// <see cref="Settings"/> and <see cref="ExperimentalOptions"/> writers. The player's own file is put back at the end.
/// Quits with 0 on pass, 1 on any failure.
/// </summary>
public partial class SettingsFileCheck : Node
{
    static readonly string File_ = ProjectSettings.GlobalizePath(Settings.UserConfig);

    const string Whole = "[paths]\n\ndata=\"/games/data\"\n\n[render]\n\nfsr=\"quality\"\nui_scale=125\n\n"
        + "[combat]\n\nlow_hp_urgency=\"off\"\n\n[ui]\n\ntalk_fast=true\n\n[input]\n\npad_default=false\n";

    int failures;

    void Expect(bool ok, string what)
    {
        if (ok) return;
        failures++;
        GD.Print("settings file: FAIL " + what);
    }

    static string[] Kept() => Directory.GetFiles(Path.GetDirectoryName(File_)).Where(f => f.StartsWith(File_ + ".", StringComparison.Ordinal)).ToArray();

    static void Put(string text)
    {
        foreach (var f in Kept()) File.Delete(f);
        if (text == null) File.Delete(File_);
        else File.WriteAllText(File_, text);
    }

    static ConfigFile Now()
    {
        var cfg = new ConfigFile();
        return cfg.Load(Settings.UserConfig) == Error.Ok ? cfg : null;
    }

    void ExpectValue(string what, string section, string key, string value)
    {
        var cfg = Now();
        string got = cfg == null ? "(the file does not load)" : cfg.HasSectionKey(section, key) ? cfg.GetValue(section, key).ToString() : "(gone)";
        Expect(got == value, $"{what}: [{section}] {key} is {got}, not {value}");
    }

    public override void _Ready()
    {
        byte[] own = File.Exists(File_) ? File.ReadAllBytes(File_) : null;
        var ownKept = Kept().ToDictionary(f => f, File.ReadAllBytes);
        try
        {
            CheckMissing();
            CheckWholeFileIsWrittenAsBefore();
            CheckDamaged("cut off", Whole + "\n[own]\n\nname=\"cu");
            CheckDamaged("an open quote", Whole.Replace("fsr=\"quality\"", "fsr=\"qual"));
            CheckDamaged("a broken line", Whole.Replace("[render]\n", "[render]\n\n=!%&garbage(\n"));
            CheckDamaged("a broken section", Whole.Replace("[render]\n", "[render\n\n[render]\n"));
            CheckDamaged("NUL bytes", Whole.Replace("[combat]", "x=\"\0\0\0\n[combat]"));
            CheckNulOnly();
            CheckUnreadable();
            CheckReadOnlyFolder();
            CheckEveryWriter();
        }
        catch (Exception e)
        {
            Expect(false, e.ToString());
        }
        finally
        {
            Put(null);
            if (own != null) File.WriteAllBytes(File_, own);
            foreach (var (f, bytes) in ownKept) File.WriteAllBytes(f, bytes);
        }
        GD.Print($"settings file: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    void CheckMissing()
    {
        Put(null);
        Expect(Settings.SavePadDefault(true) == Error.Ok, "missing: the save failed");
        ExpectValue("missing", "input", "pad_default", "true");
        Expect(Kept().Length == 0, "missing: an extra file was left");
    }

    /// <summary>The bytes are the engine's own ConfigFile.Save's.</summary>
    void CheckWholeFileIsWrittenAsBefore()
    {
        const string text = Whole + "\n[own]\n\nname=\"\u00e9 \\\" x\"\nlist=[1, 2.5, \"a\"]\nmap={\n\"a\": 1\n}\n";
        Put(text);
        var cfg = Now();
        cfg.SetValue("input", "pad_default", true);
        string plain = File_ + ".plain";
        cfg.Save(plain);
        var want = File.ReadAllBytes(plain);
        File.Delete(plain);
        Expect(Settings.SavePadDefault(true) == Error.Ok, "whole: the save failed");
        Expect(File.ReadAllBytes(File_).AsSpan().SequenceEqual(want), "whole: the file is not the one ConfigFile.Save writes");
        Expect(Kept().Length == 0, "whole: an extra file was left");
    }

    /// <summary>One save on a damaged file: every value but the damaged one is there after it.</summary>
    void CheckDamaged(string what, string text)
    {
        Put(text);
        Settings.ReloadFromDisk();
        Expect(Settings.TalkFast, what + ": a value after the damage is not read at the start");
        Expect(Settings.SavePadDefault(true) == Error.Ok, what + ": the save failed");
        ExpectValue(what, "input", "pad_default", "true");
        ExpectValue(what, "paths", "data", "/games/data");
        ExpectValue(what, "render", "ui_scale", "125");
        ExpectValue(what, "combat", "low_hp_urgency", "off");
        ExpectValue(what, "ui", "talk_fast", "true");
        var kept = Kept();
        Expect(kept.Length == 1 && File.ReadAllText(kept[0]) == text, what + ": the damaged file was not kept");
        Expect(Settings.SavePadDefault(false) == Error.Ok && Kept().Length == 1, what + ": the next save made another copy");
    }

    void CheckNulOnly()
    {
        Put(new string('\0', 200));
        Expect(Settings.SavePadDefault(true) == Error.Ok, "only NUL bytes: the save failed");
        ExpectValue("only NUL bytes", "input", "pad_default", "true");
        Expect(Kept().Length == 1, "only NUL bytes: the damaged file was not kept");
    }

    /// <summary>A file that is there but cannot be read is not replaced by one with a single value.</summary>
    void CheckUnreadable()
    {
        if (OperatingSystem.IsWindows()) return;
        Put(Whole);
        File.SetUnixFileMode(File_, UnixFileMode.UserWrite);
        try
        {
            bool blocked;
            try { File.ReadAllBytes(File_); blocked = false; }   // the superuser reads it all the same
            catch (UnauthorizedAccessException) { blocked = true; }
            if (blocked) Expect(Settings.SavePadDefault(true) != Error.Ok, "unreadable: the save reports no error");
        }
        finally { File.SetUnixFileMode(File_, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        ExpectValue("unreadable", "paths", "data", "/games/data");
        ExpectValue("unreadable", "ui", "talk_fast", "true");
    }

    /// <summary>A folder that takes no file (read-only, a full disk): the file stays as it was, and the failure is counted, which is what the
    /// options window tells of.</summary>
    void CheckReadOnlyFolder()
    {
        if (OperatingSystem.IsWindows()) return;
        Put(Whole);
        string folder = Path.GetDirectoryName(File_);
        var mode = File.GetUnixFileMode(folder);
        int failed = SettingsFile.FailedWrites;
        bool blocked, told;
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            try { string probe = Path.Combine(folder, "probe"); File.WriteAllText(probe, ""); File.Delete(probe); blocked = false; }
            catch (UnauthorizedAccessException) { blocked = true; }
            told = Settings.SavePadDefault(true) != Error.Ok;
        }
        finally { File.SetUnixFileMode(folder, mode); }
        if (!blocked) return;
        Expect(told && SettingsFile.FailedWrites == failed + 1, $"read-only folder: the save reports {told}, {SettingsFile.FailedWrites - failed} failures are counted");
        ExpectValue("read-only folder", "paths", "data", "/games/data");
        ExpectValue("read-only folder", "ui", "talk_fast", "true");
    }

    /// <summary>Each writer on the same damaged file: a writer that still loads and saves on its own loses the values after the damage.</summary>
    void CheckEveryWriter()
    {
        var options = new ExperimentalOptions();
        var writers = new (string Name, Action Save)[]
        {
            ("Save", () => Settings.Save(null, null)),
            ("SavePhotoModeKeys", () => Settings.SavePhotoModeKeys(1, 2)),
            ("SaveCompactPanel", () => Settings.SaveCompactPanel(true, false)),
            ("SaveNightBrightness", () => Settings.SaveNightBrightness(50)),
            ("SaveMonitor", () => Settings.SaveMonitor(0)),
            ("SaveUiScale", () => Settings.SaveUiScale(125)),
            ("SaveQuickSetupState", () => Settings.SaveQuickSetupState("done")),
            ("SaveNewsSeen", () => Settings.SaveNewsSeen("2026-01-01")),
            ("SaveCameraShakeStrength", () => Settings.SaveCameraShakeStrength(50)),
            ("options Save", () => options.Save([new("talk_single_click", true)])),
            ("options SaveChoices", () => options.SaveChoices([new("window_animation", 0)])),
            ("options SaveNumbers", () => options.SaveNumbers([])),
            ("options SaveChoiceValues", () => options.SaveChoiceValues([])),
            ("options SaveInts", () => options.SaveInts([])),
        };
        string broken = Whole.Replace("[render]\n", "[render]\n\n=!%&garbage(\n");
        foreach (var (name, save) in writers)
        {
            Put(broken);
            save();
            ExpectValue(name, "paths", "data", "/games/data");
            ExpectValue(name, "ui", "talk_fast", "true");
            Expect(Kept().Length == 1, name + ": the damaged file was not kept");
        }
        Settings.ReloadFromDisk();
    }
}
