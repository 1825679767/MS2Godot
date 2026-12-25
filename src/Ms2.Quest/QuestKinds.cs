using System.Text;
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
        var files = packs.List("Xml").Where(n => n.StartsWith("quest/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        var read = new List<(int Id, (int, int, int, int) Row)>[files.Length];
        Ms2.Formats.World.PerFileTable.ForEach(files.Length, i =>
        {
            var list = read[i] = new();
            try
            {
                foreach (var q in XmlRows.Elements(packs, "Xml", files[i], "quest"))
                {
                    var basic = q.Element("basic");
                    int id = FieldMissions.Int(basic["questID"]);
                    if (id == 0) continue;
                    int group = FieldMissions.Int(q.Element("require")["groupID"]);
                    if (basic["locking"] is "1" or "true" or "True") group = 0;
                    list.Add((id, (FieldMissions.Int(basic["questType"]), FieldMissions.Int(basic["repeatable"]), group,
                        QuestTable.ParseGuideType(q.Element("guide")["guideType"]))));
                }
            }
            catch (Exception bad) when (TableXml.Unreadable(bad)) { }
        });
        var rows = new Dictionary<int, (int, int, int, int)>();
        foreach (var list in read) foreach (var (id, row) in list) rows.TryAdd(id, row);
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
