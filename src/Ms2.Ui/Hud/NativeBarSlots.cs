namespace Ms2.Ui.Hud;

/// <summary>
/// The main bar's quick slots without their movie (ours): the keyboard's and the pad's arrangement, each a clip whose frames let the
/// rows come and go. Where a slot stands in a frame is read from the player's movie file (<see cref="PartTrack"/>); the slots
/// themselves know nothing of it (<see cref="NativeSlot.PlaceAt"/>).
/// What runs when is measured on the running movie: a folded row is gone at once, the lists come and go through their frames.
/// </summary>
public sealed class NativeBarSlots
{
    /// <summary>The quick slots: four rows of four, six in the skills' extra rows and three in the common one.</summary>
    public const int Count = 25, Main = 16, Common = 22;

    /// <summary>The clip the bar's lists are in, and each list's name in it and clip.</summary>
    public const string Body = "playerinfo_dialog_slot", KeyPart = "m_skillCommon", PadPart = "m_gamePadSkillCommon",
        KeyList = "playerinfo_list_attack", PadList = "playerinfo_list_attack_gamepad";
    const string KeyExtra = "playerinfo_skill_list_expansion", PadExtra = "playerinfo_skill_list_expansion_2", CommonExtra = "playerinfo_common_list_expansion";

    /// <summary>The frames of a list's stretches: the whole list comes and goes, or only the rows a mount leaves in use.</summary>
    readonly record struct Stretches((int From, int To) Show, (int From, int To) Hide, (int From, int To) ShowMount, (int From, int To) HideMount);
    static readonly Stretches KeyFrames = new((1, 15), (16, 29), (31, 45), (46, 59)), PadFrames = new((1, 28), (29, 42), (44, 58), (59, 72));

    /// <summary>The clip of each slot, by its number. The pad's groups of four go left, up, right, down.</summary>
    static readonly int[] KeyClips = { 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28 };
    static readonly int[] PadClips = { 33, 35, 34, 36, 29, 31, 30, 32, 41, 43, 42, 44, 37, 39, 38, 40, 45, 46, 50, 48, 49, 47, 26, 27, 28 };

    /// <summary>One arrangement: where each slot's group stands in every frame, and the slot in its group.</summary>
    sealed class Arrangement
    {
        public Stretches Frames;
        public readonly PartTrack[] Tracks = new PartTrack[Count];
        public readonly PartPlace[] Inner = new PartPlace[Count];
    }

    readonly Arrangement keys, pad;
    readonly Reel reel = new();
    Arrangement now;
    (int From, int To)? next;

    public NativeSlotRow Row { get; }
    public bool PadShown => now == pad;
    /// <summary>Only the rows a mount leaves in use are shown.</summary>
    public bool ForMount { get; private set; }
    /// <summary>The frame of the list shown.</summary>
    public int Frame => reel.Frame;
    public bool SkillsFolded { get; private set; }
    public bool CommonFolded { get; private set; }

    NativeBarSlots(NativeSlotRow row, Arrangement keys, Arrangement pad)
    {
        (Row, this.keys, this.pad) = (row, keys, pad);
        now = keys;
        Place();
    }

    /// <summary>Null when the player's file lacks one of the slots: the movie draws the bar then.</summary>
    public static NativeBarSlots Of(IPartPlaces places, NativeSlotRow row)
    {
        if (row.Slots.Count != Count) throw new ArgumentException("the main bar has " + Count + " slots", nameof(row));
        var keys = Read(places, KeyPart, KeyList, KeyExtra, KeyClips, KeyFrames);
        var pad = Read(places, PadPart, PadList, PadExtra, PadClips, PadFrames);
        return keys == null || pad == null ? null : new NativeBarSlots(row, keys, pad);
    }

    // both lists use one common row
    static Arrangement Read(IPartPlaces places, string part, string list, string extraList, int[] clips, Stretches frames)
    {
        if (places.At(Body, part, 0) is not { } body) return null;
        var skills = PartTrack.Of(places, list, "m_skillExpansion");
        var common = PartTrack.Of(places, list, "m_commonExpansion");
        var a = new Arrangement { Frames = frames };
        for (int i = 0; i < Count; i++)
        {
            var (track, inner) = i < Main ? (PartTrack.Of(places, list, Clip(clips[i])), new PartPlace(0, 0))
                : i < Common ? (skills, places.At(extraList, Clip(clips[i]), 0))
                : (common, places.At(CommonExtra, Clip(clips[i]), 0));
            if (track == null || inner is not { } at) return null;
            a.Tracks[i] = track.In(body);
            a.Inner[i] = at;
        }
        return a;
    }

    static string Clip(int id) => "__id" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_";

    /// <summary>The slots stand elsewhere, or other ones are shown.</summary>
    internal Action Placed;

    /// <summary>The bar comes in with the keyboard's or the pad's arrangement.</summary>
    public void Begin(bool asPad)
    {
        now = asPad ? pad : keys;
        Run(now.Frames.Show, null);
    }

    /// <summary>The arrangement takes the place of the one shown at once, goes out and comes in, also when it is the same one.</summary>
    public void Show(bool asPad)
    {
        now = asPad ? pad : keys;
        Run(now.Frames.Hide, ForMount ? now.Frames.ShowMount : now.Frames.Show);
    }

    /// <summary>The bar of a mounted character keeps the rows its mount's skills are in.</summary>
    public void SetForMount(bool on)
    {
        if (on == ForMount) return;
        ForMount = on;
        if (on) Run(now.Frames.Hide, now.Frames.ShowMount); else Run(now.Frames.HideMount, now.Frames.Show);
    }

    void Run((int From, int To) first, (int From, int To)? then)
    {
        reel.Play(first.From, first.To);
        next = then;
        Place();
    }

    public void Fold(bool skills, bool common)
    {
        if (skills == SkillsFolded && common == CommonFolded) return;
        (SkillsFolded, CommonFolded) = (skills, common);
        Place();
    }

    public void Step(double ms) => Step(ms, ms);

    /// <summary>Lets <paramref name="ms"/> pass for the lists and the slots in them, and <paramref name="passed"/> for the cooldowns.</summary>
    public void Step(double ms, double passed)
    {
        if (!reel.Moving && next is { } n) Run(n, null);
        else if (reel.Step(ms)) Place();
        Row.Step(ms, passed);
    }

    void Place()
    {
        for (int i = 0; i < Count; i++)
        {
            var p = now.Tracks[i][reel.Frame].Then(now.Inner[i]);
            bool folded = i >= Common ? CommonFolded : i >= Main && SkillsFolded;
            Row.Slots[i].PlaceAt(p.X, p.Y, p.ScaleX, !folded, p.Alpha);
        }
        Placed?.Invoke();
    }
}
