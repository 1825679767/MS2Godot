using System.Text;

namespace Ms2.Formats.Text;

/// <summary>
/// The client's wide to multibyte step (FUN_1401d4330(psz, nCodePage), CW2A: WideCharToMultiByte into the code page): with code page 0
/// the page <c>SetCodePage(n)</c> (localepath.cpp, called by the language setter) chose in DAT_1439f4840. The language 1 is 932, 3 is
/// 936, 2 and 4 to 7 are 1252, any other (Korean) 949. A character the page cannot hold becomes '?'. The notice link
/// (UIUpperHudDialog::OpenEventBrowser, uiupperhuddialog.cpp:537) goes through it before it reaches the web browser.
/// </summary>
public static class CodePageText
{
    /// <summary>SetCodePage(language): the Windows code page of a client language (0 Korean, 1 Japanese, 2 English, 3 Chinese, 4 French,
    /// 5 German, 6 Portuguese, 7 Spanish).</summary>
    public static int ForLanguage(int language) => language switch
    {
        1 => 932,
        3 => 936,
        2 or 4 or 5 or 6 or 7 => 1252,
        _ => 949,
    };

    /// <summary>The code page of a data region folder ("kr" 949, "na" the English language 1252, "jp" 932, "cn" 936).</summary>
    public static int ForRegion(string region) => region switch
    {
        "na" => ForLanguage(2),
        "jp" => ForLanguage(1),
        "cn" => ForLanguage(3),
        _ => ForLanguage(0),
    };

    /// <summary>The text as the code page holds it: every character the page has stays, the others turn to '?' (the bytes of the
    /// narrow string, read back).</summary>
    public static string Narrow(string text, int codePage)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var enc = Encoding.GetEncoding(codePage, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("?"));
        return enc.GetString(enc.GetBytes(text));
    }
}
