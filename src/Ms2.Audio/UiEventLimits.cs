namespace Ms2.Audio;

/// <summary>
/// The session's one pool of event instances and voices (the client has one FMOD event system: its event records' "Max
/// playbacks" +0x2c and "Max playbacks behavior" +0x78, and its 100 channels, are shared by the system sounds and the field's
/// effect sounds). Every sound of either path, a character voice line of a system sound included, takes an instance of its
/// event first, as the client's effect does when it is made (CEffectService::PlaySystemSound, FUN_1411a5110). With the
/// event's instances all still sounding its behavior steals the oldest, newest or quietest of them across both paths, or
/// fails the new sound; the voice events (PC_*) have one instance and just fail, so a voice line is dropped while the one
/// before it still plays instead of overlapping it. With every voice taken the least important sound's gives way; at most
/// half the voices loop.
/// The sound's owner (a UI player, the field's 3D voice) binds what stops it per slot; a steal, a due doNotStop stop or a
/// release invokes the owner's own stop, so the victim is stopped by whoever made it. One clock (<see cref="EffectVoiceSlots"/>'s
/// seconds, the caller's own) orders both paths. No allocation after the constructor.
/// </summary>
public sealed class UiEventLimits
{
    readonly EffectVoiceSlots slots = new(EffectVoiceSlots.ClientChannels, EffectVoiceSlots.ClientChannels / 2);
    readonly Action[] stops = new Action[EffectVoiceSlots.ClientChannels];

    /// <summary>Seconds a sound's instance is kept past the sound's length when its end never reaches <see cref="Release"/>.</summary>
    public const double Backstop = EffectVoiceSlots.DoNotStopSeconds;

    /// <summary>Sounds the event limits dropped.</summary>
    public int Failed { get; private set; }

    /// <summary>The ticket of a new sound of <paramref name="ev"/> (the event's FEV record, null for a sound with no event) at
    /// <paramref name="now"/> seconds, ending at <paramref name="end"/> (a looping sound has none), with <paramref name="audibility"/>
    /// its volume at the listener; 0 when the limit fails it. <paramref name="stolen"/> is set when it took a sounding sound's
    /// place: that sound's owner has been stopped here. The owner of the new sound binds its stop with <see cref="Bind"/> and
    /// frees the instance with <see cref="Release"/> when the sound really ends.</summary>
    public int Start(FevEvent ev, float audibility, double now, double end, bool loops, out bool stolen)
    {
        int ticket = slots.Start(ev, ev?.MaxPlaybacks ?? 0, ev?.MaxPlaybacksBehavior ?? 0, ev?.Priority ?? 0, audibility, now, end, out stolen, loops);
        if (ticket == 0) { Failed++; return 0; }
        int slot = slots.SlotOf(ticket);
        // NOTE: the steal stops the older sound at once with no fade-out; FMOD's steal oldest fades it out by the event's own
        // fade-out time. Only 32 events steal (24 with 1 instance, 7 with 5, 1 with 10) and none is a voice line, so it stays.
        var stop = stops[slot];
        stops[slot] = null;
        if (stolen) stop?.Invoke();
        return ticket;
    }

    /// <summary><see cref="Start"/> of a UI sound that lasts <paramref name="seconds"/> (its own end, a stop or a newer sound
    /// taking its player, frees the instance first; the length only backs that up).</summary>
    public int Admit(FevEvent ev, float volume, double seconds, bool loops, double now) =>
        Start(ev, volume, now, now + seconds, loops, out _);

    /// <summary>What stops the sound of <paramref name="ticket"/> when a newer sound steals its place or its doNotStop stop is due.</summary>
    public void Bind(int ticket, Action stop)
    {
        int slot = slots.SlotOf(ticket);
        if (slot >= 0) stops[slot] = stop;
    }

    /// <summary>The sound of <paramref name="ticket"/> is stopped (or never started): its event instance is free again.</summary>
    public void Release(int ticket)
    {
        int slot = slots.SlotOf(ticket);
        if (slot >= 0) Free(slot);
    }

    /// <summary>The slot's sound ended or was stopped by its owner: its instance and its stop go, the stop is not invoked.</summary>
    public void Free(int slot)
    {
        slots.Free(slot);
        stops[slot] = null;
    }

    /// <summary>The effect's stop of <paramref name="ticket"/> (<see cref="EffectVoiceSlots.Stop"/>): the slot to stop now, else
    /// -1. The slot is free and its owner's bound stop has been invoked (once), whichever audio node the caller is: a
    /// doNotStop stop stays bound and <see cref="StopDue"/> invokes it.</summary>
    public int Stop(int ticket, bool doNotStop, double now)
    {
        int slot = slots.Stop(ticket, doNotStop, now);
        if (slot >= 0)
        {
            var stop = stops[slot];
            stops[slot] = null;
            stop?.Invoke();
        }
        return slot;
    }

    /// <summary>Stops the sounds whose doNotStop stop is due at <paramref name="now"/> through their owners' stops.</summary>
    public void StopDue(double now)
    {
        if (slots.Pending == 0) return;
        for (int due; (due = slots.NextDue(now)) >= 0;)
        {
            var stop = stops[due];
            stops[due] = null;
            stop?.Invoke();
        }
    }

    /// <summary>The slot a ticket still holds, else -1: the index both paths share.</summary>
    public int SlotOf(int ticket) => slots.SlotOf(ticket);

    /// <summary>The sound of <paramref name="ticket"/> still holds its event instance at <paramref name="now"/>.</summary>
    public bool Sounding(int ticket, double now)
    {
        int slot = slots.SlotOf(ticket);
        return slot >= 0 && slots.Sounding(slot, now);
    }

    /// <summary>The instances of <paramref name="ev"/> sounding at <paramref name="now"/>.</summary>
    public int SoundingOf(FevEvent ev, double now) => slots.SoundingOf(ev, now);

    /// <summary>The voices sounding at <paramref name="now"/>.</summary>
    public int SoundingCount(double now) => slots.SoundingCount(now);

    /// <summary>Whether <paramref name="slot"/> holds a looping sound.</summary>
    public bool Loops(int slot) => slots.Loops(slot);

    /// <summary>The voices a looping sound holds now.</summary>
    public int Looping => slots.Looping;

    /// <summary>The voices looping sounds may hold.</summary>
    public int MaxLooping => slots.MaxLooping;

    /// <summary>Voices with a doNotStop stop pending.</summary>
    public int Pending => slots.Pending;
}
