using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class WordBreakTests
{
    static string Broken(string word, int most) => string.Join(' ', WordBreak.Pieces(word, s => s.Length <= most, s => s.Length));

    [TestCase("Tornado", 13, "Tornado")]
    [TestCase("Tornadoschlitzer", 13, "Tornado- schlitzer")]
    [TestCase("Heilungsbeherrschung", 13, "Heilungsbe- herrschung")]
    [TestCase("Adler-Team-Schw\u00e4chung", 13, "Adler-Team- Schw\u00e4chung")]
    [TestCase("Ardilosas/Plano", 13, "Ardilosas/ Plano")]
    [TestCase("Supercarregador", 13, "Supercar- regador")]
    [TestCase("Fantasmag\u00f3rico", 13, "Fantas- mag\u00f3rico")]
    [TestCase("Verteidigungsdurchbruch", 9, "Verteidi- gungs- durch- bruch")]
    [TestCase("Schwst", 3, "Schwst")]
    [TestCase("\ud1a0\ub124\uc774\ub3c4\uc2ac\ub798\uc2dc", 3, "\ud1a0\ub124\uc774\ub3c4\uc2ac\ub798\uc2dc")]
    public void AWordTooLongForALineIsBrokenAtASyllable(string word, int most, string want) => Assert.That(Broken(word, most), Is.EqualTo(want));
}
