namespace Ms2.Ui.Hud;

/// <summary>
/// The pictures around the quick slots in the gamepad's arrangement of the main bar without its movie (ours): the keys' and sticks'
/// pictures over the slots, and for each of the three modifier keys its caption, the ground behind its slots and the names of its
/// skills while it is held. They take no mouse. What lies under the slots and what lies over them are drawn apart.
/// </summary>
public sealed class NativePad
{
    [Flags]
    public enum Marks { Places = 1, Chosen = 2, Captions = 4, Keys = 8, Names = 16, NamesMove = 32, All = 63 }

    /// <summary>One of the two layers.</summary>
    public sealed class Side(Marks of) : IDrawn
    {
        readonly Marks all = of;
        Marks marks = of;
        public Action Changed { get; set; }
        public bool Dirty { get; private set; }

        internal void Mark(Marks what)
        {
            what &= all;
            if (what == 0) return;
            marks |= what;
            if (Dirty) return;
            Dirty = true;
            Changed?.Invoke();
        }

        public void MarkAll() => Mark(Marks.All);
        public void Drawn() => Dirty = false;

        /// <summary>What changed since the last call.</summary>
        public Marks TakeMarks()
        {
            var m = marks;
            marks = 0;
            return m;
        }
    }

    public const int Modifiers = 3;
    /// <summary>The frame a modifier's ground is gone in, and the frames it comes and goes in.</summary>
    const int GroundGone = 38, GroundIn = 0, GroundOut = 24, GroundFrames = 14;
    /// <summary>The frame the keys and the sticks stand still in after they came in.</summary>
    const int KeysStand = 12;
    /// <summary>The frames the skills' names come in with.</summary>
    const int NamesIn = 0, NamesStand = 51;

    readonly NativeBarSlots slots;
    readonly Reel keys = new();
    // the letters and the signs each come in when they are first seen
    readonly Reel[] kinds = [new(), new()];
    readonly bool[] kindCame = new bool[2];
    readonly Reel[] grounds = [new(GroundGone), new(GroundGone), new(GroundGone)], names = [new(), new(), new()];
    readonly bool[] held = new bool[Modifiers], named = new bool[Modifiers];
    bool came;

    public Side Under { get; } = new(Marks.Places | Marks.Chosen | Marks.Captions);
    public Side Over { get; } = new(Marks.Places | Marks.Keys | Marks.Names | Marks.NamesMove);

    /// <summary>The pad's arrangement is shown, and its frame.</summary>
    public bool Shown => slots.PadShown;
    public int Frame => slots.Frame;

    /// <summary>The keys are those of the pad with letters, else those of the pad with signs.</summary>
    public bool Letters { get; private set; } = true;
    /// <summary>The frame of the sticks and of the keys that are there with either kind.</summary>
    public int KeysFrame => keys.Frame;
    /// <summary>The frame of the keys of one kind.</summary>
    public int KindFrame(bool letters) => kinds[letters ? 1 : 0].Frame;
    public string[] Captions { get; } = ["", "", ""];
    /// <summary>The names of the eight skills of the modifier key that was held last.</summary>
    public IReadOnlyList<string> Names { get; private set; } = Array.Empty<string>();

    /// <summary>The frame of the ground behind modifier <paramref name="i"/>'s slots.</summary>
    public int GroundFrame(int i) => grounds[i].Frame;
    /// <summary>Whether the names of modifier <paramref name="i"/>'s skills are shown, and their frame.</summary>
    public bool NamesShown(int i) => named[i];
    public int NamesFrame(int i) => names[i].Frame;

    public NativePad(NativeBarSlots slots)
    {
        this.slots = slots;
        slots.Placed += Place;
        Place();
    }

    void Place()
    {
        ComeIn();
        Under.Mark(Marks.Places);
        Over.Mark(Marks.Places);
    }

    void ComeIn()
    {
        if (!Shown) return;
        if (!came)
        {
            came = true;
            keys.Play(0, KeysStand);
            Over.Mark(Marks.Keys);
        }
        int kind = Letters ? 1 : 0;
        if (kindCame[kind]) return;
        kindCame[kind] = true;
        kinds[kind].Play(0, KeysStand);
        Over.Mark(Marks.Keys);
    }

    /// <summary>The keys of the pad in use. The movie takes them only when the keyboard's arrangement was shown before, so another pad
    /// plugged in keeps the first one's keys there; here they change at once.</summary>
    internal void SetKind(bool letters)
    {
        if (letters == Letters) return;
        Letters = letters;
        ComeIn();
        Over.Mark(Marks.Keys);
    }

    internal void SetCaptions(string first, string second, string third)
    {
        (Captions[0], Captions[1], Captions[2]) = (first ?? "", second ?? "", third ?? "");
        Under.Mark(Marks.Captions);
    }

    /// <summary>Modifier <paramref name="i"/> goes down or up.</summary>
    internal void Hold(int i, bool down, bool showNames, IReadOnlyList<string> of)
    {
        if (i < 0 || i >= Modifiers) return;
        if (down != held[i])
        {
            held[i] = down;
            int from = down ? GroundIn : GroundOut;
            grounds[i].Play(from, from + GroundFrames - 1);
            Under.Mark(Marks.Chosen);
        }
        named[i] = down && showNames;
        if (named[i])
        {
            Names = of;
            names[i].Play(NamesIn, NamesStand);
        }
        Over.Mark(Marks.Names | Marks.NamesMove);
    }

    public void Step(double ms)
    {
        if (keys.Step(ms) | kinds[0].Step(ms) | kinds[1].Step(ms)) Over.Mark(Marks.Keys);
        for (int i = 0; i < Modifiers; i++)
        {
            if (grounds[i].Step(ms)) Under.Mark(Marks.Chosen);
            if (names[i].Step(ms) && named[i]) Over.Mark(Marks.NamesMove);
        }
    }
}
