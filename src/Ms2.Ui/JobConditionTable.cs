using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Ui;

/// <summary>
/// CJobConditionTable (@0x140636000 Load, @0x1406360a0 LoadFile, jobconditiontable.cpp): Table/jobConditionTable.xml, one
/// <c>&lt;condition npcID moveFieldID movePortalID jobCode/&gt;</c> row per job change npc. The world map reads the field a
/// shadow gate npc (kind 0x55) moves the player to.
/// </summary>
public sealed class JobConditionTable
{
    /// <summary>NpcJobData (0x28 bytes): m_nMoveFieldId, m_nMovePortalId and m_nJobCode, the ctor's defaults 0, 0 and 200.</summary>
    public sealed record NpcJobData(uint MoveFieldId, int MovePortalId, int JobCode);

    readonly Dictionary<int, NpcJobData> rows = new();

    /// <param name="available">IsElementAvailable on each &lt;condition&gt; row.</param>
    public JobConditionTable(XDocument doc, Func<XElement, bool> available)
    {
        if (doc?.Root?.Name.LocalName != "ms2") return;   // LoadFile: the root must be <ms2> (jobconditiontable.cpp:67)
        foreach (var e in doc.Root.Elements("condition"))
        {
            if (!available(e)) continue;
            int npc = Int(e, "npcID", 0);
            if (npc == 0) continue;
            rows[npc] = new NpcJobData((uint)Int(e, "moveFieldID", 0), Int(e, "movePortalID", 0), Int(e, "jobCode", 200));   // m_map.SetAt: a later row replaces
        }
    }

    /// <summary>XmlGetAttr leaves the member at its default for a missing or empty attribute.</summary>
    static int Int(XElement e, string name, int def) =>
        int.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

    /// <summary>GetData (@0x1406362f0): the npc's row, null when it has none.</summary>
    public NpcJobData GetData(int npcId) => rows.TryGetValue(npcId, out var d) ? d : null;

    public int Count => rows.Count;
}
