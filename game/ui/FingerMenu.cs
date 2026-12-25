using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>Port extension, not in the client: the small menu a long press opens on something that has a double or a right click
/// (<see cref="PhoneWindows"/>). Drawn by hand, over the tooltip; it takes no mouse, the fingers are passed to it.</summary>
public partial class FingerMenu : CanvasLayer
{
    public const int DoubleClick = 1, RightClick = 2;
    const float RowMm = 9f, WideMm = 34f, TextMm = 2.8f, GapMm = 2f, SideMm = 3f;
    static readonly Color Back = new(0.09f, 0.1f, 0.13f, 0.96f), Lit = new(0.25f, 0.33f, 0.47f), Line = new(1f, 1f, 1f, 0.16f);

    readonly Node2D face = new();
    readonly int[] rows = new int[2];
    readonly string[] words = new string[2];
    int count, lit = -1, finger = -1;
    float mm = 1f;
    int px;
    Rect2 box;
    Font font;

    /// <summary>The point the menu is for.</summary>
    public Vector2 At { get; private set; }

    public FingerMenu()
    {
        Layer = UiCanvasOrder.FingerMenu;
        Visible = false;
    }

    public override void _EnterTree()
    {
        font = UiAssets.ControlFont(ThemeDB.FallbackFont);
        if (face.GetParent() != null) return;
        face.Draw += Paint;
        AddChild(face);
    }

    /// <summary>What a row says. It names no button of a mouse, and no second tap: two taps are never a double click here.</summary>
    static string Words(int row) =>
        UiAssets.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Str(row == DoubleClick ? "$s_ms2godot_touch_main" : "$s_ms2godot_touch_other");

    /// <summary>Where a row's words come from; the check gives longer ones, as another language may have.</summary>
    internal System.Func<int, string> Say = Words;

    /// <summary>The words of the rows, from the top.</summary>
    public IEnumerable<string> Shown => words.Take(count);

    /// <summary>Where the menu is, and how wide its longest row is written, for the check.</summary>
    internal Rect2 Box => box;
    internal float Written => Shown.Max(Wide);

    float Wide(string text) => font.GetStringSize(text, HorizontalAlignment.Left, -1f, px).X;

    public void Open(Vector2 at, bool twice, bool right, float pxPerMm, FitBox area)
    {
        (At, mm, lit, finger, count) = (at, pxPerMm, -1, -1, 0);
        if (twice) rows[count++] = DoubleClick;
        if (right) rows[count++] = RightClick;
        for (int i = 0; i < count; i++) words[i] = Say(rows[i]);
        Lay(at, area);
        Visible = true;
        face.QueueRedraw();
    }

    /// <summary>The menu's place: as wide as its words need in the player's text size.</summary>
    void Lay(Vector2 at, FitBox area)
    {
        px = Mathf.RoundToInt(TextMm * mm * Settings.TextSize / 100f);
        float wide = WideMm * mm;
        for (int i = 0; i < count; i++) wide = Mathf.Max(wide, Wide(words[i]) + 2f * SideMm * mm);
        var size = new Vector2(Mathf.Min(wide, area.Right - area.X), RowMm * count * mm);
        var most = new Vector2(area.Right, area.Bottom) - size;
        // under the finger, or over it where the screen ends
        float y = at.Y + GapMm * mm;
        if (y > most.Y) y = at.Y - GapMm * mm - size.Y;
        box = new Rect2(new Vector2(Mathf.Clamp(at.X - size.X / 2f, area.X, Mathf.Max(area.X, most.X)), Mathf.Max(area.Y, y)).Round(), size.Round());
    }

    public void Close()
    {
        Visible = false;
        finger = lit = -1;
    }

    int RowAt(Vector2 at) => box.HasPoint(at) ? Mathf.Min((int)((at.Y - box.Position.Y) / (box.Size.Y / count)), count - 1) : -1;

    /// <summary>A finger lands: on a row it lights it, beside the menu it closes it.</summary>
    public void Press(int id, Vector2 at)
    {
        if (finger >= 0) return;
        finger = id;
        lit = RowAt(at);
        face.QueueRedraw();
    }

    /// <summary>The finger lifts: the row it landed on when it is still there, 0 for none. The menu closes.</summary>
    public int Lift(int id, Vector2 at, bool lost)
    {
        if (id != finger) return 0;
        int row = lost ? -1 : RowAt(at), pick = row >= 0 && row == lit ? rows[row] : 0;
        Close();
        return pick;
    }

    void Paint()
    {
        face.DrawRect(box, Back);
        float high = box.Size.Y / count;
        float down = (high - font.GetHeight(px)) / 2f + font.GetAscent(px);
        for (int i = 0; i < count; i++)
        {
            var row = new Rect2(box.Position + new Vector2(0f, high * i), new Vector2(box.Size.X, high));
            if (i == lit) face.DrawRect(row, Lit);
            if (i > 0) face.DrawLine(row.Position, row.Position + new Vector2(row.Size.X, 0f), Line);
            face.DrawString(font, row.Position + new Vector2(0f, down), words[i],
                HorizontalAlignment.Center, row.Size.X, px);
        }
        face.DrawRect(box, Line, false);
    }
}
