using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

public partial class StoreWindowDriver
{
    /// <summary>
    /// Measures by the drawn pixels where the icons, texts and slots of the open store stand, prints each box from its part's corner in
    /// the window's units, and checks that icons and labels are in the middle, that rows and columns are even and that nothing touches the
    /// edge of its field. It reads the screen only, so a run with each window gives two lists to compare.
    /// </summary>
    async Task Align()
    {
        Move(new Vector2(3, 3));
        await Seconds(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var ink = new DrawnInk(image);
        float pixel = At(1, 0).X - At(0, 0).X;
        double near = Math.Max(1, 1 / pixel) + 0.01;
        // the drawn part of a box of the window, in the window's units from the window's corner
        Rect2 Ink(string what, double x, double y, double w, double h, int step = 60)
        {
            Vector2 from = At(x, y), corner = At(0, 0);
            var box = ink.Box(new Rect2(from, At(x + w, y + h) - from), step);
            Check(box != null, $"{what}: nothing is drawn");
            var b = box is { } d ? new Rect2((d.Position - corner) / pixel, d.Size / pixel) : new Rect2((float)x, (float)y, (float)w, (float)h);
            GD.Print(FormattableString.Invariant($"   ink {what}: {b.Position.X - x:0.0} {b.Position.Y - y:0.0} {b.End.X - x:0.0} {b.End.Y - y:0.0}"));
            return b;
        }
        void Same(string what, double a, double b, double by = 0) =>
            Check(Math.Abs(a - b) <= near + by, FormattableString.Invariant($"{what}: {a:0.0} and {b:0.0} are more than a pixel apart"));
        void Inside(string what, Rect2 box, double x, double w) =>
            Check(box.Position.X > x + 0.5 && box.End.X < x + w - 0.5, $"{what} touches the edge of its field");

        var win = new StoreWindow();
        bool bank = Store is not ObjectStoreDialogController;
        var close = Ink("close", StoreWindow.CloseX, StoreWindow.CloseY, StoreWindow.CloseWidth, StoreWindow.CloseHeight);
        Same("close, middle", close.GetCenter().X, StoreWindow.CloseX + StoreWindow.CloseWidth / 2.0);
        Ink("title", 60, 14, 300, 32, 140);   // the letters, not the light that wanders behind them

        // the slots without an item show the ground, which is what the grid is made of
        double slotY = bank ? 105 : 167, arrow = bank ? 103 : 165;
        int rows = book.SlotCount / StoreWindow.Columns;
        Rect2? corner0 = null;
        foreach (int slot in Enumerable.Range(0, Math.Min(rows, StoreWindow.MostRows) * StoreWindow.Columns).Where(i => book.Slot(i) == null))
        {
            double x = StoreWindow.SlotX + slot % StoreWindow.Columns * StoreWindow.SlotStep, y = slotY + slot / StoreWindow.Columns * StoreWindow.SlotStep;
            var ground = Ink($"slot {slot}", x - 1, y - 1, StoreWindow.SlotSize + 2, StoreWindow.SlotSize + 2, 12);
            var shift = new Rect2(ground.Position - new Vector2((float)x, (float)y), ground.Size);
            corner0 ??= shift;
            Same($"slot {slot}, left", shift.Position.X, corner0.Value.Position.X);
            Same($"slot {slot}, top", shift.Position.Y, corner0.Value.Position.Y);
            // at 150 % a column may begin on half a pixel: its edge is then one pixel wider
            Same($"slot {slot}, width", shift.Size.X, corner0.Value.Size.X, 1 / pixel);
            Same($"slot {slot}, height", shift.Size.Y, corner0.Value.Size.Y, 1 / pixel);
        }
        double down = arrow + Math.Min(rows, StoreWindow.MostRows) * StoreWindow.SlotStep - StoreWindow.ArrowHeight;
        var up = Ink("scroll up", StoreWindow.ScrollX, arrow, 24, StoreWindow.ArrowHeight, 40);
        var low = Ink("scroll down", StoreWindow.ScrollX, down, 24, StoreWindow.ArrowHeight, 40);
        Same("scroll arrows, middle", up.GetCenter().X, low.GetCenter().X);

        if (!bank)
        {
            var name = Ink("name", 14, 68, 402, 27);
            Inside("name", name, 14, 402);
            var about = Ink("description", 14, 97, 402, 66);
            // the original cuts a long line at the window's edge
            if (Store.Native == null) return;
            Inside("description", about, 14, 402);
            Check(about.End.Y < 163 - 0.5, "the description touches the line under it");
            Check(name.End.Y < about.Position.Y, "the name touches the description");
            return;
        }

        var glass = Ink("search button", StoreWindow.GoX, StoreWindow.GoY, 24, 25);
        Same("search button, middle", glass.GetCenter().X, StoreWindow.GoX + 12, 0.5);
        var hint = Ink("search hint", StoreWindow.SearchX + 5, StoreWindow.SearchY + 4, StoreWindow.GoX - StoreWindow.SearchX - 10, 22, 40);
        Inside("search hint", hint, StoreWindow.SearchX, StoreWindow.GoX - StoreWindow.SearchX);

        Rect2? firstIcon = null, firstLabel = null;
        foreach (var b in win.Buttons)
        {
            double middle = b.X + StoreWindow.IconSize / 2.0;
            // with enough of the panel around it that the panel, not the button's shaded face, is the ground
            var icon = Ink(b.Label + " icon", b.X - 11, StoreWindow.ButtonY - 3, StoreWindow.IconSize + 22, StoreWindow.IconSize + 6);
            var label = Ink(b.Label, b.X + StoreWindow.LabelX, StoreWindow.ButtonY + StoreWindow.LabelY, StoreWindow.LabelWidth, StoreWindow.LabelHeight);
            Same(b.Label + " icon, middle", icon.GetCenter().X, middle);
            Same(b.Label + ", middle", label.GetCenter().X, middle);
            Same(b.Label + " icon, top", icon.Position.Y, (firstIcon ??= icon).Position.Y);
            Same(b.Label + " icon, height", icon.Size.Y, firstIcon.Value.Size.Y);
            Same(b.Label + ", top", label.Position.Y, (firstLabel ??= label).Position.Y);
            Inside(b.Label, label, b.X + StoreWindow.LabelX, StoreWindow.LabelWidth);
        }
        var count = Ink("count", StoreWindow.CountX, 493, 92, 23);
        var meso = Ink("money", 240, 493, 178, 24);
        Same("count and money, top", count.Position.Y, meso.Position.Y);
        Inside("count", count, StoreWindow.CountX, 92);
        Inside("money", meso, 240, 178);
    }

    /// <summary>Measures the list under the bank's search field, filled with seven names of which one is too long for its row.</summary>
    async Task AlignNames()
    {
        if (Store.Native == null) return;
        Move(new Vector2(3, 3));
        var canvas = typeof(As3View).GetField("NativeContent", Private)!.GetValue(Movie.View);
        IStoreWindow win = (StoreWindow)canvas!.GetType().GetField("win", Private)!.GetValue(canvas)!;
        win.SetCandidates(new[] { "mmmm 1", "mmmm 2", new string('m', 90) + " 3", "mmmm 4", "mmmm 5", "mmmm 6", "mmmm 7" });
        await Shot("bank-names");
        using var image = GetViewport().GetTexture().GetImage();
        var ink = new DrawnInk(image);
        float pixel = At(1, 0).X - At(0, 0).X;
        double near = Math.Max(1, 1 / pixel) + 0.01, wide = StoreWindow.CandidateBarX - StoreWindow.CandidateX;
        Rect2 Ink(string what, double x, double y, double w, double h)
        {
            Vector2 from = At(x, y), corner = At(0, 0);
            var box = ink.Box(new Rect2(from, At(x + w, y + h) - from));
            Check(box != null, $"{what}: nothing is drawn");
            var b = box is { } d ? new Rect2((d.Position - corner) / pixel, d.Size / pixel) : new Rect2((float)x, (float)y, (float)w, (float)h);
            GD.Print(FormattableString.Invariant($"   ink {what}: {b.Position.X - x:0.0} {b.Position.Y - y:0.0} {b.End.X - x:0.0} {b.End.Y - y:0.0}"));
            return b;
        }
        Rect2? first = null;
        for (int i = 0; i < StoreWindow.ShownCandidates; i++)
        {
            double y = StoreWindow.CandidateY + i * StoreWindow.CandidateHeight;
            var text = Ink($"name {i}", StoreWindow.CandidateX + 2, y + 1, wide - 2, StoreWindow.CandidateHeight - 2);
            first ??= text;
            Check(Math.Abs(text.Position.X - first.Value.Position.X) <= near, $"name {i}: not in one column with the first");
            // the long name is drawn smaller, so its top differs: the middles are compared
            Check(Math.Abs(text.GetCenter().Y - y - (first.Value.GetCenter().Y - StoreWindow.CandidateY)) <= near + 1 / pixel, $"name {i}: not as high in its row as the first");
            Check(text.End.X < StoreWindow.CandidateBarX - 0.5, $"name {i} reaches into the scroll bar");
            Check(text.Position.Y > y + 1.5 && text.End.Y < y + StoreWindow.CandidateHeight - 1.5, $"name {i} touches the edge of its row");
        }
        var up = Ink("list up", StoreWindow.CandidateBarX, StoreWindow.CandidateY, StoreWindow.ScrollWidth, StoreWindow.ArrowHeight);
        var down = Ink("list down", StoreWindow.CandidateBarX, StoreWindow.CandidateY + StoreWindow.ShownCandidates * StoreWindow.CandidateHeight - StoreWindow.ArrowHeight,
            StoreWindow.ScrollWidth, StoreWindow.ArrowHeight);
        Check(Math.Abs(up.GetCenter().X - down.GetCenter().X) <= near, "the list's arrows are not in one column");
        win.SetCandidates(Array.Empty<string>());
    }
}
