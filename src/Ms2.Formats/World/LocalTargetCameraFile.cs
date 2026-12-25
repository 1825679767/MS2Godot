using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// The &lt;localTargetCamera&gt; rows of a field's camera file (camera/map/%08d.xml), as CameraMgr::LoadMapLocalTargetCamera
/// (@0x140aec0e0, camera.cpp:1768-1810) reads them: an ms2 root, each localTargetCamera child with a nonzero id, its fov,
/// rotation, targetDistance and offsetPosition read over a copy of the field's local camera of that id (an attribute that is
/// missing keeps the copy's value). The field load runs it only when the field sets useFileSetting (WorldService,
/// worldservice_1.cpp:6951-6952: CFieldDataCli m_bUseFileSetting).
/// </summary>
public static class LocalTargetCameraFile
{
    /// <summary>One row: the local camera id and the values it sets (null: the attribute is missing).</summary>
    public sealed record Entry(int Id, float? Fov, Vector3? Rotation, float? TargetDistance, Vector3? OffsetPosition);

    /// <summary>The field's rows in the file's order; empty when the field does not set useFileSetting or has no file.</summary>
    public static List<Entry> Load(PackSet packs, FieldData field)
    {
        if (field == null || !field.Camera.UseFileSetting) return new();
        var entry = BossTargetCameraData.Resolve(packs, field.Id);
        if (entry == null) return new();
        return Parse(PackXml.Parse(packs.Read("Xml", entry)));
    }

    public static List<Entry> Parse(XDocument doc)
    {
        var list = new List<Entry>();
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2") return list;
        foreach (var e in root.Elements("localTargetCamera"))
        {
            // XmlGetAttr(.., "id", unsigned): a missing or zero id skips the row
            if (!uint.TryParse((string)e.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) || id == 0) continue;
            list.Add(new Entry((int)id, Float(e, "fov"), Point(e, "rotation"), Float(e, "targetDistance"), Point(e, "offsetPosition")));
        }
        return list;
    }

    static float? Float(XElement e, string name)
        => (string)e.Attribute(name) is { } s ? (float)ArgumentFormat.Atof(s) : null;

    /// <summary>The "x, y, z" point: the comma-separated tokens (empty ones skipped), atof of the first three; fewer than three
    /// keep the value.</summary>
    static Vector3? Point(XElement e, string name)
    {
        if ((string)e.Attribute(name) is not { } s) return null;
        var t = s.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length < 3) return null;
        return new Vector3((float)ArgumentFormat.Atof(t[0]), (float)ArgumentFormat.Atof(t[1]), (float)ArgumentFormat.Atof(t[2]));
    }
}
