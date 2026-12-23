using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The scripted delete run deletes the named character or nobody.</summary>
public class ScriptedDeleteTests
{
    static readonly string[] Names = { "First", "Second", "Last" };

    [TestCase("First", 0)]
    [TestCase("Second", 1)]
    [TestCase("Last", 2)]
    [TestCase(null, 2)]
    public void ANamedCharacterOrTheLastWithoutAName(string wanted, int row) => Assert.That(ScriptedDelete.Row(Names, wanted), Is.EqualTo(row));

    [TestCase("Nobody")]
    [TestCase("last")]
    [TestCase("Las")]
    [TestCase("")]
    public void AnUnknownNameDeletesNobody(string wanted) => Assert.That(ScriptedDelete.Row(Names, wanted), Is.EqualTo(-1));

    [TestCase(null)]
    [TestCase("First")]
    public void AnEmptyListDeletesNobody(string wanted) => Assert.That(ScriptedDelete.Row(System.Array.Empty<string>(), wanted), Is.EqualTo(-1));
}
