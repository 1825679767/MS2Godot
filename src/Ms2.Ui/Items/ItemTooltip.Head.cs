namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>The most jobs named beside an item's rank; with more of them the line would not fit, and the item's own lines name them all.</summary>
    const int HeadJobs = 2;

    /// <summary>An item in one line, for a details panel: its rank, the level it asks for and the jobs it is for. The level and the jobs
    /// are left out where the tooltip has no row for them (<see cref="AddLevelLimitRow"/>, <see cref="AddJobLimitRows"/>).</summary>
    public string HeadLine(Item item)
    {
        var d = item.Data;
        var parts = new List<string>();
        if (item.Rarity > 0) parts.Add(RankName(item.Rarity));
        if (d != null)
        {
            if (d.Type != 0x13 && d.LevelLimit > 1) parts.Add(CommonF("s_word_level", d.LevelLimit));
            if (d.JobLimit is { } limit)
            {
                var jobs = limit.Where(JobOffered).Select(Tables.JobGroupName).Where(n => n.Length > 0).ToList();
                if (jobs.Count is > 0 and <= HeadJobs) parts.Add(string.Join(", ", jobs));
            }
        }
        return string.Join(" \u00b7 ", parts.Where(p => p.Length > 0));
    }
}
