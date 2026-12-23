using System.Collections;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/buff_scale.tscn, game data) of the buff scale on another player and on a field npc through the real
/// remote layer (AdditionalCliList::GetScaleMultiplier, additionalcli_2.cpp:475-486; PCBase::vfunc_52, pcbase.cpp:1064-1081):
/// - the body's scale eases to the effect's scale at 3 per second and holds there, the Run_ rate follows the target (vfunc_97);
/// - the effect's removal eases it back to 1;
/// - a frame with the effect allocates no more than the bare run.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class BuffScaleCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly System.Collections.Generic.List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static readonly System.Collections.Generic.Dictionary<uint, ushort> Levels = new();
    static BuffPacket Add(int owner, int key, uint id) => new(BuffPacket.Add, owner, key, 6, 0, new BuffState(0, uint.MaxValue, id, Levels.GetValueOrDefault(id, (ushort)1), 1, 1), 0);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var layer = new RemoteLayer(field, builder, 1);
        var table = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional;
        uint small = 0;
        foreach (uint i in new uint[] { 10300175, 120020047, 40361111 })
            for (ushort lv = 1; lv <= 6 && small == 0; lv++)
                if (table.GetLevel(i, lv) is { } l && l.Scale > 0f) { Levels[i] = lv; small = i; }
        Check(small != 0, "no effect with a scale in the data");
        if (small == 0) { Done(); return; }
        float target = 1f + table.GetLevel(small, Levels[small]).Scale;   // GetScaleMultiplier: 1 + scale * overlap count

        var u = new FieldAddUser { ObjectId = 5, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        int npcId = new[] { 21000001, 21000002, 21000003, 11000001, 11000002 }.FirstOrDefault(i => new NpcTable(packs).Find(i) != null);
        Check(npcId != 0, "no candidate npc");
        var n = new FieldAddNpc { ObjectId = 9, NpcId = npcId };
        n.Stats[0] = (100, 0); n.Stats[1] = (100, 0); n.Stats[2] = (100, 0);
        layer.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
        layer._Process(0);
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        var r = users[5];
        var pc = (RemotePc)r.GetType().GetField("Pc").GetValue(r);
        var visual = (Node3D)r.GetType().GetField("Visual").GetValue(r);
        var npcs = (NpcLayer)typeof(RemoteLayer).GetField("npcs", Private).GetValue(layer);
        var plist = layer.BuffsOf(5);
        var nlist = layer.BuffsOf(9);
        var npcBody = npcs.Placed(9)?.Body;
        Check(pc != null && visual != null && plist != null, "the player or its list is missing");
        Check(nlist != null && npcBody != null, "the npc or its list is missing");
        if (pc == null || plist == null || nlist == null || npcBody == null) { Done(); return; }
        float npcBase = npcBody.Scale.X;
        // the hp bar, the talk balloon and the quest arrow hang on the Eff_UI node under the scaled body (uihudentity.cpp:42, :146,
        // uipartydialog.cpp:2051, uiquestnavigation.cpp:299), so the height they read is the model's over the buff ratio
        float npcHeight = npcs.Info(9)?.height ?? 0;
        Check(npcHeight > 0 && Mathf.IsEqualApprox(npcs.Placed(9).Height, npcHeight), $"the npc's height {npcHeight} before any buff, the placed one {npcs.Placed(9).Height}");

        Check(Mathf.IsEqualApprox(visual.Scale.X, 1f) && pc.ScaleA8 == 1f, "the player is not at scale 1 before any buff");
        for (int i = 0; i < 3; i++) layer._Process(0.016f);
        long none = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) layer._Process(0.016f); });
        plist.Apply(Add(5, 1, small));
        nlist.Apply(Add(9, 1, small));
        layer._Process(0);
        Check(Mathf.IsEqualApprox(visual.Scale.X, 1f), $"the player jumped to {visual.Scale.X} in the frame the buff came (dt 0)");
        Check(pc.ScaleA8 == target, $"the player's target {pc.ScaleA8}, expected {target}");
        Check(!Mathf.IsEqualApprox(pc.ScaleAnimRate, 1f), $"the player's run rate {pc.ScaleAnimRate} did not follow the scale");

        // half a step: the ratio is part of the way (3 per second)
        float step = 0.05f;
        layer._Process(step);
        float expect = BuffScale.Ease(1f, target, step);
        Check(Mathf.IsEqualApprox(visual.Scale.X, expect), $"after {step}s the player's scale {visual.Scale.X}, expected {expect}");
        Check(Mathf.IsEqualApprox(npcs.BuffRatioOf(9), expect), $"after {step}s the npc's ratio {npcs.BuffRatioOf(9)}, expected {expect}");
        Check(Mathf.IsEqualApprox(npcs.Info(9)?.height ?? 0, npcHeight * expect), $"after {step}s the npc's height {npcs.Info(9)?.height}, expected {npcHeight * expect}");
        for (int i = 0; i < 100; i++) layer._Process(0.05f);
        Check(Mathf.IsEqualApprox(npcs.Info(9)?.height ?? 0, npcHeight * target), $"the npc's height held at {npcs.Info(9)?.height}, expected {npcHeight * target}");
        Check(Mathf.IsEqualApprox(npcs.Placed(9).Height, npcHeight * target), $"the npc's placed (quest arrow, talk) height {npcs.Placed(9).Height}, expected {npcHeight * target}");
        Check(Mathf.IsEqualApprox(visual.Scale.X, target), $"the player's scale held at {visual.Scale.X}, expected {target}");
        Check(Mathf.IsEqualApprox(npcBody.Scale.X, npcBase * target), $"the npc's scale {npcBody.Scale.X}, expected {npcBase * target}");

        long held = CheckAlloc.Least(() => { for (int i = 0; i < 1000; i++) layer._Process(0.016f); });

        plist.Remove(1, 6);
        nlist.Remove(1, 6);
        layer._Process(0);
        Check(pc.ScaleA8 == 1f, $"the removal left the player's target {pc.ScaleA8}");
        for (int i = 0; i < 100; i++) layer._Process(0.05f);
        Check(Mathf.IsEqualApprox(visual.Scale.X, 1f), $"the removal left the player's scale {visual.Scale.X}");
        Check(Mathf.IsEqualApprox(npcBody.Scale.X, npcBase), $"the removal left the npc's scale {npcBody.Scale.X}, expected {npcBase}");
        Check(Mathf.IsEqualApprox(npcs.Info(9)?.height ?? 0, npcHeight) && Mathf.IsEqualApprox(npcs.Placed(9).Height, npcHeight), $"the removal left the npc's height {npcs.Info(9)?.height}, expected {npcHeight}");
        Check(held <= none + 8000, $"1000 frames with a held scale allocated {held} B, {none} B without the effect");   // the first frames of an effect warm up a few KB
        BoxChecks(layer, npcs, npcBody, visual, npcBase, small, target);
        GD.Print($"buff scale: id {small} -> {target}; frame bytes held {held}, without {none}");
        Done();
    }

    /// <summary>The hit boxes at the drawn scale and turn: the player's, the npc's (also without its body yet, and as a pet
    /// being tamed) and the npc's yaw while it turns.</summary>
    void BoxChecks(RemoteLayer layer, NpcLayer npcs, Node3D npcBody, Node3D pcVisual, float npcBase, uint small, float target)
    {
        var list = new System.Collections.Generic.List<HitCandidate>();
        HitCandidate Of(int id) { list.Clear(); layer.HitCandidates(list); return list.FirstOrDefault(c => c.Id == id); }
        var inst = ((IDictionary)typeof(NpcLayer).GetField("inst", Private).GetValue(npcs))[9];
        void Set(string field, object v) => inst.GetType().GetField(field).SetValue(inst, v);
        float Get(string field) => (float)inst.GetType().GetField(field).GetValue(inst);
        void Frames(int n) { for (int i = 0; i < n; i++) layer._Process(0.05f); }
        bool Near(float a, float b) => Mathf.Abs(a - b) < 1e-3f * Mathf.Max(1f, Mathf.Abs(b));

        float pcWide = Of(5).Body.Extents.X, npcWide = Of(9).Body.Extents.X;
        Check(Near(pcWide, 35f) && npcWide > 0, $"the boxes without a buff: player {pcWide}, npc {npcWide}");
        layer.BuffsOf(5).Apply(Add(5, 2, small));
        layer.BuffsOf(9).Apply(Add(9, 2, small));
        Frames(100);
        Check(Near(Of(5).Body.Extents.X, pcWide * target), $"the player's box {Of(5).Body.Extents.X} at scale {pcVisual.Scale.X}, expected {pcWide * target}");
        Check(Near(Of(9).Body.Extents.X, npcWide * target), $"the npc's box {Of(9).Body.Extents.X}, expected {npcWide * target}");

        // CPet::vfunc_52: twice the multiplier while a pc tames it
        layer.Tracker.Events.Enqueue(new PetTamingEvent(0, 9, 5, 10));
        Frames(100);
        Check(Near(npcs.BuffRatioOf(9), target), $"a taming of an npc that is no pet changed its scale: {npcs.BuffRatioOf(9)}");
        Set("Pet", true);
        layer.Tracker.Events.Enqueue(new PetTamingEvent(0, 9, 5, 20));
        Frames(100);
        Check(Near(npcBody.Scale.X, npcBase * target * 2f), $"a pet being tamed is drawn at {npcBody.Scale.X}, expected {npcBase * target * 2f}");
        Check(Near(Of(9).Body.Extents.X, npcWide * target * 2f), $"a pet being tamed has a box of {Of(9).Body.Extents.X}, expected {npcWide * target * 2f}");
        layer.Tracker.Events.Enqueue(new PetTamingEvent(0, 9, 0, 0));
        Frames(100);
        Check(Near(npcs.BuffRatioOf(9), target), $"after the taming the ratio is {npcs.BuffRatioOf(9)}, expected {target}");
        Set("Pet", false);

        // an npc whose body is not here yet: the box follows the buff, the stand-in is not scaled
        Set("Placeholder", true);
        float drawn = npcBody.Scale.X;
        layer.BuffsOf(9).Remove(2, 6);
        Frames(100);
        Check(Near(Of(9).Body.Extents.X, npcWide) && Near(npcBody.Scale.X, drawn), $"without its body the npc's box is {Of(9).Body.Extents.X}, expected {npcWide}; the stand-in {npcBody.Scale.X}, was {drawn}");
        Set("Placeholder", false);

        // CNpc::TurnTowardTargetYaw: the box has the yaw the body is drawn at, not the one it turns to
        Set("TurnCap", 360f);
        Set("TargetYaw", Get("Yaw") + 90f);
        layer._Process(0.05f);
        var c = Of(9);
        float shown = Mathf.RadToDeg(npcBody.Rotation.Y);
        float box = Mathf.RadToDeg(Mathf.Atan2(c.Body.AxisX.Y, c.Body.AxisX.X));
        Check(Mathf.Abs(Mathf.Wrap(Get("TargetYaw") - shown, -180f, 180f)) > 45f, $"the npc turned 90 degrees in one frame ({shown})");
        Check(Mathf.Abs(Mathf.Wrap(c.RotZ - shown, -180f, 180f)) < 0.1f && Mathf.Abs(Mathf.Wrap(box - shown, -180f, 180f)) < 0.1f,
            $"the box is turned {box} and the candidate {c.RotZ} while the body is drawn at {shown}");
        Frames(100);
        c = Of(9);
        Check(Mathf.Abs(Mathf.Wrap(c.RotZ - Get("TargetYaw"), -180f, 180f)) < 0.1f, $"the turn ended at {c.RotZ}, expected {Get("TargetYaw")}");
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "buff scale: ok" : $"buff scale: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
