using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/damage_alloc.tscn): a series of hits and gains allocates nothing once the damage text's
/// pools are warm. A camera, a player (its processing off) and a monster target in front of it; each round is a normal
/// hit, a critical, a miss and a block on the monster, a critical on the player and an exp gain, then a frame step that
/// moves the numbers and releases the ones that ended (the released clips are kept on the stage with their ani and
/// taken again by the next number of their look). After warm-up rounds, the least bytes of the rounds over up to 5
/// windows (<see cref="CheckAlloc.Least"/>) must be 0. Run it with an optimized build too (dotnet build -p:Optimize=true):
/// the Release code can allocate where the Debug code does not. Quits with 0 when all hold, else 1.
/// </summary>
public partial class DamageAllocCheck : Node
{
    const int Rounds = 60, HitsPerRound = 6;
    int frame, failures;

    void Fail(string what) { failures++; GD.Print("damage alloc: FAIL " + what); }

    public override void _Process(double delta)
    {
        if (++frame != 2) return;
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var constants = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        var camera = new Camera3D { Current = true };
        AddChild(camera);
        camera.LookAtFromPosition(new Vector3(0, 2, 8), Vector3.Zero);
        var player = new Player { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(player);
        var monster = new Node3D();
        AddChild(monster);
        monster.Position = new Vector3(1, 1, 0);
        var target = new DamageTarget(monster, () => monster.GlobalPosition, false);
        var d = new DamageText(assets, constants, new Vector2(1280, 720));
        AddChild(d);
        d.Warm();

        void Round()
        {
            d.OnPc(target, 1_482_935, 0, true, user: false);
            d.OnPc(target, 6_789_012, 1, true, user: false);
            d.OnPc(target, 0, 2, true, user: false);
            d.OnPc(target, 0, 3, true, user: false);
            d.OnPlayer(4321, 1);
            d.OnExp(5000, 0);
            d._Process(0.1);
        }
        void Series() { for (int i = 0; i < Rounds; i++) Round(); }

        void Measure(string tag, Ms2.Formats.Options.DamageNumberFormat fmt, bool spread)
        {
            Settings.DamageNumberFormat = fmt;
            Settings.DamageNumberSpread = spread;
            Series();
            Series();
            if (d.Count == 0) Fail($"{tag}: no number was built");
            long least = CheckAlloc.Least(Series);
            int hits = Rounds * HitsPerRound;
            GD.Print($"damage alloc ({tag}): {hits} hits in {Rounds} frame steps, {least} bytes ({(double)least / hits:F1} per hit), " +
                     $"{d.Count} numbers, {d.PooledNodes} pooled nodes");
            if (least != 0) Fail($"{tag}: {least} bytes over {hits} hits");
        }

        Measure("original", Ms2.Formats.Options.DamageNumberFormat.Original, false);
        Measure("grouped+spread", Ms2.Formats.Options.DamageNumberFormat.Grouped, true);
        Measure("compact+spread", Ms2.Formats.Options.DamageNumberFormat.Compact, true);
        Settings.DamageNumberFormat = Ms2.Formats.Options.DamageNumberFormat.Original;
        Settings.DamageNumberSpread = false;

        // the meso pickup sum: three pickups close together show one number with their sum (on), three numbers (off),
        // and a series of pickups allocates nothing once warm
        void Drain() { for (int i = 0; i < 200 && d.Count > 0; i++) d._Process(0.1); }
        void Pickups() { d.OnMeso(null, 100); d._Process(0.016); d.OnMeso(null, 250); d._Process(0.016); d.OnMeso(null, 1100); d._Process(0.016); }
        Settings.MesoPickupSum = false;
        Drain();
        Pickups();
        var off = d.GainsForCheck("1450");
        GD.Print($"meso sum (off): {d.GainsForCheck("100").Shown}+{d.GainsForCheck("250").Shown}+{d.GainsForCheck("1100").Shown} numbers, {off.Shown} with the sum, {off.Gains} gains in the list");
        if (off.Gains != 3 || off.Shown != 0) Fail("meso sum off: each pickup must keep its own number");
        Settings.MesoPickupSum = true;
        Drain();
        Pickups();
        var on = d.GainsForCheck("1450");
        int parts = d.GainsForCheck("100").Shown + d.GainsForCheck("350").Shown + d.GainsForCheck("1100").Shown;
        GD.Print($"meso sum (on): {on.Shown} with the sum, {parts} part numbers left, {on.Gains} gains in the list");
        if (on.Shown != 1 || on.Gains != 1 || parts != 0) Fail("meso sum on: the pickups must show one number with their sum");
        Drain();
        d._Process(MesoPickupSum.WindowMs / 1000 + 0.1);
        d.OnMeso(null, 40);
        if (d.GainsForCheck("40").Shown != 1) Fail("meso sum on: a pickup after the window must start a new sum");
        void MesoSeries() { for (int i = 0; i < Rounds; i++) { d.OnMeso(null, 7); d._Process(0.1); } }
        // a number of a value not seen yet grows the pools (its digits' glyphs) once, with or without the sum: warm them with
        // varied amounts first, so the windows measure the pickups alone (the summed values keep changing)
        Settings.MesoPickupSum = false;
        for (int i = 0, v = 1000; i < 8 * Rounds; i++) { d.OnMeso(null, v += 7); d._Process(0.1); }
        foreach (bool sum in new[] { false, true })
        {
            Settings.MesoPickupSum = sum;
            MesoSeries();
            MesoSeries();
            long mesoLeast = CheckAlloc.Least(MesoSeries);
            GD.Print($"meso pickups alloc (sum {(sum ? "on" : "off")}): {Rounds} pickups, {mesoLeast} bytes");
            if (mesoLeast != 0) Fail($"meso pickups (sum {(sum ? "on" : "off")}): {mesoLeast} bytes over {Rounds} pickups");
        }
        Settings.MesoPickupSum = false;
        GD.Print($"damage alloc: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
