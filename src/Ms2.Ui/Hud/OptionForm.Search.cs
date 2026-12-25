using System.Text;
using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>The search over every page of the options window, and which of the client's rows go back to their default together.</summary>
public sealed partial class OptionForm
{
    public string Query { get; private set; } = "";
    public IReadOnlyList<OptionSearchHit> Hits => hits;
    readonly List<OptionSearchHit> hits = new();

    readonly List<ClientOptionRow> clientRows = new();
    readonly List<(OptionSheet Sheet, OptionControl[] Parts)> clientParts = new();
    bool clientStale = true, dimStale;

    /// <summary>A window with no room for both shows the matches in place of the page. Kept here for a window made anew.</summary>
    public bool ShowsHits { get; set; }
    /// <summary>The match at the top of such a window's view.</summary>
    public int FirstHit { get; set; }

    public void Search(string text)
    {
        text = (text ?? "").Trim();
        ShowsHits = text.Length > 0;
        if (text == Query) return;
        Query = text;
        FirstHit = 0;
        hits.Clear();
        if (text.Length > 0)
        {
            ClientRows();
            foreach (var h in OptionSearch.Find(dialog, text, clientRows)) if (Reachable(SheetAt(h.TabIndex))) hits.Add(h);
        }
        dimStale = true;
        Touch();
    }

    /// <summary>The line over the matches.</summary>
    public string HitsTitle => HitsText(Query, hits.Count);
    public string HitsText(string query, int count) => query.Length == 0 ? Read(OwnKey + "results") : count switch
    {
        0 => Read(OwnKey + "no_match"),
        1 => Read(OwnKey + "one_match"),
        _ => Read(OwnKey + "matches").Replace("{0}", count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
    };
    internal const string OwnKey = "$s_ms2godot_option_";
    /// <summary>A match as the movie's list has it, its page with the English name.</summary>
    public static string HitText(OptionSearchHit hit) => hit.Page + ": " + hit.Label;
    /// <summary>A match with the name its page has in the window's own lists.</summary>
    public string HitLine(OptionSearchHit hit) => SheetAt(hit.TabIndex) is { } s ? NameOf(s) + ": " + hit.Label : HitText(hit);
    string NameOf(OptionSheet s) => Plain(s.Group.Sheets.Count > 1 ? s.Label : s.Group.Label);

    /// <summary>Opens a match's page with its row in view.</summary>
    public bool GoTo(OptionSearchHit hit)
    {
        if (SheetAt(hit.TabIndex) is not { } sheet || !Open(sheet) || !sheet.byName.TryGetValue(hit.Control, out var c)) return false;
        ShowsHits = false;
        Sought?.Invoke(c);
        return true;
    }

    public bool GoToFirst() => hits.Count > 0 && GoTo(hits[0]);

    /// <summary>The rows of the page that match nothing step back while something is searched.</summary>
    public void Dim()
    {
        if (!dimStale || Current is not { rows: not null } sheet) return;
        dimStale = false;
        bool all = Query.Length == 0;
        foreach (var c in sheet.rows) c.Dimmed = !all && c.Kind != OptionKind.Line;
        if (all) return;
        ClientRows();
        for (int i = 0; i < clientRows.Count; i++)
            if (clientParts[i].Sheet == sheet && OptionSearch.Matches(Query, clientRows[i].Label, clientRows[i].Note, clientRows[i].Section))
                foreach (var c in clientParts[i].Parts) c.Dimmed = false;
        if (sheet.ownRows is not { } rows) return;
        int heading = -1;
        for (int r = 0; r < rows.Count; r++)
        {
            if (rows[r].Kind == OwnRowKind.Header) { heading = r; continue; }
            if (!OwnOptionSlice.IsValueRow(rows[r].Kind) && rows[r].Kind != OwnRowKind.Button) continue;
            if (!OptionSearch.RowMatches(Query, rows, r, heading < 0 ? "" : rows[heading].Text ?? "")) continue;
            foreach (var c in sheet.rows)
                if (c.Own && (c.Row == r || c.Row == heading && heading >= 0 || c.Row == r + 1 && c.Kind == OptionKind.Note)) c.Dimmed = false;
        }
    }

    /// <summary>The client's rows for the search. A tick, a radio button or a push button is a row by its own label; a slider, a list or a
    /// field goes by the heading over it in its block, and so do radio buttons together. Lines part the blocks.</summary>
    void ClientRows()
    {
        if (!clientStale) return;
        foreach (var g in groups) foreach (var s in g.Sheets) if (s.Key != 0 && !s.IsKeys) Build(s);
        clientStale = false;
        clientRows.Clear();
        clientParts.Clear();
        foreach (var g in groups) foreach (var s in g.Sheets) if (s.Key != 0 && !s.IsKeys && dialog.GetPageByIndex(s.Index) is { } page) AddClientRows(s, page);
    }

    void AddClientRows(OptionSheet sheet, OptionPage page)
    {
        var parts = sheet.rows.FindAll(c => c.Def != null && c.Shown && c.Kind != OptionKind.Note);
        parts.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        string name = OptionSearch.PageName(page);
        if (string.IsNullOrEmpty(name)) name = NameOf(sheet);

        void Add(string section, string label, string note, OptionControl[] controls, IEnumerable<OptionControl> drawn)
        {
            clientRows.Add(new ClientOptionRow(sheet.Index, name, section, label, note, Array.ConvertAll(controls, c => c.Name)));
            clientParts.Add((sheet, drawn.ToArray()));
        }

        for (int from = 0; from < parts.Count;)
        {
            int to = from;
            while (to < parts.Count && parts[to].Kind != OptionKind.Line) to++;
            var block = parts.GetRange(from, to - from);
            from = to + 1;
            var headings = block.FindAll(c => c.Kind is OptionKind.Heading or OptionKind.Text && c.Label.Length > 0);
            // a list stands a little above the text that names it
            OptionControl Over(OptionControl c) => headings.FindLast(h => h.Y <= c.Y + 10);
            foreach (var c in block)
            {
                if (c.Kind is not (OptionKind.Check or OptionKind.Radio or OptionKind.Button)) continue;
                var over = Over(c);
                Add(over == null ? "" : Plain(over.Label), Plain(c.Label), null, new[] { c }, over == null ? new[] { c } : new[] { over, c });
                if (c.Kind == OptionKind.Check) c.ResetNames = new[] { c.Name };
                else if (c.Kind == OptionKind.Radio) c.ResetNames = block.FindAll(o => o.Kind == OptionKind.Radio && Over(o) == over).ConvertAll(o => o.Name).ToArray();
            }
            foreach (var h in headings)
            {
                var under = block.FindAll(c => c.Kind is OptionKind.Slider or OptionKind.Drop or OptionKind.Input && Over(c) == h);
                bool radios = under.Count == 0;
                if (radios) under = block.FindAll(c => c.Kind == OptionKind.Radio && Over(c) == h);
                if (under.Count == 0) continue;
                string note = string.Join(" ", under.Where(c => c.Name != "m_resolution").SelectMany(c => c.Items).Select(Plain).Where(t => t.Length > 0 && t[0] != '#'));
                Add("", Plain(h.Label), note.Length > 0 ? note : null, under.ToArray(), under.Prepend(h));
                if (!radios) foreach (var c in under) c.ResetNames = under.ConvertAll(o => o.Name).ToArray();
            }
        }
    }

    /// <summary>A text as it reads: a key's words, without markup, blanks and line ends as one blank.</summary>
    string Plain(string text)
    {
        text = Read(text);
        var sb = new StringBuilder(text.Length);
        bool mark = false, blank = false;
        foreach (char ch in text)
        {
            if (mark || ch == '<') { mark = ch != '>'; continue; }
            if (char.IsWhiteSpace(ch)) { blank = sb.Length > 0; continue; }
            if (blank) sb.Append(' ');
            blank = false;
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
