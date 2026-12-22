using System.Linq;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cut_scene_movie_subtitle.tscn, with game data): a usm cut scene movie's subtitle cues reach the pane's
/// VideoPlayer as the client's NetStream hands them over (VideoProviderNetStream::SendSubtitle @0x140025990 runs the client object's
/// onSubtitle with the cue's key), and the field shows the string table's caption, not the key (NiGFxLocalizeManager::LoadStringTables
/// @0x1422eb940 loads usmSubtitleText.xml into the Flash translator's map, FontTranslator::Translate @0x1422f9d10). It opens the HUD
/// offline and plays common\KiliansTruth.usm (or <c>-- --movie=&lt;path&gt;</c>) on the HUD's own movie state, then watches the first
/// cues (<c>-- --all-cues</c>: every cue until the movie ends). The field must span the stage (the client's setStageSize gets the
/// stage size). A cue whose key the loaded string tables lack shows nothing, not its key (CutSceneMovieController.Subtitle: the GMS2
/// tables have no KiliansTruth_caption keys); scenes.tsv plays a second movie, whose captions both
/// data sets have, with <c>-- --captions</c>: there a cue without a caption fails.
/// Quits with 0 when every cue seen shows its caption, or nothing for a key without one, else 1.
/// </summary>
public partial class CutSceneMovieSubtitleCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CutSceneMovieSubtitleDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class CutSceneMovieSubtitleDriver : Node
{
    static readonly bool AllCues = OS.GetCmdlineUserArgs().Contains("--all-cues");
    static readonly bool NeedCaptions = OS.GetCmdlineUserArgs().Contains("--captions");
    static readonly string Path = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--movie="))?["--movie=".Length..] ?? "common\\KiliansTruth.usm";
    HudScene hud;
    CutSceneMovie movie;
    int stage, wait, seen, blank;
    string lastCue = "";
    readonly ulong startMs = Time.GetTicksMsec();

    void Finish(bool ok, string what)
    {
        GD.Print("cut scene movie subtitle: " + (ok ? "OK " : "FAIL ") + what);
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > (AllCues ? 900_000UL : 300_000UL)) { Finish(false, $"timed out at stage {stage}, {seen} cues seen"); return; }
        if (stage == 0)
        {
            if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
            if (++wait < 30) return;
            hud = h;
            MovieLayerHost.Layers.EnterCutScene();
            hud.OfflineCutSceneMovie = movie = new CutSceneMovie(_ => { }) { Layers = MovieLayerHost.Layers };
            movie.Start(Path, 1);
            stage = 1;
            return;
        }
        if (!movie.IsPlaying) { Finish(seen > 0, $"the movie ended, {seen} cues seen"); return; }
        if (hud.CutSceneSubtitleScripted() is not { } s || s.Cue.Length == 0 || s.Cue == lastCue) return;
        lastCue = s.Cue;
        seen++;
        GD.Print($"cut scene movie subtitle: cue {s.Cue} text=\"{s.Text}\" drawn=\"{s.Drawn}\" at {s.Bounds}");
        // the drawn html, not the text: a key kept as the field's html is drawn raw while the text holds the caption
        if (s.Drawn.Contains(s.Cue) || s.Text.Contains(s.Cue)) { Finish(false, $"cue {s.Cue} shows its key \"{s.Drawn}\""); return; }
        bool caption = UiAssets.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Str(s.Cue) != s.Cue;
        if (!caption) blank++;
        if (!caption && NeedCaptions) { Finish(false, $"the string tables have no caption for cue {s.Cue}"); return; }
        if (caption != (s.Text.Length > 0)) { Finish(false, caption ? $"cue {s.Cue} shows nothing" : $"cue {s.Cue} has no caption and shows \"{s.Text}\""); return; }
        if (!s.Spans) { Finish(false, $"cue {s.Cue}: the field at {s.Bounds} does not span the stage"); return; }
        if (seen >= 3 && !AllCues) Finish(true, $"{Path}: {seen - blank} cues show their captions, {blank} without one show nothing");
    }
}
