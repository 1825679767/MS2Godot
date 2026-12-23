using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/music_hand_over.tscn): the login music's opening piece ends in the frame the login screen hands
/// its music over (<see cref="FieldAudio.HandOverMusic"/>). The first hand-over makes the node the music waits under, which
/// joins the tree only at the end of that frame, and a player outside the tree starts nothing: the cue's next piece must
/// start once it has joined, and play on in the next scene's audio. Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class MusicHandOverCheck : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    string fail;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fail = $"{e.InnerException ?? e}"; }
        GD.Print($"music hand over check: {(fail == null ? "OK" : "FAIL " + fail)}");
        GetTree().Quit(fail == null ? 0 : 1);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    static MusicVoice Playing(Node under) => under?.GetChildren().OfType<MusicVoice>().FirstOrDefault(v => v.Playing);

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var login = new FieldAudio();
        AddChild(login);
        if (!login.Open(Settings.DataDir, packs)) { fail = "no sound bank"; return; }
        var spec = FieldAudio.FieldBgmById(packs, 8);
        login.PlayMapBgm(spec);
        // the opening piece plays and the piece after it is here
        int Pieces() => ((ICollection)typeof(FieldAudio).GetField("cueSegments", Private).GetValue(login)).Count;
        ulong t0 = Time.GetTicksMsec();
        while ((Playing(login) == null || Pieces() < 2) && Time.GetTicksMsec() - t0 < 40000) await Frames(1);
        if (Playing(login) is not { Streamed: true } voice || Pieces() < 2) { fail = $"cue {spec.BgmId}: no opening piece with a next one ({Pieces()} pieces)"; return; }
        object opening = voice.Sound;

        login.HandOverMusic();
        if (voice.IsInsideTree()) { fail = "the voice is in the tree in the frame of the hand-over: nothing to check"; return; }
        typeof(MusicVoice).GetMethod("OnStreamDrained", Private).Invoke(voice, new object[] { voice.Feed.Generation });
        await Frames(3);
        var parked = Playing(GetTree().Root.GetNodeOrNull("MusicVoices"));
        if (parked == null) { fail = $"cue {spec.BgmId} is silent after its opening piece ended in the hand-over's frame"; return; }
        if (ReferenceEquals(parked.Sound, opening)) { fail = "the opening piece plays again"; return; }

        var lobby = new FieldAudio();
        AddChild(lobby);
        lobby.Open(Settings.DataDir, packs);
        lobby.PlayMapBgm(spec);
        await Frames(3);
        if (Playing(lobby) != parked) fail = "the next scene does not play the piece on";
        lobby.StopMusic();
    }
}
