using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// A name tag's background skin (the name tag gem, CGemNametag @0x1405a4ed0 / @0x1405a5060 -> UINameTag::Entity::FUN_141a5f040,
/// uinametag.cpp:374): NameTag.setSkin builds the class nametag_bg_&lt;skin&gt; of the name tag library into m_bgSkin.m_bg
/// (clearSkin first), then sets m_bgSkin.width = textWidth + 120 and m_bgSkin.x = m_name.x + (textWidth - width) * 0.5 + 3, textWidth being
/// m_name.textField.textWidth. No skin leaves m_bg hidden. setData ends with it, so every refresh of the tag runs <see cref="Set"/> again.
/// Both values are the client's after setData has auto-sized the name (NameTag sets m_name.autoSize = "center"):
/// - textWidth is in the tag's units: the CLIK Label m_name sits at scaleX 2 and its COUNTER_SCALE constraints scale the text
///   field by 1 / 2 (Constraints.update, getXAdjust), so the field draws and measures at the tag's scale (<see cref="StageTextWidth"/>);
/// - m_name.x is the auto-sized label's: Label.alignForAutoSize keeps the label's centre and takes the width
///   ceil(textWidth + left + right + 5) (calculateWidth; left + right = 0 for this field), so x = centre - width / 2
///   (<see cref="NameX"/>). The authored x (-120) is the 240-wide label before any text.
/// So the skin is textWidth + 120 wide and centred on the name, 3 units to the right less half the ceil's rounding.
/// m_bgSkin (the Nameplate class) has a scale9 grid, so the width does not stretch the banner: its ends keep their size and the
/// grid's middle column takes the rest (<see cref="Grid"/>).
/// </summary>
public sealed class NameTagSkin
{
    const string Library = "commonNameTag";
    /// <summary>The widening the AS3 gives the skin beyond the name's text width.</summary>
    public const float Extra = 120;
    string built = "";
    float natural;                         // the built skin's box width inside m_bgSkin (the timeline box does not hold it)
    float slicedSx = float.NaN;            // the grid x scale the class was last built through (NaN: built plain)
    Rect2 box;                             // the built skin's box in m_bgSkin's space (the grid's bounds)

    /// <summary>NameTag.getTextWidth: the name line's text width (0 without a field).</summary>
    public static float TextWidth(MovieClipNode node)
    {
        foreach (var c in node?.FindClip("m_name")?.AllClips() ?? []) foreach (var t in c.TextFields) return t.TextWidth;
        return 0;
    }

    /// <summary>NameTag.getTextWidth as the client measures it: the field's text width (<see cref="TextWidth"/>, in m_name's
    /// own units) times m_name's x scale, as the COUNTER_SCALE Label leaves the field unscaled in the tag.</summary>
    public static float StageTextWidth(MovieClipNode node) =>
        TextWidth(node) * Math.Abs(node?.Direct("m_name")?.Base.X.X ?? 1);

    /// <summary>m_name.x after Label.alignForAutoSize ("center"): the label keeps its centre (the name field's box centre in the
    /// tag) and is ceil(textWidth + 5) wide (calculateWidth). <paramref name="stageTextWidth"/> is <see cref="StageTextWidth"/>.</summary>
    public static float NameX(MovieClipNode node, float stageTextWidth) => NameCentre(node) - MathF.Ceiling(stageTextWidth + 5) * 0.5f;

    /// <summary>The centre of the name field's box in the tag's units (the label's centre, which auto-size keeps: TextNode.AutoSizeCenter
    /// resizes the box about it).</summary>
    public static float NameCentre(MovieClipNode node)
    {
        var name = node?.Direct("m_name");
        if (name?.Node is not MovieClipNode clip) return 0;
        foreach (var f in clip.Children)
            if (f.Name == "textField" && f.Node is TextNode t)
                return (name.Base * (f.Base * new Vector2(t.Bounds.Position.X + t.Bounds.Size.X * 0.5f, 0))).X;
        return name.Base.Origin.X;
    }

    /// <summary>The class a skin id names (getCacheClass(nametag_bg_ + skin)).</summary>
    public static string ClassOf(string skin) => "nametag_bg_" + skin;

    /// <summary>setSkin. <paramref name="skin"/> is the gem id as text or empty. True when the skin is shown.</summary>
    public bool Set(MovieClipNode node, UiMovie movie, float scale, string skin)
    {
        var skinChild = node?.Direct("m_bgSkin");
        if (skinChild?.Node is not MovieClipNode bgSkin) return false;
        if (string.IsNullOrEmpty(skin))
        {
            if (built.Length == 0 && !skinChild.Node.Visible && skinChild.Last < 0) return false;
            ClearBg(bgSkin.FindClip("m_bg"));
            HideDummy(bgSkin);
            built = ""; natural = 0; slicedSx = float.NaN;
            node.SetNamedVisible("m_bgSkin", false);
            return false;
        }
        var bgChild = bgSkin.Direct("m_bg");
        var bg = bgChild?.Node as MovieClipNode ?? bgSkin.FindClip("m_bg");
        HideDummy(bgSkin);
        if (bg == null || movie == null)
        {
            ClearBg(bg);
            built = ""; natural = 0; slicedSx = float.NaN;
            node.SetNamedVisible("m_bgSkin", false);
            return false;
        }
        string cls = ClassOf(skin);
        var grid = Grid(skinChild, bgChild);
        var made = bg.GetChildCount() > 0 ? bg.GetChild(0) as MovieClipNode : null;
        if (built != cls || made == null)
        {
            ClearBg(bg);
            // ShapeNode's constructor only checks nine != null and nine.Chain (not Bounds or Sx, read at _Draw), so build
            // once with the Chain grid, measure its authored bounds, and fill Bounds/Sx on each shape in place below.
            made = Make(movie, cls, scale, grid);
            if (made == null)
            {
                built = ""; natural = 0; slicedSx = float.NaN;
                node.SetNamedVisible("m_bgSkin", false);
                return false;
            }
            bg.AddChild(made);
            built = cls; slicedSx = float.NaN;
            var r = made.ContentRect() ?? new Rect2();
            var at = bgChild?.Base ?? Transform2D.Identity;
            box = new Rect2(at * r.Position, Vector2.Zero)
                .Expand(at * new Vector2(r.End.X, r.Position.Y))
                .Expand(at * new Vector2(r.Position.X, r.End.Y))
                .Expand(at * r.End);
            natural = box.Size.X;
        }
        if (bgChild == null || !bgChild.Node.Visible || bgChild.Last < 0) bgSkin.SetNamedVisible("m_bg", true);
        float tw = StageTextWidth(node), width = tw + Extra;
        float x = NameX(node, tw) + (tw - width) * 0.5f + 3;
        if (grid != null && natural > 0.0001f)
        {
            // Scaleform keeps m_bgSkin's scaled matrix (S9gMatrix = (sx, sy)) and maps shapes under it through its scale9 grid
            // with the full nested matrix chain (Scale9GridData::ShapeMtx, sfr_render_03f.cpp:534; Scale9GridInfo::Transform,
            // sfr_render_05e.cpp:162); width changes update each shape's NineCtx in place without rebuilding the subtree.
            float sx = width / natural;
            if (sx != slicedSx)
            {
                UpdateShapes(made, box, sx);
                slicedSx = sx;
            }
            var target = new Transform2D(new Vector2(sx, 0), new Vector2(0, grid.Sy), new Vector2(x, skinChild.Base.Origin.Y));
            bool changed = skinChild.Base != target || skinChild.Node.Transform != target;
            if (changed) skinChild.Base = target;
            if (!skinChild.Node.Visible || skinChild.Last < 0) node.SetNamedVisible("m_bgSkin", true);
            else if (changed) node.GotoFrame(node.Frame);
        }
        else
        {
            if (!skinChild.Node.Visible || skinChild.Last < 0) node.SetNamedVisible("m_bgSkin", true);
            node.SetChildWidth(skinChild, width, natural);
            node.SetChildX(skinChild, x);
        }
        return true;
    }

    static MovieClipNode Make(UiMovie movie, string cls, float scale, NineCtx nine) =>
        movie.BuildClass(cls, scale, scale, nine) ?? movie.External(Library)?.BuildClass(cls, scale, scale, nine);

    static void HideDummy(MovieClipNode bgSkin)
    {
        if (bgSkin.Direct("m_dummy") is { } d && (d.Node.Visible || d.Last >= 0)) bgSkin.SetNamedVisible("m_dummy", false);
    }

    static void UpdateShapes(MovieClipNode clip, Rect2 bounds, float sx)
    {
        for (int i = 0, n = clip.Children.Count; i < n; i++)
        {
            var ch = clip.Children[i].Node;
            if (ch is ShapeNode { Nine: { } g } s)
            {
                g.Bounds = bounds;
                g.Sx = sx;
                s.QueueRedraw();
            }
            else if (ch is MovieClipNode sub) UpdateShapes(sub, bounds, sx);
        }
    }

    /// <summary>
    /// The grid the skin class is drawn through, null when m_bgSkin is not drawn sliced. m_bgSkin is the Nameplate class, a sprite
    /// with a scale9 grid, and Scaleform slices the shapes of the clips added under it as its own (Scale9GridInfo::Transform,
    /// sfr_render_05e.cpp:162): the banner's ends keep their size and the grid's middle column takes the width. The y scale is
    /// the placement's; <see cref="NineCtx.Chain"/> starts at m_bg's matrix in m_bgSkin and accumulates every nested child's
    /// matrix (Scale9GridData::ShapeMtx, sfr_render_03f.cpp:534) so mirrored, scaled, and rotated ornaments stay anchored and
    /// non-origin classes keep Scaleform's Bounds.Position.X * Sx edge. Bounds and Sx are filled in place after the built
    /// class's visible box is measured (calcMeshKey sfr_render_03f.cpp:553, TreeContainer::NodeData::PropagateUp
    /// sfr_render_03c.cpp:676: setSkin hides m_dummy, so the grid's bounds are the built class's box, not the symbol's).
    /// </summary>
    static NineCtx Grid(MovieClipNode.Child skin, MovieClipNode.Child bg)
    {
        if (skin is not { Static9: true, Node: MovieClipNode clip } || clip.Symbol?["scale9"] is not { } g9) return null;
        double sy = skin.Def?["matrix"] is { } m ? Math.Abs(UiBuilder.F(m["d"], 1)) : 1;
        return new NineCtx { Grid = UiBuilder.Rc(g9), Sx = 1, Sy = (float)sy, Chain = bg?.Base ?? Transform2D.Identity };
    }

    static void ClearBg(MovieClipNode bg)
    {
        if (bg == null) return;
        for (int i = bg.GetChildCount() - 1; i >= 0; i--) { var c = bg.GetChild(i); bg.RemoveChild(c); c.QueueFree(); }
    }
}
