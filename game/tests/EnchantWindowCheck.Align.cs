using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

public partial class EnchantWindowDriver
{
    /// <summary>
    /// Measures by the drawn pixels where the slots, icons and texts of the open window stand, prints each box from its part's corner in
    /// the window's units, and checks that slots stand in even rows and columns, that labels are in the middle of their buttons and that no
    /// text touches the edge of its field. It reads the screen only, so a run with each window gives two lists to compare.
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

        var view = At(0, 0);
        var size = GetViewport().GetVisibleRect().Size;
        Check(At(EnchantWindow.PanelX, EnchantWindow.PanelY).X >= 0 && At(EnchantWindow.ScrollX + EnchantWindow.ScrollWidth, 0).X <= size.X
            && At(0, EnchantWindow.ButtonY + EnchantWindow.ButtonHeight).Y <= size.Y, $"a part of the window is beyond the screen (corner {view})");

        // the slots without an item show the ground, which is what both grids are made of
        foreach (bool catalysts in new[] { false, true })
        {
            string name = catalysts ? "catalyst" : "item";
            int first = bag.Keys.Count(u => u > 1000 == catalysts);
            Rect2? kept = null;
            for (int i = Math.Min(first, EnchantWindow.ShownSlots); i < EnchantWindow.ShownSlots; i++)
            {
                var (x, y) = EnchantWindow.SlotPlace(catalysts, i);
                var ground = Ink($"{name} slot {i}", x - 1, y - 1, EnchantWindow.SlotSize + 2, EnchantWindow.SlotSize + 2, 12);
                var shift = new Rect2(ground.Position - new Vector2((float)x, (float)y), ground.Size);
                kept ??= shift;
                Same($"{name} slot {i}, left", shift.Position.X, kept.Value.Position.X);
                Same($"{name} slot {i}, top", shift.Position.Y, kept.Value.Position.Y);
                Same($"{name} slot {i}, width", shift.Size.X, kept.Value.Size.X, 1 / pixel);
                Same($"{name} slot {i}, height", shift.Size.Y, kept.Value.Size.Y, 1 / pixel);
            }
        }

        var label = Ink("button text", EnchantWindow.ButtonX + 12, EnchantWindow.ButtonY + 12, EnchantWindow.ButtonWidth - 24, EnchantWindow.ButtonHeight - 24, 40);
        Same("button text, middle", label.GetCenter().X, EnchantWindow.ButtonX + EnchantWindow.ButtonWidth / 2.0, 1);
        Inside("button text", label, EnchantWindow.ButtonX + 6, EnchantWindow.ButtonWidth - 12);
        var title = Ink("catalyst title", EnchantWindow.TitleX, EnchantWindow.TitleY, 250, 22, 140);
        Inside("catalyst title", title, EnchantWindow.TitleX - 2, 254);
        if (picked == 0) return;
        var info = Window.Info();

        double listX = EnchantWindow.ListX, listY = EnchantWindow.ListY;
        var rows = EnchantRows.Of(info, 15);
        var item = Ink("item name", listX + 4, listY, EnchantWindow.PanelWidth - 8, 22, 120);
        Inside("item name", item, listX, EnchantWindow.PanelWidth);
        // "have / need" stands under the middle of its slot, all on one line
        double? line = null;
        foreach (int i in Enumerable.Range(0, info.Ingredients.Count))
        {
            double x = listX + rows.IngredientX(i);
            var count = Ink($"ingredient count {i}", x, listY + rows.Slots + 74, 76, 18, 140);
            Same($"ingredient count {i}, middle", count.GetCenter().X, x + 38);
            Same($"ingredient count {i}, bottom", count.End.Y, line ??= count.End.Y);
        }
        foreach (int i in Enumerable.Range(0, rows.OptionCount))
            Ink($"option {i}", listX + 60, listY + rows.Options + i * rows.OptionStep + 5, EnchantWindow.PanelWidth - 120, 18, 200);
        if (info.Frame != EnchantInfo.FailStackFrame) return;
        double at = listY + rows.Stack + EnchantWindow.StackButtonY;
        var less = Ink("fewer", listX + EnchantWindow.StackX + EnchantWindow.StackDownX, at, EnchantWindow.StackButtonSize, EnchantWindow.StackButtonSize, 20);
        var more = Ink("more", listX + EnchantWindow.StackX + EnchantWindow.StackUpX, at, EnchantWindow.StackButtonSize, EnchantWindow.StackButtonSize, 20);
        Same("charge buttons, middle", less.GetCenter().Y, more.GetCenter().Y);
        Same("charge buttons, height", less.Size.Y, more.Size.Y);
    }

    /// <summary>What 240 frames cost with the window as it is, untouched and then with the mouse going over it: in how many its canvas
    /// runs and what the main thread allocates in one.</summary>
    async Task Cost(string name)
    {
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Seconds(0.3); }
        foreach (bool moving in new[] { false, true })
        {
            var canvas = Canvas;
            int ran = 0;
            var each = new long[240];
            long start = GC.GetAllocatedBytesForCurrentThread(), last = start;
            for (int i = 0; i < 240; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (canvas?.IsProcessing() == true) ran++;
                if (moving) Move(At(EnchantWindow.BagX + i, EnchantWindow.ItemsY + 100));
                long now = GC.GetAllocatedBytesForCurrentThread();
                each[i] = now - last;
                last = now;
            }
            Array.Sort(each);
            GD.Print($"   cost {name} {(moving ? "moving" : "still")}: {(canvas == null ? "the original window" : $"ran in {ran} of 240 frames")}, " +
                     $"{(last - start) / 240} B a frame (half of them under {each[120]}, {each.Count(b => b > 8192)} over 8 KB, the most {each[^1]})");
            if (!moving && canvas != null) Check(ran == 0, $"the resting window ran in {ran} of 240 frames");
        }
    }

    NativeWindowCanvas Canvas => Movie is { } m && IsInstanceValid(m) ? m.FindChildren("*", "", true, false).OfType<NativeWindowCanvas>().FirstOrDefault() : null;
}
