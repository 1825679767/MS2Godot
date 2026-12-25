namespace Ms2.Formats.Cache;

/// <summary>
/// The copies of the client's tables, file lists, asset catalog and walk meshes that earlier versions kept in the user's folder.
/// Everything is read from the client's files now, so they go at the next start. Only what those versions wrote: anything else in the
/// folders stays, a link is taken away and what it leads to stays. A copy that is held or can not be removed is tried
/// again at the next start; an older version that is started again makes its own anew.
/// </summary>
public static class OldCopies
{
    /// <param name="root">the per-install folder (user://uigen)</param>
    /// <param name="code">the folder of the UI code in it, which held copies of the effect tables</param>
    public static void Remove(string root, string code)
    {
        foreach (var d in In(root, "data-*", Directory.GetDirectories))
            if (Path.GetFileName(d) is var name && name.Length == 5 + 16 && !name.AsSpan(5).ContainsAnyExcept(Hex))
                Try(() => { if (new DirectoryInfo(d).LinkTarget != null) Directory.Delete(d); else Directory.Delete(d, true); });
        foreach (var f in In(root, "xml-stamp*.txt", Directory.GetFiles).Concat(In(code, "additional-*", Directory.GetFiles))) Try(() => File.Delete(f));

        // one mesh and one record per visited map, beside the per-install folder
        var meshes = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) ?? "", "navmesh");
        if (!Directory.Exists(meshes) || new DirectoryInfo(meshes).LinkTarget != null) return;
        foreach (var f in Directory.GetFiles(meshes).Where(f => MeshFiles.Any(m => Path.GetFileName(f).Contains(m, StringComparison.Ordinal)))) Try(() => File.Delete(f));
        Try(() => { if (!Directory.EnumerateFileSystemEntries(meshes).Any()) Directory.Delete(meshes); });
    }

    static readonly System.Buffers.SearchValues<char> Hex = System.Buffers.SearchValues.Create("0123456789abcdef");
    static readonly string[] MeshFiles = { ".navmesh", ".inputs" };

    static string[] In(string dir, string pattern, Func<string, string, string[]> list) => Directory.Exists(dir) ? list(dir, pattern) : Array.Empty<string>();

    static void Try(Action remove)
    {
        try { remove(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
