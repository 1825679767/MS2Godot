namespace Ms2.Formats.Pack;

/// <summary>The client's movie archives (CommonPath.movie "..\Movie\" plus the file name).</summary>
public static class MovieFiles
{
    static readonly string[] Archives = { "Resource/Movie/Common", "Resource/Movie/Item", "Resource/Movie/Emotion" };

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
