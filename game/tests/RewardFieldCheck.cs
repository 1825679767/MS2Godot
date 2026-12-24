using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/reward_field.tscn): the text field a reward line gets in a window whose movie has none of its own
/// (<see cref="RewardPainter.FieldOf"/>) can be made, and has the format of the quest journal's. Needs MS2_DATA (or local.cfg).
/// Quits with 0 when it holds, else 1.
/// </summary>
public partial class RewardFieldCheck : Node
{
    readonly List<string> fails = new();
    void Same<T>(T made, T own, string what) { if (!EqualityComparer<T>.Default.Equals(made, own)) fails.Add($"{what} is {made}, the journal's {own}"); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"reward field check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        var art = new NativeArt(UiAssets.Shared(PackSet.Shared(Settings.DataDir)));
        NativePictures journal = new(art, QuestCanvas.Movie), other = new(art, MessageBoxCanvas.Movie);
        foreach (var (symbol, color) in new[] { (RewardPainter.Exp, RewardPainter.ExpColor), (RewardPainter.Meso, RewardPainter.MesoColor), (RewardPainter.Coin, RewardPainter.CoinColor) })
        {
            if (!journal.Has(symbol) || other.Has(symbol)) { fails.Add($"{symbol}: the journal has it {journal.Has(symbol)}, the other movie {other.Has(symbol)}"); continue; }
            PictureText own = RewardPainter.FieldOf(journal, symbol, "#010203"), made = RewardPainter.FieldOf(other, symbol, color);
            PaintStyle a = made.Style, b = own.Style;
            Same(a.FontClass, b.FontClass, symbol + ": font");
            Same(a.Size, b.Size, symbol + ": size");
            Same(a.Color, b.Color, symbol + ": colour");
            Same(a.Align, b.Align, symbol + ": side");
            Same(a.Leading, b.Leading, symbol + ": leading");
            Same((a.Multiline, a.Wrap), (b.Multiline, b.Wrap), symbol + ": lines");
            Same((a.Shadow, a.ShadowColor, a.Blur, a.Strength), (b.Shadow, b.ShadowColor, b.Blur, b.Strength), symbol + ": shadow");
            Same(a.ShadowOffset.Snapped(0.01f), b.ShadowOffset.Snapped(0.01f), symbol + ": shadow's place");
            Same((made.Rect.Position, made.Start, made.Scale), (own.Rect.Position, own.Start, own.Scale), symbol + ": place");
            GD.Print($"  {symbol}: size {a.Size}, leading {a.Leading}, {a.Color.ToHtml()}, rect {made.Rect} beside {own.Rect}");
        }
    }
}
