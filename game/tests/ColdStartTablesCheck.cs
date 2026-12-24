using System.Linq;
using Godot;
using Ms2.Formats.Cache;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/cold_start_tables.tscn, in a new user folder): the game scene started on its own, no setup step before it. The
/// scene builds the tables before it reads one (<see cref="DataCache.BuildTablesOnce(Ms2.Formats.Pack.PackSet)"/>); none may be parsed on its
/// first use on the main thread, neither before the field's load nor after it. The pack indexes and the movies' layouts are named apart:
/// they are no tables of the client. With MS2_PERF_GATE set the perf gate's session goes on (its windows' first opens are counted too, and it
/// quits itself); without it the check ends 300 frames after the load.
/// </summary>
public partial class ColdStartTablesCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ColdStartTablesDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class ColdStartTablesDriver : Node
{
    const double LoadSeconds = 900;
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    readonly bool gate = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("MS2_PERF_GATE"));
    int after = -1;
    bool told;

    public override void _Process(double delta)
    {
        if (after < 0)
        {
            if (GetTree().CurrentScene is HudScene && Field.LoadComplete)
            {
                after = 0;
                GD.Print($"cold start tables: field loaded after {clock.Elapsed.TotalSeconds:F1} s; parsed on the main thread so far: {Names(CacheStore.FirstUsePiecesHere().Where(p => !NoTable(p)).ToArray())}");
            }
            else if (clock.Elapsed.TotalSeconds > LoadSeconds) { GD.Print("cold start tables: FAIL the field did not load"); told = true; GetTree().Quit(1); }
            return;
        }
        if (++after == 300 && !gate) GetTree().Quit(Tell() ? 0 : 1);
    }

    public override void _ExitTree() => Tell();

    bool Tell()
    {
        var all = CacheStore.FirstUsePiecesHere();
        var here = all.Where(p => !NoTable(p)).ToArray();
        if (told) return here.Length == 0;
        told = true;
        GD.Print($"cold start tables: parsed on first use, on any thread: {Names(CacheStore.FirstUsePieces())}");
        GD.Print($"cold start tables: pack indexes and movie layouts read on the main thread: {all.Length - here.Length}");
        GD.Print(here.Length == 0 ? "cold start tables: PASS" : $"cold start tables: FAIL parsed on the main thread: {Names(here)}");
        return here.Length == 0;
    }

    static bool NoTable(string piece) => piece.StartsWith("index-", System.StringComparison.Ordinal) || piece.StartsWith("layout-", System.StringComparison.Ordinal);

    static string Names(string[] pieces) => pieces.Length == 0 ? "none" : string.Join(", ", pieces.Distinct());
}
