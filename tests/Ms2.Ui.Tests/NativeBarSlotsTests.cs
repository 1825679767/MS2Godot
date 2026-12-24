using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class NativeBarSlotsTests
{
    /// <summary>A file whose lists stand at 100,0, whose slots stand at ten times their number and rise by their frame.</summary>
    sealed class Lists(string without = null) : IPartPlaces
    {
        public int Frames(string symbol) => symbol.StartsWith("playerinfo_list") ? 74 : 1;
        public PartPlace? At(string symbol, string part, int frame) =>
            part == without ? null
            : symbol == "playerinfo_dialog_slot" ? new PartPlace(100, 0)
            : symbol.Contains("expansion") ? new PartPlace(5, 5, .5, .5)
            : part.StartsWith("__id") ? new PartPlace(10 * int.Parse(part[4..^1]), -frame, Alpha: frame == 0 ? 0 : 1)
            : new PartPlace(1000, -frame, Alpha: frame == 0 ? 0 : 1);
    }

    static double[] At(NativeSlotRow row, int i) => new[] { row.Slots[i].X, row.Slots[i].Y, row.Slots[i].Scale };

    [Test]
    public void SlotsStandWhereTheFrameOfTheirListPutsThem()
    {
        var row = new NativeSlotRow(NativeBarSlots.Count);
        var bar = NativeBarSlots.Of(new Lists(), row);
        Assert.That(row.Slots, Has.All.Property(nameof(NativeSlot.Alpha)).Zero, "before the list comes in");
        bar.Begin(false);
        for (int i = 0; i < 60; i++) bar.Step(1000 / 60.0);
        Assert.That(At(row, 0), Is.EqualTo(new[] { 140, -15, 1.0 }));
        Assert.That(At(row, 16), Is.EqualTo(new[] { 1105, -10, .5 }), "an extra row's slot stands in that row");
        bar.Show(true);
        for (int i = 0; i < 60; i++) bar.Step(1000 / 60.0);
        Assert.That(At(row, 0), Is.EqualTo(new[] { 430, -28, 1.0 }));
    }

    [Test]
    public void AFoldedRowsSlotsAreGone()
    {
        var row = new NativeSlotRow(NativeBarSlots.Count);
        var bar = NativeBarSlots.Of(new Lists(), row);
        bar.Begin(false);
        bar.Fold(true, false);
        Assert.That(row.Slots.Select(s => s.Shown), Is.EqualTo(Enumerable.Range(0, 25).Select(i => i is < 16 or >= 22)));
    }

    [Test]
    public void AFileWithoutASlotGivesNoBar() =>
        Assert.That(NativeBarSlots.Of(new Lists("__id12_"), new NativeSlotRow(NativeBarSlots.Count)), Is.Null);
}

public partial class HudTests
{
    /// <summary>The movie's bar and ours are told the same; after every frame each slot of both stands at one place.</summary>
    [Test, GameData]
    public void TheSlotsStandWhereTheMoviesStand()
    {
        var (h, c, _) = SlotBar(() => 0);
        for (int i = 0; i < 60; i++) h.Player.Tick();
        var root = (AsDisplayObject)h.Entity;
        var row = new NativeSlotRow(NativeBarSlots.Count);
        var bar = NativeBarSlots.Of(new MoviePlaces(h), row);
        Assert.That(bar, Is.Not.Null);
        bar.Begin(false);
        bar.Step(1000);
        var movie = new MovieMainBar(h);
        var off = new List<string>();
        void Same(string step, int ticks = 60)
        {
            for (int t = 1; t <= ticks; t++)
            {
                h.Player.Tick();
                bar.Step(1000 / 60.0);
                for (int i = 0; i < NativeBarSlots.Count; i++)
                {
                    var (x, y, size, alpha) = Seen((AsDisplayObject)c.SlotObject(i), root);
                    var s = row.Slots[i];
                    double shown = s.Shown ? s.Alpha : 0;
                    bool same = Math.Abs(shown - alpha) < .01
                        && (alpha == 0 || Math.Abs(s.X + 54 - x) < .06 && Math.Abs(s.Y + 42 - y) < .06 && Math.Abs(s.Scale - size) < .002);
                    if (!same) off.Add($"{step} tick {t} slot {i}: movie {x:0.##},{y:0.##} x{size:0.###} a{alpha:0.###}, ours {s.X + 54:0.##},{s.Y + 42:0.##} x{s.Scale:0.###} a{shown:0.###} f{bar.Frame}");
                }
            }
        }
        Same("rest", 2);
        movie.FoldRows(true, false); bar.Fold(true, false); Same("skills folded", 3);
        movie.FoldRows(false, true); bar.Fold(false, true); Same("common folded", 3);
        movie.FoldRows(false, false); bar.Fold(false, false); Same("open", 3);
        movie.SetSlotMode(1); bar.SetForMount(true); Same("mounted");
        movie.SetSlotMode(0); bar.SetForMount(false); Same("dismounted");
        c.SetGamePadMode(true); bar.Show(true); Same("pad");
        movie.SetSlotMode(1); bar.SetForMount(true); Same("pad mounted");
        movie.SetSlotMode(0); bar.SetForMount(false); Same("pad dismounted");
        c.SetGamePadMode(false); bar.Show(false); Same("keys");
        Assert.That(off, Is.Empty, off.Count + " differ: " + string.Join("\n", off.Take(12)));
    }

    /// <summary>Where an object is seen in <paramref name="root"/>: its place, its size and its opacity.</summary>
    static (double X, double Y, double Size, double Alpha) Seen(AsDisplayObject o, AsDisplayObject root)
    {
        double x = 0, y = 0, size = 1, alpha = 1;
        for (; o != null && o != root; o = o.parent)
        {
            (x, y) = (o.x + x * o.scaleX, o.y + y * o.scaleY);
            size *= o.scaleX;
            alpha *= o.visible ? o.alpha : 0;
        }
        return (x, y, size, alpha);
    }
}
