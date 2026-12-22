using System.Collections;
using System.Globalization;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.Flow;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/option_restart.tscn, in a user folder of its own): every saved option is the same in the next run. Two
/// runs share the user folder and a character (the account and character files live under it).
/// --set: moves every public field of every option block of the game, account and character files off its value (the window
/// size and mode and the language stay: they are not a sample), saves through the game's own paths (GameOptions.Save and
/// SaveCharacterSettings) and writes what each field holds to --manifest.
/// --verify: a new process reads the files; each field must hold the manifest's value. The fields the client itself does not
/// round-trip (read-only, not in the file, cleared on save) are listed in <see cref="ByDesign"/> and printed as such.
/// Quits 0 when every other field matches.
/// </summary>
public partial class OptionRestartCheck : Node
{
    /// <summary>Fields the client does not keep across a restart (gameoptionstruct.cpp), and why.</summary>
    static readonly Dictionary<string, string> ByDesign = new()
    {
        ["Connect.CharName"] = "cleared once written (:2903)",
        ["Connect.SaveUserName"] = "never written; the login dialog sets it from the stored id",
        ["Graphic.AdvancedEffect"] = "read, never written (:1983)",
        ["Graphic.OuterGlow"] = "not in the file; the dev dialog changes it",
        ["Interface.IndividualDamageMeterAllowed"] = "not in the file (:1268-1280)",
        ["Interface.ChaosDamageMeterAllowed"] = "not in the file (:1268-1280)",
        ["Status.DisplayHideOtherPet"] = "not read or written by the KMS exe",
        ["GamePad.Vibration"] = "written only while the vibration feature is on (feature 0xc3)",
    };

    /// <summary>Values inside the range the block keeps, for the fields it clamps (a step past the range comes back as the clamp).</summary>
    static readonly Dictionary<string, object> InRange = new()
    {
        ["Interface.UIScale"] = 1.1f,
        ["Camera.CameraFovStepMouseMode"] = 101,
        ["Battle.GiveDamage"] = 3,
        ["Battle.TakeDamage"] = 3,
        ["Battle.OtherDamageForm"] = 3,
        ["Graphic.Quality"] = 2,
        ["Graphic.EffectStep"] = 2,
        ["Sound.InstrumentSoundStep"] = 9,
        ["GamePad.SensitivityH"] = 0.4f,
        ["GamePad.SensitivityV"] = 0.4f,
    };

    /// <summary>The window and language are the other checks' (startup_display, front_end_options); a sample of them is not a restart test.</summary>
    static readonly HashSet<string> Skipped = new() { "Graphic.ScreenMode", "Graphic.ResolutionIndex", "Graphic.Width", "Graphic.Height" };

    string set, verify, manifest;
    int failures;

    public override void _Ready()
    {
        var a = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < a.Length; i++)
        {
            if (a[i] == "--set") set = a[i + 1];
            if (a[i] == "--verify") verify = a[i + 1];
            if (a[i] == "--manifest") manifest = a[i + 1];
        }
        if (set == null && verify == null) { Refuse("usage: -- --set 1 --manifest file (then, in the same user folder) --verify 1 --manifest file"); return; }
        if (manifest == null) { Refuse("--manifest file is needed"); return; }
        // --set moves every field of the option, account and character files in use: never the developer's own
        if (set != null && string.IsNullOrEmpty(OS.GetEnvironment("XDG_DATA_HOME"))) { Refuse("--set needs a user folder of its own: set XDG_DATA_HOME"); return; }
        Session.Chosen = new CharacterEntry { User = new UserBlock { AccountId = 5001, CharacterId = 7001, Name = "restart", Level = 1, JobCode = 10, Gender = 1 } };
        if (set != null) Set(); else Verify();
        GD.Print($"option restart: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    void Refuse(string why) { GD.Print("option restart: " + why); GetTree().Quit(1); }

    /// <summary>The blocks of the three files, by the name the manifest uses.</summary>
    static IEnumerable<(string Name, object Block)> Blocks()
    {
        var o = GameOptions.Current;
        yield return ("Camera", o.CameraOption);
        yield return ("Interface", o.InterfaceOption);
        yield return ("Status", o.StatusOption);
        yield return ("Battle", o.BattleOption);
        yield return ("Community", o.CommunityOption);
        yield return ("Graphic", o.GraphicOption);
        yield return ("Sound", o.SoundOption);
        yield return ("Connect", o.ConnectOption);
        yield return ("Optimizer", o.OptimizerOption);
        yield return ("Chroma", o.ChromaOption);
        yield return ("AccountCommunity", GameOptions.AccountCommunity);
        yield return ("SoundFlag", GameOptions.SoundFlag);
        yield return ("MouseControl", GameOptions.MouseControl);
        yield return ("LearningQuest", GameOptions.LearningQuest);
        yield return ("GamePad", GameOptions.GamePad);
        yield return ("AutoLoot", GameOptions.AutoLoot);
        yield return ("Etc", GameOptions.Etc);
    }

    static IEnumerable<FieldInfo> Fields(object block) =>
        block.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !f.IsInitOnly && !f.FieldType.IsArray);

    static string Text(object v) => v switch
    {
        null => "",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IEnumerable e and not string => string.Join(",", e.Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture))),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>A value that is not the field's current one (the nearest step; the next steps when a range clamps it).</summary>
    static object Moved(FieldInfo f, object current, int attempt)
    {
        var t = f.FieldType;
        if (t == typeof(bool)) return !(bool)current;
        if (t == typeof(int)) return (int)current + new[] { 1, -1, 2, -2, 3 }[attempt % 5];
        if (t == typeof(uint)) return (uint)current + (uint)(attempt % 3 + 1);
        if (t == typeof(long)) return (long)current + 7;
        if (t == typeof(ulong)) return (ulong)current + 9;
        if (t == typeof(float)) return new[] { 0.25f, 0.5f, 0.75f, 1.1f, 0.9f }[attempt % 5] is var v && v != (float)current ? v : 0.6f;
        if (t == typeof(string)) return "moved-" + f.Name;
        if (t == typeof(List<ulong>)) return new List<ulong> { 11, 22, 33 };
        return current;
    }

    void Set()
    {
        var rows = new List<string>();
        foreach (var (name, block) in Blocks())
            foreach (var f in Fields(block))
            {
                var key = name + "." + f.Name;
                if (Skipped.Contains(key)) continue;
                f.SetValue(block, InRange.TryGetValue(key, out var inRange) ? inRange : Moved(f, f.GetValue(block)!, 0));
            }
        GameOptions.Save();
        GameOptions.SaveCharacterSettings();
        foreach (var (name, block) in Blocks())
            foreach (var f in Fields(block))
            {
                var key = name + "." + f.Name;
                if (!Skipped.Contains(key)) rows.Add(key + "=" + Text(f.GetValue(block)));
            }
        System.IO.File.WriteAllLines(manifest, rows);
        GD.Print($"option restart: set {rows.Count} fields, files {GameOptions.FilePath}");
    }

    void Verify()
    {
        var expect = System.IO.File.ReadAllLines(manifest).Select(l => l.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        int ok = 0, design = 0;
        foreach (var (name, block) in Blocks())
            foreach (var f in Fields(block))
            {
                var key = name + "." + f.Name;
                if (!expect.TryGetValue(key, out var want)) continue;
                var got = Text(f.GetValue(block));
                if (got == want) { ok++; continue; }
                if (ByDesign.TryGetValue(key, out var why)) { design++; GD.Print($"option restart: by design {key}: {why}"); continue; }
                failures++;
                GD.Print($"option restart: LOST {key}: saved {want}, read back {got}");
            }
        GD.Print($"option restart: {ok} fields came back, {design} by design");
    }
}
