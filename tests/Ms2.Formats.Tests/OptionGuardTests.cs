using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Guard tests for player option wiring and cached settings invalidation:
/// 1. Every cached static field in <c>game/scripts/Settings.cs</c> (nullable caches, sentinel ints, cached strings)
///    is cleared by <c>Settings.ReloadFromDisk()</c> (and <c>Settings.ReloadAfterImport()</c> if defined), and
///    <c>SettingsBackupHost.ImportNow</c> calls both <c>Settings.ReloadFromDisk()</c> and
///    <c>GameOptions.ReloadAfterImport()</c> (which clears/reloads all cached <c>GameOptions</c> fields).
/// 2. Every option key on every <see cref="OwnOptionTab"/> resolves in the real <c>game/ui/ExperimentalOptions.cs</c>
///    <c>Lock</c> / <c>Settings.SourceOf*</c> lookup and read/write handlers without falling through to a throwing
///    default branch.
/// 3. Every option in <see cref="ExperimentalOptionPage"/> has a valid default, a unique control name, non-empty
///    label/note, a matching section header, and appears on exactly one <see cref="OwnOptionTab"/>.
/// </summary>
public class OptionGuardTests
{
    // Static fields in game/scripts/Settings.cs that ReloadFromDisk intentionally does not clear, with why.
    static readonly Dictionary<string, string> SettingsKeptOnReload = new(StringComparer.Ordinal)
    {
        ["nifXml"] = "Install path ([paths] nifxml); backups strip machine-local [paths] and Save/InvalidateNifXml clear it separately.",
        ["pathTracing"] = "Active engine path-tracing state locked at startup; pathTracingNext carries the next-start choice and is cleared.",
        ["nifXmlLoads"] = "Diagnostic load counter for caching checks, not a cached setting.",
        ["discordLargeImageLoads"] = "Diagnostic load counter for caching checks, not a cached setting.",
        ["UseTestNifPaths"] = "MS2_TESTHOOKS test-only path override, not a cached setting.",
        ["TestProjectDir"] = "MS2_TESTHOOKS test-only path override, not a cached setting.",
        ["TestExecutableDir"] = "MS2_TESTHOOKS test-only path override, not a cached setting.",
        ["TestDownloadedNifXml"] = "MS2_TESTHOOKS test-only path override, not a cached setting.",
        ["androidFilesDir"] = "Android app files folder from the OS, fixed for the process; not a setting and not in the settings file.",
    };

    // Mutable static fields in game/scripts/GameOptions.cs that ReloadAfterImport intentionally keeps, with why.
    static readonly Dictionary<string, string> GameOptionsKeptOnReload = new(StringComparer.Ordinal)
    {
        ["FilePathOverride"] = "Test-only GameOption.xml path override, not a cached setting.",
        ["Loads"] = "Diagnostic load counter for thread-safety checks, not a cached setting.",
    };

    [Test]
    public void EveryCachedStaticFieldInSettingsIsClearedByReloadFromDisk()
    {
        string settingsPath = Path.Combine(FindGameDir(), "scripts", "Settings.cs");
        string src = StripComments(File.ReadAllText(settingsPath));

        var fields = ExtractStaticFields(src, "Settings");
        Assert.That(fields.Count, Is.GreaterThanOrEqualTo(50), "census should find all static fields in Settings.cs");

        var methods = ExtractMethods(src, "Settings");
        Assert.That(methods.ContainsKey("ReloadFromDisk"), Is.True, "Settings.ReloadFromDisk must exist");

        CheckReloadClearsFields("Settings.ReloadFromDisk", methods, "ReloadFromDisk", fields, SettingsKeptOnReload);

        // If a Settings.ReloadAfterImport helper is ever added alongside ReloadFromDisk, it must clear every cache too.
        if (methods.ContainsKey("ReloadAfterImport"))
            CheckReloadClearsFields("Settings.ReloadAfterImport", methods, "ReloadAfterImport", fields, SettingsKeptOnReload);
    }

    [Test]
    public void SettingsImportReloadsBothSettingsAndGameOptionsCaches()
    {
        string gameDir = FindGameDir();
        string backupSrc = StripComments(File.ReadAllText(Path.Combine(gameDir, "scripts", "SettingsBackupHost.cs")));
        var backupMethods = ExtractMethods(backupSrc, "SettingsBackupHost");
        Assert.That(backupMethods.ContainsKey("ImportNow"), Is.True, "SettingsBackupHost.ImportNow must exist");
        string importBody = string.Join("\n", backupMethods["ImportNow"]);
        Assert.That(importBody, Does.Contain("Settings.ReloadFromDisk();"), "ImportNow must reload Settings caches");
        Assert.That(importBody, Does.Contain("GameOptions.ReloadAfterImport();"), "ImportNow must reload GameOptions caches");

        string gameOptSrc = StripComments(File.ReadAllText(Path.Combine(gameDir, "scripts", "GameOptions.cs")));
        var fields = ExtractStaticFields(gameOptSrc, "GameOptions");
        Assert.That(fields.Count, Is.GreaterThanOrEqualTo(15), "census should find all static fields in GameOptions.cs");

        var methods = ExtractMethods(gameOptSrc, "GameOptions");
        Assert.That(methods.ContainsKey("ReloadAfterImport"), Is.True, "GameOptions.ReloadAfterImport must exist");
        string reachable = CollectReachableMethodText(methods, "ReloadAfterImport");

        var fieldSet = new HashSet<string>(fields, StringComparer.Ordinal);
        var stale = GameOptionsKeptOnReload.Keys.Where(k => !fieldSet.Contains(k)).ToList();
        Assert.That(stale, Is.Empty, "stale entries in GameOptionsKeptOnReload");

        var missing = new List<string>();
        foreach (string f in fields)
        {
            if (GameOptionsKeptOnReload.ContainsKey(f)) continue;
            // Assigned (cleared to null/false/0 or rebuilt on reload) somewhere reachable from ReloadAfterImport.
            bool assigned = Regex.IsMatch(reachable, @"(?:\bGameOptions\.)?\b" + Regex.Escape(f) + @"\s*=(?!=)");
            if (!assigned) missing.Add(f);
        }
        Assert.That(missing, Is.Empty,
            "GameOptions static fields not cleared/reloaded by GameOptions.ReloadAfterImport: " + string.Join(", ", missing));
    }

    /// <summary>A settings import replaces the objects <c>GameOptions</c> holds, so nothing in game/ may keep one: a local read once
    /// from <c>GameOptions</c> and handed on by a lambda would answer with the old options until the next field.</summary>
    [Test]
    public void NoLambdaKeepsAnOptionObjectReadBeforeAnImport()
    {
        string gameDir = FindGameDir();
        var kept = new List<string>();
        int files = 0;
        foreach (string dir in new[] { "net", "scripts", "ui" })
            foreach (string file in Directory.EnumerateFiles(Path.Combine(gameDir, dir), "*.cs", SearchOption.AllDirectories))
            {
                files++;
                string src = File.ReadAllText(file);
                if (!src.Contains("GameOptions.", StringComparison.Ordinal)) continue;
                src = StripComments(src);
                foreach (Match m in Regex.Matches(src, @"\b\w+ (\w+) = GameOptions\.(\w+);"))
                {
                    int end = src.IndexOf("\n    }", m.Index, StringComparison.Ordinal);   // the method's end
                    string rest = src[m.Index..(end < 0 ? src.Length : end)];
                    if (Regex.IsMatch(rest, @"=>\s*" + m.Groups[1].Value + @"\b")) kept.Add(Path.GetFileName(file) + ": " + m.Value);
                }
            }
        Assert.That(files, Is.GreaterThan(100));
        Assert.That(kept, Is.Empty, "read GameOptions inside the lambda instead");
    }

    /// <summary>The packet loss row is locked where no counters can be read (macOS, Android, a Windows without SIO_TCP_INFO),
    /// like the headphone row on an engine without spatial audio: the row never toggles something that cannot show.</summary>
    [Test]
    public void ThePacketLossRowIsLockedWhereTheSystemHasNoCounters()
    {
        string expSrc = StripComments(File.ReadAllText(Path.Combine(FindGameDir(), "ui", "ExperimentalOptions.cs")));
        string lockBody = string.Join("\n", ExtractMethods(expSrc, "ExperimentalOptions")["Lock"]);
        int at = lockBody.IndexOf("key == \"frame_rate_loss\"", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "Lock answers frame_rate_loss");
        int end = lockBody.IndexOf("if (key", at + 10, StringComparison.Ordinal);
        string branch = lockBody.Substring(at, (end < 0 ? lockBody.Length : end) - at);
        Assert.That(branch, Does.Contain("TcpInfoReader.Supported ? null : PacketLossUnsupportedNote"), "unsupported system: the row is locked");
        Assert.That(expSrc, Does.Contain("PacketLossUnsupportedNote = \"Not available on this system.\""));
    }

    [Test]
    public void EveryOwnOptionKeyResolvesInRealExperimentalOptionsLockAndSource()
    {
        string gameDir = FindGameDir();
        string expSrc = StripComments(File.ReadAllText(Path.Combine(gameDir, "ui", "ExperimentalOptions.cs")));
        string settingsSrc = StripComments(File.ReadAllText(Path.Combine(gameDir, "scripts", "Settings.cs")));

        var constMap = BuildFormatStringConstants();
        var expMethods = ExtractMethods(expSrc, "ExperimentalOptions");
        var settingsMethods = ExtractMethods(settingsSrc, "Settings");

        Assert.That(expMethods.ContainsKey("Lock"), Is.True, "ExperimentalOptions.Lock must exist");
        Assert.That(expMethods.ContainsKey("SectionOf"), Is.True, "ExperimentalOptions.SectionOf must exist");
        Assert.That(settingsMethods.ContainsKey("RenderFlagEnv"), Is.True, "Settings.RenderFlagEnv must exist");

        string lockBody = string.Join("\n", expMethods["Lock"]);
        string sectionBody = string.Join("\n", expMethods["SectionOf"]);

        // 1. Collect every key that ExperimentalOptions.Lock(key) handles before falling through to SourceOfRenderFlag,
        //    and verify its paired Settings.SourceOf* method also accepts that key.
        var lockFailures = new List<string>();
        var renderEnvKeys = ExtractNonNullSwitchKeys(MethodText(settingsMethods, "RenderFlagEnv"), constMap);
        var (nonRenderKeys, nonRenderPrefixes) = ExtractNonRenderSectionMatchers(sectionBody, constMap);

        var allNonActionKeys = new List<(OwnOptionTab Tab, string Kind, string Key)>();
        foreach (var o in ExperimentalOptionPage.Options)
            allNonActionKeys.Add((ExperimentalOptionPage.TabOf(o.Key), "bool", o.Key));
        foreach (var o in ExperimentalOptionPage.IntOptions)
            allNonActionKeys.Add((ExperimentalOptionPage.TabOf(o.Key), "int", o.Key));
        foreach (var s in ExperimentalOptionPage.Sliders)
            allNonActionKeys.Add((ExperimentalOptionPage.TabOf(s.Key), "slider", s.Key));
        foreach (var c in ExperimentalOptionPage.Choices)
            allNonActionKeys.Add((ExperimentalOptionPage.TabOf(c.Key), "choice", c.Key));

        Assert.That(allNonActionKeys.Count, Is.GreaterThan(50), "option catalog must be populated");

        var lockBranches = ParseLockGuards(lockBody, expMethods, settingsMethods, constMap);

        foreach (var (tab, kind, key) in allNonActionKeys)
        {
            string matchedBy = null;
            foreach (var branch in lockBranches)
            {
                if (!branch.Keys.Contains(key)) continue;
                matchedBy = branch.Name;
                if (branch.ValidatedSourceKeys != null && !branch.ValidatedSourceKeys.Contains(key))
                    lockFailures.Add($"{tab}/{kind} '{key}': matched {branch.Name} in Lock, but backing {branch.SourceMethodName} does not handle it");
                break;
            }
            if (matchedBy != null) continue;

            // Not matched by an earlier branch: Lock calls SectionOf(key).
            bool nonRender = nonRenderKeys.Contains(key) || nonRenderPrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal));
            if (nonRender) continue;

            // Falls through to Settings.SourceOfRenderFlag(key), which throws if RenderFlagEnv(key) is null.
            if (!renderEnvKeys.Contains(key))
                lockFailures.Add($"{tab}/{kind} '{key}': no branch in ExperimentalOptions.Lock, SectionOf returns \"render\", and not in Settings.RenderFlagEnv (SourceOfRenderFlag throws ArgumentException)");
        }

        Assert.That(lockFailures, Is.Empty,
            "ExperimentalOptions.Lock / Source lookup failures:\n  " + string.Join("\n  ", lockFailures));

        // 2. Verify every key also has matching read & write branches in the real ExperimentalOptions store.
        var rwFailures = new List<string>();

        var getKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "Get"), constMap);
        var setKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "Set"), constMap);
        foreach (var o in ExperimentalOptionPage.Options)
        {
            if (!getKeys.Contains(o.Key)) rwFailures.Add($"bool '{o.Key}' missing from ExperimentalOptions.Get");
            if (!setKeys.Contains(o.Key)) rwFailures.Add($"bool '{o.Key}' missing from ExperimentalOptions.Set");
        }

        var getIntKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "GetInt"), constMap);
        var setIntKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "SetInt"), constMap);
        foreach (var o in ExperimentalOptionPage.IntOptions)
        {
            if (!getIntKeys.Contains(o.Key)) rwFailures.Add($"int '{o.Key}' missing from ExperimentalOptions.GetInt");
            if (!setIntKeys.Contains(o.Key)) rwFailures.Add($"int '{o.Key}' missing from ExperimentalOptions.SetInt");
        }

        var getNumKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "GetNumber"), constMap);
        var setNumKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "SetNumber"), constMap);
        foreach (var s in ExperimentalOptionPage.Sliders)
        {
            if (!getNumKeys.Contains(s.Key)) rwFailures.Add($"slider '{s.Key}' missing from ExperimentalOptions.GetNumber");
            if (!setNumKeys.Contains(s.Key)) rwFailures.Add($"slider '{s.Key}' missing from ExperimentalOptions.SetNumber");
        }

        var getChoiceKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "GetChoice"), constMap);
        var saveChoiceKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "SaveChoices"), constMap);
        var dynChoicesKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "Choices"), constMap);
        var getChoiceValKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "GetChoiceValue"), constMap);
        var choicesOfKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "ChoicesOf"), constMap);
        var saveChoiceValKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "SaveChoiceValues"), constMap);
        foreach (var c in ExperimentalOptionPage.Choices)
        {
            if (c.IsDynamicString)
            {
                if (!getChoiceValKeys.Contains(c.Key)) rwFailures.Add($"dynamic-string choice '{c.Key}' missing from ExperimentalOptions.GetChoiceValue");
                if (!choicesOfKeys.Contains(c.Key)) rwFailures.Add($"dynamic-string choice '{c.Key}' missing from ExperimentalOptions.ChoicesOf");
                if (!saveChoiceValKeys.Contains(c.Key)) rwFailures.Add($"dynamic-string choice '{c.Key}' missing from ExperimentalOptions.SaveChoiceValues");
            }
            else
            {
                if (!getChoiceKeys.Contains(c.Key)) rwFailures.Add($"choice '{c.Key}' missing from ExperimentalOptions.GetChoice");
                if (!saveChoiceKeys.Contains(c.Key)) rwFailures.Add($"choice '{c.Key}' missing from ExperimentalOptions.SaveChoices");
                if (c.IsDynamicInt && !dynChoicesKeys.Contains(c.Key))
                    rwFailures.Add($"dynamic-int choice '{c.Key}' missing from ExperimentalOptions.Choices");
            }
        }

        var actionKeys = ExtractSwitchOrIfKeys(MethodText(expMethods, "InvokeAction"), constMap);
        foreach (var a in ExperimentalOptionPage.AllActions)
            if (a.Key != ExperimentalOptionPage.PadKeysAction   // the dialog opens the pad key page itself (GameOptionDialog OnOwnAction)
                && !actionKeys.Contains(a.Key)) rwFailures.Add($"action '{a.Key}' missing from ExperimentalOptions.InvokeAction");

        Assert.That(rwFailures, Is.Empty,
            "ExperimentalOptions read/write handler mismatches:\n  " + string.Join("\n  ", rwFailures));
    }

    [Test]
    public void EveryOptionHasValidDefaultAndIsListedOnExactlyOneTab()
    {
        // 1. Every OwnOptionTab enum value is in ExperimentalOptionPage.AllTabs (and vice versa, no duplicates).
        var enumTabs = Enum.GetValues<OwnOptionTab>();
        Assert.That(ExperimentalOptionPage.AllTabs.Distinct().Count(), Is.EqualTo(ExperimentalOptionPage.AllTabs.Length),
            "AllTabs must not contain duplicates");
        Assert.That(ExperimentalOptionPage.AllTabs, Is.EquivalentTo(enumTabs),
            "AllTabs must cover every OwnOptionTab enum value");

        // 2. No duplicate (Tab, Header) in PageSections; every secondary section attaches to a declared (Tab, Header).
        var pageSectionKeys = new HashSet<(OwnOptionTab, string)>();
        foreach (var s in ExperimentalOptionPage.PageSections)
        {
            Assert.That(s.Header, Is.Not.Null.And.Not.Empty, $"section header on {s.Tab} must be non-empty");
            Assert.That(pageSectionKeys.Add((s.Tab, s.Header)), Is.True,
                $"duplicate section ({s.Tab}, \"{s.Header}\") in PageSections");
        }
        foreach (var s in ExperimentalOptionPage.SectionSliders)
            Assert.That(pageSectionKeys.Contains((s.Tab, s.Header)), Is.True,
                $"SectionSliders ({s.Tab}, \"{s.Header}\") has no matching PageSections entry and would never render");
        foreach (var s in ExperimentalOptionPage.ChoiceSections)
            Assert.That(pageSectionKeys.Contains((s.Tab, s.Header)), Is.True,
                $"ChoiceSections ({s.Tab}, \"{s.Header}\") has no matching PageSections entry and would never render");
        foreach (var s in ExperimentalOptionPage.ActionSections)
            Assert.That(pageSectionKeys.Contains((s.Tab, s.Header)), Is.True,
                $"ActionSections ({s.Tab}, \"{s.Header}\") has no matching PageSections entry and would never render");

        // 3. Every key across all tables is unique, has a unique non-empty control name, and non-empty label/note.
        var seenKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenControls = new Dictionary<string, string>(StringComparer.Ordinal);
        void Register(string key, string control, string label, string note, OwnOptionTab tab, string kind)
        {
            Assert.That(key, Is.Not.Null.And.Not.Empty, $"{tab}/{kind}: key must be non-empty");
            Assert.That(control, Is.Not.Null.And.Not.Empty, $"{tab}/{kind} '{key}': control must be non-empty");
            Assert.That(label, Is.Not.Null.And.Not.Empty, $"{tab}/{kind} '{key}': label must be non-empty");
            Assert.That(note, Is.Not.Null.And.Not.Empty, $"{tab}/{kind} '{key}': note must be non-empty");
            Assert.That(seenKeys.TryAdd(key, $"{tab}/{kind}"), Is.True,
                $"duplicate option key '{key}' (already in {seenKeys.GetValueOrDefault(key)}, again in {tab}/{kind})");
            Assert.That(seenControls.TryAdd(control, key), Is.True,
                $"duplicate control '{control}' (used by '{seenControls.GetValueOrDefault(control)}' and '{key}')");
        }

        foreach (var s in ExperimentalOptionPage.PageSections)
        {
            foreach (var item in s.Items)
            {
                Assert.That(item.Bool.HasValue ^ item.Int.HasValue, Is.True,
                    $"section ({s.Tab}, \"{s.Header}\") item must be exactly one of Bool or Int");
                if (item.Bool is { } b)
                {
                    Register(b.Key, b.Control, b.Label, b.Note, s.Tab, "bool");
                    Assert.That(ExperimentalOptionPage.DefaultOf(b.Key), Is.EqualTo(b.Default),
                        $"DefaultOf('{b.Key}') must match declared Default");
                }
                else if (item.Int is { } x)
                {
                    Register(x.Key, x.Control, x.Label, x.Note, s.Tab, "int");
                    if (x.CustomControl != null)
                        Assert.That(seenControls.TryAdd(x.CustomControl, x.Key + " (custom)"), Is.True,
                            $"duplicate custom control '{x.CustomControl}' for '{x.Key}'");
                    Assert.That(ExperimentalOptionPage.DefaultInt(x.Key), Is.EqualTo(x.Default),
                        $"DefaultInt('{x.Key}') must match declared Default");
                    if (x.Kind == ExperimentalOptionPage.IntKind.Dropdown)
                    {
                        Assert.That(x.Choices, Is.Not.Null.And.Not.Empty, $"int dropdown '{x.Key}' must declare Choices");
                        int expectedValues = x.CustomControl != null ? x.Choices.Length - 1 : x.Choices.Length;
                        Assert.That(x.ChoiceValues, Is.Not.Null.And.Length.EqualTo(expectedValues),
                            $"int dropdown '{x.Key}' ChoiceValues must match preset Choices length");
                        Assert.That(x.ChoiceValues, Does.Contain(x.Default),
                            $"int dropdown '{x.Key}' default {x.Default} must be one of its ChoiceValues");
                    }
                    else
                    {
                        Assert.That(x.Step, Is.GreaterThan(0), $"int slider '{x.Key}' Step must be > 0");
                        Assert.That(x.Default, Is.InRange(x.Min, x.Max),
                            $"int slider '{x.Key}' default {x.Default} must be in [{x.Min}..{x.Max}]");
                        Assert.That((x.Default - x.Min) % x.Step, Is.Zero,
                            $"int slider '{x.Key}' default {x.Default} must align with Min {x.Min} and Step {x.Step}");
                    }
                }
            }
        }

        foreach (var s in ExperimentalOptionPage.SectionSliders)
        {
            foreach (var sl in s.Sliders)
            {
                Register(sl.Key, sl.Control, sl.Label, sl.Note, s.Tab, "slider");
                Assert.That(ExperimentalOptionPage.DefaultNumber(sl.Key), Is.EqualTo(sl.Default),
                    $"DefaultNumber('{sl.Key}') must match declared Default");
                Assert.That(sl.Step, Is.GreaterThan(0f), $"slider '{sl.Key}' Step must be > 0");
                Assert.That(sl.Default, Is.InRange(sl.Min, sl.Max),
                    $"slider '{sl.Key}' default {sl.Default} must be in [{sl.Min}..{sl.Max}]");
            }
        }

        foreach (var s in ExperimentalOptionPage.ChoiceSections)
        {
            foreach (var c in s.Options)
            {
                Register(c.Key, c.Control, c.Label, c.Note, s.Tab, "choice");
                if (c.IsDynamicString)
                {
                    Assert.That(c.DefaultStringValue, Is.Not.Null.And.Not.Empty,
                        $"dynamic-string choice '{c.Key}' must declare a non-empty DefaultStringValue");
                }
                else if (c.IsDynamicInt)
                {
                    Assert.That(c.DefaultValue, Is.GreaterThanOrEqualTo(-1),
                        $"dynamic-int choice '{c.Key}' must declare a valid DefaultValue");
                }
                else
                {
                    Assert.That(c.Items, Is.Not.Null.And.Not.Empty, $"static choice '{c.Key}' must declare Items");
                    Assert.That(c.DefaultValue, Is.InRange(0, c.Items.Length - 1),
                        $"static choice '{c.Key}' DefaultValue {c.DefaultValue} must be within Items[0..{c.Items.Length - 1}]");
                }
            }
        }

        foreach (var s in ExperimentalOptionPage.ActionSections)
            foreach (var a in s.Items)
                Register(a.Key, a.Control, a.Label, a.Note, s.Tab, "action");

        Assert.That(ExperimentalOptionPage.AllKeys, Is.EquivalentTo(seenKeys.Keys),
            "AllKeys must match the union of all declared option tables");

        // 4. Build an OwnOptionSlice per OwnOptionTab with every option visible and assert every key renders on
        //    exactly one tab (matching TabOf(key)).
        var store = new AllVisibleStore();
        var slices = ExperimentalOptionPage.AllTabs.ToDictionary(t => t, t => new OwnOptionSlice(t, store));
        foreach (string key in ExperimentalOptionPage.AllKeys)
        {
            OwnOptionTab expected = ExperimentalOptionPage.TabOf(key);
            string ctrl = ExperimentalOptionPage.ControlOf(key);
            var shownOnTabs = new List<OwnOptionTab>();
            foreach (var (tab, slice) in slices)
            {
                bool hasRow = slice.Rows.Any(r => r.Name == ctrl
                    && r.Kind is OwnRowKind.Check or OwnRowKind.Choice or OwnRowKind.Slider or OwnRowKind.Button);
                if (hasRow) shownOnTabs.Add(tab);
            }
            Assert.That(shownOnTabs, Is.EqualTo(new[] { expected }),
                $"key '{key}' (control '{ctrl}') must render on exactly one tab ({expected}), found on [{string.Join(", ", shownOnTabs)}]");
        }
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------

    sealed class AllVisibleStore : IExperimentalStore
    {
        public bool Shown(string key) => true;
        public bool Get(string key) => ExperimentalOptionPage.DefaultOf(key);
        public int GetInt(string key) => ExperimentalOptionPage.DefaultInt(key);
        public float GetNumber(string key) => ExperimentalOptionPage.DefaultNumber(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public IReadOnlyList<(string Label, int Index)> Choices(string key) =>
            new[] { ("Primary", -1), ("Display 1", 0) };
        public int GetChoice(string key) => 0;
        public string GetChoiceValue(string key) => "";
        public IReadOnlyList<(string Value, string Label)> ChoicesOf(string key) =>
            new[] { ("default", "Default") };
    }

    sealed record LockBranch(string Name, HashSet<string> Keys, string SourceMethodName, HashSet<string> ValidatedSourceKeys);

    static void CheckReloadClearsFields(
        string entryLabel,
        Dictionary<string, List<string>> methods,
        string entryMethod,
        List<string> fields,
        Dictionary<string, string> keptOnReload)
    {
        string reachable = CollectReachableMethodText(methods, entryMethod);
        var fieldSet = new HashSet<string>(fields, StringComparer.Ordinal);

        var missing = new List<string>();
        var clearedButListedKept = new List<string>();
        foreach (string f in fields)
        {
            bool cleared = Regex.IsMatch(reachable, @"\b" + Regex.Escape(f) + @"\s*=\s*(?:null|-1)\s*;");
            if (keptOnReload.ContainsKey(f))
            {
                if (cleared) clearedButListedKept.Add(f);
                continue;
            }
            if (!cleared) missing.Add(f);
        }

        Assert.That(missing, Is.Empty,
            $"{entryLabel}: cached static fields not cleared to null/-1: " + string.Join(", ", missing));
        Assert.That(clearedButListedKept, Is.Empty,
            $"{entryLabel}: fields listed in KeptOnReload are actually cleared: " + string.Join(", ", clearedButListedKept));
        var stale = keptOnReload.Keys.Where(k => !fieldSet.Contains(k)).ToList();
        Assert.That(stale, Is.Empty, $"{entryLabel}: stale entries in KeptOnReload: " + string.Join(", ", stale));
    }

    static List<LockBranch> ParseLockGuards(
        string lockBody,
        Dictionary<string, List<string>> expMethods,
        Dictionary<string, List<string>> settingsMethods,
        Dictionary<string, string> constMap)
    {
        var branches = new List<LockBranch>();

        // Stop before the SectionOf(key) fallback.
        int sectionPos = lockBody.IndexOf("SectionOf(", StringComparison.Ordinal);
        string prefix = sectionPos >= 0 ? lockBody[..sectionPos] : lockBody;

        // Walk every `if (...)` statement before SectionOf(key).
        int pos = 0;
        while (pos < prefix.Length)
        {
            int idx = IndexOfWord(prefix, "if", pos);
            if (idx < 0) break;
            int openParen = SkipWs(prefix, idx + 2);
            if (openParen >= prefix.Length || prefix[openParen] != '(') { pos = idx + 2; continue; }
            int closeParen = FindMatching(prefix, openParen, '(', ')');
            if (closeParen < 0) break;
            string cond = prefix[(openParen + 1)..closeParen].Trim();
            string stmt = ExtractStatement(prefix, closeParen + 1, out int afterStmt);
            pos = afterStmt;

            // Case 1: direct key comparison (`key == "x"` or `key is "x" or "y"`).
            if (Regex.IsMatch(cond, @"\bkey\s*(?:==|\bis\b)"))
            {
                var keys = ExtractSwitchOrIfKeys(cond, constMap);
                if (keys.Count > 0)
                {
                    var (srcName, srcKeys) = ResolveCalledSourceMethod(stmt, settingsMethods, constMap);
                    branches.Add(new LockBranch($"if ({cond})", keys, srcName, srcKeys));
                }
                continue;
            }

            // Case 2: Settings.<Method>(key) guard (e.g., Settings.IsCombatOption(key), Settings.ReadabilityEnv(key) != null).
            var sm = Regex.Match(cond, @"\bSettings\.(\w+)\s*\(\s*key\s*\)");
            if (sm.Success)
            {
                string predName = sm.Groups[1].Value;
                if (settingsMethods.TryGetValue(predName, out var predBodies))
                {
                    string predText = string.Join("\n", predBodies);
                    var keys = predName.StartsWith("Is", StringComparison.Ordinal)
                        ? ExtractSwitchOrIfKeys(predText, constMap)
                        : ExtractNonNullSwitchKeys(predText, constMap);
                    var (srcName, srcKeys) = ResolveCalledSourceMethod(stmt, settingsMethods, constMap);
                    branches.Add(new LockBranch($"Settings.{predName}(key)", keys, srcName, srcKeys));
                }
                continue;
            }

            // Case 3: Local helper predicate (`IsAccessibilityKey(key)`, `IsChatKey(key)`, etc.).
            var lm = Regex.Match(cond, @"^(\w+)\s*\(\s*key\s*\)$");
            if (lm.Success && expMethods.TryGetValue(lm.Groups[1].Value, out var localBodies))
            {
                string helperName = lm.Groups[1].Value;
                string helperText = string.Join("\n", localBodies);
                HashSet<string> keys;
                var deleg = Regex.Match(helperText, @"\bSettings\.(\w+)\s*\(\s*key\s*\)");
                if (deleg.Success && settingsMethods.TryGetValue(deleg.Groups[1].Value, out var delegBodies))
                {
                    string dt = string.Join("\n", delegBodies);
                    keys = deleg.Groups[1].Value.StartsWith("Is", StringComparison.Ordinal)
                        ? ExtractSwitchOrIfKeys(dt, constMap)
                        : ExtractNonNullSwitchKeys(dt, constMap);
                }
                else
                {
                    keys = ExtractSwitchOrIfKeys(helperText, constMap);
                }
                var (srcName, srcKeys) = ResolveCalledSourceMethod(stmt, settingsMethods, constMap);
                branches.Add(new LockBranch($"{helperName}(key)", keys, srcName, srcKeys));
            }
        }

        return branches;
    }

    // If a Lock branch calls Settings.SourceOf<X>(key) (taking key as argument), find which keys SourceOf<X> accepts
    // without hitting its throwing default arm. Parameterless SourceOf<X>() cannot throw on unknown key.
    static (string Name, HashSet<string> Keys) ResolveCalledSourceMethod(
        string branchStmt,
        Dictionary<string, List<string>> settingsMethods,
        Dictionary<string, string> constMap)
    {
        var call = Regex.Match(branchStmt, @"\bSettings\.(SourceOf\w+)\s*\(\s*key\s*\)");
        if (!call.Success) return (null, null);
        string srcName = call.Groups[1].Value;
        if (!settingsMethods.TryGetValue(srcName, out var bodies))
            return (srcName, new HashSet<string>(StringComparer.Ordinal));
        string body = string.Join("\n", bodies);

        // SourceOf*(key) either requires a helper (e.g. `XxxEnv(key) ?? throw`, `if (!IsXxx(key)) throw`,
        // or `DiscordCfgKey(key)` used unconditionally) or switches directly on key. Optional `env != null`
        // lookups (like CombatOptionEnv inside SourceOfCombatOption) do not reject keys without an env var.
        var accepted = new HashSet<string>(StringComparer.Ordinal);
        bool constrained = false;

        foreach (Match dm in Regex.Matches(body, @"\b(\w+Env)\s*\(\s*key\s*\)\s*\?\?\s*throw\b"))
        {
            string helper = dm.Groups[1].Value;
            if (!settingsMethods.TryGetValue(helper, out var hb)) continue;
            var hk = ExtractNonNullSwitchKeys(string.Join("\n", hb), constMap);
            if (!constrained) { accepted.UnionWith(hk); constrained = true; }
            else accepted.IntersectWith(hk);
        }
        foreach (Match dm in Regex.Matches(body, @"\b(\w+CfgKey)\s*\(\s*key\s*\)"))
        {
            string helper = dm.Groups[1].Value;
            if (!settingsMethods.TryGetValue(helper, out var hb)) continue;
            var hk = ExtractNonNullSwitchKeys(string.Join("\n", hb), constMap);
            if (!constrained) { accepted.UnionWith(hk); constrained = true; }
            else accepted.IntersectWith(hk);
        }
        foreach (Match im in Regex.Matches(body, @"\b(Is\w+)\s*\(\s*key\s*\)"))
        {
            string helper = im.Groups[1].Value;
            if (!settingsMethods.TryGetValue(helper, out var hb)) continue;
            var hk = ExtractSwitchOrIfKeys(string.Join("\n", hb), constMap);
            if (!constrained) { accepted.UnionWith(hk); constrained = true; }
            else accepted.IntersectWith(hk);
        }
        if (!constrained && Regex.IsMatch(body, @"\bkey\s+switch\b"))
        {
            accepted.UnionWith(ExtractSwitchOrIfKeys(body, constMap));
            constrained = true;
        }
        return constrained ? (srcName, accepted) : (null, null);
    }

    static (HashSet<string> ExactKeys, List<string> Prefixes) ExtractNonRenderSectionMatchers(
        string sectionBody, Dictionary<string, string> constMap)
    {
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var prefixes = new List<string>();
        int sw = sectionBody.IndexOf("switch", StringComparison.Ordinal);
        if (sw < 0) return (exact, prefixes);
        int open = sectionBody.IndexOf('{', sw);
        int close = FindMatching(sectionBody, open, '{', '}');
        if (open < 0 || close < 0) return (exact, prefixes);
        string inner = sectionBody[(open + 1)..close];

        foreach (string arm in SplitTopLevel(inner, ','))
        {
            int arrow = arm.IndexOf("=>", StringComparison.Ordinal);
            if (arrow < 0) continue;
            string lhs = arm[..arrow].Trim();
            string rhs = arm[(arrow + 2)..].Trim();
            if (lhs == "_" || rhs == "\"render\"") continue;

            foreach (Match pm in Regex.Matches(lhs, @"StartsWith\s*\(\s*""([^""]+)"""))
                prefixes.Add(pm.Groups[1].Value);
            foreach (string k in ExtractKeyExpressions(lhs, constMap))
                exact.Add(k);
        }
        return (exact, prefixes);
    }

    static HashSet<string> ExtractNonNullSwitchKeys(string methodBody, Dictionary<string, string> constMap)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        int sw = methodBody.IndexOf("switch", StringComparison.Ordinal);
        if (sw < 0) return keys;
        int open = methodBody.IndexOf('{', sw);
        int close = FindMatching(methodBody, open, '{', '}');
        if (open < 0 || close < 0) return keys;
        string inner = methodBody[(open + 1)..close];

        foreach (string arm in SplitTopLevel(inner, ','))
        {
            int arrow = arm.IndexOf("=>", StringComparison.Ordinal);
            if (arrow < 0) continue;
            string lhs = arm[..arrow].Trim();
            string rhs = arm[(arrow + 2)..].Trim();
            if (lhs == "_" || rhs == "null") continue;
            foreach (string k in ExtractKeyExpressions(lhs, constMap))
                keys.Add(k);
        }
        return keys;
    }

    static HashSet<string> ExtractSwitchOrIfKeys(string code, Dictionary<string, string> constMap)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);

        // `case <expr>:`
        foreach (Match m in Regex.Matches(code, @"\bcase\s+([^:]+):"))
            foreach (string k in ExtractKeyExpressions(m.Groups[1].Value, constMap))
                keys.Add(k);

        // `key == <expr>` / `<expr> == key`
        foreach (Match m in Regex.Matches(code, @"\bkey\s*==\s*(""[^""]+""|[A-Za-z_][\w.]*)"))
            foreach (string k in ExtractKeyExpressions(m.Groups[1].Value, constMap))
                keys.Add(k);
        foreach (Match m in Regex.Matches(code, @"(""[^""]+""|[A-Za-z_][\w.]*)\s*==\s*key\b"))
            foreach (string k in ExtractKeyExpressions(m.Groups[1].Value, constMap))
                keys.Add(k);

        // `key is <pattern>` (stops at `&&`, `||`, `)`, `;`, `{`, `?`, `=>`)
        foreach (Match m in Regex.Matches(code, @"\bkey\s+is\s+([^&|);{?]+?)(?=(?:\&\&|\|\||\)|;|\{|\?|=>|$))"))
            foreach (string k in ExtractKeyExpressions(m.Groups[1].Value, constMap))
                keys.Add(k);

        // `key switch { <lhs> => <rhs>, ... }`
        foreach (Match m in Regex.Matches(code, @"\bkey\s+switch\s*\{"))
        {
            int open = m.Index + m.Length - 1;
            int close = FindMatching(code, open, '{', '}');
            if (close < 0) continue;
            foreach (string arm in SplitTopLevel(code[(open + 1)..close], ','))
            {
                int arrow = arm.IndexOf("=>", StringComparison.Ordinal);
                if (arrow < 0) continue;
                string lhs = arm[..arrow].Trim();
                if (lhs == "_") continue;
                foreach (string k in ExtractKeyExpressions(lhs, constMap))
                    keys.Add(k);
            }
        }

        return keys;
    }

    static IEnumerable<string> ExtractKeyExpressions(string expr, Dictionary<string, string> constMap)
    {
        foreach (Match m in Regex.Matches(expr, @"""([^""]+)"""))
            yield return m.Groups[1].Value;
        foreach (Match m in Regex.Matches(expr, @"\b([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+)\b"))
        {
            string sym = m.Groups[1].Value;
            if (constMap.TryGetValue(sym, out string val)) yield return val;
        }
    }

    static Dictionary<string, string> BuildFormatStringConstants()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in typeof(ExperimentalOptionPage).Assembly.GetTypes())
        {
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!f.IsLiteral || f.FieldType != typeof(string)) continue;
                if (f.GetRawConstantValue() is not string val) continue;
                map[$"{t.Name}.{f.Name}"] = val;
                if (t.FullName != null) map[$"{t.FullName.Replace('+', '.')}.{f.Name}"] = val;
            }
        }
        return map;
    }

    // Walks class-scope static field declarations (handles nullable, sentinel `= -1`, multi-declarator lines,
    // braced initializers `= new() { ... };`, and `#if` directives). Excludes const, readonly, event, properties, methods.
    static List<string> ExtractStaticFields(string sourceNoComments, string className)
    {
        string body = ExtractClassBody(sourceNoComments, className);
        var fields = new List<string>();
        var stmt = new StringBuilder();
        int depth = 0, paren = 0;
        bool inStr = false, inChar = false, verbatim = false;

        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (inStr)
            {
                if (depth == 0) stmt.Append(c);
                if (verbatim)
                {
                    if (c == '"')
                    {
                        if (i + 1 < body.Length && body[i + 1] == '"') { i++; if (depth == 0) stmt.Append('"'); }
                        else { inStr = false; verbatim = false; }
                    }
                }
                else
                {
                    if (c == '\\' && i + 1 < body.Length) { i++; if (depth == 0) stmt.Append(body[i]); }
                    else if (c == '"') inStr = false;
                }
                continue;
            }
            if (inChar)
            {
                if (depth == 0) stmt.Append(c);
                if (c == '\\' && i + 1 < body.Length) { i++; if (depth == 0) stmt.Append(body[i]); }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '#' && (i == 0 || body[i - 1] == '\n'))
            {
                while (i < body.Length && body[i] != '\n') i++;
                continue;
            }
            if (c == '@' && i + 1 < body.Length && body[i + 1] == '"')
            {
                inStr = true; verbatim = true;
                if (depth == 0) stmt.Append("@\"");
                i++;
                continue;
            }
            if (c == '"') { inStr = true; if (depth == 0) stmt.Append(c); continue; }
            if (c == '\'') { inChar = true; if (depth == 0) stmt.Append(c); continue; }

            if (c == '(') { paren++; if (depth == 0) stmt.Append(c); continue; }
            if (c == ')') { if (paren > 0) paren--; if (depth == 0) stmt.Append(c); continue; }

            if (c == '{')
            {
                if (depth == 0)
                {
                    // If '=' already appeared at depth 0, this is a field initializer (`= new() { ... };`); keep accumulating.
                    // Otherwise it's a method/property/nested-type block: discard the header.
                    if (stmt.ToString().IndexOf('=') < 0) stmt.Clear();
                }
                depth++;
                continue;
            }
            if (c == '}')
            {
                if (depth > 0) depth--;
                continue;
            }
            if (depth > 0) continue;

            if (c == ';' && paren == 0)
            {
                TryAddStaticFieldStatement(stmt.ToString(), fields);
                stmt.Clear();
                continue;
            }
            stmt.Append(c);
        }
        return fields;
    }

    static void TryAddStaticFieldStatement(string raw, List<string> fields)
    {
        // Strip leading attributes `[...]` if any.
        string s = Regex.Replace(raw.Trim(), @"^(\[[^\]]*\]\s*)+", "").Trim();
        if (s.Length == 0) return;
        // Must declare `static`, never `const`, `readonly`, `event`, `delegate`, `class`, `enum`, `struct`, `record`, `=>`.
        if (!Regex.IsMatch(s, @"\bstatic\b")) return;
        if (Regex.IsMatch(s, @"\b(const|readonly|event|delegate|class|enum|struct|record)\b")) return;
        if (s.Contains("=>", StringComparison.Ordinal)) return;
        // Split before first '=' to check for method parameter list `(`.
        int eq = s.IndexOf('=');
        string head = eq >= 0 ? s[..eq] : s;
        if (head.Contains('(')) return;

        // Match: [modifiers] <type> <declarator1> [, <declarator2> ...]
        var m = Regex.Match(s,
            @"^(?:(?:public|private|internal|protected|static|volatile|new|unsafe)\s+)+([A-Za-z_][\w.<>,\[\]\s?]*?)\s+([A-Za-z_]\w*(?:\s*=\s*[^,]+)?(?:\s*,\s*[A-Za-z_]\w*(?:\s*=\s*[^,]+)?)*)$");
        if (!m.Success) return;
        foreach (string decl in SplitTopLevel(m.Groups[2].Value, ','))
        {
            string name = decl.Split('=')[0].Trim();
            if (Regex.IsMatch(name, @"^[A-Za-z_]\w*$")) fields.Add(name);
        }
    }

    static Dictionary<string, List<string>> ExtractMethods(string sourceNoComments, string className)
    {
        string body = ExtractClassBody(sourceNoComments, className);
        var methods = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        int depth = 0, i = 0;
        while (i < body.Length)
        {
            if (body[i] == '{') { depth++; i++; continue; }
            if (body[i] == '}') { if (depth > 0) depth--; i++; continue; }
            if (depth != 0) { i++; continue; }

            // At class top-level, scan for method header: `<modifiers/returnType> <Name>(<params>)` followed by `{` or `=>`.
            var m = Regex.Match(body[i..],
                @"^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|internal|protected|static|override|virtual|async|sealed|new|unsafe|extern)\s+)*[\w.<>\[\]\s?,()]+\s+([A-Za-z_]\w*)(?:<[^>]+>)?\s*\(");
            if (!m.Success)
            {
                int nl = body.IndexOf('\n', i);
                i = nl < 0 ? body.Length : nl + 1;
                continue;
            }
            string name = m.Groups[1].Value;
            int openParen = i + m.Length - 1;
            int closeParen = FindMatching(body, openParen, '(', ')');
            if (closeParen < 0) break;
            int next = SkipWs(body, closeParen + 1);
            // Skip optional generic `where ...` constraints.
            while (next < body.Length && body.AsSpan(next).StartsWith("where ", StringComparison.Ordinal))
            {
                int braceOrArrow = body.IndexOfAny(new[] { '{', '=' }, next);
                if (braceOrArrow < 0) break;
                next = braceOrArrow;
            }
            if (next < body.Length && body[next] == '{')
            {
                int end = FindMatching(body, next, '{', '}');
                if (end < 0) break;
                AddMethod(methods, name, body[next..(end + 1)]);
                i = end + 1;
                continue;
            }
            if (next + 1 < body.Length && body[next] == '=' && body[next + 1] == '>')
            {
                int semi = FindStatementEnd(body, next + 2);
                if (semi < 0) break;
                AddMethod(methods, name, body[next..(semi + 1)]);
                i = semi + 1;
                continue;
            }
            int skip = body.IndexOf('\n', i);
            i = skip < 0 ? body.Length : skip + 1;
        }
        return methods;
    }

    static void AddMethod(Dictionary<string, List<string>> methods, string name, string body)
    {
        if (!methods.TryGetValue(name, out var list)) methods[name] = list = new();
        list.Add(body);
    }

    static string MethodText(Dictionary<string, List<string>> methods, string name)
    {
        Assert.That(methods.TryGetValue(name, out var bodies), Is.True, $"method {name} must exist");
        return string.Join("\n", bodies);
    }

    static string CollectReachableMethodText(Dictionary<string, List<string>> methods, string start)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(start);
        var sb = new StringBuilder();
        while (queue.Count > 0)
        {
            string name = queue.Dequeue();
            if (!visited.Add(name) || !methods.TryGetValue(name, out var list)) continue;
            foreach (string body in list)
            {
                sb.AppendLine(body);
                foreach (Match c in Regex.Matches(body, @"\b([A-Za-z_]\w*)\s*\("))
                    if (methods.ContainsKey(c.Groups[1].Value)) queue.Enqueue(c.Groups[1].Value);
            }
        }
        return sb.ToString();
    }

    static string ExtractClassBody(string sourceNoComments, string className)
    {
        var m = Regex.Match(sourceNoComments, @"\bclass\s+" + Regex.Escape(className) + @"\b[^{]*\{");
        Assert.That(m.Success, Is.True, $"class {className} not found");
        int open = m.Index + m.Length - 1;
        int close = FindMatching(sourceNoComments, open, '{', '}');
        Assert.That(close, Is.GreaterThan(open), $"unterminated class {className}");
        return sourceNoComments[(open + 1)..close];
    }

    static string ExtractStatement(string s, int start, out int after)
    {
        int i = SkipWs(s, start);
        if (i < s.Length && s[i] == '{')
        {
            int end = FindMatching(s, i, '{', '}');
            after = end >= 0 ? end + 1 : s.Length;
            return s[i..after];
        }
        int semi = FindStatementEnd(s, i);
        after = semi >= 0 ? semi + 1 : s.Length;
        return s[i..after];
    }

    static int FindStatementEnd(string s, int start)
    {
        int brace = 0, paren = 0;
        bool inStr = false, inChar = false;
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
            if (inChar) { if (c == '\\') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == ';' && brace == 0 && paren == 0) return i;
        }
        return -1;
    }

    static int FindMatching(string s, int openIdx, char openChar, char closeChar)
    {
        int depth = 0;
        bool inStr = false, inChar = false, verbatim = false;
        for (int i = openIdx; i < s.Length; i++)
        {
            char c = s[i];
            if (inStr)
            {
                if (verbatim)
                {
                    if (c == '"') { if (i + 1 < s.Length && s[i + 1] == '"') i++; else { inStr = false; verbatim = false; } }
                }
                else
                {
                    if (c == '\\') i++;
                    else if (c == '"') inStr = false;
                }
                continue;
            }
            if (inChar) { if (c == '\\') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '@' && i + 1 < s.Length && s[i + 1] == '"') { inStr = true; verbatim = true; i++; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            if (c == openChar) depth++;
            else if (c == closeChar && --depth == 0) return i;
        }
        return -1;
    }

    static List<string> SplitTopLevel(string s, char sep)
    {
        var parts = new List<string>();
        int start = 0, paren = 0, brace = 0, bracket = 0;
        bool inStr = false, inChar = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
            if (inChar) { if (c == '\\') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == sep && paren == 0 && brace == 0 && bracket == 0)
            {
                parts.Add(s[start..i]);
                start = i + 1;
            }
        }
        if (start < s.Length) parts.Add(s[start..]);
        return parts;
    }

    static int SkipWs(string s, int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        return i;
    }

    static int IndexOfWord(string s, string word, int start)
    {
        for (int i = start; (i = s.IndexOf(word, i, StringComparison.Ordinal)) >= 0; i += word.Length)
        {
            bool leftOk = i == 0 || !(char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == '_');
            int end = i + word.Length;
            bool rightOk = end >= s.Length || !(char.IsLetterOrDigit(s[end]) || s[end] == '_');
            if (leftOk && rightOk) return i;
        }
        return -1;
    }

    static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        int n = src.Length;
        bool inStr = false, inChar = false, verbatim = false;
        for (int i = 0; i < n; i++)
        {
            char c = src[i];
            if (inStr)
            {
                sb.Append(c);
                if (verbatim)
                {
                    if (c == '"')
                    {
                        if (i + 1 < n && src[i + 1] == '"') { sb.Append('"'); i++; }
                        else { inStr = false; verbatim = false; }
                    }
                }
                else
                {
                    if (c == '\\' && i + 1 < n) { sb.Append(src[++i]); }
                    else if (c == '"') inStr = false;
                }
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < n) sb.Append(src[++i]);
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '@' && i + 1 < n && src[i + 1] == '"') { inStr = true; verbatim = true; sb.Append("@\""); i++; continue; }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            if (c == '/' && i + 1 < n && src[i + 1] == '/')
            {
                i += 2;
                while (i < n && src[i] != '\n') i++;
                if (i < n) sb.Append('\n');
                continue;
            }
            if (c == '/' && i + 1 < n && src[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/'))
                {
                    if (src[i] == '\n') sb.Append('\n');
                    i++;
                }
                i++;
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    static string FindGameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
