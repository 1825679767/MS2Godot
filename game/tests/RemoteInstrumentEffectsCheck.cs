using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_instrument_effects.tscn) of a remote PC's StatePlayInstrument effects
/// (StatePlayInstrument::vfunc_4 / vfunc_2 / vfunc_5 and FUN_140ddfc00, stateplayinstrumentdata.cpp:227-587), through the PC's own
/// state machine on a fake effect service: the StateSync enter inserts START_MUSIC and starts the row's ready effect, the solo score
/// sub starts the state effect and the row's play effect, the leave removes both and inserts STOP_MUSIC, and a despawn inside the
/// state removes them without a STOP_MUSIC. Needs MS2_DATA and MS2_NIFXML. Quits with 0 when all hold.
/// </summary>
public partial class RemoteInstrumentEffectsCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> inserted = new();
    readonly Dictionary<int, string> live = new();
    readonly List<string> fails = new();
    readonly object layer = new();
    int nextId = 1;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var md = builder.LoadModel("female/f_body.nif");
        // an instrument row with both a ready and a play effect, else any row
        var row = tables.Instruments.Instruments.OrderBy(r => r.Id).FirstOrDefault(r => r.ReadyEffect.Length > 0 && r.PlayEffect.Length > 0);
        if (row.Id == 0) row = tables.Instruments.Instruments.OrderBy(r => r.Id).First(r => r.PlayEffect.Length > 0);
        string start = tables.CommonResource(PlayInstrumentState.StartMusicKey), stop = tables.CommonResource(PlayInstrumentState.StopMusicKey);
        string state = tables.CommonResource(PlayInstrumentState.StateEffectKey(PlayInstrumentState.SubScore, row.IsExpensive, false));

        RemotePc Make(string name)
        {
            var visual = builder.Build(md, "Female");
            var anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            var pc = RemotePc.Create(name, visual, anim, ActionAnims.Load(packs, builder, md, anim, "female"), MoveConfig.SceneGravity, new Vector3(0, 25, 0), 0, faceGrids);
            AddChild(pc.Body);
            pc.PlayInstrumentLookup = id => id == row.Id ? row : null;
            pc.InstrumentFx.CommonResource = tables.CommonResource;
            pc.InstrumentFx.Insert = p => inserted.Add(p);
            pc.InstrumentFx.Spawn = p => { live[nextId] = p; return nextId++; };
            pc.InstrumentFx.Remove = id => live.Remove(id);
            pc.InstrumentFx.Layer = () => layer;
            pc.HookPlayInstrument();
            pc.Spawn();
            return pc;
        }
        void Enter(RemotePc pc)
        {
            var s = new StateSync { State = (byte)PlayInstrumentState.StateId, Flags = StateSync.Flag.Flag1, Flag1Value = row.Id, SyncNumber = 0x7fffffff };
            var p = pc.Position;
            s.Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z);
            pc.States.Push(SyncRecord.From(s));
            pc.Tick(1f / 60f);
        }
        void Expect(string what, bool ok) { if (!ok) fails.Add($"{what} (inserted [{string.Join(", ", inserted)}], live [{string.Join(", ", live.Values)}])"); }

        var a = Make("A");
        Enter(a);
        Expect("enter: not in StatePlayInstrument", a.States.Cur == RemotePcStates.StatePlayInstrument);
        Expect("enter: START_MUSIC inserted once", inserted.Count == 1 && inserted[0] == start && start.Length > 0);
        Expect("enter: the ready effect of sub 0x7d", row.ReadyEffect.Length == 0 ? live.Count == 0 : live.Values.SequenceEqual(new[] { row.ReadyEffect }));
        a.States.ChangeState(RemotePcStates.StatePlayInstrument, PlayInstrumentState.SubScore);
        Expect("solo score sub: state effect and the row's play effect", live.Count == 2 && live.Values.Contains(state) && live.Values.Contains(row.PlayEffect));
        Expect("solo score sub: nothing inserted", inserted.Count == 1);
        a.States.ChangeState(RemotePcStates.StateIdle, 0, true);
        a.Tick(1f / 60f);
        Expect("leave: kept effects removed", live.Count == 0);
        Expect("leave: STOP_MUSIC inserted last", inserted.Count == 2 && inserted[1] == stop && stop.Length > 0);

        inserted.Clear();
        var b = Make("B");
        Enter(b);
        b.States.ChangeState(RemotePcStates.StatePlayInstrument, PlayInstrumentState.SubScore);
        Expect("second PC: effects alive", live.Count == 2);
        b.Free();
        Expect("despawn inside the state: kept effects removed", live.Count == 0);
        Expect("despawn inside the state: no STOP_MUSIC", inserted.Count == 1);

        GD.Print($"remote instrument effects: row {row.Id}, start '{start}', state '{state}', stop '{stop}'");
        foreach (var f in fails) GD.PrintErr("remote instrument effects: " + f);
        GD.Print(fails.Count == 0 ? "remote instrument effects: OK" : "remote instrument effects: FAIL");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
