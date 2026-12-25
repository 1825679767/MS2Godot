using System.Collections.Generic;
using Godot;

namespace Ms2Godot;

/// <summary>
/// CEffectService::PlaySystemSound's handle (effectservice.cpp:1288) and its stop by handle (FUN_1411a6060): a UI sound a dialog stops again
/// (the gacha machine's rolling sound, UIItemGachaBoxDialog's OnChangeState and unload). Each plays on its own player, so a
/// stop ends that copy only; a sound that ends frees its player. An event with a looping sound (<see cref="Ms2.Audio.SoundClip.Loops"/>,
/// the FEV sound's loop mode; FMOD_EVENT_INFO.lengthms is -1 for it) plays until its handle is stopped, as FMOD keeps it.
/// </summary>
public partial class FieldAudio
{
    readonly Dictionary<long, (MusicVoice Player, Ms2.Audio.SoundClip Clip, long StartMs)> uiHandles = new();
    long lastUiHandle;
    /// <summary>Each handle sound's event instance (<see cref="UiAudio.AdmitEvent"/>).</summary>
    readonly Dictionary<long, int> handleTickets = new();

    /// <summary>The sound of <paramref name="key"/> played, and its handle (0 when nothing plays).</summary>
    public long PlayUiHandle(string key, string arg = "") => UiSoundPath(key, arg) is { } path ? PlayEventHandle(path, key) : 0;

    /// <summary>The sound event at <paramref name="path"/> (an effect sound named by its path, as the fishing float's loops are) played by
    /// handle; <paramref name="key"/> only names it in the log.</summary>
    public long PlayEventHandle(string path, string key = null)
    {
        key ??= path;
        if (ui?.IsInsideTree() != true || library?.ResolveEvent(path) is not { } clip) return 0;
        int ticket = ui.AdmitEvent(clip, clip.Volume, clip.Rate);   // the event's max playbacks, as for every UI sound
        if (ticket == 0) return 0;
        var player = new MusicVoice { VolumeDb = Mathf.LinearToDb(clip.Volume), PitchScale = clip.Rate, Bus = SoundBuses.Of(clip) };
        AddChild(player);
        long handle = ++lastUiHandle;
        uiHandles[handle] = (player, clip, System.Environment.TickCount64);
        handleTickets[handle] = ticket;
        ui.EventLimits.Bind(ticket, () => StopUi(handle));
        player.Ended += () => StopUi(handle);
        ui.WithWave(clip, keep: false, wave => StartUiHandle(handle, wave));
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: ui sound {key} handle {handle} -> {clip.Name}{(clip.Loops ? " loops" : "")}");
        return handle;
    }

    /// <summary>The handle's wave has landed: it starts, unless the handle was stopped meanwhile; a wave that cannot be decoded
    /// ends it.</summary>
    void StartUiHandle(long handle, UiAudio.Wave wave)
    {
        if (uiHandles.TryGetValue(handle, out var h) && !UiAudio.PlayOn(h.Player, wave, h.Clip)) StopUi(handle);
    }

    /// <summary>The stop by handle (FUN_1411a6060): the handle's sound stopped and its player freed; nothing for 0 or a sound already ended.</summary>
    public void StopUi(long handle)
    {
        if (handle == 0 || !uiHandles.Remove(handle, out var h)) return;
        if (handleTickets.Remove(handle, out int ticket)) ui?.EventLimits.Release(ticket);
        var player = h.Player;
        if (!IsInstanceValid(player)) return;
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"audio: ui sound handle {handle} stopped after {(System.Environment.TickCount64 - h.StartMs) / 1000.0:F1} s "
                + $"(its sound {player.Length:F1} s, playing {player.Playing})");
        player.StopVoice();
        player.QueueFree();
    }

    /// <summary>The field's audio leaves: the handle sounds stop with it (their players go with the node) and give their event
    /// instances back, so a looping one does not hold its instance for the rest of the session; a handle of this audio stopped
    /// later reaches nothing.</summary>
    void ReleaseUiHandles()
    {
        foreach (var t in handleTickets.Values) ui?.EventLimits.Release(t);
        handleTickets.Clear();
        foreach (var h in uiHandles.Values)
            if (IsInstanceValid(h.Player)) h.Player.StopVoice();
        uiHandles.Clear();
    }

    /// <summary>The UI sounds playing by handle (a check's count).</summary>
    public int UiHandlesPlaying => uiHandles.Count;
}
