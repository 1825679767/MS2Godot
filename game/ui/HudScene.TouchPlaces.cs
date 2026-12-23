using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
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
    const double TouchPlaceSeconds = 1.5, TouchPlaceCheckSeconds = 0.1;
    const int TouchParts = TouchHudPlaces.Parts;
    /// <summary>Stage units: the tracker's width and page bar, one of its rows with the gap, the notices' handle, and how far down the
    /// menu's own column of icons its bottom row starts, and how far that row reaches up from the window's edge.</summary>
    const float QuestWidth = 298f, QuestBar = 36f, NoticeHandleW = 40f, NoticeHandleH = 100f, MenuBottomRow = 90f, MenuRowTop = 108f;
    /// <summary>Stage units: the health globe, and a full row of buffs.</summary>
    const float GlobeWidth = 140f, BuffRowW = 292f, BuffRowH = 40f;

    /// <summary>An object moved inside its movie: where the script last put it and where it is now.</summary>
    struct TouchNudge
    {
        public AsDisplayObject Object;
        public AsContainer In;
        public TouchHudPart Part;
        public double HomeX, HomeY, AtX, AtY;
    }

    readonly TouchHudPlaces touchPlaces = new();
    readonly List<TouchNudge> touchNudges = new();
    readonly MovieDialog[] touchMoved = new MovieDialog[TouchParts];   // the movies away from home
    readonly double[] touchMovedX = new double[TouchParts], touchMovedY = new double[TouchParts];
    bool touchPlaced;
    double touchPlaceWait, touchPlaceCheck;
    int touchPlaceLayout = -1;
    uint touchPlaceShown;
    int touchPlaceQuests;

    /// <summary>Each frame while the controls are up. The parts are measured again when one comes or goes, when the tracker's list
    /// or the layout changes, and every <see cref="TouchPlaceSeconds"/> for what changes inside them.</summary>
    void RefreshTouchPlaces(double delta)
    {
        touchPlaceWait -= delta;
        touchPlaceCheck -= delta;
        bool changed = touchPlaceLayout != touchLayout.Version;
        if (!changed && touchPlaceCheck > 0) return;
        touchPlaceCheck = TouchPlaceCheckSeconds;
        uint shown = TouchPartsShown();
        int quests = questGuideSide == null ? 0 : (int)questGuideSide.ListTop * 100 + questGuideSide.ListedRows;
        if (!changed && shown == touchPlaceShown && quests == touchPlaceQuests && touchPlaceWait > 0) return;
        touchPlaceQuests = quests;
        touchPlaceWait = TouchPlaceSeconds;
        touchPlaceLayout = touchLayout.Version;
        PlaceTouchParts();
        touchPlaceShown = TouchPartsShown();
    }

    MovieDialog TouchPartMovie(TouchHudPart part) => part switch
    {
        TouchHudPart.BossBar => targetBar,
        TouchHudPart.StatBar or TouchHudPart.Buffs or TouchHudPart.Debuffs => playerInfoMovie,
        TouchHudPart.Party => partyMovie,
        TouchHudPart.Minimap => minimap,
        TouchHudPart.Navigator => TouchNavigator(),
        TouchHudPart.Chat => messengers.Count > 0 ? messengers[0].Movie : null,
        TouchHudPart.Quests => questGuide,
        TouchHudPart.GroupChat => groupMessenger,
        TouchHudPart.Notice => notice,
        TouchHudPart.MenuIcons or TouchHudPart.Portrait => gameMenuMovie,
        TouchHudPart.CastBar => castingBar,
        _ => null,
    };

    /// <summary>The parts that are objects inside a movie.</summary>
    static bool TouchInside(TouchHudPart part) =>
        part is TouchHudPart.MenuIcons or TouchHudPart.Portrait or TouchHudPart.Buffs or TouchHudPart.Debuffs;

    MovieDialog TouchNavigator()
    {
        foreach (var m in eventWidgets) if (m?.Host?.Controller is LevelUpPackageWidgetController) return m;
        return null;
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
            if (MovieDialog.IsViewShown(m) && m.Host?.Entity is AsDisplayObject { EffectivelyVisible: true }) bits |= 1u << (int)part;
        }
        return bits;
    }

    void PlaceTouchParts()
    {
        touchPlaces.Clear();
        float unit = 0f;
        for (var part = TouchHudPart.BossBar; (int)part < TouchParts; part++)
        {
            // the cast bar is measured hidden too: a short cast would be over before its bar is in place
            if (TouchPartMovie(part) is not { } m || !IsInstanceValid(m) || m.Released || m.View == null || m.Host?.Entity is not AsContainer e
                || (part != TouchHudPart.CastBar && !(MovieDialog.IsViewShown(m) && e.EffectivelyVisible))) continue;
            float u = Mathf.Abs(m.View.GetGlobalTransformWithCanvas().Scale.X);
            if (u <= 0f) continue;
            unit = u;
            if (TouchInside(part)) SetTouchNudges(m, e, part, u);
            else SetTouchMovie(m, e, part, u);
        }
        if (unit <= 0f) return;
        touchPlaces.Resolve(touchLayout, unit);
        touchPlaced = true;
        for (var part = TouchHudPlaces.FirstPlaced; (int)part < TouchParts; part++)
        {
            if (touchPlaces.Width(part) <= 0f) continue;    // does not show: it stays where it was put
            var m = TouchPartMovie(part);
            if (TouchInside(part)) continue;
            var at = touchHomes[(int)part];
            float dx = Mathf.Round(touchPlaces.X(part) - at.X), dy = Mathf.Round(touchPlaces.Y(part) - at.Y);
            MoveTouchMovie(part, m, touchPlaces.Moved(part) ? dx / unit : 0.0, touchPlaces.Moved(part) ? dy / unit : 0.0);
        }
        PlaceTouchNudges(unit);
        if (touchPlaces.Width(TouchHudPart.Quests) > 0f && questGuideSide != null)
            questGuideSide.SetPageRoom(touchPlaces.Room(TouchHudPart.Quests) / unit - questGuideSide.ListTop - QuestBar);
    }

    /// <summary>Where each part was measured this round, without its shift.</summary>
    readonly Vector2[] touchHomes = new Vector2[TouchParts];

    void SetTouchMovie(MovieDialog m, AsContainer e, TouchHudPart part, float unit)
    {
        if (m.Player?.HostLoader is not { } loader) return;
        var shift = new Vector2((float)loader.Matrix.Tx, (float)loader.Matrix.Ty) * unit;
        var r = TouchRect(m, e);
        if (r.Size.X <= 0f || r.Size.Y <= 0f) return;
        r.Position -= shift;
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
            r = new Rect2(Mathf.Max(0f, r.Position.X), r.GetCenter().Y - NoticeHandleH * .5f * unit, NoticeHandleW * unit, NoticeHandleH * unit);
        else if (part == TouchHudPart.StatBar && TouchChild(e, "m_playerInfo") is { } info && TouchRect(m, info) is { Size: var size } g && size != Vector2.Zero)
            r = new Rect2(g.GetCenter().X - GlobeWidth * .5f * unit, g.Position.Y, GlobeWidth * unit, g.Size.Y);     // the bars beside it are hidden
        touchHomes[(int)part] = r.Position;
        touchPlaces.Set(part, r.Position.X, r.Position.Y, r.Size.X, r.Size.Y, minH: minH);
    }

    /// <summary>What a movie shows of an object, in window pixels.</summary>
    static Rect2 TouchRect(MovieDialog m, AsDisplayObject o)
    {
        var b = o is AsContainer c ? c.VisibleBounds() : o.GetBounds(o);
        if (b.IsEmpty) return default;
        var (x0, y0) = o.LocalToGlobal(b.X, b.Y);
        var (x1, y1) = o.LocalToGlobal(b.X + b.W, b.Y + b.H);
        var t = m.View.GetGlobalTransformWithCanvas();
        var p = t * new Vector2((float)x0, (float)y0);
        return new Rect2(p, t * new Vector2((float)x1, (float)y1) - p).Abs();
    }

    void MoveTouchMovie(TouchHudPart part, MovieDialog m, double x, double y)
    {
        int i = (int)part;
        if (touchMoved[i] is { } old && old != m) HomeTouchMovie(old);
        if (m?.Player?.HostLoader is not { } loader) { touchMoved[i] = null; return; }
        ShiftTouchLoader(loader, x, y);
        (touchMovedX[i], touchMovedY[i]) = (x, y);
        touchMoved[i] = x != 0.0 || y != 0.0 ? m : null;
    }

    static void HomeTouchMovie(MovieDialog m)
    {
        if (IsInstanceValid(m) && !m.Released && m.Player?.HostLoader is { } loader) ShiftTouchLoader(loader, 0.0, 0.0);
    }

    static void ShiftTouchLoader(AsDisplayObject loader, double x, double y)
    {
        var t = loader.Matrix;
        if (t.Tx == x && t.Ty == y) return;
        (t.Tx, t.Ty) = (x, y);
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
            TouchHudPart.MenuIcons => TouchChild(entity, "m_menus"),
            TouchHudPart.Buffs or TouchHudPart.Debuffs => (effects?.ContainerA as AsDisplayObject)?.Parent,
            _ => entity,
        };
        if (inside == null) return;
        for (int i = touchNudges.Count - 1; i >= 0; i--)
        {
            ref var n = ref CollectionsMarshal.AsSpan(touchNudges)[i];
            if (n.Part != part) continue;
            if (n.In != inside || n.Object.Parent != inside) { touchNudges.RemoveAt(i); continue; }
            // the script put it somewhere since: that is its home now
            if (n.Object.Matrix.Tx != n.AtX) n.HomeX = n.AtX = n.Object.Matrix.Tx;
            if (n.Object.Matrix.Ty != n.AtY) n.HomeY = n.AtY = n.Object.Matrix.Ty;
        }
        Rect2 all = default, bottom = default;
        foreach (var k in inside.Children)
        {
            if (k == null) continue;
            if (part switch
            {
                TouchHudPart.Portrait => k.InstanceName is "m_menus" or "m_quest" or "m_bg" or "m_deco",
                TouchHudPart.Buffs => !effects.IsBuffSide(k),
                TouchHudPart.Debuffs => !effects.IsDebuffSide(k),
                _ => false,
            }) continue;
            int at = TouchNudgeOf(k);
            double homeY = at >= 0 ? touchNudges[at].HomeY : k.Matrix.Ty;
            if (part == TouchHudPart.MenuIcons && homeY >= MenuBottomRow)
            {
                if (k.IsVisible && TouchRect(m, k) is { Size: var size } low && size != Vector2.Zero) bottom = bottom.Size == Vector2.Zero ? low : bottom.Merge(low);
                continue;
            }
            if (at < 0)
            {
                at = touchNudges.Count;
                touchNudges.Add(new TouchNudge { Object = k, In = inside, Part = part,
                    HomeX = k.Matrix.Tx, HomeY = k.Matrix.Ty, AtX = k.Matrix.Tx, AtY = k.Matrix.Ty });
            }
            if (!k.IsVisible) continue;
            var n = touchNudges[at];
            var r = TouchRect(m, k);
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
        if (part == TouchHudPart.MenuIcons) touchPlaces.Set(TouchHudPart.MenuRow, bottom.Position.X, bottom.Position.Y, bottom.Size.X, bottom.Size.Y);
    }

    int TouchNudgeOf(AsDisplayObject o)
    {
        for (int i = 0; i < touchNudges.Count; i++) if (touchNudges[i].Object == o) return i;
        return -1;
    }

    void PlaceTouchNudges(float unit)
    {
        foreach (ref var n in CollectionsMarshal.AsSpan(touchNudges))
        {
            if (touchPlaces.Width(n.Part) <= 0f) continue;
            double x = n.HomeX, y = n.HomeY;
            if (touchPlaces.Moved(n.Part))
            {
                x += Mathf.Round(touchPlaces.X(n.Part) - touchHomes[(int)n.Part].X) / unit;
                y += Mathf.Round(touchPlaces.Y(n.Part) - touchHomes[(int)n.Part].Y) / unit;
            }
            MoveTouchNudge(ref n, x, y);
        }
    }

    static void MoveTouchNudge(ref TouchNudge n, double x, double y)
    {
        ShiftTouchLoader(n.Object, x, y);
        (n.AtX, n.AtY) = (x, y);
    }

    /// <summary>Every part back to where the client has it.</summary>
    void HomeTouchPlaces()
    {
        if (!touchPlaced) return;
        touchPlaced = false;
        for (int i = 0; i < touchMoved.Length; i++)
        {
            if (touchMoved[i] is { } m) HomeTouchMovie(m);
            touchMoved[i] = null;
        }
        foreach (ref var n in CollectionsMarshal.AsSpan(touchNudges))
        {
            if (n.Object.Parent != n.In) continue;
            // what the script moved since is at its own place already
            ShiftTouchLoader(n.Object, n.Object.Matrix.Tx == n.AtX ? n.HomeX : n.Object.Matrix.Tx, n.Object.Matrix.Ty == n.AtY ? n.HomeY : n.Object.Matrix.Ty);
        }
        touchNudges.Clear();
        questGuideSide?.SetPageRows(QuestGuideController.AllRows);
        (touchPlaceLayout, touchPlaceShown) = (-1, 0);
    }

    // ---- the quests and the chat under a finger ----

    int touchScrollFinger = -1;
    bool touchScrolling;            // the finger moved: no tap any more
    float touchScrollY;

    /// <summary>Whether the quests or the chat window lie under a point, and there the chat's lines.</summary>
    TouchPiece TouchPieceAt(Vector2 at)
    {
        if (questGuide is { } quests && IsInstanceValid(quests) && MovieDialog.IsViewShown(quests) && quests.View.HitsShapesAt(at)) return TouchPiece.Taps;
        if (messengers.Count == 0 || messengers[0].Movie is not { } m || !MovieDialog.IsViewShown(m) || !m.View.HitsShapesAt(at)) return TouchPiece.None;
        return TouchChatLog(m) is { } log && TouchRect(m, log).HasPoint(at) ? TouchPiece.Lines : TouchPiece.Taps;
    }

    static AsTextField TouchChatLog(MovieDialog m) =>
        m.Host?.Child("m_textOutput") is { } output ? m.Host.Get(output, "textField") as AsTextField : null;

    /// <summary>The lines follow the finger.</summary>
    void ScrollTouchChat(float y)
    {
        if (messengers.Count == 0 || messengers[0].Movie is not { } m || !MovieDialog.IsViewShown(m) || TouchChatLog(m) is not { } log) return;
        float line = TouchRect(m, log).Size.Y / Math.Max(1, log.bottomScrollV - log.scrollV + 1);
        if (line <= 0f) return;
        float moved = (y - touchScrollY) / line;
        int lines = (int)(moved + MathF.CopySign(0.01f, moved));    // a finger back where it was gives every line back: no rounding error may hold one
        if (lines == 0) return;
        touchScrollY += lines * line;
        log.scrollV = Math.Clamp(log.scrollV - lines, 1, Math.Max(1, log.maxScrollV));
    }
}
