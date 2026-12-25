using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Flow;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Contracts;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/music_route.tscn, with --options-file): the music across the scene changes that load
/// another map. The client's music has one owner, CSoundEventMgr; every map load (the login map's LoadMap(1),
/// worldservice_1.cpp:3309-3313; the select map's and a field's) reaches FUN_141bc7b80 (worldservice_1.cpp:3368,
/// :4852-4873), which calls PlayMusic (@0x14177c100, soundeventmgr.cpp:1151-1203) only when the map has a bgm, and PlayMusic
/// prompts a cue only when it is another one. So on every leg the voices from before go on into the next scene's audio:
/// on the same cue they keep playing from where they were, on another cue they fade out under the new one, and on a map
/// with no bgm the cue playing goes on. No music player may play anywhere but under the audio that holds the music.
/// The legs: login -> character select, select -> the server list's login (OnSceneLobbyServer), login -> select again,
/// select -> a field, a field change to a map with another cue, a field change to a map with no bgm.
/// --music-maps CUE_MAP,NOBGM_MAP picks the two field maps (else the first field maps of the data that fit);
/// --music-shots DIR saves pictures. Quits with 0 when all of that holds, else 1.
/// </summary>
public partial class MusicRouteCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MusicRouteDriver());
        GameFlow.Start(GetTree());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene changes.</summary>
public partial class MusicRouteDriver : Node
{
    string shotDir;
    int failures;
    int cueMap, noBgmMap;

    void Fail(string what) { failures++; GD.Print("music route: FAIL " + what); }

    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(System.Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }
    GameFlow Flow => GetTree().Root.GetNodeOrNull<GameFlow>("GameFlow");

    void Shot(string name)
    {
        if (shotDir == null) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, name));
    }

    /// <summary>The music voices an audio holds before a scene change: the playing players, their position and stream.</summary>
    sealed class Before
    {
        public FieldAudio Audio;
        public int Cue;
        public string Segment;
        public readonly Dictionary<ulong, (double Position, object Sound)> Playing = new();
    }

    static Before Take(FieldAudio audio)
    {
        var b = new Before { Audio = audio, Cue = audio.BgmCue, Segment = audio.BgmName };
        foreach (var n in audio.GetChildren())
            if (n is MusicVoice { Playing: true } p && p.Bus == SoundBuses.Music) b.Playing[p.GetInstanceId()] = (p.Position, p.Sound);
        return b;
    }

    /// <summary>Every playing music player in the tree.</summary>
    List<MusicVoice> AllPlayingMusic()
    {
        var all = new List<MusicVoice>();
        var stack = new Stack<Node>();
        stack.Push(GetTree().Root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n is MusicVoice { Playing: true } p && p.Bus == SoundBuses.Music) all.Add(p);
            foreach (var c in n.GetChildren()) stack.Push(c);
        }
        return all;
    }

    /// <summary>No music player plays outside the audio that holds the music (a carried voice left under the voice node, or
    /// the old scene's audio, beside the new cue).</summary>
    bool OnlyHolderPlays(string leg, bool report)
    {
        var holder = FieldAudio.Instance;
        var stray = AllPlayingMusic().Where(p => holder == null || p.GetParent() != holder).ToList();
        if (stray.Count == 0) return true;
        if (report)
            Fail($"{leg}: {stray.Count} music players play outside the audio that holds the music ({holder?.Name}): " +
                 string.Join(", ", stray.Select(p => $"{p.GetParent()?.Name}/{p.Name} at {p.Position:F2} s")));
        return false;
    }

    /// <summary>Waits until the music an audio plays has settled: past the cue's start and a few seconds into a segment, so a
    /// restart shows as the music going back, and no segment decode is still running.</summary>
    async System.Threading.Tasks.Task<bool> Settle(string where)
    {
        if (!await Until(() => FieldAudio.Instance is { MusicPlaying: true }, 3000)) { Fail($"no music plays {where}"); return false; }
        ulong heard = Time.GetTicksMsec();
        if (!await Until(() => Time.GetTicksMsec() - heard > 8000 && FieldAudio.Instance is { MusicPlaying: true } a && a.MusicPosition > 3.0, 3000))
        { Fail($"the music stopped {where}"); return false; }
        return true;
    }

    /// <summary>The voices from before the change went on into the audio that holds the music now: on the same cue they still
    /// play, from no earlier a position; on another cue they fade out under the new cue, and once the fade is over none of
    /// them plays the old stream.</summary>
    async System.Threading.Tasks.Task Handed(string leg, Before b)
    {
        var now = FieldAudio.Instance;
        var kept = new List<(MusicVoice Player, double Position, object Sound)>();
        foreach (var (id, was) in b.Playing)
            if (InstanceFromId(id) is MusicVoice p && IsInstanceValid(p) && p.GetParent() == now) kept.Add((p, was.Position, was.Sound));
        GD.Print($"music route: {leg}: cue {b.Cue} {b.Segment} -> cue {now.BgmCue} {now.BgmName} at {now.MusicPosition:F2} s, " +
                 $"{kept.Count} of {b.Playing.Count} voices from before under {now.Name}, crossfading {now.MusicCrossfading}");
        // over the next 2 s (and the whole crossfade), no voice may play beside the ones of the audio that holds the music
        bool clean = true;
        ulong t0 = Time.GetTicksMsec();
        bool overlap = kept.Count > 0 && now.BgmCue != b.Cue;
        long fadedAt = -1;
        for (int f = 0; f < 1200; f++)
        {
            if (clean) clean = OnlyHolderPlays(leg, true);
            if (fadedAt < 0 && (!overlap || (!now.MusicCrossfading && kept.All(k => !IsInstanceValid(k.Player) || !k.Player.Playing || k.Player.Sound != k.Sound))))
                fadedAt = (long)(Time.GetTicksMsec() - t0);
            if (f >= 120 && fadedAt >= 0) break;
            await Frames(1);
        }
        bool faded = fadedAt >= 0;
        if (kept.Count == 0) { Fail($"{leg}: no voice from before went on into {now.Name}: the music was cut and started again"); return; }
        if (now.BgmCue == b.Cue)
        {
            var playing = kept.Where(k => k.Player.Playing).ToList();
            if (playing.Count == 0) Fail($"{leg}: the same cue {b.Cue}, but no voice from before still plays");
            foreach (var k in playing)
                if (now.BgmName == b.Segment && k.Player.Sound == k.Sound && k.Player.Position < k.Position)
                    Fail($"{leg}: {k.Player.Name} went back from {k.Position:F2} s to {k.Player.Position:F2} s");
            GD.Print($"music route: {leg}: cue {b.Cue} goes on ({playing.Count} voices playing, watched {Time.GetTicksMsec() - t0} ms)");
            return;
        }
        GD.Print($"music route: {leg}: crossfade from cue {b.Cue} to {now.BgmCue} {(faded ? $"over after {fadedAt} ms" : "NOT over after 1200 frames")}");
        if (!faded) Fail($"{leg}: cue {b.Cue} still plays under cue {now.BgmCue} after the crossfade");
        if (now.BgmCue == b.Cue || !now.MusicPlaying) Fail($"{leg}: cue {now.BgmCue} does not play after the crossfade");
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--music-shots") shotDir = args[i + 1];
            if (args[i] == "--music-maps" && args[i + 1].Split(',') is [var m1, var m2]) { int.TryParse(m1, out cueMap); int.TryParse(m2, out noBgmMap); }
        }

        // login: its music settles
        if (!await Until(() => Flow?.Current == GameFlow.State.Login && GetTree().CurrentScene is LoginScene s && s.Controller.Host?.Entity != null, 3000)) { Done("no login scene"); return; }
        if (!await Settle("at login")) { Done(null); return; }
        Shot("01_login.png");

        // 1. login -> character select
        if (!await ToSelect("login -> select")) { Done(null); return; }
        Shot("02_select.png");

        // 2. select -> the server list's login (the dialog's server list button, the movie's OnSceneLobbyServer)
        if (!await Settle("at character select")) { Done(null); return; }
        var b = Take(FieldAudio.Instance);
        var list = (CharacterListScene)GetTree().CurrentScene;
        if (!list.Controller.OnCallback("OnSceneLobbyServer", System.Array.Empty<object>())) { Done("the dialog took no OnSceneLobbyServer"); return; }
        if (!await Until(() => GetTree().CurrentScene is LoginScene && FieldAudio.Instance is { } a && a != b.Audio && a.MusicPlaying, 3000)) { Done("no return to login with music"); return; }
        // the old scene's audio leaves a few frames after the login audio opens (the carried voice must not stay beside the
        // login cue, nor the old scene's own)
        await Handed("select -> login", b);
        OnlyHolderPlays("select -> login, after the hand-over", true);
        Shot("03_login_again.png");

        // 3. login -> select again
        if (!await Settle("at login again")) { Done(null); return; }
        if (!await ToSelect("login -> select again")) { Done(null); return; }

        // 4. select -> a field (Enter on the list: onEnterKey -> clickStart -> OnGameStart)
        if (!await Settle("at character select again")) { Done(null); return; }
        b = Take(FieldAudio.Instance);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
        if (!await Until(() => Flow.Current == GameFlow.State.Game && Field.LoadComplete && FieldAudio.Instance is { } a && a != b.Audio, 6000)) { Done("the game state was never reached"); return; }
        await Frames(10);
        Shot("04_field.png");
        await Handed("select -> field", b);
        OnlyHolderPlays("select -> field", true);

        // 5. a field change to a map with another cue: the carry, then the crossfade
        var packs = PackSet.Shared(Settings.DataDir);
        var fev = FieldAudio.Instance.Library?.Fev;
        if (!await Settle("in the first field")) { Done(null); return; }
        int here = FieldAudio.Instance.BgmCue;
        if (cueMap == 0) cueMap = PickMap(packs, c => c != 0 && c != here && fev?.GetMusicCue(c) != null);
        if (noBgmMap == 0) noBgmMap = PickMap(packs, c => c == 0);
        GD.Print($"music route: field maps: {cueMap} (cue {FieldAudio.FieldBgmById(packs, cueMap).BgmId}), {noBgmMap} (no bgm)");
        if (cueMap == 0) Fail("no field map with another cue in the data");
        else if (!await MoveTo(cueMap, "field -> another cue")) { Done(null); return; }

        // 6. a field change to a map with no bgm: the cue playing goes on
        if (noBgmMap == 0) Fail("no field map with no bgm in the data");
        else
        {
            if (!await Settle("in the second field")) { Done(null); return; }
            if (!await MoveTo(noBgmMap, "field -> no bgm")) { Done(null); return; }
        }
        Done(null);
    }

    /// <summary>Login -> character select (the login dialog's OnConnect): the login audio's voices go on into the select map's audio.</summary>
    async System.Threading.Tasks.Task<bool> ToSelect(string leg)
    {
        var b = Take(FieldAudio.Instance);
        if (b.Audio.Name != "LoginAudio") Fail($"{leg}: the music is held by {b.Audio.Name}, not the login audio");
        UiBridge.Raise(UILoginDialogContract.Movie, UILoginDialogContract.ToHost.OnConnect);
        if (!await Until(() => GetTree().CurrentScene is CharacterListScene { ListReady: true } && FieldAudio.Instance is { } a && a != b.Audio, 6000))
        { Done($"{leg}: character select never took input"); return false; }
        await Frames(10);
        await Handed(leg, b);
        OnlyHolderPlays(leg, true);
        return true;
    }

    async System.Threading.Tasks.Task<bool> MoveTo(int map, string leg)
    {
        var b = Take(FieldAudio.Instance);
        Ms2Godot.World.FieldContents.ServerMove(GetTree(), map);
        if (!await Until(() => FieldAudio.Instance is { } a && a != b.Audio && Field.LoadComplete, 6000)) { Done($"{leg}: map {map} never loaded"); return false; }
        await Frames(10);
        Shot($"05_field_{map}.png");
        await Handed(leg, b);
        OnlyHolderPlays(leg, true);
        return true;
    }

    /// <summary>The first field map (ids 2000000-2999999, else any) whose bgm fits and whose xblock the data has.</summary>
    static int PickMap(PackSet packs, System.Func<int, bool> want)
    {
        var root = FieldData.Document(packs)?.Root;
        if (root == null) return 0;
        int current = Session.List()[Session.SelectedIndex].User.MapA, any = 0;
        foreach (var fd in root.Elements("fieldData"))
        {
            int id = (int?)fd.Attribute("id") ?? 0;
            if (id <= 1 || id == current) continue;
            bool field = id is >= 2000000 and < 3000000;
            if (!field && any != 0) continue;
            if (!want(FieldBgmSpec.Parse(Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd)?.Element("bgm")).BgmId)) continue;
            string x = FieldData.XBlockOf(packs, id);
            if (x == null || !packs.Exists(XBlock.Archive, $"xblock/{x.ToLowerInvariant()}.xblock")) continue;
            if (field) return id;
            any = id;
        }
        return any;
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"music route: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
