namespace Ms2.Formats.Options;

/// <summary>A port-added row the options search found: the movie index of its tab, the page's name, its section, its
/// label and its control's instance name.</summary>
public readonly record struct OptionSearchHit(int TabIndex, string Page, string Section, string Label, string Control);

/// <summary>The options dialog's search (ours, not the client's): finds the port-added rows whose label or description
/// holds every word of the query, on every page that has them.</summary>
public static class OptionSearch
{
    /// <summary>The highest movie tab index looked at (the client's pages and ours fit well below it).</summary>
    public const int MaxTabIndex = 32;

    /// <summary>True when every space-separated word of <paramref name="query"/> is in <paramref name="label"/>,
    /// <paramref name="note"/> or <paramref name="section"/>, ignoring case. An empty query matches nothing.</summary>
    public static bool Matches(string query, string label, string note, string section = null)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        int i = 0, n = query.Length;
        bool any = false;
        while (i < n)
        {
            while (i < n && char.IsWhiteSpace(query[i])) i++;
            int start = i;
            while (i < n && !char.IsWhiteSpace(query[i])) i++;
            if (i == start) break;
            var word = query.AsSpan(start, i - start);
            if (!Contains(label, word) && !Contains(note, word) && !Contains(section, word)) return false;
            any = true;
        }
        return any;
    }

    static bool Contains(string text, ReadOnlySpan<char> word) =>
        !string.IsNullOrEmpty(text) && text.AsSpan().IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>The page list name of the page at <paramref name="page"/>: our page's label, else the client page's.</summary>
    public static string PageName(OptionPage page) => page switch
    {
        OwnOptionPage own => own.Label,
        _ => (OwnOptionTab)page.Id switch
        {
            OwnOptionTab.Camera => "Camera",
            OwnOptionTab.Interface => "Interface",
            OwnOptionTab.Battle => "Battle",
            OwnOptionTab.Community => "Community",
            OwnOptionTab.Graphics => "Graphics",
            OwnOptionTab.Sound => "Sound",
            _ => "",
        },
    };

    /// <summary>The port-added rows matching <paramref name="query"/>: the open tab's first, then the other tabs in page
    /// list order, top to bottom within a tab. A row's description is the note under it; its section's header counts too.</summary>
    public static List<OptionSearchHit> Find(GameOptionDialog dialog, string query)
    {
        var hits = new List<OptionSearchHit>();
        if (dialog == null || string.IsNullOrWhiteSpace(query)) return hits;
        int current = dialog.Tab;
        AddHits(dialog, current, query, hits);
        for (int idx = 1; idx <= MaxTabIndex; idx++)
            if (idx != current) AddHits(dialog, idx, query, hits);
        return hits;
    }

    static void AddHits(GameOptionDialog dialog, int tabIndex, string query, List<OptionSearchHit> hits)
    {
        var page = dialog.GetPageByIndex(tabIndex);
        if (page?.Extras is not { } extras) return;
        var rows = extras.Rows;
        string section = "", pageName = null;
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            if (row.Kind == OwnRowKind.Header) { section = row.Text ?? ""; continue; }
            if (!OwnOptionSlice.IsValueRow(row.Kind) && row.Kind != OwnRowKind.Button) continue;
            string note = r + 1 < rows.Count && rows[r + 1].Kind == OwnRowKind.Note ? rows[r + 1].Text : null;
            if (!Matches(query, row.Text, note, section)) continue;
            hits.Add(new OptionSearchHit(tabIndex, pageName ??= PageName(page), section, row.Text, row.Name));
        }
    }
}
