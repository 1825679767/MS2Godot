using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.World;

namespace Ms2.Ui;

public sealed partial class GameTables
{
    /// <summary>The rows the server's string update events brought (GameEventUpdateStringCli::OnStart @0x140ce4a20,
    /// client/ms2/gameeventcli.cpp:798): asked before the files' rows.</summary>
    sealed class UpdatedStrings
    {
        public readonly Dictionary<string, string> Common = new(StringComparer.Ordinal);
        public readonly Dictionary<int, Dictionary<string, string>> Items = new();
        public readonly Dictionary<uint, Dictionary<ushort, Dictionary<string, string>>> Levels = new();
        public readonly Dictionary<int, string> SkillNames = new();
        public readonly Dictionary<int, MailTexts.SystemMail> Mails = new();
    }

    // replaced whole, so a thread that reads it sees finished tables; null without an update, the usual case
    volatile UpdatedStrings updated;

    /// <summary>
    /// One event's xml (its root's name does not matter): stringCommon's keys (CommonString::LoadStrings, commonutil), the item and skill
    /// descriptions (CStringTable::LoadDescEntries @0x141815a20), the additional effects' (LoadLevelDescEntries @0x141815b30, one row a
    /// level) and the system mails (systemmailcontent.cpp:120). An unavailable row is skipped, a row replaces the whole one it names, and
    /// "\\n" is a line break. An empty or broken xml changes nothing.
    /// </summary>
    public void TakeStringUpdate(string xml)
    {
        xml = xml?.Trim();
        if (string.IsNullOrEmpty(xml)) return;
        XElement root;
        try { root = XDocument.Parse(xml).Root; }
        catch (System.Xml.XmlException) { return; }
        var u = new UpdatedStrings();
        if (updated is { } had)
        {
            foreach (var (k, v) in had.Common) u.Common[k] = v;
            foreach (var (k, v) in had.Items) u.Items[k] = v;
            foreach (var (k, v) in had.Levels) u.Levels[k] = new(v);
            foreach (var (k, v) in had.SkillNames) u.SkillNames[k] = v;
            foreach (var (k, v) in had.Mails) u.Mails[k] = v;
        }
        foreach (var e in Rows("stringCommon"))
            if ((string)e.Attribute("id") is { Length: > 0 } id) u.Common[id] = Text(e, "value");
        foreach (var e in Rows("itemDescription"))
            u.Items[Number(e, "id")] = Tags(e, Ms2.Ui.Items.ItemDescriptionTable.Tags);
        foreach (var e in Rows("additionalDescription"))
        {
            uint id = (uint)Number(e, "id");
            if (!u.Levels.TryGetValue(id, out var levels)) u.Levels[id] = levels = new();
            levels[e.Attribute("level") is { } l ? (ushort)ReservedWords.Atoi((string)l) : (ushort)1] = Tags(e, SkillDescTags);
        }
        foreach (var e in Rows("skillDescription")) u.SkillNames[Number(e, "id")] = Text(e, "name");
        foreach (var e in root.Element("systemMailContent")?.Elements("mail") ?? Enumerable.Empty<XElement>())
        {
            int id = Number(e, "id");
            u.Mails[id] = new MailTexts.SystemMail(id, (string)e.Attribute("sender") ?? "", (string)e.Attribute("subject") ?? "", (string)e.Attribute("content") ?? "");
        }
        SetUpdated(u);

        IEnumerable<XElement> Rows(string table) =>
            root.Element(table)?.Elements("key").Where(e => packs == null || FeatureElements.IsAvailable(packs, e)) ?? Enumerable.Empty<XElement>();
        static int Number(XElement e, string a) => ReservedWords.Atoi((string)e.Attribute(a) ?? "");
        static string Text(XElement e, string a) => ((string)e.Attribute(a) ?? "").Replace("\\n", "\n");
        static Dictionary<string, string> Tags(XElement e, string[] tags)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var t in tags)
                if (Text(e, t) is { Length: > 0 } v) d[t] = v;
            return d;
        }
    }

    /// <summary>Takes every updated row out: the files' texts are read again.</summary>
    public void ClearStringUpdates()
    {
        if (updated != null) SetUpdated(null);
    }

    void SetUpdated(UpdatedStrings u)
    {
        lock (itemDescTexts)
        {
            updated = u;
            itemDescTexts.Clear();
        }
    }

    /// <summary>The system mail a string update brought, null without one.</summary>
    public MailTexts.SystemMail UpdatedMail(int id) => updated?.Mails.GetValueOrDefault(id);

    /// <summary>The rows of an additional effect with the updated levels over the files'.</summary>
    SortedDictionary<ushort, Dictionary<string, string>> WithUpdatedLevels(uint id, SortedDictionary<ushort, Dictionary<string, string>> file)
    {
        if (updated is not { } u || !u.Levels.TryGetValue(id, out var levels)) return file;
        var all = file == null ? new SortedDictionary<ushort, Dictionary<string, string>>() : new(file);
        foreach (var (lv, row) in levels) all[lv] = row;
        return all;
    }
}
