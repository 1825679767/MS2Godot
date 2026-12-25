using System.Text;
using System.Text.RegularExpressions;

namespace Ms2.Formats.World;

/// <summary>
/// The guide's sentences that tell to press a key (stringguide.xml), for a finger: the key's cap ([[keyAction:jump]]) becomes a
/// cap with the action's own name, which is what the touch button does, the arrow keys become the stick, Escape the X of a
/// window or, where no window is open, the device's way back, and the key that enlarges the minimap a tap on it. The caps are
/// what the pane draws, so the new ones are [[keyText:...]] tags. A sentence with a key that has no finger way (the slots by
/// their number, the pad's mouse mode), or that still names a key at the end, stays whole as the data has it.
/// </summary>
public static partial class TouchWords
{
    // One letter stands for a cap while the sentence is changed: <A> an action's button, <S> its second key, <M> an arrow key,
    // <X> Escape, <T> the key that enlarges the minimap, <D> the four arrows, <I> the key of the build mode, <W> the world map's.
    const char ActionCap = '\uE000', MoveCap = '\uE100', SecondCap = '\uE200', EscCap = '\uE201', MapSizeCap = '\uE202', ArrowsCap = '\uE203', BuildCap = '\uE204', WorldMapCap = '\uE205';
    /// <summary>In a new text (&lt;a&gt; in the rules): the name of the action button, as a word.</summary>
    const char ActionWord = '\uE206';

    static readonly string[] ActionNames = { "attack", "jump", "totalAction", "get", "dialogInventory", "dialogMyInfo" };
    static readonly string[] MoveNames = { "moveUp", "moveDown", "moveLeft", "moveRight" };
    static readonly string[] MoveKeys = { "Up", "Down", "Left", "Right" };

    static string Caps(string p) => p.Replace("<A>", "[\uE000-\uE0FF]").Replace("<M>", "[\uE100-\uE1FF]").Replace("<S>", "\uE200").Replace("<X>", "\uE201")
        .Replace("<T>", "\uE202").Replace("<D>", "\uE203").Replace("<I>", "\uE204").Replace("<W>", "\uE205").Replace("<a>", "\uE206");

    static (Regex, string)[] GuideRules(params (string From, string To)[] rules) => Rules(Array.ConvertAll(rules, r => (Caps(r.From), Caps(r.To))));

    static readonly Regex CapTag = new(@"\[\[(key[A-Za-z]+):([^\]]*)\]\]", RegexOptions.CultureInvariant);

    /// <summary>The rules of one script, and the words of a key none of them may leave.</summary>
    sealed record GuideScript((Regex From, string To)[] Rules, Regex Left);

    // each is built when the first sentence of its script is shown
    static class LatinGuide
    {
        internal static readonly GuideScript It = new(GuideRules(
            (@"(<A>) (?:or|oder|ou) <S>", "$1"),
            (@"<I> (?:or|oder auf|ou) ", ""),
            (@"^<W>~", ""),
            // English
            (@"\b(?:press|use) the (?:<X>|esc) key to stop\b", "use the back key or gesture to stop"),
            (@"(<X>) key\b", "$1 button"),
            (@"\[esc\]", "[X]"),
            (@"\bpress the (?:<T>|tab) key to (?:see|view|expand) (?:the|your) (?:larger )?minimap\b", "tap the minimap to expand it"),
            (@"\bby pressing the (<M><M>) directional keys at the same time\b", "by holding the stick between $1"),
            (@"\bwhile holding the (<M><M>) keys\b", "while holding the stick between $1"),
            (@"\bpress 2 directional keys at the same time\b", "push the stick between two directions"),
            (@"\bpress the directional keys\b", "use the stick"),
            (@"\b(?:the|your) (<M>+) directional keys\b", "the stick $1"),
            (@"\b(?:the|your) directional keys\b", "the stick"),
            (@"\b(?:press|hold) the (<M>) key\b", "push the stick $1"),
            (@"\bhold (<M>) to\b", "push the stick $1 to"),
            (@"\bpress the (<M>) (?=fly\b)", "push the stick $1 to "),
            (@"\bthe (<M>), (<M>),? and (<A>) keys\b", "the stick $1$2 and the $3 button"),
            (@"(<A>) key(s?)\b", "$1 button$2"),
            (@"(?<=\bbasic attack )key\b", "button"),
            (@"\bshortcut key \[L\] or ", ""),
            (@"\bspace (?:or X )?key\b", "<a> button"),
            (@"\bquickslot (?:shortcut )?key\b", "quickslot"),
            (@"~\(default hotkey \[Z\]\)", ""),
            (@"\bor configure the shortcut keys and use\b", "or put it on a quickslot and use it"),
            // German; "Taste" is a button too
            (@"\bdrücke die taste <X>, um (?=mit dem angeln|die aufführung)", "nutze die Zurück-Taste oder -Geste, um "),
            (@"\bdrücke die (?:taste <T>|tabulatortaste), um (?:die|eine) (?:größere )?mini?karte (?:anzuzeigen|zu vergrößern)\b", "tippe auf die Minikarte, um sie zu vergrößern"),
            (@"\bindem du die richtungstasten (<M><M>) gleichzeitig drückst\b", "indem du den Stick zwischen $1 hältst"),
            (@"\bwährend du die tasten (<M><M>) gedrückt hältst\b", "während du den Stick zwischen $1 hältst"),
            (@"\b(?:mit den|mit hilfe der|mithilfe der) richtungstasten\b", "mit dem Stick"),
            (@"\bdrücke zwei richtungstasten gleichzeitig\b", "drücke den Stick zwischen zwei Richtungen"),
            (@"\b(?:nutze|benutze|verwende|drücke) die richtungstasten\b", "nutze den Stick"),
            (@"\bhalte (?:die taste )?(<M>) gedrückt\b", "halte den Stick $1"),
            (@"\bdrücke die (?:richtungs)?taste (<M>)", "drücke den Stick $1"),
            (@"\bdie tasten (<M>), (<M>) und (<A>)", "den Stick $1$2 und die Taste $3"),
            (@"\bdas tastaturkürzel \[L\] oder ", ""),
            (@"\[leertaste\]", "[<a>]"),
            (@"\bauf leertaste oder \[X\]", "auf die Taste <a>"),
            (@"(?<=\bdrücke die )leertaste\b", "Taste <a>"),
            (@"\bdas tastaturkürzel auf dem fixplatz\b", "der Fixplatz"),
            (@"~\(standardmäßiger hotkey: \[Z\]\)", ""),
            (@"\boder lege tastaturkürzel fest und benutze sie dann\b", "oder lege es auf einen Fixplatz und benutze es dann"),
            // Portuguese
            (@"\bpressione (?:a tecla )?(?:<X>|esc) para parar\b", "use o botão ou gesto de voltar para parar"),
            (@"\bpressione (?:<T>|a tecla tab) para (?:ver|expandir) (?:o|seu) minimapa\b", "toque no minimapa para expandi-lo"),
            (@"\bpressionando os comandos direcionais (<M><M>) ao mesmo tempo\b", "mantendo o analógico entre $1"),
            (@"\benquanto pressiona os comandos (<M><M>)", "enquanto mantém o analógico entre $1"),
            (@"\b(?:o comando direcional|os comandos direcionais)\b", "o analógico"),
            (@"\bpressione (<M>) para\b", "mova o analógico $1 para"),
            (@"\buse (<M>), (<M>) e (<A>)", "use o analógico $1$2 e o botão $3"),
            (@"\buse (<M>+) para\b", "use o analógico $1 para"),
            (@"\bpressione os comandos para mover-se\b", "use o analógico para mover-se"),
            (@"\b(o|do|pelo) comando (?=<A>|de ataque)", "$1 botão "),
            (@"\ba tecla (?=<A>)", "o botão "),
            (@"\ba tecla atalho \[L\] ou ", ""),
            (@"\b(?:a tecla espaço|as teclas espaço ou X)\b", "o botão <a>"),
            (@"\bcomando de espaço rápido\b", "espaço rápido"),
            (@"~\(tecla de atalho padrão \[Z\]\)", "")),
            Rx(@"(?<!\bback )\bkeys?\b|hotkey|shortcut|\besc\b|(?:richtungs|leer|tabulator)taste|tastaturkürzel|\bteclas?\b|\bcomandos?\b|\batalho\b"));
    }

    static class JapaneseGuide
    {
        internal static readonly GuideScript It = new(GuideRules(
            (@"(<A>)または<S>", "$1"),
            (@"<I>または", ""),
            (@"^<W>~", ""),
            (@"(?:<X>|ESC)キーを押すと、?(?=釣り|演奏)", "端末の戻る操作をすると、"),
            (@"\[Esc\]", "[X]"),
            (@"ときは<T>キーを押して", "ときはミニマップをタップして"),
            (@"<T>キーを押してミニマップを", "ミニマップをタップして"),
            (@"Tabキーを押してミニマップを拡張させて", "ミニマップをタップして拡大して"),
            (@"方向キー~(<M><M>)~を一緒に押して", "スティックを$1の間に倒して"),
            (@"方向キー~(<M>+)~を押して", "スティックを$1に倒して"),
            (@"方向キー~(<M>+)", "スティック$1"),
            (@"(<M><M>)を押したまま", "スティックを$1の間に倒したまま"),
            (@"(<M><M>)と(<A>)キー", "スティック$1と$2ボタン"),
            (@"(<M>)(?:キー)?を押して", "スティックを$1に倒して"),
            (@"方向キー2つを同時に押して", "スティックを2つの方向の間に倒して"),
            (@"方向キーを押すと", "スティックを倒すと"),
            (@"方向キー", "スティック"),
            (@"(<A>|<X>)キー", "$1ボタン"),
            (@"(?<=基本攻撃)キー", "ボタン"),
            (@"ショートカットキー\[L\]や", ""),
            (@"Spaceキー(?:またはXキー)?", "<a>ボタン"),
            (@"クイックスロットショートカットキー", "クイックスロット"),
            (@"~[(（]ショートカットキー\[Z\][)）]", ""),
            (@"ショートカットキーを設定して使用", "クイックスロットに登録して使用")),
            Rx(@"キー(?![ァ-ヺー])|ESC"));
    }

    static class ChineseGuide
    {
        internal static readonly GuideScript It = new(GuideRules(
            (@"(<A>)或<S>", "$1"),
            (@"<I>或", ""),
            (@"^<W>~", ""),
            (@"(?:如果)?按下?(?:<X>|ESC)键(?=，?可以(?:取消|中断))", "使用返回键或返回手势"),
            (@"\[Esc\]~键", "[X]按钮"),
            (@"请按<T>键", "请点击小地图"),
            (@"按下?(?:<T>|Tab)键，?放大小地图", "点击小地图将其放大"),
            (@"(?:通过)?同时按[下住]方向键~(<M><M>)", "将摇杆推向$1之间"),
            (@"按住(<M><M>)键?", "将摇杆推向$1之间"),
            (@"(?:按下?|使用|通过)方向键~(<M>+)", "使用摇杆$1"),
            (@"通过(<M><M>)和(<A>)键", "使用摇杆$1和$2按钮"),
            (@"按[下住]?(<M>)键?", "将摇杆推向$1"),
            (@"同时按住2个方向键", "将摇杆推向两个方向之间"),
            (@"按下方向键", "推动摇杆"),
            (@"方向键", "摇杆"),
            (@"(<A>|<X>)键", "$1按钮"),
            (@"快捷键\[L\]或", ""),
            (@"\[空格\]~键", "[<a>]按钮"),
            (@"空格(?:或X)?键", "<a>按钮"),
            (@"快捷键(?=能帮助您)", "快捷栏"),
            (@"按下快捷键", "使用快捷栏"),
            (@"~[(（]快捷键\[Z\][)）]", ""),
            (@"设置快捷键来使用", "放入快捷栏来使用")),
            Rx(@"(?<!返回|关)键|ESC"));
    }

    static class KoreanGuide
    {
        internal static readonly GuideScript It = new(GuideRules(
            (@"(<A>)~\uB610\uB294~<S>", "$1"),
            (@"<I>~\uB610\uB294 ", ""),
            (@"^<W>~", ""),
            (@"(?:<X>|ESC)~\uD0A4\uB97C \uB204\uB974\uBA74(?= (?:\uB09A\uC2DC|\uC5F0\uC8FC))", "\uB4A4\uB85C \uAC00\uAE30\uB97C \uB204\uB974\uBA74"),
            (@"\[Esc\]", "[X]"),
            (@"<T>~\uD0A4\uB97C \uB20C\uB7EC \uBBF8\uB2C8\uB9F5 \uD06C\uAC8C", "\uBBF8\uB2C8\uB9F5\uC744 \uB20C\uB7EC \uD06C\uAC8C"),
            (@"(?:<T>|Tab)~\uD0A4\uB97C \uB20C\uB7EC \uBBF8\uB2C8\uB9F5\uC744", "\uBBF8\uB2C8\uB9F5\uC744 \uB20C\uB7EC"),
            (@"\uC2F6\uC744 \uB550 <T>~\uD0A4\uB97C", "\uC2F6\uC744 \uB550 \uBBF8\uB2C8\uB9F5\uC744"),
            (@"\uBC29\uD5A5\uD0A4~(<M><M>)~\uB97C \uD568\uAED8 \uB20C\uB7EC", "\uC2A4\uD2F1\uC744 $1 \uC0AC\uC774\uB85C \uBC00\uC5B4"),
            (@"\uBC29\uD5A5\uD0A4~(<M>+)~\uB97C?~\uB20C\uB7EC", "\uC2A4\uD2F1\uC744 $1 \uCABD\uC73C\uB85C \uBC00\uC5B4"),
            (@"\uBC29\uD5A5\uD0A4~(<M>+)", "\uC2A4\uD2F1 $1"),
            (@"(<M><M>)~\uB97C \uB204\uB978 \uCC44", "\uC2A4\uD2F1\uC744 $1 \uC0AC\uC774\uB85C \uBBFC \uCC44"),
            (@"(<M><M>)\uC640 (<A>)~\uD0A4\uB85C", "\uC2A4\uD2F1 $1\uC640 $2 \uBC84\uD2BC\uC73C\uB85C"),
            (@"(<M>)~\uD0A4?\uB97C \uB20C\uB7EC", "\uC2A4\uD2F1\uC744 $1 \uCABD\uC73C\uB85C \uBC00\uC5B4"),
            (@"\uBC29\uD5A5\uD0A4 2\uAC1C\uB97C \uB3D9\uC2DC\uC5D0 \uB20C\uB7EC", "\uC2A4\uD2F1\uC744 \uB450 \uBC29\uD5A5 \uC0AC\uC774\uB85C \uBC00\uC5B4"),
            (@"\uBC29\uD5A5\uD0A4\uB97C \uB204\uB974\uBA74", "\uC2A4\uD2F1\uC744 \uBC00\uBA74"),
            (@"\uBC29\uD5A5\uD0A4\uB97C", "\uC2A4\uD2F1\uC744"),
            (@"(<A>|<X>)~\uD0A4\uB97C", "$1 \uBC84\uD2BC\uC744"),
            (@"(<A>|<X>)~\uD0A4\uB85C", "$1 \uBC84\uD2BC\uC73C\uB85C"),
            (@"(<A>|<X>)~\uD0A4\uB294", "$1 \uBC84\uD2BC\uC740"),
            (@"(<A>|<X>)~\uD0A4\uC640", "$1 \uBC84\uD2BC\uACFC"),
            (@"(<A>|<X>)~\uD0A4\uAC00", "$1 \uBC84\uD2BC\uC774"),
            (@"(<A>|<X>)~\uD0A4", "$1 \uBC84\uD2BC"),
            (@"(?<=\uAE30\uBCF8 \uACF5\uACA9 )\uD0A4\uB97C", "\uBC84\uD2BC\uC744"),
            (@"\uB2E8\uCD95\uD0A4 \[L\]\uC774\uB098 ", ""),
            (@"Space (?:\uB610\uB294 X )?\uD0A4\uB97C", "<a> \uBC84\uD2BC\uC744"),
            (@"\uD035\uC2AC\uB86F \uB2E8\uCD95\uD0A4\uB97C", "\uD035\uC2AC\uB86F\uC744"),
            (@"~\(\uB2E8\uCD95\uD0A4 \[Z\]\)", ""),
            (@"\uB2E8\uCD95\uD0A4\uB97C \uC124\uC815\uD574 \uC774\uC6A9", "\uD035\uC2AC\uB86F\uC5D0 \uB4F1\uB85D\uD574 \uC774\uC6A9")),
            Rx(@"(?:\uBC29\uD5A5|\uB2E8\uCD95|Tab|Space|ESC)~\uD0A4|(?<![\uAC00\uC9C0]\uB9AC)\uD0A4(?:\uB97C|\uB85C|\uB294|\uC640|\uAC00)|ESC"));
    }

    static GuideScript ScriptOf(string text)
    {
        bool han = false;
        foreach (char c in text)
            if (c is >= '\uAC00' and <= '\uD7A3') return KoreanGuide.It;
            else if (c is >= '\u3041' and <= '\u30FA') return JapaneseGuide.It;
            else han |= c is >= '\u4E00' and <= '\u9FFF';
        return han ? ChineseGuide.It : LatinGuide.It;
    }

    static readonly Dictionary<string, string> guided = new();
    static string guidedWith = "";

    /// <summary>A guide's sentence for the screen: with a finger's words and caps while <see cref="On"/>, else as it is.</summary>
    /// <param name="caption">The name of an action ("jump") as the key settings show it; "" when there is none.</param>
    public static string GuideShown(string text, Func<string, string> caption) => On ? GuideSwapped(text, caption) : text;

    /// <inheritdoc cref="GuideShown"/>
    public static string GuideSwapped(string text, Func<string, string> caption)
    {
        if (string.IsNullOrEmpty(text)) return text;
        text = Swapped(text);
        var language = caption("totalAction") ?? "";
        lock (guided)
        {
            if (guidedWith != language || guided.Count >= Kept) guided.Clear();
            guidedWith = language;
            if (guided.TryGetValue(text, out var known)) return known;
            return guided[text] = SwapKeys(text, caption);
        }
    }

    static string SwapKeys(string text, Func<string, string> caption)
    {
        bool known = true, any = false;
        var s = CapTag.Replace(text, m =>
        {
            char cap = CapOf(m.Groups[1].Value, m.Groups[2].Value);
            known &= cap != 0;
            any = true;
            return cap.ToString();
        });
        if (!known) return text;
        var script = ScriptOf(s);
        var r = Swap(s, script.Rules, script.Left, any);
        if (ReferenceEquals(r, s)) return text;
        var o = new StringBuilder(r.Length + 32);
        foreach (char c in r)
        {
            if (c is < ActionCap or > ActionWord) { o.Append(c); continue; }
            if (c >= MoveCap && c < MoveCap + MoveKeys.Length) o.Append("[[keyText:").Append(MoveKeys[c - MoveCap]).Append("]]");
            else if (c == EscCap) o.Append("[[keyText:X]]");
            else if (c == ArrowsCap) o.Append("[[keyDirection:1]]");
            else
            {
                string action = c < MoveCap ? ActionNames[c - ActionCap] : c == SecondCap ? "attack" : c == ActionWord ? "totalAction" : "";
                string name = action.Length == 0 ? "" : caption(action) ?? "";
                if (name.Length == 0) return text;        // a cap no rule took away, or an action without a name
                if (c == ActionWord) o.Append(name); else o.Append("[[keyText:").Append(name).Append("]]");
            }
        }
        return o.ToString();
    }

    static char CapOf(string tag, string value)
    {
        switch (tag)
        {
            case "keyDirection": return ArrowsCap;
            case "keyText": return value == "Esc" ? EscCap : value == "Tab" ? MapSizeCap : '\0';
            case "keyActionSub": return value == "attack" ? SecondCap : '\0';
            case "keyAction":
                int i = Array.IndexOf(ActionNames, value);
                if (i >= 0) return (char)(ActionCap + i);
                i = Array.IndexOf(MoveNames, value);
                if (i >= 0) return (char)(MoveCap + i);
                return value switch { "minimapExtendView" => MapSizeCap, "install" => BuildCap, "dialogMap" => WorldMapCap, _ => '\0' };
            default: return '\0';
        }
    }
}
