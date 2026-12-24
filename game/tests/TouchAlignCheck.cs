using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/touch_align.tscn, no game data) of the touch controls' alignment, measured on the drawn pixels: the glyph,
/// the page number, the cooldown, the count and the icon of every button lie in its middle within a pixel, the buttons of a ring
/// have one size and one gap, a left-handed layout keeps the same distance to the safe area's edge as the standard one, and no two
/// buttons touch. <c>--shot-dir DIR</c> saves the pictures. Quits 0 when all hold, 1 on a failure.
/// </summary>
public partial class TouchAlignCheck : Node
{
    static readonly (int W, int H, float Dpi, int Size, float Left, float Right)[] Screens =
    {
        (3120, 1440, 512.4f, 100, 145f, 0f), (3120, 1440, 512.4f, 150, 0f, 145f), (2400, 1080, 405f, 100, 0f, 0f),
        (1920, 1080, 338.9f, 100, 0f, 0f), (1280, 720, 225.9f, 100, 0f, 0f), (1280, 720, 96f, 90, 0f, 0f), (2560, 1600, 301.9f, 100, 0f, 0f),
    };

    static readonly TouchButton[][] Rings =
    {
        new[] { TouchButton.Slot2, TouchButton.Slot3, TouchButton.Slot4 },
        new[] { TouchButton.Slot5, TouchButton.Slot6, TouchButton.Slot7, TouchButton.Slot8 },
        new[] { TouchButton.Attack, TouchButton.Jump, TouchButton.Dash, TouchButton.Interact, TouchButton.NextTarget },
        new[] { TouchButton.Item1, TouchButton.Item2 },
    };
    /// <summary>In the free corner the target button is the third beside the items.</summary>
    static readonly TouchButton[][] CornerRings =
    {
        Rings[0], Rings[1],
        new[] { TouchButton.Attack, TouchButton.Jump, TouchButton.Dash, TouchButton.Interact },
        new[] { TouchButton.Item1, TouchButton.Item2, TouchButton.NextTarget },
    };

    readonly List<string> fails = new();
    readonly TouchSlot[] slots = new TouchSlot[TouchLayout.Slots];
    readonly TouchLayout layout = new();
    TouchReader reader;
    SubViewport viewport;
    TouchView view;
    IEnumerator<bool> run;
    string shots;
    int wait;

    static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    void Check(bool ok, string what) { if (!ok) { fails.Add(what); GD.PrintErr("touch align: " + what); } }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot-dir") shots = args[i + 1];
        for (int i = 0; i < slots.Length; i++) slots[i] = new TouchSlot();
        reader = new TouchReader(layout);
        AddChild(viewport = new SubViewport { TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always });
        viewport.AddChild(view = new TouchView(layout, reader, slots, null));
        run = Run();
    }

    public override void _Process(double delta)
    {
        view.Sync();
        if (--wait > 0) return;
        if (run.MoveNext()) { wait = 4; return; }
        GD.Print($"touch align: {(fails.Count == 0 ? "PASS" : "FAIL " + fails.Count)}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    IEnumerator<bool> Run()
    {
        var white = Image.CreateEmpty(60, 60, false, Image.Format.Rgba8);
        white.Fill(Colors.White);
        var icon = ImageTexture.CreateFromImage(white);
        foreach (var s in Screens)
            foreach (var (mirrored, corner) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                string at = $"{s.W}x{s.H} {s.Size} %{(mirrored ? " left-handed" : "")}{(corner ? " in the free corner" : "")}";
                float unit = s.W == 3120 ? 1.5f : s.H < 1080 ? s.H / 1080f : 1f;
                viewport.Size = new Vector2I(s.W, s.H);
                layout.Resolve(s.W, s.H, s.Dpi, s.Size, mirrored, s.Left, 0f, s.Right, 0f, new TouchFloor(unit, corner));
                for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) layout.Show(b, true);
                Places(at, s.Left, s.Right);
                float worst = 0f;

                Slots(t => t.Empty = true);
                view.DashSlot = view.ItemSlot[0] = view.ItemSlot[1] = -1;
                for (int page = 0; page < TouchLayout.Pages; page++)
                {
                    while (reader.Page != page) reader.TurnPage(1, 0);
                    yield return true;
                    var img = viewport.GetTexture().GetImage();
                    if (page == 0) Save(img, s.W, s.H, s.Size, mirrored, corner ? "corner-glyphs" : "glyphs");
                    foreach (var b in page > 0 ? new[] { TouchButton.Page } : new[] { TouchButton.Attack, TouchButton.Jump, TouchButton.Interact, TouchButton.NextTarget, TouchButton.Page })
                        Centred(img, b, $"{at}: {b} page {page + 1}", 0.80f, ref worst);
                }
                while (reader.Page != 0) reader.TurnPage(1, 0);

                (view.DashSlot, view.ItemSlot[0], view.ItemSlot[1]) = (8, 9, 10);
                foreach (int seconds in new[] { 1, 7, 24, 180 })
                {
                    Slots(t => (t.Empty, t.Icon, t.Count, t.Cool, t.CoolTotal, t.Reason) = (false, null, -1, seconds, seconds, SlotDisableReason.Cooldown));
                    yield return true;
                    var img = viewport.GetTexture().GetImage();
                    if (seconds == 24) Save(img, s.W, s.H, s.Size, mirrored, corner ? "corner-cooldown" : "cooldown");
                    foreach (var b in SlotButtons()) Centred(img, b, $"{at}: {b} cooldown {seconds}", 0.80f, ref worst);
                }

                // the count is centred across the button, near its lower rim
                Slots(t => (t.Icon, t.Count, t.Cool, t.CoolTotal) = (null, 48, 0f, 0f));
                yield return true;
                var counted = viewport.GetTexture().GetImage();
                foreach (var b in SlotButtons())
                {
                    var box = Bright(counted, b, 0.86f);
                    float dx = box.GetCenter().X - layout.X(b);
                    worst = Math.Max(worst, Math.Abs(dx));
                    Check(box.Size.X > 0 && Math.Abs(dx) <= 1f && box.End.Y <= layout.Y(b) + layout.Radius(b) * 0.92f, $"{at}: {b} count off by {F(dx)}, {box}");
                }

                Slots(t => (t.Icon, t.Count) = (icon, -1));
                yield return true;
                var filled = viewport.GetTexture().GetImage();
                foreach (var b in SlotButtons()) Centred(filled, b, $"{at}: {b} icon", 0.93f, ref worst);
                GD.Print($"touch align: {at}: worst centre {F(worst)} px");
            }
    }

    static IEnumerable<TouchButton> SlotButtons()
    {
        for (var b = TouchButton.Slot1; b <= TouchButton.Slot8; b++) yield return b;
        yield return TouchButton.Dash;
        yield return TouchButton.Item1;
        yield return TouchButton.Item2;
    }

    void Slots(Action<TouchSlot> set)
    {
        foreach (var t in slots) set(t);
        view.SlotVersion++;
    }

    void Save(Image img, int w, int h, int size, bool mirrored, string what)
    {
        if (shots != null) img.SavePng($"{shots}/align-{w}x{h}-{size}{(mirrored ? "L" : "R")}-{what}.png");
    }

    /// <summary>The box of the light pixels in a button, to <paramref name="part"/> of its radius (its rim lies outside).</summary>
    Rect2 Bright(Image img, TouchButton b, float part)
    {
        float cx = layout.X(b), cy = layout.Y(b), r = layout.Radius(b) * part;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = Math.Max(0, (int)(cy - r)); y <= Math.Min(img.GetHeight() - 1, (int)(cy + r)); y++)
            for (int x = Math.Max(0, (int)(cx - r)); x <= Math.Min(img.GetWidth() - 1, (int)(cx + r)); x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                if (dx * dx + dy * dy > r * r) continue;
                var p = img.GetPixel(x, y);
                if (p.A < 0.5f || p.Luminance < 0.45f) continue;
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
            }
        return x1 < 0 ? new Rect2() : new Rect2(x0, y0, x1 + 1 - x0, y1 + 1 - y0);
    }

    void Centred(Image img, TouchButton b, string what, float part, ref float worst)
    {
        var box = Bright(img, b, part);
        var off = box.GetCenter() - new Vector2(layout.X(b), layout.Y(b));
        if (box.Size.X > 0f) worst = Math.Max(worst, Math.Max(Math.Abs(off.X), Math.Abs(off.Y)));
        Check(box.Size.X > 0f && Math.Abs(off.X) <= 1f && Math.Abs(off.Y) <= 1f, $"{what} off by {F(off.X)}, {F(off.Y)} ({box})");
    }

    float Gap(TouchButton a, TouchButton b) =>
        new Vector2(layout.X(a) - layout.X(b), layout.Y(a) - layout.Y(b)).Length() - layout.Radius(a) - layout.Radius(b);

    void Places(string at, float left, float right)
    {
        var gaps = new List<float>();
        foreach (var ring in layout.MenuByStick ? CornerRings : Rings)
        {
            Check(ring.All(b => layout.Radius(b) == layout.Radius(ring[0])), $"{at}: the ring of {ring[0]} has one size");
            for (int i = 1; i < ring.Length; i++) gaps.Add(Gap(ring[i - 1], ring[i]));
        }
        float along = gaps.Min(), most = gaps.Max();
        gaps.Clear();
        gaps.Add(Gap(TouchButton.Slot2, TouchButton.Slot5));
        gaps.Add(Gap(TouchButton.Slot5, TouchButton.Attack));
        gaps.Add(layout.MenuByStick ? Gap(TouchButton.Slot8, TouchButton.Page) : Gap(TouchButton.Slot4, TouchButton.Page));
        Check(most - along <= 2f, $"{at}: gaps along the rings {F(along)} to {F(most)}");
        Check(gaps.Max() - gaps.Min() <= 2f && Math.Abs(gaps.Max() - most) <= 2f, $"{at}: gaps between the rings {F(gaps.Min())} to {F(gaps.Max())}");
        Check(layout.MenuByStick || Math.Abs(layout.Y(TouchButton.Page) - layout.Y(TouchButton.Slot4)) <= 1f, $"{at}: the page button is level with slot 4");
        float closest = float.MaxValue, lowest = float.MaxValue, edge = float.MaxValue, inset = Math.Max(left, right);
        for (var a = TouchButton.Slot1; a < TouchButton.Cancel; a++)
        {
            for (var b = a + 1; b < TouchButton.Cancel; b++) closest = Math.Min(closest, Gap(a, b));
            edge = Math.Min(edge, (layout.Mirrored ? layout.X(a) : layout.Width - layout.X(a)) - layout.Radius(a) - inset);
            lowest = Math.Min(lowest, layout.Height - layout.Y(a) - layout.Radius(a));
        }
        Check(closest > 0f, $"{at}: two buttons touch, gap {F(closest)}");
        Check(edge >= 0f, $"{at}: a button lies {F(-edge)} px over the safe edge");
        float big = (layout.Mirrored ? layout.PivotPxX : layout.Width - layout.PivotPxX) - inset;
        if (layout.MenuByStick)
        {
            // the large button's own margins: the side's and the one to the experience bars
            float bars = 31f * (layout.Width == 3120 ? 1.5f : layout.Height < 1080 ? layout.Height / 1080f : 1f), r = layout.Radius(TouchButton.Slot1);
            Check(layout.Height - bars - layout.Y(TouchButton.Slot1) - r >= TouchLayout.GapMm * layout.PxPerMm * layout.Scale - 1f, $"{at}: the large button lies on the experience bars");
            GD.Print($"touch align: {at}: the large button is {F(big - r)} px from the side and {F(layout.Height - layout.Y(TouchButton.Slot1) - r)} from the bottom");
        }
        GD.Print($"touch align: {at}: scale {layout.Scale.ToString("0.00", CultureInfo.InvariantCulture)}, gaps along {F(along)}-{F(most)}, between rings {F(gaps.Min())}-{F(gaps.Max())}, "
            + $"closest pair {F(closest)}, side margin {F(edge)}, large button's centre {F(big)} from the side, lowest edge {F(lowest)}");
    }
}
