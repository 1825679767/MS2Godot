using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// The large windows' census of the sweep: MS2_DIALOG_TOUCH (off, phone or tablet) opens every window once at that form, without the
/// closes, and appends one row per window to MS2_DIALOG_TOUCH_OUT: its shown part in pixels and mm, the edges of the safe area it
/// crosses, its scale, how many buttons and slots it shows, how many of them have their middle out of the area, and the smallest
/// one's size in mm with its name. The screen is the window's size at MS2_TOUCH_DPI with the insets of MS2_TOUCH_SAFE.
/// A window that does not open without its data is measured last from its movie alone (<see cref="BareWindow"/>): every part the movie
/// was drawn with shows, so its size is the most it can take; its form ends in "-bare".
/// A phone's own window is measured in its pixels, its frame included, and has the form "Phone-page".
/// MS2_DIALOG_TOUCH_NAMES: a file for the names of all those buttons, one row each with whether a finger beside it leaves it alone.
/// </summary>
public partial class DialogCloseAllDriver
{
    static readonly string touchForm = System.Environment.GetEnvironmentVariable("MS2_DIALOG_TOUCH");
    readonly string touchOut = System.Environment.GetEnvironmentVariable("MS2_DIALOG_TOUCH_OUT");
    readonly string touchNames = System.Environment.GetEnvironmentVariable("MS2_DIALOG_TOUCH_NAMES");
    static bool OpenOnly => !string.IsNullOrEmpty(touchForm);
    /// <summary>A large window is placed again while its opening move runs (0.6 s).</summary>
    const int TouchFrames = 60;

    void StartTouchCensus()
    {
        if (!OpenOnly) return;
        TouchDisplay.TestDevice = touchForm != "off";
        Ms2Godot.Settings.TouchWindows = touchForm switch
        {
            "off" => Ms2.Formats.Options.TouchOptions.Mode.Off,
            "phone" => Ms2.Formats.Options.TouchOptions.Mode.On,
            _ => Ms2.Formats.Options.TouchOptions.Mode.Auto,
        };
        if (touchOut != null)
            System.IO.File.AppendAllText(touchOut, "window\tmovie\tform\tx\ty\tw\th\twmm\thmm\tedges\tscale\ttargets\tout\tminmm\tsmallest\tunder7\toutside\ttold\tframe\n");
    }

    bool addedBare;

    /// <summary>A window's movie with nothing behind it: the layers, flags and entity of its controller, which itself never loads.</summary>
    sealed class BareWindow : UiController
    {
        readonly UiController like;
        public BareWindow(UiController like) => this.like = like;

        T Of<T>(string name) => (T)typeof(UiController).GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(like);
        public override string Movie => like.Movie;
        protected override string EntityMethod => Of<string>("EntityMethod");
        protected override bool IsDialog => like.IsDialogEntity;
        public override IEnumerable<string> Libraries => like.Libraries;
        public override bool AlwaysOn => like.AlwaysOn;
        public override bool NotClosable => like.NotClosable;
        public override bool ReopenedAtFieldEnter => like.ReopenedAtFieldEnter;
        public override bool FullViewportOverlay => like.FullViewportOverlay;
        public override int EntityLayer => like.EntityLayer;
        public override int LoadLayer => like.LoadLayer;
        public override int MovieGroup => like.MovieGroup;

        public override AsObject FindEntity()
        {
            if (base.FindEntity() is { } found) return found;
            typeof(UiController).GetProperty(nameof(Host))!.SetValue(like, Host);
            try { return like.FindEntity(); }
            finally { typeof(UiController).GetProperty(nameof(Host))!.SetValue(like, null); }
        }
    }

    /// <summary>The movies none of the cases opened, by their movie alone: the windows, and every other movie with something to press.</summary>
    void AddBareCases()
    {
        int n = 0;
        var limit = string.IsNullOrEmpty(only) ? null : only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        foreach (var t in typeof(UiController).Assembly.GetTypes().Concat(typeof(HudScene).Assembly.GetTypes())
                     .Where(t => !t.IsAbstract && typeof(UiController).IsAssignableFrom(t) && !t.ContainsGenericParameters && !t.FullName!.Contains(".Tests."))
                     .Distinct().OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            if (t == typeof(BareWindow) || seenTypes.Contains(t) || limit != null && !limit.Contains(t.Name)) continue;
            UiController like;
            try { like = MakeForCase(t); }
            catch (Exception) { like = (UiController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t); }
            BareWindow bare;
            WindowKind kind;
            try
            {
                bare = new BareWindow(like);
                kind = WindowMovies.KindOf(bare.Movie, TouchRoute.LayerOf(bare.LoadLayer, bare.AlwaysOn && bare.ReopenedAtFieldEnter), bare.IsDialogEntity, bare.FullViewportOverlay, bare.AlwaysOn || bare.NotClosable);
            }
            catch (Exception e) { Note($"{t.Name}: its layers need its data: {e.GetBaseException().Message}"); continue; }
            if (string.IsNullOrEmpty(bare.Movie)) continue;
            cases.Add(new Case { Name = t.Name, Controller = t, Bare = bare, Counts = kind != WindowKind.None });
            n++;
        }
        Note($"{n} windows by their movie alone");
    }

    static string PathOf(AsDisplayObject o, AsDisplayObject root)
    {
        var parts = new List<string>();
        for (; o != null && o != root && parts.Count < 3; o = o.Parent) if (!string.IsNullOrEmpty(o.name)) parts.Add(o.name);
        parts.Reverse();
        return string.Join(".", parts);
    }

    /// <summary>The shown press targets that take a press at their middle: a part covered by another object or scrolled away is none.</summary>
    static void Targets(Ms2.Avm2.Flash.Player p, AsDisplayObject root, AsDisplayObject o, RectD window, List<(string Path, string Name, RectD B)> found)
    {
        if (!o.IsVisible || o.ClipDepth != null || o.MaskOwner != null) return;
        if (WindowTargets.IsTarget(o))
        {
            var b = Shown(o, o.Parent?.ToGlobalMatrix() ?? Mat.Identity);
            // the panel itself listens for the press that brings the window to the front
            if (!b.IsEmpty && b.W * b.H < window.W * window.H * 0.5 && WindowTargets.TargetAt(p, root, b.X + b.W / 2, b.Y + b.H / 2) == o) found.Add((PathOf(o, root), o.name, b));
        }
        if (o is AsContainer { mouseChildren: true } c) foreach (var k in c.Children.ToList()) Targets(p, root, k, window, found);
    }

    /// <summary>The same for a window drawn by the engine, which has no objects: the parts its own hit test tells apart, by their boxes.</summary>
    static void Parts(MovieDialog md, AsDisplayObject e, Func<double, double, (string Name, int Index)> partAt, RectD window, List<(string Path, string Name, RectD B)> found)
    {
        const int Beside = 30;      // an X may stand out of the window's panel
        var boxes = new Dictionary<(string Name, int Index), (int L, int T, int R, int B)>();
        for (int y = -Beside; y < window.H + Beside; y++)
            for (int x = -Beside; x < window.W + Beside; x++)
            {
                var part = partAt(x + 0.5, y + 0.5);
                if (part.Name == null) continue;
                boxes[part] = boxes.TryGetValue(part, out var r) ? (Math.Min(r.L, x), Math.Min(r.T, y), Math.Max(r.R, x + 1), Math.Max(r.B, y + 1)) : (x, y, x + 1, y + 1);
            }
        foreach (var (part, r) in boxes)
        {
            var (ax, ay) = e.LocalToGlobal(r.L, r.T);
            var (bx, by) = e.LocalToGlobal(r.R, r.B);
            var b = new RectD(ax, ay, bx - ax, by - ay);
            if (md.LookAt((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2)).Hit != FingerHit.None) found.Add(($"{part.Name}{part.Index}", part.Name, b));
        }
    }

    /// <summary>The hit test of a window drawn by the engine, null for a movie.</summary>
    static Func<double, double, (string Name, int Index)> PartsOf(UiController c) => c switch
    {
        InventoryController { Native: BagWindow w } => (x, y) => w.HitTest(x, y) is { Part: not BagPart.None } h ? (h.Part == BagPart.Button ? w.Buttons[h.Index].Name : h.Part.ToString(), h.Index) : default,
        SkillBookTreeController { Native: SkillWindow w } => (x, y) => w.HitTest(x, y) is { Part: not SkillPart.None } h ? (h.Part.ToString(), h.Index) : default,
        MyInfoController { Native: CharacterWindow w } => (x, y) => w.HitTest(x, y) is { Part: not (CharacterSpot.None or CharacterSpot.Body or CharacterSpot.DragBar) } h ? (h.Part.ToString(), h.Index) : default,
        ShopController { Native: ShopWindow w } => (x, y) => w.HitTest(x, y) is { Part: not (ShopPart.None or ShopPart.Body or ShopPart.DragBar) } h ? (h.Part.ToString(), h.Index) : default,
        StoreDialogController { Native: StoreWindow w } => (x, y) => w.HitTest(x, y) is { Part: not (StorePart.None or StorePart.Body or StorePart.DragBar) } h ? (h.Part.ToString(), h.Index) : default,
        QuestDialogController { Native: QuestWindow w } => (x, y) => w.HitTest(x, y) is { Part: not (QuestSpot.None or QuestSpot.Body or QuestSpot.DragBar or QuestSpot.Panel) } h ? (h.Part.ToString(), h.Index) : default,
        _ => null,
    };

    /// <summary>A phone's own window: the parts a tap acts on, in the pixels of the screen. One scrolled out of its list is none.</summary>
    static IEnumerable<(string Name, PhoneRect Box)> PartsOf(PhoneWindow w)
    {
        w.Settle();
        foreach (var a in w.Areas)
        {
            if (a.Hidden) continue;
            var parts = a.Parts.Where(p => p.Tap != null || p.Slide != null).Select(p => (Part: p, p.Box));
            if (a.List is { } list)
                parts = parts.Concat(list.Parts.Where(p => p.Tap != null || p.Slide != null)
                    .Select(p => (Part: p, Box: new PhoneRect(p.Box.X + list.View.X, p.Box.Y + list.View.Y - list.Scroll.Offset, p.Box.W, p.Box.H))));
            foreach (var (p, box) in parts)
                if (a.At(box.X + box.W / 2.0, box.Y + box.H / 2.0) == p) yield return ($"{a.Name}.{p.Name}", box);
        }
    }

    static string Clicks(MovieDialog md, RectD b)
    {
        var look = md.LookAt((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
        return $"{look.Spot}\t{(look.Double ? "double" : "-")}\t{(look.Right ? "right" : "-")}";
    }

    void TouchRow(UiController dc, MovieDialog md)
    {
        // the character's half of the phone bag shows nothing itself: the bag's row has its parts
        if (dc is MyInfoController { Native: PhoneWorn }) return;
        if (touchOut == null || (dc.ShownPart ?? md.Host?.Entity as AsDisplayObject) is not { } e) return;
        var b = Shown(e, e.Parent?.ToGlobalMatrix() ?? Mat.Identity);
        var partAt = PartsOf(dc);
        var page = md.PhonePage;
        if (md.IsNative && partAt == null && page == null) Fail($"{dc.GetType().Name}: the census does not know the parts of this window");
        if (b.IsEmpty)
        {
            var d = dc.ShownBounds();
            b = new RectD(d.X, d.Y, d.Width, d.Height);
        }
        var screen = TouchDisplay.Read(GetViewport());
        float mm = screen.PxPerMm;
        var area = screen.Area;
        var xf = md.View.GetGlobalTransformWithCanvas();
        Rect2 Px(RectD r) { var a = xf * new Vector2((float)r.X, (float)r.Y); return new Rect2(a, xf * new Vector2((float)(r.X + r.W), (float)(r.Y + r.H)) - a); }
        RectD Stage(PhoneRect r) { var back = xf.AffineInverse(); var a = back * new Vector2(r.X, r.Y); var z = back * new Vector2(r.Right, r.Bottom); return new RectD(a.X, a.Y, z.X - a.X, z.Y - a.Y); }
        if (page != null) b = Stage(page.Window);
        var w = Px(b);
        string edges = (w.Position.X < area.X - 1 ? "L" : "") + (w.Position.Y < area.Y - 1 ? "T" : "")
            + (w.End.X > area.X + area.W + 1 ? "R" : "") + (w.End.Y > area.Y + area.H + 1 ? "B" : "");
        var targets = new List<(string Path, string Name, RectD B)>();
        if (page != null)
        {
            foreach (var (name, box) in PartsOf(page)) targets.Add((name, name, Stage(box)));
            if (targets.Count == 0) Fail($"{dc.GetType().Name}: the phone's window has nothing to tap");
        }
        else if (partAt != null) Parts(md, e, partAt, b, targets);
        else Targets(md.Player, e, e, b, targets);
        var k = cases[ci];
        if (k.Bare != null && !k.Counts && targets.Count == 0) return;      // a mark, a bar or a notice: nothing to press
        int outside = 0, small = 0;
        float least = float.MaxValue;
        string who = "-", beyond = "-";
        foreach (var (path, _, tb) in targets)
        {
            var r = Px(tb);
            var c = r.GetCenter();
            if (c.X < area.X || c.Y < area.Y || c.X > area.X + area.W || c.Y > area.Y + area.H)
            {
                outside++;
                beyond = (beyond == "-" ? "" : beyond + " ") + $"{path}@{c.X:F0},{c.Y:F0}";
            }
            float size = Mathf.Min(r.Size.X, r.Size.Y) / mm;
            if (size < 7f) small++;
            if (size < least) (least, who) = (size, path);
        }
        if (touchNames != null)
            System.IO.File.AppendAllLines(touchNames, targets.Select(t => $"{dc.Movie}\t{t.Path}\t{(WindowTargets.IsRiskyName(t.Name) ? "risky" : "-")}\t{Clicks(md, t.B)}").Distinct());
        // from where to where the size its movie tells and the frame put in the middle reach, on the screen
        string Side(float x, float w) => Px(new RectD(x, 0, w, 1)) is var p ? $"{F(p.Position.X)}..{F(p.End.X)}" : "-";
        string F(double v, string f = "F0") => v.ToString(f, CultureInfo.InvariantCulture);
        var form = page != null ? "Phone-page" : md.Phone is { Shown: true } i ? i.Form.ToString() + (i.Full ? "-full" : "") : "Pc";
        System.IO.File.AppendAllText(touchOut, string.Join('\t', k.Bare != null ? k.Name : dc.GetType().Name, dc.Movie, form + (k.Bare != null ? "-bare" : ""), F(w.Position.X), F(w.Position.Y), F(w.Size.X), F(w.Size.Y),
            F(w.Size.X / mm, "F1"), F(w.Size.Y / mm, "F1"), edges.Length == 0 ? "in" : edges, F(xf.Scale.X, "F2"), targets.Count, outside,
            targets.Count == 0 ? "-" : F(least, "F1"), who, small, beyond,
            Side(dc.ShownBounds().X, dc.ShownBounds().Width), md.Phone is { Shown: true } fit ? Side(fit.Frame.X, fit.Frame.W) : "-") + "\n");
    }
}
