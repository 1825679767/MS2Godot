using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/native_rate.tscn): the rate the native windows play a movie's symbols at
/// (<see cref="NativeArt.Fps"/>). A movie has one FrameTime for every timeline in it, its root movie's, so the rate depends on
/// the movie only: each symbol of a movie, of its imports and of the shared movies plays at the same one. That is 60 for the
/// windows, whatever their header says, and the tooltip's own 24, as it is a root itself. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NativeRateCheck : Node
{
    int frame;

    public override void _Process(double delta)
    {
        if (++frame != 2) return;
        try { Run(); }
        catch (Exception e) { GD.Print("native rate check: FAILED, ", e); GetTree().Quit(1); }
    }

    void Run()
    {
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var art = new NativeArt(assets);
        var fails = new List<string>();
        int seen = 0;
        foreach (var (movie, want) in new[] { ("CommonTooltip", 24.0), ("uiinventorydialog", 60), ("uimessengerdialog", 60), ("uientereventfielddialog", 60), ("uimessagebox", 60) })
        {
            var names = new HashSet<string> { "no_such_symbol", "gaugeBarWithTwoColor/m_effect" };
            foreach (var m in new[] { movie, "commonresource", "component_v1" })
                foreach (var c in new UiScope(assets.LoadLayout(m), assets).Symbols.Named) if (c.Class != null) names.Add(c.Class);
            foreach (var n in names)
            {
                seen++;
                if (art.Fps(movie, n) is var fps && fps != want) fails.Add($"{movie}: {n} plays at {fps}, not {want}");
            }
        }
        // everything on the stage of a native window runs at the window's movie's rate
        foreach (var movie in new[] { "uiinventorydialog", ShopCanvas.Movie, BlackMarketCanvas.Movie, StoreCanvas.BankMovie, StoreCanvas.CubeMovie, SkillCanvas.Movie, CharacterCanvas.Movie, MailCanvas.Movie, MailSendCanvas.Movie, GuildCanvas.Movie, GuildHouseCanvas.Movie, TradeCanvas.Movie, PartySearchCanvas.Movie, PartyRegisterCanvas.Movie })
        {
            seen++;
            if (new NativePictures(art, movie).Rate is var rate && rate != 60) fails.Add($"{movie}: the window runs at {rate}, not 60");
        }
        foreach (var f in fails.Take(20)) GD.Print("native rate: ", f);
        bool ok = fails.Count == 0 && seen > 100;
        GD.Print($"native rate check: {(ok ? "OK" : "FAILED")}, {seen} symbols, {fails.Count} at a wrong rate");
        GetTree().Quit(ok ? 0 : 1);
    }
}
