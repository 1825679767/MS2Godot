namespace Ms2.Formats.Options;

/// <summary>A row the options search found: the movie index of its tab, the page's name, its section, its label and its
/// control's instance name; <paramref name="Client"/> = a row of the client's own tab movie, else a port-added row.</summary>
public sealed record OptionSearchHit(int TabIndex, string Page, string Section, string Label, string Control,
    bool Client = false);

/// <summary>A row of a client tab as its movie shows it: the movie index of its tab, the page's name, the section heading
/// above it, its label (translated, as shown), the text that also finds it (the items of its dropdown) and the instance
/// names of its controls, the first one the row's place ("clip.child" for a control inside a clip).</summary>
public sealed record ClientOptionRow(int TabIndex, string Page, string Section, string Label, string Note,
    IReadOnlyList<string> Controls);

/// <summary>The options dialog's search (ours, not the client's): finds the rows whose label, section or description
/// (a port-added row's tooltip, a client row's dropdown items) holds every word of the query, on every page: the
/// port-added rows and the client tabs' own rows.</summary>
public static class OptionSearch
{
    /// <summary>The highest movie tab index looked at (the client's pages and ours fit well below it).</summary>
    public const int MaxTabIndex = 32;

    /// <summary>True when every space-separated word of <paramref name="query"/> is in <paramref name="label"/>,
    /// <paramref name="note"/> or <paramref name="section"/>, ignoring case. An empty query matches nothing.</summary>
    public static bool Matches(string query, string label, string note, string section = null) =>
        Matches(query, label, note, section, null);

    /// <summary>True when the port-added row at <paramref name="r"/> of <paramref name="rows"/> matches
    /// <paramref name="query"/>: every word is in its label, the lock text under it, its tooltip (as the player reads it,
    /// markup left out) or its section (<see cref="OwnRow.Section"/>, its group label whether shown or not; else
    /// <paramref name="header"/>, the last group label above it).</summary>
    public static bool RowMatches(string query, IReadOnlyList<OwnRow> rows, int r, string header = null)
    {
        var row = rows[r];
        string note = r + 1 < rows.Count && rows[r + 1].Kind == OwnRowKind.Note ? rows[r + 1].Text : null;
        return Matches(query, row.Text, note, row.Section ?? header, TipText(row.Tip));
    }

    /// <summary>True when every space-separated word of <paramref name="query"/> is in one of
    /// <paramref name="label"/>, <paramref name="note"/>, <paramref name="section"/> or <paramref name="tip"/>, ignoring
    /// case.</summary>
    public static bool Matches(string query, string label, string note, string section, string tip)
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
            if (!Contains(label, word) && !Contains(note, word) && !Contains(section, word) && !Contains(tip, word))
                return false;
            any = true;
        }
        return any;
    }

    // the tooltips are fixed texts, one per row: each is read out of its markup once, not per row and typed letter
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> tipTexts = new();
    static readonly Func<string, string> plainText = PlainText;

    static string TipText(string tip) => string.IsNullOrEmpty(tip) ? tip : tipTexts.GetOrAdd(tip, plainText);

    /// <summary>A tooltip's text without its markup (FONT tags, the entities <c>&amp;lt;</c> <c>&amp;gt;</c>
    /// <c>&amp;amp;</c> <c>&amp;quot;</c> <c>&amp;apos;</c>), so a search for "font" or "color" does not hit every tooltip.</summary>
    public static string PlainText(string html)
    {
        if (string.IsNullOrEmpty(html) || (html.IndexOf('<') < 0 && html.IndexOf('&') < 0)) return html;
        var sb = new System.Text.StringBuilder(html.Length);
        bool tag = false;
        for (int i = 0; i < html.Length; i++)
        {
            char ch = html[i];
            if (ch == '<') { tag = true; continue; }
            if (tag) { if (ch == '>') tag = false; continue; }
            if (ch == '&')
            {
                int semi = html.IndexOf(';', i);
                if (semi > i && semi - i <= 6)
                {
                    string ent = html.Substring(i + 1, semi - i - 1);
                    char? c = ent switch { "lt" => '<', "gt" => '>', "amp" => '&', "quot" => '"', "apos" => '\'', _ => null };
                    if (c is { } cc) { sb.Append(cc); i = semi; continue; }
                }
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    static bool Contains(string text, ReadOnlySpan<char> word) =>
        !string.IsNullOrEmpty(text) && text.AsSpan().IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>The page list name of the page at <paramref name="page"/>: our page's label, else the client page's.</summary>
    public static string PageName(OptionPage page) => OptionText.Text(page switch
    {
        OwnOptionPage own => own.Label,
        _ => (OwnOptionTab)page.Id switch
        {
            OwnOptionTab.Camera => "Camera",
            OwnOptionTab.Interface => "Interface",
            OwnOptionTab.Battle => "Battle Text",
            OwnOptionTab.Community => "Community",
            OwnOptionTab.Graphics => "Graphics",
            OwnOptionTab.Sound => "Sound",
            OwnOptionTab.GamePad => "Gamepad Settings",
            _ => "",
        },
    });

    /// <summary>The rows matching <paramref name="query"/>: the open tab's first, then the other tabs in page list order;
    /// within a tab the client's rows (<paramref name="clientRows"/>, top to bottom) and then the port-added rows below
    /// them. A port-added row matches on its label, its lock text, its tooltip and its section (<see cref="RowMatches"/>).</summary>
    public static List<OptionSearchHit> Find(GameOptionDialog dialog, string query,
        IReadOnlyList<ClientOptionRow> clientRows = null)
    {
        var hits = new List<OptionSearchHit>();
        if (dialog == null || string.IsNullOrWhiteSpace(query)) return hits;
        int current = dialog.Tab;
        AddClientHits(clientRows, current, query, hits);
        AddHits(dialog, current, query, hits);
        for (int idx = 1; idx <= MaxTabIndex; idx++)
            if (idx != current)
            {
                AddClientHits(clientRows, idx, query, hits);
                AddHits(dialog, idx, query, hits);
            }
        return hits;
    }

    static void AddClientHits(IReadOnlyList<ClientOptionRow> rows, int tabIndex, string query, List<OptionSearchHit> hits)
    {
        if (rows == null) return;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.TabIndex != tabIndex || r.Controls.Count == 0 || !Matches(query, r.Label, r.Note, r.Section)) continue;
            hits.Add(new OptionSearchHit(tabIndex, r.Page, r.Section ?? "", r.Label, r.Controls[0], Client: true));
        }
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
            if (!RowMatches(query, rows, r, section)) continue;
            hits.Add(new OptionSearchHit(tabIndex, pageName ??= PageName(page), row.Section ?? section, row.Text, row.Name));
        }
    }
}
