using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2.Ui.Guide;

/// <summary>
/// The guide texts (UIGuideEvent::LoadGuideStrings, uiguideeventarrow.cpp @0x14195b970): Xml.m2d's
/// String/&lt;locale&gt;/stringGuide.xml. The client asks for String/stringGuide.xml (FUN_14071ae20,
/// unit_14071a5b0_datapathbuilders.cpp:129) and the pack reads the locale path first (CPackFile::Read,
/// ms2filestring.cpp:357). Every &lt;key&gt; the client's locale and features make available (IsElementAvailable) fills
/// the texts with its name — "\n" written as backslash-n turned into a line break, the object words replaced
/// (CReservedWordTable::ReplaceObjectWords, as every string table load does) — and, with a voiceID, the voices; a later
/// key of the same id wins (CAtlMap::SetAt). A missing file or a root that is not &lt;ms2&gt; leaves it empty, as the
/// client's does (it logs the latter). GetGuideText runs the value words on every read, which the pane owns.
/// </summary>
public sealed class GuideStrings
{
    readonly Dictionary<uint, string> texts = new();
    readonly Dictionary<uint, string> voices = new();

    /// <summary>The tables built this run, per data folder and language (the client builds one per run).</summary>
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, GuideStrings>> shared = new();

    /// <summary>The strings of <paramref name="packs"/> in <paramref name="language"/>, built on the first call.</summary>
    public static GuideStrings Shared(PackSet packs, string language) =>
        packs == null ? new() : shared.GetOrCreateValue(packs).GetOrAdd(language ?? "", l => Load(packs, l));

    /// <summary>The strings of <paramref name="packs"/> in <paramref name="language"/>, read from its file.</summary>
    public static GuideStrings Load(PackSet packs, string language)
    {
        var s = new GuideStrings();
        if (packs == null) return s;
        var path = new[] { $"String/{GameStrings.Folder(packs, language)}/stringGuide.xml", "String/stringGuide.xml" }.FirstOrDefault(p => packs.Exists("Xml", p));
        if (path == null) return s;
        TableXml.Node root;
        try { root = TableXml.Read(packs, "Xml", path).Root; }
        catch (Exception bad) when (TableXml.Unreadable(bad)) { return s; }
        if (!root.Is("ms2")) return s;
        var words = new ReservedWords(new GameStrings(packs, language), null);
        foreach (var k in root.Elements("key"))
        {
            if (!FeatureElements.IsAvailable(packs, k)) continue;
            int id = 0;
            GuideXml.UInt(k, "id", ref id);
            var name = k["name"] ?? "";
            var voice = k["voiceID"] ?? "";
            if (name.Length != 0)
            {
                name = name.Replace("\\n", "\n");
                if (name.Contains('$')) name = words.ReplaceObjectWords(name);
                s.texts[(uint)id] = name;                       // CAtlMap::SetAt: a later key of the id wins
            }
            if (voice.Length != 0) s.voices[(uint)id] = voice;
        }
        return s;
    }

    /// <summary>The text of an id (GetGuideText's lookup, before the value words), "" when it has none.</summary>
    public string Text(uint id) => texts.TryGetValue(id, out var t) ? t : "";

    /// <summary>GetGuideVoice: the voice file of an id, "" when it has none.</summary>
    public string Voice(uint id) => voices.TryGetValue(id, out var v) ? v : "";

    /// <summary>The text ids in id order.</summary>
    public IEnumerable<uint> Ids => texts.Keys.OrderBy(id => id);
}
