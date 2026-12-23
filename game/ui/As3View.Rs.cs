using Godot;
using Ms2.Avm2.Flash;

namespace Ms2Godot.Ui;

/// <summary>
/// The server path of the display list sync: a view whose <see cref="As3View.Rs"/> is on keeps its holders, masks, shapes
/// and bitmaps as rendering server canvas items under one item of its own, not as nodes. Each holder item takes the
/// transform, visibility, colour and z its node took; a timeline or script mask is an item in clip mode that draws its
/// polygons; a shape draws the same commands its node drew (<see cref="ShapeDraw"/>), a bitmap the rectangle its sprite
/// drew. Text and drawn graphics stay nodes: each sits under a proxy node of the view whose canvas item is moved into a slot
/// item at the content's place, so it draws in order between the items, and whose node transform is its holder's chain, so
/// its global transform (text scale, caret, IME) is what it was. Every item is freed when its object leaves or the view goes.
/// </summary>
public partial class As3View
{
    /// <summary>
    /// The movies whose views take the server path: MS2_UI_RS "off" (none), "bag" (the inventory), "all"; unset, the
    /// default below.
    /// </summary>
    static readonly string rsMode = TestHooks.Env(Hook.UI_RS) is { Length: > 0 } m ? m : "all";

    /// <summary>Whether a view of <paramref name="movie"/> draws through the rendering server (<see cref="Rs"/>).</summary>
    internal static bool RsFor(string movie) => rsMode switch
    {
        "all" => true,
        "bag" => movie == "uiinventorydialog",
        _ => false,
    };

    /// <summary>Draw through rendering server items instead of holder nodes (set before the first sync, never changed).</summary>
    internal bool Rs { get; init; }

    /// <summary>The canvas items all server-path views hold now (each holder, mask, content and slot item, and each view's own).</summary>
    public static int RsLive { get; private set; }

    /// <summary>Items a server-path view still held when it was freed, over every view (checks: 0, each view frees its own).</summary>
    public static int RsLeftAtFree { get; private set; }

    /// <summary>
    /// Checks: every item made from now on keeps what was last sent to the server for it (<see cref="RSent"/>), as it does
    /// under MS2_PERF_SYNCCHECK, so a check reads the state the server was given rather than the view's own record.
    /// </summary>
    internal static bool RsRecord;

    /// <summary>
    /// What the view last sent to the server for one item (the server has no getters): kept only under the sync check or
    /// <see cref="RsRecord"/>, where <see cref="RsCheckSent"/> compares it with the entry's state after each check sync.
    /// </summary>
    sealed class RSent
    {
        public Rid Parent;
        public int Index = -1;
        public Transform2D Xf = Transform2D.Identity;
        public bool Visible = true;
        public Color Modulate = Colors.White;
        public int Z;
        public Rid Material;
        public RenderingServer.CanvasItemTextureFilter Filter = RenderingServer.CanvasItemTextureFilter.Default;
        public RenderingServer.CanvasItemTextureRepeat Repeat = RenderingServer.CanvasItemTextureRepeat.Default;
        public Transform2D DrawXf = Transform2D.Identity;   // the transform its drawn content starts at (cleared to identity)
        // the content its draw list was built for and how many times content was drawn into it since it was last cleared
        // (a content change clears it first, so it is 0, or 1 with the entry's content key)
        public object DrawKey;
        public int Draws;
    }

    /// <summary>A canvas item of the server path, with the parent and children the sync last gave it.</summary>
    sealed class RItem
    {
        public Rid Id;
        public RItem Parent;            // the item it is a child of (null: none, or the view's item for the root)
        public List<RItem> Kids;        // the children last given (RsApply), in order
        public int Index = -1;          // its draw index under Parent
        public Entry Entry;             // the entry it belongs to (holder, mask, content or slot)
        public Transform2D Xf = Transform2D.Identity;   // a holder's transform (identity for the others)
        public RSent Sent;              // what was sent for it (checks only)
    }

    RItem rsRoot;
    readonly List<RItem> rsDetached = new();                  // items the sync took out of their parents (RsSweep)
    readonly HashSet<RItem> rsKeep = new();                   // RsApply's wanted items
    readonly List<Entry> rsProxied = new();                   // entries whose content is a node under a proxy
    readonly Stack<List<RItem>> rsLists = new();
    RenderingServer.CanvasItemTextureFilter rsFilter;
    RenderingServer.CanvasItemTextureRepeat rsRepeat;
    bool rsFilterDirty = true;
    int rsOwn;                                                // the items this view holds now
    static readonly HashSet<As3View> rsOwners = new();        // the views holding any (checks: RsOwnedByMovie)

    /// <summary>Per movie of the views holding any server items (checks): the live items, the entries kept and the entries
    /// parked, so a count that grows can be told from a display list that grew.</summary>
    internal static Dictionary<string, (int Items, int Entries, int Parked)> RsOwnedByMovie()
    {
        var d = new Dictionary<string, (int, int, int)>();
        foreach (var v in rsOwners)
        {
            string k = v.Player.Main?.Key ?? "?";
            var (i, n, p) = d.GetValueOrDefault(k);
            d[k] = (i + v.rsOwn, n + v.entries.Count, p + v.parked.Count);
        }
        return d;
    }

    RItem NewItem(Entry e)
    {
        RsLive++;
        if (rsOwn++ == 0) rsOwners.Add(this);
        return new RItem { Id = RenderingServer.CanvasItemCreate(), Entry = e, Sent = SyncCheck || RsRecord ? new RSent() : null };
    }

    void FreeItem(RItem it)
    {
        if (it == null || !it.Id.IsValid) return;
        RenderingServer.FreeRid(it.Id);
        it.Id = default;
        it.Parent = null;
        RsLive--;
        if (--rsOwn == 0) rsOwners.Remove(this);
    }

    // every state the sync sends for an item goes through these, so the checks' record (RSent) is what the server was given
    static void SendParent(RItem n, Rid parent)
    {
        RenderingServer.CanvasItemSetParent(n.Id, parent);
        if (n.Sent is { } s) s.Parent = parent;
    }

    static void SendIndex(RItem n, int index)
    {
        RenderingServer.CanvasItemSetDrawIndex(n.Id, index);
        if (n.Sent is { } s) s.Index = index;
    }

    static void SendXf(RItem n, Transform2D xf)
    {
        RenderingServer.CanvasItemSetTransform(n.Id, xf);
        if (n.Sent is { } s) s.Xf = xf;
    }

    static void SendVisible(RItem n, bool visible)
    {
        RenderingServer.CanvasItemSetVisible(n.Id, visible);
        if (n.Sent is { } s) s.Visible = visible;
    }

    static void SendModulate(RItem n, Color modulate)
    {
        RenderingServer.CanvasItemSetModulate(n.Id, modulate);
        if (n.Sent is { } s) s.Modulate = modulate;
    }

    static void SendZ(RItem n, int z)
    {
        RenderingServer.CanvasItemSetZIndex(n.Id, z);
        RenderingServer.CanvasItemSetZAsRelativeToParent(n.Id, z == 0);
        if (n.Sent is { } s) s.Z = z;
    }

    static void SendMaterial(RItem n, Material m)
    {
        var rid = m?.GetRid() ?? default;
        RenderingServer.CanvasItemSetMaterial(n.Id, rid);
        if (n.Sent is { } s) s.Material = rid;
    }

    static void SendFilter(RItem n, RenderingServer.CanvasItemTextureFilter filter, RenderingServer.CanvasItemTextureRepeat repeat)
    {
        RenderingServer.CanvasItemSetDefaultTextureFilter(n.Id, filter);
        RenderingServer.CanvasItemSetDefaultTextureRepeat(n.Id, repeat);
        if (n.Sent is { } s) { s.Filter = filter; s.Repeat = repeat; }
    }

    static void SendClear(RItem n)
    {
        RenderingServer.CanvasItemClear(n.Id);
        if (n.Sent is { } s) { s.DrawXf = Transform2D.Identity; s.DrawKey = null; s.Draws = 0; }
    }

    static void SendDrawXf(RItem n, Transform2D xf)
    {
        RenderingServer.CanvasItemAddSetTransform(n.Id, xf);
        if (n.Sent is { } s) s.DrawXf = xf;
    }

    /// <summary>A symbol shape's commands into an item, for the content <paramref name="key"/>: <see cref="ShapeDraw.Emit"/>'s
    /// result.</summary>
    static int SendShape(RItem n, ShapeDraw shape, bool clear, object key)
    {
        int r = shape.Emit(n.Id, clear);
        shape.EmitFills(n.Id);
        SendDrawn(n, key);
        return r;
    }

    /// <summary>A texture region drawn into an item at <paramref name="size"/>, for the content <paramref name="key"/>.</summary>
    static void SendTexture(RItem n, Texture2D tex, Vector2 size, Rect2 region, object key)
    {
        tex.DrawRectRegion(n.Id, new Rect2(Vector2.Zero, size), region, null, false, false);
        SendDrawn(n, key);
    }

    static void SendDrawn(RItem n, object key)
    {
        if (n.Sent is { } s) { s.Draws++; s.DrawKey = key; }
    }

    List<RItem> RentR() => rsLists.Count > 0 ? rsLists.Pop() : new();
    readonly Stack<List<(RItem Mask, List<RItem> Kids)>> rsClipLists = new();
    List<(RItem Mask, List<RItem> Kids)> RentRClips() => rsClipLists.Count > 0 ? rsClipLists.Pop() : new();
    void ReturnR(List<RItem> l) { l.Clear(); rsLists.Push(l); }

    /// <summary>The view's own item, the parent of the stage's items (made at the first sync).</summary>
    RItem RsRoot()
    {
        if (rsRoot != null) return rsRoot;
        rsRoot = NewItem(null);
        SendParent(rsRoot, GetCanvasItem());
        return rsRoot;
    }

    /// <summary>
    /// The texture filter and repeat the view's nodes resolve to (a node's "parent node" setting walks up to the first canvas
    /// item that sets one, or the viewport default): an item made without a node takes the viewport default otherwise.
    /// </summary>
    void RsResolveFilter()
    {
        if (!rsFilterDirty) return;
        rsFilterDirty = false;
        var f = RenderingServer.CanvasItemTextureFilter.Default;
        var r = RenderingServer.CanvasItemTextureRepeat.Default;
        bool fs = false, rs = false;
        for (Node n = this; n is CanvasItem ci && !(fs && rs); n = n.GetParent())
        {
            if (!fs && ci.TextureFilter != TextureFilterEnum.ParentNode) { f = (RenderingServer.CanvasItemTextureFilter)(int)ci.TextureFilter; fs = true; }
            if (!rs && ci.TextureRepeat != TextureRepeatEnum.ParentNode) { r = (RenderingServer.CanvasItemTextureRepeat)(int)ci.TextureRepeat; rs = true; }
        }
        if (f == rsFilter && r == rsRepeat) return;
        rsFilter = f; rsRepeat = r;
        foreach (var e in entries)
            if (e.RContent != null && e.Content == null) RsFilterOf(e);
    }

    void RsFilterOf(Entry e) => SendFilter(e.RContent, RsFilterFor(e), rsRepeat);

    // every DefineShape bitmap fill is Render::Sample_Linear (ShapeNode's sprites); a shape with fills has no grid pieces
    RenderingServer.CanvasItemTextureFilter RsFilterFor(Entry e) =>
        e.RShape is { Fills.Count: > 0 } ? RenderingServer.CanvasItemTextureFilter.Linear : rsFilter;

    // ---- sync ----------------------------------------------------------------------------------------------------

    /// <summary>The server path's pass of <see cref="Sync"/> over the stage.</summary>
    void RsSyncStage(AsContainer stage, bool kidsDeep)
    {
        RsResolveFilter();
        RsSyncChildren(stage, RsRoot(), null, null, null, null, kidsDeep);
        RsPlaceProxies();
    }


    bool RsSyncChildren(AsContainer c, RItem into, RItem content, NineCtx nine, Material blend, ColorMapState map, bool deep)
    {
        var wanted = RentR();
        bool draws = content != null;
        if (content != null && content != into) wanted.Add(content);
        RItem clip = null; List<RItem> clipped = null; int clipEnd = 0;
        List<(RItem Mask, List<RItem> Kids)> clips = null;
        Mat? toC = null;
        foreach (var k in c.Children)
        {
            if (clip != null && k.Depth > clipEnd) clip = null;
            bool clipMask = IsClipMask(k);
            bool visit = deep || k.ChangedBelow || k.Tag is not Entry;
            var e = visit ? RsSyncObject(k, nine, blend, map, clipMask, deep) : (Entry)k.Tag;
            if (clipMask)
            {
                // a timeline mask: following depths up to its clip depth draw only inside it; the mask itself is not drawn
                RsMaskOf(e);
                if (visit) Checked(e.Mask.Refresh(k, Mat.Identity), "clip mask polygons", e);
                wanted.Add(e.R);
                wanted.Add(e.RMask);
                clip = e.RMask; clipEnd = (int)k.ClipDepth;
                (clips ??= RentRClips()).Add((clip, clipped = RentR()));
                draws = true;   // the mask item holds the depths it clips
                continue;
            }
            var top = e.R;
            if (k.MaskObject != null)
            {
                RsMaskOf(e);
                var mo = k.MaskObject;
                if (k.IsVisible)
                {
                    toC ??= c.ToGlobalMatrix().Inverse();
                    Checked(e.Mask.Refresh(mo, (mo.Parent?.ToGlobalMatrix() ?? Mat.Identity).Then(toC.Value)), "script mask polygons", e);
                }
                if (e.R.Parent != e.RMask)
                {
                    Checked(true, "masked holder parent", e);
                    (e.RMask.Kids ??= new()).Clear();
                    e.RMask.Kids.Add(e.R);
                    SetParent(e.R, e.RMask, 0);
                }
                top = e.RMask;
            }
            if (clip != null) clipped.Add(top);
            else wanted.Add(top);
            draws |= e.Show.Draws;
        }
        if (clips != null)
        {
            foreach (var (mask, kids) in clips) { RsApply(mask, kids); ReturnR(kids); }
            clips.Clear();
            rsClipLists.Push(clips);
        }
        RsApply(into, wanted);
        ReturnR(wanted);
        return draws;
    }

    void RsMaskOf(Entry e)
    {
        if (e.RMask != null) return;
        e.RMask = NewItem(e);
        e.Mask = new MaskShape(e.RMask.Id);
    }

    static void SetParent(RItem n, RItem into, int index)
    {
        if (n.Parent != into)
        {
            SendParent(n, into.Id);
            n.Parent = into;
            n.Index = -1;
        }
        if (n.Index != index) { SendIndex(n, index); n.Index = index; }
    }

    /// <summary>
    /// Makes <paramref name="want"/> the children of <paramref name="into"/>, in that order, each with its own draw index
    /// (the server sorts children by index alone, and a child set to a new parent goes last): items from elsewhere are moved
    /// in, others are taken out (their entries are freed after the pass if no other parent took them, <see cref="RsSweep"/>).
    /// Skipped when the parent was given the same list last time and every item in it is still its child.
    /// </summary>
    void RsApply(RItem into, List<RItem> want)
    {
        var kids = into.Kids;
        if (kids != null && kids.Count == want.Count)
        {
            bool same = true;
            for (int i = 0; i < want.Count && same; i++) same = kids[i] == want[i] && want[i].Parent == into;
            if (same) return;
        }
        Checked(true, "children", into.Entry);
        if (kids != null && kids.Count > 0)
        {
            rsKeep.Clear();
            foreach (var n in want) rsKeep.Add(n);
            foreach (var k in kids)
                if (k.Parent == into && !rsKeep.Contains(k))
                {
                    SendParent(k, default);
                    k.Parent = null; k.Index = -1;
                    rsDetached.Add(k);
                }
            rsKeep.Clear();
        }
        for (int i = 0; i < want.Count; i++) SetParent(want[i], into, i);
        kids ??= into.Kids = new(want.Count);
        kids.Clear();
        kids.AddRange(want);
    }

    /// <summary><see cref="SyncObject"/> on the server path: the same cases, with items for the holder and the content.</summary>
    Entry RsSyncObject(AsDisplayObject o, NineCtx nine, Material blend, ColorMapState map, bool clipMask, bool deep)
    {
        bool fresh = o.Tag is not Entry e;
        if (Defers(o, clipMask))
        {
            o.ClearMarks();
            if (fresh)
            {
                Checked(true, "unsynced object", o);
                e = new Entry { Obj = o, Show = Ms2.Ui.HolderShow.New(false) };
                e.R = NewItem(e);
                SendVisible(e.R, false);
                o.Tag = e; entries.Add(e);
            }
            else e = (Entry)o.Tag;
            e.Deferred = true;
            e.Seen = gen;
            e.ClipMask = false;
            e.Show.Visible = false;
            if (e.Show.Update()) { Checked(true, "visible", e); SendVisible(e.R, false); }
            if (o.MaskObject != null) scriptMasked.Add(e);
            else scriptMasked.Remove(e);
            if (checking) RsSeenBelow(e);
            return e;
        }
        bool shown = !fresh && ((Entry)o.Tag).Deferred;
        bool self = deep || fresh || shown || o.ChangedSelf;
        bool kidsDeep = deep || fresh || shown || o.ChangedDeep;
        if (kidsDeep && !deep && !fresh && !shown && scaleHeld.Count > 0 && scaleHeld.Contains(o))
        {
            kidsDeep = false;
            if (!scaleDeferred.Contains(o)) scaleDeferred.Add(o);
        }
        o.ClearMarks();
        blend = BlendFor(o.Blend) ?? blend;
        if (fresh)
        {
            Checked(true, "unsynced object", o);
            e = new Entry { Obj = o };
            e.R = NewItem(e);
            o.Tag = e; entries.Add(e);
        }
        else e = (Entry)o.Tag;
        e.Deferred = false;
        e.Seen = gen;
        var m = o.Matrix;
        NineCtx childNine = null;
        if (o is AsContainer or AsSimpleButton)
        {
            if (o.Symbol?["scale9"] is System.Text.Json.Nodes.JsonObject g9 && o is AsContainer)
            {
                double sx = Math.Sqrt(m.A * m.A + m.B * m.B), sy = Math.Sqrt(m.C * m.C + m.D * m.D);
                if (Math.Abs(sx - 1) > 1e-3 || Math.Abs(sy - 1) > 1e-3)
                {
                    Rect2 grid = UiBuilder.Rc(g9), bounds = UiBuilder.Rc(o.Symbol["bounds"]);
                    childNine = e.ChildNine is { } k && k.Is(grid, bounds, (float)sx, (float)sy, Transform2D.Identity) ? k
                        : new NineCtx { Grid = grid, Bounds = bounds, Sx = (float)sx, Sy = (float)sy, Chain = Transform2D.Identity };
                }
            }
            else childNine = nine?.With(Xf(m.Then(FromXf(nine.Chain.Value))), e.ChildNine);
            e.ChildNine = childNine;
        }
        if (self)
        {
            var xf = Xf(m);
            if (xf != e.Xf) { Checked(true, "transform", e); e.R.Xf = e.Xf = xf; SendXf(e.R, xf); }
            e.ClipMask = clipMask;
            e.Show.Visible = Drawn(o) && !masks.Contains(o) && !clipMask;
            int z = o == Player.DrawnOnTop ? (int)RenderingServer.CanvasItemZMax - 1 : 0;
            if (z != e.Z)
            {
                Checked(true, "z", e);
                e.Z = z;
                SendZ(e.R, z);
            }
            bool mapped = ColorMap.For(map, o, out var cmap, out var modulate);
            if (mapped ? (e.Map ??= new ColorMapState()).Set(cmap) : e.Map is { On: true })
            {
                Checked(true, "colour map", e);
                if (!mapped) e.Map.On = false;
                kidsDeep = true;
            }
            if (mapped) modulate = Colors.White;
            if (modulate != e.Modulate) { Checked(true, "modulate", e); e.Modulate = modulate; SendModulate(e.R, modulate); }
            RsSyncContent(e, nine);
            var material = mapped && e.RContent != null ? e.Map.Material(BlendIndex(blend)) : blend;
            if (e.RContent != null && e.ContentMaterial != material)
            {
                Checked(true, "material", e);
                e.ContentMaterial = material;
                if (e.Content != null)
                {
                    e.Content.Material = material;
                    foreach (var ch in e.Content.Kids()) if (ch is CanvasItem ci) ci.UseParentMaterial = true;
                }
                else SendMaterial(e.RContent, material);
            }
            RsDrawShape(e);
            if (o.MaskObject != null) scriptMasked.Add(e);
            else scriptMasked.Remove(e);
        }
        switch (o)
        {
            case AsContainer c: e.Show.Draws = RsSyncChildren(c, e.R, e.RContent, childNine, blend, e.Map, kidsDeep); break;
            case AsSimpleButton b:
            {
                var wanted = RentR();
                bool draws = e.RContent != null;
                if (draws && e.RContent != e.R) wanted.Add(e.RContent);
                foreach (var s in b.Drawn)
                {
                    var se = kidsDeep || s.ChangedBelow || s.Tag is not Entry ? RsSyncObject(s, childNine, blend, e.Map, false, kidsDeep) : (Entry)s.Tag;
                    wanted.Add(se.R);
                    draws |= se.Show.Draws;
                }
                e.Show.Draws = draws;
                RsApply(e.R, wanted);
                ReturnR(wanted);
                break;
            }
            default:
            {
                // a leaf's only child is its content's slot (none: no children, its content drawn in its holder item)
                var wanted = RentR();
                if (e.RContent != null && e.RContent != e.R) wanted.Add(e.RContent);
                e.Show.Draws = e.RContent != null;
                RsApply(e.R, wanted);
                ReturnR(wanted);
                break;
            }
        }
        if (e.Show.Update()) { Checked(true, "visible", e); SendVisible(e.R, e.Show.Shown); }
        return e;
    }

    /// <summary>A shape item's commands, issued when made and again when its material shows or hides its fills of alpha 0.</summary>
    void RsDrawShape(Entry e)
    {
        if (e.RShape == null) return;
        bool clear = ShapeDraw.ClearShows(e.ContentMaterial);
        if (e.RClear == -2 || e.RClear >= 0 && e.RClear != (clear ? 1 : 0))
        {
            if (e.RClear != -2) SendClear(e.RContent);
            e.RClear = SendShape(e.RContent, e.RShape, clear, e.ContentKey);
        }
    }

    void RsSyncContent(Entry e, NineCtx nine)
    {
        var o = e.Obj;
        if (nativeParts != null && RsSyncNativePart(e)) return;
        object key = ContentKey(o, nine, e, out var sn);
        if (fontChangedPass && o is AsStaticText && e.Content is TextNode) e.ContentKey = null;
        if (!Equals(key, e.ContentKey))
        {
            Checked(true, "content", e);
            RsDropContent(e);
            e.ContentKey = key;
            RsMakeContent(e, o, sn);
            e.ContentMaterial = e.Content?.Material;
        }
        if (e.Content is GraphicsNode gn) gn.RedrawIfChanged();
        else if (e.Content is FieldNode) e.Content.QueueRedraw();
        if (e.Content is FieldText ft)
        {
            // the holder chain above is set already in this pass: a placed proxy takes it first, so the field lays out at
            // its new scale once (RsPlaceProxies syncs it again only when its chain changed after this)
            if (e.Proxy.GetParent() != null && Chain(e.R, out var t)) e.Proxy.Place(t);
            bool pending = !ft.Built;
            e.RTextPass = gen;
            Checked(ft.Sync() && !pending, "text", e);
        }
    }

    /// <summary>
    /// The content by the cases of <see cref="MakeContent"/>: a symbol shape and a bitmap are drawn into the holder's own
    /// item; anything else (graphics, text) is its node under a proxy, whose item is the holder's item for a leaf and a slot
    /// item of its own, at the bottom of the children, for a container or a button.
    /// </summary>
    void RsMakeContent(Entry e, AsDisplayObject o, NineCtx sn)
    {
        switch (o)
        {
            case AsShape sh when sh.GraphicsOrNull is { HasDrawing: true }: break;
            case AsShape or AsMorphShape when o.Symbol != null && o.Scope != null:
                e.RShape = new ShapeDraw(o.Symbol, sn, Scope(o.Scope), null);
                e.RClear = -2;
                e.RContent = e.R;
                RsFilterOf(e);
                return;
            case AsBitmap bm when bm.bitmapData?.Source is string url:
            {
                if (ResolveImage(url) is not { } t) return;
                var s = t.GetSize();
                e.RContent = e.R;
                e.RTex = t;
                RsFilterOf(e);
                SendDrawXf(e.R, FitXf(Fit(t, bm.bitmapData)));
                SendTexture(e.R, t, s, new Rect2(Vector2.Zero, s), e.ContentKey);
                return;
            }
            case AsBitmap ib when ib.bitmapData?.ImageScope is { } isc:
            {
                if (Scope(isc).Bitmap(ib.bitmapData.ImageId) is not { } r) return;
                e.RContent = e.R;
                e.RTex = r.Tex;
                RsFilterOf(e);
                SendTexture(e.R, r.Tex, r.Region.Size, r.Region, e.ContentKey);
                return;
            }
        }
        if (MakeContent(o, sn) is { } node) RsPutContent(e, o, node);
    }

    void RsPutContent(Entry e, AsDisplayObject o, Node2D node)
    {
        e.Content = node;
        // a leaf has no other children, so its proxy goes straight under its holder item; a container's content goes in a
        // slot item of its own, at the bottom of its children
        e.RContent = o is AsContainer or AsSimpleButton ? NewItem(e) : e.R;
        e.Proxy = new ContentProxy(e.RContent.Id);
        e.Proxy.AddChild(node);
        rsProxied.Add(e);
    }

    static Transform2D FitXf(Vector2 f) => new(new Vector2(f.X, 0), new Vector2(0, f.Y), Vector2.Zero);

    void RsDropContent(Entry e)
    {
        if (e.Content != null)
        {
            (e.Content as FieldText)?.Release();
            e.Content = null;
        }
        if (e.Proxy != null)
        {
            rsProxied.Remove(e);
            if (IsInstanceValid(e.Proxy)) { e.Proxy.GetParent()?.RemoveChild(e.Proxy); e.Proxy.QueueFree(); }
            e.Proxy = null;
        }
        e.RShape = null;
        e.RTex = null;
        e.RClear = -1;
        if (e.RContent != null && e.RContent == e.R)
        {
            // content drawn in its holder item: the item keeps its children's state, its own drawing goes
            SendClear(e.R);
            SendMaterial(e.R, null);
            SendFilter(e.R, RenderingServer.CanvasItemTextureFilter.Default, RenderingServer.CanvasItemTextureRepeat.Default);
            e.RContent = null;
        }
        if (e.RContent != null)
        {
            // the holder's list still names the old item: given a list without it, RsApply would take it out again
            if (e.RContent.Parent?.Kids is { } k) k.Remove(e.RContent);
            FreeItem(e.RContent);
            e.RContent = null;
        }
    }

    /// <summary>
    /// The proxies take their holder's chain from the view as their node transform (their own item draws at identity in
    /// its slot); a new proxy enters the view only now, with its chain set, as a field node built when it enters reads it.
    /// </summary>
    void RsPlaceProxies()
    {
        foreach (var e in rsProxied)
        {
            if (!Chain(e.R, out var t, out bool shown)) continue;
            var p = e.Proxy;
            // under a hidden holder item the content node is hidden too: Godot skips a hidden node's draw and draws it
            // again when it is shown, as under a hidden holder node
            p.Show(shown);
            bool scaled = p.Place(t);
            if (p.GetParent() == null) AddChild(p);
            // a field lays out at its global scale: RsSyncContent places its proxy before it syncs, but a holder moved to
            // another parent in this pass gets its chain only now; one synced in this pass whose scale changed syncs again
            // (a field not synced in this pass waits for its next change on both paths)
            else if (scaled && e.RTextPass == gen && e.Content is FieldText { Built: true } ft) ft.Sync();
        }
    }

    bool Chain(RItem it, out Transform2D t) => Chain(it, out t, out _);

    /// <summary>The transform from the view's item down to <paramref name="it"/>, and whether every holder item on the way
    /// is shown; false when it is not under the view's item.</summary>
    bool Chain(RItem it, out Transform2D t, out bool shown)
    {
        t = Transform2D.Identity;
        shown = true;
        for (var p = it; p != null; p = p.Parent)
        {
            if (p == rsRoot) return true;
            if (p.Entry is { } pe && p == pe.R && !pe.Show.Shown) shown = false;
            t = p.Xf * t;
        }
        return false;
    }

    bool RsAttached(RItem it)
    {
        for (var p = it?.Parent; p != null; p = p.Parent) if (p == rsRoot) return true;
        return false;
    }

    // ---- lifetime ------------------------------------------------------------------------------------------------

    /// <summary><see cref="Sweep"/> on the server path.</summary>
    void RsSweep()
    {
        if (rsDetached.Count == 0 && parked.Count == 0) return;
        foreach (var n in rsDetached)
            if (n.Entry is { } e && (n == e.R || n == e.RMask) && entries.Contains(e) && !RsAttached(e.R))
            {
                if (Waiting(e.Obj) || KeptSpare(e.Obj)) { parked.Add(e); RsParkProxies(e); }
                else RsFree(e);
            }
        rsDetached.Clear();
        if (parked.Count == 0) return;
        parkedScan.AddRange(parked);
        foreach (var e in parkedScan)
        {
            if (!parked.Contains(e)) continue;
            if (RsAttached(e.R)) parked.Remove(e);
            else if (!Waiting(e.Obj) && !KeptSpare(e.Obj)) RsFree(e);
        }
        parkedScan.Clear();
    }

    readonly Stack<RItem> rsStack = new();
    readonly List<Entry> rsDrop = new();

    /// <summary>
    /// A parked entry's proxies leave the view with it, as a parked holder node takes its content out of the tree: they
    /// enter again once their chain is back under the view's item (<see cref="RsPlaceProxies"/>), or go with the entry.
    /// </summary>
    void RsParkProxies(Entry root)
    {
        rsStack.Push(root.R);
        if (root.RMask != null) rsStack.Push(root.RMask);
        while (rsStack.Count > 0)
        {
            var it = rsStack.Pop();
            if (it.Entry is { Proxy: { } p } pe && it == pe.RContent && p.GetParent() == this) RemoveChild(p);
            if (it.Kids != null) foreach (var k in it.Kids) if (k.Parent == it) rsStack.Push(k);
        }
    }

    /// <summary>Frees an entry's items and those of every entry under them (<see cref="Free"/>).</summary>
    void RsFree(Entry root)
    {
        rsStack.Push(root.R);
        if (root.RMask != null) rsStack.Push(root.RMask);
        while (rsStack.Count > 0)
        {
            var it = rsStack.Pop();
            if (it.Entry is { } e && it == e.R) rsDrop.Add(e);
            if (it.Kids != null) foreach (var k in it.Kids) if (k.Parent == it) rsStack.Push(k);
        }
        foreach (var e in rsDrop) RsDropEntry(e);
        rsDrop.Clear();
    }

    void RsDropEntry(Entry e)
    {
        if (e.RContent == e.R) e.RContent = null;   // drawn in the holder item, freed below
        RsDropContent(e);
        entries.Remove(e);
        parked.Remove(e);
        scriptMasked.Remove(e);
        FreeItem(e.R);
        FreeItem(e.RMask);
        if (e.Mask != null && IsInstanceValid(e.Mask)) e.Mask.Free();
        e.Mask = null;
        if (ReferenceEquals(e.Obj.Tag, e)) e.Obj.Tag = null;
    }

    /// <summary>The view goes: every item it made is freed (its proxies go with it as its children).</summary>
    void RsPredelete()
    {
        foreach (var e in entries)
        {
            if (e.Content is FieldText ft && IsInstanceValid(ft)) ft.Release();
            FreeItem(e.RContent);
            FreeItem(e.R);
            FreeItem(e.RMask);
            if (e.Mask != null && IsInstanceValid(e.Mask)) e.Mask.Free();
            e.Mask = null;
            // a proxy out of the view (its content was made this frame) does not go with it
            if (e.Proxy != null && IsInstanceValid(e.Proxy) && e.Proxy.GetParent() == null) e.Proxy.Free();
            e.Proxy = null;
        }
        FreeItem(rsRoot);
        rsRoot = null;
        rsProxied.Clear();
        rsDetached.Clear();
        RsLeftAtFree += rsOwn;    // an item no entry held any more would stay on the server
        rsOwn = 0;
        rsOwners.Remove(this);
    }

    /// <summary>The nodes a server-path view has in the tree: itself, its proxies and their content nodes (its mask nodes are out of it).</summary>
    int RsNodeCount()
    {
        int n = 1;
        foreach (var e in entries)
        {
            if (e.Proxy == null || !IsInstanceValid(e.Content)) continue;
            n += 1 + e.Content switch
            {
                FieldText ft => ft.NodeCount(),
                FieldNode fn => fn.NodeCount(),
                TextNode tn => tn.NodeCount(),
                var c => 1 + c.GetChildCount(),
            };
        }
        return n;
    }

    /// <summary>
    /// The check sync, last: what was sent to the server for each holder (<see cref="RSent"/>) is the entry's transform,
    /// visibility, colour and z, its draw list holds only the drawing of its current content (or none), a content item's material, transform and texture filter are the entry's, a proxied content
    /// node's visibility and transform are its holder chain's, and every child under the view's item has the
    /// parent and draw index the sync recorded, the indices rising in its parent's list.
    /// </summary>
    void RsCheckSent()
    {
        if (rsRoot?.Sent == null) return;
        foreach (var e in entries)
        {
            if (e.R.Sent is not { } s) continue;
            Checked(s.Xf != e.Xf, "sent transform", e);
            Checked(s.Visible != e.Show.Shown, "sent visibility", e);
            Checked(s.Modulate != e.Modulate, "sent modulate", e);
            Checked(s.Z != e.Z, "sent z", e);
            // the holder's draw list holds its own content's drawing once (a shape not issued yet: nothing), else nothing
            object drawn = e.RContent == e.R && e.Content == null && !(e.RShape != null && e.RClear == -2) ? e.ContentKey : null;
            Checked(drawn == null ? s.Draws != 0 : s.Draws != 1 || !Equals(s.DrawKey, drawn), "sent content drawing", e);
            if (e.RContent?.Sent is { } cs && e.Content == null)
            {
                Checked(cs.Material != (e.ContentMaterial?.GetRid() ?? default), "sent material", e);
                // a URL bitmap draws at the fit of its texture to the bitmap data's size, every other content at identity
                var fit = e.Obj is AsBitmap { bitmapData: { Source: string } bd } && e.RTex != null ? FitXf(Fit(e.RTex, bd)) : Transform2D.Identity;
                Checked(cs.DrawXf != fit, "sent content transform", e);
                Checked(cs.Filter != RsFilterFor(e) || cs.Repeat != rsRepeat, "sent texture filter", e);
            }
        }
        // a proxied content node is shown with the holder items above its slot and placed at their chain: the node's own
        // Visible and Transform are what Godot was given for it
        foreach (var e in rsProxied)
        {
            if (e.Proxy.GetParent() == null || !Chain(e.R, out var t, out bool shown)) continue;
            Checked(e.Proxy.Visible != shown || e.Proxy.Shown != shown, "sent proxy visibility", e);
            Checked(e.Proxy.Transform != t, "sent proxy transform", e);
        }
        rsStack.Push(rsRoot);
        while (rsStack.Count > 0)
        {
            var it = rsStack.Pop();
            if (it.Kids == null) continue;
            int last = -1;
            foreach (var k in it.Kids)
            {
                if (k.Parent != it) continue;   // moved to another parent since this list was given
                Checked(k.Sent is { } ks && (ks.Parent != it.Id || ks.Index != k.Index || k.Index <= last), "sent parent or draw index", k.Entry);
                last = k.Index;
                rsStack.Push(k);
            }
        }
    }

    // ---- checks' accessors (both paths) --------------------------------------------------------------------------

    Entry EntryOf(AsDisplayObject o) => o?.Tag is Entry e && entries.Contains(e) ? e : null;

    /// <summary>What draws an object's own content (checks): its content item on the server path, its content node on
    /// the node path; null when it has none. Compare with <see cref="HandleLive"/>.</summary>
    internal object ContentHandleOf(AsDisplayObject o) => EntryOf(o) is { } e ? (Rs ? e.RContent : e.Content) : null;

    /// <summary>Whether a <see cref="ContentHandleOf"/> handle still exists (an item not freed, a node not freed).</summary>
    internal static bool HandleLive(object h) => h is RItem it ? it.Id.IsValid : h is GodotObject g && IsInstanceValid(g);

    /// <summary>What the server path last drew into an object's holder item (checks, recorded only: <see cref="RsRecord"/> or
    /// the sync check): the content key it was drawn for, the draws since the item was last cleared and the transform the
    /// drawing starts at. Null on the node path, when nothing is recorded or when the view keeps no entry.</summary>
    internal (object Key, int Draws, Transform2D Xf)? HolderDrawnOf(AsDisplayObject o) =>
        Rs && EntryOf(o)?.R.Sent is { } s ? (s.DrawKey, s.Draws, s.DrawXf) : null;

    /// <summary>Whether a timeline or script mask clips an object, its own or one above it (checks), both paths.</summary>
    internal bool MaskedOf(AsDisplayObject o)
    {
        if (EntryOf(o) is not { } e) return false;
        if (Rs)
        {
            for (var it = e.R; it != null; it = it.Parent) if (it.Entry is { } ie && it == ie.RMask) return true;
            return false;
        }
        for (Node n = e.Holder; n != null && n != this; n = n.GetParent()) if (n is MaskShape) return true;
        return false;
    }

    /// <summary>The content key an object's content was made for (checks), both paths; null when the view keeps no entry.</summary>
    internal object ContentKeyOf(AsDisplayObject o) => EntryOf(o)?.ContentKey;

    /// <summary>Whether an object's content draws as a symbol shape (checks).</summary>
    internal bool ContentIsShape(AsDisplayObject o) => EntryOf(o) is { } e && (Rs ? e.RShape != null && e.RContent != null : e.Content is ShapeNode);

    /// <summary>The material an object's own content draws with (checks), both paths: a content node's material, else on
    /// the server path the one sent for its content item (the sync check compares the sent one). False when nothing draws
    /// the object's content, so a check never reads "no material" off a missing node.</summary>
    internal bool ContentMaterialOf(AsDisplayObject o, out Material m)
    {
        m = null;
        if (EntryOf(o) is not { } e) return false;
        if (e.Content != null) { m = e.Content.Material; return true; }
        if (!Rs || e.RContent == null) return false;
        m = e.ContentMaterial;
        return true;
    }

    /// <summary>The colour an object's holder is modulated by (checks): on the server path the one last sent for its item
    /// when recorded (<see cref="RsRecord"/>, the sync check), else the entry's; null when the view keeps no entry.</summary>
    internal Color? HolderModulateOf(AsDisplayObject o) => EntryOf(o) is not { } e ? null : Rs ? e.R.Sent?.Modulate ?? e.Modulate : e.Holder?.Modulate;

    /// <summary>
    /// What draws under an object's holder (checks), both paths: each content node, content item or proxied content node
    /// shown all the way up to the holder (the holder's own visibility is not counted). On the server path an item's
    /// visibility is the one last sent when recorded (<see cref="RsRecord"/>), else the entry's. Null when the view keeps
    /// no entry for the object.
    /// </summary>
    internal List<string> DrawnUnder(AsDisplayObject o)
    {
        if (EntryOf(o) is not { } root) return null;
        var r = new List<string>();
        if (!Rs)
        {
            if (root.Holder == null) return r;
            var nodes = new Stack<Node>();
            foreach (var ch in root.Holder.Kids()) nodes.Push(ch);
            while (nodes.Count > 0)
            {
                var n = nodes.Pop();
                if (n is CanvasItem { Visible: false }) continue;
                if (n.GetChildCount() == 0) { if (n is CanvasItem) r.Add($"{n.Name} ({n.GetType().Name})"); }
                else foreach (var ch in n.Kids()) nodes.Push(ch);
            }
            return r;
        }
        var items = new Stack<RItem>();
        if (root.RContent == root.R) RsDrawnAdd(root, r);   // its content drawn in its own item
        if (root.R.Kids != null) foreach (var k in root.R.Kids) if (k.Parent == root.R) items.Push(k);
        while (items.Count > 0)
        {
            var it = items.Pop();
            bool shown = it.Sent?.Visible ?? (it.Entry is not { } ie || it != ie.R || ie.Show.Shown);
            if (!shown) continue;
            if (it.Entry is { } ce && it == ce.RContent) RsDrawnAdd(ce, r);
            if (it.Kids != null) foreach (var k in it.Kids) if (k.Parent == it) items.Push(k);
        }
        return r;
    }

    static void RsDrawnAdd(Entry e, List<string> r)
    {
        string at = $"{e.Obj.Class?.LocalName} {e.Obj.InstanceName}";
        if (e.Proxy == null) r.Add($"{at} ({(e.RShape != null ? "shape" : "bitmap")} item)");
        else if (e.Proxy.GetParent() != null && e.Proxy.Shown && e.Content is { Visible: true } cn) r.Add($"{at} ({cn.GetType().Name} under a proxy)");
    }

    /// <summary>The check sync: the entries under a deferred object were walked as far as the sync goes (they are kept).</summary>
    void RsSeenBelow(Entry root)
    {
        // from the mask item when there is one: a timeline mask's item holds the objects it masks beside its own holder
        var top = root.RMask ?? root.R;
        if (top.Kids != null) foreach (var k in top.Kids) if (k.Parent == top) rsStack.Push(k);
        while (rsStack.Count > 0)
        {
            var it = rsStack.Pop();
            if (it.Entry is { } e && (it == e.R || it == e.RMask)) e.Seen = gen;
            if (it.Kids != null) foreach (var k in it.Kids) if (k.Parent == it) rsStack.Push(k);
        }
    }
}

/// <summary>
/// A server-path view's text or graphics content node goes under one of these, a child of the view: its canvas item is
/// moved into the slot item at the content's place among the view's items, where it draws at identity, while its node
/// transform is the holder's chain from the view, so the content's global transform is the one its holder node gave it.
/// </summary>
internal partial class ContentProxy : Node2D
{
    readonly Rid slot;
    Transform2D placed = Transform2D.Identity;
    bool shown = true;

    /// <summary>Whether every holder item above the slot is shown (<see cref="Show"/>).</summary>
    internal bool Shown => shown;

    /// <summary>Shows or hides the proxy with the holder items above its slot.</summary>
    internal void Show(bool on)
    {
        if (on == shown) return;
        shown = on;
        Visible = on;
    }

    public ContentProxy() { }

    internal ContentProxy(Rid slot) { this.slot = slot; }

    public override void _Notification(int what)
    {
        if (what == NotificationEnterCanvas && slot.IsValid)
        {
            var ci = GetCanvasItem();
            RenderingServer.CanvasItemSetParent(ci, slot);
            RenderingServer.CanvasItemSetTransform(ci, Transform2D.Identity);
        }
    }

    /// <summary>Puts the proxy at <paramref name="chain"/>; true when its scale or rotation changed (a field lays out at
    /// its global scale, a move alone keeps its layout).</summary>
    internal bool Place(Transform2D chain)
    {
        if (chain == placed) return false;
        bool basis = chain.X != placed.X || chain.Y != placed.Y;
        placed = chain;
        Transform = chain;
        RenderingServer.CanvasItemSetTransform(GetCanvasItem(), Transform2D.Identity);
        return basis;
    }
}
