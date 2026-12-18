namespace Ms2.Audio;

/// <summary>
/// The FMOD event limits of the UI sounds (event record "Max playbacks" +0x2c and "Max playbacks behavior" +0x78): every UI sound,
/// a character voice line of a system sound included, takes an instance of its event first, as the client's effect does when it is
/// made (CEffectService::PlaySystemSound, FUN_1411a5110). With the event's instances all still sounding its behavior steals one or
/// fails the new sound; the voice events (PC_*) have one instance and just fail, so a voice line is dropped while the one before
/// it still plays instead of overlapping it. One accountant for every UI sound; the sound's owner binds what stops it.
/// </summary>
public sealed class UiEventLimits
{
    readonly EffectVoiceSlots slots = new(EffectVoiceSlots.ClientChannels);
    readonly Action[] stops = new Action[EffectVoiceSlots.ClientChannels];

    /// <summary>Seconds a sound's instance is kept past the sound's length when its end never reaches <see cref="Release"/>.</summary>
    public const double Backstop = EffectVoiceSlots.DoNotStopSeconds;

    /// <summary>Sounds the event limits dropped.</summary>
    public int Failed { get; private set; }

    /// <summary>The instances of an event the field's effect sounds hold now (the client has one event system: its max playbacks
    /// count a system sound's and an effect's instances together). Set by the field's audio while it is open.</summary>
    public Func<FevEvent, int> Peer;

    /// <summary>The ticket of a new sound of <paramref name="ev"/> (the event's FEV record, null for a sound with no event) at
    /// <paramref name="now"/> seconds, or 0 when the limit fails it. The sound holds its instance for <paramref name="seconds"/>
    /// or until <see cref="Release"/> (the owner calls it when the sound really ends or is stopped; a looping one holds it until then). A sound it steals from is stopped here.</summary>
    public int Admit(FevEvent ev, float volume, double seconds, bool loops, double now)
    {
        int ticket = slots.Start(ev, ev?.MaxPlaybacks ?? 0, ev?.MaxPlaybacksBehavior ?? 0, ev?.Priority ?? 0, volume, now, now + seconds,
            out bool stolen, loops, ev != null && ev.MaxPlaybacks > 0 ? Peer?.Invoke(ev) ?? 0 : 0);
        if (ticket == 0) { Failed++; return 0; }
        int slot = slots.SlotOf(ticket);
        // NOTE: the steal stops the older sound at once with no fade-out; FMOD's steal oldest fades it out by the event's own
        // fade-out time. Only 32 events steal (24 with 1 instance, 7 with 5, 1 with 10) and none is a voice line, so it stays.
        if (stolen) stops[slot]?.Invoke();
        stops[slot] = null;
        return ticket;
    }

    /// <summary>What stops the sound of <paramref name="ticket"/> when a newer sound of its event steals its place.</summary>
    public void Bind(int ticket, Action stop)
    {
        int slot = slots.SlotOf(ticket);
        if (slot >= 0) stops[slot] = stop;
    }

    /// <summary>The sound of <paramref name="ticket"/> is stopped (or never started): its event instance is free again.</summary>
    public void Release(int ticket)
    {
        int slot = slots.SlotOf(ticket);
        if (slot < 0) return;
        slots.Free(slot);
        stops[slot] = null;
    }

    /// <summary>The sound of <paramref name="ticket"/> still holds its event instance at <paramref name="now"/>.</summary>
    public bool Sounding(int ticket, double now)
    {
        int slot = slots.SlotOf(ticket);
        return slot >= 0 && slots.Sounding(slot, now);
    }

    /// <summary>The instances of <paramref name="ev"/> sounding at <paramref name="now"/>.</summary>
    public int SoundingOf(FevEvent ev, double now) => slots.SoundingOf(ev, now);
}
