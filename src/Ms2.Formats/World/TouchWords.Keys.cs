using System.Text.RegularExpressions;

namespace Ms2.Formats.World;

/// <summary>
/// The texts of the interface's own tables (korflash.xml, stringcommon.xml), which are known by their key: some name a key in
/// their title or behind a button's name, some are one whole sentence about the mouse that a finger needs another sentence
/// for, and some are about the mouse and the keyboard themselves and stay.
/// </summary>
public static partial class TouchWords
{
    // The keys below are without the "$" the movies' keys start with.

    /// <summary>The settings and pictures of the mouse, the keyboard and the pads: their subject, not a hint.</summary>
    static readonly string[] AboutTheKeys =
    {
        "s_mouse_guide_", "s_keyboard_guide_", "s_dualshock_guide_", "s_xbox_guide_", "s_keysetting_", "s_gameoption_", "s_cameratedit_title_",
    };

    static readonly HashSet<string> Stay = new(StringComparer.OrdinalIgnoreCase)
    {
        "s_guidemovie_title", "s_upper_hud_tooltip_keyboard_mouse", "s_construct_help_mouse_lclick", "s_tooltip_ugcitemedit_check_hide_ui",
        // the left button's drag moves the picture or the part there; a finger's drag turns it, and nothing moves it yet
        "s_cameraedit_desc_custom_leftclick", "s_cameraedit_desc_hair_leftclick", "s_cameraedit_desc_makeup_leftclick",
        "s_common_custom_mouse_lclick_rotate_cap", "Customize_Intro_caption2",
    };

    // each: English, German, Portuguese, Japanese, Chinese, Korean
    static readonly string[] Turn = { "Drag to rotate.", "Zum Drehen ziehen.", "Arraste para girar.", "ドラッグで回転します。", "拖动即可旋转。", "\uB4DC\uB798\uADF8\uD558\uBA74 \uD68C\uC804\uD569\uB2C8\uB2E4." };
    static readonly string[] Zoom = { "Use two fingers to zoom.", "Mit zwei Fingern zoomen.", "Use dois dedos para ampliar ou reduzir.", "2本指で拡大・縮小します。", "用双指放大或缩小。", "\uB450 \uC190\uAC00\uB77D\uC73C\uB85C \uD655\uB300\uD558\uAC70\uB098 \uCD95\uC18C\uD569\uB2C8\uB2E4." };
    static readonly string[] Size = { "Use two fingers to change the size.", "Größe mit zwei Fingern ändern.", "Use dois dedos para mudar o tamanho.", "2本指でサイズを調整します。", "用双指调整大小。", "\uB450 \uC190\uAC00\uB77D\uC73C\uB85C \uD06C\uAE30\uB97C \uC870\uC808\uD569\uB2C8\uB2E4." };
    static readonly string[] Move = { "Hold, then drag to move.", "Lange tippen, dann zum Bewegen ziehen.", "Mantenha o dedo e arraste para mover.", "長押ししてからドラッグで移動します。", "长按后拖动即可移动。", "\uAE38\uAC8C \uB204\uB978 \uB4A4 \uB4DC\uB798\uADF8\uD558\uBA74 \uC774\uB3D9\uD569\uB2C8\uB2E4." };

    static readonly Dictionary<string, string[]> Own = new(StringComparer.OrdinalIgnoreCase)
    {
        ["s_cameraedit_desc_char_rightclick"] = Turn, ["s_cameraedit_desc_custom_rightclick"] = Turn, ["s_cameraedit_desc_hair_rightclick"] = Turn,
        ["s_cameraedit_desc_ makeup_rightclick"] = Turn,      // the blank is the data's
        ["s_ugc_itemedit_tooltip_mrclick"] = Turn, ["s_common_custom_mouse_rclick_rotate_cap"] = Turn,
        ["Customize_Intro_caption1"] = Turn, ["Customize_Intro_caption3"] = Turn,
        ["s_cameraedit_desc_char_wheel"] = Zoom, ["s_ugc_itemedit_tooltip_mwheel"] = Zoom,
        ["s_cameraedit_desc_custom_wheel"] = Size, ["s_cameraedit_desc_hair_wheel"] = Size, ["s_cameraedit_desc_makeup_wheel"] = Size,
        ["Customize_Intro_caption4"] = Size,
        ["s_ugc_itemedit_tooltip_mlclick"] = Move,
    };

    /// <summary>A title with its key behind it: "World Map [M]".</summary>
    static readonly HashSet<string> KeyInTitle = new(StringComparer.OrdinalIgnoreCase)
    {
        "s_tooltip_minimap_worldmap", "s_construct_help_title", "s_home_info_construct_enter", "s_home_info_construct_exit",
        "s_home_info_tooltip_btn_construct", "s_homemenu_dialog_craftmode", "s_tooltip_gamemenu_gameoption",
    };

    static readonly Regex TitleKey = new(@"\s*[\[(（［]\s*(?:[A-Z]|ESC)\s*[\])）］]", Options);

    /// <summary>A button's key behind its name, "Accept\n($key:57$)" or "Accept|Decline" with one behind each.</summary>
    static readonly Regex ButtonKey = new(@"(?:\\n|\n)?\s*[:：]?\s*\(?\$key:\d+\$\)?(?=\||$)", Options);
    /// <summary>The same written out, in the one text that has it: "(Space)".</summary>
    static readonly Regex ButtonKeyName = new(@"(?:\\n|\n)\([^()|]{1,12}\)(?=\||$)", Options);
    const string ButtonKeyNameText = "s_warehouse_accept";

    /// <summary>A key named in a sentence. Only the loading tips are asked: they are picked at random, so another is picked.</summary>
    static readonly Regex Key = new(@"\bkeys?\b|\bkeyboard|\b(?:press|hit) (?:tab|enter|esc|space|[a-z])\b|\b[a-z] button|\b(?:shift|ctrl|strg|umschalt)\b|\bF1\b"
        + @"|\btasten?\b|(?:pfeil|leer|tabulator|eingabe|umschalt|richtungs|schnell)\w*taste|tastatur|tastenbelegung|\[[A-Z]\]"
        + @"|\bteclas?\b|teclado|\bpression(?:e|ar) (?:tab|enter|[a-z])\b|\bbotão [a-z]\b"
        + @"|キー(?![ァ-ヺー])|キーボード|键|\btab\b"
        + "|\uD0A4(?:\uB97C|\uB85C|\uB294|\uC640|\uAC00|\uB098|\uC5D0| |\uBCF4\uB4DC)", Options);

    /// <summary>A text that tells to press a key.</summary>
    public static bool NamesKey(string text) => !string.IsNullOrEmpty(text) && Key.IsMatch(Tag.Replace(text, ""));

    static readonly Dictionary<string, (string Text, string Shown)> named = new();

    /// <summary>The text of <paramref name="key"/> for the screen: <paramref name="text"/> itself unless <see cref="On"/>.</summary>
    /// <param name="language">The string folder it is from.</param>
    public static string Shown(string key, string text, string language) => On ? Swapped(key, text, language) : text;

    /// <inheritdoc cref="Shown(string, string, string)"/>
    public static string Swapped(string key, string text, string language)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(text)) return text;
        lock (named)
        {
            // the text with it: the language can change, and two tables can hold one key
            if (named.TryGetValue(key, out var known) && known.Text == text) return known.Shown;
            if (named.Count >= Kept) named.Clear();
            var shown = Named(key.StartsWith('$') ? key[1..] : key, text, language);
            named[key] = (text, shown);
            return shown;
        }
    }

    /// <summary>The text of this key (without its "$") is never changed.</summary>
    internal static bool Stays(string key) =>
        Stay.Contains(key) || Array.Exists(AboutTheKeys, start => key.StartsWith(start, StringComparison.OrdinalIgnoreCase));

    /// <summary>The text of this key gives way to a sentence of ours.</summary>
    internal static bool HasOwn(string key) => Own.ContainsKey(key);

    static string Named(string key, string text, string language)
    {
        if (Stays(key)) return text;
        if (KeyInTitle.Contains(key)) return Swapped(TitleKey.Replace(text, "", 1));
        if (Own.TryGetValue(key, out var own)) return own[LanguageOf(text, language)];
        if (text.Contains("$key:", StringComparison.Ordinal)) text = ButtonKey.Replace(text, "");
        if (key.Equals(ButtonKeyNameText, StringComparison.OrdinalIgnoreCase)) text = ButtonKeyName.Replace(text, "");
        return Swapped(text);
    }

    /// <summary>The language of a sentence of ours: the one the data's text is written in (a folder can hold rows of another).</summary>
    static int LanguageOf(string text, string language)
    {
        bool han = false;
        foreach (char c in text)
        {
            if (c is >= '\uAC00' and <= '\uD7A3') return 5;
            if (c is >= '\u3041' and <= '\u30FA') return 3;
            han |= c is >= '\u4E00' and <= '\u9FFF';
        }
        bool Folder(string name) => string.Equals(language, name, StringComparison.OrdinalIgnoreCase);
        if (han) return Folder("jp") ? 3 : 4;
        return Folder("de") ? 1 : Folder("pt") ? 2 : 0;
    }
}
