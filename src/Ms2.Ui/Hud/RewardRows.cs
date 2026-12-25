using System.Globalization;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>What a line of a reward list counts, in the order the lines stand.</summary>
public enum RewardKind { Exp, Meso, Karma, Lu, GuildExp, GuildFund, Fame }

/// <summary>A line of a reward list: its kind, its text in the player's language, and where it begins under the list's top.</summary>
public readonly record struct RewardLine(RewardKind Kind, string Text, double Y, double Height);

/// <summary>
/// The rewards of a quest as a list: a line for each kind of experience, money and points, then the items as slots. It holds what
/// is given and where it stands from the list's corner; it knows no window and draws nothing. The sizes are the quest journal's
/// own and may be set for another layout.
/// </summary>
public sealed class RewardRows
{
    /// <summary>The height of a line, and of one of the two old currencies', whose picture is smaller; the room between two lines.</summary>
    public double LineHeight = 26, CoinHeight = 24.1, Gap = 5;
    /// <summary>An item slot, and from one to the next. A row holds as many as <see cref="Width"/> has room for, further ones
    /// stand in a new row.</summary>
    public double SlotSize = 60, SlotStep = 66;
    public double Width = 327;

    readonly List<RewardLine> lines = new(7);
    readonly List<string> slots = new(4);
    double linesEnd;

    public IReadOnlyList<RewardLine> Lines => lines;
    /// <summary>The bindings of the item slots.</summary>
    public IReadOnlyList<string> Slots => slots;
    public bool Empty => lines.Count == 0 && slots.Count == 0;

    public void Clear() { lines.Clear(); slots.Clear(); linesEnd = 0; }

    /// <summary>Adds a line; nothing for an amount of 0. The text of the points carries its colour, which the painter
    /// has itself. <paramref name="note"/> stands behind the text (the share of a level).</summary>
    public void Add(RewardKind kind, long amount, Func<string, string> translate, string note = null)
    {
        if (amount <= 0) return;
        string number = amount.ToString("N0", CultureInfo.InvariantCulture);
        string text = kind switch
        {
            RewardKind.Exp => ClientFormat.Format(translate("$s_quest_info_exp"), number),
            RewardKind.GuildExp => ClientFormat.Format(translate("$s_quest_info_guild_exp"), number),
            RewardKind.Fame => Ms2.Formats.World.ReservedWords.StripTags(ClientFormat.Format(translate("s_alliance_quest_reward_fame_point"), amount)),
            _ => number,
        };
        if (!string.IsNullOrEmpty(note)) text += " " + note;
        double height = kind is RewardKind.Karma or RewardKind.Lu ? CoinHeight : LineHeight;
        lines.Add(new(kind, text, linesEnd, height));
        linesEnd += height + Gap;
    }

    public void AddSlot(string binding) { if (!string.IsNullOrEmpty(binding)) slots.Add(binding); }

    /// <summary>Takes the "reward" object of a quest's detail (<see cref="QuestDetail"/>).</summary>
    public void Read(QuestInfoObject reward, Func<string, string> translate)
    {
        Clear();
        if (reward == null) return;
        Add(RewardKind.Exp, Number(reward["exp"]), translate, reward["expRate"] as string);
        Add(RewardKind.Meso, Number(reward["meso"]), translate);
        Add(RewardKind.Karma, Number(reward["karma"]), translate);
        Add(RewardKind.Lu, Number(reward["lu"]), translate);
        Add(RewardKind.GuildExp, Number(reward["guildExp"]), translate);
        Add(RewardKind.GuildFund, Number(reward["guildFund"]), translate);
        Add(RewardKind.Fame, Number(reward["famePoint"]), translate);
        if (reward["items"] is IReadOnlyList<object> items) foreach (var item in items) AddSlot(item as string);
    }

    static long Number(object v) => v switch
    {
        null => 0,
        string s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : 0,
        _ => Convert.ToInt64(v, CultureInfo.InvariantCulture),
    };

    int PerRow => Math.Max(1, (int)((Width + SlotStep - SlotSize) / SlotStep));

    /// <summary>The height of the whole list.</summary>
    public double Height => slots.Count > 0 ? linesEnd + (slots.Count - 1) / PerRow * SlotStep + SlotSize : Math.Max(0, linesEnd - Gap);

    /// <summary>A slot's corner from the list's.</summary>
    public (double X, double Y) SlotPlace(int slot) => (slot % PerRow * SlotStep, linesEnd + slot / PerRow * SlotStep);

    /// <summary>The slot at a place from the list's corner, -1 for none.</summary>
    public int SlotAt(double x, double y)
    {
        if (x < 0 || y < linesEnd) return -1;
        int column = (int)(x / SlotStep), row = (int)((y - linesEnd) / SlotStep), slot = row * PerRow + column;
        return column < PerRow && slot < slots.Count && x - column * SlotStep < SlotSize && y - linesEnd - row * SlotStep < SlotSize ? slot : -1;
    }
}
