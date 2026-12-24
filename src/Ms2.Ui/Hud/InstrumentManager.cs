using System.Numerics;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// What plays the notes: CMidiOutput (client/ms2/midimessage.cpp:215-371), backed by Ms2.Audio.MidiOutput/MidiSynth on
/// the host. Immediate messages (<see cref="ProgramChange"/>, <see cref="NoteMessage"/>, <see cref="SetVolume"/>) and
/// pre-parsed score tracks (<see cref="SetChannelTrack"/>, <see cref="SetTrack"/>, <see cref="SetTrackEnabled"/>) flow
/// here with zero per-note or per-frame allocation.
/// </summary>
public interface IInstrumentSound
{
    void ProgramChange(int slot, int program);
    void NoteMessage(int slot, int message);
    void ClearChannel(int slot);
    void RemoveTrack(int key);
    /// <summary>PlayScoreText (kind 1) or PlayScoreFile (kind 0) notification of a score that starts at <paramref name="startTick"/>.</summary>
    void PlayScore(int slot, byte kind, string text, int startTick);
    /// <summary>CMidiOutput::SetChannelTrack (midimessage.cpp:341): replaces melodic channel <paramref name="slot"/>'s scheduled events.</summary>
    void SetChannelTrack(int slot, ReadOnlySpan<(uint TimeMs, uint Message)> events) { }
    /// <summary>CMidiOutput::SetTrack (midimessage.cpp:351): replaces percussion performer <paramref name="key"/>'s scheduled events.</summary>
    void SetTrack(int key, ReadOnlySpan<(uint TimeMs, uint Message)> events) { }
    /// <summary>CMidiOutput::SetTrackEnabled (midimessage.cpp:360): enables or mutes percussion performer <paramref name="key"/>.</summary>
    void SetTrackEnabled(int key, bool enabled) { }
    /// <summary>The note velocity gain (0..1) of percussion performer <paramref name="key"/>: the drums of every player
    /// share channel 9 and its CC 7, so another player's drums take the "other players' volume" per track (a port option).</summary>
    void SetTrackGain(int key, float gain) { }
    /// <summary>CMidiMessage::SetVolume + CMidiOutput::SendMessage (instrumentmanager.cpp:1310-1324): CC 7 channel volume (0..127).</summary>
    void SetVolume(int slot, int volume) { }
    /// <summary>CMidiOutput::StartTimer (midimessage.cpp:267).</summary>
    void StartTimer() { }
    /// <summary>CMidiOutput::StopTimer (midimessage.cpp:277).</summary>
    void StopTimer() { }
    /// <summary>Silences every channel and percussion track immediately.</summary>
    void ClearAll() { }
}

/// <summary>
/// CInstrumentManager (client/ms2/instrumentmanager.cpp; OnPacket @0x140d061b0, Update @0x140d07080, NoteOn @0x140d073b0,
/// NoteOff @0x140d07840, PlayScore @0x140d07960, PlayEnsemble @0x140d07f00, StopEnsemble @0x140d085a0,
/// StopPerform @0x140d08600, ParseLine @0x140d08660, PlayScoreFile @0x140d08d10, PlayScoreText @0x140d092c0,
/// SetEnsemble @0x140d07260, SetInstrument @0x140d07130, OnPerformStart @0x140d09710, OnPerformEnd @0x140d098a0,
/// UpdateVolume @0x140d0a5b0, ScaleVolume @0x140d0ac40, PlayEvents @0x140d0ac80, AddRef @0x140d0af00, Release @0x140d0af70):
/// the local player's instrument state, the 16 voice slots (slot 0 the local player, 1 to 11 other players except 9, the
/// drum channel 9 shared by every percussion voice, 0x10 none), MML score scheduling, distance volume, music ducking,
/// actor tempo/motion events, and the recv/send PlayInstrument handling.
/// </summary>
public sealed partial class InstrumentManager
{
    public const int NoSlot = 0x10;
    /// <summary>The shared percussion channel.</summary>
    public const int DrumSlot = 9;
    /// <summary>The player state ids (SetPcState): 0x7d idle with an instrument, 0x7e playing notes, 0x7f solo score, 0x80 ensemble ready, 0x81 remote score.</summary>
    public const int StateIdle = 0x7d, StateNotes = 0x7e, StateScore = 0x7f, StateEnsemble = 0x80, StateRemote = 0x81;
    /// <summary>The player state id the instrument sub-states belong to (the "play instrument" state 0x2f).</summary>
    public const int PlayInstrumentState = 0x2f;

    readonly struct Voice
    {
        public readonly int Channel, Owner, Program, Percussion;
        public readonly Vector3 Position;
        public Voice(int channel, int owner, Vector3 position, int program, int percussion)
        {
            Channel = channel; Owner = owner; Position = position; Program = program; Percussion = percussion;
        }
        public bool IsRemote => Percussion != 0;
    }

    struct Slot
    {
        public int Channel, Owner, Program, Percussion, Volume;
        public Vector3 Position;
        public bool Used;
        public bool HasPerfRef;

        public void Init()
        {
            Channel = 0; Owner = 0; Program = 0; Percussion = 0; Position = default;
            Used = false; HasPerfRef = false; Volume = -1;
        }

        public void Assign(in Voice v)
        {
            Channel = v.Channel; Owner = v.Owner; Position = v.Position; Program = v.Program; Percussion = v.Percussion;
        }
    }

    sealed class RemoteVoice
    {
        public int Channel, Owner, Program, Percussion;
        public Vector3 Position;
        public bool Active = true;
        public bool HasPerfRef;
        /// <summary>The track gain last sent (<see cref="IInstrumentSound.SetTrackGain"/>).</summary>
        public float Gain = 1f;

        public void Init(in Voice v)
        {
            Channel = v.Channel; Owner = v.Owner; Position = v.Position; Program = v.Program; Percussion = v.Percussion;
            Active = true;
            HasPerfRef = false;
            Gain = 1f;
        }
    }

    readonly struct ScoreEvent
    {
        public readonly uint When;
        public readonly int Kind;
        public readonly int Value;
        public ScoreEvent(uint when, int kind, int value) { When = when; Kind = kind; Value = value; }
    }

    sealed class ScoreEventQueue
    {
        public readonly List<ScoreEvent> Items = new();
        public int Cursor;

        public void Reset() { Items.Clear(); Cursor = 0; }

        public void SortByTime()
        {
            // Stable insertion sort on near-sorted event lists: 0 allocations
            int n = Items.Count;
            for (int i = 1; i < n; i++)
            {
                var key = Items[i];
                int j = i - 1;
                while (j >= 0 && Items[j].When > key.When)
                {
                    Items[j + 1] = Items[j];
                    j--;
                }
                Items[j + 1] = key;
            }
        }
    }

    readonly Dictionary<int, int> slotOfKey = new();
    readonly List<int> slotKeys = new();
    readonly Slot[] slots = new Slot[NoSlot];
    readonly Dictionary<int, RemoteVoice> remoteVoices = new();
    readonly List<int> remoteKeys = new();
    readonly Stack<RemoteVoice> remotePool = new();
    readonly Dictionary<int, ScoreEventQueue> scoreEvents = new();
    readonly List<int> eventOwners = new();
    readonly Stack<ScoreEventQueue> eventPool = new();
    readonly List<(uint TimeMs, uint Message)> trackScratch = new();

    public IInstrumentSound Sound = new NullSound();
    sealed class NullSound : IInstrumentSound
    {
        public void ProgramChange(int slot, int program) { }
        public void NoteMessage(int slot, int message) { }
        public void ClearChannel(int slot) { }
        public void RemoveTrack(int key) { }
        public void PlayScore(int slot, byte kind, string text, int startTick) { }
    }

    public InstrumentManager()
    {
        for (int i = 0; i < slots.Length; i++) slots[i].Init();
    }

    // ---- the host --------------------------------------------------------------------------------------------------
    /// <summary>The local player's object id (key 0 of a packet when it is the owner), 0 without a player.</summary>
    public Func<int> LocalObjectId = () => 0;
    /// <summary>The local player's position in MS2 coordinates (pMe->vfunc_18(), instrumentmanager.cpp:624,1293,1339).</summary>
    public Func<Vector3> LocalPosition = () => default;
    /// <summary>True when a local player exists in the field (UpdateVolume early return, instrumentmanager.cpp:1270).</summary>
    public Func<bool> HasLocalPlayer = () => true;
    public Func<long, Item> FindItem = _ => null;
    public Func<int, InstrumentTable.Category?> CategoryOfInstrument = _ => null;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>A system notice by its common string key.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>A system notice by its common string numeric id (BlockFormat, e.g. 0x62 for blocked place).</summary>
    public Action<int> NoticeById = _ => { };
    /// <summary>PlaySystemSound("system_notice_error_warningNotThisPlace", "") (instrumentmanager.cpp:612,701,754).</summary>
    public Action NotThisPlaceSound = () => { };
    /// <summary>WorldService::FUN_141bdb660(3): house/place forbids instrument play (instrumentmanager.cpp:609,698,751).</summary>
    public Func<bool> PlaceBlocked = () => false;
    /// <summary>A message box by its common string key (the client's ShowMessageBox of one text).</summary>
    public Action<string> Box = _ => { };
    /// <summary>The client's feature switch (feature 10 enables the ensemble).</summary>
    public Func<int, bool> FeatureEnabled = _ => true;
    public Func<bool> InParty = () => false;
    /// <summary>CanPlayEnsemble @0x140d071b0 (instrumentmanager.cpp:542): local PC has enabled event buff type 4 (auto-play).</summary>
    public Func<bool> CanPlayEnsemble = () => true;
    /// <summary>The player's instrument state (<see cref="PlayInstrumentState"/> with a sub-state): the manager keeps it, the host plays its animation.</summary>
    public event Action<int> PcStateChanged;
    public int PcState { get; private set; }
    public int PcSub { get; private set; }

    /// <summary>The item use that opened the instrument (OpenInstrument @0x140d23c50): the player enters state 0x2f with sub-state 0x7d.</summary>
    public void EnterPcState() { PcState = PlayInstrumentState; PcSub = StateIdle; PcStateChanged?.Invoke(StateIdle); }

    /// <summary>Clears the tracked local PC state when the player leaves state 0x2f externally (move, fall, death, server state).</summary>
    public void LeavePcState() { PcState = 0; PcSub = 0; }

    /// <summary>SetPcState(s) @0x140d07200 (instrumentmanager.cpp:551): only while the player's state is 0x2f.</summary>
    void SetPcState(int sub)
    {
        if (PcState != PlayInstrumentState) return;
        PcSub = sub; PcStateChanged?.Invoke(sub);
    }

    public Func<long> ServerTime = () => 0;
    /// <summary>The client tick in ms and the server tick the packets' start ticks count against (vfunc_1: base = tick - server tick).</summary>
    public Func<int> ClientTick = () => 0;
    public Func<int> ServerTick = () => 0;
    /// <summary>IsBlocked @0x140d09dd0 (instrumentmanager.cpp:1113): a player the local one blocks makes no sound.</summary>
    public Func<int, bool> IsBlocked = _ => false;
    /// <summary>GameOption.Sound.OffBgmWhilePlayInstrument (m_b30, instrumentmanager.cpp:1407,1421).</summary>
    public Func<bool> OffBgmWhilePlayInstrument = () => true;
    /// <summary>FUN_14125fe20 (gameoptionstruct.cpp:2727): reapplies sound category volumes (called in OnMapLeft and Release before FadeIn).</summary>
    public Action ReapplySoundVolumes = () => { };
    /// <summary>Music ducking: true on the first reference (StartFadeOut(2, 300)), false when the last is released (StartFadeIn(2, 5000)).</summary>
    public Action<bool> MusicDuck = _ => { };
    /// <summary>FUN_141260310 (gameoptionstruct.cpp:2794): instrument MIDI volume (0..127) from GameOption.Sound.</summary>
    public Func<int> BaseInstrumentVolume = () => 127;
    /// <summary>The "other players' volume" option (0..1, <c>SoundMix.OtherPlayersScale</c>): scales the instruments of
    /// every performer that is not the local player (a port option; 1 = the client's volume).</summary>
    public Func<float> OtherPlayersScale = () => 1f;
    /// <summary>WorldService::FUN_141bcb150 (instrumentmanager.cpp:1291,1337): true in the music concert field (no distance rolloff).</summary>
    public Func<bool> InMusicConcert = () => false;
    /// <summary>ClientConstants MusicListenInRadius / MusicListenOutRadius (defaults 900 / 2200, unit_1402ab440_constantsblocks.cpp:1506-1507).</summary>
    public float ListenInRadius = 900f, ListenOutRadius = 2200f;
    /// <summary>Reads an XML file under MusicScore/ (GetXmlPath("MusicScore", name), instrumentmanager.cpp:875); null when missing.</summary>
    public Func<string, string> ReadScoreXml = _ => null;
    /// <summary>OnPacket type 14 (instrumentmanager.cpp:481-495): the concert firework (CommonResource +0x598) over player
    /// <c>objectId</c> (kind 1 own, 3 another's); the effect service is the host's.</summary>
    public Action<int, int> ConcertFirework = (_, _) => { };
    /// <summary>OnPerformStart (instrumentmanager.cpp:997-1001): opens UISystemShopDialog (0x4f07) in mode 5 when auto-play buff is active.</summary>
    public Action OpenAutoPlayPane = () => { };
    /// <summary>SetVolume (instrumentmanager.cpp:1450-1456): refreshes UISystemShopDialog (0x4f07) when auto-play extension count changes.</summary>
    public Action RefreshAutoPlayPane = () => { };
    /// <summary>PlayEvents (instrumentmanager.cpp:1369): true when actor <paramref name="owner"/> exists in the field.</summary>
    public Func<int, bool> ActorExists = _ => true;
    /// <summary>PlayEvents (instrumentmanager.cpp:1384): true when actor <paramref name="owner"/> is currently in state 0x2f.</summary>
    public Func<int, bool> ActorInPlayState;
    /// <summary>PlayEvents tempo event (instrumentmanager.cpp:1389) and OnPerformEnd reset to 1.0f (:1012): PC::FUN_14165ebb0(speed).</summary>
    public Action<int, float> SetActorAnimSpeed = (_, _) => { };
    /// <summary>PlayEvents motion level event (instrumentmanager.cpp:1394): StatePlayInstrument::FUN_140de0410(level).</summary>
    public Action<int, int> SetActorMotionLevel = (_, _) => { };

    // ---- the state --------------------------------------------------------------------------------------------------
    public int InstrumentId { get; private set; }
    public long InstrumentUid { get; private set; }
    public long ScoreUid { get; private set; }
    public bool Ensemble { get; private set; }
    public bool Playing { get; private set; }
    public bool Performing { get; private set; }
    public bool Remote { get; private set; }
    public int Refs { get; private set; }
    public bool Muted { get; private set; }
    /// <summary>m_volume (GetVolume / SetVolume @0x140d0b0c0 / @0x140d0b0e0, instrumentmanager.cpp:1447-1456): the auto-play extension count.</summary>
    public int AutoPlayVolume { get; private set; }
    /// <summary>m_programOverride (instrumentmanager.h:150): optional debug override of GM program.</summary>
    public int? ProgramOverride { get; set; }
    /// <summary>Fallback timeout (ms) to release slot 0 and restore BGM if StopPerform() never receives server type 4.</summary>
    public int LocalStopTimeoutMs = 5000;
    int baseTime = int.MaxValue;
    bool hasLocalStopDeadline;
    uint localStopDeadlineMs;

    // ---- events the play dialog and the write dialog take ---------------------------------------------------------
    public event Action<int> InstrumentSet;
    public event Action<int, int> ScorePlayStarted;
    public event Action ScorePlayEnded;
    public event Action<byte> ComposeResult;
    public event Action<long> ScoreMade;
    public event Action<long, string> ScoreTextShown;
    public event Action<long> ItemChanged;
    /// <summary>The play dialog's keyboard mode back to solo (SetMode(1)).</summary>
    public event Action PlayModeReset;
    /// <summary>The play dialog takes its own mode again (SetMode(GetMode()), CheckPlayState): the labels follow the party's leader.</summary>
    public event Action PlayModeRefresh;
    public event Action Closed;

    public bool InstrumentSelected => InstrumentUid != 0;
    public int ActiveSlotCount => slotOfKey.Count;

    /// <summary>SetInstrument @0x140d07130: called by the local player's StatePlayInstrument::vfunc_4 (stateplayinstrumentdata.cpp:320) with the item's instrument id
    /// (GetInstrumentId: the item's property param1, <see cref="ItemData.InstrumentId"/>) and uid; the play dialog opens.</summary>
    public void SetInstrument(int id, long uid)
    {
        InstrumentId = id; InstrumentUid = uid;
        InstrumentSet?.Invoke(id);
    }

    /// <summary>vfunc_1(map) @0x140d05f70: a map entered sets the time base.</summary>
    public void OnMapEntered() => baseTime = ClientTick() - ServerTick();

    /// <summary>vfunc_4(map) @0x140d05fe0: a map left clears everything and reapplies sound volumes.</summary>
    public void OnMapLeft()
    {
        Clear();
        Performing = false; Ensemble = false; Playing = false; Remote = false;
        PcState = 0; PcSub = 0;
        baseTime = int.MaxValue;
        ReapplySoundVolumes();
    }

    /// <summary>SetVolume @0x140d0b0e0 (instrumentmanager.cpp:1450): updates the auto-play extension count and refreshes 0x4f07.</summary>
    public void SetAutoPlayVolume(int volume)
    {
        AutoPlayVolume = volume;
        RefreshAutoPlayPane();
    }

    /// <summary>Mute @0x140d0a510 (instrumentmanager.cpp:1247): mutes instrument audio (inactive app without background play).</summary>
    public void Mute()
    {
        Muted = true;
        UpdateVolume(true);
    }

    /// <summary>Unmute @0x140d0a560 (instrumentmanager.cpp:1256).</summary>
    public void Unmute()
    {
        Muted = false;
        UpdateVolume(true);
    }

    /// <summary>Update @0x140d07080 (instrumentmanager.cpp:511): per-frame distance volume update and score motion/tempo events. Zero allocations and zero work when idle.</summary>
    public void Update()
    {
        if (hasLocalStopDeadline && unchecked((int)(unchecked((uint)ClientTick()) - localStopDeadlineMs)) >= 0)
        {
            hasLocalStopDeadline = false;
            if (slotOfKey.TryGetValue(0, out int slot))
                FinishSlot(0, slot, LocalObjectId(), scoreEnded: true);
        }
        if (slotOfKey.Count == 0 && eventOwners.Count == 0) return;
        UpdateVolume(false);
        PlayEvents();
    }

    // ---- the slots ------------------------------------------------------------------------------------------------
    public int SlotOf(int key) => slotOfKey.TryGetValue(key, out int s) ? s : NoSlot;

    int GetSlot(int key, in Voice v)
    {
        if (slotOfKey.TryGetValue(key, out int s)) return s;
        return AllocSlot(key, in v);
    }

    /// <summary>AllocSlot @0x140d0a1a0 (instrumentmanager.cpp:1177): percussion takes slot 9, key 0 takes slot 0, others 1..11 except 9.</summary>
    int AllocSlot(int key, in Voice v)
    {
        if (v.IsRemote)
        {
            var rv = remotePool.Count > 0 ? remotePool.Pop() : new RemoteVoice();
            rv.Init(in v);
            remoteVoices[key] = rv;
            remoteKeys.Add(key);
            MapSlot(key, DrumSlot);
            return DrumSlot;
        }
        int slot = NoSlot;
        if (key == 0) slot = 0;
        else
        {
            for (int i = 1; i <= 0xb; i++)
            {
                if (i == DrumSlot || slots[i].Used) continue;
                slot = i;
                break;
            }
        }
        if (slot == NoSlot) return NoSlot;
        slots[slot].Init();
        slots[slot].Assign(in v);
        slots[slot].Used = true;
        MapSlot(key, slot);
        return slot;
    }

    void MapSlot(int key, int slot)
    {
        slotOfKey[key] = slot;
        slotKeys.Add(key);
        Sound.StartTimer();
    }

    void ResetChannel(int slot, int key)
    {
        if (slot == DrumSlot) Sound.RemoveTrack(key);
        else Sound.ClearChannel(slot);
    }

    bool SlotHasPerfRef(int key, int slot) =>
        slot == DrumSlot
            ? (remoteVoices.TryGetValue(key, out var rv) && rv.HasPerfRef)
            : ((uint)slot < NoSlot && slots[slot].HasPerfRef);

    void SetSlotPerfRef(int key, int slot, bool value)
    {
        if (slot == DrumSlot)
        {
            if (remoteVoices.TryGetValue(key, out var rv)) rv.HasPerfRef = value;
        }
        else if ((uint)slot < NoSlot)
        {
            slots[slot].HasPerfRef = value;
        }
    }

    /// <summary>Unified slot teardown path: removes the slot and releases any performance ref via <see cref="OnPerformEnd"/>.</summary>
    void FinishSlot(int key, int slot, int owner, bool scoreEnded)
    {
        bool hadRef = SlotHasPerfRef(key, slot);
        RemoveSlot(key, slot);
        if (key == 0) hasLocalStopDeadline = false;
        if (scoreEnded || hadRef) OnPerformEnd(owner, releaseRef: hadRef);
    }

    /// <summary>Releases any active slot(s) and performance ref(s) owned by a remote actor removed without packet 4 (FieldRemoveUser).</summary>
    public void OnActorRemoved(int owner)
    {
        if (owner == 0) return;
        for (int i = slotKeys.Count - 1; i >= 0; i--)
        {
            int key = slotKeys[i];
            if (!slotOfKey.TryGetValue(key, out int slot)) continue;
            int slotOwner = slot == DrumSlot
                ? (remoteVoices.TryGetValue(key, out var rv) ? rv.Owner : 0)
                : slots[slot].Owner;
            if (slotOwner == owner)
                FinishSlot(key, slot, owner, scoreEnded: false);
        }
        EraseEvents(owner);
    }

    /// <summary>RemoveSlot @0x140d0a3e0 (instrumentmanager.cpp:1232).</summary>
    void RemoveSlot(int key, int slot)
    {
        if (slot >= NoSlot) return;
        ResetChannel(slot, key);
        int owner = slots[slot].Owner;
        if (slot == DrumSlot && remoteVoices.TryGetValue(key, out var rv0)) owner = rv0.Owner;
        EraseEvents(owner);
        if (slot != DrumSlot) slots[slot].Init();
        if (remoteVoices.Remove(key, out var rv))
        {
            remotePool.Push(rv);
            remoteKeys.Remove(key);
        }
        if (slotOfKey.Remove(key)) slotKeys.Remove(key);
        if (slotOfKey.Count == 0) Sound.StopTimer();
    }

    void EraseEvents(int owner)
    {
        if (scoreEvents.Remove(owner, out var q))
        {
            q.Reset();
            eventPool.Push(q);
            eventOwners.Remove(owner);
        }
    }

    ScoreEventQueue ResetEvents(int owner)
    {
        if (!scoreEvents.TryGetValue(owner, out var q))
        {
            q = eventPool.Count > 0 ? eventPool.Pop() : new ScoreEventQueue();
            scoreEvents[owner] = q;
            eventOwners.Add(owner);
        }
        q.Reset();
        return q;
    }

    /// <summary>Clear @0x140d09eb0 (instrumentmanager.cpp:1127): every slot reset, no voices, no references, no events.</summary>
    public void Clear()
    {
        for (int i = slotKeys.Count - 1; i >= 0; i--)
        {
            int key = slotKeys[i];
            if (slotOfKey.TryGetValue(key, out int slot))
            {
                ResetChannel(slot, key);
                EraseEvents(slots[slot].Owner);
                slots[slot].Init();
            }
        }
        for (int i = 0; i < slots.Length; i++) slots[i].Init();
        for (int i = 0; i < remoteKeys.Count; i++)
            if (remoteVoices.TryGetValue(remoteKeys[i], out var rv)) remotePool.Push(rv);
        remoteVoices.Clear();
        remoteKeys.Clear();
        slotOfKey.Clear();
        slotKeys.Clear();
        for (int i = 0; i < eventOwners.Count; i++)
            if (scoreEvents.TryGetValue(eventOwners[i], out var q)) { q.Reset(); eventPool.Push(q); }
        scoreEvents.Clear();
        eventOwners.Clear();
        Refs = 0;
        flags = 0; // instrumentmanager.cpp:1139
        hasLocalStopDeadline = false;
        Sound.ClearAll();
        Sound.StopTimer();
    }

    /// <summary>AddRef @0x140d0af00 (instrumentmanager.cpp:1404): fades BGM out over 300 ms on first ref when option enabled, then updates volumes.</summary>
    void AddRef()
    {
        Refs++;
        if (Refs == 1 && OffBgmWhilePlayInstrument()) MusicDuck(true);
        UpdateVolume(false);
    }

    /// <summary>Release @0x140d0af70 (instrumentmanager.cpp:1413): reapplies sound volumes, fades BGM in over 5000 ms on last ref, then updates volumes.</summary>
    void Release()
    {
        if (Refs > 0) Refs--;
        ReapplySoundVolumes();
        if (Refs == 0 && OffBgmWhilePlayInstrument()) MusicDuck(false);
        UpdateVolume(false);
    }

    /// <summary>ScaleVolume @0x140d0ac40 (instrumentmanager.cpp:1354): GM programs 0x40..0x4f (reed/pipe) scale by 0.8.</summary>
    public static int ScaleVolume(int volume, int program) =>
        program is >= 0x40 and <= 0x4f ? (int)(volume * 0.8f) : volume;

    /// <summary>FUN_141260310 (gameoptionstruct.cpp:2794): computes the 0..127 MIDI volume from sound options.</summary>
    public static int MidiVolumeFromOptions(bool muteAll, int instrumentStep, int mainStep)
    {
        if (muteAll) return 0;
        int vol = Math.Clamp(instrumentStep * mainStep, 0, 100);
        if (Ms2.Formats.Options.SoundCurve.Soft) vol = (int)MathF.Round(Ms2.Formats.Options.SoundCurve.Gain(vol / 100f) * 100f);   // softer low steps: 0 stays 0, 100 stays 100
        return (int)(vol * 1.27f);
    }

    /// <summary>
    /// UpdateVolume @0x140d0a5b0 (instrumentmanager.cpp:1265-1351): sets CC 7 volume for every active melodic slot by
    /// distance rolloff (MusicListenInRadius..MusicListenOutRadius), ScaleVolume, buddy block, mute, and concert hall
    /// override; sets channel 9 volume and enables/mutes each percussion track at the midpoint radius. Zero allocations.
    /// </summary>
    public void UpdateVolume(bool force)
    {
        if (slotOfKey.Count == 0) return;
        if (!HasLocalPlayer()) return;
        int baseVol = BaseInstrumentVolume();
        bool concert = InMusicConcert();
        Vector3 me = LocalPosition();
        int self = LocalObjectId();
        float other = Math.Clamp(OtherPlayersScale(), 0f, 1f);
        float inR = ListenInRadius, outR = ListenOutRadius;
        float range = outR - inR;

        for (int i = 0; i < NoSlot; i++)
        {
            if (!slots[i].Used || i == DrumSlot) continue;
            int vol = baseVol;
            if (Muted || IsBlocked(slots[i].Owner))
            {
                vol = 0;
            }
            else if (!concert)
            {
                float dist = Vector3.Distance(me, slots[i].Position);
                if (dist >= inR)
                {
                    if (dist > outR || range <= 0f) vol = 0;
                    else vol = (int)(vol * ((range - (dist - inR)) / range));
                }
            }
            if (other < 1f && slots[i].Owner != self) vol = (int)(vol * other);
            if (!force && slots[i].Volume == vol) continue;
            slots[i].Volume = vol;
            Sound.SetVolume(i, ScaleVolume(vol, slots[i].Program));
        }

        if (remoteKeys.Count > 0)
        {
            int vol = Muted ? 0 : baseVol;
            if (force || slots[DrumSlot].Volume != vol)
            {
                slots[DrumSlot].Volume = vol;
                Sound.SetVolume(DrumSlot, vol);
            }
            float limit = (inR + outR) * 0.5f;
            for (int i = 0; i < remoteKeys.Count; i++)
            {
                int key = remoteKeys[i];
                var rv = remoteVoices[key];
                bool active = !IsBlocked(rv.Owner);
                if (active && !concert && Vector3.Distance(me, rv.Position) > limit) active = false;
                if (rv.Active != active)
                {
                    rv.Active = active;
                    Sound.SetTrackEnabled(key, active);
                }
                float gain = rv.Owner == self ? 1f : other;
                if (force || rv.Gain != gain)
                {
                    rv.Gain = gain;
                    Sound.SetTrackGain(key, gain);
                }
            }
        }
    }

    /// <summary>
    /// PlayEvents @0x140d0ac80 (instrumentmanager.cpp:1362-1401): dispatches due tempo (kind 0 -> speed = val / 120f) and
    /// motion level (kind 1 -> StatePlayInstrument::FUN_140de0410) events for every playing actor. Zero allocations.
    /// </summary>
    public void PlayEvents()
    {
        if (eventOwners.Count == 0) return;
        uint now = unchecked((uint)ClientTick());
        for (int i = 0; i < eventOwners.Count; )
        {
            int owner = eventOwners[i];
            if (!ActorExists(owner))
            {
                EraseEvents(owner);
                continue;
            }
            var q = scoreEvents[owner];
            var items = q.Items;
            while (q.Cursor < items.Count)
            {
                var ev = items[q.Cursor];
                if (ev.When > now) break;
                bool inState = ActorInPlayState != null ? ActorInPlayState(owner) : (owner != LocalObjectId() || PcState == PlayInstrumentState);
                if (!inState) return;
                if (ev.Kind == 0) SetActorAnimSpeed(owner, ev.Value / 120.0f);
                else if (ev.Kind == 1) SetActorMotionLevel(owner, ev.Value);
                q.Cursor++;
            }
            i++;
        }
    }

    // ---- recv PlayInstrument (OnPacket @0x140d061b0) ----------------------------------------------------------------
    public void OnPacket(InstrumentMessage m)
    {
        int local = LocalObjectId();
        switch (m)
        {
            case InstrumentMessage.Program p:
            {
                int key = p.Owner == local ? 0 : p.Key;
                int slot = GetSlot(key, new Voice(key, p.Owner, p.Position, p.GmProgram, p.Percussion));
                if (slot == NoSlot) return;
                Sound.ProgramChange(slot, p.GmProgram);
                UpdateVolume(false);
                return;
            }
            case InstrumentMessage.Note n:
            {
                int key = n.Owner == local ? 0 : n.Key;
                if (IsBlocked(n.Owner)) return;
                if (!slotOfKey.TryGetValue(key, out int slot)) return;
                Sound.NoteMessage(slot, n.Message);
                return;
            }
            case InstrumentMessage.ScoreStart s:
            {
                int key = s.Owner == local ? 0 : s.Key;
                int slot = GetSlot(key, new Voice(key, s.Owner, s.Position, s.GmProgram, s.Percussion));
                if (slot == NoSlot) return;
                if (baseTime == int.MaxValue) baseTime = ClientTick() - ServerTick();
                int start = s.StartTick + 300 + baseTime;
                int end = s.Kind == 0
                    ? PlayScoreFile(s.Text, start, s.GmProgram, s.Percussion, slot, key, s.Owner)
                    : s.Kind == 1
                        ? PlayScoreText(s.Text, start, s.GmProgram, s.Percussion, slot, key, s.Owner)
                        : 0;
                Sound.PlayScore(slot, s.Kind, s.Text, start);
                PlayEvents();
                OnPerformStart(key, slot, s.Owner, start, end != 0 ? end : FallbackEndOf(s, start), s.Remote);
                return;
            }
            case InstrumentMessage.EnsembleCancelled:
                PlayModeReset?.Invoke();
                SetPcState(StateIdle);
                return;
            case InstrumentMessage.Stop st:
            {
                int key = st.Owner == local ? 0 : st.Key;
                if (!slotOfKey.TryGetValue(key, out int slot)) return; // instrumentmanager.cpp:435: no slot, no end
                FinishSlot(key, slot, st.Owner, scoreEnded: st.ScoreEnded);
                return;
            }
            case InstrumentMessage.ScoreMade made:
                ScoreMade?.Invoke(made.ItemUid);
                return;
            case InstrumentMessage.ScoreValue v:
                if (FindItem(v.ItemUid) is { Record: { } rec }) { rec.RemainUses = v.Value; ItemChanged?.Invoke(v.ItemUid); }
                return;
            case InstrumentMessage.ScoreText t:
                if (FindItem(t.ItemUid) != null) ScoreTextShown?.Invoke(t.ItemUid, t.Text);
                return;
            case InstrumentMessage.ConcertFirework e:
                ConcertFirework(e.ObjectId, e.ObjectId == local ? 1 : 3);
                return;
            case InstrumentMessage.ComposeResult c:
                ComposeResult?.Invoke(c.Result);
                PlayModeReset?.Invoke();
                return;
        }
    }

    /// <summary>When a kind 0 score file is unavailable (e.g. headless test without Xml pack), falls back to the item's play time.</summary>
    int FallbackEndOf(InstrumentMessage.ScoreStart s, int start)
    {
        if (s.Owner != LocalObjectId() || FindItem(ScoreUid) is not { } it) return 0;
        int dur = ScoreDuration(it);
        return dur > 0 ? start + dur : 0;
    }

    /// <summary>
    /// ParseLine @0x140d08660 (instrumentmanager.cpp:787-867): parses one MML line into MIDI events (NoteOn, NoteOff,
    /// sustain CC 0x40 except GM programs 0x40..0x4f, PitchBend) and motion/tempo events on the first line.
    /// </summary>
    uint ParseLine(int channel, int program, int percussion, List<(uint TimeMs, uint Message)> track,
        ScoreEventQueue events, uint time, uint now, string mml, bool first)
    {
        if (ProgramOverride is { } ov) program = ov;
        double cursor = time;
        if (percussion != 0 && !first) return (uint)cursor;

        var parser = new MmlParser(mml);
        parser.Parse();
        var tokens = parser.Tokens;
        bool noteSeen = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (first && t.Type == 5)
            {
                uint when = (uint)cursor;
                if (t.Pitch == 0 && !noteSeen && cursor > now) when = now;
                events.Items.Add(new ScoreEvent(when, t.Pitch, t.Value));
                continue;
            }
            if (t.Type == 2)
            {
                if (t.Pitch == 0x40)
                {
                    if (program is >= 0x40 and <= 0x4f) continue;
                    track.Add(((uint)cursor, (uint)ControlChangeMessage(channel, t.Pitch, t.Value)));
                }
                continue;
            }
            if (t.Type == 4)
            {
                track.Add(((uint)cursor, (uint)PitchBendMessage(channel, t.Pitch, t.Value)));
                continue;
            }
            noteSeen = true;
            if (cursor < now)
            {
                cursor += t.Time;
                continue;
            }
            if (t.Type == 1)
            {
                cursor += t.Time;
            }
            else if (t.Type == 0 && t.Time > 1.0)
            {
                int note = percussion != 0 ? percussion : t.Pitch;
                track.Add(((uint)cursor, (uint)NoteMessage(channel, note, t.Value)));
                cursor += t.Time;
                if (percussion == 0)
                    track.Add((unchecked((uint)cursor - 1u), (uint)NoteOffMessage(channel, note, 0)));
            }
        }
        return (uint)cursor;
    }

    /// <summary>PlayScoreFile @0x140d08d10 (instrumentmanager.cpp:870-924): loads MusicScore/&lt;name&gt; XML, parses every
    /// &lt;harmony chord="..."/&gt;, schedules the MIDI track and motion/tempo events, and returns the end tick.</summary>
    public int PlayScoreFile(string name, int time, int program, int percussion, int channel, int key, int owner)
    {
        if (ProgramOverride is { } ov) program = ov;
        if (string.IsNullOrEmpty(name)) return 0;
        string xml = ReadScoreXml(name);
        if (string.IsNullOrEmpty(xml)) return 0;
        if (xml[0] == '\uFEFF') xml = xml.TrimStart('\uFEFF');
        XElement root;
        try { root = XDocument.Parse(xml).Root; }
        catch { return 0; }
        if (root == null || !string.Equals(root.Name.LocalName, "ms2", StringComparison.OrdinalIgnoreCase)) return 0;

        uint start = unchecked((uint)time);
        uint last = start;
        uint now = unchecked((uint)ClientTick());
        trackScratch.Clear();
        var events = ResetEvents(owner);
        bool first = true;
        foreach (var node in root.Elements("harmony"))
        {
            string chord = ((string)node.Attribute("chord") ?? "").Replace(" ", "").Replace("\n", "").Replace("\t", "");
            uint end = ParseLine(channel, program, percussion, trackScratch, events, start, now, chord, first);
            if (end > last) last = end;
            first = false;
        }
        events.SortByTime();
        CommitTrack(channel, key, program, percussion);
        return unchecked((int)last);
    }

    /// <summary>PlayScoreText @0x140d092c0 (instrumentmanager.cpp:927-970): splits MML text on ':', schedules the MIDI
    /// track and motion/tempo events, and returns the end tick.</summary>
    public int PlayScoreText(string text, int time, int program, int percussion, int channel, int key, int owner)
    {
        if (ProgramOverride is { } ov) program = ov;
        uint start = unchecked((uint)time);
        uint last = start;
        uint now = unchecked((uint)ClientTick());
        trackScratch.Clear();
        var events = ResetEvents(owner);
        var lines = (text ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            uint end = ParseLine(channel, program, percussion, trackScratch, events, start, now, lines[i], i == 0);
            if (end > last) last = end;
        }
        events.SortByTime();
        CommitTrack(channel, key, program, percussion);
        return unchecked((int)last);
    }

    void CommitTrack(int channel, int key, int program, int percussion)
    {
        var span = CollectionsMarshal.AsSpan(trackScratch);
        if (percussion == 0)
        {
            Sound.SetChannelTrack(channel, span);
            Sound.ProgramChange(channel, program);
        }
        else
        {
            Sound.SetTrack(key, span);
        }
        UpdateVolume(true);
    }

    /// <summary>GetMusicDuration (item.cpp:2426): a custom score's own time (0 without a music block), else the table's play time.</summary>
    public static int ScoreDuration(Item it) => it.Data.CustomNote ? (it.Record is { HasMusic: true } r ? r.MusicDuration : 0) : it.Data.MusicPlayTime;

    // ---- the item rules --------------------------------------------------------------------------------------------
    /// <summary>CItem::FUN_140528980 (item.cpp:1717): an item that is not expired; a score item also with a use left and, when custom, a written block in state 0 or 1.</summary>
    public bool IsValid(Item it) => IsValidItem(it, ServerTime());

    /// <summary>CItem::FUN_140528980 (item.cpp:1717-1738): shared item validity rule (expiry + score play counts &amp; custom score state).</summary>
    public static bool IsValidItem(Item it, long serverTime)
    {
        if (it == null) return false;
        if (it.ExpiryTime > 0 && it.ExpiryTime <= serverTime && !it.Data.IsPetItem && !it.Data.HasMaidId) return false;
        return IsValidScore(it);
    }

    /// <summary>CItem::FUN_140528980 (@0x140528980, item.cpp:1717-1738) over a worn/packet <see cref="EquipItem"/> and its
    /// <see cref="ItemData"/>: expired items stay valid when pet or maid; score items also need a remaining use (or an empty
    /// custom score) and, when custom, a music block in state 0 or 1.</summary>
    public static bool IsValidRecord(EquipItem record, ItemData data, long serverTime)
    {
        if (record == null) return false;
        if (record.ExpiryTime > 0 && record.ExpiryTime <= serverTime && !(data?.IsPetItem ?? false) && !(data?.HasMaidId ?? false))
            return false;
        if (data?.IsScoreItem != true) return true;
        bool custom = data.CustomNote;
        bool empty = custom && record.HasMusic && record.MusicWriter.Length == 0;   // FUN_140525730 (item.cpp:813)
        if (!empty && record.RemainUses < 1) return false;
        if (custom && (!record.HasMusic || record.MusicState > 1)) return false;
        return true;
    }

    /// <summary>Score-item portion of CItem::FUN_140528980 (item.cpp:1724-1736).</summary>
    public static bool IsValidScore(Item it)
    {
        if (it == null || !it.Data.IsScoreItem) return true;
        bool custom = it.Data.CustomNote;
        bool empty = custom && it.Record is { HasMusic: true } r0 && r0.MusicWriter.Length == 0; // FUN_140525730 (item.cpp:813)
        if (!empty && (it.Record?.RemainUses ?? 0) < 1) return false;
        if (custom && (it.Record is not { HasMusic: true } m || m.MusicState > 1)) return false;
        return true;
    }

    // ---- send ---------------------------------------------------------------------------------------------------------
    InstrumentTable.Category? Category() => CategoryOfInstrument(InstrumentId);

    /// <summary>NoteOn(note) @0x140d073b0 (instrumentmanager.cpp:597-649).</summary>
    public bool NoteOn(int note)
    {
        if (!Ensemble) return false;
        var inst = FindItem(InstrumentUid);
        if (inst == null) return false; // instrumentmanager.cpp:602: no item, no notice
        if (!IsValid(inst)) { Notice("s_play_instrument_invalid_instrument"); return false; }
        if (PlaceBlocked()) { NoticeById(0x62); NotThisPlaceSound(); return false; }
        if (LocalObjectId() == 0 || Category() is not { } cat) return false;
        int slot = GetSlot(0, new Voice(0, LocalObjectId(), LocalPosition(), cat.GmId, cat.PercussionId));
        if (slot == NoSlot) return false;
        if (!Playing)
        {
            Playing = true;
            Send(PlayInstrumentRequest.Start(InstrumentUid));
            Sound.ProgramChange(slot, cat.GmId);
            UpdateVolume(false);
            SetPcState(StateNotes);
        }
        if (cat.PercussionId != 0) note = cat.PercussionId;
        int msg = NoteMessage(slot, note, 100); // instrumentmanager.cpp:643: NoteOn(nSlot, ...)
        Sound.NoteMessage(slot, msg);
        Send(PlayInstrumentRequest.Note(msg));
        return true;
    }

    /// <summary>NoteOff(note) @0x140d07840 (instrumentmanager.cpp:652-666): a percussion instrument sends none.</summary>
    public bool NoteOff(int note)
    {
        if (Category() is not { } cat || cat.IsPercussion) return false;
        int msg = NoteOffMessage(0, note, 0); // instrumentmanager.cpp:660: NoteOff(0, ...) sent to slot 0
        Sound.NoteMessage(0, msg);
        Send(PlayInstrumentRequest.Note(msg));
        return true;
    }

    /// <summary>CMidiMessage::NoteOn (midimessage.cpp:59): 0x90 | channel, note, velocity.</summary>
    public static int NoteMessage(int channel, int note, int velocity) => 0x90 | (channel & 0xf) | ((note & 0xff) << 8) | ((velocity & 0xff) << 16);

    /// <summary>CMidiMessage::NoteOff (midimessage.cpp:65): 0x80 | channel, note, velocity.</summary>
    public static int NoteOffMessage(int channel, int note, int velocity) => 0x80 | (channel & 0xf) | ((note & 0xff) << 8) | ((velocity & 0xff) << 16);

    /// <summary>CMidiMessage::ControlChange (midimessage.cpp:83): 0xb0 | channel, controller, value.</summary>
    public static int ControlChangeMessage(int channel, int controller, int value) => 0xb0 | (channel & 0xf) | ((controller & 0xff) << 8) | ((value & 0xff) << 16);

    /// <summary>CMidiMessage::PitchBend (midimessage.cpp:89): 0xe0 | channel, lsb, msb.</summary>
    public static int PitchBendMessage(int channel, int lsb, int msb) => 0xe0 | (channel & 0xf) | ((lsb & 0xff) << 8) | ((msb & 0xff) << 16);

    /// <summary>PlayScore checks the score first (instrumentmanager.cpp:671-691), PlayEnsemble the instrument first (:724-744).</summary>
    bool CheckScorePlay(long scoreUid, bool instrumentFirst = false)
    {
        var score = FindItem(scoreUid);
        if (instrumentFirst && !IsValid(FindItem(InstrumentUid))) { Box("s_play_instrument_invalid_instrument"); return false; }
        if (!IsValid(score)) { Box("s_play_instrument_invalid_music_score"); return false; }
        if (!instrumentFirst && !IsValid(FindItem(InstrumentUid))) { Box("s_play_instrument_invalid_instrument"); return false; }
        if (!score.Data.IsScoreItem) return false;
        if (PlaceBlocked()) { NoticeById(0x62); NotThisPlaceSound(); return false; }
        return true;
    }

    /// <summary>PlayScore(scoreUid) @0x140d07960: solo.</summary>
    public bool PlayScore(long scoreUid)
    {
        if (!CheckScorePlay(scoreUid)) return false;
        ScoreUid = scoreUid;
        Send(PlayInstrumentRequest.PlayScore(InstrumentUid, scoreUid));
        return true;
    }

    /// <summary>PlayEnsemble(scoreUid) @0x140d07f00: a party's ensemble.</summary>
    public bool PlayEnsemble(long scoreUid)
    {
        if (!InParty()) { Box("s_play_instrument_ui_need_party_for_ensemble"); return false; }
        if (!CheckScorePlay(scoreUid, instrumentFirst: true)) return false;
        ScoreUid = scoreUid;
        Send(PlayInstrumentRequest.PlayEnsemble(InstrumentUid, scoreUid));
        SetPcState(StateEnsemble);
        return true;
    }

    /// <summary>StopEnsemble @0x140d085a0.</summary>
    public void StopEnsemble() => Send(PlayInstrumentRequest.StopEnsemble());

    /// <summary>StopPerform @0x140d08600: only while performing.</summary>
    public void StopPerform()
    {
        if (Performing) Send(PlayInstrumentRequest.StopPerform());
    }

    /// <summary>SetEnsemble(b) @0x140d07260: the keyboard mode; needs feature 10.</summary>
    public void SetEnsemble(bool on)
    {
        if (!FeatureEnabled(10) || Ensemble == on) return;
        Ensemble = on;
        if (!on) { Playing = false; Send(PlayInstrumentRequest.StopSolo()); }
        SetPcState(StateIdle);
    }

    /// <summary>
    /// OnPerformStart(owner, start, end, remote) @0x140d09710 (instrumentmanager.cpp:973-1006): for the local owner the score
    /// starts (left at once by StopPerform when the player left state 0x2f), sets state 0x81 (remote) or 0x7f (solo, opening
    /// auto-play pane 0x4f07 mode 5 when auto-play buff is active), then AddRef for every owner.
    /// STILL-OPEN: platform reporting vfunc_52(scoreUid, remote).
    /// </summary>
    void OnPerformStart(int key, int slot, int owner, int start, int end, bool remote)
    {
        if (owner == LocalObjectId())
        {
            Performing = true; Remote = remote;
            if (PcState != PlayInstrumentState) { StopPerform(); return; }
            ScorePlayStarted?.Invoke(start, end);
            if (remote) SetPcState(StateRemote);
            else
            {
                SetPcState(StateScore);
                if (CanPlayEnsemble()) OpenAutoPlayPane();
            }
        }
        if (!SlotHasPerfRef(key, slot))
        {
            SetSlotPerfRef(key, slot, true);
            AddRef();
        }
    }

    /// <summary>
    /// OnPerformEnd(owner) @0x140d098a0 (instrumentmanager.cpp:1008-1030): resets the owner's animation speed to 1.0f first
    /// (PC::FUN_14165ebb0), then for the local owner ends the score (performing off, score uid 0, the dialog's OnScorePlayEnd,
    /// state 0x7d, remote off); the Release of the score's AddRef runs last, for every owner.
    /// STILL-OPEN: platform reporting vfunc_53(scoreUid, remote).
    /// </summary>
    void OnPerformEnd(int owner, bool releaseRef = true)
    {
        SetActorAnimSpeed(owner, 1.0f);
        if (owner == LocalObjectId())
        {
            Performing = false; ScoreUid = 0;
            ScorePlayEnded?.Invoke();
            SetPcState(StateIdle);
            Remote = false;
        }
        if (releaseRef) Release();
    }

    bool stopping;

    /// <summary>Stop @0x140d070b0 (instrumentmanager.cpp:518-528): leave the instrument (re-entrancy safe across Close/ExitState).
    /// Keeps slot 0 while performing so the server's StopScore (type 4) reaches OnPerformEnd -> Release() to restore BGM;
    /// silences channel 0 immediately and falls back to timeout release if type 4 never arrives.</summary>
    public void Stop()
    {
        if (stopping) return;
        stopping = true;
        try
        {
            InstrumentId = 0; InstrumentUid = 0; ScoreUid = 0;
            SetEnsemble(false);
            bool wasPerforming = Performing;
            StopPerform();
            if (slotOfKey.TryGetValue(0, out int slot))
            {
                if (wasPerforming || SlotHasPerfRef(0, slot))
                {
                    ResetChannel(slot, 0);
                    localStopDeadlineMs = unchecked((uint)ClientTick()) + (uint)Math.Max(0, LocalStopTimeoutMs);
                    hasLocalStopDeadline = true;
                }
                else
                {
                    RemoveSlot(0, slot);
                }
            }
            PcState = 0; PcSub = 0;
            Closed?.Invoke();
        }
        finally { stopping = false; }
    }

    /// <summary>CheckPlayState @0x140d0b030 (instrumentmanager.cpp:1427): the player's state 0x2f with sub-state 0x80 leaves the ensemble, else the dialog takes its mode again.</summary>
    public bool CheckPlayState()
    {
        if (PcState != PlayInstrumentState) return false;
        if (PcSub == StateEnsemble) StopEnsemble(); else PlayModeRefresh?.Invoke();
        return true;
    }
}
