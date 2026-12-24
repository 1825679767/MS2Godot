using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// The sample designs the client puts in the player's design folders: CUgcManager::ExtractBundledImages (@0x14188cab0,
/// ugcmanager_4.cpp) for the kinds 1 and 2, ExtractBundledImagesOfType (@0x14188cb10): each .png of
/// "Data/Resource/Image/Custom/Equip/" (or Cube) plus the lowercased locale is written to the kind's folder when no file of
/// that name is there. ~CUgcManager's DeleteMappedFiles (@0x14188bb20) deletes them again. A data set without a folder for
/// its locale has none.
/// Ours: only the files written here are deleted, and one the player changed since (another write time) stays.
/// </summary>
public sealed class UgcSampleDesigns
{
    const string Archive = "Resource/Image";

    readonly IUgcFiles files;
    readonly Func<PackSet> packs;
    readonly HashSet<int> done = new();
    readonly List<(string Path, long Written)> written = new();

    public UgcSampleDesigns(IUgcFiles files, Func<PackSet> packs) { this.files = files; this.packs = packs; }

    /// <summary>The archive folder of a kind's samples for a locale; null for a kind that has none.</summary>
    public static string SourceOf(int kind, string locale) => kind switch
    {
        1 => $"custom/equip/{locale.ToLowerInvariant()}/",
        2 => $"custom/cube/{locale.ToLowerInvariant()}/",
        _ => null,
    };

    /// <summary>Writes the samples of <paramref name="kind"/> that are not in its folder, the first time it is asked for.</summary>
    public void Extract(int kind)
    {
        if (kind is not (1 or 2) || !done.Add(kind) || packs?.Invoke() is not { } set) return;
        try
        {
            string source = SourceOf(kind, LobbyFeatures.LocaleOf(set));
            foreach (var entry in set.List(Archive))
            {
                if (!entry.StartsWith(source, StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                string name = entry[source.Length..];
                if (name.Contains('/') || name.Contains('\\')) continue;
                string to = UgcManager.FolderOf(kind) + "\\" + name;
                if (files.Exists(to) || !files.Write(to, set.Read(Archive, entry))) continue;
                if (files.WriteTime(to) is { } at) written.Add((to, at));
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException) { }   // no image archive: no samples
    }

    /// <summary>DeleteMappedFiles: the written samples go, and the next <see cref="Extract"/> writes them again.</summary>
    public void Delete()
    {
        foreach (var (path, at) in written)
            if (files.WriteTime(path) == at) files.Delete(path);
        written.Clear();
        done.Clear();
    }
}
