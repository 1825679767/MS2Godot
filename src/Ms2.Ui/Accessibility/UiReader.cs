using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Accessibility;

/// <summary>What a screen reader calls a control of a window.</summary>
public enum ReaderRole : byte { Button, CheckBox, RadioButton, Tab, ListItem, Slider, TextInput, DropDown }

/// <summary>One control of a window as the screen reader reads it: the movie object, its role, its name and where it is on
/// the stage. The value and state are read when spoken (<see cref="UiReader.Describe"/>), as they change while it is focused.</summary>
public sealed class ReaderItem
{
    public AsInteractiveObject Target;
    public ReaderRole Role;
    public string Name = "";
    /// <summary>Stage space.</summary>
    public RectD Bounds;
    /// <summary>Its centre lies outside the scroll view (a mask) of a container it sits in: shown only once scrolled to.</summary>
    public bool Clipped;
    /// <summary>When <see cref="Clipped"/>: the scroll view (stage space) it lies outside of.</summary>
    public RectD Clip;
}

/// <summary>
/// Reads a movie's controls for the screen reader (no Godot): walks the display list for the visible CLIK components and
/// plain buttons and input fields, names each one and orders them as they are read (top to bottom, a row left to right).
/// The movies carry no accessibility names, so a control's name is, in turn: its label (a <c>$s_</c> string key goes
/// through <see cref="Player.Translate"/>), the text inside it, its tooltip, or the static text next to it (above a slider,
/// right of a check box, left of an input field). The texts left over make the window's intro (a message box's message, a
/// talk window's speaker and script).
/// </summary>
public sealed class UiReader
{
    enum Kind : byte { None, Skip, Button, CheckBox, RadioButton, ListItem, Slider, TextInput, DropDown, ButtonBar }

    static readonly Name LabelName = Name.Public("label"), SelectedName = Name.Public("selected"), ValueName = Name.Public("value"),
        MinName = Name.Public("minimum"), MaxName = Name.Public("maximum"), SnapName = Name.Public("snapInterval"),
        EnabledName = Name.Public("enabled"), TooltipName = Name.Public("_tooltipData"), TextName = Name.Public("text"),
        TextFieldName = Name.Public("textField");

    /// <summary>A key cap that is a punctuation mark (a key binding button), as a word a speech voice does not skip.</summary>
    static readonly Dictionary<char, string> KeyWords = new()
    {
        ['.'] = "Period", [','] = "Comma", ['/'] = "Slash", ['\\'] = "Backslash", [';'] = "Semicolon", ['\''] = "Apostrophe",
        ['['] = "Left bracket", [']'] = "Right bracket", ['-'] = "Minus", ['='] = "Equals", ['`'] = "Grave",
    };

    /// <summary>Controls whose movie gives them no text at all, by their symbol: the window's close cross (a string key).</summary>
    static readonly Dictionary<string, string> SymbolNames = new() { ["export_btn_exit"] = "$s_common_close" };

    readonly Player p;
    readonly Dictionary<AsClass, Kind> kinds = new();
    readonly List<(AsTextField Field, RectD Bounds)> texts = new();
    readonly List<RectD> clips = new();
    readonly HashSet<AsTextField> used = new();
    readonly List<ReaderItem> scratch = new();
    readonly List<AsTextField> inner = new();
    readonly List<List<Group>> groupLists = new();
    readonly List<Group> groupPool = new();
    int groupsUsed;
    ulong hash;
    object got;

    public UiReader(Player player) { p = player; }

    public Player Player => p;

    /// <summary>The window's controls under <paramref name="root"/> (the stage when null) into <paramref name="items"/>,
    /// in reading order. Returns the window's intro: the visible static texts no control took as its name, in reading order.</summary>
    public string Read(AsDisplayObject root, List<ReaderItem> items)
    {
        items.Clear();
        texts.Clear();
        used.Clear();
        clips.Clear();
        root ??= p.Stage;
        if (root == null) return "";
        Walk(root, items, false);
        NameAll(items);
        Order(items, root);
        return Intro();
    }

    /// <summary>
    /// A hash of what <see cref="Read"/> reads from the window under <paramref name="root"/>, without reading it: the
    /// controls it finds (which object, its kind, where it is, whether it is scrolled out of view, its label, tooltip, texts,
    /// state and value) and the free texts (which, where, what). An effect that only animates (a window frame's glow, a
    /// character's sparkles) leaves it unchanged, so the window is not read again for it. Allocates nothing.
    /// </summary>
    public ulong Signature(AsDisplayObject root)
    {
        clips.Clear();
        hash = 14695981039346656037UL;
        root ??= p.Stage;
        if (root != null) Walk(root, null, false);
        clips.Clear();
        return hash;
    }

    void Mix(long v) => hash = (hash ^ (ulong)v) * 1099511628211UL;

    void MixAt(AsDisplayObject o)
    {
        var (x, y) = o.LocalToGlobal(0, 0);
        Mix((long)Math.Round(x));
        Mix((long)Math.Round(y));
    }

    // a control as the read sees it: which, kind, place, scrolled out, label, tooltip, inner texts, state, value
    void MixControl(AsDisplayObject o, Kind kind, bool clipped)
    {
        Mix(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o));
        Mix((long)kind);
        Mix(clipped ? 1 : 0);
        MixAt(o);
        if (o is AsTextField || o is AsSimpleButton)
        {
            Mix(o is AsInteractiveObject { mouseEnabled: true } ? 1 : 0);
            if (o is AsSimpleButton sb) Mix(sb.enabled ? 1 : 0);
            return;
        }
        // a component's getters run ActionScript (a call frame each, 0.4-0.7 KB): the signature reads the fields they return
        Mix((Field(o, "_label") as string)?.GetHashCode() ?? 0);
        Mix(Get(o, TooltipName) is { } tip ? (Get(tip, TextName) as string)?.GetHashCode() ?? 0 : 0);
        Mix(Field(o, "_selected") is true ? 1 : 0);
        Mix(o is AsMovieClip { enabled: false } ? 0 : 1);
        if (kind == Kind.Slider && Field(o, "_value") is { } v) Mix(BitConverter.DoubleToInt64Bits(Rt.ToNumber(v)));
        if (o is AsContainer c) MixInner(c);
    }

    /// <summary>An object's own field by its local name in any namespace (a component's protected "_label"), else null.</summary>
    static object Field(AsDisplayObject o, string local) =>
        o.Traits?.FindAny(local) is { Kind: BindingKind.Slot } b && o.Slots is { } slots && b.Slot < slots.Length ? slots[b.Slot] : null;

    void MixInner(AsContainer c)
    {
        foreach (var k in c.Children)
        {
            if (k == null || !k.IsVisible || k.alpha <= 0) continue;
            if (k is AsTextField tf) Mix(tf.text?.GetHashCode() ?? 0);
            else if (k is AsContainer kc) MixInner(kc);
        }
    }

    // ---- the walk ------------------------------------------------------------------------------------------------------

    void Walk(AsDisplayObject o, List<ReaderItem> items, bool owned)
    {
        if (!o.IsVisible || o.alpha <= 0 || o.MaskOwner != null) return;
        int clipsAt = clips.Count;
        if (o.mask is { } m) clips.Add(m.GetBounds(null));
        if (o.ScrollRect is { } sr) clips.Add(Global(o, sr));
        try
        {
            var kind = KindOf(o);
            if (kind == Kind.Skip) return;
            if (kind != Kind.None && kind != Kind.ButtonBar && o is AsInteractiveObject io)
            {
                var b = o.GetBounds(null);
                if (b.IsEmpty || b.W < 1 || b.H < 1) return;
                bool clipped = Clipped(b, out var clip);
                if (items == null) MixControl(o, kind, clipped);
                else items.Add(new ReaderItem { Target = io, Role = RoleOf(kind, o), Bounds = b, Clipped = clipped, Clip = clip });
                // a list row holds buttons of its own (a server row's enter button); every other component is one
                // control, its texts its own
                if (kind != Kind.ListItem) return;
                owned = true;
            }
            if (o is AsTextField tf)
            {
                if (tf.type == "input") { AddInput(tf, items); return; }
                // a list row's texts are its name, not labels of other controls nor the window's intro
                if (!owned && !string.IsNullOrWhiteSpace(tf.text) && tf.GetBounds(null) is { IsEmpty: false } tb && !Clipped(tb, out _))
                {
                    if (items != null) texts.Add((tf, tb));
                    else { Mix(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(tf)); Mix(tf.text.GetHashCode()); MixAt(tf); }
                }
                return;
            }
            if (o is AsSimpleButton sb && sb.GetBounds(null) is { IsEmpty: false } sbb)
            {
                bool clipped = Clipped(sbb, out var clip);
                if (items == null) MixControl(sb, Kind.Button, clipped);
                else items.Add(new ReaderItem { Target = sb, Role = ReaderRole.Button, Bounds = sbb, Clipped = clipped, Clip = clip });
                return;
            }
            if (o is AsContainer c) WalkChildren(c, items, owned);
        }
        finally { clips.RemoveRange(clipsAt, clips.Count - clipsAt); }
    }

    // a timeline mask (a child with a clip depth the script did not add) clips the children after it up to its clip depth:
    // the scrolled part of a list or an options page (the renderer's rule, AsContainer.VisibleBounds)
    void WalkChildren(AsContainer c, List<ReaderItem> items, bool owned)
    {
        int maskEnd = 0;
        bool inMask = false;
        foreach (var k in c.Children)
        {
            if (k == null) continue;
            if (inMask && k.Depth > maskEnd) { inMask = false; clips.RemoveAt(clips.Count - 1); }
            if (k.ClipDepth is > 0 and var clip && k.Depth != int.MinValue)
            {
                if (inMask) clips.RemoveAt(clips.Count - 1);
                clips.Add(k.GetBounds(null));
                maskEnd = clip;
                inMask = true;
                continue;
            }
            Walk(k, items, owned);
        }
        if (inMask) clips.RemoveAt(clips.Count - 1);
    }

    static RectD Global(AsDisplayObject o, RectD r)
    {
        var (x0, y0) = o.LocalToGlobal(0, 0);
        var (x1, y1) = o.LocalToGlobal(r.W, r.H);
        var (x2, y2) = o.LocalToGlobal(r.W, 0);
        var (x3, y3) = o.LocalToGlobal(0, r.H);
        double l = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3)), t = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
        double rr = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3)), bb = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));
        return new RectD(l, t, rr - l, bb - t);
    }

    void AddInput(AsTextField tf, List<ReaderItem> items)
    {
        var b = tf.GetBounds(null);
        if (b.IsEmpty) return;
        bool clipped = Clipped(b, out var clip);
        if (items == null) MixControl(tf, Kind.TextInput, clipped);
        else items.Add(new ReaderItem { Target = tf, Role = ReaderRole.TextInput, Bounds = b, Clipped = clipped, Clip = clip });
    }

    // the centre outside a scroll view the object sits in (the innermost such view)
    bool Clipped(RectD b, out RectD clip)
    {
        double cx = b.X + b.W / 2, cy = b.Y + b.H / 2;
        for (int i = clips.Count - 1; i >= 0; i--)
            if (!clips[i].Contains(cx, cy)) { clip = clips[i]; return true; }
        clip = RectD.None;
        return false;
    }

    ReaderRole RoleOf(Kind k, AsDisplayObject o) => k switch
    {
        Kind.CheckBox => ReaderRole.CheckBox,
        Kind.RadioButton => ReaderRole.RadioButton,
        Kind.Slider => ReaderRole.Slider,
        Kind.TextInput => ReaderRole.TextInput,
        Kind.DropDown => ReaderRole.DropDown,
        // a button or row of a button bar is one of its tabs (the options tabs and categories)
        _ => InButtonBar(o) ? ReaderRole.Tab : k == Kind.ListItem ? ReaderRole.ListItem : ReaderRole.Button,
    };

    bool InButtonBar(AsDisplayObject o)
    {
        var a = o.Parent;
        for (int i = 0; i < 2 && a != null && a is not AsStage; i++, a = a.Parent)
            if (KindOfClassChain(a) == Kind.ButtonBar) return true;
        return false;
    }

    Kind KindOf(AsDisplayObject o) => o is AsTextField || o is AsSimpleButton ? Kind.None : KindOfClassChain(o);

    Kind KindOfClassChain(AsDisplayObject o)
    {
        var cls = p.RT.ClassOf(o);
        if (cls == null) return Kind.None;
        if (kinds.TryGetValue(cls, out var k)) return k;
        k = Kind.None;
        for (var c = cls; c != null; c = c.Super)
        {
            k = c.Name switch
            {
                "scaleform.clik.controls.ScrollBar" or "scaleform.clik.controls.ScrollIndicator" or "scaleform.ms2.controls.DragButton" => Kind.Skip,
                "scaleform.clik.controls.Slider" => Kind.Slider,
                "scaleform.clik.controls.TextInput" or "scaleform.clik.controls.TextArea" => Kind.TextInput,
                "scaleform.clik.controls.DropdownMenu" => Kind.DropDown,
                // the options pages' drop-downs are plain buttons that open a list (export_dropdown_ani)
                var n when n.StartsWith("export_dropdown", StringComparison.Ordinal) => Kind.DropDown,
                "scaleform.clik.controls.ButtonBar" => Kind.ButtonBar,
                "scaleform.clik.controls.CheckBox" => Kind.CheckBox,
                "scaleform.clik.controls.RadioButton" => Kind.RadioButton,
                "scaleform.clik.controls.ListItemRenderer" => Kind.ListItem,
                "scaleform.clik.controls.Button" => Kind.Button,
                _ => Kind.None,
            };
            if (k != Kind.None) break;
        }
        kinds[cls] = k;
        return k;
    }

    // ---- names ---------------------------------------------------------------------------------------------------------

    // own texts first (label, inner text, tooltip); then the free texts beside, the controls that are read with a label
    // first (an input field, a slider, a drop-down, a check box) so a bare button next to one does not take its label;
    // last the movie's own instance name ("m_help" -> "help")
    void NameAll(List<ReaderItem> items)
    {
        foreach (var it in items) it.Name = OwnName(it);
        for (int pass = 0; pass < 2; pass++)
            foreach (var it in items)
            {
                if (it.Name.Length > 0 || (pass == 0) != (it.Role is ReaderRole.TextInput or ReaderRole.Slider or ReaderRole.DropDown
                        or ReaderRole.CheckBox or ReaderRole.RadioButton)) continue;
                if (Beside(it) is { } near) { used.Add(near); it.Name = Line(near.text); }
            }
        foreach (var it in items)
        {
            if (it.Name.Length > 0) continue;
            // OwnName already took the tooltip of a button, check box or list row: this one names an input field, a
            // slider or a drop-down with no text beside it
            it.Name = Tooltip(it.Target);
            if (it.Name.Length == 0) it.Name = InstanceWords(it.Target);
        }
        // a button on a list row is read with the row's name (a key binding row: "Jump: C", "Jump: Unbind")
        foreach (var it in items)
        {
            if (it.Role != ReaderRole.Button) continue;
            double cx = it.Bounds.X + it.Bounds.W / 2, cy = it.Bounds.Y + it.Bounds.H / 2;
            foreach (var row in items)
                if (row.Role == ReaderRole.ListItem && row.Name.Length > 0 && row.Bounds.Contains(cx, cy) && !row.Clipped == !it.Clipped)
                {
                    // the row's first text (a character row's name, not its level and map)
                    int comma = row.Name.IndexOf(", ", StringComparison.Ordinal);
                    it.Name = (comma > 0 ? row.Name[..comma] : row.Name) + ": " + it.Name;
                    break;
                }
        }
    }

    string OwnName(ReaderItem it)
    {
        var o = it.Target;
        if (p.RT.ClassOf(o) is { } cls && SymbolNames.TryGetValue(cls.Name, out var symbol)) return Line(symbol);
        if (it.Role is ReaderRole.TextInput or ReaderRole.Slider or ReaderRole.DropDown) return "";
        // a one-letter label with a tooltip is a symbol ("X" on an unbind button): the tooltip says what it does
        var label = Line(Get(o, LabelName));
        if (label.Length == 1 && Tooltip(o) is { Length: > 0 } tipped) return tipped;
        if (label.Length > 0) return label.Length == 1 && KeyWords.TryGetValue(label[0], out var word) ? word : label;
        // a list row with no label reads every text in it (a character row: name, level, map)
        if (InnerText(o, it.Role == ReaderRole.ListItem) is { Length: > 0 } text) return text;
        return Tooltip(o);
    }

    string Tooltip(AsDisplayObject o)
    {
        if (Get(o, TooltipName) is not { } tip) return "";
        var t = Get(tip, TextName) as string;
        // "#callback": the text is asked of the game when the tooltip opens
        if (string.IsNullOrEmpty(t) || t[0] == '#') return "";
        return Line(t);
    }

    /// <summary>The words of a movie instance name ("m_serverList" -> "server list"); "" for the generated ones.</summary>
    static string InstanceWords(AsDisplayObject o)
    {
        var n = o.name;
        // a generic part name ("m_button" in a menu entry) says nothing: the entry's name does
        if (n is "m_button" or "button" or "m_btn" or "btn" && o.Parent is { } parent && parent is not AsStage) n = parent.name;
        if (string.IsNullOrEmpty(n) || n.StartsWith("instance", StringComparison.Ordinal)) return "";
        if (n.StartsWith("m_", StringComparison.Ordinal)) n = n[2..];
        var sb = new System.Text.StringBuilder(n.Length + 4);
        for (int i = 0; i < n.Length; i++)
        {
            char c = n[i];
            if (c == '_') { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); continue; }
            if (char.IsUpper(c) && sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
            sb.Append(char.ToLowerInvariant(c));
        }
        var words = sb.ToString().Trim();
        return words.Length > 0 ? char.ToUpperInvariant(words[0]) + words[1..] : words;
    }

    // the texts inside the control in reading order: the first one (a talk button's "Close" over its key hint, a skip
    // button's key cap), or all of them joined (a list row)
    string InnerText(AsDisplayObject o, bool all)
    {
        if (o is not AsContainer c) return "";
        inner.Clear();
        FindInner(c);
        if (inner.Count == 0) return "";
        inner.Sort(static (a, b) =>
        {
            RectD x = a.GetBounds(null), y = b.GetBounds(null);
            bool sameRow = x.Y < y.Y + y.H / 2 && y.Y < x.Y + x.H / 2;
            return sameRow ? x.X.CompareTo(y.X) : x.Y.CompareTo(y.Y);
        });
        if (!all) { var first = Line(inner[0].text); inner.Clear(); return first; }
        var sb = new System.Text.StringBuilder();
        foreach (var tf in inner)
        {
            var t = Line(tf.text);
            if (t.Length == 0) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(t);
        }
        inner.Clear();
        return sb.ToString();
    }

    void FindInner(AsContainer c)
    {
        foreach (var k in c.Children)
        {
            if (k == null || !k.IsVisible || k.alpha <= 0) continue;
            if (k is AsTextField tf) { if (tf.type != "input" && !string.IsNullOrWhiteSpace(tf.text) && !Placeholder(tf)) inner.Add(tf); }
            else if (k is AsContainer kc) FindInner(kc);
        }
    }

    /// <summary>The static text that names a control with no label of its own: above a slider; left of a drop-down, an
    /// input field, a check box or radio button on its row (right of a check box first), else above it; under a bare
    /// button (an icon's caption), else left of it, else above.</summary>
    AsTextField Beside(ReaderItem it)
    {
        var b = it.Bounds;
        double cy = b.Y + b.H / 2, cx = b.X + b.W / 2;
        AsTextField best = null;
        double bestD = double.MaxValue;
        foreach (var (f, t) in texts)
        {
            if (used.Contains(f) || Placeholder(f)) continue;
            double tcy = t.Y + t.H / 2, tcx = t.X + t.W / 2, d;
            bool sameRow = Math.Abs(tcy - cy) <= Math.Max(b.H, t.H) / 2;
            bool left = sameRow && t.X + t.W <= b.X + 4 && b.X - (t.X + t.W) < 300;
            // above: the text's middle above the control's, no more than 48 px between them, the columns overlapping
            // (an options row's title sits over the left part of its slider and may overlap its top)
            double gap = b.Y - (t.Y + t.H);
            bool above = tcy < cy && t.Y + t.H <= cy + 2 && gap < 48 && t.X < b.X + b.W && t.X + t.W > b.X - 40;
            switch (it.Role)
            {
                case ReaderRole.Slider:
                    if (above) d = Math.Max(0, gap);
                    else if (left) d = 1000 + b.X - (t.X + t.W);
                    else continue;
                    break;
                case ReaderRole.CheckBox or ReaderRole.RadioButton:
                    if (sameRow && t.X >= b.X + b.W - 4 && t.X - (b.X + b.W) < 300) d = t.X - (b.X + b.W);
                    else if (left) d = 1000 + b.X - (t.X + t.W);
                    else continue;
                    break;
                case ReaderRole.TextInput or ReaderRole.DropDown:
                    if (left) d = b.X - (t.X + t.W);
                    else if (above) d = 1000 + Math.Max(0, gap);
                    else continue;
                    break;
                default:
                    // a caption under it, or over its lower half (a menu icon's box reaches past the icon over its caption)
                    if (t.Y >= cy && t.Y - (b.Y + b.H) < 24 && tcx > b.X - 8 && tcx < b.X + b.W + 8) d = Math.Abs(tcx - cx);
                    else if (left) d = 1000 + b.X - (t.X + t.W);
                    else if (above) d = 2000 + Math.Max(0, gap);
                    else continue;
                    break;
            }
            if (d < bestD) { bestD = d; best = f; }
        }
        return best;
    }

    // a text the movie leaves at its authoring placeholder (a message box's hidden title "m_name")
    static bool Placeholder(AsTextField f)
    {
        var t = f.text;
        if (t.StartsWith("m_", StringComparison.Ordinal) && t.IndexOf(' ') < 0) return true;
        // "region" in m_regionName, "server" in m_serverName: the window fills them once it knows them
        var n = f.name;
        return t.IndexOf(' ') < 0 && !string.IsNullOrEmpty(n) && n.StartsWith("m_", StringComparison.Ordinal) && n.Contains(t.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    string Intro()
    {
        texts.Sort(static (a, b) => a.Bounds.Y != b.Bounds.Y ? a.Bounds.Y.CompareTo(b.Bounds.Y) : a.Bounds.X.CompareTo(b.Bounds.X));
        var sb = new System.Text.StringBuilder();
        foreach (var (f, _) in texts)
        {
            if (used.Contains(f) || Placeholder(f)) continue;
            var t = Text(f.text).Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (t.Length == 0) continue;
            if (sb.Length > 0) sb.Append(sb[^1] is '.' or '?' or '!' or ':' ? " " : ". ");
            sb.Append(t);
        }
        return sb.ToString();
    }

    // ---- reading order -------------------------------------------------------------------------------------------------

    sealed class Group
    {
        public AsDisplayObject Key;
        public RectD Box;
        public readonly List<ReaderItem> Items = new();
    }

    /// <summary>Reading order follows the movie's layout: the controls of one container (a category list, an options page,
    /// a button row) are read together, the containers and controls of a level top to bottom in rows (one whose middle is
    /// above the bottom of the row's first joins the row), a row left to right.</summary>
    void Order(List<ReaderItem> items, AsDisplayObject root)
    {
        if (items.Count < 2) return;
        scratch.Clear();
        groupsUsed = 0;
        Arrange(items, root, scratch, 0);
        items.Clear();
        items.AddRange(scratch);
        scratch.Clear();
        for (int i = 0; i < groupsUsed; i++) { groupPool[i].Items.Clear(); groupPool[i].Key = null; }
        foreach (var l in groupLists) l.Clear();
    }

    // the groups of one level and the groups themselves are kept from read to read
    void Arrange(List<ReaderItem> list, AsDisplayObject under, List<ReaderItem> output, int depth)
    {
        if (groupLists.Count <= depth) groupLists.Add(new List<Group>());
        var groups = groupLists[depth];
        groups.Clear();
        foreach (var it in list)
        {
            // a list row holding buttons comes before them
            if (ReferenceEquals(it.Target, under)) { output.Add(it); continue; }
            var key = ChildOf(it.Target, under);
            Group g = null;
            foreach (var x in groups) if (ReferenceEquals(x.Key, key)) { g = x; break; }
            if (g == null)
            {
                if (groupsUsed == groupPool.Count) groupPool.Add(new Group());
                g = groupPool[groupsUsed++];
                g.Key = key;
                g.Items.Clear();
                groups.Add(g);
            }
            g.Items.Add(it);
        }
        foreach (var g in groups)
        {
            // the part shown: a scrolled page's hidden rows do not push it below the buttons under it
            RectD box = RectD.None, all = RectD.None;
            foreach (var it in g.Items)
            {
                all = all.IsEmpty ? it.Bounds : all.Union(it.Bounds);
                if (!it.Clipped) box = box.IsEmpty ? it.Bounds : box.Union(it.Bounds);
            }
            g.Box = box.IsEmpty ? all : box;
        }
        groups.Sort(static (a, b) => a.Box.Y.CompareTo(b.Box.Y));
        for (int start = 0; start < groups.Count;)
        {
            var first = groups[start].Box;
            int end = start + 1;
            while (end < groups.Count && groups[end].Box.Y + groups[end].Box.H / 2 < first.Y + first.H) end++;
            groups.Sort(start, end - start, ByX.Instance);
            start = end;
        }
        foreach (var g in groups)
        {
            if (g.Items.Count == 1) output.Add(g.Items[0]);
            else Arrange(g.Items, g.Key, output, depth + 1);
        }
    }

    // the ancestor of o (or o) whose parent is under
    static AsDisplayObject ChildOf(AsDisplayObject o, AsDisplayObject under)
    {
        for (var a = o; a != null; a = a.Parent) if (ReferenceEquals(a.Parent, under)) return a;
        return o;
    }

    sealed class ByX : IComparer<Group>
    {
        public static readonly ByX Instance = new();
        public int Compare(Group a, Group b) => a.Box.X.CompareTo(b.Box.X);
    }

    // ---- values ----------------------------------------------------------------------------------------------------------

    /// <summary>Whether a check box, radio button, tab or list row is selected; null for the others.</summary>
    public bool? Checked(ReaderItem it) => it.Role is ReaderRole.CheckBox or ReaderRole.RadioButton or ReaderRole.Tab or ReaderRole.ListItem
        ? Rt.ToBoolean(Get(it.Target, SelectedName)) : null;

    /// <summary>Whether the control takes input: a CLIK component's <c>enabled</c>; a plain button's <c>enabled</c> and
    /// <c>mouseEnabled</c>; an input field's <c>mouseEnabled</c>.</summary>
    public bool Enabled(ReaderItem it) => it.Target switch
    {
        AsSimpleButton sb => sb.enabled && sb.mouseEnabled,
        AsTextField tf => tf.mouseEnabled,
        var o => Get(o, EnabledName) is not false,
    };

    /// <summary>A slider's value, range and step; null for the other roles.</summary>
    public (double Value, double Min, double Max, double Step)? Range(ReaderItem it)
    {
        if (it.Role != ReaderRole.Slider) return null;
        double v = Rt.ToNumber(Get(it.Target, ValueName)), lo = Rt.ToNumber(Get(it.Target, MinName)), hi = Rt.ToNumber(Get(it.Target, MaxName));
        double step = Rt.ToNumber(Get(it.Target, SnapName));
        if (double.IsNaN(step) || step <= 0) step = 1;
        return (v, lo, hi, step);
    }

    /// <summary>Sets a slider's value (clamped to its range, on its step) through its <c>value</c> setter, which moves the
    /// thumb and sends the change event its listeners read (CLIK Slider).</summary>
    public bool SetSlider(ReaderItem it, double value)
    {
        if (Range(it) is not { } r) return false;
        value = Math.Clamp(Math.Round((value - r.Min) / r.Step) * r.Step + r.Min, r.Min, r.Max);
        if (value == r.Value) return false;
        var rt = p.RT;
        rt.Guard("reader slider", null, (rt, it.Target, value), static s => s.rt.SetProperty(s.Target, ValueName, s.value));
        return true;
    }

    /// <summary>An input field's text field (the component's own, or the field itself).</summary>
    public AsTextField InputField(ReaderItem it) => it.Target as AsTextField ?? Get(it.Target, TextFieldName) as AsTextField;

    /// <summary>The value spoken after the name and role: a slider's number, an input field's text (or its length for a
    /// password), a drop-down's choice; "" when there is none.</summary>
    public string Value(ReaderItem it)
    {
        switch (it.Role)
        {
            case ReaderRole.Slider:
                return Range(it) is { } r ? Number(r.Value) : "";
            case ReaderRole.TextInput:
                if (InputField(it) is not { } tf) return "";
                var t = tf.text ?? "";
                if (tf.displayAsPassword) return t.Length == 0 ? "" : t.Length + (t.Length == 1 ? " character" : " characters");
                return t;
            case ReaderRole.DropDown:
                // a drop-down button shows the chosen entry in its label or its own text
                var chosen = Line(Get(it.Target, LabelName));
                return chosen.Length > 0 ? chosen : InnerText(it.Target, false);
            default:
                return "";
        }
    }

    static string Number(double v) => v.ToString(v == Math.Floor(v) ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The line spoken when the control takes the focus: name, role, value and state ("Music volume, slider, 8";
    /// "Mute all, check box, checked"; "Login, button, unavailable").</summary>
    public string Describe(ReaderItem it, int index = -1, int count = 0)
    {
        var sb = new System.Text.StringBuilder();
        if (it.Name.Length > 0) sb.Append(it.Name).Append(", ");
        sb.Append(RoleWord(it.Role));
        var v = Value(it);
        if (v.Length > 0) sb.Append(", ").Append(v);
        if (Checked(it) is { } on)
            sb.Append(it.Role switch { ReaderRole.CheckBox => on ? ", checked" : ", not checked", _ => on ? ", selected" : "" });
        if (!Enabled(it)) sb.Append(", unavailable");
        if (index >= 0 && count > 0) sb.Append(", ").Append(index + 1).Append(" of ").Append(count);
        return sb.ToString();
    }

    public static string RoleWord(ReaderRole r) => r switch
    {
        ReaderRole.CheckBox => "check box",
        ReaderRole.RadioButton => "radio button",
        ReaderRole.Tab => "tab",
        ReaderRole.ListItem => "list item",
        ReaderRole.Slider => "slider",
        ReaderRole.TextInput => "edit text",
        ReaderRole.DropDown => "combo box",
        _ => "button",
    };

    // ---- reads ---------------------------------------------------------------------------------------------------------

    object Get(object target, in Name member)
    {
        if (target == null) return null;
        got = null;
        var rt = p.RT;
        rt.Guard("reader", null, (this, rt, target, member), static s => s.Item1.got = s.rt.GetProperty(s.target, s.member));
        var v = got;
        got = null;
        return Rt.IsNullish(v) ? null : v;
    }

    /// <summary>A movie text as spoken: translated, its markup dropped, its lines joined.</summary>
    string Text(object v) => Raw(v) is { Length: > 0 } s ? TtsSpeaker.PlainText(s) : "";

    /// <summary>The first line of a movie text as spoken (a tooltip's title, a talk button's word over its key hint).</summary>
    string Line(object v)
    {
        if (Raw(v) is not { Length: > 0 } s) return "";
        var plain = HtmlText.Parse(s, true, '\n', literalNewLines: true).Text;
        foreach (var line in plain.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            return TtsSpeaker.PlainText(line);
        return "";
    }

    string Raw(object v)
    {
        if (v is not string s || s.Length == 0 || s == "null" || s == "undefined" || s.StartsWith("[object ", StringComparison.Ordinal)) return "";
        if (s[0] != '$') return s;
        // a key the string table lacks is read as its words ("$s_gameoption_singleriding" -> "gameoption singleriding")
        return p.Translate?.Invoke(s) ?? (s.StartsWith("$s_", StringComparison.Ordinal) ? s[3..].Replace('_', ' ') : s);
    }

    static readonly char[] LineBreaks = { '\r', '\n' };
}
