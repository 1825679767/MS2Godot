using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>When a field loses the focus with the system's keyboard (<see cref="KeyboardEnd"/>).</summary>
public class KeyboardEndTests
{
    const double Frame = 0.05;
    readonly object id = new(), password = new();

    static int EndsAfter(KeyboardEnd end, object focused, int version)
    {
        for (int i = 1; i <= 40; i++) if (end.Tick(focused, version, false, Frame)) return i;
        return -1;
    }

    [Test]
    public void AClosedKeyboardEndsItsFieldOnce()
    {
        var end = new KeyboardEnd();
        Assert.That(end.Tick(id, 1, true, Frame), Is.False);
        Assert.That(EndsAfter(end, id, 1), Is.InRange(6, 7));
        Assert.That(EndsAfter(end, id, 1), Is.EqualTo(-1));
    }

    [Test]
    public void AFieldWithoutAKeyboardKeepsTheFocus() => Assert.That(EndsAfter(new KeyboardEnd(), id, 1), Is.EqualTo(-1));

    /// <summary>The keyboard is still away when another field, or the same one, is pressed: its own keyboard is on the way.</summary>
    [Test]
    public void AFieldPressedMeanwhileKeepsTheFocus([Values(0, 3, 5)] int frames, [Values] bool same)
    {
        var end = new KeyboardEnd();
        end.Tick(id, 1, true, Frame);
        for (int i = 0; i < frames; i++) end.Tick(same ? id : null, same ? 1 : 0, false, Frame);
        Assert.That(EndsAfter(end, same ? id : password, same ? 2 : 1), Is.EqualTo(-1));
    }

    [Test]
    public void AShortGapBetweenTwoFieldsEndsNothing()
    {
        var end = new KeyboardEnd();
        for (int i = 0; i < 20; i++) Assert.That(end.Tick(i % 4 < 2 ? id : password, 1, i % 2 == 0, Frame), Is.False);
    }
}
