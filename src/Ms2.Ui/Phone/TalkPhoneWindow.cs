using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Phone;

/// <summary>
/// The npc talk (<see cref="TalkStage"/>) for fingers: a window over the lower half of the screen, the npc and the map stay in view.
/// The words stand left; right of them the quest with what it gives, or the choices as cards. A page of neither is one area over the
/// whole width whose buttons keep their place, so the thumb does not move from page to page. It reports what the PC window reports.
/// </summary>
public sealed class TalkPhoneWindow : PhoneWindow, ITalkWindow
{
    /// <summary>The width it needs between the safe edges at the reference height.</summary>
    public const int ReferenceWidth = 2826;
    /// <summary>The places at the reference height (<see cref="PhoneMetrics.S"/>).</summary>
    const double TopEdge = 760, NameRoom = 106, WordsShare = 1704 / 2826.0, ShortShare = 904 / 2826.0, CloseWidth = 248;
    const int WordsSize = 54, NameSize = 46, StateSize = 38, FirstLine = 26, MostDots = 10, DetailHead = 640, LeastSize = 32;
    const double LinePitch = 88.0 / WordsSize, LeastPitch = 1.3;
    /// <summary>Cards side by side, and the rows of them in view.</summary>
    const int CardColumns = 2, CardRows = 2;

    const string TalkMovie = "uitalkcinematic#", GiftIcons = TalkMovie + "talk_movie_reward/m_defaultDummy/";
    static readonly string[] QuestKinds = { "", "_epic", "_event", "_repeat" };
    /// <summary>The pictures the window shows beside the shared ones.</summary>
    public static IEnumerable<string> Icons
    {
        get
        {
            foreach (string s in new[] { "talk_icon_distractor", "talk_icon_job", "talk_icon_epic_quest_complete" }) yield return TalkMovie + s;
            foreach (string s in new[] { "accept", "progress", "complete" })
                foreach (string kind in QuestKinds) yield return TalkMovie + "talk_icon_quest_" + s + kind;
            foreach (string s in new[] { "iconMeso", "iconKarma", "iconLu", "iconMerat" }) yield return GiftIcons + s;
        }
    }

    static string IconOf(TalkGain gain) => gain switch
    {
        TalkGain.Meso or TalkGain.GuildFund => GiftIcons + "iconMeso", TalkGain.Karma => GiftIcons + "iconKarma",
        TalkGain.Lu => GiftIcons + "iconLu", TalkGain.Merat => GiftIcons + "iconMerat", _ => null,
    };

    enum Kind { Plain, Quest, Choices }

    public TalkStage Stage { get; } = new() { AtOnce = true };
    public PhoneArea Words { get; }
    public PhoneArea Side { get; }
    public PhoneArea Cards { get; }
    public PhoneArea Details { get; }
    readonly PhoneSheet sheet = new();
    readonly int wordsWidth, shortWidth;
    Kind kind;
    bool buttons = true, keys;
    int focus, item = -1;

    /// <summary>A card was tapped.</summary>
    public Action<int> Picked;
    /// <summary>What an item explains itself with, null for nothing.</summary>
    public Func<int, IReadOnlyDictionary<string, object>> TooltipOf;

    public TalkPhoneWindow(PhoneKit kit) : base(kit, UpperEdge(kit.M), dims: false)
    {
        wordsWidth = (int)Math.Round(Inside.W * WordsShare);
        shortWidth = (int)Math.Round(Inside.W * ShortShare);
        Words = AddArea("words", Inside.X, wordsWidth, list: true);
        int side = Inside.X + wordsWidth + M.Gap, cards = Inside.X + shortWidth + M.Gap;
        Side = AddArea("quest", side, Inside.Right - side);
        Cards = AddArea("choices", cards, Inside.Right - cards, list: true);
        Details = AddArea("item", Inside.X, wordsWidth, list: true);
        int close = M.S(CloseWidth);
        CloseEdges = new PhoneRect(Inside.Right - close, Inside.Y, close, Inside.H);
        Stage.Changed = () => Changed?.Invoke();
        foreach (var a in new[] { Words, Side, Cards, Details }) Set(a, false);
    }

    /// <summary>Where a finger needs larger buttons and items than the reference has, the window begins higher: over the items
    /// there is always the same room.</summary>
    static int UpperEdge(PhoneMetrics m) =>
        Math.Min(m.S(TopEdge), m.SafeBottom - (m.S(3) + m.S(15) + 2 * m.S(4) + m.Button + 6 * m.Gap + 2 * m.Foot + m.S(NameRoom)));

    // ---- what the controller drives

    public AsObject Open(UiHost host) => Stage.Open(host);
    public bool ShowsQuest => true;

    double unit = 1;
    public void SetStage(double clientWidth, double clientHeight, double scale, double left = 0)
    {
        unit = clientHeight * scale / M.Screen.Height;
        Stage.SetStage(clientWidth, clientHeight, scale, left);
    }
    /// <summary>What the dialogs beside the talk are placed by, in stage units: this window's upper edge.</summary>
    public double LowerCutY => Math.Floor(Window.Y * unit);
    public double IllustX => Stage.IllustX;

    public void Start(TalkFace? left, TalkFace? right) => Stage.Start(left, right);
    public void SetPage(TalkPage page) { Stage.SetPage(page); ShowPage(true); }
    public void SetText(string script, TalkFace? left, TalkFace? right) { Stage.SetText(script, left, right); ShowPage(false); }
    public void KeepReward(TalkPageReward reward) => Stage.KeepReward(reward);
    public void PlayFirework() => Stage.PlayFirework();
    public void Skip() => Stage.Skip();
    public bool CanNext => Stage.CanNext;
    public void Close() { Lose(); Stage.Close(); }

    (Kind, string, string) shownAs;
    void ShowPage(bool page)
    {
        kind = Stage.ChoiceCount > 0 ? Kind.Choices : Stage.Quest != null || Stage.Reward != null ? Kind.Quest : Kind.Plain;
        // a finger that lies on a button does not press what stands there now
        var now = (kind, Stage.NextText, Stage.EndText);
        if (now != shownAs || kind == Kind.Choices) Lose();
        shownAs = now;
        (focus, keys, item) = (page ? 0 : focus, false, -1);
        buttons = Stage.ButtonsShown;
        SetTitle(Stage.Npc.Replace("\r", "").Replace('\n', ' '), null);
        Words.List.Scroll.Jump(0);
        Cards.List.Scroll.Jump(0);
        Arrange();
    }

    void Arrange()
    {
        int width = kind switch { Kind.Plain => Inside.W, Kind.Choices => shortWidth, _ => wordsWidth };
        Words.Box = new PhoneRect(Inside.X, Inside.Y, width, Inside.H);
        Set(Words, item < 0);
        Set(Side, kind == Kind.Quest);
        Set(Cards, kind == Kind.Choices);
        Set(Details, item >= 0);
        Mark(Frame);
    }

    void Set(PhoneArea a, bool shown)
    {
        (a.Hidden, a.Look) = (!shown, shown ? PhoneLook.Panel : PhoneLook.None);
        Mark(a);
    }

    // ---- keys: a keyboard or a pad at the phone moves the focus as on the PC

    public int ChoiceCount => Stage.ChoiceCount;
    public int PickCount => Stage.PickCount;
    public int Focus => focus;

    public void MoveFocus(int step)
    {
        if (ChoiceCount > 0) { keys = true; FocusChoice(Math.Clamp(focus + step, 0, ChoiceCount - 1)); Reframe(Cards); return; }
        Settle();   // the text's height may be new
        var list = Words.List;
        // the choices another text has hidden: as on the PC the down key only scrolls a text that is too long for its place
        if (PickCount > 0 && (step < 0 ? focus > 0 : list.Scroll.Max == 0)) { FocusChoice(Math.Clamp(focus + step, 0, PickCount - 1)); return; }
        list.Scroll.MoveTo((Math.Round((double)list.Scroll.Offset / Math.Max(1, list.Row)) + step) * list.Row);
        Wake();
    }

    public void FocusChoice(int at)
    {
        if ((uint)at >= (uint)PickCount) return;
        focus = at;
        if (!keys || ChoiceCount == 0) return;
        Settle();
        for (int i = 0; i < Cards.List.Parts.Count; i++) Cards.List.Parts[i].Chosen = i == focus;
        Cards.List.Show(Cards.List.Parts[focus]);
        ListMoved?.Invoke(Cards);
        Reframe(Cards);
    }

    public void PickFocused() { if (PickCount > 0) Send("onSelect", focus); }

    void Send(string what, params object[] args) { if (Stage.Ready) Stage.Report?.Invoke(what, args); }
    /// <summary>The reward stands there already: a tap answers it, also before the controller would hear of it by itself.</summary>
    void Next()
    {
        if (!Stage.Ready || !Stage.ButtonsShown) return;
        // as on the PC the button picks from hidden choices without the sound of the key
        if (PickCount > 0) { PickFocused(); return; }
        Stage.Skip();
        Send("onNext");
    }
    void End() { if (Stage.ButtonsShown) Send("onEnd"); }
    /// <summary>The cross and the back gesture first put an open item away, then end the talk.</summary>
    protected override void AskClose() { if (item >= 0) ShowItem(-1); else if (Stage.OnlyNext) Next(); else End(); }

    // ---- time

    public override bool Dirty => base.Dirty || Stage.Dirty;
    public override bool Counting => base.Counting || Stage.Moving || Stage.Waits;

    public override void Advance(double dt)
    {
        base.Advance(dt);
        Stage.Advance(dt);
        if (buttons == Stage.ButtonsShown) return;
        buttons = Stage.ButtonsShown;
        Mark(kind == Kind.Quest ? Side : Words);
    }

    // ---- the areas

    protected override void Build(PhoneArea a)
    {
        a.List?.Clear();
        if (a.Hidden) return;
        if (a == Words) BuildWords();
        else if (a == Side) BuildSide();
        else if (a == Cards) BuildCards();
        else if (a == Details) BuildDetails();
    }

    static int Rounded(double v) => (int)Math.Floor(v + 0.5);

    void BuildWords()
    {
        int g = M.Gap, size = M.Text(WordsSize), column = kind == Kind.Choices ? shortWidth : wordsWidth;
        int dots = M.S(22), dotsY = FootTop + M.Foot - g - dots, top = Inside.Y + M.S(FirstLine), room = dotsY - g - top;
        // as many whole lines as fit, as far apart as in the design when there is room
        int rows = Math.Max(1, (int)(room / (size * LeastPitch))), pitch = (int)Math.Min(Math.Round(size * LinePitch), room / rows);
        if (pitch * (rows + 1) <= room) rows = room / pitch;
        var list = Words.List;
        list.View = new PhoneRect(Inside.X + g, top, column - 2 * g, rows * pitch);     // a letter that reaches over its place is not cut
        list.Row = pitch;
        int n = 0;
        foreach (var runs in LinesOf(Stage.Script, size, column - 4 * g)) Line(list.Parts, "words " + n, runs, size, g, n++ * pitch + pitch / 2);
        list.Content = n * pitch;
        list.Sized();
        list.Bar = list.Content > list.View.H ? new PhoneRect(Inside.X + column - M.S(11), list.View.Y, M.S(6), list.View.H) : default;

        if (Stage.PageCount > 1) BuildPages(new PhoneRect(Inside.X + 2 * g, dotsY, column - 4 * g, dots));
        if (kind == Kind.Plain) BuildButtons(Words);
    }

    public static string PageDot(int i) => "page " + i;

    /// <summary>A dot for each page of the script, the shown one yellow; the canvas draws them. A long script says it in numbers.</summary>
    void BuildPages(PhoneRect room)
    {
        int count = Stage.PageCount, step = M.S(44);
        if (count > MostDots) { Words.Parts.Add(Kit.Text("pages", $"{Stage.PageAt + 1} / {count}", M.S(StateSize), PhoneKit.Quiet, room.X, room.Y + room.H / 2)); return; }
        for (int i = 0; i < count; i++) Words.Parts.Add(new PhonePart { Name = PageDot(i), Kind = PhoneKind.Picture, Box = new PhoneRect(room.X + i * step, room.Y, room.H, room.H) });
    }

    /// <summary>The buttons stand where a quest page has them, also without one.</summary>
    void BuildButtons(PhoneArea a)
    {
        if (!Stage.ButtonsShown) return;
        var cells = new List<PhoneKit.Cell>(2);
        if (Stage.NextText != null)     // quick taps go through the pages, but none answers one unread
            cells.Add(new("next", LabelOf(Stage.NextText), Next, Look: PhoneLook.Yellow, Again: Stage.Turns));
        if (Stage.EndText != null) cells.Add(new("end", LabelOf(Stage.EndText), End, Look: cells.Count == 0 ? PhoneLook.Yellow : PhoneLook.Grey));
        if (cells.Count > 0) Kit.ButtonRow(a.Parts, "foot", FootOf(Side), cells, M.Big);
    }

    /// <summary>A button's text without its key: "Next" of "Next\nSpace", and of "Quit:ESC".</summary>
    public static string LabelOf(string text)
    {
        string s = HtmlText.Parse(text, literalNewLines: true).Text.Replace('\r', '\n').Trim();
        int end = s.IndexOf('\n');
        if (end > 0) s = s[..end].TrimEnd();
        int colon = s.LastIndexOfAny(new[] { ':', '\uff1a' });
        return colon > 0 && s[(colon + 1)..].Trim().Equals("esc", StringComparison.OrdinalIgnoreCase) ? s[..colon].TrimEnd() : s;
    }

    // ---- the quest and what it gives

    void BuildSide()
    {
        BuildButtons(Side);
        int g = M.Gap, left = Side.Box.X + 2 * g, right = Side.Box.Right - 2 * g;
        var reward = Stage.Reward;
        // over a reward the name has the room down to the frame of a chosen item, and the amounts share it where the items leave them none
        int items = FootTop - g - M.Foot, room = items - M.Rim - Inside.Y, least = (int)Math.Ceiling(Kit.Font.Cap(M.Least));
        var amounts = reward == null ? default : Beside(reward, left, right);
        bool over = reward != null && amounts.Size < M.Least && Stage.Values.Count > 0 && Arranged(AllAmounts(), right - left, least).Size >= M.Least;
        int first = M.S(reward == null ? 48 : 56);
        // some names carry a line break for the narrow lists of the PC: here the width breaks them
        string name = string.Join(' ', (Stage.Quest?.Name ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        int nameRight = right, nameHeight = reward == null ? M.S(96) : Math.Min(M.S(96), room - (over ? least + g * 3 / 4 : 0));
        bool titled = !string.IsNullOrEmpty(reward?.Title);
        if (titled && name.Length > 0)
        {
            // a name as long as a sentence takes the title's place, where it would be small print beside it
            double beside = right - TitleWidth(reward, left, right) - 2 * g - left;
            titled = string.Join(' ', Kit.Fit(name, M.S(NameSize), beside, nameHeight).Lines) == name;
            if (titled) nameRight = left + (int)beside;
        }
        string[] lines = Array.Empty<string>();
        int size = M.S(NameSize);
        if (name.Length > 0)
        {
            (lines, size) = Kit.Fit(name, size, nameRight - left, nameHeight);
            // the few that two lines do not hold take three
            if (!over && string.Join(' ', lines) != name && Kit.Wrap(new[] { new PhoneRun(name, PhoneKit.White) }, size, nameRight - left) is { Count: 3 } three
                && (reward == null || Kit.Font.Cap(size) + 2 * PhoneKit.LinePitch(size) <= room))
                lines = three.Select(static l => string.Concat(l.Select(static r => r.Text)).Trim()).ToArray();
        }
        int pitch = PhoneKit.LinePitch(size), high = lines.Length == 0 && !titled ? 0 : Rounded(Kit.Font.Cap(size)) + Math.Max(0, lines.Length - 1) * pitch;
        int middle = Inside.Y + (reward == null ? first + Math.Max(0, lines.Length - 1) * pitch / 2 : Math.Max((high + 1) / 2, Math.Min(first, room - (high + 1) / 2)));
        if (over)
        {
            int between = high > 0 ? g / 2 : 0, rest = room - high - between;
            amounts = Arranged(AllAmounts(), right - left, Math.Max(least, rest - g / 2));
            amounts.X = left;
            int used = Rounded(Kit.Font.Cap(amounts.Size)) + (Math.Min(amounts.Rows, amounts.Lines.Count) - 1) * PhoneKit.LinePitch(amounts.Size);
            int free = (rest - used) / (high > 0 ? 3 : 2);
            middle = Inside.Y + free + (high + 1) / 2;
            amounts.Middle = Inside.Y + free + high + (high > 0 ? between + free : 0) + used / 2;
            amounts.Step = PhoneKit.LinePitch(amounts.Size);
        }
        if (titled)
            // the title of a reward that comes without a quest stands where the quest's name would
            Side.Parts.Add(name.Length > 0 ? Kit.Text("reward", Plain(reward.Title), M.S(StateSize), PhoneKit.Gold, right, middle, PhoneAlign.Right, (right - left) / 2)
                : Kit.Text("reward", Plain(reward.Title), M.S(NameSize), PhoneKit.Gold, left, middle, width: right - left));
        int y = middle - Math.Max(0, lines.Length - 1) * pitch / 2;
        for (int i = 0; i < lines.Length; i++) Side.Parts.Add(Kit.Text("quest " + i, lines[i], size, PhoneKit.White, left, y + i * pitch));
        if (reward != null)
        {
            BuildItems(reward, items);
            if (amounts.Lines != null) BuildAmounts(amounts);
        }
        else if (Stage.Quest is { } q)
            Side.Parts.Add(Kit.Text("state", StateOf(q), M.S(StateSize), ColorOf(q.State), left, y + Math.Max(0, lines.Length - 1) * pitch + M.S(68), width: right - left));
    }

    double TitleWidth(TalkPageReward reward, int left, int right) => Math.Min((right - left) / 2, Kit.Advance(Plain(reward.Title), M.S(StateSize)));

    void BuildItems(TalkPageReward reward, int y)
    {
        int slot = M.Foot, x = Side.Box.X + M.Gap;
        for (int i = 0; i < Stage.ItemCount; i++)
        {
            if (reward.Items[i] is not { } binding) continue;
            int at = i;
            var p = Kit.SlotAt("item " + i, i, new PhoneRect(x, y, slot, slot), () => ShowItem(at == item ? -1 : at), "items");
            (p.Binding, p.Chosen) = (binding, i == item);
            Side.Parts.Add(p);
            x += slot + M.Gap;
        }
    }

    /// <summary>Amounts in columns: how many rows and how large, from where on, about which line and how far from row to row.</summary>
    record struct Amounts(List<(TalkGain Gain, PhoneRun[] Runs, int At)> Lines, int Rows, int Size, int X, int Middle, int Step);

    List<(TalkGain Gain, PhoneRun[] Runs, int At)> AllAmounts() => Stage.Values.Select((v, i) => (v.Item1, RunsOf(v.Item1, v.Item2), i)).ToList();

    /// <summary>The amounts beside the items.</summary>
    Amounts Beside(TalkPageReward reward, int left, int right)
    {
        if (Stage.Values.Count == 0) return default;
        int g = M.Gap, slot = M.Foot, x = left, n = 0;
        for (int i = 0; i < Stage.ItemCount; i++) if (reward.Items[i] != null) n++;
        if (n > 0) x = Side.Box.X + 2 * g + n * (slot + g);
        var best = Arranged(AllAmounts(), right - x);
        if (best.Size < M.S(LeastSize))
        {
            // little room beside the items: the words go under their numbers
            var broken = new List<(TalkGain Gain, PhoneRun[] Runs, int At)>();
            foreach (var l in best.Lines)
            {
                broken.Add((l.Gain, l.Runs[..1], l.At));
                if (l.Runs.Length > 1) broken.Add((TalkGain.Exp, new[] { new PhoneRun(string.Concat(l.Runs[1..].Select(static r => r.Text)).Trim(), l.Runs[1].Color) }, l.At));
            }
            if (Arranged(broken, right - x) is var b && b.Size > best.Size) best = b;
        }
        return best with { X = x, Middle = FootTop - g - slot + slot / 2, Step = slot / best.Rows };
    }

    void BuildAmounts(Amounts a)
    {
        int n = a.Lines.Count, used = Math.Min(n, a.Rows), x = a.X;
        for (int from = 0; from < n; from += a.Rows)
        {
            int to = Math.Min(n, from + a.Rows);
            for (int i = from; i < to; i++)
                Amount(a.Lines[i], i > 0 && a.Lines[i - 1].At == a.Lines[i].At, a.Size, x, a.Middle + (used == 1 ? 0 : Rounded((i - from - (used - 1) / 2.0) * a.Step)));
            x += Rounded(Widest(a.Lines, from, to, a.Size)) + 2 * M.Gap;
        }
    }

    /// <summary>The rows in which the amounts are largest, each column as wide as it needs, and their size. With
    /// <paramref name="high"/> the rows have that height and may be a single one, else they have an item's.</summary>
    Amounts Arranged(List<(TalkGain Gain, PhoneRun[] Runs, int At)> lines, int room, int high = 0)
    {
        int n = lines.Count;
        var (rows, size) = (1, 0);
        foreach (var (r, most) in new[] { (1, 40), (2, NameSize), (3, 40), (4, 32) })
        {
            if (r == 1 && high == 0) continue;
            int s = M.S(most), columns = (n + r - 1) / r;
            for (; s > 8; s--)
            {
                double all = (columns - 1) * 2 * M.Gap;
                for (int c = 0; c < columns; c++) all += Widest(lines, c * r, Math.Min(n, (c + 1) * r), s);
                if (all <= room && (high == 0 || Kit.Font.Cap(s) + (r - 1) * PhoneKit.LinePitch(s) <= high)) break;
            }
            if (s > size) (rows, size) = (r, s);
            if (n <= r) break;
        }
        return new(lines, rows, size, 0, 0, 0);
    }

    /// <summary>The width the widest of these amounts takes.</summary>
    double Widest(List<(TalkGain Gain, PhoneRun[] Runs, int At)> lines, int from, int to, int size)
    {
        double most = 0;
        for (int i = from; i < to; i++)
        {
            double w = SignWidth(lines[i].Gain, size);
            foreach (var r in lines[i].Runs) w += Kit.Advance(r.Text, size);
            most = Math.Max(most, w);
        }
        return most;
    }

    /// <summary>The room an amount's sign takes before its number; 0 for one that is said in words.</summary>
    int SignWidth(TalkGain gain, int size) =>
        IconOf(gain) is { } icon && !Stage.Reward.ByMaid && Kit.Font.Shape(icon) is > 0 and var shape ? Rounded(size * shape) + M.Gap : 0;

    void Amount((TalkGain Gain, PhoneRun[] Runs, int At) line, bool under, int size, int x, int middle)
    {
        if (SignWidth(line.Gain, size) is > 0 and var sign)
        {
            var box = new PhoneRect(x, middle - size / 2, sign - M.Gap, size);
            var p = new PhonePart { Name = "sign " + line.At, Kind = PhoneKind.Picture, Box = box };
            p.Icons.Add(new PhoneIcon(IconOf(line.Gain), box));
            Side.Parts.Add(p);
            x += sign;
        }
        Line(Side.Parts, (under ? "unit " : "amount ") + line.At, line.Runs, size, x, middle);
    }

    /// <summary>A maid's two lines in the colours the original gives them.</summary>
    const uint MaidCloser = 0x7ef2ad, MaidMood = 0xff9cc8;

    /// <summary>An amount's number in white, or gold for money, and the words around it in green.</summary>
    PhoneRun[] RunsOf(TalkGain gain, string text)
    {
        text = Plain(text);
        uint number = gain is TalkGain.Meso or TalkGain.GuildFund ? 0xffe08a : PhoneKit.White;
        int a = 0, b = text.Length;
        while (a < b && !char.IsDigit(text[a])) a++;
        while (b > a && !char.IsDigit(text[b - 1])) b--;
        if (Stage.Reward.ByMaid) return new[] { new PhoneRun(text, gain == TalkGain.Exp ? MaidCloser : MaidMood) };
        if (a == b) return new[] { new PhoneRun(text, PhoneKit.White) };
        var runs = new List<PhoneRun>(3);
        if (a > 0) runs.Add(new(text[..a], PhoneKit.Good));
        runs.Add(new(text[a..b], number));
        if (b < text.Length) runs.Add(new(text[b..], PhoneKit.Good));
        return runs.ToArray();
    }

    // ---- the choices

    static uint ColorOf(TalkQuestState s) => s switch { TalkQuestState.Complete => PhoneKit.Good, TalkQuestState.Available => PhoneKit.Gold, _ => PhoneKit.Quiet };

    /// <summary>"Lv. 55 \u00b7 Complete" of the list's "Complete/Lv. 55".</summary>
    static string StateOf(TalkQuest q)
    {
        int slash = q.Words.IndexOf('/');
        return slash < 0 ? q.Words : q.Words[(slash + 1)..].Trim() + " \u00b7 " + q.Words[..slash].Trim();
    }

    void BuildCards()
    {
        int g = M.Gap;
        var list = Cards.List;
        var box = Cards.Box;
        list.View = box.Less(g);
        list.Rim = M.Rim;
        int w = (list.View.W - (CardColumns - 1) * g) / CardColumns, h = (list.View.H - (CardRows - 1) * g) / CardRows, icon = M.S(108);
        list.Row = h + g;
        for (int i = 0; i < Stage.Choices.Count; i++)
        {
            var c = Stage.Choices[i];
            int at = i;
            // the last card of a row ends where the area's content does
            int column = i % CardColumns, x = column * (w + g);
            var card = new PhoneRect(x, i / CardColumns * (h + g), column == CardColumns - 1 ? list.View.W - x : w, h);
            var p = new PhonePart { Name = "choice " + i, Kind = PhoneKind.Field, Look = PhoneLook.Cell, Box = card, Row = "choices " + i / CardColumns, Tap = () => { Click?.Invoke(); Pick(at); }, Chosen = keys && i == focus };
            int text = card.X + 2 * g;
            string sign = string.IsNullOrEmpty(c.Icon) ? null : TalkMovie + c.Icon;
            if (sign != null && Kit.Font.Shape(sign) is > 0 and var shape)
            {
                int iw = Rounded(icon * shape);
                p.Icons.Add(new PhoneIcon(sign, new PhoneRect(text, card.Y + (h - icon) / 2, iw, icon)));
                text += iw + 2 * g;
            }
            CardText(p, c, text, card.Right - 2 * g - text);
            list.Parts.Add(p);
        }
        int rows = (Stage.Choices.Count + CardColumns - 1) / CardColumns;
        list.Content = Math.Max(0, rows * (h + g) - g);
        list.Sized();
        list.Bar = list.Content > list.View.H ? new PhoneRect(box.Right - M.S(11), list.View.Y, M.S(6), list.View.H) : default;
    }

    void Pick(int at) { if (Stage.Ready && Stage.ButtonsShown) Picked?.Invoke(at); }

    void CardText(PhonePart p, TalkChoice c, int x, int width)
    {
        int state = c.Quest == null ? 0 : M.S(StateSize), room = p.Box.H - 2 * M.Gap - (state == 0 ? 0 : Rounded(state * 1.5)), size = M.Text(NameSize), least = M.S(26);
        string html = c.Quest?.Name ?? c.Text;
        List<PhoneRun[]> lines;
        string[] words = Plain(html).Split(' ');
        for (; ; size = Math.Max(least, size - 2))
        {
            lines = LinesOf(html, size, width);
            if (size == least || Kit.Font.Cap(size) + (lines.Count - 1) * PhoneKit.LinePitch(size) <= room && Whole(words, size, width)) break;
        }
        int pitch = PhoneKit.LinePitch(size), under = state == 0 ? 0 : Math.Max(M.S(70), Rounded(state * 1.6));
        double first = p.Box.Y + (p.Box.H - (lines.Count - 1) * pitch - under) / 2.0;
        for (int i = 0; i < lines.Count; i++) Add(p, lines[i], size, x, Rounded(first + i * pitch));
        p.Label = Plain(html);
        p.LabelSize = size;
        if (state > 0) p.Texts.Add(new PhoneText(Kit.Cut(StateOf(c.Quest), state, width), state, ColorOf(c.Quest.State), x, Rounded(first + (lines.Count - 1) * pitch + under)));
    }

    /// <summary>No word has to be broken: a single word wider than the card makes the text smaller first.</summary>
    bool Whole(string[] words, int size, int width)
    {
        foreach (string word in words) if (Kit.Advance(word, size) > width) return false;
        return true;
    }

    // ---- an item of the reward: its details take the words' place

    void ShowItem(int at)
    {
        if (at == item) return;
        sheet.Clear();
        var d = at < 0 ? null : TooltipOf?.Invoke(at);
        item = d == null ? -1 : at;
        if (d != null)
        {
            (sheet.Slot, sheet.Binding) = (at, Stage.Reward.Items[at]);
            ItemSheet.Fill(sheet, d, "", "");
        }
        Details.List.Scroll.Jump(0);
        Arrange();
    }

    void BuildDetails()
    {
        int g = M.Gap, head = M.S(DetailHead);
        var box = Details.Box;
        SheetHead(Details, sheet, new PhoneRect(box.X + g, box.Y + g, head, M.Foot));
        Details.Parts.Add(Kit.Button("back", new PhoneRect(box.X + g, FootTop, head, M.Foot), null, () => ShowItem(-1), icon: "back", iconHeight: M.S(56), row: "foot"));
        SheetLines(Details, sheet, new PhoneRect(box.X + g + head + 2 * g, box.Y + g, box.W - 4 * g - head, box.H - 2 * g));
    }

    // ---- texts

    static string Plain(string html) => HtmlText.Parse(html, literalNewLines: true).Text.Replace('\r', ' ').Replace('\n', ' ').Trim();

    /// <summary>The lines of a talk's text in a width, with its own breaks and colours.</summary>
    List<PhoneRun[]> LinesOf(string html, int size, double width)
    {
        var (text, formats) = HtmlText.Parse(html, literalNewLines: true, perChar: true);
        var lines = new List<PhoneRun[]>();
        var runs = new List<PhoneRun>();
        int from = 0;
        void End(int to)
        {
            if (to > from) runs.Add(new PhoneRun(text[from..to], (formats[from].Color ?? PhoneKit.White) & 0xffffff));
        }
        void Break()
        {
            int before = lines.Count;
            lines.AddRange(Kit.Wrap(runs, size, width));
            if (lines.Count == before) lines.Add(Array.Empty<PhoneRun>());
            runs.Clear();
        }
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is '\n' or '\r') { End(i); Break(); from = i + 1; }
            else if (i > from && formats[i].Color != formats[from].Color) { End(i); from = i; }
        }
        End(text.Length);
        Break();
        while (lines.Count > 1 && Blank(lines[^1])) lines.RemoveAt(lines.Count - 1);
        while (lines.Count > 1 && Blank(lines[0])) lines.RemoveAt(0);
        return lines;
    }

    static bool Blank(PhoneRun[] line) => Array.TrueForAll(line, static r => string.IsNullOrWhiteSpace(r.Text));

    /// <summary>One line in several colours as a part of its own.</summary>
    void Line(List<PhonePart> into, string name, PhoneRun[] runs, int size, int x, int middle)
    {
        if (Blank(runs)) return;
        var p = new PhonePart { Name = name, Kind = PhoneKind.Text, LabelSize = size };
        int end = Add(p, runs, size, x, middle), cap = (int)Math.Ceiling(Kit.Font.Cap(size));
        p.Label = string.Concat(runs.Select(static r => r.Text));
        p.Box = new PhoneRect(x, middle - cap / 2, Math.Max(1, end - x), cap);
        into.Add(p);
    }

    int Add(PhonePart p, PhoneRun[] runs, int size, int x, int middle)
    {
        double at = x, first = -1;      // where the pen is, and how far the line's first letter is from it
        foreach (var r in runs)
        {
            if (r.Text.Length == 0) continue;
            // a text is placed by its first letter: the space before that one is kept
            double ink = Kit.Font.Ink(r.Text, size).Left;
            if (first < 0) first = ink;
            p.Texts.Add(new PhoneText(r.Text, size, r.Color, Rounded(at + ink - first), middle));
            at += Kit.Advance(r.Text, size);
        }
        return (int)Math.Ceiling(at);
    }
}
