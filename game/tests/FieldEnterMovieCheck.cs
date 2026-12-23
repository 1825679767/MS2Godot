using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_enter_movie.tscn, with game data): the field enter's transition movie (CUIService::PlayCurrentCutScene
/// at the end of a field's load, UICutSceneMovie::PlayDefaultScene, table/loadingimage.xml by the field entered and the map left). It
/// opens the HUD offline and moves through FieldContents.ServerMove: to 3000014, then to 2000146 (Common/shadow_to_normal.usm plays in
/// the usm layer with no cut scene id; its skip stops it at once and sends nothing), back to 3000014 (Common/normal_to_shadow.usm, left
/// to play into the next move), to 2000062 (no row for it from 3000014: nothing), to 2000350 and on to 2000189, then 2000158
/// (Common/GoldusElevatorUP.usm). At each move it reads what the loading screen was started with (UILoadingProgress::StartProgress): no
/// picture before a transition movie, the bgMask of the field left (2000350 has one), and the input device of now (mouse control is
/// switched on on the way). At the end the last movie's path plays again over itself: the player starts it from its beginning.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldEnterMovieCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FieldEnterMovieDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class FieldEnterMovieDriver : Node
{
    static readonly (int Map, string Movie)[] Route =
    {
        (3000014, null), (2000146, "Common/shadow_to_normal.usm"), (3000014, "Common/normal_to_shadow.usm"), (2000062, null),
        (2000350, null), (2000189, null), (2000158, "Common/GoldusElevatorUP.usm"),
    };
    HudScene hud;
    CutSceneMovie movie;
    int stage = -1, wait, sends, failures, moves, masks;
    double replayedAt = -1;     // the player's clock when the last movie was played again
    readonly ulong startMs = Time.GetTicksMsec();

    void Fail(string what) { failures++; GD.Print("field enter movie: FAIL " + what); }

    bool Settled() => Field.LoadComplete && GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Portals: not null };

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 480_000) { Fail($"timed out at stage {stage}"); Finish(); return; }
        if (replayedAt >= 0) { Replayed(); return; }
        if (stage == -1)
        {
            if (GetTree().CurrentScene is not HudScene h || !Settled()) return;
            if (++wait < 30) return;
            hud = h; wait = 0;
            hud.OfflineCutSceneMovie = movie = new CutSceneMovie(_ => sends++) { Layers = MovieLayerHost.Layers };
            Move();
            return;
        }
        if (!Settled() || hud.FieldMoves != moves) { wait = 0; return; }
        if (++wait < 20) return;
        wait = 0;
        var (map, expected) = Route[stage];
        string seen = hud.LastFieldEnterMovie;
        GD.Print($"field enter movie: move {stage + 1} to {map}: {seen}; playing {movie.IsPlaying} path {movie.Path} id {movie.CutSceneId} usm layer {hud.CutSceneVideoShown}");
        if (!seen.StartsWith($"field {map} ")) Fail($"move {stage + 1}: the check ran for another field: {seen}");
        Loading(map, expected);
        if (expected == null)
        {
            if (!seen.EndsWith(": none")) Fail($"move {stage + 1} to {map}: a movie played: {seen}");
        }
        else
        {
            if (!seen.EndsWith(": " + expected)) Fail($"move {stage + 1} to {map}: expected {expected}, got {seen}");
            if (!movie.IsPlaying || movie.Path != expected) Fail($"move {stage + 1}: the movie does not play ({movie.Path})");
            if (movie.CutSceneId != 0) Fail($"move {stage + 1}: the movie has the cut scene id {movie.CutSceneId}");
            if (!hud.CutSceneVideoShown) Fail($"move {stage + 1}: the usm layer is not shown");
            if (stage == 1)
            {
                movie.Exit();      // the skip: no cut scene id, so it stops at once and sends nothing
                if (movie.IsPlaying || sends != 0) Fail($"the skip left the movie playing ({movie.IsPlaying}) or sent ({sends})");
            }
        }
        if (stage == Route.Length - 1)
        {
            replayedAt = Math.Max(0, hud.CutSceneVideoTimeScripted);
            if (replayedAt <= 0) Fail("the last movie's clock does not run");
            movie.PlayDefaultScene(movie.Path);
            return;
        }
        Move();
    }

    /// <summary>The frames after the same path was played again: the clock went back to the start.</summary>
    void Replayed()
    {
        if (++wait < 3) return;
        double now = hud.CutSceneVideoTimeScripted;
        GD.Print($"field enter movie: the same path again: clock {replayedAt:F2} s -> {now:F2} s");
        if (now >= replayedAt) Fail($"the same path played again did not start from its beginning ({replayedAt:F2} s -> {now:F2} s)");
        movie.Stop();
        Finish();
    }

    /// <summary>What StartProgress was sent for the move just made.</summary>
    void Loading(int map, string expected)
    {
        var s = Ms2.Ui.LoadingProgressController.LastStarted;
        if (s == null) { Fail($"move {stage + 1}: no loading screen was started"); return; }
        string mask = stage == 0 ? s.MaskPath : Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Route[stage - 1].Map)?.BgMask ?? "";
        string device = GameOptions.MouseControl.Value ? "mouse" : "keyboard";
        GD.Print($"field enter movie: loading screen: picture '{s.FilePath}' mask '{s.MaskPath}' guide {s.ShowGuideType}");
        if (expected != null && s.FilePath != "") Fail($"move {stage + 1} to {map}: the picture {s.FilePath} before the transition movie, want the screenshot");
        if (s.MaskPath != mask) Fail($"move {stage + 1} to {map}: mask '{s.MaskPath}', want '{mask}' (the field left)");
        if (stage > 0 && mask != "") masks++;
        if (s.ShowGuideType != device) Fail($"move {stage + 1} to {map}: guide type {s.ShowGuideType}, want {device}");
    }

    void Move()
    {
        stage++;
        GameOptions.MouseControl.Value = stage is 3 or 4;
        moves = hud.FieldMoves + 1;
        FieldContents.ServerMove(GetTree(), Route[stage].Map);
    }

    void Finish()
    {
        if (masks == 0) Fail("no field with a bgMask was left");
        GD.Print("field enter movie: " + (failures == 0 ? "OK" : $"FAIL {failures}") + $", {stage + 1} moves, sends {sends}");
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }
}
