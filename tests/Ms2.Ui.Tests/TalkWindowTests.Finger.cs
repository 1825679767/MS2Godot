using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class TalkWindowTests
{
    static WindowLook Finger(Talk t, double x, double y)
    {
        var entity = (AsDisplayObject)t.Host.Entity;
        var (sx, sy) = entity.LocalToGlobal(x, y);
        return t.Native?.Look(sx, sy) ?? WindowTargets.At(t.Player, entity, t.C.Movie, sx, sy);
    }

    /// <summary>In a part of the screen (a touch screen's safe area) the window stands where the original does, and its bars and the
    /// fade fill the whole screen.</summary>
    [Test]
    [GameData]
    public void InAPartOfTheScreenItStandsWhereTheOriginalDoes([Values(3120, 2560, 1280)] int w)
    {
        var (h, left, scale) = w switch { 3120 => (1440, 145, 1200 / 1440.0), 2560 => (1600, 9, 1200 / 1600.0), _ => (720, 60, 1.25) };
        void Set(TalkCinematicController c) => c.ClientLeft = () => left;
        Talk movie = Open(false, Page(0), 9, Set, size: (w - 2 * left, h, scale)), native = Open(true, Page(0), 9, Set, size: (w - 2 * left, h, scale));
        foreach (var t in new[] { movie, native }) t.C.Layout(w * scale, h * scale);
        var (theirs, ours) = ((AsDisplayObject)movie.Host.Entity, (AsDisplayObject)native.Host.Entity);
        Assert.That(new[] { ours.x, ours.y, ours.scaleX, ours.scaleY }, Is.EqualTo(new[] { theirs.x, theirs.y, theirs.scaleX, theirs.scaleY }).Within(0.06));
        var stage = native.Window;
        Assert.That(stage.X + stage.ScreenX * stage.Scale, Is.EqualTo(0).Within(1e-6), "the screen's left edge");
        Assert.That(stage.ScreenWidth * stage.Scale, Is.EqualTo(w * scale).Within(1e-6), "the screen's width");
    }

    /// <summary>A finger finds in the middle of each part of the window what it finds in the original's: the choices, the two buttons,
    /// the scroll bar's parts and the ground beside them. Only our list is scrolled from anywhere on the window, with the same step.</summary>
    [Test]
    [GameData]
    public void AFingerFindsWhatItFindsInTheOriginal()
    {
        var page = new TalkCinematicController.TalkContent { Script = "One" };
        for (int i = 0; i < 10; i++) page.Distractors.Add(("Choice " + i, true));
        Talk movie = Open(false, page, 9), native = Open(true, page, 9);
        movie.Run(120);
        native.Run(120);
        var w = native.Window;
        Assert.That(w.HasScroll, Is.True);
        // the middle of what the window finds under each part, on a grid of its panel
        var parts = new Dictionary<TalkHit, List<(double X, double Y)>>();
        for (double y = TalkWindow.PanelY + 2; y < TalkWindow.PanelY + TalkWindow.PanelHeight; y += 4)
            for (double x = TalkWindow.PanelX + 2; x < TalkWindow.PanelX + TalkWindow.PanelWidth; x += 4)
            {
                var h = w.HitTest(x, y);
                if (!parts.TryGetValue(h, out var at)) parts[h] = at = new();
                at.Add((x, y));
            }
        Assert.That(parts.Keys.Select(k => k.Part).Distinct(), Is.SupersetOf(new[]
            { TalkSpot.Choice, TalkSpot.End, TalkSpot.Next, TalkSpot.ScrollUp, TalkSpot.ScrollDown, TalkSpot.ScrollThumb, TalkSpot.ScrollTrack, TalkSpot.Panel }));
        var choice = parts[parts.Keys.First(k => k.Part == TalkSpot.Choice)];
        double row = Finger(movie, choice[choice.Count / 2].X, choice[choice.Count / 2].Y).Row;
        Assert.That(row, Is.GreaterThan(10), "a drag on a choice scrolls the original's list");
        var wrong = new List<string>();
        foreach (var (h, at) in parts)
        {
            var (x, y) = at[at.Count / 2];
            WindowLook original = Finger(movie, x, y), ours = Finger(native, x, y);
            string line = $"{h.Part} {h.Index} at {x},{y}: original {original}, native {ours}";
            TestContext.WriteLine(line);
            if (original with { Row = 0 } != ours with { Row = 0 }) wrong.Add(line);
            Assert.That(ours.Row, Is.EqualTo(ours.Spot == FingerSpot.Handle ? 0 : row).Within(0.01), line);
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }
}
