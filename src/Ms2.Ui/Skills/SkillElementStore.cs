using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2.Ui.Skills;

/// <summary>
/// The install's cache file of the skill files' elements (<see cref="SkillElements"/>): the skill tables read a skill from it
/// at the skill's first lookup, instead of all 9,400-9,900 skills from the pack's files in every session's first field load.
/// </summary>
public static class SkillElementStore
{
    const string CachePiece = "skillelements";
    static string CacheBuild => CacheStore.Build(typeof(SkillElementStore).Assembly, typeof(SkillElements).Assembly);

    /// <summary>The elements from the pack set's cache store; null without a store or with the cache off (the tables then
    /// read the files), and when the files cannot be read.</summary>
    public static SkillElements Open(PackSet packs)
    {
        if (packs == null || CacheStore.Of?.Invoke(packs) is not { } store || CacheStore.Mode == "off") return null;
        try
        {
            var bytes = store.Get(CachePiece, "", CacheBuild, () => Block(packs), static b => b, static b => { _ = new SkillElements(b); return b; },
                static (a, b) => a.AsSpan().SequenceEqual(b) ? null : "the elements differ", out var outcome);
            CacheStore.Logged?.Invoke(outcome);
            return new SkillElements(bytes);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Writes the cache file at setup; true when it was built.</summary>
    public static bool BuildCache(PackSet packs, CacheStore cache) =>
        packs != null && cache.Ensure(CachePiece, "", CacheBuild, () => Block(packs), static b => b);

    /// <summary>The block of every skill file's elements, in the files' order (a later row of an id replaces).</summary>
    internal static byte[] Block(PackSet packs)
    {
        var w = new SkillElements.Writer();
        foreach (var path in GameTables.SkillFiles(packs))
            if (Document(packs, path)?.Root is { } root && root.Name == "ms2")
                foreach (var skill in root.Elements("skill")) w.Add(Xml.UInt(skill, "id"), skill);
        return w.End();
    }

    /// <summary>A skill file, streamed into its document (no text of the whole file); a file that does not read so goes the
    /// text route. Null for a file the pack does not hold.</summary>
    internal static XDocument Document(PackSet packs, string path) => packs.Exists("Xml", path)
        ? PerSkillFile.Document(path, () => PackXml.Reader(packs.OpenRead("Xml", path)), () => PackXml.Text(packs.Read("Xml", path)))
        : null;
}
