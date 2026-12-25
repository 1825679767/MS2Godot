namespace Ms2.Formats.Cache;

/// <summary>
/// What earlier versions baked of the npcs' animation: beside every client folder's UI code an "animbake-" file for each model
/// (about 2,290, 340 MB) and their stamp. The engine reads the client's keyframe files itself now, so nothing writes them any more.
/// </summary>
public static class OldNpcBakes
{
    const string Stamp = "npcbakes.stamp", Bake = "animbake-", PlayerBake = "animbake-pc-";

    /// <summary>Removes them from the per-install folders under <paramref name="root"/>; a start after that finds none. The player
    /// bodies' own bakes stay, and so does what a linked folder holds: that is somewhere else, and may be another's. The stamp goes
    /// first: with it an earlier version would take a half emptied folder for whole. What cannot be removed now (another client has
    /// it open) is left for the next start. The files removed.</summary>
    public static int Remove(string root)
    {
        if (!Directory.Exists(root)) return 0;
        int gone = 0;
        foreach (var dir in new DirectoryInfo(root).GetDirectories())
        {
            if (dir.LinkTarget != null || !Deleted(Path.Combine(dir.FullName, Stamp))) continue;
            foreach (var f in Directory.GetFiles(dir.FullName, Bake + "*"))
                if (!Path.GetFileName(f).StartsWith(PlayerBake, StringComparison.Ordinal) && Deleted(f)) gone++;
        }
        return gone;
    }

    static bool Deleted(string file)
    {
        try { File.Delete(file); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
