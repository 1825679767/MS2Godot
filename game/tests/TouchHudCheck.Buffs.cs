using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The natively drawn buffs and debuffs beside the health globe: measured rows, steps, edges and distances, the size of
/// their texts, and the tooltip a held finger opens.</summary>
public partial class TouchHudDriver
{
    MainPlayerInfoController PlayerInfo => (MainPlayerInfoController)Get("playerInfo");

    /// <summary>The shown icons of a row, in window pixels.</summary>
    List<Rect2> BuffRects(bool debuffs)
    {
        if (PlayerInfo.BuffStrip is not { } strip) return MovieBuffRects(debuffs);
        var row = debuffs ? strip.Debuffs : strip.Buffs;
        var t = PartMovie(TouchHudPart.Buffs).View.GetGlobalTransformWithCanvas();
        var all = new List<Rect2>();
        for (int i = 0; i < row.Count; i++)
        {
            if (row[i] is not { Visible: true } icon) continue;
            var r = strip.PlaceOf(icon);
            var (x, y) = strip.Root.LocalToGlobal(r.X, r.Y);
            all.Add(new Rect2(t * new Vector2((float)x, (float)y), new Vector2((float)r.W, (float)r.H) * t.Scale));
        }
        return all;
    }

    /// <summary>The icons of the movie's own strip, with the option "Original windows".</summary>
    List<Rect2> MovieBuffRects(bool debuffs)
    {
        var m = PartMovie(TouchHudPart.Buffs);
        var row = (debuffs ? PlayerInfo.Effects.ContainerB : PlayerInfo.Effects.ContainerA) as AsContainer;
        return row == null ? new() : row.Children.Where(k => k is { IsVisible: true }).Select(k => OnScreen(m, k)).Where(r => r.HasArea()).ToList();
    }

    /// <summary>The movie's strip keeps its size and its rows; it is clear of the buttons, the menu's icons and the stick.</summary>
    void CheckMovieBuffs(string when)
    {
        foreach (bool debuffs in new[] { false, true })
        {
            string what = debuffs ? "debuffs" : "buffs";
            var icons = MovieBuffRects(debuffs);
            Check(icons.Count >= 4, $"{when}: {icons.Count} {what} in the movie's strip");
            if (icons.Count == 0) continue;
            var box = icons.Aggregate((a, b) => a.Merge(b));
            Check(box.Position.X >= layout.InsetLeft && box.End.X <= layout.Width - layout.InsetRight, $"{when}: the movie's {what} {box} are not in the safe area");
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                if (layout.Shown(b))
                    foreach (var r in icons) Check(!Meets(r, new Vector2(layout.X(b), layout.Y(b)), layout.Radius(b)), $"{when}: the movie's {what} {r} meet {b}");
            foreach (var p in new[] { TouchHudPart.StatBar, TouchHudPart.Portrait, TouchHudPart.MenuRow, TouchHudPart.MenuIcons })
                Check(!PlaceBox(p).Intersects(box), $"{when}: the movie's {what} {box} lie on the {p} {PlaceBox(p)}");
            Say($"{when}: {icons.Count} {what} in the movie's strip, {box.Position.X:0},{box.Position.Y:0} to {box.End.X:0},{box.End.Y:0}");
        }
    }

    Rect2 PlaceBox(TouchHudPart p) => new(Places.X(p), Places.Y(p), Places.Width(p), Places.Height(p));

    /// <summary>Where the time in an icon stands: its letters may be larger than the client's.</summary>
    Rect2 TimeBox(bool debuffs, Rect2 icon)
    {
        var m = PartMovie(TouchHudPart.Buffs);
        var field = Canvas(m)?.TimePlace(debuffs) ?? default;
        float unit = m.View.GetGlobalTransformWithCanvas().Scale.X;
        return new Rect2(icon.Position + field.Position * unit, field.Size * unit);
    }

    static Ms2Godot.Ui.Native.BuffStripCanvas Canvas(Node n)
    {
        foreach (var k in n.GetChildren(includeInternal: true))
            if ((k as Ms2Godot.Ui.Native.BuffStripCanvas ?? Canvas(k)) is { } found) return found;
        return null;
    }

    /// <summary>The player's name as drawn: the letters in the middle of its wide field.</summary>
    Rect2 NameBox()
    {
        var m = PartMovie(TouchHudPart.Buffs);
        if (PlayerInfo.Native is { } bar)
        {
            var (at, letters) = (m.View.GetGlobalTransformWithCanvas(), bar.Info.TagLetters);
            var (x, y) = bar.Info.Root.LocalToGlobal(letters.X, letters.Y);
            return new Rect2(at * new Vector2((float)x, (float)y), new Vector2((float)letters.W, (float)letters.H) * at.Scale);
        }
        if (m.Host.Get(m.Host.Child("m_playerInfo"), "m_tag") is not Ms2.Avm2.Flash.AsTextField tag) return default;
        var box = OnScreen(m, tag);
        float w = (float)(tag.textWidth / tag.width) * box.Size.X;
        return new Rect2(box.GetCenter().X - w * .5f, box.Position.Y, w, box.Size.Y);
    }

    void CheckBuffs(string when)
    {
        if (Settings.OriginalInventory) { CheckMovieBuffs(when); return; }
        if (PlayerInfo.BuffStrip is not { } strip) { Check(false, $"{when}: the buffs are not drawn natively"); return; }
        var globe = PlaceBox(TouchHudPart.StatBar);
        float unit = PartMovie(TouchHudPart.Buffs).View.GetGlobalTransformWithCanvas().Scale.X;
        var ends = new List<(float Foot, float Away, float Size)>();
        foreach (bool debuffs in new[] { false, true })
        {
            string what = debuffs ? "debuffs" : "buffs";
            var part = debuffs ? TouchHudPart.Debuffs : TouchHudPart.Buffs;
            var icons = BuffRects(debuffs);
            bool leftward = debuffs == layout.Mirrored;
            Check(icons.Count >= (layout.HudSide > 0f ? 3 : 4) && icons.Count <= Places.Columns(part) * Places.Rows(part), $"{when}: {icons.Count} {what}");
            if (icons.Count == 0) continue;
            var box = icons.Aggregate((a, b) => a.Merge(b));
            float size = icons[0].Size.X;
            Check(icons.All(r => Mathf.Abs(r.Size.X - size) < .1f && Mathf.Abs(r.Size.Y - size) < .1f), $"{when}: the {what} differ in size");
            foreach (var row in icons.GroupBy(r => Mathf.Round(r.Position.Y)))
            {
                var x = row.Select(r => r.Position.X).Order().ToArray();
                for (int i = 1; i < x.Length; i++) Check(Mathf.Abs(x[i] - x[i - 1] - size * 1.05f) < .6f, $"{when}: a step of {x[i] - x[i - 1]:0.0} px in the {what}, an icon has {size:0.0}");
                float near = leftward ? row.Max(r => r.End.X) : row.Min(r => r.Position.X);
                Check(Mathf.Abs(near - (leftward ? box.End.X : box.Position.X)) < .1f, $"{when}: a row of the {what} does not begin at the globe");
            }
            var allowed = PlaceBox(part).Grow(1f);
            Check(allowed.Encloses(box), $"{when}: the {what} {box} are not in their place {allowed}");
            Check(box.Position.X >= layout.InsetLeft && box.End.X <= layout.Width - layout.InsetRight, $"{when}: the {what} {box} are not in the safe area");
            Check(!globe.Intersects(box), $"{when}: the {what} lie on the health globe");
            float bars = layout.Height - TouchLayout.BarsTop * unit;
            var name = NameBox();
            Check(name.Size.X > 0f, $"{when}: no name line");
            foreach (var r in icons)
            {
                var time = TimeBox(debuffs, r);
                Check(time.Size.X > 0f && time.End.Y <= bars, $"{when}: the time of the {what} {time} is on the experience bar at {bars:0.0}");
                Check(!name.Grow(1f).Intersects(time) && !name.Grow(1f).Intersects(r), $"{when}: the {what} {r} with their time {time} touch the name line {name}");
            }
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                foreach (var r in icons) Check(!Meets(r, new Vector2(layout.X(b), layout.Y(b)), layout.Radius(b)), $"{when}: the {what} meet {b}");
            foreach (var p in new[] { TouchHudPart.Portrait, TouchHudPart.MenuRow, TouchHudPart.MenuIcons, TouchHudPart.CastBar })
                Check(!PlaceBox(p).Intersects(box), $"{when}: the {what} lie on the {p}");
            Check(!Meets(box, new Vector2(layout.StickX, layout.StickY), layout.StickRadius), $"{when}: the {what} lie on the stick");
            ends.Add((box.End.Y, leftward ? globe.Position.X - box.End.X : box.Position.X - globe.End.X, size));
            var row0 = debuffs ? strip.Debuffs : strip.Buffs;
            Say($"{when}: {icons.Count} {what} of {size:0} px ({size / layout.PxPerMm:0.0} mm), room for {Places.Columns(part)} x {Places.Rows(part)}, {box.Position.X:0}-{box.End.X:0}, "
                + $"end {layout.Height - box.End.Y:0.0} px over the edge; time {row0.LeastText * unit / layout.PxPerMm:0.00} mm");
        }
        if (ends.Count < 2) return;
        Check(Mathf.Abs(ends[0].Foot - ends[1].Foot) < .6f, $"{when}: the buffs end at {ends[0].Foot:0.0}, the debuffs at {ends[1].Foot:0.0}");
        Check(Mathf.Abs(ends[0].Away - ends[1].Away) <= 1.1f, $"{when}: {ends[0].Away:0.0} px from the globe to the buffs, {ends[1].Away:0.0} to the debuffs");
        Check(Mathf.Abs(ends[0].Size - ends[1].Size) < .1f, $"{when}: buffs and debuffs differ in size");
    }

    /// <summary>A finger held on an icon opens its tooltip inside the window; it goes with the finger.</summary>
    IEnumerator<int> BuffUnderAFinger(string when)
    {
        int Tips() => TooltipLayer.Instance?.Controller?.Open.Count ?? 0;
        foreach (bool debuffs in new[] { false, true })
        {
            string what = debuffs ? "debuff" : "buff";
            var icons = BuffRects(debuffs);
            if (icons.Count == 0) continue;
            var at = icons[^1].GetCenter();
            Check(OwnerAt(at) is TouchOwner.Ui or TouchOwner.Either, $"{when}: a finger on a {what} is the {OwnerAt(at)}'s");
            Finger(0, at, true);
            for (int i = 0; i < 90 && Tips() == 0; i++) yield return 1;
            yield return 20;
            Check(Tips() == 1, $"{when}: a finger held on a {what} opens {Tips()} tooltips");
            Shot($"{when}-{what}-tip");
            yield return 1;
            Finger(0, at, false);
            for (int i = 0; i < 60 && Tips() > 0; i++) yield return 1;
            Check(Tips() == 0, $"{when}: the tooltip of the {what} stays");
        }
    }

    /// <summary>With the controls gone the native strip is where the movie has its own, at the movie's size.</summary>
    void CheckBuffsHome(string when)
    {
        if (PlayerInfo is not { BuffStrip: { } strip, Effects: { } e }) return;
        var (ax, bx) = (((Ms2.Avm2.Flash.AsDisplayObject)e.ContainerA).x, ((Ms2.Avm2.Flash.AsDisplayObject)e.ContainerB).x);
        Check((strip.Buffs.X, strip.Buffs.Scale, strip.Debuffs.X, strip.Debuffs.Scale) == (ax, 1.0, bx, 1.0),
            $"{when}: the buffs are at {strip.Buffs.X} x{strip.Buffs.Scale}, the debuffs at {strip.Debuffs.X} x{strip.Debuffs.Scale}, not at {ax} and {bx}");
    }
}
