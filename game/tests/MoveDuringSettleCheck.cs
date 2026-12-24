using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/move_during_settle.tscn): a server move that arrives while the field just entered still settles
/// under its loading screen, in the frame its stop waits for, or in its fade. The move's own screen and its input lock
/// (<see cref="FieldMoveCover"/>) stay up until the next field stops them, and that stop comes: the next field takes input.
/// Before, the settle of the field being left stopped the move's screen, and the next field had none to stop: the character
/// stood in a drawn field without keys or clicks until the move after it. Then the orders of two moves: a newer move, a return to the
/// login server and a load that failed each leave one screen up with the lock, and no older wait goes on. Quits with 0 when every check passes, else 1.
/// </summary>
public partial class MoveDuringSettleCheck : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    int failures;

    void Check(bool ok, string msg)
    {
        if (ok) { GD.Print("move during settle: ok - " + msg); return; }
        failures++;
        GD.Print("move during settle: FAIL - " + msg);
    }

    public override async void _Ready()
    {
        try { await RunChecks(); }
        catch (Exception ex) { failures++; GD.Print("move during settle: FAIL exception: " + ex); }
        GD.Print($"move during settle: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<bool> Until(Func<bool> done, int ms)
    {
        ulong end = Time.GetTicksMsec() + (ulong)ms;
        while (!done()) { if (Time.GetTicksMsec() > end) return false; await Frames(1); }
        return true;
    }

    async Task RunChecks()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var assets = AssetIndex.For(packs);
        string xblock = FieldData.XBlockOf(packs, 2000001) ?? "02000001_in";
        var map = new FieldMap { XBlockName = xblock, Entities = new List<FieldEntity>() };
        var loadingField = typeof(FieldContents).GetField("loading", Private)!;
        var overlayField = typeof(FieldContents).GetField("overlay", Private)!;
        var carried = typeof(FieldContents).GetField("carried", BindingFlags.Static | BindingFlags.NonPublic)!;

        async Task<FieldContents> Enter(Player player)
        {
            var c = new FieldContents(packs, builder, assets);
            AddChild(c);
            await c.PrepareAsync(map, map.XBlockName, player, offline: true, budget: () => Task.CompletedTask);
            Travel.Pending = new Travel.Move(2000001, xblock, 0, 0);
            c.FinishStart(map, map.XBlockName, player, offline: true);
            return c;
        }

        foreach (var (name, when) in new (string, Func<LoadingMovie, bool>)[]
        {
            ("in the settle", null),
            ("while the stop waits for its frame", l => l.Stopping),
            ("in the fade", l => l.Stopping && !FieldMoveCover.Up),
            ("after the fade", l => !l.Active),
        })
        {
            var player = new Player { ProcessMode = ProcessModeEnum.Disabled };
            AddChild(player);
            var first = await Enter(player);
            var loading = (LoadingMovie)loadingField.GetValue(first);
            if (loading == null) { Check(false, name + ": the loading screen did not load"); return; }
            Check(FieldMoveCover.Up && loading.Active, name + ": the entered field holds input under its screen");
            if (when != null) Check(await Until(() => when(loading), 20_000), name + ": reached");
            bool abandoned = false;
            FieldContents.ServerMove(GetTree(), 2000062, ready: () => false, abandoned: () => abandoned);
            Check(FieldMoveCover.Up, name + ": the move takes the input");
            await Until(() => false, 3000);     // longer than the settle, its frame and the 500 ms fade
            Check(FieldMoveCover.Up, name + ": the old field's stop does not give the move's lock back");
            Check(loading.Active && !loading.Stopping, name + ": the move's screen is up");

            // the next field takes the screen over, as at the move's end (FieldContents.Fire)
            abandoned = true;
            var overlay = (CanvasLayer)overlayField.GetValue(first);
            overlay.Reparent(GetTree().Root, false);
            carried.SetValue(null, (overlay, loading));
            first.QueueFree();
            await Frames(3);
            var second = await Enter(player);
            Check(ReferenceEquals(loadingField.GetValue(second), loading), name + ": the next field has the move's screen");
            Check(await Until(() => !FieldMoveCover.Up, 20_000), name + ": the next field takes input");
            Check(await Until(() => !loading.Active, 5_000), name + ": its screen fades");
            second.QueueFree();
            player.QueueFree();
            Travel.Pending = null;
            FieldMoveCover.Lower();
            await Frames(3);
        }

        await TwoMoves(Enter, c => (LoadingMovie)loadingField.GetValue(c));
        await FailedLoad(packs, builder, assets, c => (LoadingMovie)loadingField.GetValue(c));

        // a stop without a start still gives the lock back (StopProgress, uiloadingprogress.cpp:117)
        var idle = new LoadingMovie(FieldContents.Ui(packs), new Vector2I(1280, 720));
        AddChild(idle);
        FieldMoveCover.Raise();
        idle.Stop(true);
        Check(!FieldMoveCover.Up, "a stop of a screen that is not up gives the lock back");
        idle.QueueFree();
    }

    async Task TwoMoves(Func<Player, Task<FieldContents>> enter, Func<FieldContents, LoadingMovie> screen)
    {
        var player = new Player { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(player);

        // a newer move while one waits for its entry: the screen is the newer one's, the older wait is over
        var field = await enter(player);
        int first = 0, second = 0;
        FieldContents.ServerMove(GetTree(), 2000062, ready: () => { first++; return false; }, abandoned: () => false);
        await Until(() => first > 0, 5_000);
        Check(first > 0 && Travel.ProgressMap == 2000062, "the first move waits for its entry");
        FieldContents.ServerMove(GetTree(), 2000001, ready: () => { second++; return false; }, abandoned: () => false);
        first = 0;
        await Until(() => second > 5, 5_000);
        Check(second > 5 && first == 0, "a newer move: only its entry is waited for");
        Check(Travel.ProgressMap == 2000001, "a newer move: the screen is started for its map");
        Check(screen(field) is { Active: true, Stopping: false } && FieldMoveCover.Up, "a newer move: one screen, input held");

        // the return to the login server while that move waits: the move is dropped, the screen stays
        FieldContents.LeaveForLogin(GetTree(), 2);
        await Frames(3);
        second = 0;
        await Until(() => false, 1500);
        Check(second == 0, "a return to the login server ends the wait of the move before it");
        Check(Travel.ProgressMap == 2, "the return's screen is started for the login map");
        Check(screen(field) is { Active: true, Stopping: false } && FieldMoveCover.Up, "the return's screen stays, input held");
        FieldContents.LeaveEnded();
        FieldMoveCover.Lower();
        field.QueueFree();
        await Frames(3);

        // a move given up, then another one on the same field
        field = await enter(player);
        bool abandoned = false;
        int polls = 0;
        FieldContents.ServerMove(GetTree(), 2000062, ready: () => false, abandoned: () => abandoned);
        await Until(() => false, 500);
        abandoned = true;
        await Until(() => false, 500);
        FieldContents.ServerMove(GetTree(), 2000001, ready: () => { polls++; return false; }, abandoned: () => false);
        await Until(() => polls > 5, 5_000);
        Check(polls > 5, "a move after one that was given up goes its way");

        // a move in the frame the field change of the one before is already on its way: this field takes no more moves
        var fired = typeof(FieldContents).GetField("fired", Private);
        fired?.SetValue(field, true);
        polls = 0;
        int late = 0;
        bool lateDone = false;
        FieldContents.ServerMove(GetTree(), 2000062, ready: () => { late++; return false; }, abandoned: () => lateDone);
        var waits = (Func<bool>)typeof(FieldContents).GetField("moveReady", Private)!.GetValue(field);
        int before = late;
        waits?.Invoke();
        Check(late == before, "a field that is being changed does not take the next move");
        lateDone = true;
        FieldMoveCover.Lower();
        field.QueueFree();
        await Frames(3);

        // no field is up: the entry that names another map than the move did is the only one waited for
        int old = 0, now = 0;
        bool over = false;
        FieldContents.ServerMove(GetTree(), 2000062, ready: () => { old++; return false; }, abandoned: () => over);
        await Frames(5);
        FieldContents.ServerMove(GetTree(), 2000001, ready: () => { now++; return false; }, abandoned: () => over);
        await Frames(2);
        old = now = 0;
        await Frames(20);
        Check(now > 0 && old == 0, "without a field up only the last move waits");
        over = true;
        await Frames(3);
        FieldMoveCover.Lower();
        Travel.Pending = null;
        player.QueueFree();
        await Frames(3);
    }

    /// <summary>A load that throws after it took the loading screen over: the lock goes with the screen, not before it.</summary>
    async Task FailedLoad(PackSet packs, ModelBuilder builder, AssetIndex assets, Func<FieldContents, LoadingMovie> screen)
    {
        var field = new Node();
        AddChild(field);
        Travel.Pending = new Travel.Move(2000001, "", 0, 0);
        FieldMoveCover.Raise();
        FieldContents.CoverLoad(packs, field);
        await Frames(2);
        var contents = new FieldContents(packs, builder, assets);
        field.AddChild(contents);
        typeof(FieldContents).GetMethod("BuildOverlay", Private)!.Invoke(contents, null);
        Travel.Pending = null;
        var loading = screen(contents);
        Check(loading is { Active: true }, "failed load: the field took the screen over");
        FieldContents.LoadFailed(field);
        Check(FieldMoveCover.Up, "failed load: input is held while the screen is up");
        Check(await Until(() => !FieldMoveCover.Up, 20_000), "failed load: input comes back");
        Check(loading.Stopping, "failed load: as the screen starts to fade");
        Check(await Until(() => !loading.Active, 5_000), "failed load: the screen goes");
        field.QueueFree();
        await Frames(3);
    }
}
