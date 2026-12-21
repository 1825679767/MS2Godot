using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/option_store.tscn): exercises the real <see cref="ExperimentalOptions"/> store (not a
/// mock) and <see cref="Settings.ReloadFromDisk"/> without game data.
/// 1. Instantiates <see cref="ExperimentalOptions"/> and loads an <see cref="OwnOptionSlice"/> for every
///    <see cref="OwnOptionTab"/>, asserting every key resolves <c>Shown</c>, <c>Lock</c>, and its typed getter without
///    throwing (catching missing <c>Lock</c> / <c>Settings.SourceOf*</c> branches before a tab opens).
/// 2. Reflects over every mutable static cache field on <see cref="Settings"/> (excluding the documented intentionally
///    kept fields), populates each with a sentinel value, calls <see cref="Settings.ReloadFromDisk"/>, and asserts every
///    cached field is cleared or reloaded from disk.
/// Quits with 0 on pass, 1 on any failure.
/// </summary>
public partial class OptionStoreCheck : Node
{
    static readonly HashSet<string> KeptOnReload = new(StringComparer.Ordinal)
    {
        "androidFilesDir",   // the OS path is fixed for the process
        "nifXml",
        "pathTracing",
        "nifXmlLoads",
        "discordLargeImageLoads",
        "UseTestNifPaths",
        "TestProjectDir",
        "TestExecutableDir",
        "TestDownloadedNifXml",
    };

    int failures;

    void Fail(string msg)
    {
        failures++;
        GD.Print("option store: FAIL " + msg);
    }

    public override void _Ready()
    {
        // Never touch a live Discord socket if user://settings.cfg has Discord enabled.
        System.Environment.SetEnvironmentVariable("MS2_DISCORD_IPC_PATH",
            System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://"), "no-discord.sock"));

        CheckRealExperimentalOptions();
        CheckHeadphoneSpatialAudioNotes();
        CheckSettingsReloadByReflection();

        GD.Print($"option store: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    void CheckRealExperimentalOptions()
    {
        var store = new ExperimentalOptions
        {
            PathTracingDevice = () => false,
            RayQueryDevice = () => false,
            TtsAvailable = () => false,
            DiscordAppId = () => "",
        };

        int tabsChecked = 0, keysChecked = 0;
        foreach (OwnOptionTab tab in ExperimentalOptionPage.AllTabs)
        {
            tabsChecked++;
            var slice = new OwnOptionSlice(tab, store);
            try { _ = slice.Rows; }
            catch (Exception ex) { Fail($"{tab}: OwnOptionSlice.Rows threw {ex.GetType().Name}: {ex.Message}"); continue; }

            foreach (var o in ExperimentalOptionPage.Options)
            {
                if (ExperimentalOptionPage.TabOf(o.Key) != tab) continue;
                keysChecked++;
                CheckKey(tab, "bool", o.Key, slice, store, () => _ = store.Get(o.Key), () => _ = slice.Value(o.Key));
            }
            foreach (var o in ExperimentalOptionPage.IntOptions)
            {
                if (ExperimentalOptionPage.TabOf(o.Key) != tab) continue;
                keysChecked++;
                CheckKey(tab, "int", o.Key, slice, store, () => _ = store.GetInt(o.Key), () => _ = slice.IntValue(o.Key));
            }
            foreach (var s in ExperimentalOptionPage.Sliders)
            {
                if (ExperimentalOptionPage.TabOf(s.Key) != tab) continue;
                keysChecked++;
                CheckKey(tab, "slider", s.Key, slice, store, () => _ = store.GetNumber(s.Key), () => _ = slice.SliderValue(s.Key));
            }
            foreach (var c in ExperimentalOptionPage.Choices)
            {
                if (ExperimentalOptionPage.TabOf(c.Key) != tab) continue;
                keysChecked++;
                if (c.IsDynamicString)
                {
                    CheckKey(tab, "choice-str", c.Key, slice, store,
                        () => { _ = store.GetChoiceValue(c.Key); _ = store.ChoicesOf(c.Key); },
                        () => _ = slice.ChoiceStringValue(c.Key));
                }
                else
                {
                    CheckKey(tab, "choice", c.Key, slice, store,
                        () => { _ = store.GetChoice(c.Key); if (c.IsDynamicInt) _ = store.Choices(c.Key); },
                        () => _ = slice.ChoiceValue(c.Key));
                }
            }
        }
        GD.Print($"option store: checked {keysChecked} option keys across {tabsChecked} tabs on real ExperimentalOptions");
    }

    /// <summary>The headphone row locks with a note on an engine without patch 0039 and on surround output, and stays
    /// open on a patched engine with stereo output (unless the environment or local.cfg sets it).</summary>
    void CheckHeadphoneSpatialAudioNotes()
    {
        const string key = "headphone_spatial_audio";
        string Note(bool supported, bool stereo) =>
            new ExperimentalOptions { SpatialAudioSupported = () => supported, StereoOutput = () => stereo }.Lock(key);
        if (Settings.SourceOfHeadphoneSpatialAudio() != Settings.Source.Player)
        {
            GD.Print($"option store: headphone notes skipped (row set by {Settings.SourceOfHeadphoneSpatialAudio()})");
            return;
        }
        void Expect(bool supported, bool stereo, string want)
        {
            string got = Note(supported, stereo);
            if (got != want) Fail($"{key} Lock(supported {supported}, stereo {stereo}) = \"{got}\", want \"{want}\"");
        }
        Expect(false, true, ExperimentalOptions.SpatialAudioUnsupportedNote);
        Expect(false, false, ExperimentalOptions.SpatialAudioUnsupportedNote);
        Expect(true, false, ExperimentalOptions.SpatialAudioStereoOnlyNote);
        Expect(true, true, null);
        if (SoundBuses.SpatialAudioSupported != OS.HasFeature("headphone_spatial_audio"))
            Fail("SoundBuses.SpatialAudioSupported does not follow the engine's headphone_spatial_audio feature tag");
        GD.Print($"option store: headphone notes checked (this engine: supported {SoundBuses.SpatialAudioSupported})");
    }

    void CheckKey(OwnOptionTab tab, string kind, string key, OwnOptionSlice slice, ExperimentalOptions store,
        Action directGet, Action sliceGet)
    {
        try { _ = store.Shown(key); }
        catch (Exception ex) { Fail($"{tab}/{kind} '{key}': Shown threw {ex.GetType().Name}: {ex.Message}"); }

        try { _ = store.Lock(key); }
        catch (Exception ex) { Fail($"{tab}/{kind} '{key}': Lock threw {ex.GetType().Name}: {ex.Message}"); }

        try { directGet(); }
        catch (Exception ex) { Fail($"{tab}/{kind} '{key}': Get threw {ex.GetType().Name}: {ex.Message}"); }

        if (slice.Has(key))
        {
            try { _ = slice.LockOf(key); sliceGet(); }
            catch (Exception ex) { Fail($"{tab}/{kind} '{key}': OwnOptionSlice load threw {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    void CheckSettingsReloadByReflection()
    {
        // Trigger a clean initial reload so any disk-backed defaults are loaded first, then populate every cached
        // field with a distinct sentinel value and verify ReloadFromDisk clears or reloads every single one.
        Settings.ReloadFromDisk();

        var injected = new List<(FieldInfo Field, object Sentinel)>();
        var flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var f in typeof(Settings).GetFields(flags))
        {
            if (f.IsLiteral || f.IsInitOnly) continue;
            if (f.Name.Contains("k__BackingField", StringComparison.Ordinal)) continue;
            if (typeof(Delegate).IsAssignableFrom(f.FieldType)) continue;
            if (KeptOnReload.Contains(f.Name)) continue;

            object current = f.GetValue(null);
            if (!TryMakeSentinel(f.FieldType, current, out object sentinel))
            {
                Fail($"Settings.{f.Name} ({f.FieldType.Name}): unhandled cache field type in reflection check");
                continue;
            }
            f.SetValue(null, sentinel);
            injected.Add((f, sentinel));
        }

        if (injected.Count < 75)
            Fail($"Settings reflection check found only {injected.Count} cached fields (expected >= 75)");

        Settings.ReloadFromDisk();

        int stillStale = 0;
        foreach (var (f, sentinel) in injected)
        {
            object after = f.GetValue(null);
            if (Equals(after, sentinel))
            {
                stillStale++;
                Fail($"Settings.{f.Name} still holds injected sentinel ({sentinel}) after Settings.ReloadFromDisk()");
            }
        }
        GD.Print($"option store: Settings.ReloadFromDisk checked {injected.Count} cached fields via reflection ({stillStale} stale)");
    }

    static bool TryMakeSentinel(Type t, object current, out object sentinel)
    {
        Type inner = Nullable.GetUnderlyingType(t);
        if (inner == typeof(bool))
        {
            sentinel = current is bool b ? !b : true;
            return true;
        }
        if (inner == typeof(int) || t == typeof(int))
        {
            int cur = current is int n ? n : -1;
            sentinel = cur == 7777 ? 7778 : 7777;
            return true;
        }
        if (inner == typeof(float) || t == typeof(float))
        {
            float cur = current is float v ? v : -1f;
            sentinel = MathF.Abs(cur - 7777f) < 0.5f ? 7778f : 7777f;
            return true;
        }
        if (inner != null && inner.IsEnum)
        {
            var vals = Enum.GetValues(inner);
            foreach (object v in vals)
                if (!Equals(v, current)) { sentinel = v; return true; }
            sentinel = vals.GetValue(0);
            return true;
        }
        if (t == typeof(string))
        {
            sentinel = "__reload_sentinel__";
            return true;
        }
        sentinel = null;
        return false;
    }
}
