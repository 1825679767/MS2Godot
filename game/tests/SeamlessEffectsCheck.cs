using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/seamless_effects.tscn, game data) of the effects the server's objects keep in the field over a
/// channel change that keeps the map (LiveSession.Seamless, IKeepsFieldEffects): the glow of a dropped item that lies, a
/// reactor's connected effect and the ball of an npc in flight are in the field's effect service, which stays; once the old
/// channel's layers are taken off, none of them is kept and no node they hung on is left, and an effect of the field itself
/// plays on. The same for an effect kept on an npc and for the chair another fishing character sits on.
/// And no balloon looks for an npc of the old channel in the next frame: it left the tree.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SeamlessEffectsCheck : Node3D
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const long Me = 777;
    // the red mask npc's ball, as in RemoteNpcMagicCheck
    const int Skill = 40057001, OwnerNpc = 21000065, TargetNpc = 21000003;
    readonly List<string> fails = new();
    void Must(bool ok, string what) { if (!ok) fails.Add(what); }

    static T F<T>(object o, string name) => (T)o.GetType().GetField(name, Any)!.GetValue(o);
    static void SetF(object o, string name, object v) => o.GetType().GetField(name, Any)!.SetValue(o, v);

    async Task<bool> Until(Func<bool> done, double seconds)
    {
        ulong t0 = Time.GetTicksMsec();
        while (!done() && Time.GetTicksMsec() - t0 < seconds * 1000) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        return done();
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("seamless effects: FAIL " + f);
        GD.Print($"seamless effects: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var floor = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0, Position = new Vector3(0, -5, 0) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 10, 4000) } });
        AddChild(floor);
        var field = new FieldStub(packs);
        AddChild(field);
        var fx = new RegionSkills(packs, builder);
        field.AddChild(fx);
        var kept = F<IDictionary>(fx, "kept");

        // a dropped item of a grade that glows
        var drops = new DropLayer(field, builder, 1, _ => true, _ => false, _ => null) { Effects = () => fx };
        var grades = F<ItemDropTable>(drops, "table");
        int grade = Enumerable.Range(1, 6).FirstOrDefault(g => fx.Has(grades.GradeEffect(g)));
        Must(grade != 0, "no item grade has an effect in the data");
        // a reactor with a connected effect
        var table = new ReactorTable(packs, e => FeatureElements.IsAvailable(packs, e));
        var row = F<IDictionary>(table, "reactors").Values.Cast<ReactorTable.Reactor>()
            .FirstOrDefault(r => r.ConnectedEffect != "" && fx.Has(r.ConnectedEffect) && r.States.Count > 0);
        Must(row != null, "no reactor has a connected effect in the data");
        if (grade == 0 || row == null) return;
        var reactors = new ReactorLayer(packs, builder, () => Me);
        field.AddChild(reactors);
        var remote = new RemoteLayer(field, builder, 1);
        await Until(() => false, 0.1);

        int own = fx.Spawn(row.ConnectedEffect, new Xform(new Vec3(300, 0, 0), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, 1), true, 0);
        Must(own != 0 && kept.Contains(own), "the field's own effect is not kept");

        drops.Add(new FieldAddItem { ObjectId = 100, ItemId = 20000001, Amount = 1, Rarity = grade, OwnerType = 2, Position = new System.Numerics.Vector3(0, 300, 0) });
        var drop = F<IDictionary>(drops, "drops")[100];
        Must(drop != null, "the item was not dropped");
        if (drop == null) return;
        var glow = F<DropEffects>(drop, "Effects");
        Must(await Until(() => glow.EffectA != 0, 8), "the item that lies has no glow");

        reactors.Add(new FieldReactors(table).Add(new ReactorAdd(12, "fx", row.Id, default, default, new ReactorState(0, 0, new List<long> { Me }, 0)), out _));
        int connected = reactors.EffectOf(12);
        Must(connected != 0 && kept.Contains(connected), "the reactor has no connected effect");

        AddNpc(remote, 1, OwnerNpc, default);
        AddNpc(remote, 2, TargetNpc, new System.Numerics.Vector3(0, -200, 0));
        await Until(() => false, 0.1);
        var down = new System.Numerics.Vector3(0, -1, 0);
        remote.Tracker.Events.Enqueue(new SkillUsedEvent(0, new SkillUse(701, 0, 1, Skill, 1, 1, default, down, default, 1f, false, false, 0, null)));
        await Until(() => false, 0.02);
        remote.Tracker.Events.Enqueue(new SkillDamageEvent(0, new SkillDamage
        {
            Mode = 0, OwnerId = 1, SkillId = Skill, Level = 1, CastUid = 701, Motion = 1, AttackPoint = 0, Position = new Vector3S(0, 0, 80),
            MagicDirection = down, FromServer = true,
            Projectiles = new List<SkillDamageTarget> { new(7011, 2, 0, Array.Empty<SkillDamageLink>()) },
        }));
        Must(await Until(() => remote.NpcMagicEffectsShown.Scene > 0 && Holders(fx) > 0, 3), "the npc's ball shows no effect");
        Must(kept.Contains(glow.EffectA), "the item's glow is not kept");

        // an effect kept on an npc, as its buffs' are, and a fishing character's chair, which stands in the field
        var npc = remote.NodeOf(2);
        int onNpc = remote.SpawnKeptEffect(row.ConnectedEffect, npc, 2);
        Must(onNpc != 0 && kept.Contains(onNpc), "the npc's effect is not kept");
        var rod = FishingRods.Load(packs).All.FirstOrDefault(r => !string.IsNullOrEmpty(r.Chair));
        Must(rod != null, "no fishing rod has a chair in the data");
        var fishing = new FishingModels();
        FieldFishingModels.Wire(fishing, () => 2, () => npc, () => fx, () => (new Vector3(100, 0, 100), 0), 3, null);
        fishing.FishingGemId = () => 0;
        Must(rod != null && fishing.Enter(rod.Code) && fishing.Chair != 0 && kept.Contains(fishing.Chair), "the fishing character has no chair");
        int chair = fishing.Chair;
        var parts = new List<Node3D>();
        foreach (int h in new[] { onNpc, chair })
            if (kept[h] is List<Node3D> made) parts.AddRange(made);
        GD.Print($"seamless effects: grade {grade}, reactor {row.Id} '{row.ConnectedEffect}', {kept.Count} kept, {Holders(fx)} nodes of magics");

        // LiveSession.SwapChannel's own step, on a session that is not in the tree
        var session = new LiveSession { FieldEffects = fx };
        // the balloons of the field's npcs, just after their quarter second's look at the session's npcs
        typeof(LiveSession).GetProperty(nameof(LiveSession.Instance))!.SetValue(null, session);
        SetF(session, "remote", remote);
        AddChild(new Camera3D { Current = true, Position = new Vector3(0, 300, 600) });
        var balloons = new NpcEmoticons(FieldContents.Ui(packs), FieldContents.Constants(packs), null, null);
        AddChild(balloons);
        var withBalloon = F<IDictionary>(balloons, "npcs");
        Must(await Until(() => withBalloon.Count == 2, 3), $"{withBalloon.Count} npcs have a balloon, not 2");
        SetF(balloons, "syncIn", 0.25);
        SetF(session, "remote", null);
        var layers = F<List<Node>>(session, "channelLayers");
        layers.AddRange(new Node[] { drops, reactors, remote });
        int glowing = glow.EffectA;
        typeof(LiveSession).GetMethod("TakeOffChannelLayers", Any)!.Invoke(session, new object[] { field });
        Must(!kept.Contains(glowing), "the item's glow stayed in the field");
        Must(!kept.Contains(connected), "the reactor's connected effect stayed in the field");
        Must(!kept.Contains(onNpc), "the npc's effect stayed in the field");
        Must(!kept.Contains(chair), "the fishing character's chair stayed in the field");
        Must(remote.NpcMagicEffectsShown.Scene == 0, "the npc's ball stayed in the field");
        Must(kept.Count == 1 && kept.Contains(own), $"the field keeps {kept.Count} effects, not its own one only");
        Must(layers.Count == 0 && drops.GetParent() == null && reactors.GetParent() == null && remote.GetParent() == null, "a layer stayed in the field");
        balloons._Process(0.001);
        Must(withBalloon.Count == 0, $"{withBalloon.Count} npcs of the old channel keep their balloon out of the tree");
        await Until(() => false, 0.1);
        Must(Holders(fx) == 0, $"{Holders(fx)} nodes of the magics stayed in the field");
        Must(parts.Count > 0 && !parts.Any(IsInstanceValid), "a part of the npc's effect or the chair stayed");
        foreach (var old in F<Queue<Node>>(session, "oldLayers")) old.Free();
        balloons.Free();
        typeof(LiveSession).GetProperty(nameof(LiveSession.Instance))!.SetValue(null, null);
        session.Free();
    }

    static void AddNpc(RemoteLayer remote, int id, int npc, System.Numerics.Vector3 at)
    {
        var n = new FieldAddNpc { ObjectId = id, NpcId = npc, Position = at };
        n.Stats[2].Spirit = 100;
        remote.Tracker.Events.Enqueue(new NpcAddedEvent(0, n));
    }

    /// <summary>The nodes the magics' effects hang on.</summary>
    static int Holders(RegionSkills fx)
    {
        int n = 0;
        for (int i = 0; i < fx.GetChildCount(); i++)
            if (fx.GetChild(i) is { } c && !c.IsQueuedForDeletion() && c.HasMeta(EffectAttach.PlainNodeMeta)) n++;
        return n;
    }
}
