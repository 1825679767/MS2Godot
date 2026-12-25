using Ms2.Avm2.Flash;

namespace Ms2.Ui.Phone;

/// <summary>Turns a text with markup into the lines of a details panel. The texts are written for a narrow box with a small font:
/// lines set in by spaces or a dot, empty lines as gaps, colours for a black ground. Here the kind of a line says all of that.</summary>
public static class PhoneMarkup
{
    /// <summary>A picture of this name is the frame alone: a place with nothing in it.</summary>
    public const string EmptyPicture = "export_socket_empty";

    /// <summary>One line as the text has it.</summary>
    readonly record struct Raw(bool SetIn, bool Dot, bool Goes, string Icon, List<PhoneRun> Runs);

    /// <summary>The lines of a text that has headings: a line that is not set in and has rows below it is one, and a line set in as far
    /// as its rows is a small one.</summary>
    public static List<PhoneLine> Titled(string html, uint color)
    {
        var raw = Read(html, color);
        var lines = new List<PhoneLine>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            var r = raw[i];
            bool rows = i + 1 < raw.Count && (raw[i + 1].Dot || raw[i + 1].Icon != null);
            var kind = r.Icon != null ? PhoneLineKind.Socket
                : r.Dot ? PhoneLineKind.Main
                : r.Goes ? PhoneLineKind.Small
                : !r.SetIn ? rows || (i == 0 && raw.Count > 1) ? PhoneLineKind.Head : PhoneLineKind.Main
                : PhoneLineKind.Small;
            lines.Add(Line(kind, r));
        }
        return lines;
    }

    /// <summary>The lines of a text without headings.</summary>
    public static List<PhoneLine> Plain(string html, uint color, PhoneLineKind kind = PhoneLineKind.Small)
    {
        var lines = new List<PhoneLine>();
        foreach (var r in Read(html, color)) lines.Add(Line(r.Icon != null ? PhoneLineKind.Socket : r.Dot ? PhoneLineKind.Main : kind, r));
        return lines;
    }

    /// <summary>The lines of a letter as they were written: an empty one stays, and so do the signs at a line's start.</summary>
    public static List<List<PhoneRun>> Paragraphs(string html, uint color)
    {
        var lines = new List<List<PhoneRun>>();
        if (string.IsNullOrEmpty(html)) return lines;
        var (text, formats) = HtmlText.Parse(html, literalNewLines: true, perChar: true);
        for (int at = 0; at <= text.Length;)
        {
            int end = text.IndexOfAny(LineEnds, at);
            if (end < 0) end = text.Length;
            var runs = new List<PhoneRun>();
            for (int i = at; i < end;)
            {
                if (formats[i].Image is { } image)
                {
                    if (image.Src is { Length: > 0 } name) runs.Add(new PhoneRun("", color, name));
                    i++;
                    continue;
                }
                uint of = ColorOf(formats[i], color);
                int from = i;
                while (i < end && formats[i].Image == null && ColorOf(formats[i], color) == of) i++;
                runs.Add(new PhoneRun(text[from..i].Replace('\u00a0', ' '), of));
            }
            lines.Add(runs.TrueForAll(static r => r.Icon == null && r.Text.Trim().Length == 0) ? new List<PhoneRun>() : runs);
            at = end + (end + 1 < text.Length && text[end] == '\r' && text[end + 1] == '\n' ? 2 : 1);
        }
        while (lines.Count > 0 && lines[^1].Count == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
    static readonly char[] LineEnds = { '\r', '\n' };

    static uint ColorOf(HtmlFormat f, uint color) => !string.IsNullOrEmpty(f.Url) ? PhoneKit.Gold : f.Color is { } own ? Readable(own) : color;

    /// <summary>The text alone, on one line.</summary>
    public static string Text(string html) => Joined(html, ' ');

    /// <summary>The text alone, with its lines.</summary>
    public static string Lines(string html) => Joined(html, '\n');

    static string Joined(string html, char between)
    {
        var text = new System.Text.StringBuilder();
        foreach (var r in Read(html, PhoneKit.White))
        {
            if (text.Length > 0) text.Append(between);
            foreach (var run in r.Runs) text.Append(run.Text);
        }
        return text.ToString();
    }

    static PhoneLine Line(PhoneLineKind kind, in Raw r)
        => new(kind, r.Runs, Icon: r.Icon == null ? null : r.Icon.Contains(EmptyPicture, StringComparison.OrdinalIgnoreCase) ? "" : r.Icon);

    static List<Raw> Read(string html, uint color)
    {
        var lines = new List<Raw>();
        if (string.IsNullOrEmpty(html)) return lines;
        var (text, formats) = HtmlText.Parse(html, literalNewLines: true, perChar: true);
        for (int at = 0; at < text.Length;)
        {
            int end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            if (Cut(text, formats, at, end, color) is { } line) lines.Add(line);
            at = end + 1;
        }
        return lines;
    }

    /// <summary>A line without its spaces, dot and dash; null when nothing is left.</summary>
    static Raw? Cut(string text, HtmlFormat[] formats, int from, int to, uint color)
    {
        bool setIn = false, dot = false, goes = false, spaced = false;
        string icon = null;
        var runs = new List<PhoneRun>();
        var piece = new System.Text.StringBuilder();
        uint of = color;
        void End() { if (piece.Length > 0) runs.Add(new PhoneRun(piece.ToString(), of)); piece.Clear(); }

        while (to > from && Blank(text[to - 1]) && formats[to - 1].Image == null) to--;
        for (int i = from; i < to; i++)
        {
            if (formats[i].Image is { } image)
            {
                // a picture before the text is the line's own, any other stands where it is
                string name = image.Src ?? "";
                if (runs.Count == 0 && piece.Length == 0) icon ??= name;
                else if (name.Length > 0) { End(); runs.Add(new PhoneRun("", of, name)); }
                continue;
            }
            char c = text[i];
            if (piece.Length == 0 && runs.Count == 0)
            {
                if (Blank(c)) { setIn = true; continue; }
                if (c == '\u2022' && !dot) { dot = true; continue; }
                if (c == '-' && setIn && !dot && i + 1 < to && !char.IsDigit(text[i + 1])) { goes = true; continue; }
            }
            // a link is not something that is "not now", whatever its colour is on the original's paper
            uint now = ColorOf(formats[i], color);
            if (now != of) { End(); of = now; }
            // the texts have a space before a coloured name and one inside it
            bool space = Blank(c);
            if (space && spaced) continue;
            spaced = space;
            piece.Append(c == '\u00a0' ? ' ' : c);
        }
        End();
        return runs.Count == 0 && icon == null ? null : new Raw(setIn, dot, goes, icon, runs);
    }

    static bool Blank(char c) => c is ' ' or '\u00a0' or '\u3000' or '\r' or '\t';

    /// <summary>A colour that says "not now" by being dark cannot be read on the panel.</summary>
    static uint Readable(uint c) => Math.Max(c >> 16 & 0xff, Math.Max(c >> 8 & 0xff, c & 0xff)) < 0x90 ? PhoneKit.Quiet : c & 0xffffff;
}
