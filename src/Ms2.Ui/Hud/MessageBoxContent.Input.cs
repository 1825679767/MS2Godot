using System.Globalization;

namespace Ms2.Ui.Hud;

// What the player types into a box: names and numbers, the money of a trade, how many of an item.
public sealed partial class MessageBoxContent
{
    public const int Input = 5, InputReset = 6, InputMoney = 7, InputFund = 8, InputError = 0xa, InputRoom = 0xc, InputItem = 0xd, InputChecked = 0xe;
    /// <summary>The most characters of a box that names no limit (measured on the movie).</summary>
    const int UsualMost = 15;
    const string Digits = "0-9", DigitGroups = "0-9,";

    /// <summary>A type with a line of text entry that this content knows.</summary>
    public static bool Asks(int type) => type is Input or InputMoney or InputFund or InputError or InputRoom or InputItem or InputChecked;

    public enum EntryKind { Text, Number, Money, Amount }

    /// <summary>A line of text entry.</summary>
    public sealed class Entry
    {
        public EntryKind Kind;
        public int MaxChars = UsualMost;
        public string Restrict;
        /// <summary>Where the text stands: 0 left, 0.5 in the middle, 1 right.</summary>
        public double Align;
        public string Text = "";
    }

    public List<Entry> Entries { get; } = new();
    /// <summary>Why the text was refused, until the player changes it.</summary>
    public string Error { get; private set; } = "";
    /// <summary>An entry has another text, by something other than typing.</summary>
    public Action<int> EntrySet;

    static string Said(long n) => n.ToString(CultureInfo.InvariantCulture);
    static bool Read(string text, out long n) => long.TryParse(text.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out n);
    static string Grouped(string text) => Read(text, out long n) ? Whole(n) : "";

    void OpenEntries()
    {
        if (Counts)
        {
            Entries.Add(new() { Kind = EntryKind.Amount, MaxChars = Said((long)Most).Length, Restrict = Digits, Text = Said((long)Amount), Align = 1 });
            return;
        }
        if (!Asks(Type)) return;
        if (Type == InputRoom)
        {
            foreach (int most in new[] { 3, 4 }) Entries.Add(new() { MaxChars = most, Restrict = Digits, Align = 0.5 });
            return;
        }
        int max = (int)Number("inputMaxChars");
        if (max <= 0) max = UsualMost;
        string start = fields.GetValueOrDefault("inputDefault") as string ?? "", kind = fields.GetValueOrDefault("textType") as string;
        if (Type == InputFund)
        {
            for (int i = 0; i < 2; i++) Entries.Add(new() { Kind = EntryKind.Money, MaxChars = max, Restrict = DigitGroups, Align = 1, Text = "0" });
            return;
        }
        if (Type == InputMoney) Entries.Add(new() { Kind = EntryKind.Money, MaxChars = max, Restrict = DigitGroups, Align = 1, Text = Grouped(start) is { Length: > 0 } g ? g : "0" });
        else Entries.Add(new() { Kind = kind == "number" ? EntryKind.Number : EntryKind.Text, MaxChars = max, Restrict = kind is "number" or "numberText" ? Digits : null, Text = start });
    }

    /// <summary>The player typed: gives what the line shows now, and whether all of it is selected.</summary>
    public (string Text, bool All) Typed(int at, string text)
    {
        if (!Open || (uint)at >= (uint)Entries.Count) return (text, false);
        var e = Entries[at];
        string had = e.Text;
        bool refused = Error.Length > 0;
        Error = "";
        if (e.Kind == EntryKind.Amount)
        {
            bool none = !Read(text, out long n) || n < 1;
            n = Math.Clamp(n, 1, Math.Max(1, (long)Most));
            SetAmount((int)n);
            return (e.Text = Said(n), none);
        }
        if (e.Kind == EntryKind.Money && text.Length > 0)
        {
            text = Grouped(text);
            if (text.Length == 0 || text.Length > e.MaxChars) text = had;
        }
        e.Text = text;
        if (refused || CountsLetters && text.Length != had.Length) Changed?.Invoke();
        return (text, false);
    }

    /// <summary>The line is a number, which the pad's left and right change.</summary>
    public bool IsNumber(int at) => Open && (uint)at < (uint)Entries.Count && Entries[at].Kind != EntryKind.Text;

    /// <summary>One more or less, for the pad's left and right. A count begins as all there is, so it does not go above that; money goes
    /// by its first digit, in thousands at the least. The box's caller refuses too much, as it does what is typed.</summary>
    public void StepBy(int at, int by)
    {
        if (!IsNumber(at)) return;
        var e = Entries[at];
        if (e.Kind == EntryKind.Amount) SetAmount(Amount + by);
        else
        {
            if (!Read(e.Text, out long n)) n = 0;
            if (e.Kind == EntryKind.Number)
            {
                long most = Read(fields.GetValueOrDefault("inputDefault") as string ?? "", out long all) && all > 0 ? all : long.MaxValue;
                n = Math.Clamp(n + by, 1, most);
            }
            else n = NextMoney(n, by);
            string text = e.Kind == EntryKind.Money ? Grouped(Said(n)) : Said(n);
            if (text.Length <= e.MaxChars) e.Text = Typed(at, text).Text;
        }
        EntrySet?.Invoke(at);
    }

    /// <summary>The next amount with one digit and zeros: 9,000, 10,000, 20,000.</summary>
    internal static long NextMoney(long n, int by)
    {
        long from = by > 0 ? n : n - 1, step = 1000;
        while (from / step >= 10) step *= 10;
        return by > 0 ? (n / step + 1) * step : n <= 0 ? 0 : from / step * step;
    }

    /// <summary>The text of a line by the box's caller.</summary>
    public void Put(int at, string text)
    {
        if ((uint)at < (uint)Entries.Count) Entries[at].Text = text ?? "";
    }

    public void SetError(string text)
    {
        text = L(text) ?? "";
        if (Type != InputError || text == Error) return;
        Error = text;
        Changed?.Invoke();
    }

    /// <summary>The message says how many characters of how many are typed.</summary>
    bool CountsLetters => Entries.Count == 1 && Asks(Type) && Number("inputTextShowLimit") != 0;
    string Counted(string message)
    {
        if (!CountsLetters) return message;
        return $"{message} ({Field("maxLineMsg")} {Said((long)Entries[0].Text.Length)} / {Said((long)Entries[0].MaxChars)}{Field("textCountMsg")})";
    }

    /// <summary>What was typed, as the answer carries it.</summary>
    string EntriesSaid => string.Join(",", Entries.ConvertAll(static e => e.Kind is EntryKind.Number or EntryKind.Money ? Said(Read(e.Text, out long n) ? n : 0) : e.Text));
}
