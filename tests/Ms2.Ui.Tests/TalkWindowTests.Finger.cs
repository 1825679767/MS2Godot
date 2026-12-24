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

    /// <summary>A finger finds in the middle of each part of the window what it finds in the original's: the choices, the two buttons,
    /// the scroll bar's parts and the ground beside them.</summary>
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
        var wrong = new List<string>();
        foreach (var (h, at) in parts)
        {
            var (x, y) = at[at.Count / 2];
            WindowLook original = Finger(movie, x, y), ours = Finger(native, x, y);
            string line = $"{h.Part} {h.Index} at {x},{y}: original {original}, native {ours}";
            TestContext.WriteLine(line);
            if (original != ours) wrong.Add(line);
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }
}
