namespace Ms2.Ui.Hud;

/// <summary>
/// Ours: a page or sort index a dialog writes to its settings file from what its movie shows. After a settings import replaced
/// the file under the open dialog the movie still shows the old index, and the close would write that over the imported one.
/// The imported index stays until the player picks another in the movie. The open view is not switched.
/// </summary>
struct ImportedIndex
{
    int? shown;     // what the movie showed when the file was replaced; null: nothing imported is kept

    /// <summary>The file was read for a new movie, which shows what the file says.</summary>
    public void Clear() => shown = null;

    /// <summary>The file was replaced while the movie shows <paramref name="index"/> (null: it shows none yet).</summary>
    public void Hold(int? index) => shown = index;

    /// <summary>The index to save: the imported <paramref name="saved"/> one while the movie is where it was at the import, else
    /// the one it shows.</summary>
    public int Save(int saved, int index)
    {
        if (shown == index) return saved;
        shown = null;
        return index;
    }
}
