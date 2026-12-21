using System.Text;

namespace Ms2.Ui;

/// <summary>
/// The texts of the house layout file feature (our feature, <see cref="HouseBlueprint"/>): the message box after a save or
/// a load, and the chat lines that list every missing item. The box and the chat log both draw html text, so the layout's
/// name (from the file) and the item names are escaped.
/// </summary>
public static class HouseBlueprintText
{
    /// <summary>How many missing items the message box names before "and N more" (the chat log has them all).</summary>
    public const int BoxItems = 5;

    public const string NoHouse = "Enter a house to save its layout.";
    public const string Empty = "This house has no placed cubes to save.";
    public const string Cleared = "The house layout plan was cleared.";
    public const string NoPlan = "There is no house layout plan to clear.";

    public static string Saved(int cubes, int skipped, string fileName)
    {
        var sb = new StringBuilder();
        sb.Append("House layout saved: ").Append(cubes).Append(cubes == 1 ? " cube." : " cubes.");
        if (skipped > 0) sb.Append('\n').Append(skipped).Append(skipped == 1 ? " cube outside the area was" : " cubes outside the area were").Append(" left out.");
        if (!string.IsNullOrEmpty(fileName)) sb.Append('\n').Append(PlayerText.Escape(fileName));
        return sb.ToString();
    }

    public static string SaveFailed(string reason) => "The house layout could not be saved.\n" + PlayerText.Escape(reason ?? "");

    public static string LoadFailed(string reason) => "This file is not a house layout that can be loaded.\n" + PlayerText.Escape(reason ?? "");

    /// <summary>
    /// The box after a load: the layout's name, the cells by state (or only the total while the player is not in their
    /// own house), the entries the reader left out, the attached cubes whose support the file does not list
    /// (<paramref name="unsupported"/>, <see cref="BlueprintReadResult.Unsupported"/>), and the missing items, the first
    /// <see cref="BoxItems"/> by name.
    /// </summary>
    public static string Loaded(HouseBlueprintPlan plan, bool inOwnHouse, int rejected, IReadOnlyList<BlueprintNeed> needs,
                                Func<int, string> itemName, int unsupported = 0)
    {
        var sb = new StringBuilder();
        string name = plan.Blueprint.Name;
        sb.Append("House layout loaded");
        if (!string.IsNullOrEmpty(name)) sb.Append(": ").Append(PlayerText.Escape(name));
        sb.Append('\n');
        int total = plan.Count;
        if (inOwnHouse)
        {
            var (pending, built, wrong, occupied, outside) = plan.Counts();
            sb.Append(total).Append(total == 1 ? " cube: " : " cubes: ").Append(built).Append(" built, ").Append(pending).Append(" to place");
            if (wrong > 0) sb.Append(", ").Append(wrong).Append(" to turn");
            if (occupied > 0) sb.Append(", ").Append(occupied).Append(" where other items stand");
            if (outside > 0) sb.Append(", ").Append(outside).Append(" outside this house");
            sb.Append('.');
        }
        else
            sb.Append(total).Append(total == 1 ? " cube" : " cubes").Append(". The plan shows in your own house.");
        if (rejected > 0)
            sb.Append('\n').Append(rejected).Append(rejected == 1 ? " entry of the file was" : " entries of the file were").Append(" left out.");
        if (unsupported > 0)
            sb.Append('\n').Append(unsupported).Append(unsupported == 1 ? " attached cube hangs" : " attached cubes hang")
              .Append(" on a cube the file does not list (it may be the house's own).");
        int missingKinds = 0;
        foreach (var n in needs) if (n.Missing > 0) missingKinds++;
        if (missingKinds == 0)
        {
            if (needs.Count > 0) sb.Append("\nYour furnishing storage holds every item still needed.");
            return sb.ToString();
        }
        sb.Append("\nMissing items:");
        int shown = 0;
        foreach (var n in needs)
        {
            if (n.Missing <= 0) continue;
            if (shown == BoxItems) break;
            sb.Append('\n').Append(PlayerText.Escape(NameOf(n.ItemId, itemName))).Append(" x").Append(n.Missing);
            shown++;
        }
        if (missingKinds > shown) sb.Append("\nand ").Append(missingKinds - shown).Append(" more (see the chat log)");
        return sb.ToString();
    }

    /// <summary>The chat lines of a load's missing items: a header, then one line per item (missing, needed, in storage);
    /// none when nothing is missing.</summary>
    public static List<string> MissingLines(IReadOnlyList<BlueprintNeed> needs, Func<int, string> itemName)
    {
        var lines = new List<string>();
        foreach (var n in needs)
        {
            if (n.Missing <= 0) continue;
            if (lines.Count == 0) lines.Add("House layout: items missing from your furnishing storage");
            lines.Add($"{PlayerText.Escape(NameOf(n.ItemId, itemName))} x{n.Missing} (needs {n.Needed}, stored {n.Stored})");
        }
        return lines;
    }

    static string NameOf(int itemId, Func<int, string> itemName)
    {
        string s = itemName?.Invoke(itemId);
        return string.IsNullOrEmpty(s) ? "Item " + itemId.ToString(System.Globalization.CultureInfo.InvariantCulture) : s;
    }
}
