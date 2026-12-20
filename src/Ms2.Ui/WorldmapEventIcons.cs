using System.Globalization;
using System.Xml.Linq;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>One world map event tag, EventIconInfo (client/ms2/gameeventcli.h:20-31; ctor @0x140ce8dd0, gameeventcli.cpp:1307:
/// field 0, offsets 0, scale 1).</summary>
public sealed record WorldmapEventIcon(uint FieldId, string IconFrame, string EventStr, int OffsetX, int OffsetY, float Scale);

/// <summary>
/// The running world map icon events (GameEventWorldmapIconCli, client/ms2/gameeventcli.cpp:859-898) and the WorldMapManager map
/// they write (m_c8, field id to EventIconInfo). OnStart (@0x140ce4e00) loads the event xml; under its first element every
/// <c>v</c> child that names a field goes to SetEventIconInfo (@0x141b9a300, m_c8[field] = info, the last one wins); vfunc_6
/// (@0x140ce5010) walks the same xml and RemoveEventIconInfo (@0x141b9a360) erases each field, whoever set it. Xml that does not
/// load does nothing (the client asserts and returns). The world map tile reads it through <see cref="Get"/>
/// (WorldMapManager::SetEventScript @0x141b9a390); an open map keeps its tiles until it builds them again, as the client's.
/// </summary>
public sealed class WorldmapEventIcons
{
    public readonly HeldEventContexts<WorldmapIconEvent> Held = new(e => e.Id);

    readonly Dictionary<uint, WorldmapEventIcon> icons = new();

    public WorldmapEventIcons()
    {
        Held.Started += e => { foreach (var i in Load(e.Xml)) icons[i.FieldId] = i; };
        Held.Ended += e => { foreach (var i in Load(e.Xml)) icons.Remove(i.FieldId); };
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    public void Clear()
    {
        Held.Clear();
        icons.Clear();
    }

    public WorldmapEventIcon Get(uint field) => icons.TryGetValue(field, out var i) ? i : null;

    public int Count => icons.Count;

    /// <summary>The icons the xml names, in document order: the <c>v</c> children of the first element; EventIconInfo::Load
    /// (@0x140cea090, gameeventcli.cpp:1422-1430) reads fieldID, iconFrame, eventStr, offsetX, offsetY, scale and keeps the
    /// entry only when the field is not 0.</summary>
    public static IEnumerable<WorldmapEventIcon> Load(string xml)
    {
        XElement root;
        try { root = XDocument.Parse(xml ?? "").Root; }
        catch (System.Xml.XmlException) { yield break; }
        if (root == null) yield break;
        foreach (var v in root.Elements("v"))
        {
            uint field = Num(v, "fieldID", 0u, s => uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : null);
            if (field == 0) continue;
            yield return new WorldmapEventIcon(field, (string)v.Attribute("iconFrame") ?? "", (string)v.Attribute("eventStr") ?? "",
                Num(v, "offsetX", 0, s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : null),
                Num(v, "offsetY", 0, s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : null),
                Num(v, "scale", 1f, s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : null));
        }
    }

    // an absent or unreadable attribute keeps the constructor value
    static T Num<T>(XElement v, string name, T fallback, Func<string, T?> parse) where T : struct =>
        v.Attribute(name)?.Value is { } s && parse(s.Trim()) is { } x ? x : fallback;
}
