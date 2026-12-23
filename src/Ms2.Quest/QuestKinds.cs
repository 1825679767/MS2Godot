using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
namespace Ms2.Quest;

/// <summary>
/// The quest table columns the quest packets need, read as CQuestData::Load (0x1407495d0) does: basic questType and repeatable,
/// require groupID (which the client keeps only when basic locking is 0) and guide guideType. A quest already read keeps its first definition.
/// </summary>
public static class QuestKinds
{
    public static Dictionary<int, (int Type, int Repeatable, int GroupId, int GuideType)> Load(PackSet packs)
    {
        var rows = new Dictionary<int, (int, int, int, int)>();
        foreach (var entry in packs.List("Xml").Where(n => n.StartsWith("quest/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            XDocument doc;
            try { doc = PackXml.Parse(packs.Read("Xml", entry)); } catch (System.Xml.XmlException) { continue; }
            foreach (var q in doc.Descendants("quest"))
            {
                var basic = q.Element("basic");
                int id = FieldMissions.Int((string)basic?.Attribute("questID"));
                if (id == 0 || rows.ContainsKey(id)) continue;
                int group = FieldMissions.Int((string)q.Element("require")?.Attribute("groupID"));
                if ((string)basic.Attribute("locking") is "1" or "true" or "True") group = 0;
                rows[id] = (FieldMissions.Int((string)basic.Attribute("questType")), FieldMissions.Int((string)basic.Attribute("repeatable")), group,
                    QuestTable.ParseGuideType((string)q.Element("guide")?.Attribute("guideType")));
            }
        }
        return rows;
    }

    /// <summary>
    /// <see cref="Load"/> started on a pool thread, for a lookup on the game's main thread. The read parses every quest file
    /// (about 80 ms); done lazily on the first lookup it was a long frame of play (the first quest a level-up started). Started
    /// when the game server is entered, it is done behind the loading screen; a lookup before then waits for the rest of it.
    /// </summary>
    public sealed class Background
    {
        readonly Task<Dictionary<int, (int Type, int Repeatable, int GroupId, int GuideType)>> rows;
        readonly Action<Exception> failed;
        Exception error;
        int reported;

        /// <param name="load">the read (<see cref="Load"/> of the game's packs); <paramref name="failed"/> gets its exception
        /// once, on the thread of the first lookup after it (the game's main thread, never the pool thread), and the lookup
        /// then finds no quest.</param>
        public Background(Func<Dictionary<int, (int Type, int Repeatable, int GroupId, int GuideType)>> load, Action<Exception> failed)
        {
            this.failed = failed;
            rows = Task.Run(() =>
            {
                try { return load(); }
                catch (Exception e) { error = e; return new Dictionary<int, (int, int, int, int)>(); }
            });
        }

        /// <summary>The read has ended (a lookup will not wait).</summary>
        public bool Done => rows.IsCompleted;

        public (int Type, int Repeatable, int GroupId, int GuideType)? Get(int questId)
        {
            var table = rows.GetAwaiter().GetResult();
            if (error != null && Interlocked.Exchange(ref reported, 1) == 0) failed?.Invoke(error);
            return table.TryGetValue(questId, out var r) ? r : null;
        }
    }
}
