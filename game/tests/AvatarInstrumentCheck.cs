using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/avatar_instrument.tscn) of the instrument item preview's animation trigger
/// (UIAvatarPC::FUN_1418bcfc0 -> AvatarPC::PlayInstrument, avatarpc.cpp:544-559), over every instrument row of the data. For each
/// row, on a male and a female starter look: <see cref="AvatarView.PlayInstrument"/>, a few frames, then the avatar plays the
/// row's solo-score sequence (its play-idle one, else its ready one) and that sequence is one the body animation set holds.
/// Rows naming a sequence the body has not are counted apart (the client's PlayAnimation finds nothing either). Needs MS2_DATA and
/// MS2_NIFXML. Quits with 0 when every row with a body sequence plays, else 1.
/// </summary>
public partial class AvatarInstrumentCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"avatar instrument: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var control = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        var skin = new SkinColor(new Rgba(0xC8, 0xD2, 0xE6, 0xFF), new Rgba(0xC8, 0xD2, 0xE6, 0xFF));
        int rows = 0, played = 0, noSequence = 0, noBodyAnim = 0, withEffects = 0, effectPathRows = 0, rowFxRows = 0, leftover = 0;
        long bytes = 0; int byteFrames = 0; var perRun = new List<long>(); long baseBytes = -1, harnessBytes = 0, ownMax = 0, fxMax = 0, fxBorneMax = 0; int fxRuns = 0, fxBorne = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var look = new CharacterLook(3, "inst", (byte)gender, 0, items, skin);
            if (gender == 0 && baseBytes < 0)
            {
                // the harness's own per-frame cost (the awaited frame signal), nothing else in the scene
                for (int k = 0; k < 10; k++) await Frame();
                harnessBytes = (await Quiet()).Total;
                // the same avatar and row with no effect service: the body's own per-frame cost
                var bv = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
                AddChild(bv);
                bv.PlayInstrument(1, tables.Instruments.Instruments.OrderBy(r => r.Id).First(), null);
                for (int k = 0; k < 12; k++) await Frame();
                baseBytes = (await Quiet()).Total;
                bv.QueueFree(); await Frame();
            }
            foreach (var row in tables.Instruments.Instruments.OrderBy(r => r.Id))
            {
                string at = $"{(gender == 0 ? "male" : "female")} instrument {row.Id}";
                string want = !string.IsNullOrEmpty(row.AnimationPlayIdle) ? row.AnimationPlayIdle : row.AnimationReady;
                if (string.IsNullOrEmpty(want)) { noSequence++; continue; }
                var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
                if (view == null) { fails.Add($"{at}: no avatar view"); continue; }
                AddChild(view);
                rows++;
                view.PlayInstrument(1, row, tables.CommonResource);
                for (int k = 0; k < 12; k++) await Frame();
                // FUN_140ddfc00 at sub 0x7f: the state effect's key resolves (the cheap or expensive one) and the effects of the pair
                // and the START_MUSIC one-shot stand on the avatar (kind 3)
                string stateKey = Ms2.Net.Replay.PlayInstrumentState.StateEffectKey(Ms2.Net.Replay.PlayInstrumentState.SubScore, row.IsExpensive, false);
                string statePath = tables.CommonResource(stateKey);
                if (string.IsNullOrEmpty(statePath)) fails.Add($"{at}: the state effect key {stateKey} has no CommonResource value");
                else effectPathRows++;
                if (!string.IsNullOrEmpty(row.PlayEffect)) rowFxRows++;
                var alive = view.InstrumentEffectsAlive;
                if (alive.State || alive.Row || alive.Start) withEffects++;
                if (!string.IsNullOrEmpty(statePath) && !alive.State) fails.Add($"{at}: the state effect {stateKey} ({statePath}) is not on the avatar");
                if (!string.IsNullOrEmpty(row.PlayEffect) && !alive.Row) fails.Add($"{at}: the row's play effect {row.PlayEffect} is not on the avatar");
                if (view.Effects == null) fails.Add($"{at}: no effect host on the preview avatar");
                // steady state: no allocation per frame while the instrument plays (the effects aside, which the effect host owns)
                var (best, fxBytes) = await Quiet();
                bytes += best; byteFrames++; perRun.Add(best);
                long own = best - fxBytes - harnessBytes;         // everything but the harness and the effect instances' own ticks
                ownMax = Math.Max(ownMax, own); fxMax = Math.Max(fxMax, fxBytes); if (fxBytes > 0) fxRuns++;
                if (own > 64)
                {
                    // not the avatar's own tick: the effects' particle/mesh children below the instance (the shared effect service).
                    // The same avatar with its effects stopped, still playing the instrument, tells them apart.
                    view.StopInstrumentEffects();
                    for (int k = 0; k < 6; k++) await Frame();
                    var (bare, bareFx) = await Quiet();
                    long ownBare = bare - bareFx - harnessBytes;
                    if (ownBare > 64) fails.Add($"{at}: {ownBare} B/frame outside the harness with its effects stopped");
                    else { fxBorne++; fxBorneMax = Math.Max(fxBorneMax, own); }
                }
                string got = view.PlayingSequence;
                if (got == "-" || got == "idle") noBodyAnim++;       // the body has no such sequence: nothing starts
                else if (got.Equals(want, StringComparison.OrdinalIgnoreCase)
                    || new[] { row.AnimationPlayLevel1, row.AnimationPlayLevel2, row.AnimationPlayLevel3, row.AnimationPlayLevel4 }.Any(l => got.Equals(l, StringComparison.OrdinalIgnoreCase))) played++;   // a short idle has gone on into a play level by now
                else fails.Add($"{at}: playing \"{got}\", the row wants \"{want}\"");
                view.Refresh();                      // a re-dress leaves the state (Dress: instrument.Exit), its effects stop
                for (int k = 0; k < 3; k++) await Frame();
                var after = view.InstrumentEffectsAlive;
                if (after.Start || after.State || after.Row) leftover++;
                view.QueueFree();
                await Frame();
            }
        }
        GD.Print($"avatar instrument effects: {withEffects}/{rows} runs with effects up, {effectPathRows} state keys resolved, {rowFxRows} rows with a play effect, {leftover} left over after the exit, {(byteFrames == 0 ? 0 : bytes / byteFrames)} B/frame mean (harness alone {harnessBytes}), median {(perRun.Count == 0 ? 0 : perRun.OrderBy(x => x).ElementAt(perRun.Count / 2))} B/frame, max {(perRun.Count == 0 ? 0 : perRun.Max())}, body alone {baseBytes} B/frame; outside the harness and the effect ticks at most {ownMax} B/frame, the effect instances' own ticks at most {fxMax} B/frame ({fxRuns} runs above 0); {fxBorne} runs carried up to {fxBorneMax} B/frame in the effects' children below the instance, 0 B/frame on the avatar once the effects stop");
        if (leftover > 0) fails.Add($"{leftover} runs kept effects after the exit");
        GD.Print($"avatar instrument: {rows} avatar runs, {played} playing their row's sequence, {noBodyAnim} whose sequence the body lacks, {noSequence} rows without a sequence");
        if (rows == 0) fails.Add("no instrument row in the data");
        if (played == 0) fails.Add("no row played");
    }

    /// <summary>Bytes per frame over the quietest of three 20-frame windows (a sequence's end, the next level, is an event, not steady
    /// state), and of them the effect instances' own _Process bytes (EffectInstance.Count, the shared effect service's cost).</summary>
    async System.Threading.Tasks.Task<(long Total, long Fx)> Quiet()
    {
        long best = long.MaxValue, bestFx = 0;
        EffectInstance.Count = true;
        for (int w = 0; w < 3; w++)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread(); EffectInstance.CountBytes = 0;
            for (int k = 0; k < 20; k++) await Frame();
            long used = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (used < best) { best = used; bestFx = EffectInstance.CountBytes / 20; }
        }
        EffectInstance.Count = false;
        return (best, bestFx);
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
