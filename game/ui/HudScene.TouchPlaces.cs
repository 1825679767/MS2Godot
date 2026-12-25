using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: the HUD parts that would lie under a thumb go to the places of <see cref="TouchHudPlaces"/>
/// while the touch controls are in use. A movie is moved by its loader, above the object the client's alignment, the window drag and
/// the saved places read and write: those know nothing of it, and home is the loader at 0. The menu's upper icons and its portrait,
/// and the buffs and debuffs, are moved inside their movie. The places stay through what hides the controls for a moment (typing, a
/// message box, a loading screen) and go when a key or the pad takes over, the option goes off or the scene ends.
/// </summary>
public partial class HudScene
{
    /// <summary>After a field entry the HUD's movies fill at different moments, and after a change of the layout they change size: until this long after it no part keeps a place it had
    /// to take while another one was not there yet.</summary>
    const double TouchSettleSeconds = 3.0;
    const double TouchPlaceSeconds = 1.5, TouchPlaceSettleSeconds = 0.3, TouchPlaceCheckSeconds = 0.1;
    const int TouchParts = TouchHudPlaces.Parts;
    /// <summary>Stage units: the tracker's width and page bar, one of its rows with the gap, the notices' handle, and how far down the
    /// menu's own column of icons its bottom row starts.</summary>
    const float QuestWidth = 298f, QuestBar = 36f, NoticeHandleW = 40f, NoticeHandleH = 100f, MenuBottomRow = 90f;
    /// <summary>Stage units: the list a menu icon opens, over its middle.</summary>
    const float MenuListW = 178f;
    /// <summary>Stage units: an open side popup is wider than this, its button is not.</summary>
    const float SidePopupFolded = 150f;
    /// <summary>Stage units: how far a popup's button reaches in from the edge; the field war's reaches further.</summary>
    const float SidePopupW = 66f;
    float touchPopupY = 699f, touchPopupW = SidePopupW;   // where the button's glow starts and how far it reaches, as measured last
    /// <summary>Stage units: the speaker and its words of an open popup, and how far they reach over the popup's own origin.</summary>
    const float PopupOpenOver = 118f, PopupOpenW = 600f, PopupOpenH = 502f;
    AsDisplayObject touchPopup;     // the open popup, and where the script put it
    double touchPopupHome, touchPopupAcross;
    /// <summary>Stage units: the entrance of a field event, and its distance from the bottom with nothing under it.</summary>
    const float EntranceW = 464f, EntranceH = 220f, EntranceBottom = 20f;
    /// <summary>Stage units: the quest button over the menu's portrait.</summary>
    internal const float QuestButtonW = 48f, QuestButtonH = 55f;
    /// <summary>Stage units: the health globe, and a full row of buffs.</summary>
    const float GlobeWidth = 140f, BuffRowW = 292f, BuffRowH = 40f;
    /// <summary>The natively drawn buffs: an icon's least size and that of the time in it, millimetres, how many buffs and debuffs
    /// a shape should hold, and the most columns (the client's) and rows.</summary>
    const float BuffIconMm = 4.6f, BuffTextMm = 1.7f;
    const int BuffsWanted = 10, DebuffsWanted = 6, BuffColumns = 7, BuffRows = 3;
    /// <summary>Stage units: the kill combo with its bar.</summary>
    const float KillCountW = 384f, KillCountH = 114f;

    /// <summary>An object moved inside its movie: where the script last put it and where it is now. A menu icon also has its number
    /// in its rows, counted from the corner, its cell and its button's middle in window pixels, and the script's place of the list it
    /// opens.</summary>
    struct TouchNudge
    {
        public AsDisplayObject Object;
        public AsContainer In, Button;
        public TouchHudPart Part;
        public double HomeX, HomeY, AtX, AtY;
        public int Number;
        public Rect2 Cell;
        public Vector2 Middle;
        public object List;
        public float ListFor, ListScale;    // the icon's middle and size its list was placed for, and its rows
        public int ListRows;
        public double ListLeft, ListBottom;
    }

    readonly TouchHudPlaces touchPlaces = new();
    readonly List<TouchNudge> touchNudges = new();
    readonly MovieDialog[] touchMoved = new MovieDialog[TouchParts];   // the movies away from home
    readonly double[] touchMovedX = new double[TouchParts], touchMovedY = new double[TouchParts];
    bool touchPlaced;
    double touchPlaceWait, touchPlaceCheck, touchSettle;
    int touchPlaceLayout = -1, touchPlaceField = -1;
    uint touchPlaceShown;
    int touchPlaceQuests, touchMenuBuilds;
    object touchBuffRows;       // what draws the buffs: a strip of our own or the movie's manager

    /// <summary>The HUD was laid out again, after the touch controls saw the new window or option: the parts are measured in the next
    /// frame and not a round later, or the icons stay beside their places until then.</summary>
    void MeasureTouchPlacesAgain() => touchAreaWait = touchPlaceWait = touchPlaceCheck = 0;

    /// <summary>Each frame while the controls are up. The parts are measured again when one comes or goes, when the tracker's list
    /// or the layout changes, and every <see cref="TouchPlaceSeconds"/> for what changes inside them (sooner while the parts settle).
    /// Nothing moves while a finger is on the interface, except with the layout.</summary>
    void RefreshTouchPlaces(double delta)
    {
        RefreshCompactPanel();
        PlaceTouchPopup(false);
        touchPlaceWait -= delta;
        touchPlaceCheck -= delta;
        touchSettle -= delta;
        if (touchPlaceField != touchField) (touchPlaceField, touchSettle) = (touchField, TouchSettleSeconds);
        // a menu made new has its icons at home again
        int builds = gameMenu?.Builds ?? 0;
        object buffRows = (object)playerInfo?.BuffStrip ?? playerInfo?.Effects;
        bool changed = touchPlaceLayout != touchLayout.Resolved || touchMenuBuilds != builds || touchBuffRows != buffRows;
        (touchMenuBuilds, touchBuffRows) = (builds, buffRows);
        if (!changed && (touchPlaceCheck > 0 || touchUiFinger >= 0 || touchScrollFinger >= 0 || touchClickDown)) return;
        touchPlaceCheck = TouchPlaceCheckSeconds;
        PlaceCompactParts();        // a movie loaded again has its loader at home
        uint shown = TouchPartsShown();
        int quests = questGuideSide == null ? 0 : (int)questGuideSide.ListTop * 100 + questGuideSide.ListedRows;
        if (!changed && shown == touchPlaceShown && quests == touchPlaceQuests && touchPlaceWait > 0) return;
        touchPlaceQuests = quests;
        touchPlaceWait = touchSettle > 0 ? TouchPlaceSettleSeconds : TouchPlaceSeconds;
        touchPlaceLayout = touchLayout.Resolved;
        if (touchSettle > 0) touchPlaces.Forget();
        PlaceTouchParts();
        touchPlaceShown = TouchPartsShown();
    }

    MovieDialog TouchPartMovie(TouchHudPart part) => part switch
    {
        TouchHudPart.BossBar => MovieDialog.IsShownOrFolded(duelBarMovie) ? duelBarMovie : targetBar,
        TouchHudPart.StatBar or TouchHudPart.Buffs or TouchHudPart.Debuffs => playerInfoMovie,
        TouchHudPart.Party => partyMovie,
        TouchHudPart.Minimap => minimap,
        TouchHudPart.Navigator => TouchNavigator(),
        TouchHudPart.Chat => phoneChat == null && messengers.Count > 0 ? messengers[0].Movie : null,
        TouchHudPart.Quests => questGuide,
        TouchHudPart.GroupChat => phoneChat == null ? groupMessenger : null,   // the phone's chat has the group chats as tabs
        TouchHudPart.Notice => notice,
        TouchHudPart.SidePopup => sidePopupMovie,
        TouchHudPart.MenuIcons or TouchHudPart.Portrait => gameMenuMovie,
        TouchHudPart.CastBar => castingBar,
        TouchHudPart.KillLog => survivalKillLogMovie,
        TouchHudPart.KillCount => killCount,
        TouchHudPart.EventEntrance => globalPortalMovie,
        _ => null,
    };

    /// <summary>The parts that are objects inside a movie.</summary>
    static bool TouchInside(TouchHudPart part) =>
        part is TouchHudPart.MenuRow or TouchHudPart.MenuIcons or TouchHudPart.Portrait or TouchHudPart.Buffs or TouchHudPart.Debuffs;

    MovieDialog TouchNavigator()
    {
        MovieDialog any = null;     // the event widgets share one place
        if (eventWidgets != null)
            foreach (var m in eventWidgets)
            {
                if (m?.Host?.Controller is LevelUpPackageWidgetController) return m;
                any ??= m;
            }
        return any;
    }

    /// <summary>A bit for each part that shows; a part whose movie was loaded again and is not where it was put changes it too.</summary>
    uint TouchPartsShown()
    {
        uint bits = 0;
        for (var part = TouchHudPart.BossBar; (int)part < TouchParts; part++)
        {
            var m = TouchPartMovie(part);
            if (m != null && touchMoved[(int)part] is { } moved && (moved != m || m.Player?.HostLoader is not { } l
                || l.Matrix.Tx != touchMovedX[(int)part] || l.Matrix.Ty != touchMovedY[(int)part])) bits |= 1u;
            if (MovieDialog.IsShownOrFolded(m) && m.Host?.Entity is AsDisplayObject { EffectivelyVisible: true }) bits |= 1u << (int)part;
        }
        return bits;
    }

    void PlaceTouchParts()
    {
        touchPlaces.Clear();
        touchPlaces.AllBuffs = touchOpen == TouchOpen.Buffs;
        bool compact = touchLayout.IsCompact;
        float unit = 0f;
        for (var part = TouchHudPart.BossBar; (int)part < TouchParts; part++)
        {
            if (part == TouchHudPart.Minimap && touchOpen == TouchOpen.Map && minimapSide?.Native != null) continue;     // it stays where the small one was put
            if (part == TouchHudPart.BossBar && compact && TouchBossAway) continue;
            // these are measured hidden too: a short cast would be over before its bar is in place, and the first kill and an entrance would jump
            if (TouchPartMovie(part) is not { } m || !IsInstanceValid(m) || m.Released || m.View == null || m.Host?.Entity is not AsContainer e
                || (part is not (TouchHudPart.CastBar or TouchHudPart.KillCount or TouchHudPart.EventEntrance) && !(MovieDialog.IsShownOrFolded(m) && e.EffectivelyVisible))) continue;
            float u = Mathf.Abs(m.View.GetGlobalTransformWithCanvas().Scale.X);
            if (u <= 0f) continue;
            touchUnits[(int)part] = u;
            unit = Mathf.Max(unit, u);
            if (compactOn && (part is TouchHudPart.Party or TouchHudPart.Quests)) continue;     // the panel has a place of its own
            if (part is TouchHudPart.Buffs or TouchHudPart.Debuffs && playerInfo?.BuffStrip != null)
            {
                if (part == TouchHudPart.Buffs || !compact) SetTouchBuffs(part, u);
            }
            // room for the icons only while they may come back at any moment
            else if (part == TouchHudPart.Portrait && touchOpen is TouchOpen.Buffs or TouchOpen.Map) continue;
            else if (part == TouchHudPart.MenuIcons) SetTouchMenu(m, e, u);
            else if (TouchInside(part)) SetTouchNudges(m, e, part, u);
            else SetTouchMovie(m, e, part, u);
        }
        if (unit <= 0f) return;
        if (compactOn) SetCompactPlace();
        if (phoneChat != null) PhoneChatTable.Ask(touchPlaces, touchLayout);
        touchPlaces.Resolve(touchLayout, unit);
        touchPlaced = true;
        if (compact) PutTouchPartsAway();
        TakeCompactPlace();
        for (var part = TouchHudPlaces.FirstPlaced; (int)part < TouchParts; part++)
        {
            if (touchPlaces.Width(part) <= 0f) continue;    // does not show: it stays where it was put
            var m = TouchPartMovie(part);
            if (m == null || TouchInside(part)) continue;
            var at = touchHomes[(int)part];
            float dx = WholeShift(touchPlaces.X(part) - at.X), dy = WholeShift(touchPlaces.Y(part) - at.Y);
            double scale = touchPlaces.Scale(part);
            if (scale < 1.0)        // made smaller about the view's corner, which its home is measured from
            {
                var rest = (at - m.View.GetGlobalTransformWithCanvas().Origin) * (float)(1.0 - scale);
                (dx, dy) = (dx + rest.X, dy + rest.Y);
            }
            MoveTouchMovie(part, m, touchPlaces.Moved(part) ? dx / touchUnits[(int)part] : 0.0, touchPlaces.Moved(part) ? dy / touchUnits[(int)part] : 0.0, scale);
        }
        PlaceTouchPopup(true);
        PlaceTouchNudges();
        PlaceTouchBuffs(false);
        PlaceTouchBuffs(true);
        if (touchPlaces.Width(TouchHudPart.Quests) > 0f && questGuideSide != null)
            questGuideSide.SetPageRoom(touchPlaces.Room(TouchHudPart.Quests) / touchUnits[(int)TouchHudPart.Quests] - questGuideSide.ListTop - QuestBar);
    }

    /// <summary>Whole pixels. The home is measured less the shift the part has now, which is not exact: a half goes one way always, or
    /// the part would stand a pixel off after another round.</summary>
    static float WholeShift(float by) => Mathf.Floor(by + .52f);

    /// <summary>Where each part was measured this round, without its shift.</summary>
    readonly Vector2[] touchHomes = new Vector2[TouchParts];
    /// <summary>Window pixels per stage unit of each part's movie: a movie may have a scale of its own.</summary>
    readonly float[] touchUnits = new float[TouchParts];

    CalmBox touchCastBar;

    /// <summary>The shape of a part that plays short effects: a new one counts when two rounds in a row measure it.</summary>
    struct CalmBox
    {
        public MovieDialog Movie;
        public RectD Is, Last;
    }

    RectD TouchCalm(ref CalmBox box, MovieDialog m, RectD now)
    {
        if (box.Movie != m || touchSettle > 0 || now.Equals(box.Last)) (box.Movie, box.Is) = (m, now);
        box.Last = now;
        return box.Is;
    }

    void SetTouchMovie(MovieDialog m, AsContainer e, TouchHudPart part, float unit)
    {
        if (m.Player?.HostLoader is not { } loader) return;
        var shift = new Vector2((float)loader.Matrix.Tx, (float)loader.Matrix.Ty) * unit;
        if (part == TouchHudPart.KillCount)
        {
            // its holder is placed at load; the box is always that of the settled counter, not of its first swelling frames
            if (e.Children.Count == 0 || e.Children[0] is not { } holder) return;
            var (x, y) = holder.LocalToGlobal(0, 0);
            var at = m.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y) - shift;
            touchHomes[(int)part] = at;
            touchPlaces.Set(part, at.X, at.Y, KillCountW * unit, KillCountH * unit);
            return;
        }
        if (part == TouchHudPart.EventEntrance)
        {
            // the settled dialog's too: it opens from nothing
            var at = touchHomes[(int)part] = new Vector2(touchLayout.Width - touchLayout.HudSide - EntranceW * unit, touchLayout.Height - (float)(globalPortal.BottomInset + EntranceBottom) * unit - EntranceH * unit);
            touchPlaces.Set(part, at.X, at.Y, EntranceW * unit, EntranceH * unit);
            return;
        }
        var r = TouchRect(m, e);
        if (part == TouchHudPart.CastBar) r = TouchRect(m, e, TouchCalm(ref touchCastBar, m, e.VisibleBounds()));
        // drawn without a movie: a part that has nothing on its clip yet says itself what room it takes; the boss bar's is only the
        // line it is centred by, and without a target it takes none
        if (r.Size == Vector2.Zero && part != TouchHudPart.BossBar && m.Host.Controller?.PartHost is { } own) r = TouchRect(m, e, own.Area);
        if (r.Size.X <= 0f || r.Size.Y <= 0f) return;
        r.Position -= shift;
        if (loader.Matrix.A is > 0.0 and < 1.0 and var made)      // a chat that was made smaller, at its own size
        {
            var corner = m.View.GetGlobalTransformWithCanvas().Origin;
            r = new Rect2(corner + (r.Position - corner) / (float)made, r.Size / (float)made);
        }
        float minH = 0f;
        if (part == TouchHudPart.Quests && questGuideSide != null)
        {
            // the movie's own box has room for a row's wide parts, which show nothing
            float top = questGuideSide.ListTop;
            int rows = questGuideSide.ListedRows;
            if (top <= 3f && rows == 0) return;     // empty
            var (x, y) = e.LocalToGlobal(0, 0);
            r = new Rect2(m.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y) - shift,
                new Vector2(QuestWidth, top + (rows == 0 ? 0f : QuestBar + questGuideSide.ListHeight(rows))) * unit);
            minH = (top + (rows == 0 ? 0f : QuestBar + questGuideSide.ListHeight(1))) * unit;
        }
        else if (part == TouchHudPart.Notice)       // its list lies outside the screen
            r = new Rect2(Mathf.Max(touchLayout.HudSide, r.Position.X), r.GetCenter().Y - NoticeHandleH * .5f * unit, NoticeHandleW * unit, NoticeHandleH * unit);
        else if (part == TouchHudPart.SidePopup)    // the open popup slides out of its button and back into it
        {
            if (r.Size.X < SidePopupFolded * unit) (touchPopupY, touchPopupW) = (r.Position.Y / unit, Mathf.Max(SidePopupW, (r.End.X - touchLayout.HudSide) / unit));
            r = new Rect2(touchLayout.HudSide, touchPopupY * unit, touchPopupW * unit, 103f * unit);    // the glow above and below it takes a finger too
        }
        else if (part == TouchHudPart.StatBar && TouchChild(e, "m_playerInfo") is { } info && TouchRect(m, info) is { Size: var size } g && size != Vector2.Zero)
        {
            // the bars beside it are hidden; the player's name stands in the middle of a wide field
            float w = GlobeWidth * unit;
            if (playerInfo.Native is { } bar) w = Mathf.Max(w, TouchRect(m, info, bar.Info.TagLetters).Size.X + 2f * TouchHudPlaces.Gap * unit);
            else if (m.Host.Get(info, "m_tag") is AsTextField { width: > 0 } tag) w = Mathf.Max(w, (float)(tag.textWidth / tag.width) * TouchRect(m, tag).Size.X + 2f * TouchHudPlaces.Gap * unit);
            r = new Rect2(g.GetCenter().X - w * .5f, g.Position.Y, w, g.Size.Y);
        }
        touchHomes[(int)part] = r.Position;
        touchPlaces.Set(part, r.Position.X, r.Position.Y, r.Size.X, r.Size.Y, minH: minH);
    }

    /// <summary>What a movie shows of an object, in window pixels.</summary>
    static Rect2 TouchRect(MovieDialog m, AsDisplayObject o)
    {
        var b = o is AsContainer c ? c.VisibleBounds() : o.GetBounds(o);
        return b.IsEmpty ? default : TouchRect(m, o, b);
    }

    /// <summary>A box in an object's own space, in window pixels.</summary>
    static Rect2 TouchRect(MovieDialog m, AsDisplayObject o, RectD b)
    {
        var (x0, y0) = o.LocalToGlobal(b.X, b.Y);
        var (x1, y1) = o.LocalToGlobal(b.X + b.W, b.Y + b.H);
        var t = m.View.GetGlobalTransformWithCanvas();
        var p = t * new Vector2((float)x0, (float)y0);
        return new Rect2(p, t * new Vector2((float)x1, (float)y1) - p).Abs();
    }

    void MoveTouchMovie(TouchHudPart part, MovieDialog m, double x, double y, double scale = 1.0)
    {
        int i = (int)part;
        if (touchMoved[i] is { } old && old != m) HomeTouchMovie(old);
        if (m?.Player?.HostLoader is not { } loader) { touchMoved[i] = null; return; }
        bool moves = loader.Matrix.Tx != x || loader.Matrix.Ty != y;
        ShiftTouchLoader(loader, x, y, scale);
        if (part == TouchHudPart.Navigator)
            foreach (var other in eventWidgets) if (other != m && IsInstanceValid(other) && !other.Released && other.Player?.HostLoader is { } same) ShiftTouchLoader(same, x, y, 1.0);
        if (part == TouchHudPart.Minimap && moves) EventFieldMinimapLoaded();      // the event field's notices stand by its left edge
        (touchMovedX[i], touchMovedY[i]) = (x, y);
        touchMoved[i] = x != 0.0 || y != 0.0 || scale != 1.0 ? m : null;
    }

    /// <summary>A side popup that opens over the phone's strip of quests stands under it while it is up, and at the other edge where a
    /// left-handed player's buttons are; the buttons popups fold into keep their place. A click on such a button opens its popup inside the movie, so the movie is asked in each frame.</summary>
    void PlaceTouchPopup(bool placed)
    {
        AsDisplayObject open = null;
        var m = sidePopupMovie;
        if (m != null && IsInstanceValid(m) && !m.Released && m.View != null && m.Host?.Entity is AsContainer e)
            foreach (var k in e.Children)
                if (k?.Class?.Name is { } name && (name.EndsWith("SidePopupTalk", StringComparison.Ordinal) || name.EndsWith("SidePopupFieldWar", StringComparison.Ordinal)
                    || name.EndsWith("SidePopupWedding", StringComparison.Ordinal))) open = k;
        if (open == touchPopup && !placed) return;
        if (open != touchPopup)
        {
            HomeTouchPopup();
            if (open == null) return;
            (touchPopup, touchPopupHome) = (open, open.Matrix.Ty);
        }
        if (open == null) return;
        float across = 0f, down = 0f, unit = Mathf.Abs(m.View.GetGlobalTransformWithCanvas().Scale.X);
        if (compactOn && unit > 0f)
        {
            var (x, y) = open.Parent.LocalToGlobal(0, touchPopupHome - PopupOpenOver);
            var at = m.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y);
            (across, down) = touchPlaces.PopupShift(touchLayout.HudSide, at.Y, PopupOpenW * unit, PopupOpenH * unit, (float)compactPanel.Height * CompactUnit);
            (across, down) = (across / unit, down / unit);
        }
        ShiftTouchObject(open, open.Matrix.Tx - touchPopupAcross + across, touchPopupHome + down);
        if (across > 0f != touchPopupAcross > 0.0) ShowPopupPlate(open, across <= 0f);
        touchPopupAcross = across;
    }

    /// <summary>The dark plate behind the speaker comes in from the left edge and would show its cut end at the other one.</summary>
    static void ShowPopupPlate(AsDisplayObject popup, bool on)
    {
        if (popup is AsContainer { Children: { Count: > 1 } parts } && parts[0].InstanceName is not ("m_illust" or "m_msg")) parts[0].visible = on;
    }

    void HomeTouchPopup()
    {
        if (touchPopup is { Parent: not null } old) ShiftTouchObject(old, old.Matrix.Tx - touchPopupAcross, touchPopupHome);
        if (touchPopupAcross > 0.0) ShowPopupPlate(touchPopup, true);
        (touchPopup, touchPopupAcross) = (null, 0.0);
    }

    void HomeTouchPart(TouchHudPart part)
    {
        if (touchMoved[(int)part] is not { } m) return;
        HomeTouchMovie(m);
        touchMoved[(int)part] = null;
    }

    static void HomeTouchMovie(MovieDialog m)
    {
        if (IsInstanceValid(m) && !m.Released && m.Player?.HostLoader is { } loader) ShiftTouchLoader(loader, 0.0, 0.0, 1.0);
    }

    static void ShiftTouchLoader(AsDisplayObject loader, double x, double y, double scale)
    {
        var t = loader.Matrix;
        if (t.Tx == x && t.Ty == y && t.A == scale && t.D == scale) return;
        (t.A, t.D, t.Tx, t.Ty) = (scale, scale, x, y);
        loader.Matrix = t;
        loader.ScriptMoved();
    }

    static AsContainer TouchChild(AsContainer c, string name)
    {
        foreach (var k in c.Children) if (k is AsContainer inner && k.InstanceName == name) return inner;
        return null;
    }

    // ---- parts inside a movie ----

    void SetTouchNudges(MovieDialog m, AsContainer entity, TouchHudPart part, float unit)
    {
        var effects = playerInfo?.Effects;
        var inside = part switch
        {
            TouchHudPart.Buffs or TouchHudPart.Debuffs => (effects?.ContainerA as AsDisplayObject)?.Parent,
            _ => entity,
        };
        if (inside == null) return;
        KeepTouchNudges(inside, part);
        Rect2 all = default;
        foreach (var k in inside.Children)
        {
            if (k == null) continue;
            if (part switch
            {
                TouchHudPart.Portrait => k.InstanceName is "m_menus" or "m_bg" or "m_deco",
                TouchHudPart.Buffs => !effects.IsBuffSide(k),
                TouchHudPart.Debuffs => !effects.IsDebuffSide(k),
                _ => false,
            }) continue;
            int at = TouchNudgeOf(k);
            if (at < 0)
            {
                at = touchNudges.Count;
                touchNudges.Add(new TouchNudge { Object = k, In = inside, Part = part,
                    HomeX = k.Matrix.Tx, HomeY = k.Matrix.Ty, AtX = k.Matrix.Tx, AtY = k.Matrix.Ty });
            }
            if (!k.IsVisible) continue;
            var n = touchNudges[at];
            var r = TouchRect(m, k);
            if (part == TouchHudPart.Portrait && k.InstanceName == "m_quest")
            {
                // the quest button over the portrait: its own picture, not the glow round it
                var (x, y) = k.LocalToGlobal(0, 0);
                r = new Rect2(m.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y), new Vector2(QuestButtonW, QuestButtonH) * unit);
            }
            if (k == effects?.ContainerA || k == effects?.ContainerB)
            {
                // always room for a full row: its place does not change with the icons in it
                var (x, y) = k.LocalToGlobal(0, 0);
                var row = new Rect2(m.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y), new Vector2(BuffRowW, BuffRowH) * unit);
                r = r.Size == Vector2.Zero ? row : r.Merge(row);
            }
            if (r.Size == Vector2.Zero) continue;
            r.Position -= new Vector2((float)(n.AtX - n.HomeX), (float)(n.AtY - n.HomeY)) * unit;
            all = all.Size == Vector2.Zero ? r : all.Merge(r);
        }
        touchHomes[(int)part] = all.Position;
        touchPlaces.Set(part, all.Position.X, all.Position.Y, all.Size.X, all.Size.Y);
    }

    /// <summary>Forgets the objects of a part that are gone; what the script put somewhere since has that as its home now.</summary>
    void KeepTouchNudges(AsContainer inside, TouchHudPart part)
    {
        for (int i = touchNudges.Count - 1; i >= 0; i--)
        {
            ref var n = ref CollectionsMarshal.AsSpan(touchNudges)[i];
            if (n.Part != part && !(part == TouchHudPart.MenuIcons && n.Part == TouchHudPart.MenuRow)) continue;
            if (n.In != inside || n.Object.Parent != inside) { touchNudges.RemoveAt(i); continue; }
            if (n.Object.Matrix.Tx != n.AtX) n.HomeX = n.AtX = n.Object.Matrix.Tx;
            if (n.Object.Matrix.Ty != n.AtY) n.HomeY = n.AtY = n.Object.Matrix.Ty;
        }
    }

    float touchMenuFoot;    // stage units from an icon's origin down to the end of its row

    /// <summary>The menu's icons in rows of cells a finger can hit (<see cref="TouchMenu"/>): the bottom row and the ones above it, each
    /// counted from the right edge inward and from the bottom up.</summary>
    void SetTouchMenu(MovieDialog m, AsContainer entity, float unit)
    {
        if (TouchChild(entity, "m_menus") is not { } inside) return;
        KeepTouchNudges(inside, TouchHudPart.MenuIcons);
        foreach (var k in inside.Children)
        {
            if (k is not AsContainer icon || TouchNudgeOf(k) >= 0 || TouchChild(icon, "m_button") is not { } button) continue;
            touchNudges.Add(new TouchNudge { Object = k, In = inside, Button = button,
                HomeX = k.Matrix.Tx, HomeY = k.Matrix.Ty, AtX = k.Matrix.Tx, AtY = k.Matrix.Ty });
        }
        int low = 0, above = 0;
        float end = 0f;
        touchMenuFoot = 0f;
        var all = CollectionsMarshal.AsSpan(touchNudges);
        foreach (ref var n in all)
        {
            if (n.In != inside) continue;
            n.Part = n.HomeY >= MenuBottomRow ? TouchHudPart.MenuRow : TouchHudPart.MenuIcons;
            n.Cell = default;
            n.Number = -1;
            if (!n.Object.IsVisible) continue;
            n.Number = 0;
            foreach (ref var o in all)
                if (o.In == inside && o.Object.IsVisible && o.HomeY >= MenuBottomRow == (n.Part == TouchHudPart.MenuRow)
                    && (o.HomeY > n.HomeY || o.HomeY == n.HomeY && o.HomeX > n.HomeX)) n.Number++;
            if (n.Part == TouchHudPart.MenuIcons) { above++; continue; }
            low++;
            float origin = TouchOrigin(m, n).Y, foot = (TouchRect(m, n.Object).End.Y - origin) / (unit * (float)n.Object.Matrix.D);
            if (foot <= touchMenuFoot) continue;
            touchMenuFoot = foot;
            end = origin - (float)(n.AtY - n.HomeY) * unit + foot * unit;
        }
        touchUnits[(int)TouchHudPart.MenuRow] = unit;
        KeepTouchGround(TouchChild(entity, "m_deco"), touchLayout.IsCompact ? 0 : low);
        if (low == 0) return;
        if (touchLayout.IsCompact)
        {
            MoveTouchOuterIcon(m, inside, above);
            if (touchOpen is TouchOpen.Buffs or TouchOpen.Map) (low, above) = (1, 0);       // the menu's own icon alone
        }
        float cell = TouchMenu.Cell(unit, touchLayout.PxPerMm), scale = TouchMenu.Scale(unit, touchLayout.PxPerMm) * unit, right = touchLayout.Width - touchLayout.HudSide - TouchMenu.Edge * unit;
        float h = TouchMenu.RowHeight * scale;
        touchPlaces.Set(TouchHudPart.MenuRow, right - low * cell, end - h, low * cell, h);
        if (above == 0) return;
        (float w, h) = (Math.Min(above, TouchMenu.Columns) * cell, TouchMenu.Rows(above) * TouchMenu.RowStep * scale);
        touchPlaces.Set(TouchHudPart.MenuIcons, right - w, end - h, w, h);
        if (touchLayout.IsCompact) touchPlaces.SetOuterIcon(cell, above);
    }

    AsContainer touchGround;        // the shadows under the menu's bottom row: one picture of six, below the icons
    double touchGroundX, touchGroundY;
    bool touchGroundOn;

    void KeepTouchGround(AsContainer ground, int icons)
    {
        if (ground != touchGround)
        {
            touchGround = ground;
            if (ground == null) return;
            (touchGroundX, touchGroundY, touchGroundOn) = (ground.Matrix.Tx, ground.Matrix.Ty, ground.IsVisible);
        }
        // a shadow stands under each icon or none does
        if (ground != null) ground.IsVisible = touchGroundOn && icons == TouchMenu.Columns;
    }

    /// <summary>The shadows go with the bottom row's icons, as much larger as they are; on the left the picture is mirrored, as the row is.</summary>
    /// <param name="outer">The row's icon next to the window's edge.</param>
    void PlaceTouchGround(in TouchNudge outer, float scale)
    {
        if (touchGround is not { Parent: not null } ground) return;
        double a = touchPlaces.MenuOnLeft(TouchHudPart.MenuRow) ? -scale : scale;
        var button = new Vector2((float)outer.Button.Matrix.Tx, (float)outer.Button.Matrix.Ty) + new Vector2(TouchMenu.Button, TouchMenu.Button) * .5f;
        // the icon's middle at home and now, in the menu's own units
        double homeX = outer.In.Matrix.Tx + outer.HomeX + button.X, homeY = outer.In.Matrix.Ty + outer.HomeY + button.Y;
        double x = outer.In.Matrix.Tx + outer.AtX + button.X * scale, y = outer.In.Matrix.Ty + outer.AtY + button.Y * scale;
        SetTouchGround(ground, a, scale, Math.Round(x - (homeX - touchGroundX) * a, 3), Math.Round(y - (homeY - touchGroundY) * scale, 3));
    }

    static void SetTouchGround(AsContainer ground, double a, double d, double x, double y)
    {
        var t = ground.Matrix;
        if (t.A == a && t.D == d && t.Tx == x && t.Ty == y) return;
        (t.A, t.D, t.Tx, t.Ty) = (a, d, x, y);
        ground.Matrix = t;
        ground.ScriptMoved();
    }

    void HomeTouchGround()
    {
        if (touchGround is { Parent: not null } ground)
        {
            SetTouchGround(ground, 1.0, 1.0, touchGroundX, touchGroundY);
            ground.IsVisible = touchGroundOn;
        }
        touchGround = null;
    }

    /// <summary>An object's own origin in window pixels.</summary>
    static Vector2 TouchOrigin(MovieDialog m, in TouchNudge n)
    {
        var (x, y) = n.Object.LocalToGlobal(0, 0);
        return m.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y);
    }

    /// <summary>The menu icon in whose cell a point lies, -1 for none.</summary>
    int TouchMenuCell(Vector2 at)
    {
        if (!touchPlaced || !MovieDialog.IsViewShown(gameMenuMovie)) return -1;
        for (int i = 0; i < touchNudges.Count; i++) if (touchNudges[i].Cell.HasPoint(at)) return i;
        return -1;
    }

    /// <summary>The menu icon under a finger that has a list, -1 for none and where an open list lies over it.</summary>
    int TouchListIcon(Viewport vp, Vector2 at)
    {
        int i = TouchMenuCell(at);
        return i < 0 || touchNudges[i].List == null || TouchRoute.IsWindow(As3View.TopLayerAt(vp, at)) || TouchListAt(at) ? -1 : i;
    }

    /// <summary>A list that a menu icon has open lies under a point.</summary>
    bool TouchListAt(Vector2 at)
    {
        if (!touchPlaced || !MovieDialog.IsViewShown(gameMenuMovie)) return false;
        foreach (ref readonly var n in CollectionsMarshal.AsSpan(touchNudges))
            if (TouchList(n) is { } list && TouchRect(gameMenuMovie, list).HasPoint(at)) return true;
        return false;
    }

    /// <summary>The open list's box in stage units, for the guide's arrows.</summary>
    (double X, double Y, double W, double H)? TouchOpenListBox()
    {
        if (!touchUp || !touchPlaced || !MovieDialog.IsViewShown(gameMenuMovie)) return null;
        foreach (ref readonly var n in CollectionsMarshal.AsSpan(touchNudges))
            if (TouchList(n) is { } list)
            {
                var r = TouchRect(gameMenuMovie, list);
                return (r.Position.X / u, r.Position.Y / u, r.Size.X / u, r.Size.Y / u);
            }
        return null;
    }

    /// <summary>The list a menu icon has open.</summary>
    AsContainer TouchList(in TouchNudge n) => n.List == null ? null : gameMenuMovie.Host.GetSlot(n.Button, "_dropdownRef") as AsContainer;

    /// <summary>A tap on an icon with a list. The script shows the list under a resting mouse, and a click there opens the list's last
    /// window: the tap is the mouse coming to rest, and a second one takes it away.</summary>
    void TapTouchList(Viewport vp, int icon)
    {
        bool open = TouchList(touchNudges[icon]) != null;
        TouchMouseAway(vp);
        if (open) return;
        SendTouchMouse(vp, touchNudges[icon].Middle, 0);
        touchRests = true;
    }

    /// <summary>The mouse that a finger left on an icon goes away, and with it what it holds open.</summary>
    void TouchMouseAway(Viewport vp)
    {
        if (!touchRests) return;
        touchRests = false;
        if (touchPlaced && MovieDialog.IsViewShown(gameMenuMovie))
            foreach (ref readonly var n in CollectionsMarshal.AsSpan(touchNudges))
                if (TouchList(n) != null) gameMenuMovie.Host.Invoke(n.Button, "hideDropdown");
        SendTouchMouse(vp, new Vector2(-64f, -64f), 0);
    }

    /// <summary>The cell of a menu icon, by its number in its rows.</summary>
    Rect2 TouchCell(TouchHudPart part, int number)
    {
        float unit = touchUnits[(int)part], cell = TouchMenu.Cell(unit, touchLayout.PxPerMm), scale = TouchMenu.Scale(unit, touchLayout.PxPerMm);
        int columns = part == TouchHudPart.MenuRow ? int.MaxValue : TouchMenu.Columns, column = number % columns;
        float step = TouchMenu.RowStep * scale * unit, h = part == TouchHudPart.MenuRow ? TouchMenu.RowHeight * scale * unit : step;
        float left = touchPlaces.MenuOnLeft(part) ? touchPlaces.X(part) + column * cell : touchPlaces.X(part) + touchPlaces.Width(part) - (column + 1) * cell;
        float bottom = touchPlaces.Y(part) + touchPlaces.Height(part) - number / columns * step;
        return new Rect2(left, bottom - h, cell, h);
    }

    void PlaceTouchIcon(ref TouchNudge n)
    {
        if (n.Number < 0) return;
        float unit = touchUnits[(int)n.Part], cell = TouchMenu.Cell(unit, touchLayout.PxPerMm), scale = TouchMenu.Scale(unit, touchLayout.PxPerMm);
        n.Cell = TouchCell(n.Part, n.Number);
        float left = n.Cell.Position.X, bottom = n.Cell.End.Y;
        var button = new Vector2((float)n.Button.Matrix.Tx, (float)n.Button.Matrix.Ty) + new Vector2(TouchMenu.Button, TouchMenu.Button) * .5f;
        var origin = new Vector2(TouchMenu.Middle(left, cell) - button.X * scale * unit, Mathf.Round(bottom - touchMenuFoot * scale * unit));
        n.Middle = origin + button * scale * unit;
        var home = TouchOrigin(gameMenuMovie, n) - new Vector2((float)(n.AtX - n.HomeX), (float)(n.AtY - n.HomeY)) * unit;
        // to a thousandth of a unit: the same place is the same value each time
        MoveTouchNudge(ref n, n.HomeX + Math.Round((origin.X - home.X) / unit, 3), n.HomeY + Math.Round((origin.Y - home.Y) / unit, 3), scale);
        if (n.Number == 0 && n.Part == TouchHudPart.MenuRow) PlaceTouchGround(n, scale);
        PlaceTouchList(ref n, unit, scale);
    }

    /// <summary>The buffs drawn natively have no place of their own while the controls show: a shape is found for icons large enough
    /// for a phone. What was moved of the movie's icons before goes home.</summary>
    void SetTouchBuffs(TouchHudPart part, float unit)
    {
        for (int i = touchNudges.Count - 1; i >= 0; i--)
            if (touchNudges[i].Part == part)
            {
                HomeTouchNudge(touchNudges[i]);
                touchNudges.RemoveAt(i);
            }
        float icon = Mathf.Round(Mathf.Max(BuffIcon.Size * unit, BuffIconMm * touchLayout.PxPerMm));
        if (touchLayout.IsCompact)
        {
            bool all = touchOpen == TouchOpen.Buffs;
            touchPlaces.SetGrid(part, icon, icon * 42f / BuffIcon.Size, all ? Math.Max(playerInfo.Effects.Active, CompactBuffs + 1) : CompactBuffs + 1,
                all ? AllBuffColumns : CompactBuffColumns, all ? AllBuffRows : CompactBuffRows);
            return;
        }
        touchPlaces.SetGrid(part, icon, icon * 42f / BuffIcon.Size, part == TouchHudPart.Buffs ? BuffsWanted : DebuffsWanted, BuffColumns, BuffRows);
    }

    void PlaceTouchBuffs(bool debuffs)
    {
        if (playerInfo is not { BuffStrip.Root.Parent: { } clip, Effects: { } effects }) return;
        var part = debuffs ? TouchHudPart.Debuffs : TouchHudPart.Buffs;
        if (touchPlaces.Width(part) <= 0f || touchPlaces.Columns(part) == 0) return;
        float icon = touchPlaces.IconSize(part), unit = touchUnits[(int)part];
        bool leftward = touchPlaces.Leftward(part);
        var corner = new Vector2(leftward ? touchPlaces.X(part) + touchPlaces.Width(part) - icon : touchPlaces.X(part), touchPlaces.Y(part) + touchPlaces.Height(part) - icon);
        var at = playerInfoMovie.View.GetGlobalTransformWithCanvas().AffineInverse() * corner.Round();
        var (x, y) = clip.GlobalToLocal(at.X, at.Y);
        // to a hundredth of a unit: the same place is the same value each time
        var place = new BuffRowPlace(Math.Round(x, 2), Math.Round(y, 2), icon / (BuffIcon.Size * unit), BuffTextMm * touchLayout.PxPerMm / unit,
            touchPlaces.Columns(part), touchPlaces.Rows(part), leftward);
        if (touchLayout.IsCompact) effects.PlaceTogether(place, touchOpen == TouchOpen.Buffs ? int.MaxValue : CompactBuffs);
        else effects.PlaceStrip(debuffs, place);
    }

    int TouchNudgeOf(AsDisplayObject o)
    {
        for (int i = 0; i < touchNudges.Count; i++) if (touchNudges[i].Object == o) return i;
        return -1;
    }

    void PlaceTouchNudges()
    {
        foreach (ref var n in CollectionsMarshal.AsSpan(touchNudges))
        {
            if (touchPlaces.Width(n.Part) <= 0f) continue;
            if (n.Button != null)
            {
                if (touchOpen is not (TouchOpen.Buffs or TouchOpen.Map)) PlaceTouchIcon(ref n);
                continue;
            }
            double x = n.HomeX, y = n.HomeY;
            float unit = touchUnits[(int)n.Part];
            if (touchPlaces.Moved(n.Part))
            {
                x += WholeShift(touchPlaces.X(n.Part) - touchHomes[(int)n.Part].X) / unit;
                y += WholeShift(touchPlaces.Y(n.Part) - touchHomes[(int)n.Part].Y) / unit;
            }
            MoveTouchNudge(ref n, x, y);
        }
    }

    /// <summary>The list a menu icon opens has its own size and stands over the icon's middle, as the script has it; at the screen's
    /// end it is moved into the safe area. The script counts its place in the icon's larger units.</summary>
    void PlaceTouchList(ref TouchNudge n, float unit, float scale)
    {
        var host = gameMenuMovie.Host;
        if (n.List == null)
        {
            if (!Rt.ToBoolean(host.Get(n.Button, "dropdown"))) return;
            n.List = host.Get(n.Button, "menuOffset");
            if (n.List == null) return;
            (n.ListLeft, n.ListBottom) = (Rt.ToNumber(host.Get(n.List, "left")), Rt.ToNumber(host.Get(n.List, "bottom")));
        }
        // the script's own variable: asking its getter is a call into the script, for each icon in every round
        object data = host.GetSlot(n.Button, "_dataProvider") ?? host.Get(n.Button, "dataProvider");
        int rows = data is AsArray a ? a.Length : data != null ? (int)Rt.ToNumber(host.Get(data, "length")) : 0;
        if (n.ListFor == n.Middle.X && n.ListScale == scale && n.ListRows == rows) return;
        (n.ListFor, n.ListScale, n.ListRows) = (n.Middle.X, scale, rows);
        float gap = TouchHudPlaces.Gap * unit, half = MenuListW * .5f * unit;
        float middle = Mathf.Max(touchLayout.InsetLeft + gap + half, Mathf.Min(n.Middle.X, touchLayout.Width - touchLayout.InsetRight - gap - half));
        host.Set(n.List, "left", TouchMenu.Button * .5 + ((middle - n.Middle.X - half) / unit) / scale);
        double h = n.ListRows * Rt.ToNumber(host.Get(n.Button, "menuHeight")) + 2.0 * Rt.ToNumber(host.Get(n.Button, "menuMargin"))
            + (host.Get(n.Button, "menuPadding") is { } pad ? Rt.ToNumber(host.Get(pad, "top")) + Rt.ToNumber(host.Get(pad, "bottom")) : 0.0);
        host.Set(n.List, "bottom", n.ListBottom + h - h / scale);
    }

    /// <summary>A place alone: the object keeps the size it has.</summary>
    static void ShiftTouchObject(AsDisplayObject o, double x, double y)
    {
        var t = o.Matrix;
        if (t.Tx == x && t.Ty == y) return;
        (t.Tx, t.Ty) = (x, y);
        o.Matrix = t;
        o.ScriptMoved();
    }

    static void MoveTouchNudge(ref TouchNudge n, double x, double y, double scale = 1.0)
    {
        ScaleTouchNudge(n, scale);
        ShiftTouchObject(n.Object, x, y);
        (n.AtX, n.AtY) = (x, y);
    }

    static void ScaleTouchNudge(in TouchNudge n, double scale)
    {
        var t = n.Object.Matrix;
        if (n.Button == null || t.A == scale && t.D == scale) return;
        (t.A, t.D) = (scale, scale);
        n.Object.Matrix = t;
        n.Object.ScriptMoved();
    }

    static void HomeTouchNudge(in TouchNudge n)
    {
        if (n.Object.Parent != n.In) return;
        ScaleTouchNudge(n, 1.0);
        // what the script moved since is at its own place already
        ShiftTouchObject(n.Object, n.Object.Matrix.Tx == n.AtX ? n.HomeX : n.Object.Matrix.Tx, n.Object.Matrix.Ty == n.AtY ? n.HomeY : n.Object.Matrix.Ty);
    }

    /// <summary>Every part back to where the client has it.</summary>
    /// <param name="layout">Also lay out again what stands by the minimap; not when the scene ends.</param>
    void HomeTouchPlaces(bool layout = true)
    {
        LeaveCompactPanel();
        if (!touchPlaced) return;
        HomeTouchPopup();
        touchPlaced = false;
        bool minimapMoved = touchMoved[(int)TouchHudPart.Minimap] is { } map && IsInstanceValid(map) && !map.Released;
        for (int i = 0; i < touchMoved.Length; i++)
        {
            if (touchMoved[i] is { } m) HomeTouchMovie(m);
            touchMoved[i] = null;
        }
        if (eventWidgets != null) foreach (var m in eventWidgets) HomeTouchMovie(m);
        if (minimapMoved && layout) EventFieldMinimapLoaded();
        foreach (ref var n in CollectionsMarshal.AsSpan(touchNudges))
        {
            if (n.Object.Parent == n.In && n.List != null && gameMenuMovie is { Released: false, Host: { } host })
            {
                host.Set(n.List, "left", n.ListLeft);
                host.Set(n.List, "bottom", n.ListBottom);
            }
            HomeTouchNudge(n);
        }
        touchNudges.Clear();
        HomeTouchGround();
        touchOpen = TouchOpen.None;
        SyncTouchCompact();
        playerInfo?.Effects?.PlaceTogether(null);
        playerInfo?.Effects?.PlaceStrip(debuffs: false, null);
        playerInfo?.Effects?.PlaceStrip(debuffs: true, null);
        questGuideSide?.SetPageRows(QuestGuideController.AllRows);
        touchPlaces.Forget();
        (touchPlaceLayout, touchPlaceShown) = (-1, 0);
    }

    // ---- the quests and the chat under a finger ----

    int touchScrollFinger = -1, touchActionFinger = -1;
    bool touchScrolling;            // the finger moved: no tap any more
    float touchScrollY;

    MovieDialog touchScrollMovie;   // the chat window the finger is on

    /// <summary>The phone's chat lies under a point: its open window covers the small map where the line leaves it no other room.</summary>
    bool PhoneChatAt(Vector2 at) => phoneChat != null && groupMessenger is { } m && IsInstanceValid(m) && MovieDialog.IsViewShown(m) && m.View.HitsShapesAt(at);

    /// <summary>Whether the quests or a chat window lie under a point, and there the chat's lines.</summary>
    TouchPiece TouchPieceAt(Vector2 at)
    {
        if (PhoneChatAt(at)) return TouchPiece.Taps;
        if (questGuide is { } quests && IsInstanceValid(quests) && MovieDialog.IsViewShown(quests) && quests.View.HitsShapesAt(at)) return TouchPiece.Taps;
        if (CompactPanelAt(at)) return TouchPiece.Taps;
        if (TouchBuffAt(at)) return TouchPiece.Taps;      // held, it shows its tooltip
        if (TouchChatAt(at) is not { } m) return TouchPiece.None;
        return TouchChatLines(m).HasPoint(at) ? TouchPiece.Lines : TouchPiece.Taps;
    }

    bool TouchBuffAt(Vector2 at) => touchPlaced && (TouchPlaceBox(TouchHudPart.Buffs).HasPoint(at) || TouchPlaceBox(TouchHudPart.Debuffs).HasPoint(at));

    Rect2 TouchPlaceBox(TouchHudPart part) => new(touchPlaces.X(part), touchPlaces.Y(part), touchPlaces.Width(part), touchPlaces.Height(part));

    /// <summary>The chat window under a point, the one drawn last: a tab pulled out has a window of its own.</summary>
    MovieDialog TouchChatAt(Vector2 at)
    {
        for (int i = messengers.Count - 1; i >= 0; i--)
            if (messengers[i].Movie is { } m && IsInstanceValid(m) && MovieDialog.IsViewShown(m) && m.View.HitsShapesAt(at)) return m;
        return null;
    }

    AsTextField TouchChatLog(MovieDialog m) =>
        m.Host?.Child("m_textOutput") is { } output ? m.Host.Get(output, "textField") as AsTextField : null;

    /// <summary>The native window of a chat dialog, null for the movie's.</summary>
    ChatWindow TouchChatWindow(MovieDialog m)
    {
        foreach (var (movie, side) in messengers) if (movie == m) return side.Native as ChatWindow;
        return null;
    }

    /// <summary>Where a chat dialog's lines are, in window pixels; empty when it shows none.</summary>
    Rect2 TouchChatLines(MovieDialog m)
    {
        if (TouchChatWindow(m) is not { } window) return TouchChatLog(m) is { } log ? TouchRect(m, log) : default;
        var at = window.LogRect;
        return m.Host?.Entity is AsDisplayObject panel ? TouchRect(m, panel, new RectD(at.X, at.Y, at.W, at.H)) : default;
    }

    /// <summary>The lines follow the finger.</summary>
    void ScrollTouchChat(float y)
    {
        if (touchScrollMovie is not { } m || !IsInstanceValid(m) || m.Released || !MovieDialog.IsViewShown(m)) return;
        if (TouchChatWindow(m) is { } window)
        {
            var scroll = window.Log.Scroll;
            int rows = TouchRows(y, TouchChatLines(m).Size.Y / scroll.ShownRows);
            if (rows != 0) scroll.MoveTo(scroll.First - rows);
            return;
        }
        if (TouchChatLog(m) is not { } log) return;
        float line = TouchRect(m, log).Size.Y / Math.Max(1, log.bottomScrollV - log.scrollV + 1);
        int lines = TouchRows(y, line);
        if (lines != 0) log.scrollV = Math.Clamp(log.scrollV - lines, 1, Math.Max(1, log.maxScrollV));
    }

    /// <summary>How many whole rows the finger went down since the last ones were taken.</summary>
    int TouchRows(float y, float row)
    {
        if (row <= 0f) return 0;
        float moved = (y - touchScrollY) / row;
        int rows = (int)(moved + MathF.CopySign(0.01f, moved));    // a finger back where it was gives every row back: no rounding error may hold one
        touchScrollY += rows * row;
        return rows;
    }
}
