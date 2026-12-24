using System.Globalization;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// The Mushking Royale skins one player of a global session wears (its CSyncValueMap) with the length of its tail (CPcTailCount).
/// The values come with its FieldAddUser and SyncValue: 0 the tail effect's id, 1 the item shown for the mount
/// <see cref="RideItem"/>, 2 the item shown for the glider <see cref="GliderItem"/>. A Korean session has none, so every item is shown
/// and saved as itself.
/// </summary>
public sealed class SurvivalSkins
{
    public const int Tail = 0, Ride = 1, Glider = 2;
    /// <summary>The survival fields' own mount and glider items, the ones a skin stands in for.</summary>
    public const int RideItem = 50600212, GliderItem = 40400067;
    /// <summary>The npc a player hangs on to over the survival fields.</summary>
    public const int GliderNpc = 11400002;
    /// <summary>The tail a player has without a skin (the client constant TailEffectDefaultID).</summary>
    public const int DefaultTail = 101;

    readonly Dictionary<int, string> values = new();

    /// <summary>The number of links of the player's tail.</summary>
    public int TailCount;

    /// <summary>The player's FieldAddUser: a new player with these values.</summary>
    public void Apply(FieldAddUser u)
    {
        values.Clear();
        foreach (var (kind, value) in u.SurvivalSkins) values[kind] = value;
        TailCount = u.TailParts;
        TailId = DefaultTail;
        TailSkin++;
        ApplyTail();
    }

    /// <summary>SyncValue: mode 0 sets one value, mode 1 replaces them all. Whether a mount or glider value came, which fills the own
    /// quick slots again (PC::ApplySkin, @gms 0x140ba8f50; mode 1 applies every kind).</summary>
    public bool Apply(SyncValueMessage m)
    {
        if (m.Mode > 1) return false;
        if (m.Mode == 1) values.Clear();
        foreach (var (kind, value) in m.Values) values[kind] = value;
        if (m.Mode == 1 || m.Values[0].Kind == Tail) ApplyTail();
        return m.Mode == 1 || m.Values[0].Kind is Ride or Glider;
    }

    /// <summary>PC::ApplySkin of the tail: a value is given to the tail, without one the tail keeps the row it has.</summary>
    void ApplyTail()
    {
        if (!Get(Tail, out int id)) return;
        TailId = id;
        TailSkin++;
    }

    /// <summary>Whether letting go of the held npc uses the glider item first, the jump only when it is not used: the action key's
    /// (HoldAction, @gms actionkeyobject.cpp:2389-2399) in every field, the hold state's own exits, the jump key and a lost
    /// carrier (<paramref name="ownExit"/>, StateHold::ChangeState, @gms stateholddata.cpp:470-495), on the survival fields.</summary>
    public static bool LetGoGlides(bool global, int npcId, bool ownExit, int survivalKind) =>
        global && npcId == GliderNpc && (!ownExit || survivalKind != SurvivalFieldRules.None);

    public void Clear() { values.Clear(); TailCount = 0; TailId = DefaultTail; TailSkin++; }

    /// <summary>A kind's number; false without the value.</summary>
    bool Get(int kind, out int id)
    {
        id = 0;
        return values.TryGetValue(kind, out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
    }

    /// <summary>The row the player's tail was given last.</summary>
    public int TailId { get; private set; } = DefaultTail;
    /// <summary>Goes up each time the tail is given a row, the same one too: its links are made again then.</summary>
    public int TailSkin { get; private set; }

    /// <summary>CKeyTable @0x14142f870: the item a quick slot shows for a set's or a saved item.</summary>
    public int Shown(int item) => item == GliderItem && Get(Glider, out int g) ? g : item == RideItem && Get(Ride, out int r) ? r : item;

    /// <summary>CKeyTable @0x14142f830: the item saved for a slot's one: the default item, not its skin.</summary>
    public int Saved(int item) => Get(Glider, out int g) && item == g ? GliderItem : Get(Ride, out int r) && item == r ? RideItem : item;
}
