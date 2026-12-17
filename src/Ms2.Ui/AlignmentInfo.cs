using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Ms2.Ui;

/// <summary>
/// UICommon::CAlignmentInfo (uicommon.cpp:1685-1826), a dialog's placement record: an align type of
/// <see cref="UiHost.Align"/> (ASDisplayObject::vfunc_1) and the offset from that corner, with the defaults it was made with.
/// </summary>
public sealed class AlignmentInfo
{
    public int Align { get; private set; } = 5;
    public float X { get; private set; }
    public float Y { get; private set; }
    readonly int defaultAlign = 5;
    readonly float defaultX, defaultY;

    /// <summary>The default ctor (@0x1419014c0): top left, no offset.</summary>
    public AlignmentInfo() { }

    /// <summary>@0x141901540: the place and the defaults.</summary>
    public AlignmentInfo(int align, float x, float y)
    {
        Align = defaultAlign = align;
        X = defaultX = x;
        Y = defaultY = y;
    }

    /// <summary>FUN_141901b20 (@0x141901b20).</summary>
    public void Set(int align, float x, float y) { Align = align; X = x; Y = y; }

    /// <summary>FUN_141901cd0 (@0x141901cd0): back to the defaults.</summary>
    public void Reset() { Align = defaultAlign; X = defaultX; Y = defaultY; }

    /// <summary>FUN_1419015e0 (@0x1419015e0): offsetX, offsetY and alignType on the settings file's root element.</summary>
    public void Save(DialogSettings s)
    {
        if (s == null) return;
        s.SetAttr("offsetX", DialogSettings.FormatG(X));
        s.SetAttr("offsetY", DialogSettings.FormatG(Y));
        s.SetAttr("alignType", Align);
    }

    /// <summary>FUN_141901660 (@0x141901660): the three attributes back; false when one of them is missing or does not parse
    /// (the ones read before stay read).</summary>
    public bool Load(DialogSettings s)
    {
        if (s == null) return false;
        bool ok = true;
        if (Float(s.GetAttrText("offsetX")) is float x) X = x; else ok = false;
        if (Float(s.GetAttrText("offsetY")) is float y) Y = y; else ok = false;
        if (s.GetAttrText("alignType") is string a && int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out int al)) Align = al;
        else ok = false;
        return ok;
    }

    static float? Float(string s) =>
        s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? (float)v : null;

    /// <summary>
    /// FUN_141901880 (@0x141901880): which quarter of the stage the dialog's top left corner is in, and the offset from that
    /// corner: top left 5 at the position, top right 6 with x the (at most 0) offset of its right edge, bottom left 7 and
    /// bottom right 8 with the offsets of its bottom / right edges, rounded up.
    /// </summary>
    public void Classify(float x, float y, float windowW, float windowH, float stageW, float stageH)
    {
        float hw = stageW * 0.5f, hh = stageH * 0.5f;
        if (x <= hw && y <= hh) Set(5, x, y);
        else if (x >= hw && y <= hh) Set(6, Math.Min(0f, MathF.Ceiling(x + windowW - stageW)), y);
        else if (x <= hw && y >= hh) Set(7, x, MathF.Ceiling(y + windowH - stageH));
        else if (x >= hw && y >= hh) Set(8, MathF.Ceiling(x + windowW - stageW), MathF.Ceiling(y + windowH - stageH));
        else Set(5, x, y);
    }

    /// <summary>GetAlignFromName (@0x140d01040, gfxutilwrappers.cpp:490), compared without case; any other name is 0 (centre).</summary>
    public static int FromName(string name) => (name ?? "").ToLowerInvariant() switch
    {
        "topleft" => 5,
        "topcenter" => 1,
        "topright" => 6,
        "centerleft" => 3,
        "center" => 0,
        "centerright" => 4,
        "bottomleft" => 7,
        "bottomcenter" => 2,
        "bottomright" => 8,
        _ => 0,
    };

    /// <summary>
    /// UISnowmanEventDialog::FUN_140e96a90 (@0x140e96a90, uisnowmaneventdialog.cpp:512-535): a layout given as XML text; its
    /// root's first child element gives align (<see cref="FromName"/>, a missing one is centre), offsetX and offsetY (kept
    /// when missing or not a number). Null (nothing changes) when the text does not parse or has no such element.
    /// </summary>
    public static (int Align, int X, int Y)? ParseLayout(string text, int x, int y)
    {
        if (string.IsNullOrEmpty(text)) return null;
        XDocument doc;
        try { doc = XDocument.Parse(text); } catch (XmlException) { return null; }
        if (doc.Root?.Elements().FirstOrDefault() is not { } node) return null;
        int align = FromName((string)node.Attribute("align"));
        if ((string)node.Attribute("offsetX") is string sx && int.TryParse(sx, NumberStyles.Integer, CultureInfo.InvariantCulture, out int vx)) x = vx;
        if ((string)node.Attribute("offsetY") is string sy && int.TryParse(sy, NumberStyles.Integer, CultureInfo.InvariantCulture, out int vy)) y = vy;
        return (align, x, y);
    }
}
