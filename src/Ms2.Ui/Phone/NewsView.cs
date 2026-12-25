using Ms2.Formats.Options;
using Ms2.Ui.Launch;

namespace Ms2.Ui.Phone;

/// <summary>The window of what is new: the notes of the versions it is given, under their dates.</summary>
public sealed class NewsView : SmallWindow
{
    readonly IReadOnlyList<WhatsNew.Version> versions;
    readonly bool korean;

    public NewsView(IReadOnlyList<WhatsNew.Version> versions, bool korean)
    {
        (this.versions, this.korean) = (versions, korean);
        List = new PhoneList();
    }

    public const string Heading = "What's new", Ok = "OK";
    // "new tidings", "confirm": the words of the Korean client's own windows
    const string KoreanHeading = "\uC0C8\uB85C\uC6B4 \uC18C\uC2DD", KoreanOk = "\uD655\uC778";
    const int Gap = 16, Notes = 900, OkWidth = 520, Dot = 14;

    public override int ReferenceWidth => 1700;
    public override int ReferenceHeight => TitleBar + Gap + Notes + Gap + Cell + Gap + Edge;
    protected override string Title => korean ? KoreanHeading : OptionText.Text(Heading);
    protected override string FirstFocus => "ok";
    protected override int CellRows => 1;
    public override PhonePart Default => Find("ok");

    protected override void Build()
    {
        var panel = Row(0, Notes);
        Parts.Add(new PhonePart { Name = "notes", Kind = PhoneKind.Panel, Look = PhoneLook.Panel, Box = panel });
        int side = 2 * M.TextMargin, size = M.Text(NoteSize), pitch = PhoneKit.LinePitch(size), half = pitch / 2;
        List.Clear();
        List.View = new PhoneRect(panel.X + side, panel.Y + M.Gap, panel.W - 2 * side, panel.H - 2 * M.Gap);
        int date = M.Text(TitleSize), datePitch = PhoneKit.LinePitch(date), dot = M.Text(Dot), indent = dot + M.TextMargin, y = 0, n = 0;
        foreach (var v in versions)
        {
            if (y > 0) y += pitch / 2;
            List.Parts.Add(Kit.Text("version " + v.Id, v.Date, date, PhoneKit.Gold, 0, y + datePitch / 2, width: List.View.W));
            y += datePitch + M.Gap / 2;
            foreach (var note in v.Notes)
            {
                var mark = new PhonePart { Name = "mark " + n, Kind = PhoneKind.Text, Look = PhoneLook.None, Box = new PhoneRect(0, y + half - dot / 2, dot, dot) };
                mark.Icons.Add(new PhoneIcon(PhoneIcon.Fill, mark.Box, PhoneKit.Gold));
                List.Parts.Add(mark);
                var lines = Kit.Wrap(new[] { new PhoneRun(korean ? note.Korean : OptionText.Chinese ? note.Chinese ?? note.English : note.English, PhoneKit.White) }, size, List.View.W - indent);
                for (int i = 0; i < lines.Count; i++, y += pitch)
                    List.Parts.Add(Kit.Text($"note {n} {i}", lines[i][0].Text, size, PhoneKit.White, indent, y + half));
                y += M.Gap / 2;
                n++;
            }
        }
        List.Content = y;
        List.Bar = y > List.View.H ? new PhoneRect(panel.Right - M.S(20), List.View.Y, M.S(8), List.View.H) : default;
        List.Sized();
        var foot = Below(panel, CellHeight);
        int wide = M.S(OkWidth);
        Parts.Add(Kit.Button("ok", new PhoneRect(foot.X + (foot.W - wide) / 2, foot.Y, wide, foot.H), korean ? KoreanOk : OptionText.Text(Ok), Close, size: M.Text(LabelSize), look: PhoneLook.Yellow));
    }
}
