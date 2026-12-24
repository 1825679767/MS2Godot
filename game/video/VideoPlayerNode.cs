using Godot;
using Ms2.Formats.Pack;
using Ms2.Video;

namespace Ms2Godot;

/// <summary>
/// Shows a .usm movie (the client's scaleform VideoPlayer): decoded on a worker thread (Ms2.Video.VideoPlayback), the
/// Y, Cb and Cr planes uploaded as three L8 textures each new frame and converted to RGB in yuv_video.gdshader. The
/// picture is stretched to <see cref="Size"/> (local units, like a Flash Video's width and height); the clock is the
/// movie's frame rate from its USM header.
/// Sound: the usm's @SFA stream is a whole ADX file (<see cref="Ms2.Audio.AdxStream"/>). The client sets the player's volume
/// before it plays (ASVideoPlayer::SetVolume @0x1422e9490, asvideoplayer.cpp:64; UICutSceneMovie::PlayUsm @0x14190ffc0,
/// uicutscenemovie.cpp:392-404) and the CRI library streams the audio; here <see cref="SoundVolume"/> is that volume (0 by default:
/// the hud videos and job previews that set none stay silent). The stream is decoded as it plays, into an AudioStreamGenerator
/// that is topped up a tenth of a second at a time, so the 32 MB of PCM of a 190 s movie are never in memory
/// (resident: the usm file's own ADX bytes, which the demuxed movie holds anyway, and the generator's one second); the player
/// starts with the picture and loops with it.
/// The movie's file is read, unXORed and demuxed on a worker (<see cref="Play(PackSet, string, bool)"/>): the CRI player the client
/// uses streams the file from its own reader thread rather than load it in the frame that starts it; the picture and sound start
/// from the beginning in the frame after the read is done (a movie of the learning quest dialog, opened by the quest reload of a job
/// change, took 150-200 ms of that frame on the main thread when it was read there).
/// An item tooltip's film, read in turn, is streamed from the pack as it plays, as the CRI player does; the others are read whole.
/// STILL-OPEN: the movie's second audio track (VideoPlayer::SubAudio); pause and seek (the sound does not follow them).
/// <see cref="SoundBus"/> routes <see cref="AudioStreamPlayer.Bus"/> when set (e.g. <see cref="SoundBuses.Movie"/> for
/// HUD <c>UIVideoContents</c> players; unset/Master for <c>UICutSceneMovie</c>, whose volume is set once at Play and not
/// muted by <c>SetVideoMuted</c>, uiserv/uiupperhuddialog.cpp:1144-1158).
/// </summary>
public partial class VideoPlayerNode : Node2D
{
    static readonly StringName TexCb = "tex_cb", TexCr = "tex_cr";
    static Shader shader;

    VideoPlayback playback;
    Task<UsmVideo> loading;
    Reading reading;    // the read behind it
    bool loadingLoop;
    bool ownMovie;      // the movie was opened here: nobody else reads it
    ImageTexture yTex, cbTex, crTex;
    ShaderMaterial material;
    double clock;
    bool finishedRaised;
    Vector2 size = new(320, 240);
    int picW, picH;
    AudioStreamPlayer soundPlayer;
    AudioStreamGeneratorPlayback soundOut;
    Ms2.Audio.AdxStream soundStream;
    short[] soundPcm;
    Vector2[] soundFrames;
    bool loopSound;
    int soundPushes;
    long soundPushBytes;
    double soundPushMaxMs;
    bool soundDone;
    const float SoundBuffer = 1f;

    /// <summary>The movie's volume 0..1, read when <see cref="Play(UsmVideo, bool)"/> starts a movie (the client sets it once before Play).
    /// 0 plays no sound.</summary>
    public float SoundVolume { get; set; }
    /// <summary>Optional audio bus for the movie's <see cref="AudioStreamPlayer"/> (e.g. <see cref="SoundBuses.Movie"/> for
    /// HUD videos; null uses Master so cutscene movies keep their own volume across focus loss).</summary>
    public StringName SoundBus { get; set; }
    /// <summary>The movie's sound is playing.</summary>
    public bool SoundPlaying => soundPlayer != null && GodotObject.IsInstanceValid(soundPlayer) && soundPlayer.Playing;
    /// <summary>The sound player's volume in dB (harness), or null without one.</summary>
    public float? SoundVolumeDb => soundPlayer != null && GodotObject.IsInstanceValid(soundPlayer) ? soundPlayer.VolumeDb : null;
    /// <summary>The sound has decoded and started (or was skipped): what it is, for the live log.</summary>
    public event Action<string> SoundStarted;

    /// <summary>The movie ended (not raised while looping).</summary>
    public event Action Finished;

    /// <summary>Drawn size in local units.</summary>
    public Vector2 Size { get => size; set { size = value; QueueRedraw(); } }
    public UsmVideo Video => playback?.Video;
    /// <summary>A movie is playing, or its file is still being read to play.</summary>
    public bool Playing => loading != null || playback != null && !playback.Finished;
    /// <summary>The movie's file is still being read (<see cref="Video"/> is null until it is).</summary>
    public bool Loading => loading != null;

    /// <summary>A picture is up: the first frame of the movie is uploaded (not while the file is read, nor after a stop).</summary>
    public bool HasFrame => picW > 0;
    /// <summary>The movie stands still on its first picture (or the one it has come to), without its sound. Its decoder waits once it is a few frames ahead.</summary>
    public bool Hold
    {
        get => hold;
        set
        {
            if (hold == value) return;
            hold = value;
            if (soundPlayer != null && GodotObject.IsInstanceValid(soundPlayer)) soundPlayer.StreamPaused = value;
        }
    }
    bool hold;
    /// <summary>The running read of the movie's file, null when none (checks: a second Play of the same movie keeps it).</summary>
    internal Task<UsmVideo> LoadingTask => loading;
    /// <summary>Seconds since the movie started (keeps counting across loops).</summary>
    public double Time => clock;
    /// <summary>The subtitle text now (a key of the usm subtitle table) on the movie's first subtitle channel, "" between cues and for a movie
    /// without subtitles. The movies' VideoPlayer selects track 1 (<c>subtitleTrack = 1</c>, the client's channel is the track minus one, @0x140028700).</summary>
    public string Subtitle => Video?.File.SubtitleAt(0, clock) ?? "";
    /// <summary>The movie name last passed to <see cref="Play(PackSet, string, bool)"/>.</summary>
    public string MovieName { get; private set; }
    /// <summary>The warning the last <see cref="Play(PackSet, string, bool)"/> pushed (a missing or broken file), null when none.</summary>
    public string LastWarning { get; private set; }

    /// <summary>The movie is one of many that come and go under the mouse (an item tooltip's): its file is read after the one another
    /// such player reads, and not at all when it was stopped meanwhile. Any other movie's read starts at once.</summary>
    public bool ReadsInTurn { get; set; }
    /// <summary>Held by the read of a <see cref="ReadsInTurn"/> player.</summary>
    internal static readonly SemaphoreSlim Turn = new(1, 1);
    /// <summary>The movie files read so far, by any player (checks).</summary>
    internal static int FileReads;

    /// <summary>One read of a movie's file; <see cref="Stop"/> drops it.</summary>
    sealed class Reading { public volatile bool Dropped; }

    // on a worker, no engine call: a read let go before its turn, or before its demux, ends there
    static async Task<UsmVideo> Read(Reading read, PackSet packs, string archive, string entry, bool inTurn)
    {
        if (inTurn) await Turn.WaitAsync();
        try
        {
            if (read.Dropped) return null;
            Interlocked.Increment(ref FileReads);
            // a film that comes and goes under the mouse is read a picture at a time as its decoder goes on: the many that are
            // only passed cost their first few pictures. Any other movie is read whole, so no busy disk holds up its picture
            if (inTurn && packs.OpenRead(archive, entry) is var stream)
            {
                if (stream.CanSeek) return UsmVideo.Open(stream);
                stream.Dispose();
            }
            var file = packs.Read(archive, entry);
            return read.Dropped ? null : UsmVideo.Open(file);
        }
        finally { if (inTurn) Turn.Release(); }
    }

    void Warn(string text) { LastWarning = text; GD.PushWarning(text); }

    public VideoPlayerNode() { Name = "Video"; TextureFilter = TextureFilterEnum.Linear; }

    /// <summary>Reads and demuxes a movie by file name (e.g. "jobPreview_80.usm") from the movie archives; null if absent.</summary>
    public static UsmVideo Load(PackSet packs, string movie)
    {
        var (archive, entry) = MovieFiles.Find(packs, movie);
        return entry == null ? null : UsmVideo.Open(packs.Read(archive, entry));
    }

    /// <summary>VideoPlayer.play(url): starts the movie from the beginning once its file is read on a worker. False if the
    /// movie archives have no such file; a file that then cannot be read or played stops the player with a warning.
    /// An empty name is no movie and stops the player without a warning: the client's VideoPlayer.play prefixes CommonPath.movie
    /// ("..\Movie\"), so the CRI player is asked for the movie folder itself, its open ends as FileNotFound
    /// (VideoPlayerImpl::DecodeHeader, sfr_cri_01.cpp:1808) and the stream only raises NetStream.Play.StreamNotFound (:1485-1490),
    /// with nothing logged (a side popup of kind 1 with no name, as an npc notice of mode 3 can send, shows its frame empty).</summary>
    public bool Play(PackSet packs, string movie, bool loop)
    {
        if (MovieName == movie && Playing) return true;
        Stop();
        MovieName = movie;
        LastWarning = null;
        if (string.IsNullOrEmpty(movie)) return false;
        string archive, entry;
        try { (archive, entry) = MovieFiles.Find(packs, movie); }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException)
        {
            Warn($"movie {movie}: {e.Message}");
            (archive, entry) = (null, null);
        }
        if (entry == null) { Warn($"movie {movie}: not found or not playable"); return false; }
        loadingLoop = loop;
        var read = reading = new Reading();
        bool inTurn = ReadsInTurn;
        loading = Task.Run(() => Read(read, packs, archive, entry, inTurn));
        return true;
    }

    /// <summary>The read is done: its movie starts (from the beginning), or the player stops when it failed.</summary>
    void StartLoaded()
    {
        var task = loading;
        loading = null;
        UsmVideo v = null;
        if (task.IsCompletedSuccessfully) v = task.Result;
        else if (task.Exception?.GetBaseException() is { } e) Warn($"movie {MovieName}: {e.GetType().Name}: {e.Message}");
        if (v == null)
        {
            // as a movie that ended: its owner stops (a cut scene's pane ends, as when Play found no file)
            Stop(); Warn($"movie {MovieName}: not found or not playable");
            finishedRaised = true; Finished?.Invoke();
            return;
        }
        Start(v, loadingLoop, own: true);
    }

    /// <summary>Starts an opened movie.</summary>
    public void Play(UsmVideo video, bool loop) => Start(video, loop, own: false);

    void Start(UsmVideo video, bool loop, bool own)
    {
        Stop();
        playback = new VideoPlayback(video, loop, owns: own);
        ownMovie = own;
        clock = 0;
        finishedRaised = false;
        Visible = true;
        StartSound(video, loop);
    }

    /// <summary>The usm's audio stream (ADX) starts with the picture: a generator player fed from the decoder.</summary>
    void StartSound(UsmVideo video, bool loop)
    {
        if (!video.HasAudio) return;
        loopSound = loop;
        if (SoundVolume <= 0f) { SoundStarted?.Invoke("silent (volume 0)"); return; }
        Ms2.Audio.AdxStream stream;
        try { stream = Ms2.Audio.AdxStream.Open(video.File.Audio[0].Data); }
        catch (Exception e) { SoundStarted?.Invoke($"cannot be decoded ({e.GetType().Name}: {e.Message})"); return; }
        if (stream == null || stream.Length == 0) { SoundStarted?.Invoke("the audio is not standard ADX"); return; }
        soundStream = stream;
        soundPcm = new short[stream.Rate / 10 * stream.Channels];
        soundFrames = new Vector2[stream.Rate / 10];
        soundDone = false;
        soundPushes = 0; soundPushBytes = 0; soundPushMaxMs = 0;
        soundPlayer = new AudioStreamPlayer
        {
            Name = "MovieSound",
            Stream = new AudioStreamGenerator { MixRate = stream.Rate, BufferLength = SoundBuffer },
            VolumeDb = Mathf.LinearToDb(SoundVolume),
        };
        if (SoundBus != null) soundPlayer.Bus = SoundBus;
        AddChild(soundPlayer);
        soundPlayer.Play();
        if (hold) soundPlayer.StreamPaused = true;
        soundOut = (AudioStreamGeneratorPlayback)soundPlayer.GetStreamPlayback();
        FeedSound();
        SoundStarted?.Invoke($"ADX {stream.Rate} Hz x{stream.Channels} {stream.Seconds:F2}s streamed, volume {SoundVolume:F2}");
    }

    /// <summary>Pushes the next decoded chunks (a tenth of a second each, one reused array) while the generator has room for one. Looping
    /// movies start the stream again at its end; a one-shot movie ends its sound with a chunk of silence.</summary>
    void FeedSound()
    {
        if (soundStream == null || soundOut == null || soundDone) return;
        int ch = soundStream.Channels, chunk = soundFrames.Length;
        while (soundOut.GetFramesAvailable() >= chunk)
        {
            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int got = 0;
            while (got < chunk)
            {
                int n = soundStream.Read(soundPcm.AsSpan(got * ch, (chunk - got) * ch));
                if (n == 0)
                {
                    if (!loopSound || soundStream.Position == 0) { soundDone = true; break; }
                    soundStream.Rewind();
                    continue;
                }
                got += n;
            }
            for (int i = 0; i < chunk; i++)
                soundFrames[i] = i < got ? new Vector2(soundPcm[i * ch] / 32768f, soundPcm[i * ch + (ch > 1 ? 1 : 0)] / 32768f) : Vector2.Zero;
            soundOut.PushBuffer(soundFrames);
            soundPushes++;
            soundPushBytes += GC.GetAllocatedBytesForCurrentThread() - alloc0;
            soundPushMaxMs = Math.Max(soundPushMaxMs, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            if (soundDone) break;
        }
    }

    void StopSound()
    {
        if (soundPlayer != null && GodotObject.IsInstanceValid(soundPlayer))
        {
            soundPlayer.Stop();
            soundPlayer.QueueFree();
            SoundStarted?.Invoke($"stopped: {soundPushes} pushes, {soundPushBytes / 1024.0:F0} KB allocated in total, {soundPushMaxMs:F2} ms the longest, {(soundPcm.Length * 2 + soundFrames.Length * 8) / 1024} KB of PCM held");
        }
        soundPlayer = null;
        soundOut = null;
        soundStream = null;
        soundPcm = null;
        soundFrames = null;
    }

    /// <summary>VideoPlayer.stop: ends playback and clears the picture.</summary>
    public void Stop()
    {
        // a read still running is let go: its movie is not started but closed, and a failure it ends with is read (not left to
        // TaskScheduler.UnobservedTaskException when the task is collected)
        loading?.ContinueWith(static t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); else _ = t.Exception; }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        loading = null;
        if (reading != null) reading.Dropped = true;
        reading = null;
        StopSound();
        // the wait for the decoder's frame is only for a movie its owner may read again
        if (ownMovie) playback?.End();
        else playback?.Dispose();
        playback = null;
        ownMovie = false;
        clock = 0;              // the next movie's time stands at 0 while its file is read
        picW = picH = 0;
        // the last frame's planes (a luma texture of the movie's size and two chroma ones) are let go with the picture;
        // the material's references go too, so a stopped player holds no texture until the next movie's first frame; the
        // wrappers are disposed, so the textures go now and not at a later collection
        material?.SetShaderParameter(TexCb, default(Variant));
        material?.SetShaderParameter(TexCr, default(Variant));
        yTex?.Dispose(); cbTex?.Dispose(); crTex?.Dispose();
        yTex = cbTex = crTex = null;
        QueueRedraw();
    }

    /// <summary>Scripted runs: wait for the first frame and show it now.</summary>
    public bool ShowFirstFrame(int timeoutMs = 2000)
    {
        if (loading != null)
        {
            try { if (!loading.Wait(timeoutMs)) return false; }
            catch (AggregateException) { }      // the read failed: StartLoaded stops the player
            StartLoaded();
        }
        if (playback == null || !playback.WaitFirstFrame(timeoutMs)) return false;
        if (playback.Update(clock) is { } f) Upload(f);
        return picW > 0;
    }

    public override void _Process(double delta)
    {
        if (loading != null)
        {
            if (!loading.IsCompleted) return;
            StartLoaded();      // and its first frame now, as for a movie started by this frame's Play
        }
        if (playback == null || Hold && HasFrame) return;
        clock += delta;
        FeedSound();
        var f = playback.Update(clock);
        if (f != null)
        {
            Upload(f);
            if (soundStream == null) clock = playback.Settle(clock);     // with a sound the picture runs after it instead
        }
        else if (playback.Finished && !finishedRaised)
        {
            finishedRaised = true;
            Finished?.Invoke();
        }
    }

    void Upload(YuvFrame f)
    {
        Plane(ref yTex, f.Y, f.LumaStride, f.LumaHeight);
        Plane(ref cbTex, f.Cb, f.ChromaStride, f.ChromaHeight);
        Plane(ref crTex, f.Cr, f.ChromaStride, f.ChromaHeight);
        if (material == null)
        {
            shader ??= GD.Load<Shader>("res://shaders/yuv_video.gdshader");
            material = new ShaderMaterial { Shader = shader };
            Material = material;
        }
        material.SetShaderParameter(TexCb, cbTex);
        material.SetShaderParameter(TexCr, crTex);
        picW = f.Width; picH = f.Height;
        QueueRedraw();
    }

    /// <summary>A new Image each frame: with a separate render thread the texture's create and update keep a reference to the
    /// image and read it later, so a reused image (SetData) could be rewritten before the read. The wrapper is let go at once
    /// (the queued update holds its own reference; the texture keeps none), so no plane's pixels stay in memory between frames.</summary>
    static void Plane(ref ImageTexture tex, byte[] data, int w, int h)
    {
        using var next = Image.CreateFromData(w, h, false, Image.Format.L8, data);
        if (tex == null || tex.GetWidth() != w || tex.GetHeight() != h) { tex?.Dispose(); tex = ImageTexture.CreateFromImage(next); }
        else tex.Update(next);
    }

    public override void _Draw()
    {
        if (picW <= 0 || yTex == null) return;
        DrawTextureRectRegion(yTex, new Rect2(Vector2.Zero, size), new Rect2(0, 0, picW, picH));
    }

    public override void _ExitTree()
    {
        Stop();
        base._ExitTree();
    }
}
