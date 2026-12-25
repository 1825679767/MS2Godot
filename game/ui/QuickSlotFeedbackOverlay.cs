using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// Lightweight, non-interactive HUD overlay attached directly to <c>uimainplayerinfo</c>'s <see cref="MovieDialog"/>
/// (inheriting <c>CommonDepth.BuiltinDialog</c> z-order so higher-layer dialogs always draw above it) for opt-in Combat
/// quickslot feedback options (P8 distinct unusable-slot cues, P15 cooldown-ready icon pulse and inactive hotbar page
/// cooldown strip). Completely dormant (<c>Visible = false</c>, <c>SetProcess(false)</c>, 0 B/frame) while every option
/// it renders is off (the default, matching the original client).
/// </summary>
public sealed partial class QuickSlotFeedbackOverlay : Node2D
{
    /// <summary>Horizontal spacing and caption width (stage px at 1x) for simultaneous ready alerts so captions never overlap.</summary>
    public const float ReadyAlertStepX = 104f;
    public const float ReadyAlertLabelWidth = 96f;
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

    static readonly Color OffBarPlate = new(0.05f, 0.07f, 0.11f, 0.78f);
    static readonly Color OffBarBorder = new(0.45f, 0.58f, 0.78f, 0.78f);
    static readonly Color OffBarIconTint = new(0.74f, 0.76f, 0.82f, 0.94f);
    static readonly Color OffBarCurtain = new(0.03f, 0.05f, 0.09f, 0.64f);
    static readonly Color OffBarText = new(0.96f, 0.98f, 1.00f, 1.00f);
    static readonly Color OffBarShadow = new(0.00f, 0.00f, 0.00f, 0.92f);
    static readonly Color PageTagBack = new(0.10f, 0.16f, 0.28f, 0.92f);
    static readonly Color PageTagText = new(0.72f, 0.88f, 1.00f, 1.00f);

    static readonly Color ReadyPlate = new(0.06f, 0.10f, 0.16f, 0.86f);
    static readonly Color ReadyGlow = new(1.00f, 0.86f, 0.36f, 1.00f);
    static readonly Color ReadyRim = new(0.42f, 0.90f, 1.00f, 0.95f);
    static readonly Color ReadyText = new(1.00f, 0.95f, 0.72f, 1.00f);

    readonly MainPlayerInfoController controller;
    readonly MovieDialog movie;
    readonly CooldownFeedbackTracker tracker;
    readonly UiAssets assets;
    readonly Rect2[] slotRects = new Rect2[MainPlayerInfoController.SlotCount];
    readonly bool[] slotVisible = new bool[MainPlayerInfoController.SlotCount];
    readonly Vector2[] diamondPts = new Vector2[4];
    readonly System.Collections.Generic.Dictionary<string, Texture2D> iconCache = new(System.StringComparer.OrdinalIgnoreCase);

    Font uiFont;
    AsDisplayObject cachedSlotClip;
    int lastReasonsVersion = -1;
    int lastTrackerVersion = -1;
    float lastScale = -1f;
    Vector2 lastOrigin = new(float.NaN, float.NaN);
    bool lastExpand;
    bool lastSkillMinimize, lastCommonMinimize;
    uint lastSlotVisMask;
    int lastSlotMode = -1;
    bool lastMovieShown;
    bool anyCueVisible;
    double lastEntityX = double.NaN, lastEntityY = double.NaN;
    double lastSlotX = double.NaN, lastSlotY = double.NaN;
    double lastStageW = double.NaN, lastStageH = double.NaN;

    /// <summary>Live quickslot refresh timing telemetry (0 B), readable even while the overlay is dormant.</summary>
    public long QuickSlotRefreshCount { get; private set; }
    public double QuickSlotRefreshUsTotal { get; private set; }
    public double QuickSlotRefreshMaxUs { get; private set; }
    public double QuickSlotRefreshAvgUs => QuickSlotRefreshCount > 0 ? QuickSlotRefreshUsTotal / QuickSlotRefreshCount : 0;

    public void RecordQuickSlotRefresh(double us)
    {
        QuickSlotRefreshCount++;
        QuickSlotRefreshUsTotal += us;
        if (us > QuickSlotRefreshMaxUs) QuickSlotRefreshMaxUs = us;
    }

    public QuickSlotFeedbackOverlay() { }

    public QuickSlotFeedbackOverlay(
        MainPlayerInfoController controller,
        MovieDialog movie,
        CooldownFeedbackTracker tracker = null,
        UiAssets assets = null)
    {
        this.controller = controller;
        this.movie = movie;
        this.tracker = tracker;
        this.assets = assets;
        Name = "QuickSlotFeedbackOverlay";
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
        iconCache.Clear();
    }

    void OnOptionsChanged()
    {
        lastReasonsVersion = -1;
        lastTrackerVersion = -1;
        if (tracker != null)
        {
            tracker.ReadyThresholdSeconds = Settings.CooldownReadyAlertSeconds;
            tracker.InactiveBarEnabled = Settings.InactiveBarCooldowns;
            tracker.OnQuickSlotsChanged();
        }
        ApplyOptionState();
    }

    bool AnyFeatureEnabled =>
        Settings.QuickslotUnusableCues
        || Settings.CooldownReadyAlertSeconds > 0
        || Settings.InactiveBarCooldowns;

    void ApplyOptionState()
    {
        bool active = controller != null && movie != null && AnyFeatureEnabled;
        Visible = active;
        SetProcess(active);
        if (active) QueueRedraw();
    }

    bool MovieCurrentlyShown() =>
        movie != null && IsInstanceValid(movie) && !movie.Released && movie.View != null && movie.View.IsVisibleInTree()
        && movie.Host?.Entity != null && As3View.Shows(movie.Host.Entity);

    public override void _Process(double delta)
    {
        if (controller == null || movie == null || !AnyFeatureEnabled)
        {
            ApplyOptionState();
            return;
        }
        bool trackerActive = tracker != null && tracker.Tick();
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
        Vector2 origin = view.Position;
        var entity = movie.Host?.Entity as AsDisplayObject;
        double ex = entity?.x ?? 0, ey = entity?.y ?? 0;
        var slotClip = cachedSlotClip ??= movie.Host?.Child("m_slot") as AsDisplayObject;
        double sx = slotClip?.x ?? 0, sy = slotClip?.y ?? 0;
        double sw = movie.Player?.StageW ?? 0, sh = movie.Player?.StageH ?? 0;
        bool cuesOn = Settings.QuickslotUnusableCues;
        int ver = controller.SlotReasonsVersion;
        int tVer = tracker?.VisualVersion ?? 0;
        bool expand = controller.SlotExpand;
        bool skillMin = controller.SkillRowFolded;
        bool commonMin = controller.CommonRowFolded;
        uint visMask = cuesOn ? controller.VisibleSlotMask() : 0u;
        int mode = controller.SlotMode;

        bool layoutDirty = shown != lastMovieShown || scale != lastScale || origin != lastOrigin
            || expand != lastExpand || mode != lastSlotMode
            || skillMin != lastSkillMinimize || commonMin != lastCommonMinimize
            || (cuesOn && visMask != lastSlotVisMask)
            || ex != lastEntityX || ey != lastEntityY
            || sx != lastSlotX || sy != lastSlotY
            || sw != lastStageW || sh != lastStageH;
        bool cuesDirty = cuesOn && (layoutDirty || ver != lastReasonsVersion);
        bool trackerDirty = trackerActive || tVer != lastTrackerVersion;

        if (!layoutDirty && !cuesDirty && !trackerDirty)
            return;

        lastMovieShown = shown;
        lastScale = scale;
        lastOrigin = origin;
        lastExpand = expand;
        lastSkillMinimize = skillMin;
        lastCommonMinimize = commonMin;
        lastSlotVisMask = visMask;
        lastSlotMode = mode;
        lastEntityX = ex;
        lastEntityY = ey;
        lastSlotX = sx;
        lastSlotY = sy;
        lastStageW = sw;
        lastStageH = sh;
        lastTrackerVersion = tVer;

        if (cuesOn)
        {
            if (cuesDirty)
            {
                lastReasonsVersion = ver;
                RebuildSlotRects(scale, origin);
            }
        }
        else if (anyCueVisible)
        {
            anyCueVisible = false;
            lastReasonsVersion = -1;
        }

        QueueRedraw();
    }

    void RebuildSlotRects(float scale, Vector2 origin)
    {
        anyCueVisible = false;
        float pad = 3f * scale;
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

    Texture2D ResolveIcon(string iconPath)
    {
        if (assets == null || string.IsNullOrEmpty(iconPath)) return null;
        if (iconCache.TryGetValue(iconPath, out var cached))
            return cached != null && GodotObject.IsInstanceValid(cached) ? cached : null;
        string entry = ChatEmoticonTable.ResourceImageEntry(ChatEmoticonTable.ImageUrlPath(iconPath));
        var tex = assets.ImageFile(entry);
        iconCache[iconPath] = tex;
        return tex;
    }

    public override void _Draw()
    {
        if (!lastMovieShown) return;
        float scale = lastScale > 0f ? lastScale : 1f;
        if (Settings.QuickslotUnusableCues && anyCueVisible)
            DrawSlotCues(scale);
        if (tracker != null && tracker.HasActiveVisuals)
            DrawCooldownFeedback(scale);
    }

    void DrawSlotCues(float scale)
    {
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

    void DrawCooldownFeedback(float scale)
    {
        if (movie?.Player == null) return;
        float stageW = (float)movie.Player.StageW;
        float stageH = (float)movie.Player.StageH;
        float centerX = lastOrigin.X + stageW * 0.5f * scale;
        // Anchor cleanly above the HP/SP orb and buff cubes (zero overlap with buffs/debuffs), below the character
        float baseY = lastOrigin.Y + (stageH - (controller.SlotExpand ? 315f : 275f)) * scale;

        int offCount = Settings.InactiveBarCooldowns ? tracker.OffBarCount : 0;
        if (offCount > 0)
            DrawOffBarStrip(centerX, baseY, offCount, scale);

        int alertCount = Settings.CooldownReadyAlertSeconds > 0 ? tracker.Alerts.Count : 0;
        if (alertCount > 0)
        {
            float alertY = offCount > 0 ? baseY - 56f * scale : baseY - 12f * scale;
            DrawReadyAlerts(centerX, alertY, alertCount, scale);
        }
    }

    void DrawOffBarStrip(float centerX, float topY, int count, float scale)
    {
        float tile = 34f * scale;
        float gap = 5f * scale;
        float pad = 4f * scale;
        float totalW = count * tile + (count - 1) * gap;
        float x0 = centerX - totalW * 0.5f;

        var plate = new Rect2(x0 - pad, topY - pad, totalW + pad * 2f, tile + pad * 2f);
        DrawRect(plate, OffBarPlate, true);
        DrawRect(plate, OffBarBorder, false, Mathf.Max(1f, 1.2f * scale));

        int cdFont = Mathf.Max(9, Mathf.RoundToInt(11f * scale));
        int pageFont = Mathf.Max(7, Mathf.RoundToInt(8.5f * scale));
        for (int i = 0; i < count; i++)
        {
            var e = tracker.OffBarAt(i);
            var r = new Rect2(x0 + i * (tile + gap), topY, tile, tile);
            var tex = ResolveIcon(e.IconPath);
            if (tex != null)
                DrawTextureRect(tex, r, false, OffBarIconTint);
            else
                DrawRect(r, BadgeBack, true);

            // Vertical cooldown curtain showing remaining fraction
            float frac = e.TotalSeconds > 0f ? Mathf.Clamp(e.RemainSeconds / e.TotalSeconds, 0f, 1f) : 1f;
            float curtainH = tile * frac;
            if (curtainH > 0.5f)
                DrawRect(new Rect2(r.Position.X, r.Position.Y + (tile - curtainH), tile, curtainH), OffBarCurtain, true);

            DrawRect(r, OffBarBorder, false, Mathf.Max(1f, 1.1f * scale));

            // Tiny page badge ("P2", "P3") in top-left corner
            if (uiFont != null)
            {
                string pageTag = CooldownFeedbackTracker.PageLabel(e.PageNumber);
                float pw = 15f * scale, ph = 10.5f * scale;
                var pr = new Rect2(r.Position.X, r.Position.Y, pw, ph);
                DrawRect(pr, PageTagBack, true);
                DrawString(uiFont, new Vector2(pr.Position.X + 1.5f * scale, pr.Position.Y + ph - 1.5f * scale),
                    pageTag, HorizontalAlignment.Left, -1f, pageFont, PageTagText);

                if (!string.IsNullOrEmpty(e.DisplayText))
                {
                    var textPos = new Vector2(r.Position.X, r.Position.Y + tile * 0.72f);
                    DrawString(uiFont, textPos + new Vector2(1f, 1f), e.DisplayText, HorizontalAlignment.Center, tile, cdFont, OffBarShadow);
                    DrawString(uiFont, textPos, e.DisplayText, HorizontalAlignment.Center, tile, cdFont, OffBarText);
                }
            }
        }
    }

    void DrawReadyAlerts(float centerX, float centerY, int count, float scale)
    {
        uint nowUi = (uint)Time.GetTicksMsec();
        float baseSize = 42f * scale;
        float stepX = ReadyAlertStepX * scale;
        float labelW = ReadyAlertLabelWidth * scale;
        float startX = centerX - (count - 1) * stepX * 0.5f;
        int nameFont = Mathf.Max(9, Mathf.RoundToInt(10.5f * scale));

        for (int i = 0; i < count; i++)
        {
            var a = tracker.Alerts[i];
            float t = a.DurationMs > 0 ? Mathf.Clamp((nowUi - a.StartUiMs) / (float)a.DurationMs, 0f, 1f) : 1f;
            // Smooth pop-in (0..0.18) then hold and fade out (0.62..1.0)
            float pop = t < 0.14f
                ? Mathf.Lerp(0.75f, 1.12f, t / 0.14f)
                : (t < 0.28f ? Mathf.Lerp(1.12f, 1.0f, (t - 0.14f) / 0.14f) : 1.0f);
            float alpha = t < 0.10f ? t / 0.10f : (t > 0.62f ? Mathf.Clamp(1f - (t - 0.62f) / 0.38f, 0f, 1f) : 1f);
            float rise = t * 10f * scale;

            float sz = baseSize * pop;
            float cx = startX + i * stepX;
            float cy = centerY - rise;
            var r = new Rect2(cx - sz * 0.5f, cy - sz * 0.5f, sz, sz);

            var plateCol = new Color(ReadyPlate.R, ReadyPlate.G, ReadyPlate.B, ReadyPlate.A * alpha);
            var glowCol = new Color(ReadyGlow.R, ReadyGlow.G, ReadyGlow.B, ReadyGlow.A * alpha);
            var rimCol = new Color(ReadyRim.R, ReadyRim.G, ReadyRim.B, ReadyRim.A * alpha);
            var iconCol = new Color(1f, 1f, 1f, alpha);

            DrawRect(r.Grow(3f * scale), plateCol, true);
            var tex = ResolveIcon(a.IconPath);
            if (tex != null)
                DrawTextureRect(tex, r, false, iconCol);
            DrawRect(r.Grow(2f * scale), glowCol, false, Mathf.Max(2f, 2.2f * scale));
            DrawRect(r, rimCol, false, Mathf.Max(1f, 1.2f * scale));

            if (uiFont != null && !string.IsNullOrEmpty(a.SkillName))
            {
                var labelPos = new Vector2(cx - labelW * 0.5f, r.Position.Y + r.Size.Y + 13f * scale);
                var shadowCol = new Color(0f, 0f, 0f, 0.90f * alpha);
                var fgCol = new Color(ReadyText.R, ReadyText.G, ReadyText.B, alpha);
                DrawString(uiFont, labelPos + new Vector2(1f, 1f), a.SkillName, HorizontalAlignment.Center, labelW, nameFont, shadowCol);
                DrawString(uiFont, labelPos, a.SkillName, HorizontalAlignment.Center, labelW, nameFont, fgCol);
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
