namespace Ms2.Ui;

/// <summary>The scripted delete run's choice of the character (MS2_LIVE_DELETE, MS2_LIVE_DELETE_NAME). A delete cannot be taken back.</summary>
public static class ScriptedDelete
{
    /// <summary>The row to delete, or -1 to delete nobody: the last one only when no name was given at all (null); a name that is not
    /// on the list exactly, an empty one too (a script's unset variable), never falls back to another character.</summary>
    public static int Row(IReadOnlyList<string> names, string wanted)
    {
        if (wanted == null) return names.Count - 1;
        if (wanted.Length == 0) return -1;
        for (int i = 0; i < names.Count; i++)
            if (names[i] == wanted) return i;
        return -1;
    }

    /// <summary>How many rows the list must show for the run to click row <paramref name="row"/>: the list builds only the server's
    /// row count (CharMaxCount's second value) of renderers, and a far row of an account with more characters than that has
    /// none, so a set index there moves the list's mark but selects nobody. The shown count when the row is among them, else every
    /// character's row.</summary>
    public static int RowsToShow(int row, int shown, int characters) => row < shown ? shown : Math.Max(shown, characters);
}
