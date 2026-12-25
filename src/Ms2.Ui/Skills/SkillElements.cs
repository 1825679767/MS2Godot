using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Ui.Skills;

/// <summary>
/// The skills' elements in the client's files, one made when its skill is asked for. SkillDataTable::LoadSkillData
/// (skilloverlapcompare.cpp:1195) reads every ./Data/Xml/SkillData/*.xml at the start (FindSkillFiles :1352, not recursive), the
/// files side by side: here they are read side by side at the first question, which finds where each skill stands, and a skill's
/// element is made from its part of its file, which is read again when the memory of it was let go (1.4 ms for the largest). The GMS2 data keeps one file per skill, skill/&lt;first two digits of the 8-digit
/// id&gt;/&lt;id&gt;.xml, whose name tells the skill: only the files of the skills asked for are read.
/// </summary>
public sealed class SkillElements
{
    readonly PackSet packs;
    readonly Dictionary<uint, string> own = new();              // a skill's own file (GMS2)
    readonly RowFiles rows;                                     // the shared files
    readonly uint[] ids;

    public SkillElements(PackSet packs)
    {
        this.packs = packs;
        var files = Files(packs);
        PerSkill = files.Count > 0 && PerSkillFile.Id(files[0]) != null;
        if (PerSkill)
            foreach (var file in files) own[(uint)long.Parse(PerSkillFile.Id(file), CultureInfo.InvariantCulture)] = file;
        else rows = new RowFiles(packs, files, "skill");        // a later row of an id replaces (AddSkill :1295)
        ids = (PerSkill ? (IEnumerable<uint>)own.Keys : rows.Ids).Order().ToArray();
    }

    /// <summary>The data keeps a file per skill (GMS2).</summary>
    public bool PerSkill { get; }

    /// <summary>The skills' ids, rising.</summary>
    public IReadOnlyList<uint> Ids => ids;

    /// <summary>Whether the files hold skill <paramref name="id"/>.</summary>
    public bool Has(uint id) => own.ContainsKey(id) || rows?.Has(id) == true;

    /// <summary>Skill <paramref name="id"/>'s element, made anew; null for an id the files do not hold.</summary>
    public XElement Element(uint id) =>
        rows != null ? rows.Element(id)
        : own.TryGetValue(id, out var file) ? Document(packs, file)?.Root is { } root && root.Name == "ms2" ? root.Elements("skill").LastOrDefault() : null
        : null;

    /// <summary>A skill file as a document, a skill's own file as the shared files hold it (<see cref="PerSkillFile.Document"/>).
    /// Null for a file the pack does not hold.</summary>
    internal static XDocument Document(PackSet packs, string path) => packs.Exists("Xml", path)
        ? PerSkillFile.Document(path, () => PackXml.Reader(packs.OpenRead("Xml", path)), () => PackXml.Text(packs.Read("Xml", path)))
        : null;

    /// <summary>The skill files in name order.</summary>
    internal static List<string> Files(PackSet packs)
    {
        var files = packs.List("Xml").Where(n => n.StartsWith("skilldata/", StringComparison.OrdinalIgnoreCase)
            && n.IndexOf('/', 10) < 0 && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        return files.Count > 0 ? files
            : packs.List("Xml").Where(n => PerSkillFile.Id(n) != null).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }
}
