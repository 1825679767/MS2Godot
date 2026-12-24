namespace Ms2.Audio;

/// <summary>What one play of an event takes: a wave of its definition (-1: a silence was picked, or there is nothing to
/// play) with the definition's volume and playback rate, each with its random part.</summary>
public readonly record struct SoundPick(int Wave, float Volume, float Rate)
{
    public static readonly SoundPick Nothing = new(-1, 0, 1);
    public bool Plays => Wave >= 0;
}

/// <summary>
/// The entry of a sound definition a play takes, as FMOD's event system chooses it (fmod_event64 0x1800463d0, whose picks
/// from the client's own project match these rules). The last pick is the definition's, shared by all its events. No
/// allocation, apart from a shuffled definition's order at its first play.
/// </summary>
static class SoundPicker
{
    /// <summary>The index in <see cref="SoundDef.Entries"/> of the next play, a silence among them; -1 with no entries.</summary>
    public static int Next(SoundDef def, Random rng)
    {
        int n = def.Entries.Length;
        if (n <= 1) return n - 1;
        int mode = def.Properties.PlayMode;
        int at = (mode & SoundProperties.OrderMask) switch
        {
            SoundProperties.OrderShuffled => Shuffled(def, rng),
            // each play is a new event: in order it begins again at the first entry, unless the definition keeps its position
            SoundProperties.OrderSequential => (mode & SoundProperties.KeepsPosition) != 0 ? (def.LastPick + 1) % n : 0,
            SoundProperties.OrderProgrammer => 0,
            _ => ByWeight(def, mode, rng),
        };
        def.LastPick = at;
        return at;
    }

    /// <summary>FMOD's rand() gives 0..32767 and takes it modulo the weights' sum, so with a sum of 10000 the first 2768 of it
    /// come up 4 times in 32768 and the others 3 times: a silence of 7000 after waves of 3000 is picked 64 times in 100, not 70.</summary>
    const int RandRange = 32768;

    static int ByWeight(SoundDef def, int mode, Random rng)
    {
        var entries = def.Entries;
        int n = entries.Length, total = 0, last = def.LastPick;
        for (int i = 0; i < n; i++) total += entries[i].Weight;
        if (total <= 0) return 0;
        int r = rng.Next(RandRange) % total, at = 0;
        while (at < n - 1 && (r -= entries[at].Weight) >= 0) at++;
        // the wave played last gives its turn to the entry after it, a silence too
        if ((mode & SoundProperties.WaveMayRepeat) == 0 && at == last && !entries[at].IsSilence) return (at + 1) % n;
        // a silence after a silence gives its turn to the next sound
        if ((mode & SoundProperties.SilenceMayRepeat) == 0 && entries[at].IsSilence && last >= 0 && entries[last].IsSilence)
            for (int k = 1; k < n; k++)
                if (!entries[(at + k) % n].IsSilence) return (at + k) % n;
        return at;
    }

    /// <summary>Every entry once in a random order, then a new order that does not begin with the entry just played. The first
    /// play takes the first order's second entry (fmod_event64 steps the position before it reads it). FMOD keeps an order per
    /// event instance; the shuffled definitions of both data sets belong to one event with one instance each.</summary>
    static int Shuffled(SoundDef def, Random rng)
    {
        lock (def)
        {
            int n = def.Entries.Length;
            if (def.Order == null)
            {
                def.Order = new int[n];
                for (int i = 0; i < n; i++) def.Order[i] = i;
                Shuffle(def.Order, rng);
            }
            if (++def.Position >= n)
            {
                def.Position = 0;
                Shuffle(def.Order, rng);
            }
            return def.Order[def.Position];
        }
    }

    /// <summary>A new order, whose first entry is not the old order's last (fmod_event64 0x1800332e0).</summary>
    static void Shuffle(int[] order, Random rng)
    {
        int n = order.Length, last = order[n - 1];
        for (int i = 0; i < n; i++)
        {
            int k = i + rng.Next(n - i);
            (order[i], order[k]) = (order[k], order[i]);
        }
        if (order[0] != last) return;
        int other = 1 + rng.Next(n - 1);
        (order[0], order[other]) = (order[other], order[0]);
    }
}
