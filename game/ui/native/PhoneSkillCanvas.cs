using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone skill window's picture: its parts, and the round buttons of the touch controls under the quick slots' icons.</summary>
sealed partial class PhoneSkillCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneSkillCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneSkillWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();

    static readonly Color Disc = new(0.06f, 0.08f, 0.1f, 0.85f), Rim = new(1, 1, 1, 0.45f), Faint = new(1, 1, 1, 0.22f), Sign = new(1, 1, 1, 0.6f);
    const int Points = 64, Dashes = 16;
    static readonly Vector2[] unit = Circle();
    readonly Vector2[] ring = new Vector2[Points + 1];
    readonly Vector2[] dash = new Vector2[2 * Dashes];
    readonly Color[] one = new Color[1];

    static Vector2[] Circle()
    {
        var a = new Vector2[Points + 1];
        for (int i = 0; i <= Points; i++) a[i] = Vector2.FromAngle(Mathf.Tau * i / Points);
        return a;
    }

    public PhoneSkillCanvas(PhoneSkillHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(SkillCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        look.Clear();
        if (Window.PictureOf(part.Binding) is not { Length: > 0 } icon) return null;
        (look.Icon, look.Empty) = (icon, false);
        return look;
    }

    protected override void DrawPicture(PhoneArea area, DrawLayer layer)
    {
        if (area != Window.Arc) return;
        int line = Window.M.S(5);
        foreach (var d in Window.Discs)
        {
            float r = d.Box.W / 2f;
            var c = new Vector2(d.Box.X + r, d.Box.Y + r);
            RenderingServer.CanvasItemAddCircle(layer.Id, c, r, d.Quick < 0 ? new Color(Disc, 0.5f) : Disc, true);
            one[0] = d.Quick < 0 ? Faint : Rim;
            if (!d.Empty)
            {
                for (int i = 0; i <= Points; i++) ring[i] = c + unit[i] * (r - line / 2f);
                RenderingServer.CanvasItemAddPolyline(layer.Id, ring, one, line, true);
                continue;
            }
            // an empty slot: a broken ring and a plus
            for (int i = 0; i < Dashes; i++)
            {
                float a = Mathf.Tau * i / Dashes;
                dash[2 * i] = c + Vector2.FromAngle(a) * (r - line / 2f);
                dash[2 * i + 1] = c + Vector2.FromAngle(a + Mathf.Tau / Dashes * 0.58f) * (r - line / 2f);
            }
            RenderingServer.CanvasItemAddMultiline(layer.Id, dash, one, line, true);
            float arm = Mathf.Round(r * 0.26f);
            RenderingServer.CanvasItemAddLine(layer.Id, c - new Vector2(arm, 0), c + new Vector2(arm, 0), Sign, line, true);
            RenderingServer.CanvasItemAddLine(layer.Id, c - new Vector2(0, arm), c + new Vector2(0, arm), Sign, line, true);
        }
    }
}
