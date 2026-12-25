using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using FlashPlayer = Ms2.Avm2.Flash.Player;
using AsName = Ms2.Avm2.Name;

namespace Ms2Godot.Ui;

/// <summary>
/// Draws the display list of a movie run by its own ActionScript (Ms2.Avm2's <see cref="Player"/>) and feeds it Godot input.
/// One Godot node per display object, kept in sync each frame: shapes are the layout's <see cref="ShapeNode"/>, text fields
/// are drawn from the runtime's lines (with its English fitting), bitmaps from Resource/Image, Graphics rects and
/// ellipses directly. Masks (timeline clip depths and script masks) clip to the mask's own shapes (<see cref="MaskShape"/>).
/// </summary>
public partial class As3View : Node2D
{
    public FlashPlayer Player { get; private set; }
    readonly UiAssets assets;
    readonly Dictionary<SymbolScope, UiScope> scopes = new();
    readonly HashSet<Texture2D> heldAtlases = new();
    /// <summary>The view holds every atlas it has drawn from until it is freed (<see cref="Ms2.Ui.UiController.KeepsAtlases"/>).
    /// Set where the view is made.</summary>
    public bool KeepAtlases { get; init; }
    /// <summary>Lets the held atlases go: only what draws one holds it from now on, and the ones drawn from next are held again.</summary>
    public void ReleaseAtlases() => heldAtlases.Clear();
    readonly HashSet<Entry> entries = new();
    readonly Dictionary<Node, Entry> byNode = new();          // each entry's holder and mask node
    readonly List<Node> detached = new();                     // nodes the sync took out of their parents (Sweep)
    readonly HashSet<Entry> parked = new();                   // holders out of the tree whose objects wait under a deferred ancestor (Sweep)
    readonly List<Entry> parkedScan = new();                  // Sweep's copy of parked (it frees while it walks)
    readonly HashSet<Entry> scriptMasked = new();             // synced objects with a script mask
    static readonly HashSet<AsDisplayObject> noMasks = new();
    HashSet<AsDisplayObject> masks = noMasks;                 // their mask objects (not drawn)
    Transform2D viewXf;
    bool full = true;
    int fontRev = Settings.UiFontRevision;                    // Settings.UiFontRevision at the last sync
    long marksSeen = -1;                                      // Player.RT.DisplayMarks after the last sync
    int gen;
    FramePacer pacer;
    double caretTime;

    /// <summary>The movie frames per second over the movie's own rate (the fast talk's open and close,
    /// TalkCinematicController.FrameSpeed); 1 for every other movie. Interval timers keep the real time.</summary>
    public double FrameSpeed = 1;
    readonly TextCaret caret = new();
    AsTextField selField;                                     // the field whose selection was last shown (ShowSelection)
    Node2D selContent;
    readonly FieldText.Pool textPool = new();                 // the text nodes of fields that left the view (FieldText.Release)
    readonly List<AsDisplayObject> scaleHeld = new(4);        // HoldScale: objects whose matrix change does not walk their subtree
    readonly List<AsDisplayObject> scaleDeferred = new(4);    // the held objects a sync found marked deep (ReleaseScale marks them again)

    /// <summary>
    /// Holds the text under <paramref name="o"/> at its current screen scale: while held, a change of <paramref name="o"/>'s
    /// matrix moves its node only, so what is under it (labels, shapes) is drawn scaled by the transform and is not laid out
    /// again at each scale between. <see cref="ReleaseScale"/> then walks it once at the scale it ends at. The world map's
    /// zoom glide holds its layers for the frames between two steps. A view no one holds syncs as before.
    /// </summary>
    public void HoldScale(AsDisplayObject o)
    {
        if (o != null && !scaleHeld.Contains(o)) scaleHeld.Add(o);
    }

    /// <summary>Ends every <see cref="HoldScale"/>: each held object a sync passed over is marked deep, so the next sync walks
    /// its subtree once at the scale it is at now.</summary>
    public void ReleaseScale()
    {
        scaleHeld.Clear();
        foreach (var o in scaleDeferred) o.MarkChanged(true);
        scaleDeferred.Clear();
    }

    /// <summary>Whether a <see cref="HoldScale"/> is on (tests).</summary>
    public bool ScaleHeld => scaleHeld.Count > 0;

    /// <summary>The held objects whose subtree walk waits for <see cref="ReleaseScale"/> (tests).</summary>
    public int ScaleDeferred => scaleDeferred.Count;

    public override void _Notification(int what)
    {
        // the caret is in the tree only on a focused field's holder, and goes with it; without a focus it is out of the
        // tree and goes with the view
        if (what == NotificationPredelete)
        {
            if (IsInstanceValid(caret) && caret.GetParent() == null) caret.Free();
            if (Rs) RsPredelete();
            // a window closed in the frame of its open: its canvas was never put on a holder
            if (NativeContent is Node canvas && IsInstanceValid(canvas) && canvas.GetParent() == null) canvas.Free();
            NativeContent = null;
            // a parked holder (or the mask node over it) is out of the tree, so it does not go with the view
            foreach (var e in parked)
            {
                if (e.Mask != null && IsInstanceValid(e.Mask) && e.Mask.GetParent() == null) e.Mask.Free();
                if (IsInstanceValid(e.Holder) && e.Holder.GetParent() == null) e.Holder.Free();
            }
            parked.Clear();
            textPool.Clear();
            // the movie's display objects can outlive the view (a closed dialog's controller keeps its player): they let go
            // of their entries, so the freed nodes' wrappers and the textures they hold go at the next collection. A sync
            // after the movie's unload drops them the same way; a released view (Retire) has no such sync. Kept, the entries
            // held the last closed movie of each controller (22.6 MB of textures after the reopen check), the same amount
            // after every reopen: a constant hold, not a growing leak.
            foreach (var e in entries)
                if (ReferenceEquals(e.Obj.Tag, e)) e.Obj.Tag = null;
            entries.Clear();
            byNode.Clear();
            scriptMasked.Clear();
            applied.Clear();
            detached.Clear();
            keep.Clear();
            masks = noMasks;
            selField = null;
            selContent = null;
            scopes.Clear();
            heldAtlases.Clear();
        }
        else if (what == NotificationEnterTree && !retired) { inTree.Add(this); canvasLayer = GetCanvasLayerNode(); layerFrame = ulong.MaxValue; imeOwner ??= this; }
        else if ((what == NotificationParented || what == NotificationEnterCanvas) && IsInsideTree()) { rsFilterDirty = true; canvasLayer = GetCanvasLayerNode(); layerFrame = ulong.MaxValue; }
        else if (what == NotificationExitTree && !retired) LeaveTree();
        // a retired view was hidden once at its release (HideReleased); a later toggle of a parent or its layer while the
        // release queue frees it is not a hide of a live view
        else if (what == NotificationVisibilityChanged && !retired && !ViewShown()) HiddenNow();
        else if (what == NotificationWMMouseExit)
        {
            MouseOverUi = false; hitResult = false; hitMarks = -1;
            ClearOwnLinkHover();
            mouseGate.MarkCovered();
            Player?.MouseMove(-1, -1, covered: true);
        }
        else if (what == (int)NotificationApplicationFocusIn || what == (int)NotificationApplicationFocusOut
            || what == NotificationWMWindowFocusIn || what == NotificationWMWindowFocusOut)
        {
            if (what == (int)NotificationApplicationFocusIn || what == NotificationWMWindowFocusIn)
                windowUnfocused = false;
            else
            {
                windowUnfocused = true;
                MouseOverUi = false; hitResult = false; hitMarks = -1;
                ClearOwnLinkHover();
                ReleaseHeldButtonsCovered();
                if (IsInsideTree() && Player != null && mouseGate.TryBeginSuppressedRollOut(Player.MouseActivated, Player.Dragging, force: true))
                {
                    retestMarks = Player.RT.DisplayMarks; retestOther = Player.RT.HitMarks; retestMoves = moves;
                    Player.MouseRetest(covered: true);
                }
            }
            if (what == (int)NotificationApplicationFocusIn || what == (int)NotificationApplicationFocusOut)
            {
                ime.WindowFocusChanged();
                ClearActiveIme();
            }
        }
        else if (what == NotificationOsImeUpdate && imeOwner == this)
        {
            string t = DisplayServer.ImeGetText();
            var sel = DisplayServer.ImeGetSelection();
            imeComp.Update(t, sel.X, sel.Y);
        }
    }
    /// <summary>Advance the movie's frames in _Process (off for scripted captures that tick by hand).</summary>
    public bool AutoPlay = true;

    sealed class Entry
    {
        public AsDisplayObject Obj;
        public Node2D Holder;            // transform, visibility, colour
        public Node2D Content;           // what the object itself draws (shape, text, bitmap, graphics)
        public object ContentKey;
        public int FontRev;              // the font revision a static text's content was made at (FontStale)
        // the scale-9 contexts last given to the children and to the content (a grid shape's key holds its own): kept
        // while their values stay, so a sync under a grid makes no new ones
        public NineCtx ChildNine, ShapeNine;
        public MaskShape Mask;           // set when this object masks following siblings or is masked by script
        public int Seen;                 // the last sync that walked it (MS2_PERF_SYNCCHECK)
        public bool ClipMask;            // a timeline mask (not drawn)
        public bool Deferred;            // hidden: its holder is hidden and its subtree is left as it was (see SyncObject)
        public int Z;                    // the holder's z index (the dragged sprite's, see SyncObject)
        // the holder's transform, visibility and colour and the content's material as last set (the node defaults at first):
        // a property is set again only when it changes
        public Transform2D Xf = Transform2D.Identity;
        public Ms2.Ui.HolderShow Show = Ms2.Ui.HolderShow.New(true);   // shown only when visible and something under it draws
        public Color Modulate = Colors.White;
        public Material ContentMaterial;
        public ColorMapState Map;        // the colour map its content draws through (ColorMap.For): null or off when only modulated
        // the server path (Rs): the holder's, the mask's and the content's items, a text or graphics node's proxy, a shape's
        // commands and whether they drew its clear fills (-2: not issued yet, -1: it has none, ShapeDraw.Emit)
        public RItem R, RMask, RContent;
        public ContentProxy Proxy;
        public ShapeDraw RShape;
        public Texture2D RTex;           // a bitmap item's texture: the item holds only its RID and the atlas cache a weak reference
        public int RClear = -1;
        public int RTextPass;            // the last sync that synced its text field (RsPlaceProxies)
    }

    /// <summary>
    /// The children each parent node was last given (<see cref="Apply"/>), in order: a parent given the same list again with
    /// the same child count keeps its children as they are, without reading them back or moving them.
    /// </summary>
    readonly Ms2.Ui.AppliedChildLists<Node, Node> applied = new();

    public As3View(FlashPlayer player, UiAssets assets)
    {
        Player = player; this.assets = assets;
        FlashPlayer.SharedClipboard = SystemClipboard.Instance;
        player.Translate ??= key => assets.Str(key);
        player.ImageSize ??= url => ResolveImage(url) is { } t ? ((int)t.GetSize().X, (int)t.GetSize().Y) : null;
        InstallTextMeasure(assets);
        player.ExportedImageSize ??= (movie, name) =>
            assets.ExportedImageRegion(movie, player.Main.Key, name) is { } img && img.Region.Size.X > 0 ? (img.Region.Size.X, img.Region.Size.Y) : null;
    }

    /// <summary>The asset set the text measures were made for.</summary>
    static UiAssets measureAssets;

    /// <summary>
    /// The runtime breaks lines and sizes fields with the advances of the game font the field draws in (unhinted, as
    /// FieldNode draws it), measured at 8x the size so the whole-pixel font sizes do not round the advances. The measures
    /// are static: made here they close over the assets only, not over the player and view the constructor's other
    /// lambdas share a closure with (which held the last opened movie for as long as the measures stayed set). They are set
    /// again only when the asset set changes.
    /// </summary>
    static void InstallTextMeasure(UiAssets assets)
    {
        if (ReferenceEquals(measureAssets, assets)) return;
        measureAssets = assets;
        TextMeasure.HeightRatio = font => assets.LineRatios(font).Height;
        Ms2.Ui.Accessibility.DrawnText.Percent = () => Settings.TextSize;
        TextMeasure.AscentRatio = font => assets.AscentRatio(font);
        TextMeasure.Width = (font, size, s) =>
        {
            if (string.IsNullOrEmpty(s) || size <= 0) return 0;
            int px = Math.Max(1, (int)Math.Round(size * 8));
            return TextWidths.Of(assets.FontFor(font), s, px) * size / px;
        };
    }

    /// <summary>Scale from stage units to this node's units (set by the host to fit the viewport). Rescales built static text
    /// rasters above 1x so static SWF text stays crisp when UI scale rises (e.g. 1440p/4K 150-200%) while keeping 1x parity
    /// at or below 1.0 (e.g. 720p/1080p default).</summary>
    public float StageScale
    {
        get => Scale.X;
        set
        {
            float prev = MathF.Max(1f, MathF.Abs(Scale.X));
            float next = MathF.Max(1f, MathF.Abs(value));
            Scale = new Vector2(value, value);
            if (MathF.Abs(prev - next) > 1e-4f)
            {
                float factor = next / prev;
                foreach (var e in entries)
                    if (e.Content is TextNode tn && IsInstanceValid(tn)) tn.RescaleBy(factor);
            }
        }
    }

    /// <summary>Milliseconds all movie views spent in _Process (ticks and display-list sync), and in the ticks alone, since the last reset (frame-time runs).</summary>
    public static double SpentMs, TickMs;

    /// <summary>Milliseconds all movie views spent in <see cref="Sync"/> (without the caret and the check mode), and the movie frames ticked, since the start (frame-time runs).</summary>
    public static double SyncMs;
    public static long Ticks;

    /// <summary>Milliseconds all movie views spent in the 50 ms mouse-over sample (with the covered retest) and in the mouse
    /// moves they took, since the start (frame-time runs).</summary>
    public static double MouseMs;

    /// <summary>MS2_PERF: called once with the time of the next _Process (ticks and display-list sync), then cleared.</summary>
    public Action<double> NextProcessMs;

    /// <summary>Optional per-frame real-time step cap in seconds (0 = unclamped). Used by LoadingMovie during its
    /// reveal fade-out so a heavy preceding frame cannot snap the fade halfway through on frame 1.</summary>
    public double MaxAdvanceDelta;

    /// <summary>Called each frame after the movie's frames and before its display list is drawn: what its owner sets here shows with
    /// what the movie's scripts set in the same frame.</summary>
    public Action Ticked;

    public override void _Process(double delta)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (imeOwner == this) SyncIme();
        double step = Ms2Godot.GameClock.Real(delta);
        if (MaxAdvanceDelta > 0) step = Ms2.Ui.LoadingProgressController.ClampRevealDelta(step, MaxAdvanceDelta);
        Advance(step);   // the UI runs on the real clock
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        SpentMs += ms;
        if (NextProcessMs is { } report) { NextProcessMs = null; report(ms); }
    }

    void Advance(double delta)
    {
        if (AutoPlay)
        {
            int n = pacer.Take(delta * FrameSpeed, Player.FrameRate);   // perf-ok: FramePacer.Take, a struct's own method, no LINQ
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            // MovieImpl::Advance: the interval timers on the real time of this game frame, then the movie frames it reached,
            // then one render event chain for all of them
            Player.Advance(delta * 1000, n);
            Ticks += n;
            TickMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        }
        caretTime += delta;
        if (retired) return;        // released by a handler this frame's tick ran (the close's end): nothing left to show
        Ticked?.Invoke();
        Sync();
        long m0 = System.Diagnostics.Stopwatch.GetTimestamp();
        SampleMouseOver();
        MouseMs += System.Diagnostics.Stopwatch.GetElapsedTime(m0).TotalMilliseconds;
    }

    // ---- display list sync -------------------------------------------------------------------------------------

    /// <summary>
    /// Brings the nodes up to the display list. Only what the display objects marked since the last sync is walked (see
    /// <see cref="AsDisplayObject.MarkChanged"/>): a subtree with no mark below its root keeps its nodes as they are. A
    /// change of the screen scale (the view's or an ancestor node's transform) walks everything, since text is laid out
    /// and drawn at that scale. One view consumes a player's marks.
    /// </summary>
    public void Sync()
    {
        if (retired) return;
        gen++;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var gx = IsInsideTree() ? GetGlobalTransform() : Transform;
        int rev = Settings.UiFontRevision;
        bool fontChangedPass = rev != fontRev;
        if (fontChangedPass) { fontRev = rev; NativeContent?.TextChanged(); NativePartsTextChanged(); FontChanged?.Invoke(); }
        bool deep = full || fontChangedPass || gx.X != viewXf.X || gx.Y != viewXf.Y;
        full = false; viewXf = gx;
        if (deep) moves++;
        // a script mask's polygons are mapped through the mask's and the masked object's ancestors, which mark neither
        // the masked object nor always this stage (a mask out of the display list): after any mark in this movie the masked
        // objects are walked. Every object the polygons are made from is this movie's (a mask and the object it masks are
        // in one movie), and each mark counts in its own runtime's DisplayMarks, so another movie's marks change nothing
        // here. These marks are this view's own: they are not counted as changes.
        if (Player.RT.DisplayMarks != marksSeen && scriptMasked.Count > 0)
        {
            ScriptMaskWalks++;
            long changes = AsDisplayObject.Changes, own = Player.RT.DisplayMarks;
            foreach (var e in scriptMasked) if (Reached(e.Obj)) e.Obj.MarkChanged();
            AsDisplayObject.Changes = changes; Player.RT.DisplayMarks = own;
        }
        var stage = Player.Stage;
        if (deep || stage.ChangedBelow)
        {
            bool kidsDeep = deep || stage.ChangedDeep;
            stage.ClearMarks();
            if (Rs) { RsSyncStage(stage, kidsDeep); RsSweep(); }
            else { SyncChildren(stage, this, null, null, null, null, kidsDeep); Sweep(); }
            UpdateMasks();
        }
        // a parked holder whose object stopped waiting (removed under the hidden container, whose marks stop below the
        // stage) is freed on the first sync after any mark in this movie, not only on one that marks the stage
        else if (parked.Count > 0 && Player.RT.DisplayMarks != marksSeen) { if (Rs) RsSweep(); else Sweep(); }
        marksSeen = Player.RT.DisplayMarks;
        SyncMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var focus = Player.Focus as AsTextField;
        var fe = focus?.Tag as Entry;
        var activeComp = focus != null && ReferenceEquals(focus, imeField) && imeComp.Active ? imeComp : null;
        if (fe?.Content is FieldText ft && (activeComp != null || ft.HasIme)) ft.SyncIme(activeComp);
        else if (fe?.Content is FieldNode fn && (activeComp != null || fn.HasIme)) fn.SetIme(activeComp);
        ShowSelection(focus, fe?.Content);
        caret.Update(focus, Rs ? fe?.Proxy : fe?.Holder, fe?.Content, caretTime, activeComp);
        if (focus != null && ReferenceEquals(focus, imeField) && caret.TryGetScreenRect(out var sr))
            SyncImeRect(sr);
        caretTime = 0;
        if (Checks) Check();
    }

    /// <summary>
    /// The atlas files the next sync takes as it stands now, in the order it takes them: the bitmap fills of the shapes and
    /// the placed bitmaps of every object the sync reaches (not under a deferred one, <see cref="Defers"/>), as
    /// <see cref="MakeContent"/> makes them. A dialog's open asks it after its load (MovieDialog), so its read-ahead names
    /// only what the first frame draws: not the atlases of hidden parts, or of a dialog that opens hidden. With
    /// <paramref name="shownLater"/> (a dialog's entity its controller hid until its data comes), the ones it draws once shown.
    /// </summary>
    public List<string> DrawnAtlases(AsObject shownLater = null)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(UiScope s, int id) { if (s.AtlasFile(id) is { Length: > 0 } f && seen.Add(f)) files.Add(f); }
        void Visit(AsDisplayObject o, bool clipMask)
        {
            if (o != shownLater && Defers(o, clipMask)) return;
            if (o is AsShape { GraphicsOrNull.HasDrawing: true }) { }   // drawn from its graphics
            else if (o is AsShape or AsMorphShape)
            {
                if (o.Scope != null && o.Symbol?["bitmaps"] is JsonArray fills)
                {
                    var sc = Scope(o.Scope);
                    foreach (var f in fills) Add(sc, (int)f["id"]);
                }
            }
            else if (o is AsBitmap { bitmapData: { Source: null, ImageScope: { } isc } bd })
            {
                if (bd.ImageName == null) Add(Scope(isc), bd.ImageId);
                else if (assets.ExportedImageRegion(isc.Key, Player.Main.Key, bd.ImageName) is { File: { Length: > 0 } f } && seen.Add(f)) files.Add(f);
            }
            if (o is AsContainer c) foreach (var k in c.Children) Visit(k, IsClipMask(k));
            else if (o is AsSimpleButton b) foreach (var st in b.Drawn) Visit(st, false);
        }
        foreach (var k in Player.Stage.Children) Visit(k, IsClipMask(k));
        return files;
    }

    /// <summary>
    /// The atlas files a clip of each of <paramref name="classes"/> can draw, without making one: the bitmap fills of the
    /// shapes its symbol reaches through every frame of its timelines, its buttons' states and the classes placed in them, as
    /// <see cref="DrawnAtlases"/> names a made clip's. The ones its first frames place come first (each timeline's children
    /// placed on frame 1, through all of them), then the later frames' (a balloon background's other state): the readers keep
    /// only <see cref="UiAssets.AtlasesWaiting"/> ahead. The read-ahead of a HUD movie whose first clip comes on an event during
    /// play (<see cref="Ms2.Ui.UiController.ReadAheadClasses"/>, MovieDialog). A class the movie does not define names none.
    /// </summary>
    public List<string> ClassAtlases(IEnumerable<string> classes)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var main = Player.Main;
        if (main?.Symbols == null) return files;
        var sc = Scope(main);
        var walked = new HashSet<int>();
        bool firstFrames = true;
        void Walk(int id)
        {
            if (!walked.Add(id)) return;
            if (main.Get(id) is not JsonObject s)
            {
                if (sc.AtlasFile(id) is { Length: > 0 } f && seen.Add(f)) files.Add(f);   // a placed bitmap
                return;
            }
            if (s["bitmaps"] is JsonArray fills)
                foreach (var b in fills)
                    if (b?["id"] is JsonValue v && v.TryGetValue<int>(out var bid) && sc.AtlasFile(bid) is { Length: > 0 } f && seen.Add(f)) files.Add(f);
            if (s["timeline"]?["children"] is JsonArray kids)
                foreach (var k in kids)
                    if (!firstFrames || (int?)k?["first"] is null or 0) Child(k);
            if (s["states"] is JsonArray states)
                foreach (var k in states) Child(k);
        }
        void Child(JsonNode k)
        {
            if (k?["id"] is JsonValue v && v.TryGetValue<int>(out var cid)) Walk(cid);
            else if (k?["class"] is JsonValue c && c.TryGetValue<string>(out var cls)) Class(cls);
        }
        void Class(string cls)
        {
            if (main.Symbols.OfClass(cls, out int id) != null) Walk(id);
            // an image placed by its export name (Player.Instantiate); a library's symbol is not one and names none here
            else if (!Player.DefinesSymbol(cls) && assets.ExportedImageRegion(main.Key, null, cls) is { File: { Length: > 0 } f } && seen.Add(f)) files.Add(f);
        }
        foreach (var cls in classes) Class(cls);
        firstFrames = false;
        walked.Clear();
        foreach (var cls in classes) Class(cls);
        return files;
    }

    /// <summary>
    /// The focused field's selection on its text node, in the active colours, black behind white text
    /// (GFX_ACTIVE_SEL_BKCOLOR / GFX_ACTIVE_SEL_TEXTCOLOR); the field that lost the focus is shown once more, in the inactive
    /// colours, grey behind white (the client's EditorKit constructor, sfr_gfx_07.cpp:52), when it kept its selection
    /// (alwaysShowSelection), else without one (Player.SetFocus dropped it). Only a selectable field shows one
    /// (EditorKit::SetSelection passes IsSelectable to DocView::SetSelection).
    /// </summary>
    void ShowSelection(AsTextField focus, Node2D content)
    {
        if (focus != selField)
        {
            if (selField != null && IsInstanceValid(selContent)) ShowSelection(selField, selContent, false);
            selField = focus;
        }
        selContent = content;
        if (focus != null && content != null) ShowSelection(focus, content, true);
    }

    static readonly Color ActiveSelectionBack = new(0, 0, 0), InactiveSelectionBack = new(0x80 / 255f, 0x80 / 255f, 0x80 / 255f);
    internal static readonly Color SelectionText = new(1, 1, 1);

    static void ShowSelection(AsTextField tf, Node2D content, bool active)
    {
        bool shown = tf.selectable && tf.SelBegin != tf.SelEnd && (active || tf.alwaysShowSelection);
        if (content is FieldNode own) { own.SetSelection(shown ? tf.SelBegin : 0, shown ? tf.SelEnd : 0, active ? ActiveSelectionBack : InactiveSelectionBack); return; }
        if ((content as FieldText)?.Node is not TextNode node) return;
        if (shown)
            node.SetSelection(tf.SelBegin, tf.SelEnd, active ? ActiveSelectionBack : InactiveSelectionBack, SelectionText);
        else node.SetSelection(0, 0, default, default);
    }

    /// <summary>
    /// Frees the entries whose holders the sync took out of the view's nodes (a container's Apply or a button's state
    /// change detached them, and no other parent took them in): those objects left the display list. The nodes under a
    /// freed holder go with it, and so do their entries. A holder whose object is still on the stage under a deferred
    /// ancestor (<see cref="Waiting"/>: moved into a hidden container, which takes its children in only when shown) is
    /// parked out of the tree with its nodes instead, and that container's first sync when shown takes it back as it is.
    /// A parked holder that was not taken back is freed once its object is no longer waiting. A plain timeline shape its clip
    /// keeps to place again (<see cref="AsShape.SpareOf"/>: a looping digit clip swaps one every frame) is parked the same
    /// way while that clip is in the view, so its next showing takes back its holder and content node instead of making
    /// them again.
    /// </summary>
    void Sweep()
    {
        if (detached.Count == 0 && parked.Count == 0) return;
        foreach (var n in detached)
            if (byNode.TryGetValue(n, out var e) && entries.Contains(e) && !Attached(e.Holder))
            {
                if (Waiting(e.Obj) || KeptSpare(e.Obj)) parked.Add(e);
                else Free(e);
            }
        detached.Clear();
        if (parked.Count == 0) return;
        parkedScan.AddRange(parked);
        foreach (var e in parkedScan)
        {
            if (!parked.Contains(e)) continue;                  // freed with a parked ancestor's holder
            if (Attached(e.Holder)) parked.Remove(e);
            else if (!Waiting(e.Obj) && !KeptSpare(e.Obj)) Free(e);
        }
        parkedScan.Clear();
    }

    /// <summary>The content node this view keeps for an object (checks), or null when it keeps none.</summary>
    internal Node2D ContentOf(AsDisplayObject o) => o?.Tag is Entry e && entries.Contains(e) ? e.Content : null;

    /// <summary>The holder node this view keeps for an object (checks), or null when it keeps none.</summary>
    internal Node2D HolderOf(AsDisplayObject o) => o?.Tag is Entry e && entries.Contains(e) ? e.Holder : null;

    /// <summary>Whether a shape out of the display list is kept by its clip to place again, and that clip is in this view.</summary>
    bool KeptSpare(AsDisplayObject o) =>
        o is AsShape { SpareOf: { } mc, Parent: null } && mc.Tag is Entry me && (Rs ? entries.Contains(me) : byNode.TryGetValue(me.Holder, out var x) && x == me);

    /// <summary>Whether an object is on this view's stage under a deferred ancestor (<see cref="Defers"/>), which syncs its children only when shown.</summary>
    bool Waiting(AsDisplayObject o)
    {
        bool deferred = false;
        for (var p = o.DrawnParent; p != null; p = p.DrawnParent)
        {
            if (p == Player.Stage) return deferred;
            deferred |= Defers(p, IsClipMask(p));
        }
        return false;
    }

    bool Attached(Node n)
    {
        for (var p = n.GetParent(); p != null; p = p.GetParent()) if (p == this) return true;
        return false;
    }

    void Free(Entry root)
    {
        var stack = new Stack<Node>();
        stack.Push(root.Holder);
        if (root.Mask != null) stack.Push(root.Mask);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (byNode.TryGetValue(n, out var e) && e.Holder == n) Drop(e);
            foreach (var ch in n.Kids()) stack.Push(ch);
        }
        root.Holder.GetParent()?.RemoveChild(root.Holder);
        root.Holder.QueueFree();
        root.Mask?.GetParent()?.RemoveChild(root.Mask);
        root.Mask?.QueueFree();
    }

    void Drop(Entry e)
    {
        (e.Content as FieldText)?.Release();
        entries.Remove(e);
        parked.Remove(e);
        scriptMasked.Remove(e);
        byNode.Remove(e.Holder);
        applied.Remove(e.Holder);
        if (e.Mask != null) { byNode.Remove(e.Mask); applied.Remove(e.Mask); }
        if (ReferenceEquals(e.Obj.Tag, e)) e.Obj.Tag = null;
    }

    /// <summary>
    /// The objects used as script masks are not drawn. The set is the masks of the objects synced (kept current every
    /// sync, see <see cref="Sync"/>); an object that became or stopped being a mask during the pass is set again here.
    /// An object that is a script mask (<see cref="AsDisplayObject.MaskOwner"/>) is not drawn either, wherever the object it
    /// masks is (see <see cref="Drawn"/>).
    /// </summary>
    void UpdateMasks()
    {
        HashSet<AsDisplayObject> now = null;
        foreach (var e in scriptMasked) if (e.Obj.MaskObject is { } mo && Reached(e.Obj)) (now ??= new()).Add(mo);
        now ??= noMasks;
        if (now.Count == 0 && masks.Count == 0) return;
        foreach (var o in masks) if (!now.Contains(o)) Revisible(o, now);
        foreach (var o in now) if (!masks.Contains(o)) Revisible(o, now);
        masks = now;
    }

    void Revisible(AsDisplayObject o, HashSet<AsDisplayObject> set)
    {
        if (o.Tag is not Entry e || !entries.Contains(e)) return;
        bool visible = Drawn(o) && !set.Contains(o) && !e.ClipMask;
        e.Show.Visible = visible;
        if (e.Show.Update())
        {
            Checked(true, "mask visible", e);
            if (Rs) RenderingServer.CanvasItemSetVisible(e.R.Id, e.Show.Shown);
            else e.Holder.Visible = e.Show.Shown;
        }
    }

    /// <summary>
    /// Whether a visible object is drawn at its place in the display list: not when it is some object's script mask. The
    /// client takes a mask's render node out of its parent's render tree as soon as it is set as a mask
    /// (DisplayObject::SetMask @0x1425f4a10, sfr_gfx_06.cpp:1441, through SetIndirectTransform @0x1425f4800, :1407:
    /// dl.RemoveFromRenderTree), whether or not the masked object is on the stage, and puts it back only when the mask is
    /// cleared (RemoveIndirectTransform). The mask setter marks the old and the new mask object, so this is read again.
    /// STILL-OPEN: SetIndirectTransform refuses a mask that is an ancestor of the masked object (no mask then); the
    /// runtime's mask setter does not, so such an object is not drawn here.
    /// </summary>
    static bool Drawn(AsDisplayObject o) => o.IsVisible && !o.OffStage && o.MaskOwner == null;

    /// <summary>A timeline mask: an object with a clip depth on a timeline depth (SyncChildren clips the following depths to it).</summary>
    static bool IsClipMask(AsDisplayObject k) => k.ClipDepth is int && k.Depth != int.MinValue;

    /// <summary>
    /// Whether the sync walks into a hidden object: only when it is a timeline mask. Any other hidden object's holder is
    /// hidden and its subtree is deferred (<see cref="SyncObject"/>), as nothing under it is drawn: a node without
    /// NF_Visible adds nothing to its parent (TreeContainer::NodeData::PropagateUp @0x14261c910, sfr_render_03c.cpp:687) and
    /// its cache node takes the flag on Change_Visible (sfr_render_04p.cpp:248), and a hidden Godot CanvasItem hides its
    /// children the same way. An object the host put off the stage (<see cref="AsDisplayObject.OffStage"/>) is deferred like
    /// a hidden one: no part of it can be seen.
    /// </summary>
    static bool Defers(AsDisplayObject o, bool clipMask) => (!o.IsVisible || o.OffStage) && !clipMask;

    /// <summary>Whether the sync draws <paramref name="o"/> as the display list stands: it is a visible display object and no
    /// ancestor defers it (a dialog's entity: MovieDialog reads ahead what a shown one draws).</summary>
    public static bool Shows(AsObject o) => o is AsDisplayObject d && !Defers(d, IsClipMask(d)) && Reached(d);

    /// <summary>
    /// Whether the sync reaches the object: no ancestor below the stage defers it (<see cref="Defers"/>). A button's state
    /// has the button above it (<see cref="AsDisplayObject.DrawnParent"/>), as the sync walks it.
    /// </summary>
    static bool Reached(AsDisplayObject o)
    {
        for (var p = o.DrawnParent; p != null; p = p.DrawnParent) if (Defers(p, IsClipMask(p))) return false;
        return true;
    }

    /// <summary>
    /// Puts the nodes of a container's children under <paramref name="into"/> in display order (after the container's own
    /// <paramref name="content"/>); the children a timeline mask clips go under the mask's node, in display order. A child
    /// with no mark below it keeps its nodes; <paramref name="deep"/> walks every child (an ancestor's context changed).
    /// </summary>
    bool SyncChildren(AsContainer c, Node2D into, Node2D content, NineCtx nine, Material blend, ColorMapState map, bool deep)
    {
        var wanted = applied.Rent();
        bool draws = content != null;
        if (content != null) wanted.Add(content);
        MaskShape clip = null; List<Node> clipped = null; int clipEnd = 0;
        List<(MaskShape Mask, List<Node> Kids)> clips = null;
        Mat? toC = null;
        foreach (var k in c.Children)
        {
            if (clip != null && k.Depth > clipEnd) clip = null;
            bool clipMask = IsClipMask(k);
            bool visit = deep || k.ChangedBelow || k.Tag is not Entry;
            var e = visit ? SyncObject(k, nine, blend, map, clipMask, deep) : (Entry)k.Tag;
            if (clipMask)
            {
                // a timeline mask: following depths up to its clip depth draw only inside it; the mask itself is not drawn
                if (e.Mask == null) { e.Mask = new MaskShape(); byNode[e.Mask] = e; }
                if (visit) Checked(e.Mask.Refresh(k, Mat.Identity), "clip mask polygons", e);
                wanted.Add(e.Holder);
                wanted.Add(e.Mask);
                clip = e.Mask; clipEnd = (int)k.ClipDepth;
                (clips ??= RentClips()).Add((clip, clipped = applied.Rent()));
                draws = true;   // the mask node holds the depths it clips
                continue;
            }
            Node2D top = e.Holder;
            if (k.MaskObject != null)
            {
                if (e.Mask == null) { e.Mask = new MaskShape(); byNode[e.Mask] = e; }
                var mo = k.MaskObject;
                // a hidden masked object is not drawn, so neither is its mask: the polygons are made when it is shown again
                // (showing it marks it, and so walks this container)
                if (k.IsVisible)
                {
                    toC ??= c.ToGlobalMatrix().Inverse();
                    Checked(e.Mask.Refresh(mo, (mo.Parent?.ToGlobalMatrix() ?? Mat.Identity).Then(toC.Value)), "script mask polygons", e);
                }
                if (e.Holder.GetParent() != e.Mask) { Checked(true, "masked holder parent", e); e.Holder.GetParent()?.RemoveChild(e.Holder); e.Mask.AddChild(e.Holder); }
                top = e.Mask;
            }
            if (clip != null) clipped.Add(top);
            else wanted.Add(top);
            draws |= e.Show.Draws;
        }
        if (clips != null)
        {
            foreach (var (mask, kids) in clips) { Apply(mask, kids); applied.Return(kids); }
            clips.Clear(); clipPool.Push(clips);
        }
        Apply(into, wanted);
        applied.Return(wanted);
        return draws;
    }

    readonly Stack<List<(MaskShape Mask, List<Node> Kids)>> clipPool = new();
    List<(MaskShape Mask, List<Node> Kids)> RentClips() => clipPool.Count > 0 ? clipPool.Pop() : new();

    /// <summary>
    /// Makes <paramref name="want"/> the children of <paramref name="into"/>, in that order: nodes from elsewhere are moved
    /// in, others are dropped (their entries are freed after the pass if no other parent took them, <see cref="Sweep"/>).
    /// Skipped when the parent was given the same list last time and still has as many children (every move between
    /// parents goes through here, and the parent losing a node is given a list without it).
    /// </summary>
    void Apply(Node2D into, List<Node> want)
    {
        if (into.GetChildCount() == want.Count && applied.IsApplied(into, want)) return;
        applied.Set(into, want);
        keep.Clear();
        foreach (var n in want) keep.Add(n);
        bool changed = false;
        foreach (var n in want)
            if (n.GetParent() != into) { n.GetParent()?.RemoveChild(n); into.AddChild(n); changed = true; }
        for (int i = into.GetChildCount() - 1; i >= 0; i--)     // backwards by index: GetChildren() is a tracked array per call
        {
            var n = into.GetChild(i);
            if (!keep.Contains(n)) { into.RemoveChild(n); detached.Add(n); changed = true; }
        }
        for (int i = 0; i < want.Count; i++)
        {
            if (checking && !changed && into.GetChild(i) != want[i]) changed = true;
            into.MoveChild(want[i], i);
        }
        keep.Clear();
        Checked(changed, "children", into);
    }

    readonly HashSet<Node> keep = new();                      // Apply's wanted nodes (it does not nest)

    static void Reparent(Node2D n, Node2D into, List<Node> wanted)
    {
        if (n.GetParent() != into) { n.GetParent()?.RemoveChild(n); into.AddChild(n); }
        wanted.Add(n);
    }

    /// <summary>
    /// One StringName per distinct holder name: assigning a string to Name makes a tracked wrapper each time, and a view makes
    /// holders all through its life. AS3 sets instance names at runtime, so the table stops at <see cref="HolderNameCap"/>
    /// entries and a later new name takes the plain wrapper.
    /// </summary>
    internal const int HolderNameCap = 4096;
    static readonly Dictionary<string, StringName> holderNames = new();
    static StringName HolderName(string name)
    {
        if (holderNames.TryGetValue(name, out var sn)) return sn;
        sn = new StringName(name);
        if (holderNames.Count < HolderNameCap) holderNames[name] = sn;
        return sn;
    }

    /// <summary>
    /// Syncs one display object's holder and content (when it or an ancestor's context is marked) and walks into its
    /// marked children; the object's marks are cleared. A hidden object (<see cref="Defers"/>) only hides its holder: its
    /// content and subtree are left as they were (a new one gets an empty holder), and the first sync that finds it shown
    /// again redoes all of it. The marks under it stay set meanwhile, so the marks made under it stop there.
    /// </summary>
    Entry SyncObject(AsDisplayObject o, NineCtx nine, Material blend, ColorMapState map, bool clipMask, bool deep)
    {
        bool fresh = o.Tag is not Entry e;
        if (Defers(o, clipMask))
        {
            o.ClearMarks();
            if (fresh)
            {
                Checked(true, "unsynced object", o);
                e = new Entry { Obj = o, Holder = new Node2D { Name = HolderName(string.IsNullOrEmpty(o.InstanceName) ? o.Class?.LocalName ?? "obj" : o.InstanceName), Visible = false }, Show = Ms2.Ui.HolderShow.New(false) };
                o.Tag = e; entries.Add(e); byNode[e.Holder] = e;
            }
            else e = (Entry)o.Tag;
            e.Deferred = true;
            e.Seen = gen;
            e.ClipMask = false;
            e.Show.Visible = false;
            if (e.Show.Update()) { Checked(true, "visible", e); e.Holder.Visible = false; }
            if (o.MaskObject != null) scriptMasked.Add(e);
            else scriptMasked.Remove(e);
            if (checking) SeenBelow(e);
            return e;
        }
        bool shown = !fresh && ((Entry)o.Tag).Deferred;
        bool self = deep || fresh || shown || o.ChangedSelf;
        bool kidsDeep = deep || fresh || shown || o.ChangedDeep;
        // a held object's own mark (HoldScale): its matrix moves its node; the subtree is walked at ReleaseScale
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
            e = new Entry { Obj = o, Holder = new Node2D { Name = HolderName(string.IsNullOrEmpty(o.InstanceName) ? o.Class?.LocalName ?? "obj" : o.InstanceName) } };
            o.Tag = e; entries.Add(e); byNode[e.Holder] = e;
        }
        else e = (Entry)o.Tag;
        e.Deferred = false;
        e.Seen = gen;
        var m = o.Matrix;
        // Scale-9: every node under a grid sprite keeps its matrix; only shape meshes are made through the grid, from
        // the shape's matrices up to the nearest grid sprite (NF_PartOfScale9 passes down to every child,
        // TreeShape::NodeData::updateCache sfr_render_03f.cpp:183; TreeCacheShapeLayer::calcMeshKey :534 stops at the
        // first node with a grid). Text is not a shape (TreeCacheText, sfr_render_04l.cpp:115) and is drawn plainly.
        NineCtx childNine = null;
        if (o is AsContainer or AsSimpleButton)
        {
            if (o.Symbol?["scale9"] is JsonObject g9 && o is AsContainer)
            {
                // a grid at scale 1 maps nothing, but it still ends the outer grid's reach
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
            if (xf != e.Xf) { Checked(true, "transform", e); e.Holder.Transform = e.Xf = xf; }
            // a timeline mask's own node is not drawn (SyncChildren clips the following depths to it)
            e.ClipMask = clipMask;
            bool visible = Drawn(o) && !masks.Contains(o) && !clipMask;
            e.Show.Visible = visible;
            // DragManager's drag canvas is CommonDepth's layer under the mouse cursor (DragManager.init: DEPTH_LAYER_MOUSECURSOR
            // - 1) on the one stage every dialog shares: the dragged sprite is drawn over the other movies too, not only its own
            int z = o == Player.DrawnOnTop ? (int)RenderingServer.CanvasItemZMax - 1 : 0;
            if (z != e.Z) { Checked(true, "z", e); e.Holder.ZAsRelative = z == 0; e.Holder.ZIndex = e.Z = z; }
            // a colour transform with offsets or a ColorMatrix filter (or a parent's) is a colour map: the holders under it
            // are not modulated, the content draws the whole map (a modulate only multiplies: an offset folded into it
            // gave the colour times (mul + add) where the renderer adds it, sfr_d3d9_01e.cpp:2351-2366); a changed map
            // walks the children, whose maps are made from it
            bool mapped = ColorMap.For(map, o, out var cmap, out var modulate);
            if (mapped ? (e.Map ??= new ColorMapState()).Set(cmap) : e.Map is { On: true })
            {
                Checked(true, "colour map", e);
                if (!mapped) e.Map.On = false;
                kidsDeep = true;
            }
            if (mapped) modulate = Colors.White;
            if (modulate != e.Modulate) { Checked(true, "modulate", e); e.Holder.Modulate = e.Modulate = modulate; }
            SyncContent(e, nine);
            var material = mapped && e.Content != null ? e.Map.Material(BlendIndex(blend)) : blend;
            if (e.Content != null && e.ContentMaterial != material)
            {
                Checked(true, "material", e);
                e.Content.Material = e.ContentMaterial = material;
                foreach (var ch in e.Content.Kids()) if (ch is CanvasItem ci) ci.UseParentMaterial = true;   // ShapeNode's bitmap sprites
                if (e.Content is ShapeNode sn) sn.BlendChanged();
            }
            if (o.MaskObject != null) scriptMasked.Add(e);
            else scriptMasked.Remove(e);
        }
        switch (o)
        {
            case AsContainer c: e.Show.Draws = SyncChildren(c, e.Holder, e.Content, childNine, blend, e.Map, kidsDeep); break;
            case AsSimpleButton b:
            {
                var wanted = new List<Node>();
                bool draws = e.Content != null;
                if (draws) wanted.Add(e.Content);
                foreach (var s in b.Drawn)
                {
                    var se = kidsDeep || s.ChangedBelow || s.Tag is not Entry ? SyncObject(s, childNine, blend, e.Map, false, kidsDeep) : (Entry)s.Tag;
                    if (se.Holder.GetParent() != e.Holder) Checked(true, "button state", e);
                    Reparent(se.Holder, e.Holder, wanted);
                    draws |= se.Show.Draws;
                }
                e.Show.Draws = draws;
                for (int i = e.Holder.GetChildCount() - 1; i >= 0; i--)
                {
                    var n = e.Holder.GetChild(i);
                    if (!wanted.Contains(n)) { Checked(true, "button state", e); e.Holder.RemoveChild(n); detached.Add(n); }
                }
                break;
            }
            default: e.Show.Draws = e.Content != null; break;
        }
        // the holder's children were all given above (a holder gains children only in its own object's sync), so whether
        // anything under it draws is known here: a holder that draws nothing is hidden and the canvas skips it
        if (e.Show.Update()) { Checked(true, "visible", e); e.Holder.Visible = e.Show.Shown; }
        return e;
    }

    // ---- MS2_PERF_SYNCCHECK ----------------------------------------------------------------------------------------

    /// <summary>MS2_PERF_SYNCCHECK: after every sync, a full sync checks that the marked one left nothing to change.</summary>
    internal static readonly bool SyncCheck = !string.IsNullOrEmpty(TestHooks.Env(Hook.PERF_SYNCCHECK));

    /// <summary>MS2_PERF_SYNCCHECK: this view runs the check sync after each sync (off for a view whose own history is under test).</summary>
    internal bool Checks = SyncCheck;

    /// <summary>The syncs that walked their view's script-masked objects again (a mark in the view's movie), over every view.</summary>
    public static long ScriptMaskWalks;

    /// <summary>MS2_PERF_SYNCCHECK: differences the full syncs found, and the full syncs run, over every view.</summary>
    public static long CheckDiffs, CheckRuns;
    bool checking;

    /// <summary>
    /// The full sync as it was before the marks (every object walked, the masks collected from the whole display list,
    /// the entries not reached freed), run right after the marked sync: whatever it still has to change is logged.
    /// </summary>
    void Check()
    {
        // a held subtree is left at its scale until ReleaseScale by design: the check runs on the syncs after it
        if (scaleHeld.Count > 0) return;
        checking = true;
        try
        {
            gen++;
            var all = new HashSet<AsDisplayObject>();
            CollectMasks(Player.Stage, all);
            if (!all.SetEquals(masks)) Checked(true, "script mask set", null);
            masks = all;
            Player.Stage.ClearMarks();
            if (Rs) RsSyncStage(Player.Stage, true);
            else SyncChildren(Player.Stage, this, null, null, null, null, true);
            foreach (var e in parked)
                if (!(Rs ? RsAttached(e.R) : Attached(e.Holder)) && (Waiting(e.Obj) || KeptSpare(e.Obj)))
                {
                    e.Seen = gen;
                    if (Rs) RsSeenBelow(e); else SeenBelow(e);
                }
            foreach (var e in entries) if (e.Seen != gen) Checked(true, "entry kept for an object not in the display list", e);
            if (Rs) RsSweep(); else Sweep();
            UpdateMasks();
            if (Rs) RsCheckSent();
            CheckRuns++;
        }
        finally { checking = false; }
    }

    /// <summary>The masks of the objects the sync reaches: not under a deferred object (<see cref="Defers"/>).</summary>
    static void CollectMasks(AsDisplayObject o, HashSet<AsDisplayObject> masks)
    {
        if (o.MaskObject != null) masks.Add(o.MaskObject);
        if (Defers(o, IsClipMask(o))) return;
        if (o is AsContainer c) foreach (var k in c.Children) CollectMasks(k, masks);
    }

    /// <summary>The check sync: the entries under a deferred object were walked as far as the sync goes (they are kept).</summary>
    void SeenBelow(Entry root)
    {
        var stack = new Stack<Node>();
        // from the mask node when there is one: a timeline mask's node holds the objects it masks beside its own holder
        foreach (var ch in (root.Mask ?? root.Holder).Kids()) stack.Push(ch);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (byNode.TryGetValue(n, out var e)) e.Seen = gen;
            foreach (var ch in n.Kids()) stack.Push(ch);
        }
    }

    /// <summary>In the check sync, logs a change it made (the marked sync missed it).</summary>
    void Checked(bool changed, string what, object at)
    {
        if (!checking || !changed) return;
        if (CheckDiffs++ < 200)
        {
            var o = (at as Entry)?.Obj ?? at as AsDisplayObject;
            string where = o != null ? $"{o.Class?.LocalName} {o.InstanceName}" : at is Node n ? n.Name.ToString() : "";
            GD.PrintErr($"{Hook.PERF_SYNCCHECK} {Player.Main?.Key}: {what} at {where}");
        }
    }

    static Transform2D Xf(Mat m) => new(new Vector2((float)m.A, (float)m.B), new Vector2((float)m.C, (float)m.D), new Vector2((float)m.Tx, (float)m.Ty));
    static Mat FromXf(Transform2D t) => new(t.X.X, t.X.Y, t.Y.X, t.Y.Y, t.Origin.X, t.Origin.Y);

    /// <summary>
    /// A static timeline text takes its font and size when its node is made: it is made again when either changed since. The
    /// revision is kept per text, as one in a hidden part is not walked in the sync that sees the change.
    /// </summary>
    bool FontStale(Entry e) => e.FontRev != fontRev && e.Obj is AsStaticText && e.Content is TextNode;

    void SyncContent(Entry e, NineCtx nine)
    {
        var o = e.Obj;
        if (NativeContent != null && SyncNative(e)) return;
        if (nativeParts != null && SyncNativePart(e)) return;
        // the key and the node are picked by the same cases (ContentKey, MakeContent); the node is made only when the key
        // changed, so a frame with nothing new allocates nothing here
        object key = ContentKey(o, nine, e, out var sn);
        if (FontStale(e)) e.ContentKey = null;
        if (!Equals(key, e.ContentKey))
        {
            Checked(true, "content", e);
            if (e.Content != null) { (e.Content as FieldText)?.Release(); e.Content.GetParent()?.RemoveChild(e.Content); e.Content.QueueFree(); e.Content = null; }
            e.ContentKey = key;
            e.FontRev = fontRev;
            e.Content = MakeContent(o, sn);
            if (e.Content != null) e.Holder.AddChild(e.Content);
            e.ContentMaterial = e.Content?.Material;
        }
        if (e.Content is GraphicsNode gn) gn.RedrawIfChanged();
        else if (e.Content is FieldNode) e.Content.QueueRedraw();
        // a field made in this pass builds once its holder is in the tree (FieldText's TreeEntered), so the check skips it
        if (e.Content is FieldText ft) { bool pending = !ft.Built; Checked(ft.Sync() && !pending, "text", e); }
    }

    /// <summary>
    /// What a display object's own content is drawn from: its node is rebuilt when this changes. A shape under a scale-9
    /// grid also keys on the grid it is drawn through (<paramref name="sn"/>); outside a grid its symbol alone is the key.
    /// </summary>
    static object ContentKey(AsDisplayObject o, NineCtx nine, Entry e, out NineCtx sn)
    {
        sn = null;
        switch (o)
        {
            case AsShape sh when sh.GraphicsOrNull is { HasDrawing: true } g: return g;
            case AsShape or AsMorphShape when o.Symbol != null && o.Scope != null:
                if (nine == null) { e.ShapeNine = null; return o.Symbol; }
                // the kept context is the one in the key: the same values give the same key without making either again
                sn = nine.With(Xf(o.Matrix.Then(FromXf(nine.Chain.Value))), e.ShapeNine);
                if (sn == e.ShapeNine && e.ContentKey is ShapeNineKey k && k.Symbol == o.Symbol) return k;
                e.ShapeNine = sn;
                return new ShapeNineKey(o.Symbol, sn.Grid, sn.Bounds, sn.Sx, sn.Sy, sn.Chain);
            case AsTextField tf: return tf;
            case AsStaticText when (o.Symbol?["text"]) != null && o.Scope != null: return o.Symbol;
            case AsBitmap bm when bm.bitmapData?.Source is string url: return (url, bm.bitmapData.width, bm.bitmapData.height);
            case AsBitmap ib when ib.bitmapData?.ImageScope is { } isc:
                return ib.bitmapData.ImageName == null ? (isc, ib.bitmapData.ImageId) : ib.bitmapData;   // a named image's data never changes: no key to make
            case AsSprite sp when sp.GraphicsOrNull is { HasDrawing: true } g2: return g2;
            case AsVideo: return VideoKey;
            default: return null;
        }
    }

    static readonly object VideoKey = new();
    static readonly StringName VideoSlotName = "VideoSlot";

    /// <summary>The content key of a shape drawn through a scale-9 grid: its symbol and the grid context's values.</summary>
    sealed record ShapeNineKey(JsonObject Symbol, Rect2 Grid, Rect2 Bounds, float Sx, float Sy, Transform2D? Chain);

    /// <summary>The node for a display object's content, by the cases of <see cref="ContentKey"/>.</summary>
    Node2D MakeContent(AsDisplayObject o, NineCtx sn)
    {
        switch (o)
        {
            case AsShape sh when sh.GraphicsOrNull is { HasDrawing: true } g: return new GraphicsNode(g, BitmapFill);
            case AsShape or AsMorphShape when o.Symbol != null && o.Scope != null: return new ShapeNode(Scope(o.Scope), o.Symbol, sn);
            case AsTextField tf when (tf.Symbol?["text"] is JsonObject) && o.Scope != null: return new FieldText(tf, Scope(o.Scope), textPool);
            case AsTextField tf: return new FieldNode(tf, assets, Player.Main.Key);
            case AsStaticText when (o.Symbol?["text"]) != null && o.Scope != null:
                float st = MathF.Max(1f, MathF.Abs(Scale.X));
                return new TextNode(Scope(o.Scope), StaticSymbol(o.Symbol, Scope(o.Scope), o.name), st, st);
            case AsBitmap bm when bm.bitmapData?.Source is string url:
                return ResolveImage(url) is { } t ? new Sprite2D { Texture = t, Centered = false, Scale = Fit(t, bm.bitmapData) } : null;
            case AsBitmap ib when ib.bitmapData?.ImageScope != null:
                // an image resource placed on a timeline (Player.Instantiate): its atlas region at its own size
                return LibraryImage(ib.bitmapData) is { } r
                    ? new Sprite2D { Texture = r.Tex, Centered = false, RegionEnabled = true, RegionRect = r.Region } : null;
            case AsSprite sp when sp.GraphicsOrNull is { HasDrawing: true } g2: return new GraphicsNode(g2, BitmapFill);
            case AsVideo: return new Node2D { Name = VideoSlotName };     // the place a MovieVideo draws the picture in
            default: return null;
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonObject, Dictionary<int, JsonObject>> scaledStaticSymbols = new();

    static JsonObject StaticSymbol(JsonObject sym, UiScope scope, string name)
    {
        int pct = Settings.TextSize;
        if (pct <= Ms2.Ui.Accessibility.TextSizePolicy.DefaultPercent) return sym;
        var textObj = sym["text"];
        if (textObj == null) return sym;
        float baseSize = UiBuilder.F(textObj["size"], 12);
        string fontClass = (string)textObj["fontClass"];
        var bounds = UiBuilder.Rc(sym["bounds"]);
        bool wordWrap = (bool)(textObj["wordWrap"] ?? false);
        bool multiline = (bool)(textObj["multiline"] ?? false);
        bool autoSize = (bool?)textObj["autoSize"] == true;
        float scale = Ms2.Ui.Accessibility.TextSizePolicy.ComputeScale(pct, baseSize, bounds.Size.X, bounds.Size.Y,
            scope.Assets.LineRatios(fontClass).Height, multiline, wordWrap, autoSize, false, name, scope.RootKey, 1);
        if (scale <= 1.001f) return sym;
        int key = (int)MathF.Round(scale * 1000f);
        var map = scaledStaticSymbols.GetOrCreateValue(sym);
        if (map.TryGetValue(key, out var cached)) return cached;
        var clone = (JsonObject)sym.DeepClone();
        if (clone["text"] is JsonObject ct)
        {
            ct["size"] = (double)(baseSize * scale);
            ct["textScale"] = (double)scale;
        }
        return map[key] = clone;
    }

    static readonly Dictionary<string, Material> blends = new();

    /// <summary>Flash blend modes the movies use, as canvas blend modes (add and screen both add light; multiply darkens).</summary>
    static Material BlendFor(string mode)
    {
        CanvasItemMaterial.BlendModeEnum? m = mode switch
        {
            "add" or "screen" or "lighten" => CanvasItemMaterial.BlendModeEnum.Add,
            "multiply" or "darken" => CanvasItemMaterial.BlendModeEnum.Mul,
            "subtract" => CanvasItemMaterial.BlendModeEnum.Sub,
            _ => null,
        };
        if (m == null) return null;
        if (!blends.TryGetValue(mode, out var mat))
        {
            blends[mode] = mat = new CanvasItemMaterial { BlendMode = m.Value };
            blendIndex[mat] = m.Value switch { CanvasItemMaterial.BlendModeEnum.Add => 1, CanvasItemMaterial.BlendModeEnum.Mul => 2, _ => 3 };
        }
        return mat;
    }

    static readonly Dictionary<Material, int> blendIndex = new();

    /// <summary>A blend material's mode as <see cref="ColorMapState.Material"/> takes it (0: none).</summary>
    static int BlendIndex(Material blend) => blend != null && blendIndex.TryGetValue(blend, out var i) ? i : 0;

    /// <summary>
    /// The texture a drawing's bitmap fill samples and the part of it that is the bitmap (texture UVs): a loaded image
    /// whole, a library image its atlas region.
    /// </summary>
    (Texture2D Tex, Rect2 Uv)? BitmapFill(AsBitmapData d)
    {
        if (d.Source is string url) return ResolveImage(url) is { } t ? (t, new Rect2(0, 0, 1, 1)) : null;
        if (LibraryImage(d) is { } r)
        {
            var s = r.Tex.GetSize();
            return (r.Tex, new Rect2(r.Region.Position / s, r.Region.Size / s));
        }
        return null;
    }

    /// <summary>The atlas texture and rectangle of an image placed on a timeline, by its id or its export name (Player.Instantiate).</summary>
    (Texture2D Tex, Rect2 Region)? LibraryImage(AsBitmapData d)
    {
        if (d.ImageScope is not { } scope) return null;
        if (d.ImageName == null) return Scope(scope).Bitmap(d.ImageId);
        return assets.ExportedImage(scope.Key, Player.Main.Key, d.ImageName) is { Tex: not null } r ? r : null;
    }

    static Vector2 Fit(Texture2D t, AsBitmapData d)
    {
        var s = t.GetSize();
        return d.width > 0 && d.height > 0 && s.X > 0 && s.Y > 0 ? new Vector2(d.width / s.X, d.height / s.Y) : Vector2.One;
    }

    UiScope Scope(SymbolScope s)
    {
        if (!scopes.TryGetValue(s, out var u)) scopes[s] = u = new UiScope(s.Layout, assets) { MovieKey = s.Key, RootKey = Player.Main.Key, Held = KeepAtlases ? heldAtlases : null };
        return u;
    }


    /// <summary>
    /// An image the host supplies for a url, asked first (null: not the host's). The client binds some movie images to its
    /// own textures rather than to files: UILoadingProgress::vfunc_25 (uiloadingprogress.cpp:215-232) initializes the
    /// image the movie loads as "img://&lt;id&gt;:screenShot" with the scene screenshot's render texture.
    /// </summary>
    public Func<string, Texture2D> ImageLookup;

    /// <summary>An image url as the movies build it (game: "img://icon:" + path, or a plain path) → a Resource/Image texture.</summary>
    internal Texture2D ResolveImage(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (ImageLookup?.Invoke(url) is { } supplied) return supplied;
        if (assets.EmoticonImage(url) is { } emoticon) return emoticon;
        // GetProfileImagePath's "./Custom/Download/Profile/<file>": a downloaded profile picture (none until it is in)
        if (Ms2.Ui.ProfileImages.FileOfPath(url) is { } profile) return Net.ProfileImageService.Texture(profile);
        // GetGuildMarkPath's "./Custom/Download/Guild/<file>": a downloaded guild mark (none until it is in)
        if (Ms2.Ui.GuildMarks.FileOfPath(url) is { } mark) return Net.ProfileImageService.MarkTexture(mark);
        // GetWeddingProfileImagePath's "./Custom/Download/WeddingProfile/<file>": a downloaded wedding profile picture
        if (Ms2.Ui.WeddingProfiles.FileOfPath(url) is { } wed) return Net.ProfileImageService.WeddingTexture(wed);
        // BannerImages "./Custom/Download/Banner/<file>": a downloaded web banner (bounded cache, released on logout)
        if (Ms2.Ui.Shop.BannerImages.FileOfPath(url) is { } banner) return Net.BannerImageService.Texture(banner);
        // UgcProductIcons "./Custom/Download/Icon/<file>" and "./Custom/Download/Blueprint/<file>": downloaded market UGC icons
        if (Ms2.Ui.UgcProductIcons.FileOfPath(url, out int ugcIconKind) is { } ugcIcon)
            return Net.ProfileImageService.ProductIconTexture(ugcIconKind, ugcIcon);
        var p = Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ImageUrlPath(url);
        // the upload dialog's "./Custom/Thumbnail/<title>.png" (Common.getImgUrl: "img://icon:" + the path)
        if (p.StartsWith("custom/", StringComparison.OrdinalIgnoreCase)) return Net.UgcFileService.TextureOfPath(p);
        return assets.ImageFile(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(p));
    }

    /// <summary>The Resource/Image entry of an image url or path; null for a downloaded or player made file ("./Custom/...").</summary>
    internal static string PackImage(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var p = Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ImageUrlPath(url);
        return p.StartsWith("custom/", StringComparison.OrdinalIgnoreCase) ? null : Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(p);
    }

    // ---- input ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the cursor is over the movie, as the game last sampled it. CUIService::FUN_141aec760 (uiservice.cpp:2896-2910)
    /// hit-tests the UI movie at the cursor when more than 50 ms have passed since the last test (MovieImpl::HitTest,
    /// HitTest_ShapesNoInvisible) and stores the result on the movie (GFxManager::FUN_1422aef20). The game's mouse handling
    /// returns early while it is set: CSceneStateGame::OnWndMessage for moves and double clicks (scenestategame.cpp:2034-2048)
    /// and CMouseController::OnMouseMessage for every mouse message (mousecontroller.cpp:336-344). The movies get every
    /// mouse message either way (GFxManager::HandleWindowMessage, gfxmanager.cpp:952-966).
    /// </summary>
    public bool MouseOverUi { get; private set; }
    ulong lastMouseTest;

    /// <summary>The view stopped being visible in the tree (itself, or a parent hidden).</summary>
    public event Action Hidden;

    /// <summary>GFxManager::FUN_1422aeed0(2): the UI movie's hit flag, here any view in the tree on the viewport that takes the
    /// mouse and had its shapes under the cursor at its last 50 ms sample (the client's dialogs are all in that one movie).
    /// While client-side Photo Mode is active, non-<see cref="AllowInPhotoMode"/> movies take no input and are skipped so they
    /// do not block right-click camera orbit or wheel zoom.</summary>
    public static bool AnyMouseOverUi(Viewport vp)
    {
        if (PhoneWindows.Covers) return true;       // the dark around a phone's window is the window's
        bool photoMode = Ms2.Ui.InputBlock.PhotoModeActive;
        foreach (var v in inTree)
            if (v.MouseOverUi && v.TakesMouse
                && Ms2.Ui.Hud.PhotoModeState.CountsAsMouseOverUi(photoMode, v.AllowInPhotoMode)
                && v.GetViewport() == vp) return true;
        return false;
    }

    /// <summary>The highest <see cref="Ms2.Ui.CommonDepth"/> layer of the movies whose shapes are at the point, tested there and not
    /// at the last mouse sample (a finger that lands gives no move before it); int.MaxValue for a movie with no dialog layer, -1
    /// when no movie is there.</summary>
    public static int TopLayerAt(Viewport vp, Vector2 at)
    {
        bool photoMode = Ms2.Ui.InputBlock.PhotoModeActive;
        int top = -1;
        foreach (var v in inTree)
        {
            if (!v.TakesMouse || !Ms2.Ui.Hud.PhotoModeState.CountsAsMouseOverUi(photoMode, v.AllowInPhotoMode) || v.GetViewport() != vp) continue;
            int layer = DialogOf(v) is { } d ? d.TouchLayer : int.MaxValue;
            if (layer > top && v.HitsShapesAt(at)) top = layer;
        }
        return top;
    }

    /// <summary>The movie a mouse at the point would reach, null for none; with <paramref name="from"/> only that one and those drawn
    /// over it.</summary>
    internal static As3View TopAt(Viewport vp, Vector2 at, As3View from = null)
    {
        bool photoMode = Ms2.Ui.InputBlock.PhotoModeActive;
        As3View top = null;
        foreach (var v in inTree)
        {
            if (!v.TakesMouse || !Ms2.Ui.Hud.PhotoModeState.CountsAsMouseOverUi(photoMode, v.AllowInPhotoMode) || v.GetViewport() != vp) continue;
            if (from != null && v != from && !v.DrawnOver(from)) continue;
            if ((top == null || v.DrawnOver(top)) && v.HitsShapesAt(at)) top = v;
        }
        return top;
    }

    internal Vector2 ToStage(Vector2 at) => StagePoint(at);

    /// <summary>Pixels of the viewport one unit of the movie takes.</summary>
    internal float PixelsPerUnit => GetGlobalTransformWithCanvas().X.Length();

    /// <summary>Wheel steps at a point from a finger that moves a list: one step is one row there, whatever the wheel's own speed is
    /// set to. The mouse does not stay: nothing lights up under a list that moves.</summary>
    internal void FingerWheel(Vector2 at, int steps)
    {
        if (!TakesMouse || Blocked?.Invoke() == true) return;
        var p = StagePoint(at);
        mouseGate.CoveredRetested = false;
        Player.MouseMove(p.X, p.Y);
        for (int i = Math.Abs(steps); i > 0 && Player != null; i--) Player.Wheel(Math.Sign(steps));
        if (Player == null) return;
        mouseGate.MarkCovered();
        Player.MouseMove(p.X, p.Y, covered: true);
    }

    static readonly List<As3View> beside = new();

    /// <summary>A press and release beside <paramref name="from"/>'s window, given to it and to the movies over it: an open list or
    /// popup menu closes on it. The movies under it get nothing.</summary>
    internal static void PressBeside(Viewport vp, Vector2 at, As3View from)
    {
        if (from == null || beside.Count > 0) return;
        foreach (var v in inTree)
            if (v.TakesMouse && v.GetViewport() == vp && (v == from || v.DrawnOver(from))) beside.Add(v);
        try
        {
            foreach (var v in beside)
            {
                if (!IsInstanceValid(v) || !v.TakesMouse || v.Blocked?.Invoke() == true) continue;
                var p = v.StagePoint(at);
                v.Player.MouseMove(p.X, p.Y);
                v.Player?.MouseButton(true);
                v.Player?.MouseButton(false);
                v.mouseGate.MarkCovered();
                v.Player?.MouseMove(p.X, p.Y, covered: true);
            }
        }
        finally { beside.Clear(); }
    }

    /// <summary>The dialog a movie belongs to: its parent, or above the control that cuts the movie off (<see cref="ClipRect"/>).</summary>
    static MovieDialog DialogOf(As3View v) => (v.ClipRect == null ? v.GetParent() : v.GetParent()?.GetParent()) as MovieDialog;

    /// <summary>How many windows are up in <paramref name="vp"/> (<see cref="Ms2.Ui.Touch.TouchRoute.IsWindow"/>): the touch
    /// controls let go of every finger when one opens. 0 B.</summary>
    public static int WindowsIn(Viewport vp)
    {
        int n = 0;
        foreach (var v in inTree)
            if (v.TakesMouse && DialogOf(v) is { } d && Ms2.Ui.Touch.TouchRoute.IsWindow(d.TouchLayer) && v.GetViewport() == vp) n++;
        return n;
    }

    /// <summary>Where the last finger left the mouse, in the viewport's points; null while the pointer itself is the mouse. A
    /// monitor's pointer does not follow a finger, and the movies ask again what lies under the mouse.</summary>
    internal static Vector2? FingerMouse;

    static ulong mouseFrame = ulong.MaxValue;
    static Viewport mouseViewport;
    static Vector2 mousePosition;

    /// <summary>The viewport's mouse position, asked once a process frame for all the views: the root viewport's
    /// GetMousePosition asks the display server for the pointer and the window's place (two round trips on X11), which
    /// every view's 50 ms sample made again in the same frame.</summary>
    static Vector2 MousePosition(Viewport vp)
    {
        if (FingerMouse is { } finger) return finger;
        ulong frame = Engine.GetProcessFrames();
        if (frame != mouseFrame || vp != mouseViewport) { mousePosition = vp.GetMousePosition(); mouseFrame = frame; mouseViewport = vp; }
        return mousePosition;
    }

    void SampleMouseOver()
    {
        // Fast pure-C# check for loading cover, photo mode, or modal block so open tooltips roll out on the first frame
        // without waiting for the 50 ms cadence or adding Godot interop calls on normal gameplay frames.
        bool fastSuppressed = windowUnfocused || Blocked?.Invoke() == true
            || SceneInputSuppressed();
        if (fastSuppressed)
        {
            MouseOverUi = false; hitResult = false; hitMarks = -1;
            if (IsInsideTree() && Player != null && mouseGate.TryBeginSuppressedRollOut(Player.MouseActivated, Player.Dragging))
            {
                ClearOwnLinkHover();
                retestMarks = Player.RT.DisplayMarks; retestOther = Player.RT.HitMarks; retestMoves = moves;
                Retests++;
                long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Player.ModifierKeys(Input.IsKeyPressed(Key.Shift), Input.IsKeyPressed(Key.Ctrl), Input.IsKeyPressed(Key.Alt));
                Player.MouseRetest(covered: true);
                RetestMs += System.Diagnostics.Stopwatch.GetElapsedTime(r0).TotalMilliseconds;
            }
            if (mouseGate.PressedButtons != 0) ReleaseHeldButtonsCovered();
            return;
        }
        ulong now = Time.GetTicksMsec();
        if (now - lastMouseTest <= 50) return;
        lastMouseTest = now;
        // a view leaving the tree (a scene change) has no viewport: no sample
        if (!IsInsideTree() || GetViewport() is not { } vp) { MouseOverUi = false; hitResult = false; hitMarks = -1; return; }
        if (!ViewShown())
        {
            MouseOverUi = false; hitResult = false; hitMarks = -1;
            if (Player != null && mouseGate.TryBeginSuppressedRollOut(Player.MouseActivated, Player.Dragging))
            {
                ClearOwnLinkHover();
                retestMarks = Player.RT.DisplayMarks; retestOther = Player.RT.HitMarks; retestMoves = moves;
                Retests++;
                long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Player.ModifierKeys(Input.IsKeyPressed(Key.Shift), Input.IsKeyPressed(Key.Ctrl), Input.IsKeyPressed(Key.Alt));
                Player.MouseRetest(covered: true);
                RetestMs += System.Diagnostics.Stopwatch.GetElapsedTime(r0).TotalMilliseconds;
            }
            return;
        }
        var mp = MousePosition(vp);
        bool inClip = InClip(mp);
        var p = StagePoint(mp);
        if (!inClip) { MouseOverUi = false; hitResult = false; hitMarks = -1; }
        else MouseOverUi = CachedHitShapes(p);
        // Flag_NeedMouseUpdate (set after each advanced frame, sfr_gfx_01i.cpp:4107): the mouse's top-most entity is found
        // again at its last position (a drag keeps its own). The answer can only differ when this movie's display objects
        // were marked (its runtime's DisplayMarks; the script-mask re-marks after other movies' marks are not counted), an
        // object's hit-test disable or a bitmap's size changed (HitMarks: the top-most search reads both), the view moved on
        // screen, or another movie's object came over the mouse or left it, so only then is it searched again.
        if (Player.Dragging || !Player.MouseActivated) return;
        bool covered = !inClip || CoveredAt(vp, mp);
        long seen = Player.RT.DisplayMarks, seenOther = Player.RT.HitMarks;
        bool wasCovered = mouseGate.CoveredRetested;
        if (seen == retestMarks && seenOther == retestOther && moves == retestMoves && covered == wasCovered) return;
        retestMarks = seen; retestOther = seenOther; retestMoves = moves; mouseGate.CoveredRetested = covered;
        // Sync Player.MouseX/Y from the current viewport cursor before un-covering so a cursor moved while hidden/covered
        // cannot pop up a ghost tooltip at stale coordinates (MovieImpl::ProcessInput, sfr_gfx_01i.cpp:3126-3141).
        if (!covered && wasCovered) { Player.MouseX = p.X; Player.MouseY = p.Y; }
        Retests++;
        long r1 = System.Diagnostics.Stopwatch.GetTimestamp();
        // the retest's mouseOut / rollOut and mouseOver / rollOver carry the keyboard state as it is now (GenerateMouseEvents
        // reads GetKeyModifiers when it runs, sfr_as3_17.cpp:7049), not the modifiers of this view's last mouse event
        Player.ModifierKeys(Input.IsKeyPressed(Key.Shift), Input.IsKeyPressed(Key.Ctrl), Input.IsKeyPressed(Key.Alt));
        Player.MouseRetest(covered);
        RetestMs += System.Diagnostics.Stopwatch.GetElapsedTime(r1).TotalMilliseconds;
    }

    // ---- the movies' one stage ---------------------------------------------------------------------------------------
    //
    // The client's dialogs are all in main.gfx's one stage (GFxMovieMain), so a dialog over another one takes the mouse
    // from it: the top-most entity is the upper dialog's object, and what the mouse was over below rolls out (the
    // TooltipManager's ROLL_OUT then destroys its tooltip). Here each movie has its own stage, so a view told that another
    // movie's object is over the mouse (Covered) gives its player no top-most entity there. The tooltip movie (no input,
    // its own movie in the client too) covers nothing.

    static readonly HashSet<As3View> inTree = new();

    /// <summary>A movie or a window drawn as one is there; the setup and the server list have none, only the engine's controls.</summary>
    public static bool AnyInTree => inTree.Count > 0;

    // the window's IME (Ms2.Ui.WindowIme): on while a shown view's focus is an input field the IME may write into, synced once a frame by one
    // view in the tree, with inline preedit (Ms2.Ui.ImeComposition) and OS candidate popup rect positioned under the caret
    static readonly Ms2.Ui.WindowIme ime = new(on => DisplayServer.WindowSetImeActive(on), DisplayServer.HasFeature(DisplayServer.Feature.Ime));
    static readonly Ms2.Ui.ImeComposition imeComp = new();
    static readonly Action<int, int> SetImePos = (x, y) => DisplayServer.WindowSetImePosition(new Vector2I(x, y));
    static readonly Action<int, int, int, int> SetImeRect = (x, y, w, h) => DisplayServer.WindowSetImeRect(new Rect2I(x, y, w, h));
    static As3View imeOwner;
    static AsTextField imeField;
    static readonly Func<bool> Typing = () => UiFocus.IsTyping;
    static MouseButtonMask imeButtons;                      // the mouse buttons down at the last sync

    /// <summary>True while an uncommitted OS IME composition string is active in a focused AS3 text field
    /// (GFxManager::UpdateJapaneseImeComposition, uiswfentitymanager.cpp:301, :317).</summary>
    public static bool ImeComposing => imeComp.Active && imeField != null;

    /// <summary>What the player composes in <paramref name="tf"/>, or null.</summary>
    internal static Ms2.Ui.ImeComposition CompositionOf(AsTextField tf) => imeComp.Active && ReferenceEquals(tf, imeField) ? imeComp : null;

    /// <summary>The caret of a field a window draws itself, in <paramref name="on"/>'s units: the input method's window goes there.</summary>
    internal static void CaretShown(AsTextField tf, CanvasItem on, Rect2 box)
    {
        if (!ReferenceEquals(tf, imeField) || !on.IsInsideTree()) return;
        var xf = on.GetViewport().GetFinalTransform() * on.GetGlobalTransformWithCanvas();
        SyncImeRect(xf * box);
    }

    static void SyncImeRect(Rect2 caret)
    {
        var win = DisplayServer.WindowGetSize();
        var (x, y, w, h) = Ms2.Ui.ImeComposition.ClampImeRect(caret.Position.X, caret.Position.Y, caret.Size.X, caret.Size.Y, win.X, win.Y);
        ime.SyncRect(x, y, w, h, SetImePos, SetImeRect);
    }

    /// <summary>What is being composed in <paramref name="field"/> becomes its text now: a button that uses the text was pressed.</summary>
    internal static void FinishComposition(Ms2.Ui.Hud.NativeTextField field)
    {
        if (ReferenceEquals(field.Field, imeField) && field.Finish(imeComp)) ime.Drop();
    }

    static void ClearActiveIme()
    {
        if (imeField?.Tag is Entry e)
        {
            if (e.Content is FieldText ft && IsInstanceValid(ft)) ft.ClearIme();
            else if (e.Content is FieldNode fn && IsInstanceValid(fn)) fn.ClearIme();
        }
        imeComp.Clear();
        imeField = null;
    }

    static void SyncIme()
    {
        imeComp.Tick();
        var b = Input.GetMouseButtonMask();
        bool pressed = (b & ~imeButtons) != 0;
        imeButtons = b;
        var active = FocusedImeField();
        if (!ReferenceEquals(active, imeField))
        {
            ClearActiveIme();
            imeField = active;
        }
        ime.Sync(active != null, Typing, pressed);
    }

    /// <summary>The focused input field that takes the window's IME (no password or IME-disabled field), or null.</summary>
    static AsTextField FocusedImeField()
    {
        if (UiFocus.IsTyping) return null;
        foreach (var v in inTree)
            if (v.Player?.Focus is AsTextField tf && Ms2.Ui.WindowIme.WantsIme(tf) && v.TakesKeys?.Invoke() != false
                && v.IsVisibleInTree() && v.IsProcessingUnhandledInput())
                return tf;
        return null;
    }

    /// <summary>Whether a shown view that takes keys has an input field focused (a C# test first: the engine is asked
    /// only about such a view).</summary>
    static bool InputFieldFocused => FocusedInputField(out _) != null;

    /// <summary>
    /// The focused editable AS3 <see cref="AsTextField"/> across all visible key-taking views (including password fields),
    /// or null when none is focused. 0 B.
    /// </summary>
    internal static AsTextField FocusedInputField(out As3View ownerView)
    {
        foreach (var v in inTree)
            if (Ms2.Ui.WindowIme.TakesText(v.Player?.Focus) && v.TakesKeys?.Invoke() != false
                && v.IsVisibleInTree() && v.IsProcessingUnhandledInput())
            {
                ownerView = v;
                return (AsTextField)v.Player.Focus;
            }
        ownerView = null;
        return null;
    }

    /// <summary>Viewport-space bounding rectangle of <paramref name="tf"/> (for virtual keyboard placement on focus).</summary>
    internal Rect2 FieldScreenRect(AsTextField tf)
    {
        if (tf == null || !IsInsideTree()) return default;
        var b = tf.GetBounds(null);
        var xf = GetGlobalTransformWithCanvas();
        var tl = xf * new Vector2((float)b.X, (float)b.Y);
        var br = xf * new Vector2((float)(b.X + b.W), (float)(b.Y + b.H));
        return new Rect2(tl, (br - tl).Abs());
    }

    static readonly List<As3View> focusLosers = new();

    /// <summary>Views with the same group are one window to the player (a phone's chat, whose pages each have their own typed line): a
    /// press on one leaves the focus of the others. Null: the view stands alone.</summary>
    public object FocusGroup;

    /// <summary>
    /// The one stage's one focus for a left press this view took: in the client the press moves main.gfx's focus to the
    /// top-most entity, the old focus wherever it is getting the mouseFocusChange first (MovieImpl's mouse handling,
    /// sfr_gfx_01i.cpp:3673; QueueSetFocusTo, :2672). The views under this one never see the press, so their focus goes
    /// here (the views over it saw the press on nothing of theirs, which cleared theirs).
    /// </summary>
    void ClearOtherFocus()
    {
        foreach (var v in inTree)
            if (v != this && v.Player?.Focus != null && (FocusGroup == null || v.FocusGroup != FocusGroup)) focusLosers.Add(v);
        // the change events may close a dialog (a view leaving the tree), so the list is walked after the set
        foreach (var v in focusLosers)
            if (IsInstanceValid(v) && v.Player != null) v.Player.SetFocus(null, "mouse");
        focusLosers.Clear();
    }

    void ClearOwnLinkHover()
    {
        if (Player != null) Ms2.Ui.CursorDelegate.ClearLinkHover(onlyPlayer: Player);
    }

    bool retired;

    /// <summary>
    /// The view's nodes as its entries know them, without walking the tree: the view, each entry's holder and mask node,
    /// and its content with the content's nodes (a text field's clip, label and face as the field knows them, a shape's
    /// bitmap sprites). The release queue paces the view's free by it (<see cref="SpreadFree.Add"/>).
    /// </summary>
    internal int NodeCount()
    {
        if (Rs) return RsNodeCount();
        int n = 1 + byNode.Count;
        foreach (var e in entries)
            if (e.Content != null && IsInstanceValid(e.Content))
                n += e.Content switch
                {
                    FieldText ft => ft.NodeCount(),
                    FieldNode fn => fn.NodeCount(),
                    TextNode tn => tn.NodeCount(),
                    var c => 1 + c.GetChildCount(),   // a shape's bitmap sprites, a bitmap
                };
        return n;
    }

    /// <summary>
    /// The view's dialog was released (<see cref="MovieDialog.QueueFree"/>): it leaves the views in the tree now (the mouse,
    /// focus and IME walks), as it would on its exit, and no longer advances, syncs or takes input, while its nodes are
    /// freed over the next frames.
    /// </summary>
    internal void Retire()
    {
        if (retired) return;
        retired = true;
        SetProcess(false);
        SetProcessInput(false);
        SetProcessUnhandledInput(false);
        if (IsInsideTree()) LeaveTree();
    }

    /// <summary>True once its dialog was released (<see cref="Retire"/>): its nodes may still be in the tree and visible in
    /// it, but the dialog's canvas item no longer draws them, so nothing of it is on screen.</summary>
    internal bool Retired => retired;

    /// <summary>
    /// The view was hidden: the mouse leaves it (the AS rollOut of what it was over), its link hover and held text layout
    /// go, and the tooltips it opened close (<see cref="Hidden"/>).
    /// </summary>
    void HiddenNow()
    {
        MouseOverUi = false; hitResult = false; hitMarks = -1;
        ClearOwnLinkHover();
        if (IsInsideTree() && Player != null && mouseGate.TryBeginSuppressedRollOut(Player.MouseActivated, Player.Dragging, force: true))
        {
            retestMarks = Player.RT.DisplayMarks; retestOther = Player.RT.HitMarks; retestMoves = moves;
            Player.MouseRetest(covered: true);
        }
        // a hidden view holds no text: the held layers lay out once at the scale they have when it shows again
        if (scaleHeld.Count > 0 || scaleDeferred.Count > 0) ReleaseScale();
        Hidden?.Invoke();
    }

    /// <summary>
    /// Its released dialog stopped drawing it on the server alone (<see cref="MovieDialog.QueueFree"/>), without the
    /// node visibility walk: the view runs what its visibility notification ran when it was on screen until then.
    /// </summary>
    internal void HideReleased(bool wasShown)
    {
        if (wasShown) HiddenNow();
    }

    void LeaveTree()
    {
        inTree.Remove(this);
        canvasLayer = null;
        layerFrame = ulong.MaxValue;
        MouseOverUi = false;
        hitResult = false;
        hitMarks = -1;
        windowUnfocused = false;
        ClearOwnLinkHover();
        ReleaseHeldButtonsCovered();
        mouseGate.Reset();
        // a view out of the tree holds no text (its next sync after a re-entry is a full one)
        scaleHeld.Clear();
        scaleDeferred.Clear();
        if (imeOwner != this) return;
        imeOwner = null;
        foreach (var v in inTree) { imeOwner = v; break; }
        if (imeOwner == null) { ClearActiveIme(); ime.Sync(false, Typing); }      // the last view goes: its field's IME with it
    }

    long moves;                                             // the syncs that found the view moved on screen (a deep sync)
    long retestMarks = -1, retestOther, retestMoves;        // DisplayMarks, HitMarks and moves at the last retest
    Vector2 hitPoint;                                       // the stage point, DisplayMarks, HitMarks and moves at the last
    long hitMarks = -1, hitOther, hitMoves;                 // mouse-over shape test (hitMarks -1: none to reuse), and the
    bool hitResult;                                         // cached shape hit answer at hitPoint (immediate occlusion & 50 ms sample)
    Ms2.Avm2.Runtime hitRuntime;                            // runtime they were read from
    /// <summary>The mouse retests all movie views made since the start, and the milliseconds they took (frame-time runs).</summary>
    public static long Retests;
    public static double RetestMs;
    /// <summary>The mouse-over shape tests (Player.HitTestShapes) all movie views made since the start, and the milliseconds
    /// they took (frame-time runs).</summary>
    public static long HitTests;
    public static double HitMs;
    Ms2.Ui.ViewMouseGate mouseGate;                         // held-button and covered/hidden rollout state (0 B)
    bool windowUnfocused;                                   // true between FocusOut and FocusIn so 50 ms sampling cannot re-hover
    CanvasLayer canvasLayer;                                // cached enclosing CanvasLayer (refreshed on EnterTree/Parented/LeaveTree)
    ulong layerFrame = ulong.MaxValue;                      // process frame cachedLayer was last read
    int cachedLayer;                                        // cached CanvasLayer.Layer for O(1) pure-C# layer comparison

    int CachedCanvasLayer(ulong frame)
    {
        if (frame != layerFrame)
        {
            layerFrame = frame;
            cachedLayer = canvasLayer != null && IsInstanceValid(canvasLayer) ? canvasLayer.Layer : 0;
        }
        return cachedLayer;
    }

    /// <summary>Whether this view is drawn: not retired (its released dialog's canvas item is hidden on the server, which
    /// the node chain does not show), in the tree, visible in its CanvasItem chain, and its enclosing CanvasLayer (if any)
    /// is visible. The layer test is a cheap early-out; IsVisibleInTree() already follows a hidden CanvasLayer.</summary>
    bool ViewShown() => !retired && IsInsideTree() && IsVisibleInTree() && (canvasLayer == null || !IsInstanceValid(canvasLayer) || canvasLayer.Visible);

    /// <summary>Whether this view sits under the current scene while a field-move loading screen (not for a view
    /// <see cref="OverLoadingCover"/>), Photo Mode, a scene already left (<see cref="Ms2.Ui.InputBlock.SceneLeaving"/>) or a lost
    /// connection (<see cref="LiveWhileHeld"/> decides there when set) suppresses scene input. No scene lookup in normal play.</summary>
    bool SceneInputSuppressed()
    {
        bool held = Ms2.Ui.InputBlock.ConnectionHeld();
        if (held && LiveWhileHeld is { } live)
        {
            if (!live()) return true;
            held = false;
        }
        return (held || Ms2.Ui.InputBlock.SceneLeaving() || (Ms2.Ui.FieldMoveCover.Up && !OverLoadingCover) || (Ms2.Ui.InputBlock.PhotoModeActive && !AllowInPhotoMode)) && UnderCurrentScene();
    }

    bool UnderCurrentScene() =>
        IsInsideTree() && GetTree().CurrentScene is { } scene && scene.IsAncestorOf(this);

    /// <summary>Whether the view takes the mouse: in the tree, shown, its input on, and not scene-suppressed.</summary>
    bool TakesMouse => Player != null && ViewShown() && IsProcessingUnhandledInput() && !SceneInputSuppressed();

    /// <summary>Whether this view is drawn over the other: a higher canvas layer, or on the same one later in the tree.</summary>
    bool DrawnOver(As3View other)
    {
        ulong f = Engine.GetProcessFrames();
        int a = CachedCanvasLayer(f), b = other.CachedCanvasLayer(f);
        return a != b ? a > b : IsGreaterThan(other);
    }

    /// <summary>The view drawn over the others among those that take the mouse and whose movie <paramref name="pick"/>
    /// accepts, or null (the screen reader's window). No allocation.</summary>
    internal static As3View TopTaking(System.Func<FlashPlayer, bool> pick)
    {
        As3View top = null;
        foreach (var v in inTree)
            if (v.TakesMouse && pick(v.Player) && (top == null || v.DrawnOver(top))) top = v;
        return top;
    }

    /// <summary>Whether another view drawn over this one has its shapes under <paramref name="mp"/> at its latest cached
    /// shape test (O(1) cache hit when unchanged, 0 B alloc). When <paramref name="higherLayerOnly"/> is true (used in
    /// _UnhandledInput where Godot already dispatches same-layer views in reverse tree order), skips all views with
    /// layer &lt;= this view's layer using cached layer integers before any Godot interop call.</summary>
    bool CoveredAt(Viewport vp, Vector2 mp, bool higherLayerOnly = false)
    {
        ulong f = Engine.GetProcessFrames();
        int myLayer = CachedCanvasLayer(f);
        foreach (var v in inTree)
        {
            if (v == this) continue;
            int vLayer = v.CachedCanvasLayer(f);
            if (higherLayerOnly) { if (vLayer <= myLayer) continue; }
            else if (vLayer < myLayer) continue;
            if (!v.TakesMouse || v.GetViewport() != vp) continue;
            if (!higherLayerOnly && vLayer == myLayer && !v.IsGreaterThan(this)) continue;
            if (v.InClip(mp) && v.CachedHitShapes(v.StagePoint(mp))) return true;
        }
        return false;
    }

    static int FlashButtonIndex(MouseButton button) => button switch
    {
        MouseButton.Left => FlashPlayer.LeftButton,
        MouseButton.Right => FlashPlayer.RightButton,
        MouseButton.Middle => FlashPlayer.MiddleButton,
        _ => -1,
    };

    void DeliverCoveredRelease(int btnIdx, Vector2 stagePoint)
    {
        Player.MouseMove(stagePoint.X, stagePoint.Y, covered: true);
        Player.MouseButton(false, btnIdx, covered: true);
    }

    void ReleaseHeldButtonsCovered()
    {
        byte held = mouseGate.ClearHeldButtons(markCovered: true);
        if (held == 0 || Player == null) return;
        for (int b = 0; b <= 2; b++)
            if ((held & (1 << b)) != 0)
                Player.MouseButton(false, b, covered: true);
    }

    void ReleaseIfHeldCovered(InputEventMouseButton mb)
    {
        if (mouseGate.PressedButtons == 0 || Player == null) return;
        int btnIdx = FlashButtonIndex(mb.ButtonIndex);
        if (mouseGate.OnButton(btnIdx, false, shown: false, inClip: false, occluded: true) == Ms2.Ui.MouseButtonAction.DeliverCoveredRelease)
            DeliverCoveredRelease(btnIdx, StagePoint(mb.Position));
    }

    /// <summary>Cached shape hit test at a stage point (MovieImpl::HitTest, HitTest_ShapesNoInvisible): reuses the last
    /// answer while the stage point, DisplayMarks, HitMarks, view moves and runtime are unchanged (0 B/call).</summary>
    bool CachedHitShapes(Vector2 stagePoint)
    {
        var rt = Player.RT;
        long marks = rt.DisplayMarks, other = rt.HitMarks;
        if (stagePoint != hitPoint || marks != hitMarks || other != hitOther || moves != hitMoves || rt != hitRuntime)
        {
            hitPoint = stagePoint; hitMarks = marks; hitOther = other; hitMoves = moves; hitRuntime = rt;
            HitTests++;
            long h0 = System.Diagnostics.Stopwatch.GetTimestamp();
            hitResult = Player.HitTestShapes(stagePoint.X, stagePoint.Y);
            HitMs += System.Diagnostics.Stopwatch.GetElapsedTime(h0).TotalMilliseconds;
        }
        return hitResult;
    }

    /// <summary>A mouse move this view takes (its shapes are under the mouse): the views it is drawn over do not see the
    /// event, so they get it covered, with its Shift, Control and Alt keys (the client's movie has one keyboard state, which every
    /// mouse event reads, sfr_as3_17.cpp:7049).</summary>
    void CoverBelow(InputEventMouseMotion mm)
    {
        var vp = GetViewport();
        foreach (var v in inTree)
            if (v != this && v.TakesMouse && v.GetViewport() == vp && DrawnOver(v) && !v.Player.Dragging && !v.Player.TextMouseCaptured)
            {
                var p = v.StagePoint(mm.Position);
                v.mouseGate.MarkCovered();
                v.Player.ModifierKeys(mm.ShiftPressed, mm.CtrlPressed, mm.AltPressed);
                v.Player.MouseMove(p.X, p.Y, covered: true);
            }
    }

    /// <summary>Optional viewport-pixel clip rect when the movie is confined to an ultrawide HUD safe-zone; null means full viewport.</summary>
    public Rect2? ClipRect;

    bool InClip(Vector2 viewport) => ClipRect is not { } r || r.HasPoint(viewport);

    /// <summary>A viewport point in stage units (through the canvas layer the view is drawn in).</summary>
    /// <summary>Whether a viewport point is over this movie's shapes (MovieImpl::HitTest, HitTest_ShapesNoInvisible), tested at the
    /// point itself, not at the last 50 ms sample of <see cref="MouseOverUi"/>.</summary>
    public bool HitsShapesAt(Vector2 viewport)
    {
        if (!ViewShown() || !InClip(viewport)) { hitResult = false; hitMarks = -1; return false; }
        return CachedHitShapes(StagePoint(viewport));
    }

    Vector2 StagePoint(Vector2 viewport) => GetGlobalTransformWithCanvas().AffineInverse() * viewport;

    /// <summary>The mouse in stage units, (NaN, NaN) out of the tree.</summary>
    public (double X, double Y) StageMouse()
    {
        if (!IsInsideTree() || GetViewport() is not { } vp) return (double.NaN, double.NaN);
        var p = StagePoint(FingerMouse ?? vp.GetMousePosition());
        return (p.X, p.Y);
    }

    /// <summary>
    /// While this movie drags a sprite (DragManager's startDrag) it gets the mouse before any other movie: the client's
    /// movies share one stage, so the drag follows the mouse over other dialogs and the release ends it
    /// (DragManager.handleEndDragEvent on the stage's MOUSE_UP) wherever it happens. A text field's editor that took the
    /// mouse capture with a press (EditorKit::OnMouseDown) gets the moves and the release the same way, so a drag selection
    /// goes on outside the field and its movie.
    /// </summary>
    public override void _Input(InputEvent ev)
    {
        // no capture for a hidden view, a drag sprite or a captured field that left the stage
        if (Player == null || !ViewShown()) return;
        if (!(Player.Dragging && Player.DraggedSprite is { OnStage: true }) && !(Player.TextMouseCaptured && Player.TextCapture.OnStage)) return;
        // the dispatch can change the scene and take this view out of the tree: the viewport is taken before it
        var vp = GetViewport();
        if (ev is InputEventMouse me) Player.ModifierKeys(me.ShiftPressed, me.CtrlPressed, me.AltPressed);
        switch (ev)
        {
            // the button came up where this window did not see it (focus lost: Godot releases the pressed buttons, or another
            // window): the release, here
            case InputEventMouseMotion mm when !Input.IsMouseButtonPressed(MouseButton.Left):
            {
                var p = StagePoint(mm.Position);
                mouseGate.ClearButton(FlashPlayer.LeftButton);
                Player.MouseMove(p.X, p.Y);
                Player.MouseButton(false);
                break;
            }
            case InputEventMouseMotion mm:
            {
                var p = StagePoint(mm.Position);
                Player.MouseMove(p.X, p.Y);
                break;
            }
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } mb:
            {
                var p = StagePoint(mb.Position);
                mouseGate.ClearButton(FlashPlayer.LeftButton);
                Player.MouseMove(p.X, p.Y);
                Player.MouseButton(false);
                break;
            }
            default: return;
        }
        if (IsInstanceValid(vp)) vp.SetInputAsHandled();
    }

    /// <summary>When set and false, keys pass this movie by to the views under it (the idle message box,
    /// <see cref="MessageBoxLayer"/>); null takes them always.</summary>
    public Func<bool> TakesKeys;

    /// <summary>When set and true, a modal dialog stands over this movie (UIModalDialog, uimodaldialog.cpp:32): it takes no mouse or key,
    /// and the mouse does not go on to the game either.</summary>
    public Func<bool> Blocked;

    /// <summary>When set and true, this movie stays interactive during client-side Photo Mode (the retail Photo Studio
    /// menu 0x4f8f and Free Camera Help 0x4f3e); every other scene movie ignores input while Photo Mode is active.</summary>
    public bool AllowInPhotoMode;

    /// <summary>While the connection is being taken up again (<see cref="Ms2.Ui.InputBlock.ConnectionHeld"/>): whether this movie
    /// takes input. Null is the common rule, off under the current scene and on elsewhere; the reconnect notice stays on for its
    /// Cancel, the message box waits unless it is the window's close box.</summary>
    public Func<bool> LiveWhileHeld;

    /// <summary>When set, this movie is drawn over the loading cover (<see cref="UiCanvasOrder.OverLoadingCover"/>) and takes
    /// input while it is up: the reconnect notice.</summary>
    public bool OverLoadingCover;

    public override void _UnhandledInput(InputEvent ev)
    {
        if (Blocked?.Invoke() == true)
        {
            if (ev is InputEventMouseButton { Pressed: false } bmb) ReleaseIfHeldCovered(bmb);
            if (ev is InputEventMouse && GetViewport() is { } bv) bv.SetInputAsHandled();
            return;
        }
        // under a field move's loading screen, client-only Photo Mode or a lost connection the scene's movies take no mouse or key input
        // (except the retail Photo Studio menu / Free Camera Help overlay); root layers (message box, tooltip) still do
        if (SceneInputSuppressed())
        {
            if (ev is InputEventMouseButton { Pressed: false } smb) ReleaseIfHeldCovered(smb);
            return;
        }
        // the dispatch (AS3 -> controller -> scene change) can take this view out of the tree: the viewport is taken before it
        var vp = GetViewport();
        // the mouse event's Shift, Control and Alt keys, which the movie's own key events may not have seen
        if (ev is InputEventMouse me) Player.ModifierKeys(me.ShiftPressed, me.CtrlPressed, me.AltPressed);
        switch (ev)
        {
            case InputEventMouseMotion mm:
            {
                bool shown = ViewShown();
                if (!shown) { hitResult = false; hitMarks = -1; return; }
                long m0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var p = StagePoint(mm.Position);
                var action = mouseGate.OnMotion(shown, InClip(mm.Position), CoveredAt(vp, mm.Position, higherLayerOnly: true));
                if (action == Ms2.Ui.MouseMotionAction.MoveCovered)
                {
                    Player.MouseMove(p.X, p.Y, covered: true);
                    MouseMs += System.Diagnostics.Stopwatch.GetElapsedTime(m0).TotalMilliseconds;
                    return;
                }
                // Inter-dialog occlusion inside main.gfx is immediate on every WM_MOUSEMOVE; the 50 ms MouseOverUi cadence
                // (CUIService::FUN_141aec760, uiservice.cpp:2896-2910) only gates 3D world input (AnyMouseOverUi).
                bool over = CachedHitShapes(p);
                Player.MouseMove(p.X, p.Y);
                if (over) CoverBelow(mm);
                MouseMs += System.Diagnostics.Stopwatch.GetElapsedTime(m0).TotalMilliseconds;
                if (!over) return;
                break;
            }
            case InputEventMouseButton mb:
            {
                if (mb.Canceled && !mb.Pressed) { ReleaseIfHeldCovered(mb); return; }    // a lost finger: let go, no click
                bool shown = ViewShown();
                bool inClip = InClip(mb.Position);
                bool occluded = shown && inClip && CoveredAt(vp, mb.Position, higherLayerOnly: true);
                if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
                {
                    if (!mouseGate.AllowsWheel(shown, inClip, occluded)) return;
                    bool overWheel = HitsShapesAt(mb.Position);   // before the dispatch, which can take this view out of the tree
                    if (!overWheel)
                    {
                        // Stage-level wheel-to-close listeners (PopupMenu, ServerListDialog) expect wheel events outside
                        // their shapes to reach stage without consuming the wheel for views or the 3D camera below.
                        if (mb.Pressed && Player.Stage.hasEventListener("mouseWheel"))
                        {
                            var wp = StagePoint(mb.Position);
                            mouseGate.MarkCovered();
                            Player.MouseMove(wp.X, wp.Y, covered: true);
                            Player.WheelStage(mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1);
                        }
                        return;
                    }
                    if (!mb.Pressed) break;
                    var wp2 = StagePoint(mb.Position);
                    mouseGate.CoveredRetested = false;
                    Player.MouseMove(wp2.X, wp2.Y);
                    // GFxMovieEventHandler (gfxmovieeventhandler.cpp:190-199, 447-452), GFxMovieMain::vfunc_30
                    // (gfxmoviemain.cpp:240-245), InputEventsQueue::AddMouseWheel (sfr_gfx_06f.cpp:104): ±1 per notch
                    // in Classic mode, or Settings.UiScrollSpeed steps on scrollable UI controls (exempting map/camera zoom).
                    Ms2.Ui.UiScrollPolicy.DispatchWheel(Player, mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1, Settings.UiScrollSpeed);
                    break;
                }
                int btnIdx = FlashButtonIndex(mb.ButtonIndex);
                // Scaleform DisplayObjContainer::GetTopMostMouseEntity (sfr_gfx_06d.cpp:298-308) skips hidden containers on
                // every mouse message (press and release): ignore hidden/out-of-clip/occluded presses and unpressed releases,
                // and deliver mid-click releases with covered=true so held controls clear without hovering hidden widgets.
                var btnAction = mouseGate.OnButton(btnIdx, mb.Pressed, shown, inClip, occluded);
                if (btnAction == Ms2.Ui.MouseButtonAction.Ignore) return;
                if (btnAction == Ms2.Ui.MouseButtonAction.DeliverCoveredRelease)
                {
                    DeliverCoveredRelease(btnIdx, StagePoint(mb.Position));
                    return;
                }
                bool over = HitsShapesAt(mb.Position);   // before the dispatch, which can take this view out of the tree
                var p = StagePoint(mb.Position);
                Player.MouseMove(p.X, p.Y);
                Player.MouseButton(mb.Pressed, btnIdx);
                // `over`: whether the press is on this movie's shapes is asked at the press, not read from the 50 ms sample: the client's
                // dialogs are clips of one movie, whose hit test finds the entity under the press, so a press next to a dialog the cursor
                // left a moment ago reaches the dialog under it. Only the dialogs among themselves are decided here; what the game takes
                // is the sampled flag (MouseOverUi, AnyMouseOverUi) its own input handlers read, as CMouseController does
                // (MouseMove, the zoom and cube lift wheels), so a press the sample holds from the game is held although no view has shapes there.
                if (!over) return;   // the click goes on to the views below and the game
                if (mb.Pressed && mb.ButtonIndex == MouseButton.Left) ClearOtherFocus();
                break;
            }
            case InputEventKey k:
            {
                if (!ViewShown()) return;
                if (TakesKeys?.Invoke() == false) return;
                // the client's dialogs are clips of one movie (GFxManager's movie 2, which CUIService::IsTextFieldFocused asks,
                // uiservice.cpp:1368) with one focus, so a key goes to the focused text field wherever it is: a view
                // without one passes the key on while another view has one
                if (!Ms2.Ui.WindowIme.TakesText(Player.Focus) && InputFieldFocused) return;
                uint code = FlashKeyCode(k.Keycode);
                if (code == 0 && k.Unicode == 0) return;
                if (k.Pressed && k.Unicode is > 0 and <= char.MaxValue && imeComp.Repeats((char)k.Unicode)) break;
                Player.Key(code, k.Pressed ? (uint)k.Unicode : 0, k.Pressed, k.ShiftPressed, k.CtrlPressed, k.AltPressed);
                break;
            }
            default: return;
        }
        if (IsInstanceValid(vp)) vp.SetInputAsHandled();
    }

    /// <summary>Godot key → Flash keyCode (<see cref="FlashKeys"/>).</summary>
    public static uint FlashKeyCode(Key k) => FlashKeys.OfGodot((long)k);
}

/// <summary>
/// Clips its children to a Flash mask's shapes; the mask itself is not shown. Scaleform draws a mask's subtree into the
/// stencil with colour writes off (HAL::PushMask_BeginSubmit, MaskPrimitive::EmitToHAL, sfr_render_04f.cpp:721) and then
/// draws the masked content where the stencil reached the mask (HAL::EndMaskSubmit, sfr_d3d9_01e.cpp:367): the mask's
/// coverage counts, not its colour or alpha. So the node draws each shape's fill polygons opaque, without edge smoothing,
/// in the masked content's parent space.
/// </summary>
public partial class MaskShape : Node2D
{
    List<Vector2[]> polys = new();

    Rect2? box;

    public MaskShape() { ClipChildren = ClipChildrenMode.Only; }

    /// <summary>
    /// A mask that clips and draws into <paramref name="target"/>, a canvas item made without a node (As3View's server
    /// path): the node itself stays out of the tree and draws nothing. The item takes the same clip mode, clip rectangle
    /// and white polygons this node's own item takes.
    /// </summary>
    internal MaskShape(Rid target)
    {
        this.target = target;
        RenderingServer.CanvasItemSetCanvasGroupMode(target, RenderingServer.CanvasGroupMode.ClipOnly);
    }

    readonly Rid target;

    readonly List<Vector2[]> scratch = new(), spare = new(), ownPolys = new();

    /// <summary>The scale-9 contexts the mask's shapes are mapped through, one per object of the mask and of the grid sprites
    /// above it, kept while their values hold: a refresh with the same grids makes none.</summary>
    readonly Dictionary<AsDisplayObject, NineCtx> nines = new();

    /// <summary>
    /// <see cref="Set"/> with the mask's polygons built into this node's own scratch arrays: the per-frame check allocates
    /// nothing while the polygons are unchanged (arrays are reused by length; a changed set keeps its own arrays).
    /// </summary>
    public bool Refresh(AsDisplayObject mask, Mat toSpace)
    {
        scratch.Clear();
        Collect(mask, toSpace, scratch, true, spare, NineAbove(mask, nines), nines);
        if (!Same(scratch))
        {
            // the replaced polygons' arrays are the next frame's scratch, only when they are the mask's own: the arrays of a
            // list given to Set stay the caller's (neither that list nor its arrays are written to)
            if (polys == ownPolys) spare.AddRange(polys);
            // into the mask's own list: a moving mask allocates no list
            ownPolys.Clear();
            ownPolys.AddRange(scratch);
            scratch.Clear();
            return Apply(ownPolys);
        }
        spare.AddRange(scratch);
        scratch.Clear();
        // Unchanged polygons: the box clip is set again anyway. After a switch to full screen the item ends up unclipped with
        // no redraw and no Apply (the options dialog's scroll pane spilled over the HUD); two RenderingServer calls, no
        // allocation. STILL-OPEN: which Godot step drops it is not identified.
        if (box is { } b)
        {
            var ci = target.IsValid ? target : GetCanvasItem();
            RenderingServer.CanvasItemSetCustomRect(ci, true, b);
            RenderingServer.CanvasItemSetClip(ci, true);
        }
        return false;
    }

    bool Same(List<Vector2[]> p)
    {
        bool same = p.Count == polys.Count;
        for (int i = 0; same && i < p.Count; i++) same = p[i].AsSpan().SequenceEqual(polys[i]);
        return same;
    }

    static Vector2[] Arr(List<Vector2[]> spare, int n)
    {
        if (spare != null)
            for (int i = spare.Count - 1; i >= 0; i--)
                if (spare[i].Length == n) { var a = spare[i]; spare.RemoveAt(i); return a; }
        return new Vector2[n];
    }

    /// <summary>The mask's polygons this frame; redrawn only when they changed (then true).</summary>
    public bool Set(List<Vector2[]> p)
    {
        if (Same(p)) return false;
        return Apply(p);
    }

    bool Apply(List<Vector2[]> p)
    {
        polys = p;
        // A mask that is one axis-aligned rectangle clips with the canvas item's clip rectangle instead of clip_children:
        // Godot does not nest clip_children (an inner one draws its polygons as plain white shapes over the content), and
        // a list's row masks sit inside the list's own mask. The clip rectangle nests and covers the same pixels.
        box = p.Count == 1 ? AxisRect(p[0], BoxSlack) : null;
        if (target.IsValid)
        {
            // cleared first: a clear after the clip rectangle leaves the item unclipped (as a node's redraw does, _Draw)
            RenderingServer.CanvasItemClear(target);
            RenderingServer.CanvasItemSetCanvasGroupMode(target, box == null ? RenderingServer.CanvasGroupMode.ClipOnly : RenderingServer.CanvasGroupMode.Disabled);
            RenderingServer.CanvasItemSetCustomRect(target, box != null, box ?? default);
            RenderingServer.CanvasItemSetClip(target, box != null);
            if (box == null) EmitPolygons(target);
            return true;
        }
        ClipChildren = box == null ? ClipChildrenMode.Only : ClipChildrenMode.Disabled;
        var item = GetCanvasItem();
        RenderingServer.CanvasItemSetCustomRect(item, box != null, box ?? default);
        RenderingServer.CanvasItemSetClip(item, box != null);
        QueueRedraw();
        return true;
    }

    /// <summary>
    /// How far a mask's corner may sit off its box's edge and still count as on it, in the view's pixels. A mirrored mask
    /// scaled wide carries a skew of scale x sin(pi) from the scale setter's rotation (the exp bar's m_mask, set billions of
    /// pixels wide for a level 1 character holding 252,508,058 exp: its far corner 5.7e-7 px off the top edge). The polygon
    /// route then takes the mask as a clip group, whose rectangle Godot holds as Rect2i: past 2^31 px it printed "Rect2i size
    /// is negative" every frame. The box route intersects the clip rectangle with the screen first and rounds it to whole
    /// pixels, so a sixty-fourth of a pixel covers the same pixels (tests/exp_bar_mask.tscn).
    /// </summary>
    internal const float BoxSlack = 1f / 64;

    /// <summary>The rectangle a polygon outlines when it is one axis-aligned rectangle (a closing point allowed), else null;
    /// with <paramref name="slack"/>, coordinates that close together count as equal.</summary>
    internal static Rect2? AxisRect(Vector2[] poly, float slack = 0)
    {
        bool Eq(float a, float b) => a == b || Math.Abs(a - b) <= slack;
        int n = poly.Length;
        if (n == 5 && Eq(poly[4].X, poly[0].X) && Eq(poly[4].Y, poly[0].Y)) n = 4;
        if (n != 4) return null;
        // four different points: with a point repeated (an out-and-back spur, (0,0) (10,0) (10,10) (10,0)) every corner and
        // edge test below passes, yet the outline has no area and the polygon route draws nothing
        for (int i = 0; i < 3; i++) for (int j = i + 1; j < 4; j++) if (Eq(poly[i].X, poly[j].X) && Eq(poly[i].Y, poly[j].Y)) return null;
        float x0 = Math.Min(Math.Min(poly[0].X, poly[1].X), Math.Min(poly[2].X, poly[3].X)), x1 = Math.Max(Math.Max(poly[0].X, poly[1].X), Math.Max(poly[2].X, poly[3].X));
        float y0 = Math.Min(Math.Min(poly[0].Y, poly[1].Y), Math.Min(poly[2].Y, poly[3].Y)), y1 = Math.Max(Math.Max(poly[0].Y, poly[1].Y), Math.Max(poly[2].Y, poly[3].Y));
        for (int i = 0; i < 4; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % 4];
            if (!Eq(a.X, x0) && !Eq(a.X, x1) || !Eq(a.Y, y0) && !Eq(a.Y, y1)) return null;   // every corner on the box's corners
            if (!Eq(a.X, b.X) && !Eq(a.Y, b.Y)) return null;                                // every edge horizontal or vertical
        }
        if (x1 <= x0 || y1 <= y0) return null;
        return new Rect2(x0, y0, x1 - x0, y1 - y0);
    }

    public override void _Draw()
    {
        if (box is { } b)
        {
            // Set again on every redraw: once the mask is hidden and shown (a relayout re-shows the options dialog), the
            // item's redraw leaves it unclipped and Apply does not run again for unchanged polygons (tests/mask_box_clip.tscn).
            RenderingServer.CanvasItemSetCustomRect(GetCanvasItem(), true, b);
            RenderingServer.CanvasItemSetClip(GetCanvasItem(), true);
            return;
        }
        EmitPolygons(GetCanvasItem());
    }

    static readonly Color[] white = { Colors.White };

    void EmitPolygons(Rid ci)
    {
        foreach (var poly in polys)
            if (poly.Length >= 3 && Geometry2D.TriangulatePolygon(poly).Length > 0) RenderingServer.CanvasItemAddPolygon(ci, poly, white);
    }

    /// <summary>
    /// The fill polygons of a mask object and its visible descendants, mapped by <paramref name="toSpace"/> (from the mask's
    /// parent space). Shapes give the layout's fill paths, Graphics the triangles of their visible fills; a shape whose
    /// fills are only bitmaps (the layout keeps no outline for those) and a text field give their bounds.
    /// </summary>
    public static List<Vector2[]> Polygons(AsDisplayObject mask, Mat toSpace)
    {
        var list = new List<Vector2[]>();
        var kept = new Dictionary<AsDisplayObject, NineCtx>();
        Collect(mask, toSpace, list, true, null, NineAbove(mask, kept), kept);
        return list;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonArray, double[]> points = new();

    /// <summary>A layout path's point list as numbers, read once per path.</summary>
    static double[] Points(JsonArray a) => points.GetValue(a, x => x.Select(v => (double)v).ToArray());

    /// <summary>
    /// The scale-9 context the children of <paramref name="o"/> are drawn through, the way SyncObject makes it: a container
    /// whose symbol has a grid and a scale other than 1 starts one (a grid at scale 1 maps nothing, but ends the outer grid's
    /// reach), any other container hands its parent's on with its own matrix chained in. <paramref name="outer"/> is the
    /// context of <paramref name="o"/>'s own space (null outside a grid). Contexts are kept per object.
    /// </summary>
    static NineCtx NineFor(AsDisplayObject o, NineCtx outer, Dictionary<AsDisplayObject, NineCtx> kept)
    {
        if (o is not AsContainer) return null;
        NineCtx made;
        if (o.Symbol?["scale9"] is JsonObject g9)
        {
            var m = o.Matrix;
            double sx = Math.Sqrt(m.A * m.A + m.B * m.B), sy = Math.Sqrt(m.C * m.C + m.D * m.D);
            if (Math.Abs(sx - 1) <= 1e-3 && Math.Abs(sy - 1) <= 1e-3) return null;
            // a collapsed axis has no grid to map through: the matrix itself flattens the shape to finite zero-area geometry
            // (sfr03fSetInverse sfr_render_03f.cpp:675 keeps a zero determinant off the divide), where the grid's division by the scale would give NaN
            if (sx <= 1e-6 || sy <= 1e-6) return null;
            Rect2 grid = UiBuilder.Rc(g9), bounds = UiBuilder.Rc(o.Symbol["bounds"]);
            kept.TryGetValue(o, out var k);
            made = k != null && k.Is(grid, bounds, (float)sx, (float)sy, Transform2D.Identity) ? k
                : new NineCtx { Grid = grid, Bounds = bounds, Sx = (float)sx, Sy = (float)sy, Chain = Transform2D.Identity };
        }
        else if (outer == null) return null;
        else
        {
            var ch = o.Matrix.Then(FromXf(outer.Chain.Value));
            if (Singular(ch)) return null;
            kept.TryGetValue(o, out var k);
            made = outer.With(Xf(ch), k);
        }
        kept[o] = made;
        return made;
    }

    /// <summary>The context of the space <paramref name="o"/> sits in: through the grid sprites above it, outermost first.</summary>
    static NineCtx NineAbove(AsDisplayObject o, Dictionary<AsDisplayObject, NineCtx> kept)
    {
        if (o.Parent == null) return null;
        NineCtx n = NineAbove(o.Parent, kept);
        return NineFor(o.Parent, n, kept);
    }

    static Transform2D Xf(Mat m) => new(new Vector2((float)m.A, (float)m.B), new Vector2((float)m.C, (float)m.D), new Vector2((float)m.Tx, (float)m.Ty));
    static Mat FromXf(Transform2D t) => new(t.X.X, t.X.Y, t.Y.X, t.Y.Y, t.Origin.X, t.Origin.Y);

    /// <summary>A chain that flattens the plane has no inverse to take a mapped point back through.</summary>
    static bool Singular(Mat m) => !(Math.Abs(m.A * m.D - m.B * m.C) > 1e-12);

    /// <summary>
    /// <paramref name="nine"/> is the grid context of <paramref name="o"/>'s own space (null outside a grid). Shapes under a
    /// grid sprite keep their matrices and only their meshes go through the grid (TreeShape::NodeData::updateCache
    /// sfr_render_03f.cpp:183, Scale9GridInfo::Transform sfr_render_05e.cpp:162): their outline points are mapped the same
    /// way, or a mask's rounded corner stretched with the pane (GitHub issue #156: the minimap's m_mask, a 15 px chamfer
    /// drawn 23 x 85).
    /// </summary>
    static void Collect(AsDisplayObject o, Mat parentToSpace, List<Vector2[]> list, bool root, List<Vector2[]> spare, NineCtx nine, Dictionary<AsDisplayObject, NineCtx> kept)
    {
        if (!root && !o.IsVisible) return;
        var m = o.Matrix.Then(parentToSpace);
        Vector2 P(double x, double y) { var (gx, gy) = m.Apply(x, y); return new Vector2((float)gx, (float)gy); }
        // the shape's own context: its matrix chained up to the grid sprite (null when the object is no shape or outside a grid)
        NineCtx sn = null;
        if (nine != null && o is AsShape or AsMorphShape && o.Symbol != null)
        {
            var ch = o.Matrix.Then(FromXf(nine.Chain.Value));
            if (!Singular(ch))
            {
                kept.TryGetValue(o, out var k);
                sn = nine.With(Xf(ch), k);
                kept[o] = sn;
            }
        }
        Vector2 Q(double x, double y)
        {
            if (sn == null) return P(x, y);
            var v = sn.MapPoint(new Vector2((float)x, (float)y));
            return P(v.X, v.Y);
        }
        Vector2[] Box(RectD r) { var b = Arr(spare, 4); b[0] = Q(r.X, r.Y); b[1] = Q(r.X + r.W, r.Y); b[2] = Q(r.X + r.W, r.Y + r.H); b[3] = Q(r.X, r.Y + r.H); return b; }
        // a runtime drawing's fills are not run through the grid (GraphicsNode draws them plain): its boxes and triangles both take the matrix only
        Vector2[] PlainBox(RectD r) { var b = Arr(spare, 4); b[0] = P(r.X, r.Y); b[1] = P(r.X + r.W, r.Y); b[2] = P(r.X + r.W, r.Y + r.H); b[3] = P(r.X, r.Y + r.H); return b; }
        bool drew = false;
        // a morph shape's outline at the timeline's ratio: each start point lerped to its paired end point
        // (MorphInterpolator::ReadEdge @0x14262c600, render/sfr_render_03d.cpp); GitHub issue #138: without it the house
        // mark's line mask had no outline while it grew and shrank
        double ratio = o is AsMorphShape mo ? mo.Ratio : 0;
        if (o.Symbol?["paths"] is JsonArray ps)
            for (int pi = 0; pi < ps.Count; pi++)   // by index: JsonArray's enumerator is a boxed object, every refresh
            {
                var p = ps[pi];
                if (p["pts"] is not JsonArray a || a.Count < 6) continue;
                var d = Points(a);
                var e = ratio != 0 && p["to"] is JsonArray ta && ta.Count == a.Count ? Points(ta) : null;
                var pts = Arr(spare, d.Length / 2);
                if (e == null) for (int i = 0; i < pts.Length; i++) pts[i] = Q(d[2 * i], d[2 * i + 1]);
                else
                    for (int i = 0; i < pts.Length; i++)
                        pts[i] = Q(d[2 * i] + (e[2 * i] - d[2 * i]) * ratio, d[2 * i + 1] + (e[2 * i + 1] - d[2 * i + 1]) * ratio);
                list.Add(pts);
                drew = true;
            }
        if (!drew && (o.Symbol?["bitmaps"] is JsonArray || o is AsTextField || o is AsStaticText))
        {
            var b = o.LocalBounds();
            if (!b.IsEmpty) list.Add(Box(b));
        }
        var g = o switch { AsSprite sp => sp.GraphicsOrNull, AsShape sh => sh.GraphicsOrNull, _ => null };
        if (g is { HasDrawing: true })
        {
            // the drawing's filled triangles; a fill of two triangles on one axis-aligned box stays a box (a clip rect)
            var mesh = g.Drawing.Mesh();
            var q = mesh.Points;
            foreach (var part in mesh.Parts)
            {
                if (part.Stroke || !part.Drawn) continue;
                if (part.Count == 6 && MeshBox(q, part.First) is { } r) { list.Add(PlainBox(r)); continue; }
                for (int t = part.First; t + 2 < part.First + part.Count; t += 3)
                {
                    var tri = Arr(spare, 3);
                    for (int i = 0; i < 3; i++) tri[i] = P(q[2 * (t + i)], q[2 * (t + i) + 1]);
                    list.Add(tri);
                }
            }
        }
        if (o is AsContainer c)
        {
            var kn = NineFor(o, nine, kept);
            foreach (var k in c.Children) Collect(k, m, list, false, spare, kn, kept);
        }
    }

    // six points (two triangles) that are the corners of one axis-aligned box with a size
    static RectD? MeshBox(float[] q, int first)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        for (int i = first; i < first + 6; i++)
        {
            x0 = Math.Min(x0, q[2 * i]); x1 = Math.Max(x1, q[2 * i]);
            y0 = Math.Min(y0, q[2 * i + 1]); y1 = Math.Max(y1, q[2 * i + 1]);
        }
        if (!(x1 > x0 && y1 > y0)) return null;
        for (int i = first; i < first + 6; i++)
            if (q[2 * i] != x0 && q[2 * i] != x1 || q[2 * i + 1] != y0 && q[2 * i + 1] != y1) return null;
        return new RectD(x0, y0, (double)x1 - x0, (double)y1 - y0);
    }
}

/// <summary>
/// A drawing made by ActionScript through flash.display.Graphics: its mesh (<see cref="Ms2.Avm2.Flash.Drawing.Mesh"/>),
/// fills as triangle arrays and strokes as polylines, in the client's layer order. The arrays are made when the drawing
/// changes and kept, so a static drawing is tessellated and copied once.
/// <para>A gradient fill samples the texture the client's renderer makes for it (GradientImage::Decode @0x1425e68e0,
/// clamped and filtered) at the fill's image matrix, and a bitmap fill samples its bitmap the same way (the renderer's
/// FillData for a complex fill, ShapeMeshProvider::GetFillData, sfr_render_03d.cpp:1420). A complex fill with neither
/// a gradient nor a bitmap draws nothing (the client would read a null image there).</para>
/// <para>Approximation (strokes): caps and joins are Godot's (butt ends, no miter); strokes do not take part in a mask. The client's
/// movies make four strokes in ActionScript, all 1 to 3 px wide (the storm's closed minimap ring and three lines of the matinee and
/// trigger-editor tools), so the end and corner shapes differ by under 2 px. A
/// gradient stroke takes the gradient's colour at each point, blended along the segment, not per pixel. The node
/// samples every texture with one mode, the first bitmap fill's (a gradient's clamp and filter otherwise), and a bitmap
/// in an atlas region does not repeat inside its region. No client movie draws a bitmap fill or a gradient stroke.</para>
/// </summary>
public partial class GraphicsNode : Node2D
{
    readonly AsGraphics g;
    readonly Func<AsBitmapData, (Texture2D Tex, Rect2 Uv)?> bitmaps;
    public GraphicsNode(AsGraphics g, Func<AsBitmapData, (Texture2D Tex, Rect2 Uv)?> bitmaps = null) { this.g = g; this.bitmaps = bitmaps; }
    /// <summary>MS2_PERF_SYNCCHECK: what the last draw drew (the sync check scene compares a view's history with a fresh build).</summary>
    public string DrawnKey { get; private set; }
    int drawn = -1;
    DrawingMesh built;
    Vector2[][] partPoints = Array.Empty<Vector2[]>();
    Color[][] partColors = Array.Empty<Color[]>();
    Vector2[][] partUvs = Array.Empty<Vector2[]>();
    Rid[] partTex = Array.Empty<Rid>();
    static readonly int[] noIndices = Array.Empty<int>();

    /// <summary>A gradient's decoded texture, its image and its texels (RGBA rows), kept while the drawing still uses the
    /// gradient; a redraw that changes a gradient decodes into a texture of the same size the last build no longer uses.</summary>
    sealed record GradientTex(ImageTexture Tex, Image Img, byte[] Texels, int W, int H);
    readonly GradientTextures<GradientTex> gradients = new();
    static readonly byte[] ramp = new byte[256 * 4];
    static readonly Action<GradientTex> dispose = t => { t.Tex.Dispose(); t.Img.Dispose(); };

    /// <summary>Queues a draw when the drawing changed since the last one.</summary>
    public void RedrawIfChanged() { if (g.Drawing.Version != drawn) QueueRedraw(); }

    static Color Argb(uint c) => new(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f, (c >> 24) / 255f);

    GradientTex Gradient(GradientData gd)
    {
        if (gradients.TryGet(gd, out var t)) return t;
        var (w, h) = gd.ImageSize;
        if (gradients.TakeFree(w, h, out t))
        {
            gd.Decode(t.Texels, ramp);
            t.Img.SetData(w, h, false, Image.Format.Rgba8, t.Texels);
            t.Tex.Update(t.Img);
        }
        else
        {
            var texels = new byte[w * h * 4];
            gd.Decode(texels, ramp);
            var img = Image.CreateFromData(w, h, false, Image.Format.Rgba8, texels);
            t = new GradientTex(ImageTexture.CreateFromImage(img), img, texels, w, h);
        }
        gradients.Add(gd, w, h, t);
        return t;
    }

    /// <summary>Out of the scene the gradient textures are freed; back in, the drawing is built again.</summary>
    public override void _ExitTree()
    {
        gradients.Clear(dispose);
        built = null;
        drawn = -1;
    }

    void Build(DrawingMesh mesh)
    {
        built = mesh;
        var parts = mesh.Parts;
        partPoints = new Vector2[parts.Length][];
        partColors = new Color[parts.Length][];
        partUvs = new Vector2[parts.Length][];
        partTex = new Rid[parts.Length];
        // the gradients drawn again keep their textures; the others' textures are free for the changed ones
        foreach (var part in parts)
            if (part.Fill?.Gradient is { } gd) gradients.Claim(gd);
        gradients.Release();
        bool moded = false;
        for (int p = 0; p < parts.Length; p++)
        {
            var part = parts[p];
            var pts = new Vector2[part.Count];
            for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(mesh.Points[2 * (part.First + i)], mesh.Points[2 * (part.First + i) + 1]);
            partPoints[p] = pts;
            if (part.Fill is { } fill)
            {
                BuildComplex(p, part, fill, ref moded);
                continue;
            }
            var col = Argb(part.Argb);
            if (part.Stroke) partColors[p] = new[] { col };
            else { var cs = new Color[pts.Length]; Array.Fill(cs, col); partColors[p] = cs; }
        }
        // the free textures no changed gradient took are dropped
        gradients.End(dispose);
        if (gradients.Count > 0 && !moded) { TextureFilter = TextureFilterEnum.Linear; TextureRepeat = TextureRepeatEnum.Disabled; }
    }

    /// <summary>A gradient or bitmap part: its texture and the image matrix at each point (the matrix takes twips).</summary>
    void BuildComplex(int p, DrawingMesh.Part part, ComplexFill fill, ref bool moded)
    {
        var pts = partPoints[p];
        var cs = new Color[pts.Length];
        if (fill.Gradient is { } gd)
        {
            var t = Gradient(gd);
            partTex[p] = t.Tex.GetRid();
            if (part.Stroke)
            {
                // the texel under each point (a linear gradient's texture is one row)
                for (int i = 0; i < pts.Length; i++)
                {
                    var (u, v) = fill.Apply(pts[i].X * 20, pts[i].Y * 20);
                    int x = Math.Clamp((int)MathF.Floor(u * t.W), 0, t.W - 1), y = Math.Clamp((int)MathF.Floor(v * t.H), 0, t.H - 1);
                    int o = (y * t.W + x) * 4;
                    cs[i] = new Color(t.Texels[o] / 255f, t.Texels[o + 1] / 255f, t.Texels[o + 2] / 255f, t.Texels[o + 3] / 255f);
                }
                partColors[p] = cs;
                return;
            }
            Uvs(p, fill, 1, 1, new Rect2(0, 0, 1, 1));
        }
        else if (fill.Image is { } bmp && !part.Stroke && bmp.width > 0 && bmp.height > 0 && bitmaps?.Invoke(bmp) is { } b)
        {
            partTex[p] = b.Tex.GetRid();
            Uvs(p, fill, 1f / bmp.width, 1f / bmp.height, b.Uv);
            if (!moded)
            {
                moded = true;
                TextureFilter = fill.Smooth ? TextureFilterEnum.Linear : TextureFilterEnum.Nearest;
                TextureRepeat = fill.Repeat ? TextureRepeatEnum.Enabled : TextureRepeatEnum.Disabled;
            }
        }
        else return;
        Array.Fill(cs, Colors.White);
        partColors[p] = cs;
    }

    void Uvs(int p, ComplexFill fill, float su, float sv, Rect2 uv)
    {
        var pts = partPoints[p];
        var uvs = new Vector2[pts.Length];
        for (int i = 0; i < pts.Length; i++)
        {
            var (u, v) = fill.Apply(pts[i].X * 20, pts[i].Y * 20);
            uvs[i] = new Vector2(uv.Position.X + u * su * uv.Size.X, uv.Position.Y + v * sv * uv.Size.Y);
        }
        partUvs[p] = uvs;
    }

    public override void _Draw()
    {
        var mesh = g.Drawing.Mesh();
        drawn = g.Drawing.Version;
        if (!ReferenceEquals(mesh, built)) Build(mesh);
        if (As3View.SyncCheck) DrawnKey = g.Drawing.Describe();
        var parts = mesh.Parts;
        for (int p = 0; p < parts.Length; p++)
        {
            var part = parts[p];
            if (!part.Drawn || partColors[p] == null) continue;
            if (part.Stroke)
            {
                // under a pixel the client draws a hairline
                if (partPoints[p].Length < 2) continue;
                float w = part.Width < 1 ? -1 : part.Width;
                if (part.Fill != null) DrawPolylineColors(partPoints[p], partColors[p], w);
                else DrawPolyline(partPoints[p], partColors[p][0], w);
            }
            else if (part.Fill != null)
                RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), noIndices, partPoints[p], partColors[p], partUvs[p], texture: partTex[p]);
            else RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), noIndices, partPoints[p], partColors[p]);
        }
    }
}

/// <summary>
/// A runtime text field: the lines the runtime laid out (English breaking, single-line captions shrunk to 80% then cut
/// with an ellipsis), in the game font of its format, aligned in its box. Drawn at the on-screen scale for crisp glyphs.
/// The glyphs are drawn by a face node under the field's <see cref="TextClip"/>: text that does not fit the box is cut at
/// its text rect.
/// </summary>
public partial class FieldNode : Node2D
{
    readonly AsTextField tf;
    readonly UiAssets assets;
    readonly string rootMovieKey;
    readonly TextClip clip = new();
    readonly Node2D face = new() { Name = "Face" };
    Ms2.Ui.ImeComposition imeComp;
    int imeVersion;

    public bool HasIme => imeVersion != 0;

    public void SetIme(Ms2.Ui.ImeComposition comp)
    {
        int cv = comp is { Active: true } ? comp.Version : 0;
        if (cv == imeVersion) return;
        imeComp = cv != 0 ? comp : null;
        imeVersion = cv;
        face.QueueRedraw();
    }

    public void ClearIme() => SetIme(null);

    public FieldNode(AsTextField tf, UiAssets assets, string rootMovieKey = null)
    {
        this.tf = tf; this.assets = assets; this.rootMovieKey = rootMovieKey;
        AddChild(clip);
        clip.Inner.AddChild(face);
        face.Draw += DrawFace;
    }

    public FieldNode() { }

    /// <summary>The field's nodes: itself, its clip, the clip's inner node and the face.</summary>
    internal int NodeCount() => 4;

    /// <summary>MS2_PERF_SYNCCHECK: what the last draw drew (the sync check scene compares a view's history with a fresh build).</summary>
    public string DrawnKey { get; private set; }

    /// <summary>A redraw of the field is its face's.</summary>
    // the face (under the clip) goes before the field when a release frees the dialog: a redraw queued before the release
    // then has no face to pass on to
    public override void _Draw() { if (IsInstanceValid(face)) face.QueueRedraw(); }

    void DrawFace()
    {
        var (fittedLines, fit) = tf.Fitted();
        // what an input method composes stands in the text where it will be typed, and the lines break around it
        int compStart = 0, compEnd = 0;
        var composed = imeComp is { Active: true }
            ? tf.LinesOf(imeComp.Compose(tf.DrawnText, tf.SelBegin, tf.SelEnd, out compStart, out compEnd, out _, out _, out _))
            : null;
        int count = composed?.Count ?? fittedLines.Count, replaced = composed != null ? tf.SelEnd - tf.SelBegin : 0;
        var box = tf.Box;
        var gs = GetGlobalTransform().Scale;
        float screen = Math.Max(0.01f, Math.Abs(gs.Y));
        int textPct = Settings.TextSize;
        float textScale = textPct > Ms2.Ui.Accessibility.TextSizePolicy.DefaultPercent && !tf.HasChosenSize
            ? Ms2.Ui.Accessibility.TextSizePolicy.ComputeScale(textPct, (float)tf.FontSize,
                (float)box.W, (float)box.H, assets.LineRatios(tf.FontClass).Height,
                tf.multiline, tf.wordWrap, tf.autoSizeMode != "none", tf.type == "input", tf.name, rootMovieKey ?? tf.Scope?.Key, count)
            : 1f;
        float size = (float)(tf.FontSize * fit) * textScale;
        // Scaleform's glyph cache rasterizes at the ramp size of the screen size (SnapFontSizeToRamp) and draws that raster
        // scaled to the exact screen size, as TextNode does: px is the raster size, k the raster's scale to field units
        int px = (int)TextNode.RampSize(size * screen);
        var font = assets.FontFor(tf.FontClass, false, 0, UiAssets.HalfSubpixel(px));
        float k = size / px;
        var col = tf.Format?.color is { } cv && !Rt.IsNullish(cv) ? Rt.ToUint32(cv) : 0u;
        var color = new Color(((col >> 16) & 255) / 255f, ((col >> 8) & 255) / 255f, (col & 255) / 255f);
        // lines advance by the line height plus the field's leading; the baseline is the font's ascent below the line top
        float lineH = (float)TextMeasure.LineHeight(tf.FontClass, size, tf.Leading);
        float ascent = assets.AscentRatio(tf.FontClass) * size;
        face.DrawSetTransform(Vector2.Zero, 0, new Vector2(k, k));
        float y = textScale > 1.001f ? (float)tf.FirstLineTop(count, textScale) : (float)tf.FirstLineTop(count), width = 0;
        bool coloured = tf.HasColours || (composed == null && selBegin != selEnd);
        // a field that is typed into shows its whole lines from the first shown one on (LineBuffer::IsLineVisible)
        int first = Math.Min(tf.FirstShownLine, count - 1), end = tf.type == "input" && tf.maxScrollV > 1 ? Math.Min(count, tf.bottomScrollV) : count;
        tf.WidthScale = tf.wordWrap ? 1 : textScale;
        double scrolled = tf.ScrolledX;
        for (int i = 0; i < count; i++)
        {
            string line = composed != null ? composed[i].Line : fittedLines[i];
            float w = TextWidths.Of(font, line, px) * k;
            width = Math.Max(width, w);
            if (i < first || i >= end) continue;
            float x = (float)(box.X + 2 + tf.AlignOffset(w) - scrolled);        // the align and the format's margins (AsTextField.AlignOffset)
            var at = new Vector2(x, y + (i - first) * lineH);
            if (coloured && (composed != null || i < tf.numLines))
                DrawColours(font, line, new Placed(composed != null ? composed[i].Start : tf.getLineOffset(i), compStart, compEnd, replaced), at, ascent, lineH, k, px, color);
            else face.DrawString(font, new Vector2(at.X, at.Y + ascent) / k, line, HorizontalAlignment.Left, -1, px, color);
        }
        face.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        if (As3View.SyncCheck) DrawnKey = $"{string.Join("\n", composed != null ? composed.ConvertAll(l => l.Line) : fittedLines)}|{first}|{scrolled}|{col:x}|{size}|{px}|{tf.Format?.align}|{tf.MarginLeft}|{tf.MarginRight}|{box}";
        // the text is as tall as its lines less the last one's leading (DocView::Format); an auto-sized field grows to it
        float textHeight = count * lineH - (float)tf.Leading;
        var field = new Rect2((float)box.X, (float)box.Y, (float)box.W, (float)box.H);
        bool on = tf.autoSizeMode == "none" && !TextClip.Fits(tf.type != "input", width, textHeight, field.Size);
        var rect = TextClip.TextRect(field);
        if (on != clip.ClipContents || (on && (clip.Position != rect.Position || clip.Size != rect.Size)))
            Callable.From(() => { if (GodotObject.IsInstanceValid(clip)) clip.Set(on, rect); }).CallDeferred();
    }

    int selBegin, selEnd;
    Color selBack;

    /// <summary>The characters shown as selected, over a box of the colour; none when both are the same.</summary>
    internal void SetSelection(int begin, int end, Color back)
    {
        if (begin == selBegin && end == selEnd && (begin == end || back == selBack)) return;
        (selBegin, selEnd, selBack) = (begin, end, back);
        face.QueueRedraw();
    }

    internal bool Selected(int index) => index >= selBegin && index < selEnd;

    /// <summary>Where a drawn line's characters are in the field's text: its first one's place in the drawn text, and the part of that
    /// text an input method composes over so many of the field's characters.</summary>
    readonly record struct Placed(int Start, int CompStart, int CompEnd, int Replaced)
    {
        /// <summary>The character's place in the field's text; -1 for a composed one, which is not in it yet.</summary>
        public int Of(int i) => (i += Start) < CompStart || CompEnd <= CompStart ? i : i < CompEnd ? -1 : i - (CompEnd - CompStart) + Replaced;
    }

    /// <summary>A line whose characters have colours of their own (html) or are selected. A composed text takes the place of the
    /// selection and has the field's colour, as its characters will.</summary>
    void DrawColours(Font font, string line, Placed place, Vector2 at, float ascent, float height, float k, int px, Color plain)
    {
        float Pen(int i) => i == 0 ? 0 : TextWidths.Of(font, line[..i], px) * k;
        bool Marked(int i) => place.CompEnd <= place.CompStart && Selected(place.Of(i));
        uint? Own(int i) => tf.ColorOf(place.Of(i));
        int first = 0, last = 0;
        if (place.CompEnd <= place.CompStart) (first, last) = (Math.Clamp(selBegin - place.Start, 0, line.Length), Math.Clamp(selEnd - place.Start, 0, line.Length));
        if (first < last) face.DrawRect(new Rect2(new Vector2(at.X + Pen(first), at.Y) / k, new Vector2(Pen(last) - Pen(first), height) / k), selBack);
        for (int from = 0; from < line.Length;)
        {
            var own = Own(from);
            bool selected = Marked(from);
            int to = from + 1;
            // a character of two halves (an emoji) is drawn in one
            while (to < line.Length && (char.IsLowSurrogate(line[to]) || (Own(to) == own && Marked(to) == selected))) to++;
            var color = selected ? As3View.SelectionText : own is { } c ? Color.Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c) : plain;
            face.DrawString(font, new Vector2(at.X + Pen(from), at.Y + ascent) / k, line[from..to], HorizontalAlignment.Left, -1, px, color);
            from = to;
        }
    }
}

/// <summary>
/// A text field of the movie's layout, drawn by the layout's text node (<see cref="TextNode"/>: Scaleform's line layout,
/// glyph-cache raster, html runs with their colours, sizes and underlines, drop shadows and glows) from the field's
/// current state: its box and text format as the ActionScript left them, its text or html text, and its filters (the ones
/// ActionScript set, else its timeline placement's). The node is built again when the format or the screen scale
/// changes, placed and sized again when the box changes (it keeps its text), and the text is set again when the text changes.
/// The first line starts where DocView::Format's vertical alignment puts it (<see cref="AsTextField.FirstLineTop"/>).
/// </summary>
public partial class FieldText : Node2D
{
    readonly AsTextField tf;
    readonly UiScope scope;
    readonly Pool pool;
    TextNode node;
    JsonObject builtDef;

    /// <summary>What the text node is built from, less its box.</summary>
    internal readonly record struct Look(object Font, object Size, object Color, object Align, object Leading, bool WordWrap, bool Multiline,
        int Sx, int Sy, string Filters, string AntiAlias, string AutoSize, string Type, string AutoSizeMode, double MarginLeft, double MarginRight,
        int FontRev, float TextScale);

    Look built;
    bool hasBuilt;
    RectD builtBox;

    /// <summary>The text node the field is drawn with, null until it is built.</summary>
    public TextNode Node => node;

    /// <summary>The field the text is drawn for.</summary>
    internal AsTextField Field => tf;

    /// <summary>The field's nodes: itself and its text node's (<see cref="TextNode.NodeCount"/>).</summary>
    internal int NodeCount() => 1 + (node != null && IsInstanceValid(node) && node.GetParent() == this ? node.NodeCount() : 0);

    /// <summary>Diagnostic summary of the field's box, flags and applied text scale (tests).</summary>
    internal string DebugScaleInfo() =>
        $"name='{tf.name}' box=({tf.Box.W:0.#}x{tf.Box.H:0.#}) ml={tf.multiline} ww={tf.wordWrap} auto={tf.autoSizeMode} type={tf.type} scale={built.TextScale:0.##} rev={built.FontRev}";

    /// <summary>The text node was built (a field made in a sync pass builds once it is in the tree).</summary>
    public bool Built => hasBuilt;
    int version = -1, imeVersion;

    public bool HasIme => imeVersion != 0;

    /// <summary>Applies or clears an inline OS IME preedit string on the rendered TextNode without mutating
    /// <see cref="AsTextField.Text"/>. Zero work when idle.</summary>
    public void SyncIme(Ms2.Ui.ImeComposition comp)
    {
        if (comp == null || !comp.Active) { if (imeVersion != 0) ClearIme(); return; }
        if (!hasBuilt || node == null) return;
        if (imeVersion == comp.Version && version == tf.TextVersion) return;
        imeVersion = comp.Version;
        version = tf.TextVersion;
        node.Text = comp.Compose(tf.DrawnText, tf.SelBegin, tf.SelEnd, out _, out _, out _, out _, out _);
        ApplyTextScale();
        node.RefreshClip();
    }

    /// <summary>Restores the committed text on <see cref="node"/> after IME composition ends or focus leaves.</summary>
    public void ClearIme()
    {
        if (imeVersion == 0) return;
        imeVersion = 0;
        if (!hasBuilt || node == null) return;
        version = tf.TextVersion;
        if (Ms2.Ui.FieldTextSource.Html(tf) is { } html) node.SetHtml(html);
        else node.Text = tf.DrawnText;
        ApplyTextScale();
        node.RefreshClip();
    }

    double shownX;

    void ApplyTextScale()
    {
        // TextFieldEx.setTextAutoSize(SHRINK / FIT): LineBuffer::Scale (sfr_render_04d.cpp:394) scales every line's offsets and
        // sizes and every glyph from the text rect's origin, keeping the lines' breaks. When global text size enlarges a
        // single-line fixed-box field, shrink horizontally if needed (never below 1 / TextScale, i.e. never below 1.0x original
        // size) so button and tab labels do not clip past their box.
        bool nativeAuto = tf.TextAutoSize is "shrink" or "fit";
        bool policyShrink = !nativeAuto && Ms2.Ui.Accessibility.TextSizePolicy.ShouldAutoShrink(
            built.TextScale, tf.multiline, tf.wordWrap, tf.autoSizeMode != "none", tf.type == "input", node.NumLines);
        string autoMode = nativeAuto ? tf.TextAutoSize : policyShrink ? "shrink" : null;
        float scale = autoMode != null ? node.TextAutoSizeScale(autoMode) : 1;
        if (policyShrink) scale = Math.Clamp(scale, 1f / built.TextScale, 1f);
        var origin = new Vector2((float)tf.Box.X + 2, (float)tf.Box.Y + 2);
        node.Scale = new Vector2(scale, scale);
        node.RecenterScaled(scale, nativeAuto);
        shownX = tf.ScrolledX;
        node.Position = origin - origin * scale + new Vector2(-(float)shownX, (float)(tf.FirstLineTop(node.NumLines, scale, autoMode != null ? node.FlashMetrics() : null) - (tf.Box.Y + 2)));
    }

    public FieldText(AsTextField tf, UiScope scope, Pool pool = null)
    {
        this.tf = tf; this.scope = scope; this.pool = pool;
        // a field made during a sync pass is synced before its holder joins the tree: it syncs once it is in
        TreeEntered += () => Callable.From(() => { if (GodotObject.IsInstanceValid(this)) Sync(); }).CallDeferred();
    }

    /// <summary>Builds the text node again or sets its text when the field changed; true when it did either.</summary>
    public bool Sync()
    {
        if (!IsInsideTree()) return false;
        var gs = GetGlobalTransform().Scale;
        float sx = Math.Max(0.001f, Math.Abs(gs.X)), sy = Math.Max(0.001f, Math.Abs(gs.Y));
        var box = tf.Box;
        var f = tf.Format;
        object N(object v) => v == null || Rt.IsNullish(v) ? null : v;
        int textPct = Settings.TextSize;
        float baseSize = 0f, textScale = 1f;
        string fontClass = null;
        if (textPct > Ms2.Ui.Accessibility.TextSizePolicy.DefaultPercent && !tf.HasChosenSize)
        {
            baseSize = N(f?.size) is { } sv ? (float)Rt.ToNumber(sv) : UiBuilder.F(tf.Symbol?["text"]?["size"], 12);
            fontClass = N(f?.font) as string ?? (string)tf.Symbol?["text"]?["fontClass"];
            textScale = Ms2.Ui.Accessibility.TextSizePolicy.ComputeScale(textPct, baseSize,
                (float)box.W, (float)box.H, scope.Assets.LineRatios(fontClass).Height,
                tf.multiline, tf.wordWrap, tf.autoSizeMode != "none", tf.type == "input", tf.name, scope.RootKey ?? tf.Scope?.Key, CountLines(tf.Text));
        }
        tf.WidthScale = tf.wordWrap ? 1 : textScale;
        // what the node is built from; the box is not in it: a box that changed moves and resizes the node
        var key = new Look(N(f?.font), N(f?.size), N(f?.color), N(f?.align), N(f?.leading), tf.wordWrap, tf.multiline,
            (int)MathF.Round(sx * 1000), (int)MathF.Round(sy * 1000), FiltersKey(), tf.antiAliasType, tf.TextAutoSize,
            tf.type, tf.autoSizeMode, tf.MarginLeft, tf.MarginRight, Settings.UiFontRevision, textScale);
        bool rebuilt = !hasBuilt || key != built;
        bool moved = false;
        // only the accumulated scale changed (a clip's timeline scales the field in or out, or the world map zooms): the node
        // takes the new scale's raster and keeps its text and layout (TextNode.Rescale); within one ramp step the label is untouched
        if (rebuilt && hasBuilt && node != null && key with { Sx = built.Sx, Sy = built.Sy } == built && node.Rescale(sx, sy, out bool layoutChanged))
        {
            node.RescaleFilters(sy);
            built = key;
            rebuilt = false;
            if (layoutChanged) moved = true;
            Rescaled++;
        }
        if (rebuilt)
        {
            if (node != null && !Keep()) node.QueueFree();
            node = null;
            var def = Def(tf, key);
            var rect = new Rect2((float)box.X, (float)box.Y, (float)box.W, ScaledRectHeight(box, baseSize, key.TextScale, fontClass));
            string drawHtml = Ms2.Ui.FieldTextSource.Html(tf);
            bool html = drawHtml != null;
            string source = html ? drawHtml : tf.DrawnText;
            node = pool?.Claim(scope, def, key, source, html);
            version = -1;
            if (node != null)
            {
                // a node of the same look another field of this view let go: its filters are this look's; it is placed in
                // this field's box, and when it already shows this text it is not given it again
                AddChild(node);
                node.Resize(rect);
                if (node.Source == source && node.SourceIsHtml == html) { version = tf.TextVersion; moved = true; }
                else node.ForgetHtmlParser();
            }
            else
            {
                node = new TextNode(scope, def, rect, null, sx, sy) { PlacedInField = true };
                AddChild(node);
                if (Filters() is { } filters) node.ApplyFilters(filters, sy);
            }
            built = key; builtDef = def; hasBuilt = true; builtBox = box;
            // a click on a link is tested where this node drew the text (its wrap, its scroll), not on the runtime's own layout
            tf.LinkRunHit = (x, y, begin, end) =>
            {
                if (node?.Label is not { } label || !IsInstanceValid(label) || !label.IsInsideTree() || !IsInsideTree()) return false;
                return node.RangeHit(label.GetGlobalTransform().AffineInverse() * ToGlobal(new Vector2((float)x, (float)y)), begin, end);
            };
            tf.CharIndexHit = (x, y) =>
            {
                if (node?.Label is not { } label || !IsInstanceValid(label) || !label.IsInsideTree() || !IsInsideTree()) return -1;
                return node.CharIndexAt(label.GetGlobalTransform().AffineInverse() * ToGlobal(new Vector2((float)x, (float)y)));
            };
        }
        else if (box.X != builtBox.X || box.Y != builtBox.Y || box.W != builtBox.W || box.H != builtBox.H)
        {
            // the script set the box: the client formats the text it holds in the new view rect, it does not parse it again
            builtBox = box;
            node.Resize(new Rect2((float)box.X, (float)box.Y, (float)box.W, ScaledRectHeight(box, baseSize, built.TextScale, fontClass)));
            moved = true;
        }
        // a scroll (TextField.scrollV, DocView::SetVScrollOffset) sets the first line the text is drawn from: it neither
        // re-parses the text nor lays it out again
        bool textChanged = tf.TextVersion != version;
        if (textChanged || moved)
        {
            if (textChanged)
            {
                version = tf.TextVersion;
                if (imeVersion == 0)
                {
                    if (Ms2.Ui.FieldTextSource.Html(tf) is { } html) node.SetHtml(html);
                    else node.Text = tf.DrawnText;
                }
            }
            if (rebuilt || textChanged) SyncLinkRegistration();
            ApplyTextScale();
        }
        else if (tf.ScrolledX != shownX) ApplyTextScale();
        else if (tf.FirstShownLine == shownLine && tf.AtScrollEnd == shownAtEnd) return rebuilt;
        // the script's first line is its own wrap's: the label draws from the line that holds its character (TextNode.FirstLineFor).
        // When global text scaling enlarges the font (> 1.0x), map the script's scroll range proportionally onto the scaled
        // layout's [0 .. LastPosition] so manual scrolling reaches the final lines smoothly without bottom clipping.
        shownLine = tf.FirstShownLine; shownAtEnd = tf.AtScrollEnd;
        if (shownLine == 0) node.FirstLine = 0;
        else if (built.TextScale > 1.001f) node.FirstLine = node.ScaledFirstLine(shownLine, Math.Max(1, tf.maxScrollV - 1), shownAtEnd);
        else node.FirstLine = node.FirstLineFor(tf.DrawnText, tf.FirstShownChar, shownAtEnd);
        node.RefreshClip();
        return true;
    }

    /// <summary>How many fields took a new scale's raster without a new text node (tests).</summary>
    public static int Rescaled;

    static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 1;
        int n = 1;
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n' || text[i] == '\r') n++;
        return n;
    }

    float ScaledRectHeight(RectD box, float baseSize, float textScale, string fontClass)
    {
        float rectH = (float)box.H;
        // Wide wrapping multiline body fields (e.g. uitalkcinematic typingText at 980x35) are often sized by AS3 to their
        // unscaled 1x textHeight; enlarging font size by S both scales line height by S and can wrap text onto ~S times as
        // many lines (needing up to S*S height when the original box held only 1-2 lines).
        if (textScale > 1.001f && tf.multiline && tf.wordWrap && tf.autoSizeMode == "none" && box.W > 200.0 && rectH > 0f)
        {
            float baseLine = MathF.Max(1f, baseSize * MathF.Max(1f, scope.Assets.LineRatios(fontClass).Height));
            if (rectH < baseLine * 2.5f)
            {
                float scaledLine = baseLine * textScale;
                rectH = MathF.Max(rectH * textScale * textScale, scaledLine * 2.4f + 4f);
            }
        }
        return rectH;
    }

    int shownLine;
    bool shownAtEnd;

    /// <summary>
    /// The field is gone from the view (its object left the stage, or its holder's content was made again): its text node goes
    /// to the view's pool for the next field of the same look. A list or menu renderer's label is a new field at each state
    /// frame (out, over, down) and every hover builds a new tooltip with new fields (GFxMovieTooltip::CreateTooltip
    /// @0x1422f1150 calls the movie's createTooltip once per roll over); each took a new label, its settings, font and line
    /// nodes. An input field's node, or one that showed a selection, is not kept.
    /// </summary>
    static readonly Dictionary<AsTextField, FieldText> linkFields = new();
    static TextNode hoveredLinkNode;
    static bool linkHoverHooked;
    bool registeredLinkField;

    void SyncLinkRegistration()
    {
        bool has = tf.IsHtml && Ms2.Ui.FieldTextSource.Html(tf) is { } h
            && h.Contains("href", StringComparison.OrdinalIgnoreCase)
            && h.Contains("event:", StringComparison.OrdinalIgnoreCase);
        if (has == registeredLinkField) return;
        if (has)
        {
            if (!linkHoverHooked)
            {
                linkHoverHooked = true;
                Ms2.Ui.CursorDelegate.LinkHoverChanged += OnLinkHoverChanged;
                Ms2.Ui.CursorDelegate.TextFieldGlyphAt = GlyphAtLinkField;
            }
            linkFields[tf] = this;
            registeredLinkField = true;
        }
        else UnregisterLinkField();
    }

    static int GlyphAtLinkField(AsTextField tf, double x, double y)
    {
        if (!linkFields.TryGetValue(tf, out var ft)) return -2;
        var n = ft.node;
        if (n?.Label is not { } label || !GodotObject.IsInstanceValid(label) || !label.IsInsideTree() || !ft.IsInsideTree()) return -1;
        return n.GlyphUtf16At(label.GetGlobalTransform().AffineInverse() * ft.ToGlobal(new Vector2((float)x, (float)y)));
    }

    void UnregisterLinkField()
    {
        if (!registeredLinkField) return;
        registeredLinkField = false;
        if (linkFields.TryGetValue(tf, out var cur) && ReferenceEquals(cur, this)) linkFields.Remove(tf);
        if (ReferenceEquals(Ms2.Ui.CursorDelegate.HoveredLink.Field, tf))
            Ms2.Ui.CursorDelegate.ClearLinkHover(onlyField: tf);
        if (node != null && ReferenceEquals(hoveredLinkNode, node))
        {
            hoveredLinkNode = null;
            if (GodotObject.IsInstanceValid(node)) node.SetHoverUnderline(0, 0);
        }
    }

    static void OnLinkHoverChanged(AsTextField tf, int begin, int end)
    {
        TextNode next = null;
        if (tf != null && linkFields.TryGetValue(tf, out var ft) && ft.node != null && GodotObject.IsInstanceValid(ft.node))
            next = ft.node;
        if (hoveredLinkNode != null && !ReferenceEquals(hoveredLinkNode, next))
        {
            if (GodotObject.IsInstanceValid(hoveredLinkNode)) hoveredLinkNode.SetHoverUnderline(0, 0);
            hoveredLinkNode = null;
        }
        if (next != null)
        {
            next.SetHoverUnderline(begin, end);
            hoveredLinkNode = next;
        }
    }

    public override void _ExitTree() => UnregisterLinkField();

    public void Release()
    {
        UnregisterLinkField();
        if (node == null || !GodotObject.IsInstanceValid(node)) { node = null; return; }
        node.SetHoverUnderline(0, 0);
        if (!Keep()) return;
        node = null;
        hasBuilt = false;
    }

    // the node out of this field into the pool, when it may be kept
    bool Keep()
    {
        if (pool == null || builtDef == null || built.Type == "input" || node.EverSelected) return false;
        RemoveChild(node);
        pool.Put(scope, builtDef, built, node);
        return true;
    }

    /// <summary>
    /// The text nodes the fields of one view let go, by what they were built from (the scope, the text definition and the look):
    /// a new field of the same look takes one instead of building its own. Bounded; the view frees what is left when it goes.
    /// </summary>
    public sealed class Pool
    {
        readonly List<(UiScope Scope, JsonObject Def, Look Look, TextNode Node)> kept = new();
        public const int Max = 48;

        /// <summary>How many fields took a kept node (tests).</summary>
        public static int Claimed;

        internal void Put(UiScope scope, JsonObject def, Look look, TextNode node)
        {
            if (kept.Count >= Max) { var old = kept[0].Node; kept.RemoveAt(0); if (GodotObject.IsInstanceValid(old)) old.Free(); }
            kept.Add((scope, def, look, node));
        }

        /// <summary>A kept node of this look, the one that shows <paramref name="source"/> when there is one; null when none.</summary>
        internal TextNode Claim(UiScope scope, JsonObject def, Look look, string source, bool html)
        {
            int at = -1;
            for (int i = kept.Count - 1; i >= 0; i--)
            {
                var k = kept[i];
                if (k.Scope != scope || k.Def != def || k.Look != look) continue;
                if (!GodotObject.IsInstanceValid(k.Node)) { kept.RemoveAt(i); if (at > i) at--; continue; }
                if (at < 0) at = i;
                if (k.Node.Source == source && k.Node.SourceIsHtml == html) { at = i; break; }
            }
            if (at < 0) return null;
            var n = kept[at].Node;
            kept.RemoveAt(at);
            Claimed++;
            return n;
        }

        public int Count => kept.Count;

        /// <summary>Frees every kept node (they are out of the tree).</summary>
        public void Clear()
        {
            foreach (var k in kept) if (GodotObject.IsInstanceValid(k.Node)) k.Node.Free();
            kept.Clear();
        }
    }

    /// <summary>What a field's text definition is made from besides the layout's own definition.</summary>
    readonly record struct DefKey(object Font, object Size, object Color, object Align, object Leading, bool WordWrap, bool Multiline,
        bool Readable, bool ReadOnly, bool AutoSize, double MarginLeft, double MarginRight, float TextScale);

    // the text definitions made from each layout definition, by format. A hover builds a new tooltip and every field of it
    // again with the same formats; cloning and filling the definition per field was 24 MB of a 26 s hover sweep. The node
    // only reads its definition, so fields of one look share one. A layout definition keeps a bounded few.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonNode, Dictionary<DefKey, JsonObject>> defs = new();
    const int DefsPerSymbol = 32;

    /// <summary>How many text definitions were made (tests).</summary>
    public static int DefsMade;

    /// <summary>Forgets every text definition made (tests).</summary>
    public static void ClearDefs() => defs.Clear();

    static JsonObject Def(AsTextField tf, Look look)
    {
        var src = tf.Symbol["text"];
        var key = new DefKey(look.Font, look.Size, look.Color, look.Align, look.Leading, look.WordWrap, look.Multiline,
            tf.antiAliasType == "advanced", tf.type != "input", tf.autoSizeMode != "none", look.MarginLeft, look.MarginRight, look.TextScale);
        var made = defs.GetOrCreateValue(src);
        if (made.TryGetValue(key, out var def)) return def;
        DefsMade++;
        def = (JsonObject)src.DeepClone();
        if (key.Font is string font) def["fontClass"] = font;
        if (key.Size is { } size) def["size"] = Rt.ToNumber(size);
        if (key.TextScale > 1.001f)
        {
            double cur = def["size"] != null ? (double)def["size"] : 12.0;
            def["size"] = cur * key.TextScale;
            def["textScale"] = (double)key.TextScale;
        }
        if (key.Color is { } c) def["color"] = $"#{Rt.ToUint32(c) & 0xffffff:x6}";
        if (key.Align is string align) def["align"] = align;
        if (key.Leading is { } l) def["leading"] = Rt.ToNumber(l);
        // the format's margins (DefineEditText's, or a script's setTextFormat): TextNode lays the lines out inside them
        def["leftMargin"] = key.MarginLeft == 0 ? null : key.MarginLeft;
        def["rightMargin"] = key.MarginRight == 0 ? null : key.MarginRight;
        def["wordWrap"] = key.WordWrap;
        def["multiline"] = key.Multiline;
        def["initial"] = "";
        def["readable"] = key.Readable ? true : null;
        def["readOnly"] = key.ReadOnly;
        def["autoSize"] = key.AutoSize;
        if (made.Count >= DefsPerSymbol) made.Clear();
        made[key] = def;
        return def;
    }

    // the filters part of the look: the layout string of Filters(), made again only when the filters differ from the
    // ones it was made for (each sync of the field asks it, and the string was 28 MB of a 20 min play). The placement's
    // list is the layout's own node, never changed: it is compared by reference; the script's by each filter's values.
    object filtersPlace;
    bool filtersScript;
    string filtersKey;
    readonly List<FilterVals> filtersSeen = new();
    readonly record struct FilterVals(bool Glow, uint Color, double Alpha, double BlurX, double BlurY, double Angle, double Distance, double Strength);

    /// <summary>The key of each placement's filters (a symbol's placement is shared by every field placed from it: a new tooltip's
    /// fields no longer write the same filters out again).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonArray, string> PlaceFiltersKeys = new();

    string FiltersKey()
    {
        if (tf.Filters is not AsArray a)
        {
            var place = tf.PlaceFilters;
            if (filtersScript || !ReferenceEquals(place, filtersPlace) || (place != null && filtersKey == null))
            {
                filtersScript = false; filtersPlace = place; filtersSeen.Clear();
                filtersKey = place == null ? null : PlaceFiltersKeys.GetValue(place, static p => p.ToJsonString());
            }
            return filtersKey;
        }
        int n = 0;
        bool same = filtersScript;
        foreach (var x in a.Items)
        {
            FilterVals v;
            if (x is AsDropShadowFilter d) v = new(false, d.color, d.alpha, d.blurX, d.blurY, d.angle, d.distance, d.strength);
            else if (x is AsGlowFilter g) v = new(true, g.color, g.alpha, g.blurX, g.blurY, 0, 0, g.strength);
            else continue;
            if (same && (n >= filtersSeen.Count || filtersSeen[n] != v)) same = false;
            if (!same) { if (n < filtersSeen.Count) filtersSeen[n] = v; else filtersSeen.Add(v); }
            n++;
        }
        if (same && n == filtersSeen.Count) return filtersKey;
        if (filtersSeen.Count > n) filtersSeen.RemoveRange(n, filtersSeen.Count - n);
        filtersScript = true; filtersPlace = null;
        filtersKey = Filters().ToJsonString();
        return filtersKey;
    }

    /// <summary>The field's filters as the layout writes them: the ones ActionScript set (angle in degrees), else the placement's.</summary>
    JsonArray Filters()
    {
        if (tf.Filters is not AsArray a) return tf.PlaceFilters;
        var list = new JsonArray();
        foreach (var x in a.Items)
            switch (x)
            {
                case AsDropShadowFilter d:
                    list.Add(new JsonObject { ["type"] = "dropShadow", ["color"] = FilterColor(d.color, d.alpha), ["blurX"] = d.blurX, ["blurY"] = d.blurY,
                        ["angle"] = d.angle * Math.PI / 180, ["distance"] = d.distance, ["strength"] = d.strength });
                    break;
                case AsGlowFilter g:
                    list.Add(new JsonObject { ["type"] = "glow", ["color"] = FilterColor(g.color, g.alpha), ["blurX"] = g.blurX, ["blurY"] = g.blurY,
                        ["strength"] = g.strength });
                    break;
            }
        return list;
    }

    /// <summary>A script filter's colour as the layout writes a placement's (Rgba.Hex: #rrggbb when opaque, else #rrggbbaa). The
    /// alpha is the filter's Colors[0] alpha: DropShadowFilter::alphaSet / GlowFilter::alphaSet store (UByte)(value * 255)
    /// (@0x14247aac0 / @0x14247aae0, sfr_as3_10.cpp:1218-1229), truncated, the low byte of the int.</summary>
    internal static string FilterColor(uint color, double alpha)
    {
        byte a = unchecked((byte)(int)(alpha * 255));
        return a == 255 ? $"#{color & 0xffffff:x6}" : $"#{color & 0xffffff:x6}{a:x2}";
    }
}
