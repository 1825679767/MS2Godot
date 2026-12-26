using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/remote_bake_seen.tscn, game data) of the seen keys' cache writes (RemoteBakes): another player who plays
/// sequences its bake lacks has them kept for the next bake and the next session, and the cache file is written on a worker,
/// not on the main thread in the frame the sequence starts (the frame it also goes back to the skeleton). The cache is a fresh
/// folder; the player is baked, then plays three sequences its bake lacks, one a frame. Quits with 0 when none of the writes
/// ran on the main thread and the cache holds the three keys a moment later, else 1.
/// </summary>
public partial class RemoteBakeSeenCheck : Node3D
{
    const int Id = 5, KeysWanted = 3, SettleFrames = 10, MaxSequenceId = 4096;
    const double TimeoutSeconds = 180, StoreWaitSeconds = 10;
    RemoteLayer layer;
    string dir;
    readonly List<string> played = new();
    int frame, bakedFor, seenBefore, writesBefore, nextId;
    ulong started, playedAt;

    public override void _Ready()
    {
        dir = Path.Combine(OS.GetUserDataDir(), "checks", $"remote-bake-seen-{System.Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        RemoteBakes.StoreDir = dir;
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
        if ((Time.GetTicksMsec() - started) / 1000.0 > TimeoutSeconds) { Done($"timed out: {played.Count} of {KeysWanted} keys played"); return; }
        var s = layer.PcOf(Id)?.Baked;
        if (layer.Bakes == null || s == null)
        {
            if (frame > 120 && Time.GetTicksMsec() - started > 5000) Done("the player has no bake slot (RemoteBakes off?)");
            return;
        }
        if (playedAt == 0)
        {
            if (played.Count == 0)
            {
                bakedFor = s.Baked ? bakedFor + 1 : 0;
                if (bakedFor < SettleFrames) return;
                seenBefore = RemoteBakes.KeysSeen;
                writesBefore = RemoteBakes.SeenWritesOnMain;
            }
            // a sequence of the body's the bake lacks, loaded on its first play as a skill or an emotion the bake was not
            // made with is (ActionAnims.Sequence)
            string key = null;
            for (; nextId < MaxSequenceId && key == null; nextId++)
            {
                string name = s.Pc.Anims.SequenceName(nextId);
                if (string.IsNullOrEmpty(name) || s.Gen.Body.Lib.HasAnimation(name.ToLowerInvariant())) continue;
                string k = s.Pc.Anims.Sequence(name);
                if (k != null && !s.Gen.Seq.ContainsKey(k) && !played.Contains(k)) key = k;
            }
            if (key == null) { Done($"only {played.Count} sequences the bake lacks in the body's sequence list"); return; }
            played.Add(key);
            s.Begun(key, 0.1f);
            if (played.Count == KeysWanted) playedAt = Time.GetTicksMsec();
            return;
        }
        int seen = RemoteBakes.KeysSeen - seenBefore, onMain = RemoteBakes.SeenWritesOnMain - writesBefore;
        if (seen != KeysWanted) { Done($"{seen} of {KeysWanted} played keys taken as seen ({string.Join(",", played)})"); return; }
        if (onMain > 0) { Done($"{onMain} seen-key cache writes on the main thread for {KeysWanted} new keys"); return; }
        var stored = layer.Bakes.StoredSeen(1);
        if (played.All(stored.Contains))
        {
            GD.Print($"remote bake seen: {KeysWanted} keys ({string.Join(",", played)}) stored {(Time.GetTicksMsec() - playedAt) / 1000.0:F2} s after the last, none written on the main thread");
            Done(null);
            return;
        }
        if ((Time.GetTicksMsec() - playedAt) / 1000.0 > StoreWaitSeconds)
            Done($"the cache holds {played.Count(stored.Contains)} of the {KeysWanted} keys {StoreWaitSeconds} s after they were played");
    }

    void Done(string fail)
    {
        GD.Print($"remote bake seen: {(fail == null ? "ok" : "FAIL " + fail)}");
        layer = null;
        RemoteBakes.StoreDir = null;
        try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (IOException) { }
        GetTree().Quit(fail == null ? 0 : 1);
    }
}
