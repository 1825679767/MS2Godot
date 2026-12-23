using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Ms2.Formats.Text;

/// <summary>
/// The text of an XML file as the client's own reader takes it (TinyXML 2.5.3 with parts of 2.6, tinyxmlparser.cpp), for the
/// files an XML reader refuses (<see cref="PackXml.Parse"/> asks for it only then). What it takes and a strict reader does not:
/// <list type="bullet">
/// <item>more than one root element: all are read, and RootElement() is the first (tinyxml.h:1436); text after a root ends the
/// document without an error (TiXmlDocument::Parse stops when Identify finds no '&lt;'). A client reader that asks for a root by
/// name (FirstChild("ms2")) could take a later one; the one file of the data where that differs has an empty &lt;ms2 /&gt; there</item>
/// <item>an '&amp;' that starts no known entity is dropped and the text goes on (GetEntity leaves the length 0)</item>
/// <item>a tag whose name does not start with a letter is an unknown node, passed over up to its '&gt;' (Identify)</item>
/// <item>attributes without a space between them or without quotes, '&lt;' and control characters in a value, "--" in a comment, a
/// declaration that is not at the start</item>
/// </list>
/// What it refuses, so does this (null): an end tag that does not fit or is missing, an attribute twice in one element, an
/// attribute without a value or whose name does not start with a letter, an open quote, no element at all.
/// </summary>
public static class TinyXml
{
    /// <summary>The document with its first root element only, or null where the client's reader ends in an error or finds no
    /// element. A name XML does not allow (one with a ':') is written as XmlConvert.EncodeLocalName does.</summary>
    public static XDocument? Parse(string text)
    {
        int nul = text.IndexOf('\0');                     // the client reads a C string
        if (nul >= 0) text = text[..nul];
        return new Reader(text.Replace("\r\n", "\n").Replace('\r', '\n')).Document();   // LoadMemory's newline loop
    }

    /// <summary>One parse; a position of -1 is the client's null pointer.</summary>
    sealed class Reader(string s)
    {
        static readonly (string Text, char Char)[] Entities = { ("&amp;", '&'), ("&lt;", '<'), ("&gt;", '>'), ("&quot;", '"'), ("&apos;", '\'') };
        readonly StringBuilder value = new();

        bool More(int p) => p >= 0 && p < s.Length;
        bool At(int p, string tag) => string.CompareOrdinal(s, p, tag, 0, tag.Length) == 0;
        static bool IsSpace(char c) => c is ' ' or (>= '\t' and <= '\r');
        static bool IsAlpha(char c) => c >= 127 || char.IsAsciiLetter(c);

        // SkipWhiteSpace: the byte-order mark and the two non-characters go with the white space
        int Skip(int p)
        {
            if (!More(p)) return -1;
            while (p < s.Length && (IsSpace(s[p]) || s[p] is '\uFEFF' or '\uFFFE' or '\uFFFF')) p++;
            return p;
        }

        // TiXmlDocument::Parse; the roots after the first are read too, as an error in one of them refuses the whole file
        public XDocument? Document()
        {
            XElement? root = null;
            int p = Skip(0);
            while (More(p) && s[p] == '<')
            {
                if (At(p, "<![CDATA["))
                {
                    int end = s.IndexOf("]]>", p + 9, StringComparison.Ordinal);
                    p = end < 0 ? -1 : end + 3;
                }
                else if (IsElement(p))
                {
                    if ((p = Element(p, out var e)) < 0) return null;
                    root ??= e;
                }
                else p = Other(p);
                p = Skip(p);
            }
            return root == null ? null : new XDocument(root);
        }

        bool IsElement(int p) => p + 1 < s.Length && (IsAlpha(s[p + 1]) || s[p + 1] == '_');

        // TiXmlDeclaration, TiXmlComment and TiXmlUnknown::Parse: nothing of them is kept
        int Other(int p)
        {
            if (string.Compare(s, p, "<?xml", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) return Declaration(p + 5);
            bool comment = At(p, "<!--");
            int end = comment ? s.IndexOf("-->", p + 4, StringComparison.Ordinal) : s.IndexOf('>', p);
            return end < 0 ? s.Length : end + (comment ? 3 : 1);
        }

        int Declaration(int p)
        {
            while (More(p))
            {
                if (s[p] == '>') return p + 1;
                p = Skip(p);
                if (!More(p)) break;
                if (new[] { "version", "encoding", "standalone" }.Any(n => string.Compare(s, p, n, 0, n.Length, StringComparison.OrdinalIgnoreCase) == 0))
                    p = Attribute(p, out _, out _);
                else
                    while (p < s.Length && s[p] != '>' && !IsSpace(s[p])) p++;
            }
            return -1;
        }

        // TiXmlElement::Parse and ReadValue, with the open elements on a list instead of the call stack
        int Element(int p, out XElement? root)
        {
            root = null;
            var open = new Stack<(XElement Element, string Name)>();
            while (true)
            {
                // p is at a start tag
                p = Name(Skip(p + 1), out var name);
                if (!More(p)) return -1;
                var e = new XElement(XmlConvert.EncodeLocalName(name)!);
                root ??= e;
                if (open.Count > 0) open.Peek().Element.Add(e);
                bool empty;
                while (true)
                {
                    p = Skip(p);
                    if (!More(p)) return -1;
                    if (s[p] == '/')
                    {
                        if (p + 1 >= s.Length || s[p + 1] != '>') return -1;
                        p += 2;
                        empty = true;
                        break;
                    }
                    if (s[p] == '>') { p++; empty = false; break; }
                    p = Attribute(p, out var key, out var text);
                    if (!More(p)) return -1;
                    XName attribute = XmlConvert.EncodeLocalName(key)!;
                    if (e.Attribute(attribute) != null) return -1;
                    e.Add(new XAttribute(attribute, text));
                }
                if (!empty) open.Push((e, name));

                // the content up to the next start tag
                while (true)
                {
                    if (open.Count == 0) return p;
                    p = Skip(p);
                    if (!More(p)) return -1;
                    if (s[p] != '<')
                    {
                        p = Text(p, out var t);
                        if (p < 0) return -1;
                        if (t.Length > 0) open.Peek().Element.Add(new XText(t));
                    }
                    else if (At(p, "</"))
                    {
                        string end = open.Pop().Name;
                        if (!At(p + 2, end)) return -1;
                        p = Skip(p + 2 + end.Length);
                        if (!More(p) || s[p] != '>') return -1;
                        p++;
                    }
                    else if (At(p, "<![CDATA["))
                    {
                        int end = s.IndexOf("]]>", p + 9, StringComparison.Ordinal);
                        if (end < 0) return -1;
                        var t = s.Substring(p + 9, end - p - 9);
                        if (!t.All(IsSpace)) open.Peek().Element.Add(new XCData(t));
                        p = end + 3;
                    }
                    else if (IsElement(p)) break;
                    else p = Other(p);
                }
            }
        }

        // ReadName
        int Name(int p, out string name)
        {
            name = "";
            if (!More(p) || !(IsAlpha(s[p]) || s[p] == '_')) return -1;
            int start = p;
            while (p < s.Length && (IsAlpha(s[p]) || char.IsAsciiDigit(s[p]) || s[p] is '_' or '-' or '.' or ':')) p++;
            name = s[start..p];
            return p;
        }

        // TiXmlAttribute::Parse
        int Attribute(int p, out string name, out string text)
        {
            text = "";
            p = Skip(Name(p, out name));
            if (!More(p) || s[p] != '=') return -1;
            p = Skip(p + 1);
            if (!More(p)) return -1;
            value.Clear();
            char quote = s[p];
            if (quote is '\'' or '"')
            {
                p++;
                while (p < s.Length && s[p] != quote) p = Char(p);
                p++;                                      // past the quote; the end of the text here is an error at the caller
            }
            else
                for (; p < s.Length && !IsSpace(s[p]) && s[p] is not ('/' or '>'); p++)
                {
                    if (s[p] is '\'' or '"') return -1;
                    value.Append(s[p]);
                }
            text = value.ToString();
            return p;
        }

        // ReadText with the white space condensed, up to the next '<'
        int Text(int p, out string text)
        {
            value.Clear();
            bool space = false;
            while (p < s.Length && s[p] != '<')
            {
                if (IsSpace(s[p])) { space = true; p++; continue; }
                if (space) value.Append(' ');
                space = false;
                p = Char(p);
            }
            text = value.ToString();
            return p < s.Length ? p : -1;
        }

        // GetChar and GetEntity: one character of a value
        int Char(int p)
        {
            if (s[p] != '&') { value.Append(s[p]); return p + 1; }
            if (p + 2 < s.Length && s[p + 1] == '#')
            {
                bool hex = s[p + 2] == 'x';
                int from = p + (hex ? 3 : 2), end = s.IndexOf(';', from);
                // a number it cannot read ends the client's parse, so the text ends here
                if (end < 0) return s.Length;
                uint code = 0;
                if (end > from && !uint.TryParse(s.AsSpan(from, end - from), hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out code))
                    return s.Length;
                if (Rune.IsValid(code)) value.Append(new Rune(code).ToString());
                return end + 1;
            }
            foreach (var (text, c) in Entities)
                if (At(p, text)) { value.Append(c); return p + text.Length; }
            return p + 1;
        }
    }
}
