using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

public sealed partial class CommunityQueryWindow
{
    internal void PadPlaces(PadParts into)
    {
        into.Begin();
        if (Model.NameTyped) into.Add(CommunityQueryPart.Name, 0, NameBox.X, NameBox.Y, NameBox.W, NameBox.H);
        into.Add(CommunityQueryPart.Memo, 0, MemoBox.X, MemoBox.Y, MemoBox.W, MemoBox.H);
        into.Begin();
        into.Add(CommunityQueryPart.Ok, 0, Ok.X, Ok.Y, Ok.W, Ok.H);
        into.Add(CommunityQueryPart.Cancel, 0, Cancel.X, Cancel.Y, Cancel.W, Cancel.H);
    }

    internal void Light(CommunityQueryPart on) => Look(on, Pressed);
    internal void PadClick(CommunityQueryPart on) => Click(on);
}

/// <summary>The small friend window used with the pad: it begins on its refusal, or on the name where that is to be typed.</summary>
public sealed partial class CommunityQueryWindowHost
{
    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)(Window.Model.NameTyped ? CommunityQueryPart.Name : CommunityQueryPart.Cancel), 0);
    protected override void PadLight(in PadPart p) => Window.Light((CommunityQueryPart)p.Kind);

    protected override string PadWord(in PadPart p) => (CommunityQueryPart)p.Kind switch
    {
        CommunityQueryPart.Ok => Window.Model.Waiting ? null : base.PadWord(p),
        CommunityQueryPart.Cancel => PadOwn("back"),
        _ => PadOwn("type"),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        var on = (CommunityQueryPart)p.Kind;
        if (on is CommunityQueryPart.Name or CommunityQueryPart.Memo) Player.SetFocus(Window.Model.Field(on == CommunityQueryPart.Name), null);
        else Window.PadClick(on);
    }
}
