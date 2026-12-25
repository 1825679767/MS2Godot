namespace Ms2.Formats.Cache;

/// <summary>
/// What earlier versions baked of the npcs' animation: beside every client folder's UI code an "animbake-" file for each model
/// (about 2,290, 340 MB) and their stamp. The engine reads the client's keyframe files itself now, so nothing writes them any more.
/// </summary>
public static class OldNpcBakes
{
    const string Stamp = "npcbakes.stamp", Bake = "animbake-", PlayerBake = "animbake-pc-";

    /// <summary>Removes them from the per-install folders under <paramref name="root"/>; a start after that finds none. The player
    /// bodies' own bakes stay. The stamp goes first: with it an earlier version would take a half emptied folder for whole.
    /// The files removed.</summary>
    public static int Remove(string root)
    {
        if (!Directory.Exists(root)) return 0;
        int gone = 0;
        foreach (var dir in Directory.GetDirectories(root))
        {
            File.Delete(Path.Combine(dir, Stamp));
            foreach (var f in Directory.EnumerateFiles(dir, Bake + "*"))
            {
                if (Path.GetFileName(f).StartsWith(PlayerBake, StringComparison.Ordinal)) continue;
                File.Delete(f);
                gone++;
            }
        }
        return gone;
    }
}
