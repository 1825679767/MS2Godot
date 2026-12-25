using System.Globalization;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The party search window drawn natively: the picture of <see cref="PartySearchWindowHost"/>'s window
/// (<see cref="NativeWindowCanvas"/>). The search is the runtime's own text field.</summary>
public sealed partial class PartySearchCanvas : NativeWindowCanvas
{
    public const string Movie = "uipartysearchdialog";
    const string Dialog = "UIPartySearchDialog", Row = "UIPartySearchDialog_renderer_memeber_search";
    const string Entry = "export_input_text_for_rbtn", DropDown = "export_dropdown_ani", ListGround = "export_scrollinglist_black", ListRow = "export_renderer_dropdown";
    const string Whisper = "export_btn_type_d_a", Join = "export_btn_type_d_b", TitleLabel = "export_label_title", TextField = "textField";
    const string Modify = "export_btn_type_bb_186";
    const string RowTitle = "m_title", RowCount = "m_memberCount", RowLeader = "m_chiefName", RowAsk = "m_askChief", Notice = "m_notice", PageNumber = "m_page";
    /// <summary>The window's own symbol: its grounds and the rows' lie under the first of its parts, the emblem and the two lines over them.</summary>
    const int GroundsTo = 28, HeadFrom = 44;
    static readonly StringName NodeName = "PartySearchCanvas";
    static readonly Color HintColor = new(0xaaaaaaff);

    readonly PartySearchWindow win;
    readonly Part[] rows = new Part[PartySearchState.PageRows], whispers = new Part[PartySearchState.PageRows], joins = new Part[PartySearchState.PageRows], sorts = new Part[SortRows];
    const int SortRows = 4;
    readonly Part[] buttons = new Part[PartySpot.SearchGo - PartySpot.Close + 1];
    DrawLayer back, sweep, front, texts, number, typed, list;
    Part entry, sort;
    NativeFieldView field;

    public PartySearchCanvas(PartySearchWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        win = host.Window;
        Name = NodeName;
        win.FinishTyping = f => As3View.FinishComposition(f);
        win.TitleCut = row => TextWidth(RowField(RowTitle), win.Rows[row].Title) > RowField(RowTitle).Rect.Size.X - 4;
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Vector2 At((double X, double Y, double Width, double Height) box) => At(box.X, box.Y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);
    static readonly Transform2D EntrySize = Scaled(PartySearchWindow.Box(PartySpot.Search).Width / 90, 1), SortSize = Scaled(PartySearchWindow.Box(PartySpot.Sort).Width / 90, 1),
        SortRowSize = Scaled((PartySearchWindow.Box(PartySpot.Sort).Width - 2) / 171, 1), JoinSize = Scaled(PartySearchWindow.RowBox(PartySpot.Join).Width / 70, 1);

    static (string Symbol, string Label) FaceOf(PartySpot button) => button switch
    {
        PartySpot.Close => ("export_btn_exit", null),
        PartySpot.PageBack => ("export_btn_page_prev", null),
        PartySpot.PageOn => ("export_btn_page_next", null),
        PartySpot.Refresh => ("export_btn_type_a_106", "$s_partysearch_btn_refresh"),
        PartySpot.Register => ("export_btn_type_b_186", "$s_partysearch_btn_register_membersearch"),
        PartySpot.SearchGo => ("export_btn_search", null),
        _ => throw new ArgumentOutOfRangeException(nameof(button)),
    };

    // ---- the pictures

    static NativePicture Grounds(NativePictures p) => p.Part(Dialog, "grounds", static (_, _) => true, 0, Transform2D.Identity, to: GroundsTo);
    static NativePicture Head(NativePictures p) => p.Part(Dialog, "head", static (n, _) => n == null, 0, Transform2D.Identity, from: HeadFrom);
    static NativePicture RowFace(NativePictures p, int frame) => p.Part(Row, "face", static (n, _) => n == null, frame, Transform2D.Identity);
    static NativePicture RowTexts(NativePictures p) => p.Part(Row, "texts", static (n, _) => n is RowTitle or RowCount or RowLeader or RowAsk, 0, Transform2D.Identity);

    /// <summary>Everything the window can show.</summary>
    public static void Ask(NativePictures p)
    {
        Grounds(p); Head(p); RowTexts(p);
        AskTitleLight(p);
        p.Get(TitleLabel); p.Get(ListGround, 0, ListSize(SortRows));
        for (var b = PartySpot.Close; b <= PartySpot.SearchGo; b++) Rests(p, FaceOf(b).Symbol);
        Rests(p, Modify);
        Rests(p, Row, f => RowFace(p, f));
        Rests(p, Whisper);
        Rests(p, Join, f => { p.Get(Join, f, JoinSize); p.Get(Join, f); });
        Rests(p, Entry, f => p.Get(Entry, f, EntrySize));
        p.Get(Entry);
        Rests(p, DropDown, f => { p.Get(DropDown, f, SortSize); p.Get(DropDown, f); });
        Rests(p, ListRow, f => { p.Get(ListRow, f, SortRowSize); p.Get(ListRow, f); });
        Only(p, Dialog, Notice); Only(p, Dialog, PageNumber);
    }

    static Transform2D ListSize(int count) => Scaled(PartySearchWindow.Box(PartySpot.Sort).Width / 20, (count * PartySearchWindow.SortRowHeight + 2) / 20);

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }
    PictureText RowField(string name) => Named(RowTexts(pics), name);

    // ---- layers, from the back to the front

    protected override void Make()
    {
        back = NewLayer(); sweep = NewLayer(true);
        for (int i = 0; i < rows.Length; i++) rows[i] = NewPart(Row, i, DrawRow);
        for (int i = 0; i < rows.Length; i++) { whispers[i] = NewPart(Whisper, i, DrawWhisper); joins[i] = NewPart(Join, i, DrawJoin); }
        texts = NewLayer(); front = NewLayer(); number = NewLayer();
        sort = NewPart(DropDown, 0, DrawSort);
        entry = NewPart(Entry, 0, p => DrawPicture(p.Layer, pics.Get(Entry, p.Frame, EntrySize), At(PartySearchWindow.Box(PartySpot.Search))));
        typed = NewLayer();
        field = NewField(typed, win.Search);
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(FaceOf(PartySpot.Close + i).Symbol, (int)PartySpot.Close + i, DrawButton);
        list = NewLayer();
        for (int i = 0; i < sorts.Length; i++) sorts[i] = NewPart(ListRow, i, DrawSortRow);
    }

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if ((d & PartyDirty.Back) != 0) DrawBack();
        if ((d & PartyDirty.Rows) != 0) DrawRows();
        if ((d & (PartyDirty.Page | PartyDirty.Buttons | PartyDirty.Search)) != 0) DrawButtons();
        if ((d & PartyDirty.Page) != 0) DrawNumber();
        if ((d & PartyDirty.Search) != 0) DrawSearch();
        if ((d & PartyDirty.Sort) != 0) { sort.State = null; Show(sort, (win.SortOpen ? "selected_" : "") + StateOf(new PartyHit(PartySpot.Sort))); }
        if ((d & PartyDirty.List) != 0) DrawList();
    }

    string StateOf(PartyHit hit) => !win.Enabled(hit) ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";

    protected override bool Moves => win.Search.Focused;
    protected override void Move(double delta) => field.Frame(delta);

    // ---- what they show

    void DrawBack()
    {
        back.Clear(); sweep.Clear(); front.Clear();
        DrawPicture(back, Grounds(pics), Vector2.Zero);
        DrawTitleLight(back, sweep);
        var head = Head(pics);
        DrawPicture(front, head, Vector2.Zero);
        foreach (var t in head.Texts) DrawText(front, t, assets.Str(t.Initial), Vector2.Zero, middle: true);
        DrawText(front, Named(pics.Get(TitleLabel), TextField), assets.Str("$s_partysearch_title"), pics.PlaceOf(Dialog, RowTitle) ?? At(78, 19));
    }

    static Vector2 RowAt(int row) => At(PartySearchWindow.ListX, PartySearchWindow.RowY(row));
    static Vector2 InRow(int row, PartySpot part) => RowAt(row) + At(PartySearchWindow.RowBox(part));

    void DrawRows()
    {
        texts.Clear();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i >= win.Rows.Count) { Hide(rows[i]); Hide(whispers[i]); Hide(joins[i]); continue; }
            var row = win.Rows[i];
            var over = win.Hover;
            // its buttons are on the row: it is lit under them too
            bool lit = over.Index == i && over.Part is PartySpot.Row or PartySpot.Leader or PartySpot.Whisper or PartySpot.Join;
            Show(rows[i], lit && over.Index == i ? "over" : "up");
            Show(whispers[i], StateOf(new PartyHit(PartySpot.Whisper, i)));
            if (row.AutoJoin) Show(joins[i], StateOf(new PartyHit(PartySpot.Join, i))); else Hide(joins[i]);
            var at = RowAt(i);
            Cell(RowTitle, row.Title); Cell(RowCount, row.Members); Cell(RowLeader, row.Leader);
            if (!row.AutoJoin) Cell(RowAsk, assets.Str("$s_partysearch_text_ask_chief"));
            void Cell(string name, string s) => DrawText(texts, Beside(RowField(name), 0, PartySearchWindow.RowHeight), s, at, full: name != RowAsk);
        }
        if (win.Rows.Count == 0 && win.Notice.Length > 0) DrawWrapped(texts, Named(Only(pics, Dialog, Notice), Notice), win.Notice, Vector2.Zero);
    }

    void DrawRow(Part p) => DrawPicture(p.Layer, RowFace(pics, p.Frame), RowAt(p.Index));

    void DrawWhisper(Part p) => DrawLabelled(p, pics.Get(Whisper, p.Frame), pics.Get(Whisper, p.Frame), "$s_partysearch_btn_whisper", InRow(p.Index, PartySpot.Whisper), 0);

    void DrawJoin(Part p) => DrawLabelled(p, pics.Get(Join, p.Frame, JoinSize), pics.Get(Join, p.Frame), "$s_partysearch_btn_join_party", InRow(p.Index, PartySpot.Join), (float)PartySearchWindow.RowBox(PartySpot.Join).Width);

    /// <summary>A button's picture and its label; a stretched button's (<paramref name="width"/>) text is not stretched.</summary>
    void DrawLabelled(Part p, NativePicture pic, NativePicture own, string label, Vector2 at, float width)
    {
        DrawPicture(p.Layer, pic, at);
        var t = Named(own, TextField);
        if (width > 0) t = t with { Rect = new Rect2(1, t.Rect.Position.Y, width - 2, t.Rect.Size.Y) };
        DrawTextWithin(p.Layer, t, assets.Str(label), at, t.Rect.Size.X - 4, middle: TextWidth(t, assets.Str(label)) > t.Rect.Size.X - 4);
    }

    void DrawButtons()
    {
        foreach (var b in buttons)
        {
            var spot = (PartySpot)b.Index;
            if (spot == PartySpot.Register && (win.Listed ? Modify : FaceOf(spot).Symbol) is var symbol && b.Symbol != symbol) (b.Symbol, b.State) = (symbol, null);
            Show(b, StateOf(new PartyHit(spot)));
        }
    }

    void DrawButton(Part p)
    {
        var spot = (PartySpot)p.Index;
        var at = At(PartySearchWindow.Box(spot));
        var pic = pics.Get(p.Symbol, p.Frame);
        string label = spot == PartySpot.Register && win.Listed ? "$s_partysearch_btn_modify_memebersearch" : FaceOf(spot).Label;
        if (label == null) DrawPicture(p.Layer, pic, at); else DrawLabelled(p, pic, pic, label, at, 0);
    }

    void DrawNumber()
    {
        number.Clear();
        DrawText(number, Named(Only(pics, Dialog, PageNumber), PageNumber), (win.Page + 1).ToString(CultureInfo.InvariantCulture), Vector2.Zero);
    }

    void DrawSearch()
    {
        Show(entry, win.Search.Focused || win.Hover.Part == PartySpot.Search ? "over" : "default");
        var style = StyleOf(Named(pics.Get(Entry), TextField));
        var (x, y, _, _) = PartySearchWindow.Box(PartySpot.Search);
        field.Place(style.AsInput(), new Rect2(At(x + PartySearchWindow.TextX, y + PartySearchWindow.TextY), At(PartySearchWindow.TextWidth, PartySearchWindow.TextHeight)), assets.LineRatios(style.FontClass).Height * style.Size);
        field.Hint(assets.Str("$s_common_input_search_default"), HintColor);
        field.Frame(0);
    }

    // ---- the sorts

    void DrawSort(Part p)
    {
        var at = At(PartySearchWindow.Box(PartySpot.Sort));
        DrawPicture(p.Layer, pics.Get(DropDown, p.Frame, SortSize), at);
        if (win.Sort >= win.Sorts.Count) return;
        DrawText(p.Layer, Named(pics.Get(DropDown, p.Frame), TextField) with { Rect = new Rect2(5, 5, (float)PartySearchWindow.Box(PartySpot.Sort).Width - 34, 21) }, win.Sorts[win.Sort], at);
    }

    void DrawList()
    {
        list.Clear();
        int n = win.SortOpen ? Math.Min(sorts.Length, win.Sorts.Count) : 0;
        if (n > 0) DrawPicture(list, pics.Get(ListGround, 0, ListSize(n)), At(win.SortList));
        for (int i = 0; i < sorts.Length; i++)
        {
            string state = StateOf(new PartyHit(PartySpot.SortRow, i));
            if (i < n) Show(sorts[i], i == win.Sort ? "selected_" + state : state); else Hide(sorts[i]);
        }
    }

    void DrawSortRow(Part p)
    {
        var at = At(win.SortList) + At(1, 1 + p.Index * PartySearchWindow.SortRowHeight);
        DrawPicture(p.Layer, pics.Get(ListRow, p.Frame, SortRowSize), at);
        var t = Named(pics.Get(ListRow, p.Frame), TextField);
        DrawText(p.Layer, t with { Rect = new Rect2(t.Rect.Position, At(PartySearchWindow.Box(PartySpot.Sort).Width - 3 - t.Rect.Position.X, t.Rect.Size.Y)) }, win.Sorts[p.Index], at);
    }
}
