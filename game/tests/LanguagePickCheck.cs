using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/language_pick.tscn): the language a data set runs in follows the data set, and asks once.
/// One option file, the KMS data and the GMS2 data (MS2_DATA, MS2_GMS2_DATA) switched the way a player does it, by a restart
/// with another data folder (ReloadAfterImport reads the files again):
///  1. KMS first use: Korean, no pick (the data offers one language).
///  2. GMS2 with the file the KMS run wrote (Korean index): the pick is asked, preselected = the system language's pick, not Korean;
///     clicking German's button saves it, and the strings and voice follow.
///  3. GMS2 restart: no pick, still German. KMS again: no pick, Korean. GMS2 again: no pick, German (kept per data set).
///  4. A fresh file on GMS2: asked. A recorded pick lost (legacy file holding Korean) on GMS2: asked.
///  5. --language wins with no pick (second run of the scene, "--pick-phase arg").
/// MS2_LANGPICK_SHOTS=<dir>: also saves the pick panel of each data set as a picture.
/// </summary>
public partial class LanguagePickCheck : Node
{
    int failures;
    string kms, gms2;

    void Fail(string msg) { failures++; GD.Print("language pick: FAIL " + msg); }
    void Expect(bool ok, string msg) { if (!ok) Fail(msg); }
    static string PickFile => Path.Combine(Path.GetDirectoryName(GameOptions.FilePath)!, "language-choice.txt");

    void Use(string data)
    {
        System.Environment.SetEnvironmentVariable("MS2_DATA", data);
        GameOptions.ReloadAfterImport();
    }

    public override async void _Ready()
    {
        kms = System.Environment.GetEnvironmentVariable("MS2_DATA");
        gms2 = System.Environment.GetEnvironmentVariable("MS2_GMS2_DATA");
        try
        {
            if (string.IsNullOrEmpty(kms) || string.IsNullOrEmpty(gms2) || !Directory.Exists(gms2))
            { GD.Print("language pick: SKIP needs MS2_DATA (KMS) and MS2_GMS2_DATA"); GetTree().Quit(0); return; }
            bool arg = Array.IndexOf(OS.GetCmdlineUserArgs(), "--language") >= 0;
            if (arg) ArgumentWins();
            else await Switches();
        }
        catch (Exception e) { Fail("exception " + e); }
        GD.Print(failures == 0 ? "language pick: PASS" : $"language pick: {failures} FAIL");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    void ArgumentWins()
    {
        Use(gms2);
        Expect(!GameOptions.LanguagePickNeeded, "--language de on GMS2: no pick");
        Expect(GameOptions.Language == 5 && GameOptions.StringLanguage == "de", $"--language de: language {GameOptions.Language}");
        GD.Print("language pick: --language wins, no pick");
    }

    async Task Switches()
    {
        string shots = System.Environment.GetEnvironmentVariable("MS2_LANGPICK_SHOTS");
        // 1. KMS first use
        Use(kms);
        Expect(GameOptions.RegionIndex == 0, "KMS region " + GameOptions.RegionIndex);
        Expect(!GameOptions.LanguagePickNeeded, "KMS first use: the data offers one language, no pick");
        Expect(GameOptions.Language == 0 && GameOptions.StringLanguage == "kr", $"KMS first use: language {GameOptions.Language}");
        Expect(GameOptions.OfferedLanguages.Length == 1, "KMS offers " + string.Join(",", GameOptions.OfferedLanguages));
        if (shots != null) await Shot(shots, "kms");
        GameOptions.Save();

        // 1b. a global client that also ships string/kr (MS2_GMS2_KR_DATA = a scratch copy whose NA row lists kr too): the saved Korean index
        // passes the per-index check there; only the data set's own pick keeps it off
        foreach (var krData in new[] { System.Environment.GetEnvironmentVariable("MS2_GMS2_KR_DATA"), System.Environment.GetEnvironmentVariable("MS2_GMS2_KR_ROW_DATA") })
        {
            if (string.IsNullOrEmpty(krData) || !Directory.Exists(krData)) continue;
            Use(krData);
            Expect(GameOptions.LanguagePickNeeded, "a global copy with string/kr: the KMS file's Korean index is not taken, the pick is asked");
            Expect(GameOptions.Language != 0 && GameOptions.StringLanguage != "kr" && GameOptions.Voice != 0,
                $"a global copy with string/kr: language {GameOptions.Language}, voice {GameOptions.Voice}");
            if (shots != null) await Shot(shots, "gms2kr" + (krData == System.Environment.GetEnvironmentVariable("MS2_GMS2_KR_DATA") ? "A" : "B"));
        }

        // 2. the same options file on GMS2 data (a data switch): ask; preselected is not Korean
        Use(gms2);
        Expect(GameOptions.RegionIndex == 2, "GMS2 region " + GameOptions.RegionIndex);
        Expect(GameOptions.LanguagePickNeeded, "data switch KMS -> GMS2: the pick is asked");
        Expect(Array.IndexOf(GameOptions.OfferedLanguages, 0) < 0, "GMS2 offers Korean: " + string.Join(",", GameOptions.OfferedLanguages));
        Expect(GameOptions.OfferedLanguages.Length >= 2, "GMS2 offers " + string.Join(",", GameOptions.OfferedLanguages));
        Expect(GameOptions.Language == GameOptions.PreselectedLanguage && GameOptions.StringLanguage != "kr",
            $"until picked: language {GameOptions.Language} ({GameOptions.StringLanguage}), preselected {GameOptions.PreselectedLanguage}");
        Expect(GameOptions.Voice != 0, "voice on GMS2 is not Korean");
        if (shots != null) await Shot(shots, "gms2");
        // the panel: a button per offered language, the click confirms once
        int got = -1, calls = 0;
        var pick = LanguagePick.Build(GameOptions.OfferedLanguages, GameOptions.PreselectedLanguage, l => { got = l; calls++; });
        AddChild(pick);
        foreach (int l in GameOptions.OfferedLanguages)
            Expect(pick.FindChild("Lang_" + Ms2.Formats.Options.GameOptionLocale.LanguageCode(l), true, false) is Button, "button for " + l);
        Expect(pick.FindChild("Lang_DE", true, false) is Button, "German button");
        ((Button)pick.FindChild("Lang_DE", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        ((Button)pick.FindChild("Lang_DE", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        Expect(got == 5 && calls == 1, $"click: got {got}, calls {calls}");
        pick.QueueFree();
        GameOptions.ConfirmLanguage(got);
        Expect(!GameOptions.LanguagePickNeeded && GameOptions.Language == 5 && GameOptions.StringLanguage == "de", "after the pick: German");
        Expect(File.ReadAllText(PickFile).Contains("NA=5"), "the pick is recorded for the data set: " + File.ReadAllText(PickFile).Replace("\n", " "));

        // 3. restarts and switches keep each data set's own
        Use(gms2);
        Expect(!GameOptions.LanguagePickNeeded && GameOptions.Language == 5, $"GMS2 restart: no pick, German (language {GameOptions.Language})");
        Use(kms);
        Expect(!GameOptions.LanguagePickNeeded && GameOptions.Language == 0 && GameOptions.Voice == 0 && GameOptions.StringLanguage == "kr",
            $"back on KMS: Korean (language {GameOptions.Language}, voice {GameOptions.Voice})");
        Use(gms2);
        Expect(!GameOptions.LanguagePickNeeded && GameOptions.Language == 5, $"GMS2 again: German kept (language {GameOptions.Language})");

        // the Language tab: a later change is the data set's pick
        Ms2.Formats.Options.GameOption cur = GameOptions.Current;
        cur.LanguageOption.LanguageIndex = 6;
        GameOptions.Save();
        Use(gms2);
        Expect(!GameOptions.LanguagePickNeeded && GameOptions.Language == 6, $"a Language tab change sticks (language {GameOptions.Language})");
        Use(kms);
        Expect(GameOptions.Language == 0, "...and KMS stays Korean");

        // 4. no pick of its own: a file holding Korean on GMS2 asks
        File.Delete(PickFile);
        Use(gms2);
        Expect(GameOptions.LanguagePickNeeded || GameOptions.Language != 0, "no pick recorded: never Korean on GMS2");
        File.Delete(GameOptions.FilePath);
        if (File.Exists(PickFile)) File.Delete(PickFile);
        Use(gms2);
        Expect(GameOptions.LanguagePickNeeded, "a fresh install on GMS2 asks");
        Expect(Array.IndexOf(GameOptions.OfferedLanguages, GameOptions.Language) >= 0, "...preselected is offered");
    }

    async Task Shot(string dir, string name)
    {
        Directory.CreateDirectory(dir);
        GetWindow().Size = new Vector2I(1280, 720);
        var back = new ColorRect { Color = new Color(0.12f, 0.1f, 0.09f) };
        back.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(back);
        var pick = LanguagePick.Build(GameOptions.OfferedLanguages, GameOptions.PreselectedLanguage, _ => { });
        AddChild(pick);
        for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
        pick.QueueFree();
        back.QueueFree();
    }
}
