using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The window a party search's listing is made in, drawn natively: the picture of <see cref="PartyRegisterWindowHost"/>'s
/// window (<see cref="NativeWindowCanvas"/>).</summary>
public sealed partial class PartyRegisterCanvas : NativeWindowCanvas
{
    public const string Movie = "uipartysearchregisterdialog";
    const string Dialog = "UIPartySearchRegisterDialog";
    const string Entry = "export_input_text", DropDown = "export_dropdown_ani", ListGround = "export_scrollinglist_black", ListRow = "export_renderer_dropdown";
    const string CheckBox = "export_checkbox_white", Exit = "export_btn_exit", Register = "export_btn_type_b_186", Remove = "export_btn_type_bb_186", TextField = "textField";
    /// <summary>The window's grounds, its picture and its labels lie under the first of its parts.</summary>
    const int GroundsTo = 10;
    const int MostCounts = 6;
    const string RoomPicture = "m_dungeonImg";
    static readonly StringName NodeName = "PartyRegisterCanvas";

    readonly PartyRegisterWindow win;
    readonly Part[] counts = new Part[MostCounts];
    DrawLayer back, typed, list;
    Part entry, chosen, check, exit, act;
    NativeFieldView field;

    public PartyRegisterCanvas(PartyRegisterWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
        win.FinishTyping = f => As3View.FinishComposition(f);
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Vector2 At((double X, double Y, double Width, double Height) box) => At(box.X, box.Y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    static readonly Transform2D EntrySize = Scaled(PartyRegisterWindow.Box(RegisterSpot.Title).Width / 90, 1), RowSize = Scaled((PartyRegisterWindow.Box(RegisterSpot.Counts).Width - 2) / 171, 1);
    static Transform2D ListSize(int count) => Scaled(PartyRegisterWindow.Box(RegisterSpot.Counts).Width / 20, (count * PartyRegisterWindow.RowHeight + 2) / 20);

    // ---- the pictures

    static NativePicture Grounds(NativePictures p) => p.Part(Dialog, "grounds", static (_, _) => true, 0, Transform2D.Identity, to: GroundsTo);

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        Grounds(p);
        foreach (string s in new[] { DropDown, CheckBox, Exit, Register, Remove }) Rests(p, s);
        Rests(p, Entry, f => p.Get(Entry, f, EntrySize));
        p.Get(Entry);
        Rests(p, ListRow, f => { p.Get(ListRow, f, RowSize); p.Get(ListRow, f); });
        for (int n = 1; n <= MostCounts; n++) p.Get(ListGround, 0, ListSize(n));
    }

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer();
        entry = NewPart(Entry, 0, p => DrawPicture(p.Layer, pics.Get(Entry, p.Frame, EntrySize), At(PartyRegisterWindow.Box(RegisterSpot.Title))));
        typed = NewLayer();
        field = NewField(typed, win.Input);
        chosen = NewPart(DropDown, 0, DrawChosen);
        check = NewPart(CheckBox, 0, DrawCheck);
        exit = NewPart(Exit, 0, p => DrawPicture(p.Layer, pics.Get(Exit, p.Frame), At(PartyRegisterWindow.Box(RegisterSpot.Close))));
        act = NewPart(Register, 0, DrawAct);
        list = NewLayer();
        for (int i = 0; i < counts.Length; i++) counts[i] = NewPart(ListRow, i, DrawCount);
    }

    string StateOf(RegisterSpot spot, int index = 0)
    {
        var hit = new RegisterHit(spot, index);
        return !win.Enabled(hit) ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if ((d & RegisterDirty.Back) != 0) DrawBack();
        if ((d & RegisterDirty.Title) != 0) DrawTitle();
        if ((d & RegisterDirty.Counts) != 0) { chosen.State = null; Show(chosen, (win.ListOpen ? "selected_" : "") + StateOf(RegisterSpot.Counts)); }
        if ((d & RegisterDirty.Check) != 0) Show(check, (win.AutoJoin ? "selected_" : "") + StateOf(RegisterSpot.Check));
        if ((d & RegisterDirty.Buttons) != 0)
        {
            Show(exit, StateOf(RegisterSpot.Close));
            string symbol = win.Listed ? Remove : Register;
            if (act.Symbol != symbol) (act.Symbol, act.State) = (symbol, null);
            Show(act, StateOf(RegisterSpot.Do));
        }
        if ((d & RegisterDirty.List) != 0) DrawList();
    }

    protected override bool Moves => win.Input.Focused;
    protected override void Move(double delta) => field.Frame(delta);

    // ---- what they show

    void DrawBack()
    {
        back.Clear();
        var pic = Grounds(pics);
        DrawPicture(back, pic, Vector2.Zero);
        foreach (var t in pic.Texts)
        {
            // a label stands beside its field, in one line with what is in it, and ends before it
            var box = PartyRegisterWindow.Box(t.Rect.Position.Y < 235 ? RegisterSpot.Title : RegisterSpot.Counts);
            bool heading = t.Rect.Position.Y < 200;
            if (heading) DrawText(back, t, assets.Str(t.Initial), Vector2.Zero, middle: true);
            else DrawTextWithin(back, Beside(t, box.Y, box.Height), assets.Str(t.Initial), Vector2.Zero, t.Rect.Size.X - 4);
        }
    }

    void DrawTitle()
    {
        Show(entry, win.Listed && pics.Timeline(Entry).Labels.ContainsKey("disabled") ? "disabled" : win.Input.Focused || win.Hover.Part == RegisterSpot.Title && !win.Listed ? "over" : "default");
        var style = StyleOf(Named(pics.Get(Entry), TextField)).AsInput();
        var (x, y, _, _) = PartyRegisterWindow.Box(RegisterSpot.Title);
        field.Place(style, new Rect2(At(x + PartyRegisterWindow.TextX, y + PartyRegisterWindow.TextY), At(PartyRegisterWindow.TextWidth, PartyRegisterWindow.TextHeight)), assets.LineRatios(style.FontClass).Height * style.Size);
        field.Frame(0);
    }

    void DrawChosen(Part p)
    {
        var at = At(PartyRegisterWindow.Box(RegisterSpot.Counts));
        var pic = pics.Get(DropDown, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if ((uint)win.Chosen < (uint)win.Counts.Count) DrawText(p.Layer, Named(pic, TextField), win.Counts[win.Chosen], at);
    }

    void DrawCheck(Part p)
    {
        var (x, y, _, height) = PartyRegisterWindow.Box(RegisterSpot.Check);
        var at = At(x, pics.PlaceOf(Dialog, "m_checkAllowAutoJoin")?.Y ?? y + 4);
        var pic = pics.Get(CheckBox, p.Frame);
        DrawPicture(p.Layer, pic, at);
        string label = assets.Str("$s_partysearchregister_check_allow_join");
        var t = Named(pic, TextField);
        t = Beside(t, y - at.Y, height);
        float left = t.Rect.Position.X, room = (float)(PartyRegisterWindow.Width - x) - left - 14;
        t = t with { Rect = new Rect2(t.Rect.Position, new Vector2(room, t.Rect.Size.Y)) };
        DrawTextWithin(p.Layer, t, label, at, room - 4);
        win.CheckWidth = left + Math.Min(room, TextWidth(t, label) + 6);
    }

    void DrawAct(Part p)
    {
        var at = At(PartyRegisterWindow.Box(RegisterSpot.Do));
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        var t = Named(pic, TextField);
        string label = assets.Str(win.Listed ? "$s_partysearchregister_btn_remove" : "$s_partysearchregister_btn_memeber_search");
        DrawTextWithin(p.Layer, t, label, at, t.Rect.Size.X - 4, middle: TextWidth(t, label) > t.Rect.Size.X - 4);
    }

    void DrawList()
    {
        list.Clear();
        int n = win.ListOpen ? Math.Min(counts.Length, win.Counts.Count) : 0;
        if (n > 0) DrawPicture(list, pics.Get(ListGround, 0, ListSize(n)), At(win.CountList));
        for (int i = 0; i < counts.Length; i++)
        {
            string state = StateOf(RegisterSpot.CountRow, i);
            if (i < n) Show(counts[i], i == win.Chosen ? "selected_" + state : state); else Hide(counts[i]);
        }
    }

    void DrawCount(Part p)
    {
        var at = At(win.CountList) + At(1, 1 + p.Index * PartyRegisterWindow.RowHeight);
        DrawPicture(p.Layer, pics.Get(ListRow, p.Frame, RowSize), at);
        var t = Named(pics.Get(ListRow, p.Frame), TextField);
        DrawText(p.Layer, t with { Rect = new Rect2(t.Rect.Position, At(PartyRegisterWindow.Box(RegisterSpot.Counts).Width - 3 - t.Rect.Position.X, t.Rect.Size.Y)) }, win.Counts[p.Index], at);
    }
}
