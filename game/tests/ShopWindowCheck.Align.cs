using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Shop;

namespace Ms2Godot.Tests;

public partial class ShopWindowDriver
{
    /// <summary>The kind of shop the last step "form" opened.</summary>
    int openForm;

    /// <summary>
    /// Measures by the drawn pixels where the icons and texts of the open form stand, prints each box from its part's corner, and checks
    /// that labels are in the middle of what carries them and that rows and columns are even. It reads the screen only, so a run with each
    /// window gives two lists to compare. The form is filled with the step "form N long" before.
    /// </summary>
    async Task Align(ShopLayout at)
    {
        Move(At(5, 5));
        await Seconds(1);
        using var now = await Screen();
        var ink = new DrawnInk(now);
        float pixel = At(1, 0).X - At(0, 0).X;   // under 1 where the window is drawn smaller than its layout
        Rect2? Ink(string what, ShopBox part, int step = 60)
        {
            Vector2 from = At(part.X, part.Y), to = At(part.Right, part.Bottom);
            if (ink.Box(new Rect2(from, to - from), step) is not { } box) { GD.Print($"   ink {what}: none"); return null; }
            var b = new Rect2((box.Position - from) / pixel, box.Size / pixel);
            GD.Print(FormattableString.Invariant($"   ink {what}: {b.Position.X:0.0} {b.Position.Y:0.0} {b.End.X:0.0} {b.End.Y:0.0}"));
            return b;
        }
        void Near(string what, double a, double b, double by = 1) => Check(Math.Abs(a - b) <= by * Math.Max(1, 1 / pixel) + 0.01, FormattableString.Invariant($"{what}: {a:0.0}, not {b:0.0}"));

        Rect2? first = null;
        for (int i = 0; i < 3; i++)
        {
            // the face of a tab without its edges; the tab in front stands higher than the others
            var tab = at.TabAt(i);
            var face = at.Wood ? new ShopBox(tab.X + 12, tab.Y + 22, tab.Width - 24, 24) : new ShopBox(tab.X + 6, tab.Y + 16, tab.Width - 12, 20);
            if (Ink($"tab {i}", face, i == 0 ? 60 : 110) is not { } label) continue;
            // on a small screen the wide form stands partly beyond the left edge
            if (At(face.X, face.Y).X < 0) { GD.Print($"   tab {i} is not whole on the screen"); continue; }
            // a form without a third tab has its title there
            if (label.Position.X > face.Width * 0.75) { GD.Print($"   beside tab {i}, not its label"); continue; }
            // a long label puts the check box over the right end of the last tab, in the original too: that is not the tab's own label
            if (i == 2 && label.Position.Y < 1 && label.End.X > face.Width - 6) { GD.Print("   the check box stands over tab 2"); continue; }
            Near($"tab {i}, middle", label.GetCenter().X, face.Width / 2, 1.5);
            if (i == 0) continue;
            Near($"tab {i}, top", label.Position.Y, (first ??= label).Position.Y, 1.5);
        }
        first = null;
        for (int i = 0; i < 4; i++)
        {
            var line = at.CategoryAt(i);
            // the first line's label stands further left than those under it
            if (Ink($"category {i}", new ShopBox(line.X + 3, line.Y + 4, line.Width - 8, line.Height - 8)) is not { } label || i == 0) continue;
            Near($"category {i}, left", label.Position.X, (first ??= label).Position.X, 1.5);
            // the dots of a letter such as the German Ue stand above the other capitals, so that label is taller and starts higher
            double above = first.Value.Position.Y - label.Position.Y;
            if (above > 0 && above < 4 && label.Size.Y > first.Value.Size.Y + above) continue;
            Near($"category {i}, top", label.Position.Y, first.Value.Position.Y, 1.5);
        }
        Ink("close", at.Close);
        Ink("search button", at.SearchGo);
        Ink("search hint", new ShopBox(at.Search.X + 6, at.Search.Y + 4, at.Search.Width - 40, at.Search.Height - 8));
        Ink("check box label", new ShopBox(at.Usable.Right - 90, at.Usable.Y, 84, 26));
        if (at.Reset.Width > 0) Ink("restock price", new ShopBox(at.Reset.X + 8, at.Reset.Y + 9, at.Reset.Width - 16, 24));
        if (at.Coins.Width > 0) Ink("coins", at.Coins);
        if (at.UnequipAll.Width > 0)
            foreach (var (name, b) in new[] { ("unequip", at.UnequipAll), ("reset", at.MyEquip), ("main items", at.MainItems) })
                Ink(name, new ShopBox(b.X + 8, b.Y + 9, b.Width - 16, 24));

        var prices = new Rect2?[ShopLayout.Cells];
        for (int i = 0; i < ShopLayout.Cells; i++)
        {
            var cell = at.CellAt(i);
            var name = Ink($"name {i}", new ShopBox(cell.X + 4, cell.Y + 92, cell.Width - 8, 44), 90);
            if (name is { } n) Near($"name {i}, middle", n.GetCenter().X, (cell.Width - 8) / 2, 1.5);
            Ink($"icon {i}", new ShopBox(cell.X + 44, cell.Y + 22, 62, 62));
            prices[i] = Ink($"price {i}", new ShopBox(cell.X + at.Buy.X + 6, cell.Y + at.Buy.Y + 9, at.Buy.Width - 12, at.Buy.Height - 18), 90);
        }
        foreach (var p in prices.OfType<Rect2>().Where(p => p.Size.Y > 14))
            Near("price, middle of its button", p.GetCenter().Y, (at.Buy.Height - 18) / 2, 2);
    }
}
