using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Ms2.Formats.Options;

/// <summary>
/// CGraphicOptionTable (client/ms2/graphicoptiontable.cpp), from Table/graphicOption.xml. Load @0x141375e50: each
/// &lt;option name&gt;'s level is the first of option1..option5 that is not 0, counted from 0 ("multisample" keeps all five
/// values instead). The attribute value is read into one int kept across the attributes and the rows (TiXmlElement::Attribute
/// leaves it as it was when the attribute is missing), so a missing attribute repeats the last value read. Each
/// &lt;shadow name&gt; row, read after the options with the same int, gives two levels counted from 0: the first of
/// option1..option5 that is 1 (m_mapShadow1, the simple ground shadow) and the first that is 2 (m_mapShadow2, the real shadow).
/// </summary>
public sealed class GraphicOptionTable
{
    readonly Dictionary<string, int> level = new(StringComparer.Ordinal);     // m_mapLevel
    readonly Dictionary<string, int> shadowSimple = new(StringComparer.Ordinal);   // m_mapShadow1
    readonly Dictionary<string, int> shadowReal = new(StringComparer.Ordinal);     // m_mapShadow2
    public readonly int[] Multisample = new int[5];

    public static GraphicOptionTable Parse(XDocument doc)
    {
        var t = new GraphicOptionTable();
        var root = doc.Root?.Name == "ms2" ? doc.Root : null;
        if (root == null) return t;
        int value = 0;
        foreach (var option in root.Elements("option"))
        {
            string name = (string)option.Attribute("name") ?? "";
            for (int i = 1; i <= 5; i++)
            {
                if (int.TryParse((string)option.Attribute("option" + i), out int v)) value = v;
                if (name == "multisample") t.Multisample[i - 1] = value;
                else if (value != 0)
                {
                    t.level[name] = i - 1;
                    break;
                }
            }
        }
        foreach (var shadow in root.Elements("shadow"))
        {
            string name = (string)shadow.Attribute("name") ?? "";
            bool simpleSet = false, realSet = false;
            for (int i = 1; i <= 5; i++)
            {
                if (int.TryParse((string)shadow.Attribute("option" + i), out int v)) value = v;
                if (value == 1 && !simpleSet) { t.shadowSimple[name] = i - 1; simpleSet = true; }
                if (value == 2 && !realSet) { t.shadowReal[name] = i - 1; realSet = true; }
            }
        }
        return t;
    }

    /// <summary>The level a feature needs (the m_mapLevel lookup); false when the table has none.</summary>
    public bool Supported(string name, int quality) => level.TryGetValue(name, out int min) && quality >= min;

    /// <summary>@0x141376510.</summary>
    public bool IsHdrSupported(int quality) => Supported("hdr", quality);
    /// <summary>
    /// @0x141376580 (graphicoptiontable.cpp:131): sets Unk_GraphicState m_b1f (gameoptionstruct.cpp:1988, 2064), which
    /// Unk_PPGraphicsOptions::IsReflectionEnabled (+0x1f, postprocessingservice.cpp:1249-1258) reads. With it on, a
    /// CPlaneReflectionSetting entity with Enabled set (planereflectionsetting.cpp; postprocessingservice.cpp:1602-1655) turns on
    /// click 7 (SetClickActive, :2163-2185), a second render of the scene through a mirrored camera (CreateMirroredClick and
    /// MirroredRenderStep, :2633-2703; CMirrored3DRenderView, mirrored3drenderview.cpp) that :2900-3005 places at the entity's
    /// point and normal and draws on the nodes named PlaneReflection.
    /// STILL-OPEN: no mirror pass is ported. On KMS and GMS2 data alike (65,742 / 64,083 nif and kf files over Map, Item, Effect,
    /// Npc and Character, every xblock and flat) the only PlaneReflectionSetting entity is in xblock skillmovie2, which only the
    /// development field 99999990 (skill video background) uses, and the only model with a PlaneReflection node is the test
    /// model Map test/checker/checker_ref.nif; no live map, house or item has one. The pass would cost nothing with no mirror on
    /// screen but a second full 3D scene render with one, so it waits for content that needs it.
    /// </summary>
    public bool IsMirrorSupported(int quality) => Supported("mirror", quality);
    /// <summary>@0x1413765f0.</summary>
    public bool IsShimmerSupported(int quality) => Supported("shimmer", quality);

    /// <summary>GetMultisampleValue @0x141376790 (graphicoptiontable.cpp:178-192): the option window's antialiasing index
    /// (multisamplingIdx: 0 off, 1 2x, 2 4x) as the NiDX9Renderer framebuffer mode CreateRendererSized gives the renderer
    /// (ms2renderservice.cpp:601-603): 0, FBMODE_MULTISAMPLES_2 (0x10000), FBMODE_MULTISAMPLES_4 (0x30000); any other index is 0.</summary>
    public static int GetMultisampleValue(int index) => index switch { 1 => 0x10000, 2 => 0x30000, _ => 0 };

    /// <summary>The samples per pixel of a framebuffer mode: FBMODE_MULTISAMPLES_n is (n - 1) &lt;&lt; 16 in bits 16-23
    /// (NiDX9Renderer.h:183-203), 0 = no multisampling (1 sample).</summary>
    public static int MultisampleCount(int fbMode)
    {
        int n = (fbMode >> 16) & 0xff;
        return n == 0 ? 1 : n + 1;
    }

    /// <summary>The &lt;shadow&gt; row names, GetShadowOption's kinds 0-5 (graphicoptiontable.cpp:212-243).</summary>
    public const string MyPC = "myPC", PC = "PC", Monster = "monster", BossMonster = "bossMonster", DropItem = "dropItem",
        MapObject = "mapObject";

    /// <summary>GetShadowOption @0x141376880: the level the row's real shadow needs (m_mapShadow2), 5 (never) without one.
    /// For <see cref="MapObject"/> it is the level at which the sun casts shadows and the field's casters are kept
    /// (MS2LightService::UpdateLightShadow ms2lightservice.cpp:356-385, WorldService::FUN_141bbd490 worldservice_1.cpp:3412-3432).</summary>
    public int ShadowOption(string name) => shadowReal.TryGetValue(name, out int v) ? v : 5;

    /// <summary>GetShadowOptionOffset @0x1413769d0: the level the row's simple ground shadow needs (m_mapShadow1), 0 without one.</summary>
    public int ShadowOptionOffset(string name) => shadowSimple.TryGetValue(name, out int v) ? v : 0;
}
