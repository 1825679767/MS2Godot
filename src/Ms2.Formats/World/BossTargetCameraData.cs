using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// CBossTargetCameraData (camera.cpp:578-600, vfunc_1): the field camera file's &lt;defaultCamera type="BossTarget"&gt;. CCameraMgr
/// LoadMapCamera (@0x140aebb30, camera.cpp:1859-1899) builds a CMapCameraData from the field's &lt;camera&gt;, and when the field
/// sets useFileSetting it opens camera/map/%08d.xml: an ms2 root and its first defaultCamera child; a type of "bosstarget"
/// (any case) copies the map data into a CBossTargetCameraData (mode 0x12) and reads the element over it. The attribute
/// names are matched exactly (TiXmlElement::Attribute, tinyxml.cpp:1464): the files' lowercase "zoomout" is not "zoomOut",
/// so zoomOut keeps its default. Ms2.Ui.BossTargetCamera runs the mode on it (vfunc_36).
/// </summary>
public sealed class BossTargetCameraData
{
    public float Distance = 1100f, HAngleDeg = 45f, VAngleDeg = 30f, ZoomOutHeightOffset = 60f, ZoomInHeightOffset = 95f;
    public float DistanceOffset = 500f;
    public float DetachDistance = 800f;
    public float ViewOffsetZ = 200f;
    public float ZoomOut = 2000f;
    public float LerpSpeedMin = 0.001f, LerpSpeedMax = 0.005f;
    public float LerpDelayDistanceMin = 1000f, LerpDelayDistanceMax = 2000f;

    /// <summary>The pack entry of a field's camera file in the Xml archive (GetXmlPath("Camera", "Map") + %08d.xml).</summary>
    public static string EntryOf(int fieldId) => $"camera/map/{fieldId:D8}.xml";

    /// <summary>The entry the client opens: the locale folder in front of the file name first (GetLocalePath; the Chinese data holds
    /// the concert field's file as camera/map/cn/02000064.xml only), then <see cref="EntryOf"/>. Null when the data has neither.</summary>
    public static string Resolve(PackSet packs, int fieldId)
    {
        bool Exists(string e) => packs.Exists("Xml", e);
        return TablePath.ResolveEntry(Exists, EntryOf(fieldId), TablePath.Region(Exists));
    }

    /// <summary>The field's boss target camera, or null: the field does not set useFileSetting, has no file, or the file's
    /// defaultCamera is another type (the map camera then runs mode 2, the follow mode, as before).</summary>
    public static BossTargetCameraData Load(PackSet packs, FieldData field)
    {
        if (field == null || !field.Camera.UseFileSetting) return null;
        var entry = Resolve(packs, field.Id);
        if (entry == null) return null;
        var root = PackXml.Parse(packs.Read("Xml", entry))?.Root;
        if (root == null || root.Name.LocalName != "ms2") return null;
        var e = root.Element("defaultCamera");     // TiXmlNode::FirstChild("defaultCamera"): the files' comment comes first
        if (e == null) return null;
        if (!string.Equals((string)e.Attribute("type"), "bosstarget", StringComparison.OrdinalIgnoreCase)) return null;
        var c = field.Camera;
        var d = new BossTargetCameraData
        {
            Distance = c.Distance, HAngleDeg = c.HAngleDeg, VAngleDeg = c.VAngleDeg,
            ZoomOutHeightOffset = c.ZoomOutHeightOffset, ZoomInHeightOffset = c.ZoomInHeightOffset,
        };
        Read(e, "distance", ref d.Distance);
        Read(e, "hAngle", ref d.HAngleDeg);
        Read(e, "vAngle", ref d.VAngleDeg);
        Read(e, "zoomOutHeightOffset", ref d.ZoomOutHeightOffset);
        Read(e, "zoomInHeightOffset", ref d.ZoomInHeightOffset);
        Read(e, "distanceOffset", ref d.DistanceOffset);
        Read(e, "detachDistance", ref d.DetachDistance);
        Read(e, "viewOffsetZ", ref d.ViewOffsetZ);
        Read(e, "zoomOut", ref d.ZoomOut);
        Read(e, "lerpSpeedMin", ref d.LerpSpeedMin);
        Read(e, "lerpSpeedMax", ref d.LerpSpeedMax);
        Read(e, "lerpDelayDistanceMin", ref d.LerpDelayDistanceMin);
        Read(e, "lerpDelayDistanceMax", ref d.LerpDelayDistanceMax);
        return d;
    }

    static void Read(XElement e, string name, ref float v)
    {
        if (float.TryParse((string)e.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) v = f;
    }
}
