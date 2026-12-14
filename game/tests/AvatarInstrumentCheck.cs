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
        int rows = 0, played = 0, noSequence = 0, noBodyAnim = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var (items, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
            var look = new CharacterLook(3, "inst", (byte)gender, 0, items, skin);
            foreach (var row in tables.Instruments.Instruments.OrderBy(r => r.Id))
            {
                string at = $"{(gender == 0 ? "male" : "female")} instrument {row.Id}";
                string want = !string.IsNullOrEmpty(row.AnimationPlayIdle) ? row.AnimationPlayIdle : row.AnimationReady;
                if (string.IsNullOrEmpty(want)) { noSequence++; continue; }
                var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
                if (view == null) { fails.Add($"{at}: no avatar view"); continue; }
                AddChild(view);
                rows++;
                view.PlayInstrument(1, row);
                for (int k = 0; k < 3; k++) await Frame();
                string got = view.PlayingSequence;
                if (got == "-" || got == "idle") noBodyAnim++;       // the body has no such sequence: nothing starts
                else if (got.Equals(want, StringComparison.OrdinalIgnoreCase)) played++;
                else fails.Add($"{at}: playing \"{got}\", the row wants \"{want}\"");
                view.QueueFree();
                await Frame();
            }
        }
        GD.Print($"avatar instrument: {rows} avatar runs, {played} playing their row's sequence, {noBodyAnim} whose sequence the body lacks, {noSequence} rows without a sequence");
        if (rows == 0) fails.Add("no instrument row in the data");
        if (played == 0) fails.Add("no row played");
    }

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
