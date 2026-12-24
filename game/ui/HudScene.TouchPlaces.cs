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
    /// <summary>After a field entry the HUD's movies fill at different moments: until this long after it no part keeps a place it had
    /// to take while another one was not there yet.</summary>
    const double TouchSettleSeconds = 3.0;
    const double TouchPlaceSeconds = 1.5, TouchPlaceCheckSeconds = 0.1;
    const int TouchParts = TouchHudPlaces.Parts;
    /// <summary>Stage units: the tracker's width and page bar, one of its rows with the gap, the notices' handle, and how far down the
    /// menu's own column of icons its bottom row starts, and how far that row reaches up from the window's edge.</summary>
    const float QuestWidth = 298f, QuestBar = 36f, NoticeHandleW = 40f, NoticeHandleH = 100f, MenuBottomRow = 90f, MenuRowTop = 108f;
    /// <summary>Stage units: the health globe, and a full row of buffs.</summary>
    const float GlobeWidth = 140f, BuffRowW = 292f, BuffRowH = 40f;
    /// <summary>Stage units: the kill combo with its bar.</summary>
    const float KillCountW = 384f, KillCountH = 114f;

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
    double touchPlaceWait, touchPlaceCheck, touchSettle;
    int touchPlaceLayout = -1, touchPlaceField = -1;
    uint touchPlaceShown;
    int touchPlaceQuests;

    /// <summary>Each frame while the controls are up. The parts are measured again when one comes or goes, when the tracker's list
    /// or the layout changes, and every <see cref="TouchPlaceSeconds"/> for what changes inside them. Nothing moves while a finger is on
    /// the interface, except with the layout.</summary>
    void RefreshTouchPlaces(double delta)
    {
        touchPlaceWait -= delta;
        touchPlaceCheck -= delta;
        touchSettle -= delta;
        if (touchPlaceField != touchField) (touchPlaceField, touchSettle) = (touchField, TouchSettleSeconds);
        bool changed = touchPlaceLayout != touchLayout.Resolved;
        if (!changed && (touchPlaceCheck > 0 || touchUiFinger >= 0 || touchScrollFinger >= 0 || touchClickDown)) return;
        touchPlaceCheck = TouchPlaceCheckSeconds;
        uint shown = TouchPartsShown();
        int quests = questGuideSide == null ? 0 : (int)questGuideSide.ListTop * 100 + questGuideSide.ListedRows;
        if (!changed && shown == touchPlaceShown && quests == touchPlaceQuests && touchPlaceWait > 0) return;
        touchPlaceQuests = quests;
        touchPlaceWait = TouchPlaceSeconds;
        touchPlaceLayout = touchLayout.Resolved;
        if (touchSettle > 0) touchPlaces.Forget();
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
        TouchHudPart.Chat => phoneChat == null && messengers.Count > 0 ? messengers[0].Movie : null,
        TouchHudPart.Quests => questGuide,
        TouchHudPart.GroupChat => phoneChat == null ? groupMessenger : null,   // the phone's chat has the group chats as tabs
        TouchHudPart.Notice => notice,
        TouchHudPart.MenuIcons or TouchHudPart.Portrait => gameMenuMovie,
        TouchHudPart.CastBar => castingBar,
        TouchHudPart.KillCount => killCount,
        _ => null,
    };

    /// <summary>The parts that are objects inside a movie.</summary>
    static bool TouchInside(TouchHudPart part) =>
        part is TouchHudPart.MenuIcons or TouchHudPart.Portrait or TouchHudPart.Buffs or TouchHudPart.Debuffs;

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
            // these two are measured hidden too: a short cast would be over before its bar is in place, and the first kill would jump
            if (TouchPartMovie(part) is not { } m || !IsInstanceValid(m) || m.Released || m.View == null || m.Host?.Entity is not AsContainer e
                || (part is not (TouchHudPart.CastBar or TouchHudPart.KillCount) && !(MovieDialog.IsViewShown(m) && e.EffectivelyVisible))) continue;
            float u = Mathf.Abs(m.View.GetGlobalTransformWithCanvas().Scale.X);
            if (u <= 0f) continue;
            touchUnits[(int)part] = u;
            unit = Mathf.Max(unit, u);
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
            MoveTouchMovie(part, m, touchPlaces.Moved(part) ? dx / touchUnits[(int)part] : 0.0, touchPlaces.Moved(part) ? dy / touchUnits[(int)part] : 0.0);
        }
        PlaceTouchNudges();
        if (touchPlaces.Width(TouchHudPart.Quests) > 0f && questGuideSide != null)
            questGuideSide.SetPageRoom(touchPlaces.Room(TouchHudPart.Quests) / touchUnits[(int)TouchHudPart.Quests] - questGuideSide.ListTop - QuestBar);
    }

    /// <summary>Where each part was measured this round, without its shift.</summary>
    readonly Vector2[] touchHomes = new Vector2[TouchParts];
    /// <summary>Window pixels per stage unit of each part's movie: a movie may have a scale of its own.</summary>
    readonly float[] touchUnits = new float[TouchParts];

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
        bool moves = loader.Matrix.Tx != x || loader.Matrix.Ty != y;
        ShiftTouchLoader(loader, x, y);
        if (part == TouchHudPart.Navigator)
            foreach (var other in eventWidgets) if (other != m && IsInstanceValid(other) && !other.Released && other.Player?.HostLoader is { } same) ShiftTouchLoader(same, x, y);
        if (part == TouchHudPart.Minimap && moves) EventFieldMinimapLoaded();      // the event field's notices stand by its left edge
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

    void PlaceTouchNudges()
    {
        foreach (ref var n in CollectionsMarshal.AsSpan(touchNudges))
        {
            if (touchPlaces.Width(n.Part) <= 0f) continue;
            double x = n.HomeX, y = n.HomeY;
            if (touchPlaces.Moved(n.Part))
            {
                x += Mathf.Round(touchPlaces.X(n.Part) - touchHomes[(int)n.Part].X) / touchUnits[(int)n.Part];
                y += Mathf.Round(touchPlaces.Y(n.Part) - touchHomes[(int)n.Part].Y) / touchUnits[(int)n.Part];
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
    /// <param name="layout">Also lay out again what stands by the minimap; not when the scene ends.</param>
    void HomeTouchPlaces(bool layout = true)
    {
        if (!touchPlaced) return;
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
            if (n.Object.Parent != n.In) continue;
            // what the script moved since is at its own place already
            ShiftTouchLoader(n.Object, n.Object.Matrix.Tx == n.AtX ? n.HomeX : n.Object.Matrix.Tx, n.Object.Matrix.Ty == n.AtY ? n.HomeY : n.Object.Matrix.Ty);
        }
        touchNudges.Clear();
        questGuideSide?.SetPageRows(QuestGuideController.AllRows);
        touchPlaces.Forget();
        (touchPlaceLayout, touchPlaceShown) = (-1, 0);
    }

    // ---- the quests and the chat under a finger ----

    int touchScrollFinger = -1, touchActionFinger = -1;
    bool touchScrolling;            // the finger moved: no tap any more
    float touchScrollY;

    MovieDialog touchScrollMovie;   // the chat window the finger is on

    /// <summary>Whether the quests or a chat window lie under a point, and there the chat's lines.</summary>
    TouchPiece TouchPieceAt(Vector2 at)
    {
        if (phoneChat != null && groupMessenger is { } phone && IsInstanceValid(phone) && MovieDialog.IsViewShown(phone) && phone.View.HitsShapesAt(at)) return TouchPiece.Taps;
        if (questGuide is { } quests && IsInstanceValid(quests) && MovieDialog.IsViewShown(quests) && quests.View.HitsShapesAt(at)) return TouchPiece.Taps;
        if (TouchChatAt(at) is not { } m) return TouchPiece.None;
        return TouchChatLog(m) is { } log && TouchRect(m, log).HasPoint(at) ? TouchPiece.Lines : TouchPiece.Taps;
    }

    /// <summary>The chat window under a point, the one drawn last: a tab pulled out has a window of its own.</summary>
    MovieDialog TouchChatAt(Vector2 at)
    {
        for (int i = messengers.Count - 1; i >= 0; i--)
            if (messengers[i].Movie is { } m && IsInstanceValid(m) && MovieDialog.IsViewShown(m) && m.View.HitsShapesAt(at)) return m;
        return null;
    }

    static AsTextField TouchChatLog(MovieDialog m) =>
        m.Host?.Child("m_textOutput") is { } output ? m.Host.Get(output, "textField") as AsTextField : null;

    /// <summary>The lines follow the finger.</summary>
    void ScrollTouchChat(float y)
    {
        if (touchScrollMovie is not { } m || !IsInstanceValid(m) || m.Released || !MovieDialog.IsViewShown(m) || TouchChatLog(m) is not { } log) return;
        float line = TouchRect(m, log).Size.Y / Math.Max(1, log.bottomScrollV - log.scrollV + 1);
        if (line <= 0f) return;
        float moved = (y - touchScrollY) / line;
        int lines = (int)(moved + MathF.CopySign(0.01f, moved));    // a finger back where it was gives every line back: no rounding error may hold one
        if (lines == 0) return;
        touchScrollY += lines * line;
        log.scrollV = Math.Clamp(log.scrollV - lines, 1, Math.Max(1, log.maxScrollV));
    }
}
