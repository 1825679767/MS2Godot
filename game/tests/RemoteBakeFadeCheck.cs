using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/remote_bake_fade.tscn, game data) of a fade running on another player when its body leaves the baked
/// pose route (RemoteBakes.Unbake): the fade is taken off the baked materials and put on again on the restored ones, at the
/// factor it had. Here no baked mesh holds that factor (they are hidden at the fade's start, so it takes only their casts),
/// and the worn rigid items fade at 0.5: right after the unbake they must still be at 0.5, not hidden for a frame at 0 until
/// the fade's driver sets it again. The player wears the female knight's starter look and is checked once it has been on the
/// bake for a few frames. Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteBakeFadeCheck : Node3D
{
    const int Id = 5, SettleFrames = 10;
    const float Half = 0.5f;
    const double TimeoutSeconds = 300;
    RemoteLayer layer;
    int frame, bakedFor;
    ulong started;

    public override void _Ready()
    {
        Settings.BakedRemoteAnimation = true;
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, builder, 1) { ItemExists = _ => true };
        var (items, _) = Look.StarterLook.Build(packs, 1, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
        var u = new FieldAddUser { ObjectId = Id, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1, Job = 10 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        u.Equips.AddRange(items);
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        started = Time.GetTicksMsec();
    }

    public override void _Process(double delta)
    {
        if (layer == null) return;
        frame++;
        if ((Time.GetTicksMsec() - started) / 1000.0 > TimeoutSeconds)
        {
            Done($"timed out: the player was not on the bake for {SettleFrames} frames (slots {layer.Bakes?.SlotCount ?? 0}, baked {layer.Bakes?.BakedNow ?? 0})");
            return;
        }
        var s = layer.PcOf(Id)?.Baked;
        if (layer.Bakes == null || s == null)
        {
            if (frame > 120 && Time.GetTicksMsec() - started > 5000) Done("the player has no bake slot (RemoteBakes off?)");
            return;
        }
        bakedFor = s.Baked ? bakedFor + 1 : 0;
        if (bakedFor < SettleFrames) return;

        var saved = new HashSet<MeshInstance3D>(s.Saved.Select(sv => sv.Mi));
        var rigid = new List<MeshInstance3D>();
        Collect(s.Visual, saved, rigid);
        if (rigid.Count == 0) { Done("the player has no visible marked mesh outside the bake (no worn rigid item)"); return; }
        var hidden = saved.Where(mi => GodotObject.IsInstanceValid(mi) && mi.Visible).ToList();
        foreach (var mi in hidden) mi.Visible = false;
        NodeFade.Set(s.Visual, Half, false);
        var fails = new List<string>();
        if (!hidden.Any(NodeFade.Active) || hidden.Any(mi => NodeFade.AlphaOf(mi) != null))
            fails.Add("the fade does not hold the hidden baked meshes by their casts only");
        if (rigid.Any(mi => NodeFade.AlphaOf(mi) != Half)) fails.Add("a worn rigid item is not at the fade's factor before the unbake");
        s.Unbake();
        if (s.Baked) fails.Add("Unbake left the player on the bake");
        foreach (var mi in rigid)
            if (NodeFade.AlphaOf(mi) != Half)
                fails.Add($"{mi.Name} is at {NodeFade.AlphaOf(mi)?.ToString() ?? "no fade"} right after the unbake, not {Half}");
        foreach (var mi in hidden) mi.Visible = true;
        NodeFade.Set(s.Visual, 1f, true);
        GD.Print($"remote bake fade: {rigid.Count} worn rigid items, {hidden.Count} baked meshes hidden at the fade's start");
        Done(fails.Count == 0 ? null : string.Join("; ", fails.Take(8)));
    }

    static void Collect(Node n, HashSet<MeshInstance3D> saved, List<MeshInstance3D> into)
    {
        if (n is MeshInstance3D mi && mi.Visible && mi.HasMeta(NodeFade.Meta) && !saved.Contains(mi)) into.Add(mi);
        foreach (var c in n.GetChildren()) Collect(c, saved, into);
    }

    void Done(string fail)
    {
        GD.Print($"remote bake fade: {(fail == null ? "ok" : "FAIL " + fail)}");
        layer = null;
        GetTree().Quit(fail == null ? 0 : 1);
    }
}
