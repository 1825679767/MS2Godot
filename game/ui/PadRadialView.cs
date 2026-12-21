using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.ChatEmoticons;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: the pad radial menu's picture (<see cref="PadRadial"/>, HudScene.PadRadial) at the
/// screen's centre, in the HUD's stage units (<see cref="UiScale.For(Vector2)"/>) so it reads the same at 1280x720 and
/// 1920x1080: a dark disc, one framed icon per page entry round it in the stick's directions, the pointed one lit in the
/// quick slots' gold, and in the middle the page's group, its page number and the pointed entry's name. It draws only when
/// the menu changes (<see cref="Sync"/>): no per-frame work while it is up and still, none at all while it is down.
/// </summary>
public sealed partial class PadRadialView : Node2D
{
    // stage units (the HUD's 1280-wide stage)
    const float DiscRadius = 150f, RingRadius = 104f, Box = 46f, Icon = 40f, HubRadius = 50f;
    const int TitleSize = 13, NameSize = 15, PageSize = 12, LetterSize = 20;

    static readonly Color Disc = new(0.03f, 0.04f, 0.07f, 0.72f);
    /// <summary>The ring under the entries, over the disc, from the hub out past the entry boxes: what is behind the menu (a name
    /// plate, a bright effect) stays faint where the icons and the hub sit, while the disc's rim keeps the field visible.</summary>
    static readonly Color EntryRing = new(0.03f, 0.04f, 0.07f, 0.55f);
    static readonly Color DiscRim = new(0.62f, 0.55f, 0.40f, 0.85f);
    static readonly Color Hub = new(0.07f, 0.08f, 0.12f, 0.92f);
    static readonly Color BoxBack = new(0.10f, 0.11f, 0.15f, 0.95f);
    static readonly Color BoxRim = new(0.45f, 0.45f, 0.50f, 0.90f);
    static readonly Color PickRim = new(1.00f, 0.84f, 0.38f, 1.00f);
    static readonly Color PickGlow = new(1.00f, 0.78f, 0.25f, 0.35f);
    static readonly Color Title = new(0.86f, 0.80f, 0.64f, 1.00f);
    static readonly Color NameColor = new(1.00f, 1.00f, 1.00f, 1.00f);
    static readonly Color Shadow = new(0f, 0f, 0f, 0.90f);
    static readonly Color Arrow = new(0.86f, 0.80f, 0.64f, 0.90f);

    readonly PadRadial radial;
    readonly UiAssets assets;
    readonly string[] titles;
    readonly Dictionary<string, Texture2D> icons = new();
    Font font;
    int drawnVersion = -1;
    Vector2 drawnSize;

    public PadRadialView(PadRadial radial, UiAssets assets, string[] titles)
    {
        this.radial = radial;
        this.assets = assets;
        this.titles = titles;
        Name = "PadRadialView";
        Visible = false;
    }

    public override void _EnterTree() => font = UiAssets.ControlFont(ThemeDB.FallbackFont);

    /// <summary>Called by the HUD each frame the menu is up and once as it closes: a redraw only on a change of the menu or
    /// the window size.</summary>
    public void Sync()
    {
        if (!radial.IsOpen)
        {
            if (Visible) Visible = false;
            drawnVersion = radial.Version;
            return;
        }
        var size = GetViewportRect().Size;
        if (radial.Version == drawnVersion && size == drawnSize && Visible) return;
        drawnVersion = radial.Version;
        drawnSize = size;
        font = UiAssets.ControlFont(ThemeDB.FallbackFont);
        Visible = true;
        QueueRedraw();
    }

    Texture2D IconOf(string path)
    {
        if (assets == null || string.IsNullOrEmpty(path)) return null;
        if (!icons.TryGetValue(path, out var tex))
        {
            tex = assets.ImageFile(ChatEmoticonTable.ResourceImageEntry(ChatEmoticonTable.ImageUrlPath(path)));
            icons[path] = tex;
        }
        return tex != null && IsInstanceValid(tex) ? tex : null;
    }

    public override void _Draw()
    {
        if (!radial.IsOpen) return;
        float u = UiScale.For(drawnSize);
        var c = drawnSize * 0.5f;
        DrawCircle(c, DiscRadius * u, Disc);
        DrawArc(c, DiscRadius * u, 0f, Mathf.Tau, 64, DiscRim, Mathf.Max(1f, 1.5f * u), true);
        // from the hub out past the entry boxes: the band where the hub's text and the entries sit
        float ringOuter = RingRadius + (Box + 14f) * 0.5f;
        DrawArc(c, (HubRadius + ringOuter) * 0.5f * u, 0f, Mathf.Tau, 64, EntryRing, (ringOuter - HubRadius) * u, true);
        int n = radial.PageEntryCount;
        for (int i = 0; i < n; i++)
        {
            var (dx, dy) = PadRadial.DirectionOf(i, n);
            var at = c + new Vector2(dx, dy) * (RingRadius * u);
            var box = new Rect2(at - new Vector2(Box, Box) * (0.5f * u), new Vector2(Box, Box) * u);
            bool picked = i == radial.Selected;
            if (picked) DrawRect(box.Grow(4f * u), PickGlow, true);
            DrawRect(box, BoxBack, true);
            var e = radial.PageEntry(i);
            var tex = IconOf(e.IconPath);
            if (tex != null) DrawTextureRect(tex, new Rect2(at - new Vector2(Icon, Icon) * (0.5f * u), new Vector2(Icon, Icon) * u), false);
            else if (font != null && e.Label.Length > 0)
                Text(e.Label.Substring(0, 1), at + new Vector2(-Box * 0.5f * u, LetterSize * 0.35f * u), Box * u, (int)(LetterSize * u), NameColor);
            DrawRect(box, picked ? PickRim : BoxRim, false, Mathf.Max(1f, (picked ? 2f : 1f) * u));
        }
        DrawCircle(c, HubRadius * u, Hub);
        DrawArc(c, HubRadius * u, 0f, Mathf.Tau, 48, DiscRim, Mathf.Max(1f, 1f * u), true);
        if (font == null) return;
        int g = radial.PageGroup;
        float w = HubRadius * 2f * u;
        Text(g >= 0 && g < titles.Length ? titles[g] : "", c + new Vector2(-w * 0.5f, -12f * u), w, (int)(TitleSize * u), Title);
        var (index, of) = radial.PageInGroup();
        if (of > 1 || radial.PageCount > 1)
        {
            Text(of > 1 ? $"{index + 1}/{of}" : "", c + new Vector2(-w * 0.5f, 6f * u), w, (int)(PageSize * u), Title);
            float ax = 34f * u, ay = 2f * u, s = 5f * u;   // the d-pad sides' page arrows
            DrawLine(c + new Vector2(-ax, ay), c + new Vector2(-ax + s, ay - s), Arrow, Mathf.Max(1f, 1.5f * u), true);
            DrawLine(c + new Vector2(-ax, ay), c + new Vector2(-ax + s, ay + s), Arrow, Mathf.Max(1f, 1.5f * u), true);
            DrawLine(c + new Vector2(ax, ay), c + new Vector2(ax - s, ay - s), Arrow, Mathf.Max(1f, 1.5f * u), true);
            DrawLine(c + new Vector2(ax, ay), c + new Vector2(ax - s, ay + s), Arrow, Mathf.Max(1f, 1.5f * u), true);
        }
        string name = radial.SelectedEntry.Label ?? "";
        if (name.Length > 0)
        {
            float nw = DiscRadius * 2.4f * u;
            Text(name, c + new Vector2(-nw * 0.5f, (DiscRadius + 22f) * u), nw, (int)(NameSize * u), NameColor);
        }
    }

    void Text(string s, Vector2 at, float width, int size, Color col)
    {
        if (s.Length == 0) return;
        size = UiAssets.ScaledControlSize(Mathf.Max(8, size));
        DrawString(font, at + new Vector2(1f, 1f), s, HorizontalAlignment.Center, width, size, Shadow);
        DrawString(font, at, s, HorizontalAlignment.Center, width, size, col);
    }
}
