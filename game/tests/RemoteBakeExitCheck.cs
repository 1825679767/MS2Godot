using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/remote_bake_exit.tscn, game data) of the field's exit while another player's body bake is still being
/// made on a worker (RemoteBakes): the exit must let that work go, so the bake it hands back holds no texture image (about
/// 12.8 MB of native memory nothing would release before the collector) and no work keeps running into the next field's
/// load. The cache is a fresh folder, so the body's first bake is made (seconds), not read; the player spawns, and once the
/// bake is under way the bake node leaves the tree, as at a field change. Quits with 0 when the bake's work ends holding no
/// image within its time, else 1.
/// </summary>
public partial class RemoteBakeExitCheck : Node3D
{
    const int Id = 5;
    const double TimeoutSeconds = 120, WorkAfterExitSeconds = 60;
    RemoteLayer layer;
    RemoteBakes bakes;
    Task<AnimBake> work;
    string dir;
    int frame, settle;
    ulong started, exitedAt;

    public override void _Ready()
    {
        dir = Path.Combine(OS.GetUserDataDir(), "checks", $"remote-bake-exit-{System.Environment.ProcessId}");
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
        double secs = (Time.GetTicksMsec() - started) / 1000.0;
        if (bakes == null)
        {
            if (secs > TimeoutSeconds) { Done($"no body bake started in {TimeoutSeconds} s"); return; }
            work ??= layer.Bakes?.BuildingWork(1);
            if (work == null) { if (frame > 120 && layer.Bakes == null) Done("no bake node (RemoteBakes off?)"); return; }
            if (work.IsCompleted) { Done("the body's bake was done before the exit: nothing to check (the cache folder was not fresh?)"); return; }
            // the field's change: the bake node leaves the tree while its worker makes the bake
            bakes = layer.Bakes;
            bakes.GetParent().RemoveChild(bakes);
            exitedAt = Time.GetTicksMsec();
            GD.Print($"remote bake exit: left the tree {secs:F1} s after the spawn, the bake still being made");
            return;
        }
        double after = (Time.GetTicksMsec() - exitedAt) / 1000.0;
        if (!work.IsCompleted)
        {
            if (after > WorkAfterExitSeconds) Done($"the bake's work still runs {WorkAfterExitSeconds} s after the exit");
            return;
        }
        // the work's end runs its release on a worker: a few frames for it
        if (++settle < 30) return;
        var r = work.IsCompletedSuccessfully ? work.Result : null;
        GD.Print($"remote bake exit: the work ended {after:F2} s after the exit, result {(r == null ? "none" : r.HoldsImage ? "holding its image" : "released")}");
        Done(r != null && r.HoldsImage ? $"the bake made after the exit still holds its texture image ({r.TextureBytes / 1048576.0:F1} MB)" : null);
    }

    void Done(string fail)
    {
        GD.Print($"remote bake exit: {(fail == null ? "ok" : "FAIL " + fail)}");
        layer = null;
        bakes?.QueueFree();
        RemoteBakes.StoreDir = null;
        try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (IOException) { }
        GetTree().Quit(fail == null ? 0 : 1);
    }
}
