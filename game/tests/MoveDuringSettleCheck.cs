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
/// stood in a drawn field without keys or clicks until the move after it. Quits with 0 when every check passes, else 1.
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

        // a stop without a start still gives the lock back (StopProgress, uiloadingprogress.cpp:117)
        var idle = new LoadingMovie(FieldContents.Ui(packs), new Vector2I(1280, 720));
        AddChild(idle);
        FieldMoveCover.Raise();
        idle.Stop(true);
        Check(!FieldMoveCover.Up, "a stop of a screen that is not up gives the lock back");
        idle.QueueFree();
    }
}
