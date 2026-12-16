using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// Lightweight, non-interactive HUD overlay drawn right over <c>uimainplayerinfo</c> for opt-in Combat quickslot
/// feedback options. Completely dormant (<c>Visible = false</c>, <c>SetProcess(false)</c>, 0 B/frame) while every
/// option it renders is off (the default, matching the original client).
/// </summary>
public sealed partial class QuickSlotFeedbackOverlay : Control
{
    static readonly Color SpFill = new(0.14f, 0.48f, 1.00f, 0.34f);
    static readonly Color SpBorder = new(0.38f, 0.74f, 1.00f, 0.90f);
    static readonly Color SpTagText = new(0.68f, 0.90f, 1.00f, 1.00f);

    static readonly Color EpFill = new(1.00f, 0.54f, 0.08f, 0.34f);
    static readonly Color EpBorder = new(1.00f, 0.72f, 0.24f, 0.90f);
    static readonly Color EpTagText = new(1.00f, 0.86f, 0.48f, 1.00f);

    static readonly Color BuffFill = new(0.64f, 0.28f, 0.96f, 0.30f);
    static readonly Color BuffBorder = new(0.80f, 0.50f, 1.00f, 0.90f);
    static readonly Color BuffPip = new(0.88f, 0.66f, 1.00f, 1.00f);

    static readonly Color LockedBorder = new(0.86f, 0.28f, 0.28f, 0.65f);
    static readonly Color LockedCross = new(0.96f, 0.36f, 0.36f, 0.95f);
    static readonly Color BadgeBack = new(0.06f, 0.08f, 0.12f, 0.84f);

    readonly MainPlayerInfoController controller;
    readonly MovieDialog movie;
    readonly Rect2[] slotRects = new Rect2[MainPlayerInfoController.SlotCount];
    readonly bool[] slotVisible = new bool[MainPlayerInfoController.SlotCount];
    readonly Vector2[] diamondPts = new Vector2[4];

    Font uiFont;
    int lastReasonsVersion = -1;
    float lastScale = -1f;
    Vector2 lastOrigin = new(float.NaN, float.NaN);
    bool lastExpand;
    int lastSlotMode = -1;
    bool lastMovieShown;
    bool anyCueVisible;

    public QuickSlotFeedbackOverlay() { }

    public QuickSlotFeedbackOverlay(MainPlayerInfoController controller, MovieDialog movie)
    {
        this.controller = controller;
        this.movie = movie;
        Name = "QuickSlotFeedbackOverlay";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _EnterTree()
    {
        uiFont = ThemeDB.FallbackFont;
        Settings.CombatOptionsChanged += OnOptionsChanged;
        ApplyOptionState();
    }

    public override void _ExitTree()
    {
        Settings.CombatOptionsChanged -= OnOptionsChanged;
    }

    void OnOptionsChanged()
    {
        lastReasonsVersion = -1;
        ApplyOptionState();
    }

    void ApplyOptionState()
    {
        bool active = controller != null && movie != null && Settings.QuickslotUnusableCues;
        Visible = active;
        SetProcess(active);
        if (active) QueueRedraw();
    }

    bool MovieCurrentlyShown() =>
        movie != null && IsInstanceValid(movie) && movie.View != null && movie.View.IsVisibleInTree()
        && movie.Host?.Entity != null && As3View.Shows(movie.Host.Entity);

    public override void _Process(double delta)
    {
        if (controller == null || movie == null || !Settings.QuickslotUnusableCues)
        {
            ApplyOptionState();
            return;
        }
        bool shown = MovieCurrentlyShown();
        if (!shown)
        {
            if (lastMovieShown)
            {
                lastMovieShown = false;
                anyCueVisible = false;
                QueueRedraw();
            }
            return;
        }
        var view = movie.View;
        float scale = view.StageScale;
        Vector2 origin = view.GlobalPosition;
        int ver = controller.SlotReasonsVersion;
        bool expand = controller.SlotExpand;
        int mode = controller.SlotMode;
        if (shown == lastMovieShown && ver == lastReasonsVersion && scale == lastScale
            && origin == lastOrigin && expand == lastExpand && mode == lastSlotMode)
            return;

        lastMovieShown = shown;
        lastReasonsVersion = ver;
        lastScale = scale;
        lastOrigin = origin;
        lastExpand = expand;
        lastSlotMode = mode;

        RebuildSlotRects(scale, origin);
        QueueRedraw();
    }

    void RebuildSlotRects(float scale, Vector2 origin)
    {
        anyCueVisible = false;
        float pad = 2f * scale;
        for (int i = 0; i < MainPlayerInfoController.SlotCount; i++)
        {
            slotVisible[i] = false;
            var reason = controller.SlotReason(i);
            if (reason is SlotDisableReason.None or SlotDisableReason.Cooldown) continue;
            if (controller.SlotObject(i) is not AsDisplayObject d || !d.EffectivelyVisible) continue;
            var b = d.GetBounds(null);
            if (b.IsEmpty || b.W <= 4 || b.H <= 4) continue;
            float x = origin.X + (float)b.X * scale + pad;
            float y = origin.Y + (float)b.Y * scale + pad;
            float w = (float)b.W * scale - pad * 2f;
            float h = (float)b.H * scale - pad * 2f;
            if (w <= 4f || h <= 4f) continue;
            slotRects[i] = new Rect2(x, y, w, h);
            slotVisible[i] = true;
            anyCueVisible = true;
        }
    }

    public override void _Draw()
    {
        if (!lastMovieShown || !anyCueVisible || !Settings.QuickslotUnusableCues) return;
        float scale = lastScale > 0f ? lastScale : 1f;
        float borderW = Mathf.Max(1.5f, 1.8f * scale);
        int tagFontSize = Mathf.Max(8, Mathf.RoundToInt(9.5f * scale));
        for (int i = 0; i < MainPlayerInfoController.SlotCount; i++)
        {
            if (!slotVisible[i]) continue;
            var r = slotRects[i];
            switch (controller.SlotReason(i))
            {
                case SlotDisableReason.NoSp:
                    DrawRect(r, SpFill, true);
                    DrawRect(r, SpBorder, false, borderW);
                    DrawCornerTag(r, "SP", SpTagText, tagFontSize, scale);
                    break;
                case SlotDisableReason.NoEp:
                    DrawRect(r, EpFill, true);
                    DrawRect(r, EpBorder, false, borderW);
                    DrawCornerTag(r, "EP", EpTagText, tagFontSize, scale);
                    break;
                case SlotDisableReason.MissingBuff:
                    DrawRect(r, BuffFill, true);
                    DrawRect(r, BuffBorder, false, borderW);
                    DrawCornerDiamond(r, scale);
                    break;
                case SlotDisableReason.Locked:
                    DrawRect(r, LockedBorder, false, Mathf.Max(1.0f, 1.3f * scale));
                    DrawCornerLockMark(r, scale);
                    break;
            }
        }
    }

    void DrawCornerTag(Rect2 r, string tag, Color fg, int fontSize, float scale)
    {
        if (uiFont == null) return;
        float pillW = 16f * scale;
        float pillH = 11f * scale;
        var pill = new Rect2(r.Position.X + r.Size.X - pillW - 1f * scale, r.Position.Y + r.Size.Y - pillH - 1f * scale, pillW, pillH);
        DrawRect(pill, BadgeBack, true);
        var pos = new Vector2(pill.Position.X + 1.5f * scale, pill.Position.Y + pillH - 2f * scale);
        DrawString(uiFont, pos, tag, HorizontalAlignment.Left, -1f, fontSize, fg);
    }

    void DrawCornerDiamond(Rect2 r, float scale)
    {
        float size = 4.2f * scale;
        float cx = r.Position.X + r.Size.X - size - 2.5f * scale;
        float cy = r.Position.Y + r.Size.Y - size - 2.5f * scale;
        float pad = size + 1.5f * scale;
        DrawRect(new Rect2(cx - pad, cy - pad, pad * 2f, pad * 2f), BadgeBack, true);
        diamondPts[0] = new Vector2(cx, cy - size);
        diamondPts[1] = new Vector2(cx + size, cy);
        diamondPts[2] = new Vector2(cx, cy + size);
        diamondPts[3] = new Vector2(cx - size, cy);
        DrawColoredPolygon(diamondPts, BuffPip);
    }

    void DrawCornerLockMark(Rect2 r, float scale)
    {
        float box = 10f * scale;
        var corner = new Rect2(r.Position.X + r.Size.X - box - 1f * scale, r.Position.Y + r.Size.Y - box - 1f * scale, box, box);
        DrawRect(corner, BadgeBack, true);
        float m = 2.2f * scale;
        float x0 = corner.Position.X + m, y0 = corner.Position.Y + m;
        float x1 = corner.Position.X + box - m, y1 = corner.Position.Y + box - m;
        float w = Mathf.Max(1.3f, 1.5f * scale);
        DrawLine(new Vector2(x0, y0), new Vector2(x1, y1), LockedCross, w, true);
        DrawLine(new Vector2(x1, y0), new Vector2(x0, y1), LockedCross, w, true);
    }
}
