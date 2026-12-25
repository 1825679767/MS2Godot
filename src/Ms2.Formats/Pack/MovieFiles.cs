namespace Ms2.Formats.Pack;

/// <summary>The client's movie archives (CommonPath.movie "..\Movie\" plus the file name). The Korean and global files have three in a folder;
/// the Chinese ones have them as the folders common, item and emotion of the one archive Resource/Movie, the region's own movies in a
/// cn folder below. No movie's file name is in an archive twice, so the file name alone finds the region's one too.</summary>
public static class MovieFiles
{
    internal static readonly string[] Archives = { "Resource/Movie/Common", "Resource/Movie/Item", "Resource/Movie/Emotion", "Resource/Movie" };

    /// <summary>The archives that hold a data folder's movies (three, or the one), empty when it ships none.</summary>
    internal static string[] ArchivesOf(string root) =>
        Archives.Take(3).Any(a => Held(root, a)) ? Archives.Take(3).Where(a => Held(root, a)).ToArray() : Archives.Skip(3).Where(a => Held(root, a)).ToArray();

    static bool Held(string root, string archive) => File.Exists(Path.Combine(root, archive + ".m2h"));

    /// <summary>The archive and entry of a movie by its file name (an index lookup, no read), or nulls if absent. An archive's index is
    /// opened by the first lookup that comes to it.</summary>
    public static (string Archive, string Entry) Find(PackSet packs, string movie)
    {
        if (packs == null || string.IsNullOrEmpty(movie)) return (null, null);
        foreach (var archive in Archives)
        {
            string entry;
            try { entry = packs.FindByFileName(archive, movie); }
            catch (FileNotFoundException) { continue; }
            if (entry != null) return (archive, entry);
        }
        return (null, null);
    }
}
