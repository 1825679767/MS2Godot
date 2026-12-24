using Ms2.Ui.Hud;

namespace Ms2.Ui.Tests;

/// <summary>A line of a chat log without a font: one row of 50 units, with the link of its html anywhere on it.</summary>
internal sealed class LaidLine(string html) : ILaidText
{
    public string Text { get; } = html;
    public int LineCount => 1;
    public float Advance => 50;
    public float TopOf(int line) => line * 50;
    public float HeightOf(int line) => 50;
    public int FirstChar(int line) => 0;
    public int LineAt(float y) => y is < 0 or >= 50 ? -1 : 0;
    public string LinkAt(float x, float y) =>
        html.IndexOf("event:", StringComparison.Ordinal) is var at and >= 0 ? html[at..html.IndexOf('\'', at)] : null;
}
