using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/mid_load_move.tscn): while a field's <see cref="FieldContents"/> is in the scene tree
/// running <see cref="FieldContents.PrepareAsync"/> (before <see cref="FieldContents.FinishStart"/>), it must not
/// publish to <see cref="FieldContents.Group"/> / <see cref="FieldContents.Current"/> or report
/// <see cref="FieldContents.SettleDone"/>. A second portal (<see cref="FieldContents.ServerMove"/>) and a logout
/// (<see cref="FieldContents.LeaveForLogin"/>) arriving mid-PrepareAsync must not latch onto the unfinished contents,
/// and cancellation during <see cref="FieldContents.PrepareAsync"/> must propagate <see cref="OperationCanceledException"/>.
/// A field that is built while the session goes back to the login server is not entered: its screen becomes the return's and holds the
/// input until the return ends. Also verifies <see cref="LoadingMovie.Stop"/> with <c>fade: false</c> cancels an in-flight <c>Stop(true)</c>.
/// Quits with 0 when every check passes, else 1.
/// </summary>
public partial class MidLoadMoveCheck : Node
{
    int failures;

    void Check(bool ok, string msg)
    {
        if (ok) { GD.Print("mid load move: ok - " + msg); return; }
        failures++;
        GD.Print("mid load move: FAIL - " + msg);
    }

    public override async void _Ready()
    {
        try
        {
            await RunChecks();
        }
        catch (Exception ex)
        {
            failures++;
            GD.Print("mid load move: FAIL exception: " + ex);
        }
        GD.Print($"mid load move: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task RunChecks()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var assets = AssetIndex.For(packs);
        var flats = new FlatLibrary(packs);
        string xblock = FieldData.XBlockOf(packs, 2000001) ?? "02000001_in";
        var fullMap = FieldMap.Load(packs, flats, xblock);

        // Keep a tiny slice of real entities (1 actor + 2 spawn-point NPCs) so PrepareAsync yields quickly inside
        // Props, PlaceActorsSteps, SpawnNpcsSteps, and NpcPresence.BuildSteps on both KMS and GMS2 data sets.
        var slice = new List<FieldEntity>();
        int actors = 0, npcs = 0;
        foreach (var e in fullMap.Entities)
        {
            if (actors < 1 && (e.ModelName == "MS2Actor" || e.HasMixin("Actor")))
            {
                slice.Add(e);
                actors++;
            }
            else if (npcs < 2 && e.HasMixin("SpawnPointNPC") && e.Bool("IsSpawnOnFieldCreate", true) && e.Bool("IsVisible", true))
            {
                slice.Add(e);
                npcs++;
            }
            if (actors >= 1 && npcs >= 2) break;
        }
        var map = new FieldMap { XBlockName = fullMap.XBlockName, Entities = slice };

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        var movingField = typeof(FieldContents).GetField("moving", Private);

        var player = new Player { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(player);
        var contents = new FieldContents(packs, builder, assets);
        AddChild(contents);

        // 1. Mid-PrepareAsync: pause on the first budget yield and verify Group, Current, SettleDone, Map, LeaveForLogin, and ServerMove.
        var enteredMidLoad = new TaskCompletionSource<bool>();
        var resumeMidLoad = new TaskCompletionSource<bool>();
        int yieldCount = 0;
        Task prepareTask = contents.PrepareAsync(map, map.XBlockName, player, offline: true, budget: async () =>
        {
            if (++yieldCount == 1)
            {
                enteredMidLoad.TrySetResult(true);
                await resumeMidLoad.Task;
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        });

        await enteredMidLoad.Task;

        Check(GetTree().GetFirstNodeInGroup(FieldContents.Group) == null,
            "unfinished FieldContents is not in FieldContents.Group during PrepareAsync");
        Check(FieldContents.Current == null,
            "FieldContents.Current is null during PrepareAsync");
        Check(!contents.SettleDone,
            "SettleDone is false during PrepareAsync");
        Check(contents.Map == null,
            "Map is null during PrepareAsync");

        // Logout arriving mid-PrepareAsync must not invoke CoverLeave on the unfinished contents.
        FieldContents.LeaveForLogin(GetTree(), 2);
        bool movingAfterLogout = (bool)movingField.GetValue(contents);
        Check(!movingAfterLogout,
            "LeaveForLogin mid-PrepareAsync does not start CoverLeave on unfinished FieldContents");

        // Second portal arriving mid-PrepareAsync must not invoke BeginMove on the unfinished contents;
        // instead it takes the mid-load ServerMove path and polls ready().
        int readyPolls = 0;
        bool cancelServerMove = false;
        FieldContents.ServerMove(GetTree(), 2000062, ready: () => { readyPolls++; return false; }, abandoned: () => cancelServerMove);
        bool movingAfterSecondPortal = (bool)movingField.GetValue(contents);
        Check(!movingAfterSecondPortal,
            "ServerMove mid-PrepareAsync does not latch BeginMove onto unfinished FieldContents");
        Check(readyPolls > 0,
            "ServerMove mid-PrepareAsync takes the mid-load polling path immediately");
        cancelServerMove = true;

        resumeMidLoad.TrySetResult(true);
        await prepareTask;

        // 2. Cancellation inside SpawnNpcsSteps must propagate OperationCanceledException (not be swallowed by catch (Exception)).
        var cancelContents = new FieldContents(packs, builder, assets);
        AddChild(cancelContents);
        int cancelYields = 0;
        bool propagatedCancel = false;
        try
        {
            await cancelContents.PrepareAsync(map, map.XBlockName, player, offline: true, budget: () =>
            {
                // Yield 1 is Props.Build, yield 2 is PlaceActorsSteps (1 actor), yield 3 is inside SpawnNpcsSteps.
                if (++cancelYields >= 3) throw new OperationCanceledException();
                return Task.CompletedTask;
            });
        }
        catch (OperationCanceledException)
        {
            propagatedCancel = true;
        }
        Check(propagatedCancel,
            "OperationCanceledException inside PrepareAsync npc/mob/presence try blocks propagates");

        // 3. FinishStart publishes Group, Current, and SettleDone cleanly. The logout of step 1 still runs.
        Travel.Pending = new Travel.Move(2000001, map.XBlockName, 0, 0);
        contents.FinishStart(map, map.XBlockName, player, offline: true);
        Check(GetTree().GetFirstNodeInGroup(FieldContents.Group) == contents,
            "FinishStart adds FieldContents to FieldContents.Group");
        Check(FieldContents.Current == contents,
            "FinishStart sets FieldContents.Current");
        Check(contents.SettleDone,
            "a field built during the return to the login server does not settle");
        var loading = (LoadingMovie)typeof(FieldContents).GetField("loading", Private).GetValue(contents);
        Check((bool)movingField.GetValue(contents) && loading is { Active: true, ShowsMove: true } && Ms2.Ui.FieldMoveCover.Up,
            "its screen is the return's");
        ulong until = Time.GetTicksMsec() + 3000;       // longer than the settle, its frame and the 500 ms fade
        while (Time.GetTicksMsec() < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(loading is { Active: true, Stopping: false } && Ms2.Ui.FieldMoveCover.Up,
            "the screen and the input lock stay while the return connects");
        FieldContents.LeaveEnded();
        Ms2.Ui.FieldMoveCover.Lower();

        // 4. LoadingMovie.Stop(false) cancels an in-flight Stop(true) and clears MaxAdvanceDelta.
        var movie = new LoadingMovie(FieldContents.Ui(packs), new Vector2I(1280, 720));
        AddChild(movie);
        var viewField = typeof(LoadingMovie).GetField("view", Private);
        var view = viewField?.GetValue(movie) as As3View;
        movie.Start(null, null, "", false, true, false);
        movie.Stop(true);
        Check(movie.Active && movie.Stopping && (view == null || view.MaxAdvanceDelta > 0),
            "LoadingMovie.Stop(true) enters stopping state with reveal delta cap");
        movie.Stop(false);
        Check(!movie.Active && !movie.Stopping && (view == null || view.MaxAdvanceDelta == 0),
            "LoadingMovie.Stop(false) cancels in-flight Stop(true) and clears reveal delta cap");

        movie.QueueFree();
        cancelContents.QueueFree();
        contents.QueueFree();
        player.QueueFree();
    }
}
