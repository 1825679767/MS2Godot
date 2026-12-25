using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Draws a phone window in the screen's own pixels. An area is drawn again only when the window marked it. A list is a cut item whose
/// content is moved under the finger, so a swipe draws nothing again: a slot is drawn once, when it first comes near the view.
/// </summary>
public abstract partial class PhoneCanvas : NativeWindowCanvas
{
    /// <summary>What a slot shows: its pictures in the slot's 60 units, and its numbers in pixels.</summary>
    sealed class SlotView
    {
        public DrawLayer Pictures, Texts;
        public PhonePart Part;
        public bool Drawn, Late;
    }

    /// <summary>The parts of an area that move together.</summary>
    sealed class Sheet
    {
        public DrawLayer Root, Parts, Rings, Press;
        public readonly List<SlotView> Slots = new();
        public int Used;
    }

    sealed class AreaView
    {
        public PhoneArea Area;
        public DrawLayer Root, Behind, Picture, Track, Thumb;
        /// <summary>What stands still, and what is cut to the list's view and moves in it.</summary>
        public Sheet Still, Moving;
        public DrawLayer View;
        public bool Shown = true;
    }

    readonly PhoneWindow window;
    readonly PhoneWindowHost host;
    readonly PhoneArt art;
    protected PhoneInk Ink { get; }
    readonly PhoneMetrics m;
    readonly List<AreaView> views = new();
    readonly List<DrawLayer> own = new();
    float oversampling = 1;

    readonly PhonePainter painter;
    readonly StyleBoxFlat chosen, marked, lit, press, sign, dot;
    /// <summary>The same for round parts, made when the first one is drawn.</summary>
    StyleBoxFlat roundChosen, roundMarked, roundLit, roundPress;

    protected PhoneCanvas(string movie, PhoneWindowHost host, UiAssets assets, PhoneArt art, PhoneInk ink, Func<string, Texture2D> image, Action<string> missing)
        : base(movie, host, host.Shown, assets, art.Slots, image, missing)
    {
        (this.host, window, this.art, Ink, m) = (host, host.Shown, art, ink, host.Shown.M);
        painter = new PhonePainter(art, m);
        chosen = PhonePainter.Box(default, m.S(14), m.S(9), PhoneArt.Rgb(0xffd21f));
        marked = PhonePainter.Box(default, m.S(12), m.S(5), Colors.White);
        lit = PhonePainter.Box(new Color(0.49f, 0.88f, 0.29f, 0.12f), m.S(12), m.S(5), PhoneArt.Rgb(0x7be04a));
        press = PhonePainter.Box(new Color(1, 1, 1, 0.22f), m.S(10));
        sign = PhonePainter.Box(new Color(0, 0, 0, 0.73f), m.S(8));
        dot = PhonePainter.Box(PhoneArt.Rgb(0xff3b30), m.S(15), m.S(4), Colors.White);
    }

    /// <summary>What the slot of a part shows; null or an empty look = nothing.</summary>
    protected virtual BagSlotLook LookOf(PhoneArea area, PhonePart part) => null;

    /// <summary>What the owner draws of an area itself, under its parts, each time the area is laid out.</summary>
    protected virtual void DrawPicture(PhoneArea area, DrawLayer layer) { }

    /// <summary>What the owner draws over a slot's pictures, in the slot's 60 units (a cooldown's clock).</summary>
    protected virtual void DrawOver(PhoneArea area, PhonePart part, BagSlotLook look, DrawLayer layer) { }

    // ---- items

    DrawLayer Own(Rid parent, int index)
    {
        var l = new DrawLayer(parent, index);
        own.Add(l);
        return l;
    }

    Sheet NewSheet(DrawLayer root) => new() { Root = root, Parts = Own(root.Id, 0), Rings = Own(root.Id, 100000), Press = Own(root.Id, 100001) };

    /// <summary>What the areas are drawn on. A window that slides over something that stands gives a layer of its own.</summary>
    protected virtual Rid Ground => GetCanvasItem();

    AreaView NewView(PhoneArea a, int index)
    {
        var v = new AreaView { Area = a, Root = Own(Ground, index) };
        v.Behind = Own(v.Root.Id, 0);
        v.Picture = Own(v.Root.Id, 1);
        v.Still = NewSheet(Own(v.Root.Id, 2));
        if (a.List == null) return v;
        v.View = Own(v.Root.Id, 3);
        v.Moving = NewSheet(Own(v.View.Id, 0));
        v.Track = Own(v.Root.Id, 4);
        v.Thumb = Own(v.Track.Id, 0);
        return v;
    }

    protected override void Make()
    {
        var o = GetViewport().GetOversampling();
        oversampling = o > 0 ? o : 1;
        Place();
        foreach (var a in window.Areas) views.Add(NewView(a, views.Count));
        window.ListMoved = Moved;
        window.PressChanged = ShowPress;
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what != NotificationPredelete) return;
        if (window != null && window.ListMoved == Moved) (window.ListMoved, window.PressChanged) = (null, null);
        if (own == null) return;
        foreach (var l in own) l.Free();
        own.Clear();
        painter?.Dispose();
        foreach (var b in new[] { chosen, marked, lit, press, sign, dot, roundChosen, roundMarked, roundLit, roundPress }) b?.Dispose();
    }

    /// <summary>Lays the canvas so that one unit is one pixel of the screen when the window's opening motion is over.</summary>
    void Place()
    {
        var stage = GetParent() is CanvasItem p ? p.GetGlobalTransformWithCanvas() : Transform2D.Identity;
        if (host.Entity is { } at) stage *= new Transform2D(0, new Vector2(-(float)at.x, -(float)at.y));
        Transform = stage.AffineInverse();
        host.Place(stage.Origin.X, stage.Origin.Y, stage.X.X);
    }

    // ---- filling

    protected override void Fill()
    {
        window.Settle();
        foreach (var v in views)
        {
            var a = v.Area;
            if (a.Hidden == v.Shown) { v.Shown = !a.Hidden; RenderingServer.CanvasItemSetVisible(v.Root.Id, v.Shown); }
            if (a.Dirty) DrawArea(v);
            else
            {
                if (a.Reframed) { DrawRings(v.Still, a.Parts); if (v.Moving != null) DrawRings(v.Moving, a.List.Parts); }
                foreach (int slot in a.ChangedSlots) { Redraw(v.Still, slot); if (v.Moving != null) Redraw(v.Moving, slot); }
                if (a.ChangedSlots.Count > 0) DrawNear(v);
            }
            a.Dirty = a.Reframed = false;
            a.ChangedSlots.Clear();
        }
        ahead = true;
        ShowPress();
    }

    static void Redraw(Sheet s, int slot)
    {
        for (int i = 0; i < s.Used; i++) if (s.Slots[i].Part.Slot == slot) s.Slots[i].Drawn = false;
    }

    void DrawArea(AreaView v)
    {
        var a = v.Area;
        v.Behind.Clear();
        if (a.Popup && !a.Behind.Empty) RenderingServer.CanvasItemAddRect(v.Behind.Id, R(a.Behind), new Color(0, 0, 0, 0.6f), false);
        if (a.Popup && !a.Box.Empty)
        {
            RenderingServer.CanvasItemAddRect(v.Behind.Id, R(a.Box), PhoneArt.Rgb(0x262d37), false);
            painter.Look(v.Behind, a.Look, a.Box);
        }
        v.Picture.Clear();
        DrawPicture(a, v.Picture);
        DrawSheet(v.Still, a.Parts);
        if (v.Moving != null)
        {
            var list = a.List;
            // cleared items lose their cut
            v.View.Clear();
            RenderingServer.CanvasItemSetCustomRect(v.View.Id, true, R(list.View).Grow(list.Rim));
            RenderingServer.CanvasItemSetClip(v.View.Id, true);
            DrawSheet(v.Moving, list.Parts);
            v.Track.Clear();
            v.Thumb.Clear();
            var bar = list.Bar;
            if (bar.W > 0 && list.Scroll.Max > 0)
            {
                RenderingServer.CanvasItemAddRect(v.Track.Id, R(bar), new Color(1, 1, 1, 0.13f), false);
                var (_, size) = list.Scroll.Thumb(bar.H, m.S(80));
                painter.Thumb(v.Thumb, new Rect2(bar.X, bar.Y, bar.W, (float)size));
            }
            Moved(a);
        }
        DrawNear(v);
    }

    /// <summary>The list stands where its scroll says, in the same frame as the finger.</summary>
    void Moved(PhoneArea a)
    {
        foreach (var v in views)
        {
            if (v.Area != a || v.Moving == null) continue;
            var list = a.List;
            RenderingServer.CanvasItemSetTransform(v.Moving.Root.Id, new Transform2D(0, new Vector2(list.View.X, list.View.Y - list.Scroll.Offset)));
            if (list.Bar.W > 0 && list.Scroll.Max > 0)
                RenderingServer.CanvasItemSetTransform(v.Thumb.Id, new Transform2D(0, new Vector2(0, (float)list.Scroll.Thumb(list.Bar.H, m.S(80)).At)));
            DrawNear(v);
            return;
        }
    }

    void DrawSheet(Sheet s, List<PhonePart> parts)
    {
        s.Parts.Clear();
        s.Used = 0;
        foreach (var p in parts)
        {
            painter.Look(s.Parts, p.Look, p.Box);
            if (p.Kind != PhoneKind.Slot)
            {
                DrawInside(s.Parts, p, Vector2.Zero);
                if (p.Dot) dot.Draw(s.Parts.Id, new Rect2(p.Box.Right - m.S(42), p.Box.Y + m.S(12), m.S(30), m.S(30)));
                continue;
            }
            if (s.Used == s.Slots.Count)
                s.Slots.Add(new SlotView { Pictures = Own(s.Root.Id, 1 + 2 * s.Used), Texts = Own(s.Root.Id, 2 + 2 * s.Used) });
            var slot = s.Slots[s.Used++];
            (slot.Part, slot.Drawn) = (p, false);
            var at = new Vector2(p.Box.X, p.Box.Y);
            RenderingServer.CanvasItemSetTransform(slot.Pictures.Id, new Transform2D(0, new Vector2(p.Box.W, p.Box.H) / 60, 0, at));
            RenderingServer.CanvasItemSetTransform(slot.Texts.Id, new Transform2D(0, at));
            slot.Pictures.Clear();
            slot.Texts.Clear();
        }
        for (int i = s.Used; i < s.Slots.Count; i++) { s.Slots[i].Pictures.Clear(); s.Slots[i].Texts.Clear(); s.Slots[i].Late = false; }
        DrawRings(s, parts);
    }

    /// <summary>Draws the slots in the view, and a row on either side of it, that have not been drawn.</summary>
    void DrawNear(AreaView v)
    {
        DrawSlots(v.Area, v.Still, int.MinValue, int.MaxValue);
        if (v.Moving == null) return;
        var list = v.Area.List;
        int top = list.Scroll.Offset, row = Math.Max(1, list.Scroll.Row > 0 ? (int)list.Scroll.Row : 0);
        DrawSlots(v.Area, v.Moving, top - row, top + list.View.H + row);
    }

    void DrawSlots(PhoneArea a, Sheet s, int from, int to)
    {
        for (int i = 0; i < s.Used; i++)
        {
            var slot = s.Slots[i];
            if (slot.Drawn || slot.Part.Box.Bottom <= from || slot.Part.Box.Y >= to) continue;
            slot.Drawn = true;
            DrawSlot(a, slot);
        }
    }

    void DrawRings(Sheet s, List<PhonePart> parts)
    {
        s.Rings.Clear();
        foreach (var p in parts)
        {
            if (p.Round) { DrawRound(s, p); continue; }
            if (p.Lit) lit.Draw(s.Rings.Id, R(p.Box).Grow(m.S(3)));
            if (p.Marked) marked.Draw(s.Rings.Id, R(p.Box).Grow(m.S(5)));
            if (p.Chosen) chosen.Draw(s.Rings.Id, R(p.Box).Grow(m.Rim));
        }
    }

    void DrawRound(Sheet s, PhonePart p)
    {
        if (roundLit == null)
        {
            const float Whole = 10000;      // a box draws no larger corner than it has room for: a circle
            roundChosen = PhonePainter.Box(default, Whole, m.S(14), PhoneArt.Rgb(0xffd21f));
            roundMarked = PhonePainter.Box(default, Whole, m.S(5), Colors.White);
            roundLit = PhonePainter.Box(default, Whole, m.S(6), PhoneArt.Rgb(0xffd21f));
            roundPress = PhonePainter.Box(new Color(1, 1, 1, 0.22f), Whole);
            foreach (var b in new[] { roundChosen, roundMarked, roundLit, roundPress }) b.CornerDetail = 20;
        }
        if (p.Chosen) roundChosen.Draw(s.Rings.Id, R(p.Box).Grow(m.Rim));
        else if (p.Lit) roundLit.Draw(s.Rings.Id, R(p.Box));
        else if (p.Marked) roundMarked.Draw(s.Rings.Id, R(p.Box));
    }

    AreaView pressedIn;

    /// <summary>The part under the finger is lighter while it is held.</summary>
    void ShowPress()
    {
        var (area, part) = window.Pressed;
        if (pressedIn != null) { pressedIn.Still.Press.Clear(); pressedIn.Moving?.Press.Clear(); pressedIn = null; }
        if (part == null || part.Off) return;
        foreach (var v in views)
        {
            if (v.Area != area) continue;
            pressedIn = v;
            var on = area.Parts.Contains(part) ? v.Still : v.Moving;
            if (on != null) (part.Round && roundPress != null ? roundPress : press).Draw(on.Press.Id, R(part.Box));
            return;
        }
    }

    // ---- pictures

    static Rect2 R(in PhoneRect r) => PhonePainter.R(r);

    void DrawInside(DrawLayer l, PhonePart p, Vector2 at)
    {
        foreach (var i in p.Icons) DrawIcon(l, i.Name, i.Box, i.Color, at);
        foreach (var t in p.Texts) Ink.Draw(l.Id, t, at, oversampling);
    }

    void DrawIcon(DrawLayer l, string name, in PhoneRect box, uint color, Vector2 at)
    {
        var picture = PhoneArt.Owns(name) ? art.Icon(name, box.W, box.H) : image(name);
        if (picture == null && IsDownload(name)) { if (!lateParts.Contains(name)) lateParts.Add(name); late = true; Wake(); }
        PhonePainter.Icon(l, picture, box, color, at);
    }

    /// <summary>The part of the slot its item's icon takes.</summary>
    const double IconShare = 0.78;

    void DrawSlot(PhoneArea a, SlotView v)
    {
        v.Pictures.Clear();
        v.Texts.Clear();
        v.Late = false;
        var p = v.Part;
        var look = LookOf(a, p);
        if (look == null || look.Empty) { DrawInside(v.Texts, p, new Vector2(-p.Box.X, -p.Box.Y)); return; }     // the mark of what goes here
        foreach (var layer in look.Under) DrawMark(v.Pictures, layer);
        var icon = image(look.Icon);
        if (icon != null)
        {
            // the icon stands on whole pixels in the slot's middle
            double k = p.Box.W / 60.0, s = look.IconSize * IconShare, size = Math.Round(s * k / 2) * 2 + p.Box.W % 2;
            float at = (float)((30 + (look.IconAt + look.IconSize / 2 - 30) * IconShare) - size / k / 2);
            v.Pictures.Pages.Add(icon);
            RenderingServer.CanvasItemAddTextureRect(v.Pictures.Id, new Rect2(at, at, (float)(size / k), (float)(size / k)), icon.GetRid(), false, Colors.White);
        }
        else if (IsDownload(look.Icon)) { v.Late = true; late = true; Wake(); }
        foreach (var layer in look.Over)
            if ((icon != null || !layer.NeedsIcon) && !DrawSign(v, layer)) DrawMark(v.Pictures, layer);
        DrawOver(a, p, look, v.Pictures);
    }

    void DrawMark(DrawLayer l, in BagSlotLayer layer) =>
        DrawPicture(l, pics.Get(layer.Symbol, 0, layer.ScaleX == 1 ? Transform2D.Identity : new Transform2D(new Vector2((float)layer.ScaleX, 0), new Vector2(0, 1), Vector2.Zero)),
            new Vector2((float)layer.X, (float)layer.Y));

    /// <summary>The numbers and signs that would be too small to read at the slot's size are drawn anew.</summary>
    bool DrawSign(SlotView v, in BagSlotLayer layer)
    {
        int w = v.Part.Box.W, size = m.Text(38), line = m.S(9);
        var id = v.Texts.Id;
        switch (layer.Symbol)
        {
            case "export_icon_enchant":
            case "export_icon_unlimited":
                Ink.Draw(id, new PhoneText(layer.Text, size, 0xffe14d, m.S(14), m.S(30), PhoneAlign.Left, line), Vector2.Zero, oversampling);
                return true;
            case "export_slot_itemcount":
                Ink.Draw(id, new PhoneText(layer.Text, size, PhoneKit.White, w - m.S(14), w - m.S(30), PhoneAlign.Right, line), Vector2.Zero, oversampling);
                return true;
            case "export_icon_item_season":
                Ink.Draw(id, new PhoneText(layer.Text, size, PhoneKit.White, m.S(14), w - m.S(30), PhoneAlign.Left, line), Vector2.Zero, oversampling);
                return true;
            case "export_common_icon_lock":
            {
                int box = m.S(56), at = w - m.S(10) - box, h = m.S(40);
                sign.Draw(id, new Rect2(at, m.S(10), box, box));
                double shape = art.Shape("lock");
                int wide = (int)Math.Round(h * (shape > 0 ? shape : 1));
                DrawIcon(v.Texts, "lock", new PhoneRect(at + (box - wide) / 2, m.S(10) + (box - h) / 2, wide, h), PhoneKit.White, Vector2.Zero);
                return true;
            }
            case "export_icon_new":
            {
                int d = m.S(30);
                dot.Draw(id, new Rect2(w - m.S(12) - d, m.S(12), d, d));
                return true;
            }
        }
        return false;
    }

    // ---- the rows of a list that are not in sight yet

    bool ahead;
    const int AheadStep = 4;

    /// <summary>Every slot has its picture, so a swipe only moves what is there.</summary>
    internal bool AllDrawn => !ahead;

    /// <summary>After a change the slots out of sight are drawn a row per frame, so that no swipe has to draw one.</summary>
    void DrawAhead()
    {
        int left = AheadStep;
        foreach (var v in views)
        {
            if (v.Moving == null || v.Area.Hidden) continue;
            var s = v.Moving;
            for (int i = 0; i < s.Used; i++)
            {
                var slot = s.Slots[i];
                if (slot.Drawn) continue;
                if (left-- == 0) return;
                slot.Drawn = true;
                DrawSlot(v.Area, slot);
            }
        }
        ahead = false;
    }

    // ---- the players' own designs that are still on their way

    bool late;      // of a slot, or of a picture on another part (a player's portrait), whose names are these
    readonly List<string> lateParts = new();
    double lateTime;
    const double LateStep = 0.5;

    protected override bool Moves => late || ahead;

    protected override void Move(double delta)
    {
        if (ahead) DrawAhead();
        if (!late || (lateTime += delta) < LateStep) return;
        lateTime = 0;
        bool came = false;
        for (int i = lateParts.Count - 1; i >= 0 && !came; i--) came = image(lateParts[i]) != null;
        late = lateParts.Count > 0;      // one that never comes draws nothing again
        if (came)
        {
            lateParts.Clear();
            late = false;
            foreach (var v in views) window.Mark(v.Area);
            window.Settle();
            return;
        }
        foreach (var v in views)
        {
            Again(v.Area, v.Still);
            if (v.Moving != null) Again(v.Area, v.Moving);
        }
    }

    void Again(PhoneArea a, Sheet s)
    {
        for (int i = 0; i < s.Used; i++) if (s.Slots[i].Late) DrawSlot(a, s.Slots[i]);
    }
}
