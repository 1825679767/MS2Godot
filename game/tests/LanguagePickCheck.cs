using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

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
///  4b. An install from before the picks (no pick file, the KMS run's Korean index) on a global copy that also ships string/kr: asked, not Korean.
///  4c. The pick leaves the options file alone (still no file, FromDefault still true): the game's first-run display setup follows it.
///  4d. A game pad's A on the focused button confirms.
///  5. --language wins with no pick (second run of the scene, "--pick-phase arg").
///  6. Ours: the Language tab switches without a restart (<see cref="SwitchWithoutRestart"/>).
///  7. Ours: the new language's tables are built before the switch (<see cref="TablesBeforeTheSwitch"/>; it needs a user folder
///     that holds no table files of that language).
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
            else
            {
                Use(kms);
                if (GameOptions.RegionIndex != 0)
                { GD.Print("language pick: SKIP needs MS2_DATA = KMS data (region " + GameOptions.RegionIndex + ")"); GetTree().Quit(0); return; }
                await Switches();
            }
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
        // passes the per-index check there; only the data set's own pick keeps it off. An install from before the picks has the KMS run's
        // options file and no pick file at all (the file is new): that asks too, and its preselection is not Korean
        string krA = System.Environment.GetEnvironmentVariable("MS2_GMS2_KR_DATA"), krB = System.Environment.GetEnvironmentVariable("MS2_GMS2_KR_ROW_DATA");
        foreach (var krData in new[] { krA, krB })
        {
            if (string.IsNullOrEmpty(krData) || !Directory.Exists(krData)) continue;
            string tag = krData == krA ? "A" : "B";
            foreach (bool legacy in new[] { true, false })
            {
                if (legacy) File.Delete(PickFile); else { Use(kms); Expect(File.Exists(PickFile), "KMS records its pick"); }
                Use(krData);
                string what = (legacy ? "an install from before the picks" : "a KMS run's pick") + " on a global copy with string/kr (" + tag + ")";
                Expect(GameOptions.LanguagePickNeeded, what + ": the KMS file's Korean index is not taken, the pick is asked");
                Expect(GameOptions.Language != 0 && GameOptions.StringLanguage != "kr" && GameOptions.Voice != 0 && GameOptions.PreselectedLanguage != 0,
                    $"{what}: language {GameOptions.Language}, voice {GameOptions.Voice}, preselected {GameOptions.PreselectedLanguage}");
                Expect(!legacy || !File.Exists(PickFile), what + ": nothing recorded before the player picks");
                if (shots != null && !legacy) await Shot(shots, "gms2kr" + tag);
            }
        }
        Use(kms);   // (its silent record is back)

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
        // the labels' base font is the shipped Fira (a FontFile built from the TTF's bytes), with the system chain behind it
        var deFont = ((Button)pick.FindChild("Lang_DE", true, false)).GetThemeFont("font") as FontVariation;
        Expect(deFont?.BaseFont is FontFile { Data.Length: > 0 }, "the pick's font has the shipped TTF as its base: " + deFont?.BaseFont);
        Expect(deFont != null && deFont.Fallbacks.Count == 1, "...with the system chain as its fallback");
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
        SwitchWithoutRestart();
        await TablesBeforeTheSwitch();

        // 4. no pick of its own: a file holding Korean on GMS2 asks
        File.Delete(PickFile);
        Use(gms2);
        Expect(GameOptions.LanguagePickNeeded || GameOptions.Language != 0, "no pick recorded: never Korean on GMS2");
        File.Delete(GameOptions.FilePath);
        if (File.Exists(PickFile)) File.Delete(PickFile);
        Use(gms2);
        Expect(GameOptions.LanguagePickNeeded, "a fresh install on GMS2 asks");
        Expect(Array.IndexOf(GameOptions.OfferedLanguages, GameOptions.Language) >= 0, "...preselected is offered");

        // 4d. a game pad's A on the focused button confirms (Godot's ui_accept has no pad button), once
        int padGot = -1, padCalls = 0;
        var padPick = LanguagePick.Build(GameOptions.OfferedLanguages, GameOptions.PreselectedLanguage, l => { padGot = l; padCalls++; });
        AddChild(padPick);
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var focused = GetViewport().GuiGetFocusOwner();
        Expect(focused is Button { Name: var fname } && fname == "Lang_" + Ms2.Formats.Options.GameOptionLocale.LanguageCode(GameOptions.PreselectedLanguage),
            "the preselected button has the focus: " + focused?.Name);
        var padA = new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true };
        focused?.EmitSignal(Control.SignalName.GuiInput, padA);
        focused?.EmitSignal(Control.SignalName.GuiInput, padA);
        Expect(padGot == GameOptions.PreselectedLanguage && padCalls == 1, $"pad A confirms the focused language once: got {padGot}, calls {padCalls}");
        padPick.QueueFree();

        // 4e. a finger on a phone: this page comes before the first movie, where the large windows are on already
        var touch = (Settings.TouchMode, Settings.TouchWindows);
        (Settings.TouchMode, Settings.TouchWindows) = (TouchOptions.Mode.On, TouchOptions.Mode.On);
        int tapGot = -1, tapCalls = 0;
        var tapPick = LanguagePick.Build(GameOptions.OfferedLanguages, GameOptions.PreselectedLanguage, l => { tapGot = l; tapCalls++; });
        AddChild(tapPick);
        for (int i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Expect(PhoneWindows.Active, "the large windows are on");
        var under = GetViewport().GetFinalTransform() * ((Button)tapPick.FindChild("Lang_DE", true, false)).GetGlobalRect().GetCenter();
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Position = under, Pressed = down });
            for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Expect(tapGot == 5 && tapCalls == 1, $"a tap on German picks it once: got {tapGot}, calls {tapCalls}");
        tapPick.QueueFree();
        (Settings.TouchMode, Settings.TouchWindows) = touch;

        // 4c. the pick does not write the options file: the display setup of a first run keys on its absence (FromDefault)
        File.Delete(GameOptions.FilePath);
        if (File.Exists(PickFile)) File.Delete(PickFile);
        Use(gms2);
        Expect(GameOptions.LanguagePickNeeded, "fresh again: asked");
        GameOptions.ConfirmLanguage(5);
        GameOptions.Load();   // what GameFlow does next
        Expect(GameOptions.FromDefault, "after the pick the options are still the defaults (first-run display setup still runs)");
        Expect(!File.Exists(GameOptions.FilePath), "the pick wrote no options file");
        Expect(!GameOptions.LanguagePickNeeded && GameOptions.Language == 5 && GameOptions.StringLanguage == "de" && GameOptions.Voice != 0,
            $"...and GameFlow's Load keeps the pick (language {GameOptions.Language})");
    }

    /// <summary>6. Ours: the options' Language tab without a restart. In the field the language waits for the next scene change
    /// (SwitchLanguageLater, ApplyPendingLanguage); login and character select switch at once (SwitchLanguageNow), and the
    /// session layers' UiAssets follow. The voice stays, a language the data does not offer is refused, a reload drops a
    /// waiting one, and our own keys have text in every language.</summary>
    void SwitchWithoutRestart()
    {
        Use(gms2);   // Portuguese, from the Language tab step
        int voice = GameOptions.Voice, raised = 0;
        Action count = () => raised++;
        GameOptions.LanguageSwitched += count;
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(gms2);
            var shared = Ui.UiAssets.Shared(packs);
            Expect(GameOptions.SwitchLanguageLater(5) && GameOptions.PendingLanguage == 5 && GameOptions.Language == 6 && raised == 0,
                $"later: German waits, Portuguese in use (pending {GameOptions.PendingLanguage}, language {GameOptions.Language})");
            Expect(GameOptions.SwitchLanguageLater(6) && GameOptions.PendingLanguage == -1, "choosing the language in use drops the waiting one");
            GameOptions.SwitchLanguageLater(5);
            Expect(GameOptions.ApplyPendingLanguage() && GameOptions.Language == 5 && GameOptions.StringLanguage == "de"
                && GameOptions.PendingLanguage == -1 && raised == 1, $"the next scene: German (language {GameOptions.Language}, raised {raised})");
            Expect(shared.Language == "de", "the session layers' strings follow: " + shared.Language);
            Expect(!GameOptions.ApplyPendingLanguage() && raised == 1, "nothing waits after the apply");
            Expect(GameOptions.SwitchLanguageNow(2) && GameOptions.StringLanguage == "en" && raised == 2 && shared.Language == "en",
                $"now: English (raised {raised}, shared {shared.Language})");
            Expect(!GameOptions.SwitchLanguageNow(0) && !GameOptions.SwitchLanguageLater(0) && GameOptions.Language == 2,
                "Korean is not offered by the GMS2 data: refused");
            Expect(GameOptions.Voice == voice, $"the voice of the start stays ({GameOptions.Voice}, was {voice})");
            foreach (int lang in GameOptions.OfferedLanguages)
            {
                GameOptions.SwitchLanguageNow(lang);
                string key = Ms2.Formats.Options.LanguageOptionPage.LanguageNextSceneKey;
                string text = new Ui.UiAssets(packs).Str(key);
                Expect(!string.IsNullOrEmpty(text) && text != key, $"our notice has text in {GameOptions.StringLanguage}");
            }
            GameOptions.SwitchLanguageLater(5 == GameOptions.Language ? 6 : 5);
            Use(gms2);
            Expect(GameOptions.PendingLanguage == -1 && GameOptions.Language == 6, $"a reload drops the waiting language and reads the file's ({GameOptions.Language})");

            // the scene change's hook with nothing waiting (every GameFlow.Change): no allocation, a few ns
            const int calls = 100_000;
            long bytes = CheckAlloc.Least(() => { for (int i = 0; i < calls; i++) GameOptions.ApplyPendingLanguage(); });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < calls; i++) GameOptions.ApplyPendingLanguage();
            double ns = sw.Elapsed.TotalMilliseconds * 1e6 / calls;
            GD.Print($"language pick: idle scene-change hook {bytes} B per {calls} calls, {ns:F1} ns per call");
            Expect(bytes == 0, $"the scene change's language hook allocates nothing with no language waiting ({bytes} B)");
        }
        finally { GameOptions.LanguageSwitched -= count; }
    }

    /// <summary>7. Ours: a language chosen in the session has no table files yet (the setup built those of the language it started
    /// with). They are built on a worker while the switch waits, so nothing that asks for a table after the switch parses it.</summary>
    async Task TablesBeforeTheSwitch()
    {
        Use(gms2);
        Expect(GameOptions.PendingLanguageTables() == null, "no language waits: no tables to build");
        int other = Array.Find(GameOptions.OfferedLanguages, l => l != GameOptions.Language);
        string lang = Ms2.Formats.Options.GameOptionLocale.StringDirectory(other);
        Expect(GameOptions.SwitchLanguageLater(other), $"the GMS2 data offers a second language ({lang})");
        if (GameOptions.PendingLanguage < 0) return;
        var packs = Ms2.Formats.Pack.PackSet.Shared(gms2);
        string dir = DataCache.Store(packs.DataDir).Dir;
        int files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.bin").Length : 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tables = GameOptions.PendingLanguageTables();
        double asked = sw.Elapsed.TotalMilliseconds, worst = 0;
        Expect(ReferenceEquals(tables, GameOptions.PendingLanguageTables()), "the scene change waits for the build the choice started");
        int frames = 0;
        Ms2Godot.Ui.LanguageTablesLine.ShowWhile(tables);
        await Frames(3);
        var line = Ms2Godot.Ui.LanguageTablesLine.Instance;
        string wanted = Ms2Godot.Ui.UiAssets.Shared(packs).Str(Ms2Godot.Ui.LanguageTablesLine.TextKey);
        Expect(!tables.IsCompleted, "the tables were built before the line could be looked at (this step needs a user folder without them)");
        Expect(line != null && line.Text == wanted && wanted.Length > 0 && !wanted.StartsWith('$'), $"the line while the tables are built: '{line?.Text}', not '{wanted}'");
        while (!tables.IsCompleted)
        {
            double at = sw.Elapsed.TotalMilliseconds;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds - at);
            frames++;
        }
        await tables;
        await Frames(3);
        Expect(Ms2Godot.Ui.LanguageTablesLine.Instance == null, "the line is still up after the build");
        int written = Directory.GetFiles(dir, "*.bin").Length - files;
        GD.Print($"language pick: {lang} tables: {written} files in {sw.Elapsed.TotalSeconds:F1} s, the call {asked:F1} ms, {frames} frames meanwhile, longest {worst:F0} ms");
        Expect(written > 0, $"no {lang} table file was written before the switch (this step needs a user folder without them)");
        Expect(GameOptions.ApplyPendingLanguage() && GameOptions.StringLanguage == lang, $"{lang} in use: {GameOptions.StringLanguage}");

        int from = Ms2.Formats.Cache.CacheStore.FirstUseBuilds;
        _ = TextTables.Quests.Get(packs, lang);
        _ = TextTables.Missions.Get(packs, lang);
        _ = TextTables.NpcScripts.Get(packs, lang);
        _ = Ms2.Formats.World.NpcTable.For(packs, lang);
        _ = Ms2.Ui.Guide.GuideStrings.Shared(packs, lang);
        var game = Ms2.Ui.GameTables.Shared(packs, lang);
        _ = game.EnchantTransform; _ = game.Extraction; _ = game.SetItems; _ = game.MergeOptions; _ = game.BeautyCoupons;
        _ = game.ItemDescriptions; _ = game.Housing;
        var parsed = Ms2.Formats.Cache.CacheStore.FirstUsePieces(from);
        // only the pieces a language is in the key of: the others are the setup's, which this scene does not run
        var late = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(parsed, p => p is "quests" or "missions" or "npcscripts" or "npctable" or "guidestrings"
            or "gametables" or "itemdescription" or "housing" or "gachaboxes"
            or "enchanttransform" or "itemextraction" or "setitems" or "mergeoptions" or "beautycoupons"));
        Expect(late.Length == 0, "parsed on the main thread after the switch: " + string.Join(", ", late));
        GD.Print("language pick: tables parsed on first use after the switch: " + (parsed.Length == 0 ? "none" : string.Join(", ", parsed)));
        Use(gms2);
        await TheLineEnds(other);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    /// <summary>The line goes when a build fails and when no language waits any more, a second build takes it over, and one that has
    /// ended shows none.</summary>
    async Task TheLineEnds(int other)
    {
        Ms2Godot.Ui.LanguageTablesLine.ShowWhile(Task.CompletedTask);
        Ms2Godot.Ui.LanguageTablesLine.ShowWhile(null);
        await Frames(3);
        Expect(Ms2Godot.Ui.LanguageTablesLine.Instance == null, "a line for a build that has ended");

        if (other == GameOptions.Language) other = Array.Find(GameOptions.OfferedLanguages, l => l != GameOptions.Language);
        Expect(GameOptions.SwitchLanguageLater(other), $"language {other} can be chosen");
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        Ms2Godot.Ui.LanguageTablesLine.ShowWhile(first.Task);
        await Frames(3);
        var line = Ms2Godot.Ui.LanguageTablesLine.Instance;
        Expect(line != null, "no line for a build under way");
        Ms2Godot.Ui.LanguageTablesLine.ShowWhile(second.Task);
        first.SetResult();
        await Frames(3);
        Expect(line != null && ReferenceEquals(line, Ms2Godot.Ui.LanguageTablesLine.Instance), "the line did not go on with the second build");
        second.SetException(new InvalidOperationException("a failed build"));
        await Frames(3);
        Expect(Ms2Godot.Ui.LanguageTablesLine.Instance == null, "the line is still up after a failed build");
        _ = second.Task.Exception;

        Ms2Godot.Ui.LanguageTablesLine.ShowWhile(new TaskCompletionSource().Task);
        await Frames(3);
        Expect(Ms2Godot.Ui.LanguageTablesLine.Instance != null, "no line for the third build");
        Use(gms2);   // drops the choice
        await Frames(3);
        Expect(GameOptions.PendingLanguage < 0 && Ms2Godot.Ui.LanguageTablesLine.Instance == null, "the line is still up with no language waiting");
        GD.Print("language pick: the line ends with its build, a failed one and a dropped choice");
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
