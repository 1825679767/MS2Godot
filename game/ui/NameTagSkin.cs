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
/// </summary>
public sealed class NameTagSkin
{
    const string Library = "commonNameTag";
    /// <summary>The widening the AS3 gives the skin beyond the name's text width.</summary>
    public const float Extra = 120;
    string built = "";
    float natural;                         // the built skin's box width inside m_bgSkin (the timeline box does not hold it)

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
        var bgSkin = node?.FindClip("m_bgSkin");
        if (bgSkin == null) return false;
        var bg = bgSkin.FindClip("m_bg");
        bgSkin.SetNamedVisible("m_dummy", false);
        if (string.IsNullOrEmpty(skin) || bg == null || movie == null)
        {
            ClearBg(bg);
            built = ""; natural = 0;
            node.SetNamedVisible("m_bgSkin", false);
            return false;
        }
        string cls = ClassOf(skin);
        if (built != cls || bg.GetChildCount() == 0)
        {
            ClearBg(bg);
            var made = movie.BuildClass(cls, scale) ?? movie.External(Library)?.BuildClass(cls, scale);
            if (made == null) { built = ""; node.SetNamedVisible("m_bgSkin", false); return false; }
            bg.AddChild(made);
            built = cls;
            natural = (made.ContentRect()?.Size.X ?? 0) * Math.Abs(bgSkin.Direct("m_bg")?.Base.X.X ?? 1);
        }
        node.SetNamedVisible("m_bgSkin", true);
        bgSkin.SetNamedVisible("m_bg", true);
        float tw = StageTextWidth(node);
        var skinChild = node.Direct("m_bgSkin");
        node.SetChildWidth(skinChild, tw + Extra, natural);
        node.SetChildX(skinChild, NameX(node, tw) + (tw - (tw + Extra)) * 0.5f + 3);
        return true;
    }

    static void ClearBg(MovieClipNode bg)
    {
        if (bg == null) return;
        for (int i = bg.GetChildCount() - 1; i >= 0; i--) { var c = bg.GetChild(i); bg.RemoveChild(c); c.QueueFree(); }
    }
}
