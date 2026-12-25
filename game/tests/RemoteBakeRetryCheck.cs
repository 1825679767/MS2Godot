using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/remote_bake_retry.tscn, game data) of the managed bytes a blocked player's swap retry costs on the baked
/// pose route (RemoteBakes): a player the bake cannot take yet (here a fade on its meshes, as a stealth buff's) is tried again
/// every 0.5 s for as long as the block lasts, and each try walks the player's meshes. The walk must reuse the bake's own
/// list, not allocate one per try. The player wears the female knight's starter look and fades to half before its first swap;
/// once its body's bake is ready the tries are counted. Quits with 0 when <see cref="TriesWanted"/> tries, all refused as
/// "fading", allocated at most <see cref="MaxBytesPerTry"/> bytes each on average, else 1. What a try keeps allocating
/// (288 bytes) is the clip name it reads from the AnimationPlayer (a StringName and its string), read fresh at each try on
/// purpose; a list per try made it 896.
/// </summary>
public partial class RemoteBakeRetryCheck : Node3D
{
    const int Id = 5, TriesWanted = 10;
    const long MaxBytesPerTry = 400;
    const double TimeoutSeconds = 300;
    RemoteLayer layer;
    int frame, fadedAt = -1;
    bool counting;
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
            Done($"timed out: {RemoteBakes.Retries} of {TriesWanted} tries counted (counting {counting}, slots {layer.Bakes?.SlotCount ?? 0})");
            return;
        }
        var s = layer.PcOf(Id)?.Baked;
        if (layer.Bakes == null || s == null)
        {
            if (frame > 120 && Time.GetTicksMsec() - started > 5000) Done("the player has no bake slot (RemoteBakes off?)");
            return;
        }
        if (s.Baked) { Done("the player swapped in while faded: the fade did not block it"); return; }
        if (fadedAt < 0)
        {
            NodeFade.Set(s.Visual, 0.5f, true);
            fadedAt = frame;
            return;
        }
        int fading;
        lock (RemoteBakes.Refusals) fading = RemoteBakes.Refusals.GetValueOrDefault("fading");
        if (!counting)
        {
            // the first refusal for the fade: the body's bake is ready and the player quiet; count from here
            if (fading == 0) return;
            RemoteBakes.ResetCounters();
            counting = true;
            return;
        }
        if (RemoteBakes.Retries < TriesWanted) return;
        long tries = RemoteBakes.Retries, per = RemoteBakes.RetryBytes / tries;
        GD.Print($"remote bake retry: {tries} tries, {fading} refused as fading, {per} bytes a try");
        if (fading != tries) Done($"{tries - fading} of {tries} tries refused for another reason (refusals: {string.Join(",", RemoteBakes.Refusals.Keys)})");
        else Done(per > MaxBytesPerTry ? $"a blocked try allocates {per} bytes (over {MaxBytesPerTry})" : null);
    }

    void Done(string fail)
    {
        GD.Print($"remote bake retry: {(fail == null ? "ok" : "FAIL " + fail)}");
        layer = null;
        GetTree().Quit(fail == null ? 0 : 1);
    }
}
