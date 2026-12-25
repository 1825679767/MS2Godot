using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ms2.Formats.World;

/// <summary>
/// The words for a finger in place of the client's words for the mouse and the keys (docs/touch-controls.md, "Texts"): the
/// client's tooltips, hints and item descriptions say "Double-click", "right-click" or "mouse wheel", which a touch screen has
/// not. The words are swapped where a text is handed out to be drawn and only while <see cref="On"/>; the data and the tables
/// read from it are never changed. The client has no text of its own for a finger, so the new words are ours, and they name
/// what the touch layer really does: a long touch does what the double click and the right button do, a tap is the left
/// button, two fingers are the wheel. A text whose mouse words are not all known, or that asks for Shift with a click, which
/// no finger can do, stays as the data has it: never half of it.
/// </summary>
public static partial class TouchWords
{
    /// <summary>The last input was a finger (the game's input reader sets it).</summary>
    public static bool On { get => LastInput.Finger; set => LastInput.Finger = value; }

    // apart from the rules: they are built when the first text is swapped, not when a PC asks whether to
    static class LastInput { public static bool Finger; }

    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // In the patterns a blank is any run of blanks and line breaks, '~' the same or nothing.
    static Regex Rx(string p) => new(p.Replace(" ", @"\s+").Replace("~", @"\s*"), Options);

    // the data's "\n" (two letters) while the words are looked for: one letter, a line break to every pattern
    const char Break = '\u2028';

    static (Regex, string)[] Rules(params (string From, string To)[] rules) => Array.ConvertAll(rules, r => (Rx(r.From), r.To));

    // the tags of the client's texts; anything else in angle brackets is text
    static readonly Regex Tag = new(@"</?(?:font|b|i|u|p|br|a|img|span|li|textformat)\b[^<>]*>", Options);

    /// <summary>A mouse word a finished text must not hold any more. A mouse that is an animal, a lucky wheel and "duas vezes"
    /// (twice) of a skill are none.</summary>
    static readonly Regex Left = Rx(
        @"(?:right|left|double)[- ]?click|(?:right|left) mouse|mouse[- ]?(?:button|wheel|cursor|pointer|over)|scroll wheel|(?:your|the|a|hover|use|with) mouse\b(?! mascot)"
        + @"|(?:rechts|links|doppel)-?~klick|doppelgeklickt|maus(?:taste|rad|zeiger)|(?:rechte|linke)[nr]? maus|(?:der|die|mit) maus\b"
        + @"|bot[ãa]o (?:da )?(?:direit|esquerd)[oa]|cli(?:que|car|cando)[^.!?<>]{0,60} duas vezes|(?:clique|toque) duplo|duplo[- ]clique|(?:o|do|seu|um) mouse\b"
        + @"|(?:右|左|ダブル)クリック|マウス~(?:の~)?(?:右|左|ホイール|カーソル|オーバー|クリック|を|で)|ホイール(?:で|を|ボタン)"
        + @"|鼠标|右键|左键|双击|滚轮|右击|左击"
        + "|(?:\uB354\uBE14|\uC6B0|\uC88C)~\uD074\uB9AD|\uB9C8\uC6B0\uC2A4|\uC624\uB978\uCABD \uBC84\uD2BC");

    /// <summary>What no finger does: a click with Shift, Control or another key held, and a pad's stick.</summary>
    static readonly Regex NoFinger = Rx(@"(?<![a-z])(?:shift|ctrl|strg)(?![a-z])|gamepad|(?:left|right) stick|[左右]スティック|摇杆|along with the .{1,30} shortcut|umschalt|回车|组合键|快捷键与|hold the .{1,24} key and (?:right|left|double)[- ]?click|\]~\+~mouse"
        + "|\\]~(?:\u30AD\u30FC|\u952E) \\+|\\]~\uD0A4 \\+ \uB9C8\uC6B0\uC2A4|\uC2A4\uD2F1\uC744? \uB354\uBE14|\uB2E8\uCD95\uD0A4\uC640 \uD568\uAED8");

    static readonly (Regex From, string To)[] Swaps = Rules(
        // English
        (@"\b(?:double[- ]?click or right[- ]?click|right[- ]?click or double[- ]?click)\b", "touch and hold"),
        (@"\b(?:right|double)[- ]?clicking(?: on\b)?(?: (?:with )?(?:your|the) mouse\b| with your(?=~\.))?", "touching and holding"),
        (@"\b(?:right|double)[- ]?click and open\b", "touch and hold to open"),
        (@"\bleft[- ]?clicking and dragging\b", "dragging"),
        (@"\bleft[- ]?clicking(?: on\b)?(?: with (?:your|the) mouse\b)?", "tapping"),
        (@"\b(?:with|by) an? (?:right|double)[- ]?click\b", "by touching and holding"),
        (@"\ban? (?:right|double)[- ]?click\b", "a long touch"),
        (@"\b(?:right|double)[- ]?click(?: on\b)?(?: (?:with )?(?:your|the) mouse\b| with your(?=~\.))?", "touch and hold"),
        (@"\bleft[- ]?click(?: on\b)?(?: with (?:your|the) mouse\b)?", "tap"),
        // German
        (@"\bmit der rechten maustaste auf ([^.!?]{1,40}?) klickst\b", "lange auf $1 tippst"),
        (@"\bmit doppelklick~oder rechtsklick\b", "durch langes Tippen"),
        (@"\b(?:doppelklicken?|rechts-?klicken?)~, um\b", "lange tippen, um"),
        (@"\b(?:zum|zur) (\w+) (?:doppelklicken|rechts-?klicken)\b", "zum $1 lange tippen"),
        (@"\b(?:doppel|rechts)-?klicken? (?:(?:mit der|mit deiner) maus )?auf\b", "tippe lange auf"),
        (@"\bklicken? mit der rechten maustaste auf\b", "tippe lange auf"),
        (@"\bklicke mit rechts auf\b", "tippe lange auf"),
        (@"\bdoppelklicke anschließend auf\b", "tippe anschließend lange auf"),
        (@"\bklicke ((?:in|im) [^.!?]{1,40}?) mit der rechten maustaste auf\b", "tippe $1 lange auf"),
        (@"\bmit der rechten maustaste anklick", "lange antipp"),
        (@"\b(?:rechts-?|doppel)klicke\b", "tippe lange"),
        (@"\b(?:mit|per|durch|via|mittels) (?:(?:einem|einen) )?(?:rechts-?klick|doppel-?klick)(?: (?:der|mit der) maus)?\b", "durch langes Tippen"),
        (@"\b(?:rechts|doppel)-?klick\b", "langes Tippen"),
        (@"\bdoppelklickst\b", "lange tippst"),
        (@"\b(?:doppel|rechts)-?klicken\b", "lange tippen"),
        (@"\b(?:mit|per|durch|via|mittels) (?:(?:einem|einen) )?links-?klick und ziehen\b", "durch Ziehen"),
        (@"\b(?:mit|per|durch|via|mittels) (?:(?:einem|einen) )?links-?klick\b", "durch Tippen"),
        (@"\blinks-?klicken?\b", "tippen"),
        (@"\blinks-?klick\b", "Tippen"),
        (@"\b(?:fahre?|bewege) (?:mit (?:der maus|dem mauszeiger)|die maus|den mauszeiger) (?:über|auf)\b", "tippe lange auf"),
        (@"\bmit (?:dem|deinem) mausrad\b", "mit zwei Fingern"),
        (@"\bdas mausrad\b", "zwei Finger"),
        (@"\bmenü mit mauszeiger wählen\b", "tippe auf ein Menü"),
        (@"\bdurch loslassen der maustaste\b", "durch Loslassen"),
        // Portuguese
        (@"\bcli(?:que|car) duas vezes ou (?:cli(?:que|car) )?com o botão (?:direito|da direita)(?: do mouse)?\b", "toque e segure"),
        (@"\bcli(?:cando|que|car) duas vezes com o botão esquerdo(?: do mouse)?(?= para (?:invocar|aprender)|,)", "toque e segure"),
        (@"\bclique ((?:n[oae]\w*|em|aqui)(?: [^.!?]{1,40}?)?) (?:duas vezes|com o botão (?:direito|da direita)(?: do mouse)?)", "toque e segure $1"),
        (@"\bclicar ((?:n[oae]\w*|em)(?: [^.!?]{1,40}?)?) com o botão (?:direito|da direita)(?: do mouse)?\b", "tocar e segurar $1"),
        (@"\bclicando ((?:n[oae]\w*|em)(?: [^.!?]{1,40}?)?) com o botão (?:direito|da direita)(?: do mouse)?\b", "tocando e segurando $1"),
        (@"\bclicando-a com o botão (?:direito|da direita)(?: do mouse)?\b", "tocando e segurando nela"),
        (@"\bclicando (?:duas vezes(?: com (?:o|seu) mouse)?|com o botão (?:direito|da direita)(?: (?:do|de seu) mouse)?)", "tocando e segurando"),
        (@"\bclicar (?:duas vezes(?: com o mouse)?|com o botão (?:direito|da direita)(?: do mouse)?)", "tocar e segurar"),
        (@"\bclique (?:duas vezes(?: com o mouse)?|com o botão (?:direito|da direita)(?: do mouse)?)", "toque e segure"),
        (@"\bpressione o botão direito do mouse\b", "toque e segure"),
        (@"\bclicando e arrastando com o botão da esquerda do mouse", "arrastando"),
        (@"\bclicando com o botão (?:esquerdo|da esquerda)(?: do mouse)?", "tocando"),
        (@"\buse o mouse e (abra|verifique) o menu\b", "toque e $1 o menu"),
        (@"\buse o mouse para arrastar e posicionar\b", "arraste e posicione"),
        (@"\bcom (?:um )?(?:clique duplo|duplo clique)(?: do mouse)?\b", "com um toque longo"),
        (@"\bclique com o botão esquerdo(?: do mouse)?", "toque"),
        (@"\ba (?:roda|rodinha) do mouse\b", "dois dedos"),
        (@"\b(?:passe|coloque|deixe) o (?:cursor do )?mouse (?:sobre|em cima de)\b", "toque e segure"),
        (@"\bcom o clique de um mouse\b", "com um toque"),
        (@"\bclique de um mouse\b", "toque"),
        (@"(?<=\barraste\b[^.!?]{0,60}) (?:usando|com) (?:o|seu) mouse\b", ""),
        // Japanese
        (@"(?:マウス~の?~)?(?:ダブル|右)クリック(?:または|もしくは|か)(?:マウス~の?~)?(?:ダブル|右)クリック", "長押し"),
        (@"(?:マウス~の?~)?(?:ダブル|右)クリック", "長押し"),
        (@"マウス~の?~左?クリック|左クリック", "タップ"),
        (@"マウス~の?~ホイール", "2本指"),
        (@"マウスオーバー", "長押し"),
        (@"に~マウス(?:カーソル|ポインター?)?を~(?:合わせると|乗せると|のせると)", "を長押しすると"),
        (@"に~マウス(?:カーソル|ポインター?)?を~(?:合わせて|乗せて|のせて)", "を長押しして"),
        (@"に~マウス(?:カーソル|ポインター?)?を~(?:合わせれば|乗せれば|のせれば)", "を長押しすれば"),
        (@"マウス(?:カーソル|ポインター?)?を~(?:合わせると|乗せると|のせると)", "長押しすると"),
        (@"マウス(?:カーソル|ポインター?)?を~(?:合わせて|乗せて|のせて)", "長押しして"),
        (@"マウス(?:カーソル|ポインター?)?を~(?:合わせれば|乗せれば|のせれば)", "長押しすれば"),
        (@"マウスでドラッグ", "ドラッグ"),
        // Korean
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uB610\uB294~(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uC73C\uB85C", "\uAE38\uAC8C \uB20C\uB7EC"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uB610\uB294", "\uAE38\uAC8C \uB204\uB974\uAC70\uB098"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~(?:\uD55C~)?\uD6C4", "\uAE38\uAC8C \uB204\uB978 \uD6C4"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uD558\uACE0", "\uAE38\uAC8C \uB204\uB974\uACE0"),
        ("\uB9C8\uC6B0\uC2A4 \uC62C\uB824(?= )", "\uB20C\uB7EC\uC11C"),
        ("(?<=\uC544\uC774\uCF58)\uC5D0 \uB9C8\uC6B0\uC2A4 \uCEE4\uC11C\uB97C \uC62C\uB9AC\uBA74", "\uC744 \uAE38\uAC8C \uB204\uB974\uBA74"),
        ("(?:\uB9C8\uC6B0\uC2A4 (?:\uC88C~)?|\uC88C~)\uD074\uB9AD~\uC73C\uB85C", "\uB20C\uB7EC"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?\uC88C~\uD074\uB9AD \uD6C4", "\uB204\uB978 \uD6C4"),
        ("\uB9C8\uC6B0\uC2A4\uB85C \uB4DC\uB798\uADF8", "\uB4DC\uB798\uADF8"),
        ("\uB9C8\uC6B0\uC2A4~\uD720\uC744 \uC870\uC815\uD558\uBA74", "\uB450 \uC190\uAC00\uB77D\uC73C\uB85C \uC870\uC815\uD558\uBA74"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uB9CC~\uD558\uBA74", "\uAE38\uAC8C \uB204\uB974\uAE30\uB9CC \uD558\uBA74"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uD558\uC2DC\uBA74", "\uAE38\uAC8C \uB204\uB974\uC2DC\uBA74"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uD558\uBA74", "\uAE38\uAC8C \uB204\uB974\uBA74"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD) \uC2DC(?= )", "\uAE38\uAC8C \uB204\uB974\uBA74"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uD558\uAC70\uB098", "\uAE38\uAC8C \uB204\uB974\uAC70\uB098"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~\uD574\uC11C", "\uAE38\uAC8C \uB20C\uB7EC\uC11C"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)~(?:\uD558\uC5EC|\uD574)(?= )", "\uAE38\uAC8C \uB20C\uB7EC"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)\uC73C\uB85C", "\uAE38\uAC8C \uB20C\uB7EC"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?(?:\uB354\uBE14~\uD074\uB9AD|\uC6B0~\uD074\uB9AD)(?=~(?:$|[.,)>]))", "\uAE38\uAC8C \uB204\uB974\uAE30"),
        ("\uB9C8\uC6B0\uC2A4 \uD720", "\uB450 \uC190\uAC00\uB77D"),
        ("(?:\uB9C8\uC6B0\uC2A4 )?\uC88C~\uD074\uB9AD", "\uB204\uB974\uAE30"),
        // Chinese
        (@"(?:双击|右击)(?:或者?|/)(?:双击|右击|(?:点击|单击)?鼠标右键(?:点击|单击)?)", "长按"),
        (@"点击~鼠标~左键", "点击"),
        (@"移动鼠标并打开菜单", "点击并打开菜单"),
        (@"(?:鼠标~左键~|鼠标~)双击", "长按"),
        (@"右击~鼠标", "长按"),
        (@"按住~鼠标~左键~拖放", "长按并拖放"),
        (@"用鼠标~点击", "点击"),
        (@"双击~鼠标~(?:左键)?|(?:双击~)?(?:点击|按下|单击)~鼠标~右键(?:点击)?|(?:鼠标~)?右键~(?:点击|单击|双击)|(?:鼠标~)?右击|双击|鼠标~右键", "长按"),
        (@"(?:鼠标~)?左键~(?:点击|单击)|点击~鼠标(?:~左键)?|(?:鼠标~)左击", "点击"),
        (@"鼠标~(?:中键~)?滚轮|滚轮", "双指"),
        (@"(?:将|把)?鼠标(?:光标|指针)?~(?:移动至|移动到|移至|移到|悬浮|悬停|放)(?:在|到|于)?([^，。！!~\s]{1,14}?)上方?(?=即?可)", "长按$1"),
        (@"(?:将|把)?鼠标(?:光标|指针)?~(?:移动至|移动到|移至|移到|悬浮|悬停|放)(?:在|到|于)?", "长按"),
        (@"\bmouse~over and\b", "tap and"),
        (@"\b(?:(?:hover|move|place|put) (?:the |your )?mouse(?: cursor| pointer)?|mouse)~over\b", "touch and hold"),
        (@"\b(?:use|scroll) (?:the|your) (?:mouse|scroll) wheel\b", "use two fingers"),
        (@"\b(?:the|your) (?:mouse|scroll) wheel\b|\bscroll wheel\b", "two fingers"),
        (@"\bthe click of (?:a|the|your) mouse\b", "a tap"),
        (@"\bclick of (?:a|the|your) mouse\b", "tap"),
        (@"(?<=\bdrag\b[^.!?]{0,60}) (?:with|using) (?:your|the) mouse\b", ""),
        (@"(?<=\bdragging) (?:the|your) mouse\b", ""));

    static readonly string[] Stems = { "click", "mouse", "wheel", "klick", "maus", "bot", "cli", "クリック", "マウス", "ホイール", "鼠标", "键", "击", "滚轮", "\uD074\uB9AD", "\uB9C8\uC6B0\uC2A4" };

    static readonly Dictionary<string, string> done = new();
    const int Kept = 4096;

    /// <summary><paramref name="text"/> for the screen: with the words for a finger while <see cref="On"/>, else as it is.</summary>
    public static string Shown(string text) => On ? Swapped(text) : text;

    /// <summary><paramref name="text"/> with the words for a finger, or the same string when it has no mouse word or one that is
    /// not known.</summary>
    public static string Swapped(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        lock (done)
        {
            if (done.TryGetValue(text, out var known)) return known;
            if (done.Count >= Kept) done.Clear();
            return done[text] = MayName(text) ? Swap(text, Swaps, Left, false) : text;
        }
    }

    static bool MayName(string text)
    {
        foreach (var s in Stems)
            if (text.Contains(s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The text holds a mouse word (what <see cref="Swapped"/> leaves when it does not know them all).</summary>
    public static bool NamesMouse(string text) => !string.IsNullOrEmpty(text) && Left.IsMatch(Tag.Replace(text, "").Replace("\\n", "\u2028"));

    /// <summary>The text asks for something no finger does.</summary>
    internal static bool AsksForMore(string text) => NoFinger.IsMatch(Tag.Replace(text, "").Replace("\\n", "\u2028"));

    /// <summary>The text with every rule applied. The same string when nothing changed (<paramref name="changed"/>: the caller
    /// changes something in it anyway), when it asks for something no finger does, or when a word of <paramref name="left"/> is
    /// still in it.</summary>
    static string Swap(string text, (Regex From, string To)[] rules, Regex left, bool changed)
    {
        // the text without its tags, and for each letter the piece between two tags it came from
        var tags = Tag.Matches(text);
        var plain = new StringBuilder(text.Length);
        var piece = new List<int>(text.Length);
        int at = 0;
        for (int t = 0; t <= tags.Count; t++)
        {
            int end = t < tags.Count ? tags[t].Index : text.Length;
            for (int i = at; i < end; i++)
            {
                bool lineBreak = text[i] == '\\' && i + 1 < end && text[i + 1] == 'n';
                plain.Append(lineBreak ? Break : text[i]);
                piece.Add(t);
                if (lineBreak) i++;
            }
            if (t < tags.Count) at = end + tags[t].Length;
        }
        var s = plain.ToString();
        if (NoFinger.IsMatch(s)) return text;
        foreach (var (from, to) in rules)
        {
            for (var m = from.Match(s); m.Success;)
            {
                var r = m.Result(to);
                if (r.Length > 0 && char.IsUpper(m.Value.TrimStart()[0]) && char.IsLower(r[0]))
                    r = char.ToUpper(r[0], CultureInfo.InvariantCulture) + r[1..];
                int home = Home(piece, m.Index, m.Length);
                piece.RemoveRange(m.Index, m.Length);
                piece.InsertRange(m.Index, Enumerable.Repeat(home, r.Length));
                s = s[..m.Index] + r + s[(m.Index + m.Length)..];
                changed = true;
                m = from.Match(s, m.Index + r.Length);
            }
        }
        if (!changed || left.IsMatch(s)) return text;
        var o = new StringBuilder(text.Length + 16);
        int c = 0;
        for (int t = 0; t <= tags.Count; t++)
        {
            for (; c < s.Length && piece[c] == t; c++)
                if (s[c] == Break) o.Append("\\n"); else o.Append(s[c]);
            if (t < tags.Count) o.Append(tags[t].Value);
        }
        return o.ToString();
    }

    /// <summary>The piece that holds most of the letters: the new words take its colour.</summary>
    static int Home(List<int> piece, int from, int length)
    {
        int best = piece[from], most = 0;
        for (int i = from; i < from + length;)
        {
            int j = i;
            while (j < from + length && piece[j] == piece[i]) j++;
            if (j - i > most) (best, most) = (piece[i], j - i);
            i = j;
        }
        return best;
    }
}
