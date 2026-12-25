using System.Globalization;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The page a party search's listing is made in, laid out for fingers: its title, the member counts side by side, whether anyone may join,
/// and the button to make or remove it. The rules are <see cref="PartyRegisterState"/>'s, as for the window with a mouse.
/// </summary>
public sealed class PhonePartyRegisterWindow : PhoneWindow
{
    public const int LayoutWidth = PhonePartySearchWindow.LayoutWidth;
    const string BoxOff = "uimaillistdialog#export_checkbox@up:all", BoxOn = "uimaillistdialog#export_checkbox@selected_up:all";
    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = [PhonePartySearchWindow.TitlePicture, BoxOff, BoxOn];

    sealed class Form(PhonePartyRegisterWindow w) : PartyRegisterState
    {
        public override (double Width, double Height) CentredSize => (w.M.Screen.Width, w.M.Screen.Height);
        public override bool CoversStage => true;
        public override bool StepBack() => w.StepBack();
        protected override void Mark(RegisterDirty what) => w.Mark(w.page);
    }

    readonly PhoneArea page;
    public PartyRegisterState Listing { get; }
    public PhoneArea Page => page;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;
    /// <summary>The words for what cannot be changed in a listing that stands.</summary>
    string Stands => T("$s_ms2godot_party_listed");

    public PhonePartyRegisterWindow(PhoneKit kit) : base(kit)
    {
        page = AddArea("page", Inside.X, Inside.W);
        CloseEdges = new PhoneRect(Inside.Right - M.S(PhonePartySearchWindow.CloseWidth), 0, M.S(PhonePartySearchWindow.CloseWidth), M.Button);
        Listing = new Form(this);
    }

    string T(string key) => Translate(key);

    /// <summary>The words that wait for the translator.</summary>
    public void Start() { SetTitle(T("$s_partysearchregister_dialogName"), PhonePartySearchWindow.TitlePicture); MarkAll(); Moved(); }
    /// <summary>The window is gone from its stage.</summary>
    public void Closed() => Rest();
    /// <summary>The title's field is elsewhere.</summary>
    public Action Moved = static () => { };

    protected override bool LeaveSearch()
    {
        if (Listing.Line is not { Focused: true } line) return false;
        line.Focus(false);
        return true;
    }

    public int LineSize => M.S(46);

    /// <summary>The names of the lines take as much room as the longer one needs.</summary>
    int Names => Math.Min(Inside.W / 3, (int)Math.Ceiling(Math.Max(Kit.Width(T("$s_partysearchregister_title"), M.S(42)), Kit.Width(T("$s_partysearchregister_user_count"), M.S(42))))) + 3 * M.Gap;
    PhoneRect Line(int i)
    {
        var c = ContentOf(page);
        int x = c.X + Names;
        return new PhoneRect(x, c.Y + i * (M.Foot + 2 * M.Gap), c.Right - x, M.Foot);
    }
    /// <summary>Where the title is written.</summary>
    public PhoneRect TitleBox => Line(0) is var b ? new PhoneRect(b.X + 2 * M.Gap, b.Y, b.W - 4 * M.Gap, b.H) : default;

    protected override void Build(PhoneArea area)
    {
        if (area != page) return;
        var foot = FootOf(page);
        PhoneRect title = Line(0), counts = Line(1), check = Line(2);
        string why = Listing.Listed ? Stands : null;
        Name("title label", "$s_partysearchregister_title", title);
        Name("count label", "$s_partysearchregister_user_count", counts);
        bool writes = Listing.Line is { Focused: true };
        var field = new PhonePart { Name = "title", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = title, Chosen = writes, Tap = () => { if (Listing.Listed) Say(Stands); else Listing.Line?.Focus(true); } };
        // a text being written is drawn by its field
        if (!writes && Listing.Written is { Length: > 0 } text)
        {
            var t = TitleBox;
            field.Label = Kit.Cut(text, LineSize, t.W);
            field.LabelSize = LineSize;
            field.Texts.Add(new PhoneText(field.Label, LineSize, Listing.Listed ? PhoneKit.InField : PhoneKit.White, t.X + Kit.Written(field.Label, LineSize) - Kit.Written("H", LineSize), t.Y + t.H / 2));
        }
        page.Parts.Add(field);
        var cells = new PhoneKit.Cell[Listing.Counts.Count];
        for (int i = 0; i < cells.Length; i++) { int row = i; cells[i] = new("count " + i.ToString(CultureInfo.InvariantCulture), Listing.Counts[i], () => Listing.PickCount(row), i == Listing.Chosen ? null : why); }
        if (cells.Length > 0) Kit.TabRow(page.Parts, "counts", counts, cells, Listing.Chosen, M.Big);
        page.Parts.Add(Kit.Button("check", check, T("$s_partysearchregister_check_allow_join"), Listing.PickAutoJoin, PhoneLook.Cell, why, M.Big, Listing.AutoJoin ? BoxOn : BoxOff, M.S(56)));
        page.Parts.Add(Kit.Button("do", foot, T(Listing.Listed ? "$s_partysearchregister_btn_remove" : "$s_partysearchregister_btn_memeber_search"), Listing.PickDo, PhoneLook.Yellow, size: M.Big));

        void Name(string name, string key, PhoneRect line) =>
            page.Parts.Add(Kit.Text(name, T(key), M.S(42), PhoneKit.Gold, ContentOf(page).X + M.Gap, line.Y + line.H / 2, width: Names - 3 * M.Gap));
    }
}
