using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>What the touch controls show and do for one quick slot; filled by HudScene.Touch when the slot changes.</summary>
public sealed class TouchSlot
{
    public int SkillId, ItemId;
    public long ItemUid;
    public uint Effective;
    public int Level;
    public bool Empty = true, IsItem, IconAsked;
    public TouchSkill Skill;
    public Texture2D Icon;
    /// <summary>How far the visible picture's middle is from the image's, in shares of the image.</summary>
    public Vector2 IconOff;
    /// <summary>The item count or the charges left, -1 for neither.</summary>
    public int Count = -1;
    public SlotDisableReason Reason;
    public float Cool, CoolTotal;
}

/// <summary>A canvas item whose picture is drawn by its owner.</summary>
public sealed partial class TouchPaint : Node2D
{
    readonly Action draw;
    public TouchPaint(string name, Action draw) { Name = name; this.draw = draw; }
    public override void _Draw() => draw();
}

/// <summary>
/// Port extension, not in the client: the touch controls' picture (HudScene.Touch) in canvas items, each drawn only when
/// what it shows changes: the buttons that stay, the ones that go faint, the cooldowns over them, the pages' dots, and what follows a finger (the stick, the aim, the cancel mark,
/// the target's ring). No node per button and no allocation in a frame.
/// </summary>
public sealed partial class TouchView : Node2D
{
    static readonly Color Disc = new(0.03f, 0.04f, 0.07f, 0.72f);
    static readonly Color Rim = new(0.62f, 0.55f, 0.40f, 0.85f);
    static readonly Color EmptyRim = new(0.45f, 0.45f, 0.50f, 0.55f);
    static readonly Color Gold = new(1.00f, 0.84f, 0.38f, 1.00f);
    static readonly Color Glow = new(1.00f, 0.78f, 0.25f, 0.35f);
    static readonly Color Glyph = new(0.92f, 0.88f, 0.76f, 0.95f);
    static readonly Color Shade = new(0f, 0f, 0f, 0.62f);
    static readonly Color Shadow = new(0f, 0f, 0f, 0.90f);
    static readonly Color White = new(1f, 1f, 1f, 1f);
    static readonly Color Gray = new(0.38f, 0.38f, 0.42f, 1f);
    static readonly Color CancelRed = new(0.90f, 0.28f, 0.22f, 0.95f);
    static readonly Color AimFill = new(0.45f, 0.80f, 1.00f, 0.90f);
    static readonly Color DotRim = new(0f, 0f, 0f, 0.60f), DotRest = new(0.92f, 0.88f, 0.76f, 0.55f);
    static readonly Color TargetRed = new(1.00f, 0.36f, 0.24f, 0.95f);

    const int RoundPoints = 28;
    /// <summary>The aim arrow's length in the field for a skill with no fixed landing spot.</summary>
    const float ArrowLength = 300f;

    static readonly string[] Numbers = new string[1000];
    static string NumberText(int n) => Numbers[Math.Clamp(n, 0, 999)] ??= Math.Clamp(n, 0, 999).ToString(System.Globalization.CultureInfo.InvariantCulture);
    static readonly string[] PageTexts = { "1/3", "2/3", "3/3" };

    readonly TouchLayout layout;
    readonly TouchReader reader;
    readonly TouchSlot[] slots;
    readonly UiAssets assets;
    readonly Dictionary<string, (Texture2D Tex, Vector2 Off)> icons = new();
    readonly TouchPaint fading, cool, dots, live;
    readonly Vector2[] unit = new Vector2[RoundPoints], round = new Vector2[RoundPoints], uvs = new Vector2[RoundPoints], iconUvs = new Vector2[RoundPoints], ring = new Vector2[RoundPoints + 1];
    readonly Vector2[] tri = new Vector2[3];
    readonly Color[] one = new Color[1];
    readonly int[] coolDrawn = new int[TouchLayout.Buttons];
    readonly Dictionary<(string, int), Rect2> inks = new();
    Font font;
    int drawnLayout = -1, drawnReader = -1, drawnSlots = -1, drawnPressed = -1, liveReader = -1, liveStick = -1;
    bool liveWorld, drawnCancel;

    /// <summary>The quick slots of the dash and the two small buttons, -1 for none; the slot the chain place shows.</summary>
    public int DashSlot = -1, ChainSlot = -1;
    public readonly int[] ItemSlot = { -1, -1 };
    /// <summary>What the interact button would do now.</summary>
    public string InteractText = "";
    /// <summary>Goes up when a slot or one of the fields above changed.</summary>
    public int SlotVersion;

    /// <summary>The field's camera, the own player's feet and the marked target's, for the frame.</summary>
    public Camera3D Camera;
    public Vector3 PlayerAt, TargetAt, AimDirection;
    public float TargetRadius;
    public bool HasTarget;

    public TouchView(TouchLayout layout, TouchReader reader, TouchSlot[] slots, UiAssets assets)
    {
        (this.layout, this.reader, this.slots, this.assets) = (layout, reader, slots, assets);
        Name = "TouchView";
        for (int i = 0; i < RoundPoints; i++)
        {
            float a = Mathf.Tau * i / RoundPoints;
            unit[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            uvs[i] = new Vector2(0.5f, 0.5f) + unit[i] * 0.5f;
        }
        AddChild(fading = new TouchPaint("Fading", DrawFading));
        fading.AddChild(cool = new TouchPaint("Cooldowns", DrawCooldowns));
        AddChild(dots = new TouchPaint("Pages", DrawDots));
        AddChild(live = new TouchPaint("Live", DrawLive));
    }

    float strength = 1f;

    /// <summary>How strong the skills show (<see cref="TouchFade"/>); what they do does not change with it.</summary>
    public float Strength
    {
        get => strength;
        set
        {
            if (value == strength) return;
            strength = value;
            fading.Modulate = new Color(1f, 1f, 1f, value);
            dots.Modulate = new Color(1f, 1f, 1f, Mathf.Clamp((value - TouchFade.Least) / (1f - TouchFade.Least), 0f, 1f));
        }
    }

    public override void _EnterTree() => font = UiAssets.ControlFont(ThemeDB.FallbackFont);

    /// <summary>A slot's picture, and how far to move it so that what is visible of it sits in the middle of a button.</summary>
    public Texture2D IconOf(string path, bool item, out Vector2 off)
    {
        off = default;
        if (assets == null || string.IsNullOrEmpty(path)) return null;
        if (!icons.TryGetValue(path, out var icon) || (icon.Tex != null && !IsInstanceValid(icon.Tex)))
        {
            string entry = ChatEmoticonTable.ResourceImageEntry(ChatEmoticonTable.ImageUrlPath(path));
            icon.Tex = assets.ImageFile(entry);
            var (used, size) = icon.Tex == null ? default : assets.ImageInk(entry);
            icon.Off = IconOffOf(used, size, item);
            icons[path] = icon;
        }
        off = icon.Off;
        return icon.Tex;
    }

    /// <summary>
    /// A skill's picture is a hexagon of 44x50 in an image of 60x60, a few of them 1 or 2 pixels off the middle. One with a badge
    /// on its rim is larger and stays where it is: its hexagon is in the middle already.
    /// </summary>
    static Vector2 IconOffOf(Rect2I used, Vector2I size, bool item)
    {
        if (size.X <= 0 || size.Y <= 0 || used.Size.X <= 0) return default;
        if (!item && (used.Size.X * 60 > 46 * size.X || used.Size.Y * 60 > 52 * size.Y)) return default;
        return ((Vector2)used.Position + (Vector2)used.Size * 0.5f) / size - new Vector2(0.5f, 0.5f);
    }

    /// <summary>The quick slot a button shows now, -1 for none.</summary>
    public int SlotOn(TouchButton b)
    {
        if (b is >= TouchButton.Slot1 and <= TouchButton.Slot8)
        {
            int s = layout.SlotOf((int)b, reader.Page);
            return s >= 0 && s == reader.ChainPlace && ChainSlot >= 0 ? ChainSlot : s;
        }
        return b switch { TouchButton.Dash => DashSlot, TouchButton.Item1 => ItemSlot[0], TouchButton.Item2 => ItemSlot[1], _ => -1 };
    }

    /// <summary>Once a frame while the controls are up: redraws the items whose content changed.</summary>
    public void Sync()
    {
        int pressed = 0;
        for (int i = 0; i < TouchLayout.Buttons; i++) if (reader.Pressed((TouchButton)i)) pressed |= 1 << i;
        bool all = layout.Version != drawnLayout;
        if (all || reader.Version != drawnReader || SlotVersion != drawnSlots || pressed != drawnPressed || reader.CanCancel != drawnCancel)
        {
            if (drawnCancel != reader.CanCancel) cool.QueueRedraw();
            drawnCancel = reader.CanCancel;
            (drawnLayout, drawnReader, drawnSlots, drawnPressed) = (layout.Version, reader.Version, SlotVersion, pressed);
            QueueRedraw();
            fading.QueueRedraw();
            dots.QueueRedraw();
        }
        bool coolChanged = all;
        for (int i = 0; i < TouchLayout.Buttons; i++)
        {
            int c = CoolState((TouchButton)i);
            if (c == coolDrawn[i]) continue;
            coolDrawn[i] = c;
            coolChanged = true;
        }
        if (coolChanged) cool.QueueRedraw();
        bool world = HasTarget || reader.CanCancel;     // follows the camera and the player
        if (all || world || liveWorld || reader.StickVersion != liveStick || reader.Version != liveReader)
        {
            (liveWorld, liveStick, liveReader) = (world, reader.StickVersion, reader.Version);
            live.QueueRedraw();
        }
    }

    /// <summary>A button's cooldown as drawn: the slot, the sweep in 1/90 and the seconds shown; 0 for none.</summary>
    int CoolState(TouchButton b)
    {
        int s = layout.Shown(b) ? SlotOn(b) : -1;
        if (s < 0 || slots[s].Empty || slots[s].Cool <= 0f) return 0;
        var t = slots[s];
        int sweep = t.CoolTotal > 0f ? (int)(Math.Clamp(t.Cool / t.CoolTotal, 0f, 1f) * 90f) : 90;
        return (s + 1) << 20 | sweep << 12 | Math.Min(999, (int)Math.Ceiling(t.Cool));
    }

    bool Covered(TouchButton b) => drawnCancel && layout.UnderCancel(b);

    Vector2 At(TouchButton b) => new(layout.X(b), layout.Y(b));

    // ---- the buttons ----

    public override void _Draw()
    {
        for (int i = 0; i < TouchLayout.Buttons; i++) if (!Fades((TouchButton)i)) DrawButton(this, (TouchButton)i);
        if (layout.Shown(TouchButton.Interact) && InteractText.Length > 0 && !Covered(TouchButton.Interact))
        {
            float r = layout.Radius(TouchButton.Interact);
            Text(this, InteractText, At(TouchButton.Interact) - new Vector2(0f, r + layout.PxPerMm * 1.8f), layout.PxPerMm * 2.4f, White, layout.PxPerMm * 34f);
        }
    }

    /// <summary>The skills, the dodge and the items go faint outside a fight; the attack, the jump and what can be used now stay.</summary>
    static bool Fades(TouchButton b) => b is <= TouchButton.Slot8 or TouchButton.Dash or TouchButton.Item1 or TouchButton.Item2;

    void DrawFading()
    {
        for (int i = 0; i < TouchLayout.Buttons; i++) if (Fades((TouchButton)i)) DrawButton(fading, (TouchButton)i);
    }

    void DrawButton(CanvasItem on, TouchButton b)
    {
        if (b == TouchButton.Cancel || !layout.Shown(b) || Covered(b)) return;
        var c = At(b);
        float r = layout.Radius(b), line = Mathf.Max(1f, r * 0.06f);
        bool down = (drawnPressed & 1 << (int)b) != 0;
        if (down) on.DrawCircle(c, r * 1.12f, Glow);
        on.DrawCircle(c, r, Disc);
        int s = SlotOn(b);
        bool empty = b <= TouchButton.Slot8 && (s < 0 || slots[s].Empty);
        if (s >= 0 && !slots[s].Empty) DrawSlot(on, slots[s], c, r);
        else if (!empty) DrawGlyph(on, b, c, r);
        on.DrawArc(c, r, 0f, Mathf.Tau, 40, down ? Gold : empty ? EmptyRim : Rim, line, true);
        if (b <= TouchButton.Slot8 && s >= 0 && s == ChainSlot && reader.Page == 0 && (int)b == reader.ChainPlace)
            on.DrawArc(c, r * 0.90f, 0f, Mathf.Tau, 40, Gold, line, true);
    }

    /// <summary>A dot for each page outside the ring; gone while the skills are faint.</summary>
    void DrawDots()
    {
        if (!layout.IsCompact) return;
        for (int i = 0; i < layout.PageCount; i++)
        {
            var (x, y, r) = layout.Dot(i);
            dots.DrawCircle(new Vector2(x, y), r * 1.45f, DotRim);
            dots.DrawCircle(new Vector2(x, y), r, i == reader.Page ? Gold : DotRest);
        }
    }

    void DrawSlot(CanvasItem on, TouchSlot t, Vector2 c, float r)
    {
        var tint = t.Reason is SlotDisableReason.None or SlotDisableReason.Cooldown ? White : Gray;
        if (t.Icon != null && IsInstanceValid(t.Icon))
        {
            for (int i = 0; i < RoundPoints; i++) (round[i], iconUvs[i]) = (c + unit[i] * (r * 0.92f), uvs[i] + t.IconOff);
            one[0] = tint;
            on.DrawPolygon(round, one, iconUvs, t.Icon);
        }
        if (t.Count >= 0)
            Text(on, NumberText(t.Count), c + new Vector2(0f, r * 0.62f), r * 0.52f, White);
    }

    void DrawGlyph(CanvasItem on, TouchButton b, Vector2 c, float r)
    {
        float w = Mathf.Max(1.5f, r * 0.12f), g = r * 0.5f;
        switch (b)
        {
            case TouchButton.Attack:        // a sword
                on.DrawLine(c + new Vector2(-g, g), c + new Vector2(g, -g), Glyph, w * 1.4f, true);
                on.DrawLine(c + new Vector2(-g * 0.85f, 0f), c + new Vector2(0f, g * 0.85f), Glyph, w, true);
                break;
            case TouchButton.Jump:          // two chevrons up
                Chevron(on, c + new Vector2(0f, -g * 0.4f), g, w);
                Chevron(on, c + new Vector2(0f, g * 0.4f), g, w);
                break;
            case TouchButton.Interact:      // an open palm: a ring with a dot
                on.DrawArc(c, g, 0f, Mathf.Tau, 32, Glyph, w, true);
                on.DrawCircle(c, g * 0.38f, Glyph);
                break;
            case TouchButton.NextTarget:    // a cross hair
                on.DrawArc(c, g * 0.75f, 0f, Mathf.Tau, 32, Glyph, w, true);
                on.DrawLine(c + new Vector2(-g * 1.2f, 0f), c + new Vector2(-g * 0.35f, 0f), Glyph, w, true);
                on.DrawLine(c + new Vector2(g * 0.35f, 0f), c + new Vector2(g * 1.2f, 0f), Glyph, w, true);
                on.DrawLine(c + new Vector2(0f, -g * 1.2f), c + new Vector2(0f, -g * 0.35f), Glyph, w, true);
                on.DrawLine(c + new Vector2(0f, g * 0.35f), c + new Vector2(0f, g * 1.2f), Glyph, w, true);
                break;
            case TouchButton.Page:
                Text(on, PageTexts[Math.Clamp(reader.Page, 0, 2)], c, r * 0.8f, reader.Page == 0 ? Glyph : Gold);
                break;
        }
    }

    void Chevron(CanvasItem on, Vector2 c, float g, float w)
    {
        on.DrawLine(c + new Vector2(-g, g * 0.4f), c + new Vector2(0f, -g * 0.4f), Glyph, w, true);
        on.DrawLine(c + new Vector2(0f, -g * 0.4f), c + new Vector2(g, g * 0.4f), Glyph, w, true);
    }

    // ---- the cooldowns ----

    void DrawCooldowns()
    {
        for (int i = 0; i < TouchLayout.Buttons; i++)
        {
            int state = coolDrawn[i];
            if (state == 0 || Covered((TouchButton)i)) continue;
            var c = At((TouchButton)i);
            float r = layout.Radius((TouchButton)i) * 0.92f, left = (state >> 12 & 0xff) / 90f;
            // the dark part is what is left, and shrinks clockwise from the top
            if (left > 0f) cool.DrawArc(c, r * 0.5f, -Mathf.Pi * 0.5f + Mathf.Tau * (1f - left), Mathf.Pi * 1.5f, 40, Shade, r);
            Text(cool, NumberText(state & 0xfff), c, r * 0.9f, White);
        }
    }

    // ---- what follows a finger ----

    void DrawLive()
    {
        if (HasTarget) DrawGroundRing(TargetAt, TargetRadius, TargetRed);
        if (reader.CanCancel) DrawAim();
        if (reader.StickHeld)
        {
            var c = new Vector2(reader.StickBaseX, reader.StickBaseY);
            float r = layout.StickRadius;
            live.DrawCircle(c, r, new Color(Disc, 0.40f));
            live.DrawArc(c, r, 0f, Mathf.Tau, 48, Rim, Mathf.Max(1f, r * 0.04f), true);
            var knob = c + new Vector2(reader.StickX, -reader.StickY) * (reader.StickLean * r);
            live.DrawCircle(knob, r * 0.42f, new Color(Glyph, 0.80f));
        }
        if (reader.TakenSlot >= 0)
        {
            var c = new Vector2(reader.TakenX, reader.TakenY);
            float r = layout.Radius(TouchButton.Slot1);
            live.DrawCircle(c, r, Disc);
            DrawSlot(live, slots[reader.TakenSlot], c, r);
            live.DrawArc(c, r, 0f, Mathf.Tau, 40, reader.TakenOff ? CancelRed : Rim, Mathf.Max(1.5f, r * .06f), true);
        }
        if (!reader.CanCancel) return;
        var at = At(TouchButton.Cancel);
        float cr = layout.Radius(TouchButton.Cancel) * (reader.OnCancel ? 1.15f : 1f), g = cr * 0.42f, w = Mathf.Max(1.5f, cr * 0.12f);
        live.DrawCircle(at, cr, reader.OnCancel ? CancelRed : Disc);
        live.DrawArc(at, cr, 0f, Mathf.Tau, 40, CancelRed, w, true);
        live.DrawLine(at + new Vector2(-g, -g), at + new Vector2(g, g), White, w, true);
        live.DrawLine(at + new Vector2(-g, g), at + new Vector2(g, -g), White, w, true);
    }

    /// <summary>The held slot's aim in the field: an arrow in the direction, and for a skill that lands ahead of the caster the
    /// circle at its landing spot.</summary>
    void DrawAim()
    {
        if (reader.OnCancel || reader.AimSlot < 0 || AimDirection == Vector3.Zero || Camera == null) return;
        var t = slots[reader.AimSlot];
        if (t.Empty || t.IsItem) return;
        bool ground = t.Skill.Aim == TouchAim.Ground && t.Skill.Ahead > 0f;
        var tip = PlayerAt + AimDirection * (ground ? t.Skill.Ahead : ArrowLength);
        if (ground) DrawGroundRing(tip, Mathf.Max(40f, t.Skill.Radius), AimFill);
        if (Camera.IsPositionBehind(PlayerAt) || Camera.IsPositionBehind(tip)) return;
        Vector2 a = Camera.UnprojectPosition(PlayerAt), b = Camera.UnprojectPosition(tip), d = b - a;
        float n = d.Length(), w = Mathf.Max(2f, layout.PxPerMm * 0.5f), head = layout.PxPerMm * 2.4f;
        if (n < 1f) return;
        d /= n;
        live.DrawLine(a, ground ? b : b - d * head, AimFill, w, true);
        if (ground) return;
        var side = new Vector2(-d.Y, d.X) * (head * 0.6f);
        (tri[0], tri[1], tri[2]) = (b, b - d * head + side, b - d * head - side);
        one[0] = AimFill;
        live.DrawPolygon(tri, one);
    }

    void DrawGroundRing(Vector3 at, float radius, Color col)
    {
        if (Camera == null) return;
        for (int i = 0; i <= RoundPoints; i++)
        {
            var u = unit[i % RoundPoints];
            var p = at + new Vector3(u.X * radius, 2f, u.Y * radius);
            if (Camera.IsPositionBehind(p)) return;
            ring[i] = Camera.UnprojectPosition(p);
        }
        live.DrawPolyline(ring, col, Mathf.Max(2f, layout.PxPerMm * 0.45f), true);
    }

    /// <summary>One line with the middle of its visible glyphs on <paramref name="c"/>: a line box holds room above and below the
    /// letters, so centring the box leaves digits off the middle.</summary>
    void Text(CanvasItem on, string s, Vector2 c, float size, Color col, float width = 0f)
    {
        if (font == null || s.Length == 0) return;
        int px = UiAssets.ScaledControlSize(Mathf.Max(8, (int)size));
        if (!inks.TryGetValue((s, px), out var ink)) inks[(s, px)] = ink = InkOf(s, px);
        // too long for its room: smaller, so that it stays centred and whole
        if (width > 0f && ink.Size.X > width)
        {
            px = Mathf.Max(8, (int)(px * width / ink.Size.X));
            if (!inks.TryGetValue((s, px), out ink)) inks[(s, px)] = ink = InkOf(s, px);
        }
        var at = (c - ink.GetCenter()).Round();
        on.DrawString(font, at + new Vector2(1f, 1f), s, HorizontalAlignment.Left, -1f, px, Shadow);
        on.DrawString(font, at, s, HorizontalAlignment.Left, -1f, px, col);
    }

    /// <summary>The box the glyphs of a line fill, from its base line's left end; kept per text and size.</summary>
    Rect2 InkOf(string s, int px)
    {
        if (inks.Count >= 512) inks.Clear();
        var ts = TextServerManager.GetPrimaryInterface();
        using var line = new TextLine();
        line.AddString(s, font, px);
        var box = new Rect2();
        bool any = false;
        float pen = 0f;
        var gs = new Vector2I(px, 0);
        foreach (ref readonly var g in ShapedGlyphs.Read(ts, line.GetRid()))
        {
            if (g.FontRid.IsValid && g.Index != 0)
            {
                var part = new Rect2(new Vector2(pen, 0f) + g.Offset + ts.FontGetGlyphOffset(g.FontRid, gs, g.Index), ts.FontGetGlyphSize(g.FontRid, gs, g.Index));
                if (part.Size.X > 0f && part.Size.Y > 0f)
                {
                    box = any ? box.Merge(part) : part;
                    any = true;
                }
            }
            pen += g.Advance;
        }
        return any ? box : new Rect2(0f, -px * 0.7f, pen, px * 0.7f);
    }
}
