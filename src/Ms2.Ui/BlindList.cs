using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Ui;

/// <summary>
/// BlindManager (blindmanager.cpp, 0x140a24e90-0x140a259b0): the account's own block lists, one per type, kept in
/// &lt;account folder&gt;\BlindList.xml. The client loads the file when a channel is chosen (UIServerListDialog, after
/// LoadAccountOption, uiserverlistdialog.cpp:622) and writes it after every block.
/// <para>The types by their users: 0 a chat name (the user, party and group chat lines and the home invite drop a blinded
/// sender: scenestategame.cpp:8385, uimessenger.cpp:2854, uigroupmessenger.cpp:1757, partymanager.cpp:1362);
/// 2 a wall poster's upload id and 3 a design item's id (the report dialog's blocks, uireportdialog.cpp:437/:442; the
/// banner and the merat market hide them: ugcmanager_4.cpp:2319, uimeratmarketdialog.cpp:1749); 4 a real estate page's
/// name (:447); 5 an interact object's text (interactobject.cpp:1624). Nothing in this client blocks type 0 or 5; their
/// entries come from the file.</para>
/// </summary>
public sealed class BlindList
{
    /// <summary>The number of lists (CreateLists).</summary>
    public const int Types = 6;
    /// <summary>The file name in the account folder (Load, Save).</summary>
    public const string FileName = "BlindList.xml";

    readonly Dictionary<string, long>[] lists = NewLists();

    /// <summary>_time64: Load drops the entries whose time has passed by the local clock.</summary>
    public Func<long> LocalNow = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>GetServerTime: IsBlocked compares an entry's time with the server clock.</summary>
    public Func<long> ServerNow = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>CFeatureManager::IsRegionKR: a block lasts a day (0x15180 seconds) there, else for ever (INT64_MAX).</summary>
    public bool RegionKr;
    /// <summary>The file Save writes (Load's); null writes nothing.</summary>
    public string Path { get; private set; }
    /// <summary>Load found the file damaged (Save keeps a copy of it), or there and not readable (Save leaves it alone).</summary>
    bool damaged, unread;

    static Dictionary<string, long>[] NewLists()
    {
        var l = new Dictionary<string, long>[Types];
        for (int i = 0; i < Types; i++) l[i] = new Dictionary<string, long>(StringComparer.Ordinal);   // std::map<CStringW>: exact keys
        return l;
    }

    /// <summary>Load (@0x140a250a0): the lists emptied, then every &lt;ms2&gt;&lt;blind type target time&gt; of
    /// <paramref name="path"/> whose type is 0..5 and whose time has not passed. A missing or unreadable file leaves them
    /// empty. Later saves go to <paramref name="path"/>.</summary>
    public void Load(string path)
    {
        Path = path;
        damaged = unread = false;
        foreach (var l in lists) l.Clear();
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        XDocument doc;
        try { doc = XDocument.Load(path); }
        catch (System.Xml.XmlException) { damaged = true; return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread = true; return; }
        if (doc.Root is not { Name.LocalName: "ms2" } root) { damaged = true; return; }
        long now = LocalNow();
        foreach (var e in root.Elements("blind"))
        {
            int type = Int(e, "type");
            string target = (string)e.Attribute("target") ?? "";
            long time = Int64(e, "time");
            if (type < 0 || type >= Types) continue;
            if (now > time) continue;
            lists[type][target] = time;
        }
    }

    static int Int(XElement e, string name) =>
        int.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    static long Int64(XElement e, string name) =>
        long.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>Save (@0x140a25400): the declaration, the client's comment and one &lt;blind&gt; per entry, type by type.
    /// Whole or not at all, and never over a list that could not be read: every block writes the file, and a block after a
    /// failed load would leave only itself in it.</summary>
    public void Save()
    {
        if (string.IsNullOrEmpty(Path) || unread) return;
        // " data the game reads in; do not edit it by hand " (the client's comment, Korean)
        const string Comment = " \ud30c\uc2f1\ud574\uc11c \uc0ac\uc6a9\ud558\ub294 \ub370\uc774\ud130\uc774\ub2c8 \uc9c1\uc811 \uc218\uc815\ud558\uc9c0 \ub9c8\uc138\uc694 ";
        var root = new XElement("ms2");
        for (int type = 0; type < Types; type++)
            foreach (var (target, time) in lists[type])
                root.Add(new XElement("blind",
                    new XAttribute("type", type.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("target", target),
                    new XAttribute("time", time.ToString(CultureInfo.InvariantCulture))));
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", ""), new XComment(Comment), root);
        try
        {
            if (damaged && File.Exists(Path)) Ms2.Formats.Options.AtomicFile.KeepDamaged(Path);
            Ms2.Formats.Options.AtomicFile.Write(Path, doc.Save);
            damaged = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Block (@0x140a25730): <paramref name="key"/> on list <paramref name="type"/> until a day from now (Korea)
    /// or for ever, then Save. The client's guard lets type 6 through to an index past its six lists; no caller passes it,
    /// and here it is refused like the other bad types.</summary>
    public bool Block(int type, string key)
    {
        if (type < 0 || type >= Types) return false;
        key ??= "";
        lists[type][key] = RegionKr ? LocalNow() + 0x15180 : long.MaxValue;
        Save();
        return true;
    }

    /// <summary>IsBlocked (@0x140a25840): the entry exists and its time is after the server clock.</summary>
    public bool IsBlocked(int type, string key) =>
        type >= 0 && type < Types && lists[type].TryGetValue(key ?? "", out var time) && time > ServerNow();

    /// <summary>BlockId (@0x140a25950): Block of the id's decimal text.</summary>
    public bool BlockId(int type, ulong id) => Block(type, id.ToString(CultureInfo.InvariantCulture));

    /// <summary>IsBlockedId (@0x140a259b0): IsBlocked of the id's decimal text.</summary>
    public bool IsBlockedId(int type, ulong id) => IsBlocked(type, id.ToString(CultureInfo.InvariantCulture));

    /// <summary>The number of entries on a list.</summary>
    public int Count(int type) => type >= 0 && type < Types ? lists[type].Count : 0;
}
