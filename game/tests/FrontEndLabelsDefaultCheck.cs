using System.Collections.Generic;
using Godot;
using Ms2.Formats.Options;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/front_end_labels_default.tscn), meant for GMS2 data (MS2_DATA a GMS2 data set): "Show
/// button labels" in the options dialog of the login scene and character select (<see cref="FrontEndOptions"/>, no HUD) takes its default
/// from the data set as the HUD does (feature MainMenuText, off in GMS2 data): with no [ui] menu_button_labels stored the row
/// reads off, choosing on stores the key, and Reset (the row's default) erases it again. With a default of on there, the
/// choice of on was dropped (not stored) and the HUD then showed no captions. On KMS data the same holds the other way
/// round (default on, off stored, Reset erases), so the check passes on either data set.
/// user://settings.cfg is put back byte for byte at the end (or removed when there was none).
/// Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class FrontEndLabelsDefaultCheck : Node
{
    const string Key = "menu_button_labels";
    readonly List<string> fails = new();

    void Check(bool ok, string what)
    {
        if (ok) GD.Print("front end labels default: ok - " + what);
        else fails.Add(what);
    }

    static string OnOff(bool on) => on ? "on" : "off";

    static bool? Stored()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(Settings.UserConfig) != Error.Ok || !cfg.HasSectionKey("ui", Key)) return null;
        return (bool)cfg.GetValue("ui", Key);
    }

    public override void _Ready()
    {
        string path = ProjectSettings.GlobalizePath(Settings.UserConfig);
        byte[] before = System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;
        try
        {
            var cfg = new ConfigFile();
            cfg.Load(Settings.UserConfig);
            if (cfg.HasSectionKey("ui", Key)) cfg.EraseSectionKey("ui", Key);
            cfg.Save(Settings.UserConfig);
            Settings.ReloadFromDisk();

            var assets = UiAssets.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir));
            // GMS2 data (MainMenuText off) is the case this guards; on KMS data (on) the same rules hold the other way round
            bool shows = ExperimentalOptions.MenuButtonLabelsShownBy(assets.Packs);
            string data = shows ? "the KMS data set (MainMenuText on)" : "the GMS2 data set (MainMenuText off)";
            GD.Print($"front end labels default: {Settings.DataDir}: {data}");
            foreach (var (scene, id) in new[] { ("login", GameFlow.SceneIdFor(GameFlow.State.Login)), ("character select", GameFlow.SceneIdFor(GameFlow.State.Lobby)) })
            {
                var front = new FrontEndOptions(assets, id);
                var store = front.Experimental;
                Check(store.Get(Key) == shows, $"{scene}: no stored choice reads {OnOff(shows)}, as {data} shows");
                Check(store.DefaultOf(Key) == shows, $"{scene}: the row's default (Reset) is {OnOff(shows)}");
                store.Save(new[] { new KeyValuePair<string, bool>(Key, !shows) });
                Check(Stored() == !shows, $"{scene}: choosing {OnOff(!shows)} stores [ui] {Key} = {!shows} (stored: {Stored()?.ToString() ?? "none"})");
                Check(store.Get(Key) == !shows, $"{scene}: the row reads {OnOff(!shows)} after OK");
                store.Save(new[] { new KeyValuePair<string, bool>(Key, store.DefaultOf(Key)) });
                Check(Stored() == null, $"{scene}: Reset erases [ui] {Key} (stored: {Stored()?.ToString() ?? "none"})");
                Check(store.Get(Key) == shows, $"{scene}: the row reads {OnOff(shows)} after Reset");
                front.Free();
            }
        }
        catch (System.Exception e)
        {
            fails.Add("threw " + e);
        }
        finally
        {
            if (before != null) System.IO.File.WriteAllBytes(path, before);
            else if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            Settings.ReloadFromDisk();
        }
        foreach (var f in fails) GD.PrintErr("front end labels default: FAIL - " + f);
        GD.Print($"front end labels default: {(fails.Count == 0 ? "ok" : "FAIL")}, {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
