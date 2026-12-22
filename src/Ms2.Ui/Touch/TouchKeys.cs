namespace Ms2.Ui.Touch;

/// <summary>The keys the touch buttons hold down: one per source (a quick slot or a button), read with the keyboard's by the
/// client's held-key tests, so a held skill, jump or attack repeats as its key does. A tap holds its key through one whole frame
/// and one physics step, so every reader sees it once. No allocation.</summary>
public sealed class TouchKeys
{
    /// <summary>The sources: the quick slots first, then the <see cref="TouchButton"/>s.</summary>
    public const int Sources = TouchLayout.Slots + TouchLayout.Buttons;

    public static int SourceOf(TouchButton b) => TouchLayout.Slots + (int)b;

    readonly int[] keys = new int[Sources];
    readonly bool[] tap = new bool[Sources], seen = new bool[Sources];
    readonly ulong[] step = new ulong[Sources];
    int held;

    public bool Any => held != 0;

    /// <summary>The key <paramref name="source"/> holds, 0 for none.</summary>
    public int KeyOf(int source) => keys[source];

    public bool Down(int key)
    {
        if (held == 0 || key == 0) return false;
        foreach (int k in keys) if (k == key) return true;
        return false;
    }

    /// <summary>The source holds the key until <see cref="Release"/>.</summary>
    public void Press(int source, int key)
    {
        if (key == 0) return;
        if (keys[source] == 0) held++;
        keys[source] = key;
        tap[source] = false;
    }

    /// <summary>The source holds the key until <see cref="NextTapEnd"/> gives it back; <paramref name="physicsStep"/> is the
    /// number of the physics step now.</summary>
    public void Tap(int source, int key, ulong physicsStep)
    {
        if (key == 0) return;
        Press(source, key);
        tap[source] = true;
        seen[source] = false;
        step[source] = physicsStep;
    }

    /// <summary>The key the source held, 0 for none.</summary>
    public int Release(int source)
    {
        int k = keys[source];
        if (k != 0) held--;
        keys[source] = 0;
        tap[source] = false;
        return k;
    }

    /// <summary>Once a frame: the taps get older. Call before <see cref="NextTapEnd"/>.</summary>
    public void Frame()
    {
        if (held == 0) return;
        for (int i = 0; i < Sources; i++)
        {
            if (!tap[i]) continue;
            if (!seen[i]) { seen[i] = true; ended[i] = false; }
            else ended[i] = true;
        }
    }

    readonly bool[] ended = new bool[Sources];

    /// <summary>A tap that was held long enough goes up: its source and key. False when there is none (left).</summary>
    public bool NextTapEnd(ulong physicsStep, out int source, out int key)
    {
        source = key = 0;
        if (held == 0) return false;
        for (int i = 0; i < Sources; i++)
        {
            if (!tap[i] || !seen[i] || !ended[i] || physicsStep == step[i]) continue;
            source = i;
            key = Release(i);
            return true;
        }
        return false;
    }

    /// <summary>Every key goes up at once, taps too.</summary>
    public void Clear()
    {
        if (held == 0) return;
        for (int i = 0; i < Sources; i++) { keys[i] = 0; tap[i] = false; }
        held = 0;
    }
}
