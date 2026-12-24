namespace Ms2.Ui.Hud;

/// <summary>What stands in a message box.</summary>
public enum BoxItem
{
    /// <summary>The dark field behind the texts.</summary>
    Dark,
    Title, Message, Text, Line, Slot, Icon, Portrait, Button, Check, DropDown,
    /// <summary>The button that opens a page beside the box.</summary>
    Page,
    Retract,
    /// <summary>The number of items, the buttons that change it, and what they cost.</summary>
    Amount, Step, Price, Payment,
    /// <summary>One of the items a craft takes.</summary>
    Needed,
    /// <summary>One of several choices, of which one is taken.</summary>
    Radio,
    /// <summary>A line of text entry.</summary>
    Input,
    /// <summary>A text that opens a page.</summary>
    Link,
}

/// <summary>A part of a box: its field or part <paramref name="Name"/> in the original's picture, and where it stands in the box.</summary>
public sealed record BoxElement(BoxItem Item, string Name, double X, double Y, double Width, double Height, int Index = 0, string Symbol = null)
{
    /// <summary>Its text stands in the middle of its height, not at the top.</summary>
    public bool Middle { get; init; }
    /// <summary>Where it stands as seen from what is above it: more than Y for a part whose field begins beside the part it is under.</summary>
    public double Under { get; init; } = Y;
}

/// <summary>A part of an open box, moved and grown by what stands above it.</summary>
public sealed class BoxPlace
{
    public BoxElement Of;
    public double X, Y, Width, Height;
    /// <summary>The height of its text, which a message that scrolls has more of than its field.</summary>
    public double Content;
    public bool Holds(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>
/// The places of a type of message box at the size it has with a short text, measured on the running box, and the rule by which it
/// grows: a text that needs more room than its field pushes everything under it down. So no text is ever cut, whatever its size.
/// </summary>
public sealed class MessageBoxLayout
{
    /// <summary>The picture in the box's file that holds this type's parts.</summary>
    public string Symbol { get; private init; }
    public double Width { get; private init; }
    public double Height { get; private init; }
    /// <summary>The message scrolls in a field that never grows.</summary>
    public bool Scrolls { get; private init; }
    /// <summary>The box can be asked for in another size.</summary>
    public bool Sized { get; private init; }
    /// <summary>The box is a painted picture that keeps its size: what a text grows by, the message gives up.</summary>
    public bool Painted { get; private init; }
    /// <summary>The box is a scene over the width of the screen, with a timeline of its own: its buttons keep the places they have in it.</summary>
    public bool Staged { get; private init; }
    public BoxElement[] Elements { get; private init; }

    /// <summary>A row of the buttons that have a label, in the middle of the box.</summary>
    public const double ButtonWidth = 106, ButtonHeight = 42;
    /// <summary>The scroll bar, and what a message leaves free for it.</summary>
    public const double ScrollWidth = 24, ScrollArrow = 25, ScrollGap = 6;
    /// <summary>How much larger than elsewhere this type's scroll bar is.</summary>
    public double BarBy { get; private init; } = 1;
    /// <summary>What the scroll bar keeps free to the right, and how far it reaches past the message above and below.</summary>
    double BarRight { get; init; } = 3;
    double BarAbove { get; init; }
    double BarBelow { get; init; }
    /// <summary>A bar that has nothing to scroll is not there; the other papers show it grey.</summary>
    bool BarWhenNeeded { get; init; }
    /// <summary>A text keeps this much more than its lines, a message that grows a little more.</summary>
    const double TextRoom = 4, MessageRoom = 10;
    /// <summary>The last text of the dark field keeps this much free under its lines, as much as on its left.</summary>
    public const double UnderLast = 14;
    /// <summary>A line of our font is this much higher than the one the fields were drawn for; it still fits, its letters are lower.</summary>
    const double Slack = 2;
    /// <summary>What starts this little above a text's end still counts as under it.</summary>
    const double Overlap = 6;
    /// <summary>A box higher than the screen keeps this much free above and below.</summary>
    public const double Edge = 10;

    // ---- the types

    static BoxElement Dark(double y, double height, double width = 344, double x = 7) => new(BoxItem.Dark, "m_blackBg", x, y, width, height);
    static BoxElement Title(double x, double y, double width, double height, string name = "m_title") => new(BoxItem.Title, name, x, y, width, height);
    static BoxElement Message(double x, double y, double width, double height, string name = "m_msg") => new(BoxItem.Message, name, x, y, width, height) { Middle = true };
    static BoxElement Text(string name, double x, double y, double width, double height) =>
        new(BoxItem.Text, name, x, y, width, height) { Middle = name is "m_buffDesc" or "m_lockConfirm" or "m_msg2" };

    /// <summary>The picture that holds the text behind each number of an address.</summary>
    public const string RoomLabel = "msgbox_label";

    const double RadioRow = 30;
    /// <summary>The box of the packages: a row for each of them (never less than three rows high), and under a line the check box with
    /// its explanation when the box has them.</summary>
    static MessageBoxLayout Packages(bool check, int rows)
    {
        double more = (Math.Max(rows, 3) - 3) * RadioRow;
        var parts = new List<BoxElement> { Dark(7, (check ? 466 : 265) + more), Icon(25), Text("m_buffDesc", 19, 92, 320, 48), Message(19, (check ? 250 : 219) + more, 320, 52) };
        // without the check box its field begins beside the last package's row
        if (!check) parts[^1] = parts[^1] with { Under = 150 + 3 * RadioRow + more };
        for (int i = 0; i < rows; i++) parts.Add(new(BoxItem.Radio, "m_radio" + i, 19, 150 + i * RadioRow, 320, 27, i, "export_radio_white"));
        if (check) parts.AddRange([Line(7, 310 + more, 344), Check(0, 18, 324 + more, 300) with { Name = "m_checkbox" }, Text("m_extraBuffDesc", 19, 351 + more, 320, 118)]);
        double y = (check ? 478 : 277) + more;
        return Box("msgbox_buffNotify_autoAction", 358, y + 50, Buttons(y, 358), parts.ToArray());
    }
    static BoxElement Line(double x, double y, double width, string name = "m_split") => new(BoxItem.Line, name, x, y, width, 2);
    static BoxElement Slot(double x, double y, int index = 0, double size = 60) => new(BoxItem.Slot, index == 0 ? "m_slot" : "m_slot2", x, y, size, size, index);
    static BoxElement Icon(double y) => new(BoxItem.Icon, "m_buffIcon", 149, y, 60, 60);
    static BoxElement Check(int index, double x, double y, double width, string symbol = "export_checkbox_white") => new(BoxItem.Check, "m_checkbox" + index, x, y, width, 31, index, symbol);
    static BoxElement List(double y) => new(BoxItem.DropDown, "m_dropdown", 77, y, 204, 30);
    /// <summary>The pictures of a line of text entry, and of one for money.</summary>
    public const string TextInput = "export_input_text_common", MoneyInput = "export_input_meso", MeretInput = "export_input_merat";
    static BoxElement Input(double y, string symbol = TextInput) => new(BoxItem.Input, "m_textInput", 77, y, 204, 30, 0, symbol);
    static BoxElement RoomInput(int at, double x) => new(BoxItem.Input, "m_textInput" + (at + 1), x, 72, 90, 30, at, TextInput);

    static BoxElement[] Buttons(double y, double width, string symbol = "export_btn_type_a", double w = ButtonWidth, double h = ButtonHeight)
    {
        var row = new BoxElement[3];
        for (int i = 0; i < 3; i++) row[i] = new(BoxItem.Button, "m_button" + i, (width - w) / 2, y, w, h, i, symbol);
        return row;
    }

    static MessageBoxLayout Box(string symbol, double width, double height, BoxElement[] buttons, params BoxElement[] parts) =>
        new() { Symbol = symbol, Width = width, Height = height, Elements = parts.Concat(buttons).ToArray() };
    static MessageBoxLayout Paper(string symbol, double width, double height, BoxElement[] buttons, params BoxElement[] parts) =>
        new() { Symbol = symbol, Width = width, Height = height, Scrolls = true, Elements = parts.Concat(buttons).ToArray() };

    static BoxElement Fixed(int index, double x, double y, double width, string symbol) => new(BoxItem.Button, "m_button" + index, x, y, width, ButtonHeight, index, symbol);

    /// <summary>The number with the five buttons under it.</summary>
    static BoxElement[] Quantity(double y, double steps, double x, double width, double pitch)
    {
        var parts = new BoxElement[1 + MessageBoxContent.Steps];
        parts[0] = new(BoxItem.Amount, "m_textInput", 77, y, 204, 30, 0, "msgbox_textinput_cnt");
        for (int i = 0; i < MessageBoxContent.Steps; i++)
            parts[i + 1] = new(BoxItem.Step, i == 0 ? "m_min" : i == 4 ? "m_max" : "m_addsome" + i, x + i * pitch, steps, width, 28, i, "msgbox_btn_qnt");
        return parts;
    }
    const double NeededStep = 64;
    /// <summary>The line under the number that says how much is asked for.</summary>
    static BoxElement Total() => Text("m_totalCount", 74, 206, 204, 24);

    static BoxElement[] Needed(double y)
    {
        var row = new BoxElement[5];
        for (int i = 0; i < 5; i++) row[i] = new(BoxItem.Needed, "m_requireSlot" + i, 21 + i * NeededStep, y, 60, 60, i);
        return row;
    }

    static readonly MessageBoxLayout Plain = Box("msgbox_ok", 358, 159, Buttons(109, 358), Dark(7, 96), Message(24, 10, 310, 90));
    static readonly MessageBoxLayout Titled = Box("msgbox_ok_title", 358, 189, Buttons(139, 358), Title(24, 12, 310, 22), Dark(37, 96), Message(24, 40, 310, 90));

    static readonly Dictionary<int, MessageBoxLayout> Types = new()
    {
        [0] = Plain, [1] = Plain, [3] = Plain, [2] = Titled, [4] = Titled,
        [5] = Box("msgbox_input", 358, 159, Buttons(109, 358), Dark(7, 96), Message(24, 10, 310, 45), Input(58)),
        [6] = Box("msgbox_input_reset", 358, 159, Buttons(109, 358), Dark(7, 96), Message(24, 19, 310, 34), List(58)),
        [7] = Box("msgbox_input_meso", 358, 159, Buttons(109, 358), Dark(7, 96), Message(24, 10, 310, 45), Input(58, MoneyInput)),
        // the house's fund: mesos over merets
        [8] = Box("msgbox_input_meso_merat", 358, 250, Buttons(200, 358), Dark(7, 186), Message(24, 10, 310, 83.2),
            new BoxElement(BoxItem.Input, "m_textInput1", 77, 108, 204, 30, 0, MoneyInput), new BoxElement(BoxItem.Input, "m_textInput2", 77, 150, 204, 30, 1, MeretInput)),
        [0xa] = Box("msgbox_input_showerror", 358, 199, Buttons(149, 358), Dark(7, 136), Message(24, 13, 310, 45), Input(64), Text("m_errorMsg", 24, 92, 310, 48)),
        [0xc] = Box("msgbox_input_apartment", 358, 199, Buttons(149, 358), Dark(7, 136), Message(24, 13, 310, 45), RoomInput(0, 45), Text("m_subText1", 139, 76.8, 41, 30) with { Symbol = RoomLabel }, RoomInput(1, 179), Text("m_subText2", 271, 76.8, 41, 30) with { Symbol = RoomLabel }),
        [0xd] = Box("msgbox_input_item", 358, 265, Buttons(215, 358), Dark(7, 202), Slot(149, 26), Text("m_name", 11, 88, 337, 26), Message(24, 120, 310, 46), Input(164)),
        [0xe] = Box("msgbox_input_checkbox", 358, 209, Buttons(159, 358), Dark(8.3, 146), Message(24, 10, 310, 48), Check(0, 29.7, 61, 306, "export_checkbox"), Input(92)),
        [0x10] = new()
        {
            Symbol = "msgbox_scrollText", Width = 448, Height = 313, Scrolls = true, Sized = true,
            Elements = [Title(8, 9, 431, 22), Dark(34, 221, 434), Message(16, 40, 392, 209) with { Middle = false }, .. Buttons(261, 448)], BarRight = 4, BarAbove = 3, BarBelow = 2,
        },
        [0x11] = Box("msgbox_itemNotify", 358, 216, Buttons(166, 358), Dark(8, 152), Slot(149, 26), Text("m_name", 11, 88, 337, 26), Message(11, 114, 337, 44)),
        [0x12] = Box("msgbox_shopTrade", 358, 358, Buttons(307, 358), [Dark(35, 266), Title(8, 8, 341, 24), Slot(149, 53.2), Text("m_name", 11, 118, 337, 28), Message(24, 144, 310, 28),
            .. Quantity(174, 258, 52, 50.2, 51.45), Total(), new BoxElement(BoxItem.Price, "m_price", 74, 230, 204, 28)]),
        [0x13] = Paper("msgbox_maintenance", 896, 626, Buttons(568, 896, "msgbox_maintenance_btn", 127.2, 50.4), Title(8, 14, 862, 44), Dark(62, 500, 868, 14), Message(23, 72, 800, 476)).WithBar(1.5, 8, 4.2, 10.8),
        [0x14] = Box("msgbox_profile_ok", 358, 189, Buttons(139, 358), Dark(7, 126), new BoxElement(BoxItem.Portrait, "m_profileImage", 91, 22.5, 44, 44),
            Text("m_charName", 139, 23.5, 203, 26), Text("m_charDetail", 139, 46.5, 202, 23), Message(7, 68, 344, 64)),
        [0x16] = Box("msgbox_groupList", 358, 179, Buttons(129, 358), Dark(7, 116), Message(24, 19, 310, 54), List(78)),
        // measured in its picture, which is as wide as the original's screen: the box is the part in its middle that has the text
        [MessageBoxContent.ExitPicture] = Box("msgbox_imageYesNo", 1024, 567.5, [Fixed(0, 343, 388, 168, "btn_imageYesNo") with { Height = 54 }, Fixed(1, 512, 388, 168, "btn_imageYesNo") with { Height = 54 }],
            Message(0, 333, 1024, 48, "textField") with { Middle = false }).AsStaged(),
        [0x18] = Box("msgbox_vertical", 282, 187, Buttons(50, 282, "msgbox_btn_ok", 262, 42), Title(2, 14, 278, 24), Line(3, 42, 276, null)),
        [0x19] = Box("msgbox_checkBox", 358, 188, Buttons(138, 358), Dark(7, 126), Message(8, 23, 342, 42), Check(0, 18.4, 65, 320), Check(1, 18.4, 97, 320)),
        [0x1a] = Box("msgbox_checkbox_slot", 358, 248, Buttons(198, 358), Dark(7, 186), Message(8, 19, 342, 42), Slot(154.5, 62.5), Text("m_name", 8, 127.5, 342, 26),
            Text("m_title", 8, 152, 342, 38), Check(0, 21, 155, 320)),
        [0x1b] = Paper("msgbox_terms", 448, 290, Buttons(238, 448), Dark(8, 115, 434), Message(16, 10, 392, 112), Check(0, 11, 127, 421, "export_checkbox"), Text("m_title", 16, 180, 416, 48),      // the movie's are 6 narrower, so a centred text stood beside the middle
            new BoxElement(BoxItem.Link, "m_hyperLink", 16, 180, 416, 23),
            Line(3, 231, 442)).WithBar(1, 3, -1, -1),
        [0x1c] = Paper("msgbox_terms_coupon", 448, 340, Buttons(288, 448), Dark(8, 115, 434), Message(16, 10, 392, 112), Check(0, 9, 127, 421, "export_checkbox"), Text("m_title", 16, 180, 416, 48),
            Line(3, 231, 442), Check(1, 13, 239.9, 420, "export_checkboxt_black"), Line(3, 272.4, 442, "m_split2")).WithBar(1, 3, -1, -1),
        [0x1d] = Box("msgbox_market_retract", 358, 304, Buttons(253, 358), Dark(8, 240), Slot(141, 26, 0, 84), Text("m_name", 12, 114, 334, 30), Message(12, 153, 334, 48),
            new BoxElement(BoxItem.Retract, "m_retraction", 244, 210, 100, 31, 0, "export_btn_type_d")),
        [0x1e] = Paper("msgbox_ugcterms", 708, 364, new[] { Fixed(0, 198, 313, 156, "export_btn_type_b_156"), Fixed(1, 354, 313, 156, "export_btn_type_a_156") },
            Dark(7, 300, 694), Title(32, 32, 646, 46, "m_msgTitle"), Message(36, 74, 630, 170, "m_msgMain") with { Middle = false },
            new BoxElement(BoxItem.Page, "m_button2", 32, 251, 170, 31, 0, "btn_ch_home"), new BoxElement(BoxItem.Page, "m_button3", 206, 251, 170, 31, 1, "btn_ch_home")).WithBar(1, 15, 0, 0, true),
        [0x1f] = Box("msgbox_simple_terms", 448, 197, Buttons(145, 448), Dark(8, 92, 434), Message(16, 14, 415, 80), Check(0, 13, 104, 420, "export_checkboxt_black"), Line(3, 138, 442)),
        [0x20] = Box("msgbox_buffNotify", 358, 238, Buttons(188, 358), Dark(7, 176), Icon(25), Text("m_buffDesc", 19, 92, 320, 24), Message(19, 122, 320, 50)),
        [0x21] = Box("msgbox_itemlock_confirm", 358, 426, Buttons(375, 358, "export_btn_type_a_106"), Dark(7, 362), Message(21, 22, 316, 264), Line(7, 298, 344, "m_line"),
            Text("m_lockConfirm", 21, 302, 316, 64)),
        [0x22] = Box("msgbox_itemlock_notify", 358, 298, Buttons(247, 358, "export_btn_type_a_106"), Dark(7, 234), Message(21, 22, 316, 140), Line(7, 170, 344, "m_line"),
            Text("m_lockConfirm", 21, 174, 316, 64)),
        [0x23] = Box("msgbox_itemCrafting", 358, 395, Buttons(344, 358), [Dark(35, 303), Title(8, 9, 341, 22), Slot(149, 53.2), Text("m_name", 11, 116, 337, 24) with { Middle = true }, Message(24, 142, 310, 24),
            .. Needed(168), .. Quantity(233, 293, 80, 39, 40), new BoxElement(BoxItem.Price, "m_price", 85, 265, 170, 26), new BoxElement(BoxItem.Payment, "m_paymentIcon", 257, 267, 20, 21, 0, "export_icon_payment")]),
        [0x24] = Packages(false, 3),
        [0x25] = Box("msgbox_clubbuff", 358, 269, Buttons(219, 358), Dark(7, 206), Message(17, 22, 324, 70), Icon(93), List(161)),
        [0x26] = Box("msgbox_buffNotify_inputBox", 358, 407, Buttons(357, 358), [Dark(7, 345), Icon(25), Text("m_buffDesc", 19, 92, 320, 42), Slot(148, 140), Text("m_name", 10, 204, 337, 28),
            .. Quantity(235.8, 274.8, 79, 39, 40), Message(10, 312, 338, 26)]),
        [0x27] = Paper("msgbox_ugcevent", 448, 250, Buttons(198, 448), Dark(8, 115, 434), Message(16, 12, 392, 108), Text("m_title", 16, 140, 410, 48), Line(3, 191, 442)).WithBar(1, 3, 1, 1),
        // its picture is a painted one that keeps its size; a longer message scrolls in it
        [0x28] = Paper("msgbox_monologue", 588, 401, [Fixed(0, 194, 255, 100, "export_btn_type_d_b") with { Height = 31 }, Fixed(1, 294, 255, 100, "export_btn_type_d_a") with { Height = 31 }],
            Title(139, 126.5, 292.5, 26), Message(138, 151, 314, 93)).AsPainted(),
        [0x29] = Box("msgbox_multiOpenBox", 358, 358, Buttons(307, 358), [Dark(35, 266), Title(8, 8, 341, 24), Slot(149, 53.2), Text("m_name", 11, 118, 337, 28), Message(24, 144, 310, 28),
            .. Quantity(174, 230, 52, 50.2, 51.45), Total(), Text("m_warn", 12, 263.5, 334, 28)]),
        [0x2a] = Box("msgbox_two_slot", 358, 334, Buttons(284, 358), Dark(7, 272), Message(8, 19, 342, 42), Slot(154.5, 62.5), Text("m_name", 8, 127.5, 342, 26), Slot(154.5, 148.5, 1),
            Text("m_name2", 8, 213.5, 342, 26), Text("m_title", 8, 238, 342, 40)),
    };

    /// <summary>The layout of a type, null for one that is not drawn here.</summary>
    public static MessageBoxLayout Of(int type) => Types.GetValueOrDefault(type);
    public static IEnumerable<int> Drawn => Types.Keys;
    /// <summary>The layout of a box: that of its type, or the one for the parts it has.</summary>
    public static MessageBoxLayout For(MessageBoxContent box) => box.Type == MessageBoxContent.Packages ? Packages(box.Checks[0] != null, box.Rows.Count) : Of(box.Type);

    MessageBoxLayout WithBar(double by, double right, double above, double below, bool whenNeeded = false) => new()
    {
        Symbol = Symbol, Width = Width, Height = Height, Scrolls = Scrolls, Painted = Painted, Sized = Sized, Elements = Elements, BarBy = by, BarRight = right, BarAbove = above, BarBelow = below, BarWhenNeeded = whenNeeded,
    };
    MessageBoxLayout AsStaged() => new() { Symbol = Symbol, Width = Width, Height = Height, Staged = true, Elements = Elements };
    MessageBoxLayout AsPainted() => new() { Symbol = Symbol, Width = Width, Height = Height, Scrolls = Scrolls, Painted = true, Elements = Elements };

    // ---- a box

    /// <summary>The height and the line pitch of a text in a field of this width.</summary>
    public delegate (double Height, double Line) Measure(BoxElement element, string text, double width);

    /// <summary>An open box laid out.</summary>
    public sealed class Laid
    {
        public double Width, Height;
        /// <summary>How far a scene and all its parts stand under their original place.</summary>
        public double Down;
        public List<BoxPlace> Places = new();
        public BoxPlace Message;
        /// <summary>The place of the message's scroll bar, null when all of it is seen.</summary>
        public BoxPlace Scroll;
        /// <summary>The height of one of the message's lines.</summary>
        public double Line;
        public BoxPlace Find(BoxItem item, int index = 0)
        {
            foreach (var p in Places) if (p.Of.Item == item && p.Of.Index == index) return p;
            return null;
        }
    }

    /// <summary>From one check box to the next under it.</summary>
    const double CheckRow = 32;
    /// <summary>From the first item to the second one under it.</summary>
    const double SecondRow = 86;
    /// <summary>The label in the row of a choice.</summary>
    public const double RadioLabelX = 25, RadioLabelY = 1;
    /// <summary>The check box's square and its label in a row.</summary>
    public const double CheckX = 8, CheckY = 4, CheckSize = 22, CheckLabelX = 29, CheckLabelY = 5;

    /// <summary>Where the label of a check box or a choice begins in its place.</summary>
    public static (double X, double Y) LabelOf(BoxElement e) => e.Item switch
    {
        BoxItem.Radio => (RadioLabelX, RadioLabelY), BoxItem.Check when e.Symbol == AgreementCheck => (31.5, 2), BoxItem.Check => (CheckLabelX, CheckLabelY), _ => (0, 0),
    };
    /// <summary>The check box that is only a square; the box writes its label itself.</summary>
    public const string AgreementCheck = "export_checkbox";

    /// <summary>The blue the movie writes its link in.</summary>
    const string LinkInk = "#0000FF";

    /// <summary>What a text of the box says, as html.</summary>
    public static string TextOf(BoxElement e, MessageBoxContent box) => e.Item switch
    {
        BoxItem.Radio => box.Rows[e.Index].Label, BoxItem.Check => box.Checks[e.Index]?.Label ?? "", BoxItem.Title or BoxItem.Message or BoxItem.Text => box.Text(e.Name), BoxItem.Price => box.Price, BoxItem.Link => box.Link.Length > 0 ? $"<font color=\"{LinkInk}\">{box.Link}</font>" : "", _ => null,
    };

    static bool Shown(BoxElement e, MessageBoxContent box) => e.Item switch
    {
        BoxItem.Button => box.HasButton(e.Index), BoxItem.Check => box.Checks[e.Index] != null, BoxItem.Slot => box.Slot(e.Index) != null,
        BoxItem.Amount or BoxItem.Step => box.Counts, BoxItem.Price or BoxItem.Payment => box.Price.Length > 0, BoxItem.Needed => e.Index < box.Required.Count,
        BoxItem.Page => box.HasPage(e.Index), BoxItem.DropDown => box.Rows.Count > 0, BoxItem.Input => e.Index < box.Entries.Count, BoxItem.Icon => !string.IsNullOrEmpty(box.Icon), BoxItem.Portrait => !string.IsNullOrEmpty(box.Profile),
        BoxItem.Link => box.Link.Length > 0,
        _ => true,
    };

    /// <summary>Lays a box out: every text gets the room it needs, and a box that would be higher than <paramref name="room"/> becomes
    /// wider, up to <paramref name="widest"/>, and then scrolls its message. Rows that are pressed are at least a
    /// <paramref name="finger"/> apart. The buttons take the width of the longest label, which <paramref name="label"/> gives.</summary>
    public Laid Lay(MessageBoxContent box, Measure measure, double room, double widest = 0, double finger = 0, Func<BoxElement, double> label = null)
    {
        double wider = Sized ? Math.Max(0, box.Width - Width) : 0;
        Laid best = null;
        while (true)
        {
            var laid = Lay(box, measure, room, wider, finger, label, out bool fits);
            if (Staged && finger > 0) Lower(laid);
            if (fits || Painted || Staged) return laid;
            // more width that shows no more of the message is not taken
            if (best == null || Hidden(laid) < Hidden(best) - 0.5) best = laid;
            if (Width + wider + WiderStep > widest) return best;
            wider += WiderStep;
        }
    }

    const double WiderStep = 60;

    /// <summary>How much higher the message is than its field, with what the box is higher than the screen.</summary>
    static double Hidden(Laid laid) => laid.Height + (laid.Message is { } m ? Math.Max(0, m.Content + TextTop - m.Height) : 0);

    /// <summary>How far the scene's figure reaches over the box. Under its buttons the scene has about twice as much free.</summary>
    public const double FigureOver = 58;

    /// <summary>On a phone a scene is as high as the screen: it stands lower, so that all of its figure is seen.</summary>
    static void Lower(Laid laid)
    {
        laid.Down = FigureOver;
        foreach (var p in laid.Places) p.Y += laid.Down;
        if (laid.Scroll != null) laid.Scroll.Y += laid.Down;
    }

    /// <summary>How far under its field's upper edge a text begins.</summary>
    public const double TextTop = 2;
    /// <summary>How many whole lines a field of this height shows.</summary>
    public static int LinesIn(double height, double line) => Math.Max(1, (int)Math.Floor((height - TextTop + 0.01) / line));

    Laid Lay(MessageBoxContent box, Measure measure, double room, double wider, double finger, Func<BoxElement, double> wide, out bool fits)
    {
        fits = true;
        double higher = Sized ? Math.Max(0, box.Height - Height) : 0;
        var laid = new Laid { Width = Width + wider, Height = Height };
        var texts = new List<(BoxPlace Place, string Text)>();
        foreach (var e in Elements)
        {
            if (!Shown(e, box)) continue;
            // a part as wide as the box grows with it, another keeps its place in the middle
            bool across = e.Width > Width * 0.7;
            var place = new BoxPlace { Of = e, X = e.X + (across ? 0 : wider / 2), Y = e.Y, Width = e.Width + (across ? wider : 0), Height = e.Height };
            laid.Places.Add(place);
            if (e.Item == BoxItem.Message) laid.Message = place;
            if (TextOf(e, box) is { Length: > 0 } text) texts.Add((place, text));
        }
        // a link stands in the place of the title, under it when the box has both
        if (laid.Find(BoxItem.Link) is { } link && laid.Places.Find(p => p.Of.Name == "m_title") is { } title && box.Text("m_title").Length > 0)
        {
            title.Height -= link.Height;
            link.Y = title.Y + title.Height;
        }
        // the second page's button stands in the place of a first one that is not there
        if (box.Type == MessageBoxContent.UgcTerms && !box.HasPage(0) && laid.Find(BoxItem.Page, 1) is { } second)
            second.X -= second.Of.X - Array.Find(Elements, e => e.Item == BoxItem.Page && e.Index == 0).X;
        // a check box that is not there leaves no gap where the box has a row for each
        if (box.Type == MessageBoxContent.CheckBoxes)
            foreach (var e in Elements) if (e.Item == BoxItem.Check && !Shown(e, box)) Grow(laid, new BoxPlace { Of = e }, -CheckRow, true);
        if (box.Type == MessageBoxContent.TwoSlots && box.Slot(1) == null)
        {
            // one item: the second one's row goes, with its name
            laid.Places.RemoveAll(p => p.Of.Name == "m_name2");
            texts.RemoveAll(t => t.Place.Of.Name == "m_name2");
            Grow(laid, new BoxPlace { Of = Array.Find(Elements, e => e.Item == BoxItem.Slot && e.Index == 1) with { Height = 85 } }, -SecondRow, true);
        }
        // the items a craft takes stand in the middle, however many they are
        if (laid.Find(BoxItem.Needed) != null)
        {
            double free = (5 - Math.Min(5, box.Required.Count)) * NeededStep / 2;
            foreach (var p in laid.Places) if (p.Of.Item == BoxItem.Needed) p.X += free;
        }
        PlaceButtons(laid, box, wide);
        if (box.Type == MessageBoxContent.InputRoom) RoomRow(laid, box, measure);

        texts.Sort((a, b) => a.Place.Of.Y.CompareTo(b.Place.Of.Y));
        foreach (var (place, text) in texts)
        {
            bool message = place == laid.Message;
            var label = LabelOf(place.Of);
            var (height, line) = measure(place.Of, text, place.Width - label.X);
            place.Content = height;
            if (message) laid.Line = line;
            if (message && Scrolls) continue;
            double needed = height + TextRoom + label.Y;
            if (box.Type == MessageBoxContent.InputChecked && place.Of.Item == BoxItem.Check)
            {
                FieldUnderCheck(laid, place, height, height > 1.5 * line, needed);
                continue;
            }
            if (needed > place.Height + (height < 1.5 * line ? Slack : 0))
            {
                double reach = place.Of.Item == BoxItem.Check ? ReachOf(laid, place) : 0;
                Grow(laid, place, (message || place.Of is { Name: "m_name", Middle: true } ? height + MessageRoom : height + label.Y + RoomUnder(laid, place)) + reach - place.Height);
                place.Height -= reach;
            }
        }
        if (finger > 0) Spread(laid, finger);
        // a scene has its own free edge above and below, and is drawn smaller before it is laid out lower than it is
        double most = Staged ? Math.Max(room + 1, Height) : room - 2 * Edge;
        if (finger > 0 && laid.Height > most) Tighten(laid, laid.Height - most, box, measure);
        MessageUnderChoices(laid, finger > 0);
        if (laid.Message != null && higher > 0) Grow(laid, laid.Message, Height + higher - laid.Height);

        if (laid.Message is not { } m) return laid;
        if (Painted && laid.Height > Height) Grow(laid, m, Height - laid.Height, true);
        double over = Painted ? 0 : laid.Height - most;
        // more width helps where there is more of the message than its field can show
        fits = m.Content + (Scrolls ? 0 : TextRoom) <= m.Height - Math.Max(0, over);
        if (over > 0) Grow(laid, m, -Math.Min(over, m.Height - Math.Min(m.Height, Math.Min(TextTop + 3 * laid.Line, m.Content + TextRoom))), true);
        if (!Scrolls && over <= 0) return laid;
        var dark = laid.Find(BoxItem.Dark);
        // only a paper shows a bar that has nothing to scroll, and a picture without a dark field has no place for one
        if ((dark == null || !Scrolls || BarWhenNeeded) && m.Content + TextTop <= m.Height) return laid;

        // the bar stands inside the dark field's right edge; the message is narrower beside it
        double right = dark != null ? dark.X + dark.Width : m.X + m.Width;
        double x = right - ScrollWidth * BarBy - BarRight, width = Math.Min(m.Width, x - ScrollGap - m.X);
        if (width != m.Width)
        {
            m.Width = width;
            m.Content = measure(m.Of, box.Text(m.Of.Name), width).Height;
        }
        laid.Scroll = new BoxPlace { Of = m.Of, X = x, Y = m.Y - BarAbove, Width = ScrollWidth * BarBy, Height = m.Height + BarAbove + BarBelow };
        // whole lines are seen, never a part of the next one
        if (m.Content + TextTop > m.Height) m.Height = Math.Min(m.Height, TextTop + LinesIn(m.Height, laid.Line) * laid.Line);
        return laid;
    }

    /// <summary>What the row of an address keeps free on each side of the box.</summary>
    const double RoomSide = 15;

    /// <summary>The two fields of an address with a word behind each: a word that is longer than its place takes more width, never two
    /// lines, and the row stays in the middle of the box.</summary>
    static void RoomRow(Laid laid, MessageBoxContent box, Measure measure)
    {
        var row = laid.Places.FindAll(p => p.Of.Item == BoxItem.Input || p.Of.Symbol == RoomLabel);
        row.Sort((a, b) => a.X.CompareTo(b.X));
        double free = laid.Width - 2 * RoomSide - (row[^1].X + row[^1].Width - row[0].X), more = 0;
        foreach (var p in row)
        {
            p.X += more;
            if (p.Of.Item == BoxItem.Input) continue;
            string text = TextOf(p.Of, box);
            while (true)
            {
                var (height, line) = measure(p.Of, text, p.Width);
                bool one = height < 1.5 * line || height <= 0;
                // higher letters stay beside the middle of the field
                if (one) p.Y = Math.Min(p.Y, row[0].Y + row[0].Height / 2 + 1 - TextTop - height / 2);
                if (one || more >= free) break;
                p.Width += 2;
                more += 2;
            }
        }
        foreach (var p in row) p.X -= more / 2;
    }

    const double UnderCheck = 13, UnderCheckLines = 9, UnderField = 8;

    /// <summary>The field of the box with a check stands under the check's label, as near as that is high; the box grows only when the
    /// dark field has no more room for both. Measured on the original's box with labels of 0 to 48 in height.</summary>
    static void FieldUnderCheck(Laid laid, BoxPlace check, double height, bool lines, double needed)
    {
        check.Height = Math.Max(check.Height, needed);
        if (laid.Find(BoxItem.Input) is not { } field || laid.Find(BoxItem.Dark) is not { } dark) return;
        field.Y = Math.Floor(check.Y + height + (lines ? UnderCheckLines : UnderCheck));
        // the row that is pressed ends where the field begins
        check.Height = Math.Min(check.Height, field.Y - check.Y);
        double lacks = field.Y + field.Height + UnderField - dark.Y - dark.Height;
        if (lacks <= 0) return;
        Grow(laid, field, lacks);
        field.Height -= lacks;
    }

    /// <summary>Gives the rows that are pressed, and the quantity's buttons, the pitch a finger needs. Their pictures keep their size.</summary>
    void Spread(Laid laid, double finger)
    {
        double RowOf(BoxPlace p) => Elements.Where(e => e.Item == p.Of.Item && e.Y > p.Of.Y).Select(e => e.Y - p.Of.Y).DefaultIfEmpty(p.Of.Height).Min();
        foreach (var p in laid.Places.FindAll(p => p.Of.Item is BoxItem.Check or BoxItem.Radio))
        {
            double lacks = finger - Math.Max(p.Height, RowOf(p));
            if (lacks <= 0) continue;
            Grow(laid, p, lacks);
            (p.Y, p.Height) = (p.Y + lacks / 2, p.Height - lacks);
        }
        // a line of text entry keeps clear of what is pressed over and under it, another line too
        foreach (var p in laid.Places.FindAll(p => p.Of.Item is BoxItem.Amount or BoxItem.Input))
            foreach (var q in laid.Places.FindAll(q => q.Of.Item is BoxItem.Check or BoxItem.Step or BoxItem.Button || q.Of.Item == BoxItem.Input && q.Y > p.Y + p.Height))
            {
                var (upper, lower) = q.Y < p.Y ? (q, p) : (p, q);
                double lacks = Math.Max(0, finger - p.Height) / 2 + Math.Max(0, finger - q.Height) / 2 - (lower.Y - upper.Y - upper.Height);
                if (lacks <= 0) continue;
                Grow(laid, upper, lacks);
                upper.Height -= lacks;
            }
        var steps = laid.Places.FindAll(p => p.Of.Item == BoxItem.Step);
        if (steps.Count < 2 || steps[1].X - steps[0].X >= finger) return;
        double x = (laid.Width - finger * steps.Count) / 2;
        foreach (var p in steps) { p.X = x + (finger - p.Width) / 2; x += finger; }
    }

    /// <summary>A box higher than the screen gives up what it does not need, before its message has to: the empty lines of the texts that
    /// have a row of their own, and then the choices stand beside each other where each label has room for its line.</summary>
    static void Tighten(Laid laid, double over, MessageBoxContent box, Measure measure)
    {
        bool Alone(BoxPlace p) => !laid.Places.Exists(q => q != p && q.Of.Item != BoxItem.Dark
            && Math.Min(q.Of.Y + q.Of.Height, p.Of.Y + p.Of.Height) - Math.Max(q.Of.Y, p.Of.Y) > Overlap);
        foreach (var p in laid.Places.FindAll(p => p.Of.Item == BoxItem.Text && Alone(p)))
        {
            double empty = Math.Min(over, p.Height - p.Content - RoomUnder(laid, p));
            if (empty <= 0) continue;
            Grow(laid, p, -empty, true);
            over -= empty;
        }
        var choices = laid.Places.FindAll(p => p.Of.Item == BoxItem.Radio);
        if (over <= 0 || choices.Count < 2) return;
        for (int columns = choices.Count; columns > 1; columns--)
        {
            double each = choices[0].Width / columns;
            if (!choices.TrueForAll(c => measure(c.Of, TextOf(c.Of, box), each - RadioLabelX) is var (height, line) && height < 1.5 * line)) continue;
            double pitch = choices[1].Y - choices[0].Y, left = choices[0].X, top = choices[0].Y, high = choices[0].Height;
            int rows = (choices.Count + columns - 1) / columns;
            Grow(laid, choices[^1], (rows - choices.Count) * pitch, true);
            for (int i = 0; i < choices.Count; i++)
                (choices[i].X, choices[i].Y, choices[i].Width, choices[i].Height) = (left + i % columns * each, top + i / columns * pitch, each, high);
            return;
        }
    }

    /// <summary>The message's field may begin beside the last choice, where a finger's row now is: it begins under that row. For a mouse
    /// it stays there as long as its letters, which stand in the field's middle, begin under the row.</summary>
    static void MessageUnderChoices(Laid laid, bool touch)
    {
        if (laid.Message is not { } m) return;
        double end = m.Y;
        foreach (var p in laid.Places) if (p.Of.Item == BoxItem.Radio && p.Of.Y < m.Of.Y) end = Math.Max(end, p.Y + p.Height);
        if (end <= m.Y) return;
        double covered = end - m.Y;
        if (!touch)
        {
            covered -= Math.Max(0, m.Height - m.Content) / 2;
            if (covered <= 2) return;
            m.Y += covered;
            Grow(laid, m, covered);
            m.Height -= covered;
            return;
        }
        (m.Y, m.Height) = (end, m.Height - covered);
        Grow(laid, m, m.Content + TextRoom - m.Height);
    }

    /// <summary>How far the row of a check box reaches into the text under it. A label that needs more room keeps clear of that text.</summary>
    static double ReachOf(Laid laid, BoxPlace check)
    {
        double end = check.Of.Y + check.Of.Height, begins = end;
        foreach (var p in laid.Places) if (p.Of.Y > check.Of.Y) begins = Math.Min(begins, p.Of.Y);
        return end - begins;
    }

    /// <summary>What a text's field is higher than its lines: more where nothing but the edge of the dark field is under it.</summary>
    static double RoomUnder(Laid laid, BoxPlace text)
    {
        double end = text.Of.Y + text.Of.Height;
        if (text.Of.Item != BoxItem.Text || laid.Find(BoxItem.Dark) is not { } dark || dark.Of.Y + dark.Of.Height is var edge && edge < end) return TextRoom;
        foreach (var p in laid.Places) if (p != text && p != dark && p.Of.Y >= end - Overlap && p.Of.Y < edge) return TextRoom;
        return Math.Max(TextRoom, TextTop + UnderLast - (edge - end));
    }

    /// <summary>A part gets <paramref name="more"/> height: what is under it moves, the dark field around it and the box grow.</summary>
    static void Grow(Laid laid, BoxPlace part, double more, bool less = false)
    {
        if (more <= 0 && !less) return;
        double top = part.Of.Y, end = part.Of.Y + part.Of.Height;
        foreach (var p in laid.Places)
        {
            if (p == part) continue;
            if (p.Of.Item == BoxItem.Dark && p.Of.Y <= top && p.Of.Y + p.Of.Height >= end - Overlap) p.Height += more;
            else if (p.Of.Under >= end - Overlap) p.Y += more;
        }
        part.Height += more;
        laid.Height += more;
    }

    /// <summary>What the row of buttons keeps free on each side of the box, and a button more than the width of its label.</summary>
    const double ButtonSide = 7, LabelRoom = 20;

    /// <summary>The buttons with a label stand in the middle of the box, one beside the other; those of the list one under the other.</summary>
    void PlaceButtons(Laid laid, MessageBoxContent box, Func<BoxElement, double> label)
    {
        var row = laid.Places.FindAll(p => p.Of.Item == BoxItem.Button);
        if (row.Count == 0) return;
        if (box.Type == MessageBoxContent.Vertical)
        {
            for (int i = 0; i < row.Count; i++) row[i].Y += i * row[i].Height;
            laid.Height += (row.Count - 3) * row[0].Height;
            return;
        }
        if (Staged)
        {
            // from where they meet, a longer label than their picture has room for takes its button to the outside
            double lacks = label == null ? 0 : Math.Min(row[0].X - ButtonSide, row.Max(p => label(p.Of) + LabelRoom - p.Width));
            if (lacks <= 0) return;
            foreach (var p in row) { p.Width += lacks; if (p.Of.Index == 0) p.X -= lacks; }
            return;
        }
        if (label != null && !Painted)
        {
            // as wide as the longest label asks for, all of them alike, and never past the dark field above them
            double most = (laid.Width - 2 * ButtonSide) / row.Count, needed = Math.Min(most, row.Max(p => label(p.Of)) + LabelRoom);
            foreach (var p in row) p.Width = Math.Max(p.Width, needed);
        }
        double all = row.Sum(p => p.Width), x = (laid.Width - all) / 2;
        foreach (var p in row) { p.X = x; x += p.Width; }
    }
}
