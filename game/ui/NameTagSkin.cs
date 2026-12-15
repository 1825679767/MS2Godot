using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// A name tag's background skin (the name tag gem, CGemNametag @0x1405a4ed0 / @0x1405a5060 -> UINameTag::Entity::FUN_141a5f040,
/// uinametag.cpp:374): NameTag.setSkin builds the class nametag_bg_&lt;skin&gt; of the name tag library into m_bgSkin.m_bg
/// (clearSkin first), then sets m_bgSkin.width = textWidth + 120 and m_bgSkin.x = m_name.x + (textWidth - width) * 0.5 + 3, textWidth being
/// m_name.textField.textWidth. No skin leaves m_bg hidden. setData ends with it, so every refresh of the tag runs <see cref="Set"/> again.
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
        float tw = TextWidth(node);
        var skinChild = node.Direct("m_bgSkin");
        node.SetChildWidth(skinChild, tw + Extra, natural);
        float nameX = node.Direct("m_name")?.Base.Origin.X ?? 0;
        node.SetChildX(skinChild, nameX + (tw - (tw + Extra)) * 0.5f + 3);
        return true;
    }

    static void ClearBg(MovieClipNode bg)
    {
        if (bg == null) return;
        for (int i = bg.GetChildCount() - 1; i >= 0; i--) { var c = bg.GetChild(i); bg.RemoveChild(c); c.QueueFree(); }
    }
}
