using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

public sealed partial class MailSendWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Part(MailSendSpot part) { var (x, y, w, h) = Box(part); into.Add(part, 0, x, y, w, h); }
        into.Begin();
        Part(MailSendSpot.Close);
        if (NamesOpen)
        {
            into.Begin();
            Part(MailSendSpot.Receiver);
            // the names lie over the other texts
            into.Begin(FirstName > 0, FirstName + NamesDrawn < Names.Count);
            for (int i = 0; i < NamesDrawn; i++) into.Add(MailSendSpot.Name, FirstName + i, BoxX, NamesY + i * NameHeight, BoxWidth, NameHeight);
        }
        else
        {
            into.Begin();
            Part(MailSendSpot.Receiver);
            Part(MailSendSpot.Title);
            Part(MailSendSpot.Content);
        }
        into.Begin();
        Part(MailSendSpot.Send);
    }

    internal void Light(MailSendHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
        if (on.Part == MailSendSpot.Name) MarkName(on.Index);
        else if (on.Part != MailSendSpot.Receiver) CloseNames();
    }

    internal void PadClick(MailSendHit on) => Click(on);

    /// <summary>The names, or the letter's lines.</summary>
    internal bool ScrollBy(MailSendHit on, int rows)
    {
        if (on.Part == MailSendSpot.Name)
        {
            int name = Math.Clamp(FirstName + rows, 0, Math.Max(0, Names.Count - ShownNames));
            if (name == FirstName) return false;
            (FirstName, Marked) = (name, -1);
            Mark(MailSendDirty.Names);
            return true;
        }
        int first = Text.First;
        Text.MoveTo(first + rows);
        return Text.First != first;
    }
}

/// <summary>The window a letter is written in, used with the pad: confirm on a text gives it the keys.</summary>
public sealed partial class MailSendWindowHost
{
    static MailSendHit HitOf(in PadPart p) => new((MailSendSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    // a reply knows its receiver
    protected override (int Kind, int Index) PadFirst => ((int)(Window.Receiver.Length == 0 ? MailSendSpot.Receiver : MailSendSpot.Content), 0);
    protected override long PadThing(in PadPart p) => (MailSendSpot)p.Kind == MailSendSpot.Name ? (uint)Window.Names[p.Index].GetHashCode() | 1L << 32 : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (MailSendSpot)p.Kind switch
    {
        MailSendSpot.Close => PadOwn("close"),
        MailSendSpot.Send => Window.Waiting ? null : base.PadWord(p),
        MailSendSpot.Name => PadOwn("choose"),
        _ => PadOwn("type"),
    };

    protected override void PadPress(in PadPart p, PadMenu menu) => Window.PadClick(HitOf(p));
    protected override bool PadCancel() => Window.StepBack();
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(HitOf(p), rows);
}
