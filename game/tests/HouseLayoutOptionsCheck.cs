using System;
using System.IO;
using Godot;
using Ms2.Avm2;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// The house layout buttons in the options (res://tests/house_layout_options.tscn): in-game Options, Game -> Interface,
/// scrolled to the end, shows Export / Import house layout and Clear plan under Housing; Experimental has none of them.
/// MS2_SHOT_DIR: house-options-WxH.png of the Interface page.
/// </summary>
public partial class HouseLayoutOptionsCheck : Node
{
    static readonly string[] Buttons = { "m_exportHouseLayout", "m_importHouseLayout", "m_clearHouseLayout" };
    int failures;

    void Fail(string msg) { failures++; GD.Print("house layout options: FAIL " + msg); }
    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override async void _Ready()
    {
        ScreenMode.UseWindowPixels(GetWindow());   // the HUD lays out in window pixels, so 1920x1080 shows the dialog at its size
        CharacterFolder.Shot = new CharacterFolder(1001, 2002);
        var assets = UiAssets.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir));
        var opts = new FrontEndOptions(assets, 0);
        AddChild(opts);
        opts.Open();
        for (int i = 0; i < 300 && !(opts.IsOpen && opts.Host.Movie?.Host?.Entity != null); i++) await Frames(1);
        if (!(opts.IsOpen && opts.Host.Movie?.Host?.Entity != null)) { Done("in-game Options did not open"); return; }
        await Frames(10);
        var host = opts.Host.Movie.Host;
        var entity = host.Entity;
        host.Set(host.Get(entity, "m_category"), "selectedIndex", 1);   // Game -> Interface
        host.Invoke(entity, "onCategory", (object)null);
        await Frames(15);
        var sb = host.Get(entity, "m_scrollBar");
        if (!Rt.IsNullish(sb)) host.Set(sb, "position", 10000.0);
        await Frames(10);
        foreach (var b in Buttons)
            if (Rt.IsNullish(host.Invoke(entity, "getTabChild", b, -1))) Fail($"Interface: {b} missing");
        string dir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");
        if (!string.IsNullOrEmpty(dir))
        {
            DirAccess.MakeDirRecursiveAbsolute(dir);
            using var image = GetViewport().GetTexture().GetImage();
            string path = Path.Combine(dir, $"house-options-{image.GetWidth()}x{image.GetHeight()}.png");
            image.SavePng(path);
            GD.Print($"house layout options: shot {path}");
        }
        host.Set(host.Get(entity, "m_option"), "selectedIndex", 5);   // Experimental
        host.Invoke(entity, "onOption", (object)null);
        await Frames(10);
        foreach (var b in Buttons)
            if (!Rt.IsNullish(host.Invoke(entity, "getTabChild", b, -1))) Fail($"Experimental: {b} should not show");
        opts.Close();
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"house layout options: {(failures == 0 ? "PASS" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
