using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// The own pc's steps after CGroundEffectDataManager::PlayEffects (@0x141377420, groundeffectdata.cpp:275-305): the ground
/// material of what the character touched (<see cref="Ground"/>) picks groundeffect/&lt;ground&gt;.xml, the step's action the
/// effect files; their sound parts play here, their nif parts through <see cref="EffectFile"/>. The actions come from the body's
/// text keys (PCBase::TextKeyEvent, pcbase.cpp:997-1008, the player's StepKey: walk, run0..run5, rundash0..2) and from
/// StateLand ("land"), so the swim sequences' keys play the water rows (SwimIdle_A_Wave, SwimRun_A..E_Wave, Eff_Swim) too.
/// </summary>
public partial class FootstepSounds : Node
{
    SoundLibrary library;
    /// <summary>The sound bank; null plays the steps' effect files only.</summary>
    public SoundLibrary Library { get => library; set => library = value; }
    readonly GroundEffectTable table;
    /// <summary>The ground effect files and their sounds (safe to read on a pool thread: <see cref="FieldAudio.PredecodeFootsteps"/>).</summary>
    public GroundEffectTable Table => table;
    readonly Node3D body;
    readonly Dictionary<string, (AudioStreamWav Wav, StereoChannels Stereo)> decoded = new();   // with a stereo clip's channels (Player3DOutput.Channels)
    readonly AudioStreamPlayer3D[] voices = new AudioStreamPlayer3D[4];
    readonly List<string> files = new();   // one step's picked files, kept: a step allocates nothing once its ground is read
    int nextVoice;
    int stepCount;
    readonly Random rng = new();

    public string LastGround { get; private set; } = "default";
    public string LastAction { get; private set; } = "";
    /// <summary>The steps asked for, and the effect files they played.</summary>
    public int Steps => stepCount;
    public int FilesPlayed { get; private set; }
    /// <summary>Called with every effect file a step picks, for its visual parts (the sounds play here).</summary>
    public Action<string> EffectFile;

    /// <summary>
    /// The ground material for a step or a landing: PCBase::FUN_141671480 (pcbase.cpp:2488), the material of the entity
    /// in the controller's hit report (the player's <c>GroundMaterial</c>). The client reads no position grid: a cell
    /// lookup by position picked the neighbouring or a lower cube near an edge (water under the side of a stone cube).
    /// "" plays nothing (PlayEffects returns on an empty ground, groundeffectdata.cpp:275); null is "default".
    /// </summary>
    public Func<string> Ground;
    /// <summary>PlayEffects' other tests for (action, ground) (Ms2.Net.Replay.GroundEffectGate.Allows): the job group 0x6e in
    /// the battle stance skips "run*"; null allows every action on a non-empty ground.</summary>
    public Func<string, string, bool> Allows;

    public FootstepSounds(SoundLibrary library, GroundEffectTable table, Node3D body)
    {
        this.library = library; this.table = table; this.body = body;
        Name = "FootstepSounds";
        for (int i = 0; i < voices.Length; i++) { voices[i] = new AudioStreamPlayer3D { MaxDistance = 3000, UnitSize = 300 }; body.AddChild(voices[i]); }
    }

    /// <summary>Play the effect files of one action ("walk", "run0", "rundash1", "land", ...) on the ground under the character.</summary>
    public void Step(string action)
    {
        LastGround = Ground == null ? "default" : Ground();
        LastAction = action;
        stepCount++;
        if (string.IsNullOrEmpty(LastGround)) return;
        if (Allows != null && !Allows(action, LastGround)) return;
        table.PickFiles(LastGround, action, rng, files);
        FilesPlayed += files.Count;
        foreach (var f in files) EffectFile?.Invoke(f);
        if (library == null) return;
        foreach (var f in files)
        foreach (var ev in table.SoundsOf(f))
        {
            var clip = library.ResolveEvent(ev, rng);
            if (clip == null) continue;
            if (!decoded.TryGetValue(clip.Name, out var sound))
            {
                // the field's sound reader decoded it ahead (FieldAudio.PredecodeFootsteps): the same stream, made once
                if (GetParent() is FieldAudio ahead && ahead.TryPredecoded(clip, out sound)) decoded[clip.Name] = sound;
                else
                {
                    var pcm = PlayDecodes.Decode(clip, "footstep");
                    decoded[clip.Name] = sound = pcm == null ? default : (new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = pcm.Channels == 2, MixRate = pcm.Rate, Data = pcm.ToBytes() }, Player3DOutput.Channels(pcm));
                    // the reader need not decode it again
                    (GetParent() as FieldAudio)?.PlayedFirst(clip, clip.Event?.FadeIn ?? 0, clip.Loops);
                }
            }
            var wav = sound.Wav;
            if (wav == null) continue;
            var curve = clip.Rolloff;
            var fa = GetParent() as FieldAudio;
            float d = curve != null && fa is { HasListener: true } ? fa.ListenerAt.DistanceTo(body.GlobalPosition) : 0;
            if (curve != null && fa is { HasListener: true } && d >= curve.Silent) continue;   // past its silent distance: nothing to hear
            if (curve != null && fa is { HasListener: true } && !clip.StartsAt(d)) continue;   // outside its place on "(distance)": FMOD starts nothing
            var v = voices[nextVoice++ % voices.Length];
            v.Stream = wav;
            v.PitchScale = clip.Rate;
            v.VolumeDb = Mathf.LinearToDb(clip.Volume);
            if (curve != null && fa is { HasListener: true })
            {
                // the step's curve gain from the listener (FieldAudio.Rolloff.cs), at its start: a step is short. Godot's
                // attenuation, max distance fade and filter off (Player3DOutput)
                v.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled;
                v.MaxDistance = Player3DOutput.CurveMaxDistance(curve);
                v.AttenuationFilterDb = Player3DOutput.CurveFilterDb;
                float level = curve.PanLevelAt(d);
                // FMOD's pan level, its gain on the volume; above or below the listener, scaled to FMOD's side component
                v.PanningStrength = Player3DOutput.PanningStrength(level, sound.Stereo.Correlation)
                    * Player3DOutput.ElevationScale(Num(body.GlobalPosition), Num(fa.ListenerAt), Num(fa.ListenerUp));
                v.VolumeDb = RolloffGains.ToDb(clip.Volume * curve.GainAt(d) * Player3DOutput.PanLevelGain(level, sound.Stereo,
                    Player3DOutput.Side(Num(body.GlobalPosition), Num(fa.ListenerAt), Num(fa.ListenerRight))));
            }
            else
            {
                v.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance;
                v.MaxDistance = 3000;
                v.AttenuationFilterDb = Player3DOutput.DefaultFilterDb;
                v.PanningStrength = 1;
            }
            v.Bus = SoundBuses.Of(clip);
            v.Play();
        }
    }

    /// <summary>The landing sound (the client plays the "land" action from StateLand).</summary>
    public void Land() => Step("land");

    static System.Numerics.Vector3 Num(Vector3 v) => new(v.X, v.Y, v.Z);
}
