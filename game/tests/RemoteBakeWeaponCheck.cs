using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/remote_bake_weapon.tscn, game data) of another player's weapon on the baked pose route (RemoteBakes): a
/// battle stance change while the player is on the bake re-points the weapon's bone attachment from the sheathed bone to the
/// hand and back (EquipApplier.WeaponRig.SetState), and the bake must then set the attachment from the new bone, as the
/// skeleton route does. The player wears the female knight's starter look with its weapon and flips its stance a few times;
/// after each flip it is still on the bake for, every bone attachment on its skeleton must sit at the bake's pose of the bone
/// it names now. Before the fix the bake kept the bones it read at the swap, so a drawn weapon stayed on the back.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteBakeWeaponCheck : Node3D
{
    const int Id = 5, FlipsWanted = 4, SettleFrames = 10, CheckAfter = 3;
    const double TimeoutSeconds = 300;
    RemoteLayer layer;
    readonly List<string> fails = new();
    readonly Dictionary<BoneAttachment3D, string> before = new();
    int frame, bakedFor, flipFrame = -1, flipsChecked, moved;
    bool inBattle;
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
        if (!items.Any(i => i.Slot == EquipSlot.RH)) { Done("the female knight's starter look has no right-hand weapon"); return; }
        var u = new FieldAddUser { ObjectId = Id, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1, Job = 10 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        u.Equips.AddRange(items);
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        started = Time.GetTicksMsec();
    }

    public override void _Process(double delta)
    {
        // this node processes before RemoteBakes (priority 500): AnimClock.Now is the time its last frame set the bones at
        if (layer == null) return;
        frame++;
        if ((Time.GetTicksMsec() - started) / 1000.0 > TimeoutSeconds)
        {
            Done($"timed out: {flipsChecked} of {FlipsWanted} flips checked on the bake (slots {layer.Bakes?.SlotCount ?? 0}, baked {layer.Bakes?.BakedNow ?? 0})");
            return;
        }
        var s = layer.PcOf(Id)?.Baked;
        if (layer.Bakes == null || s == null)
        {
            if (frame > 120 && Time.GetTicksMsec() - started > 5000) Done("the player has no bake slot (RemoteBakes off?)");
            return;
        }
        if (flipFrame >= 0)
        {
            if (frame < flipFrame + CheckAfter) return;
            flipFrame = -1;
            bakedFor = 0;
            // the flip played a clip the bake lacked: the player went back to the skeleton, which rescans; wait for the next swap
            if (!s.Baked) return;
            int m = 0;
            foreach (var (att, bone) in before) if (GodotObject.IsInstanceValid(att) && att.BoneName != bone) m++;
            if (m == 0) { fails.Add($"flip {flipsChecked + 1} to {(inBattle ? "battle" : "peace")}: no bone attachment changed its bone"); }
            moved += m;
            CheckBones(s, $"flip {flipsChecked + 1} to {(inBattle ? "battle" : "peace")}");
            if (++flipsChecked >= FlipsWanted) { Done(null); return; }
            return;
        }
        bakedFor = s.Baked ? bakedFor + 1 : 0;
        if (bakedFor < SettleFrames) return;
        if (flipsChecked == 0) CheckBones(s, "before the first flip");
        before.Clear();
        foreach (var c in s.Skel.GetChildren())
            if (c is BoneAttachment3D att) before[att] = att.BoneName;
        inBattle = !inBattle;
        layer.Tracker.Events.Enqueue(new UserBattleEvent(0, Id, (byte)(inBattle ? 1 : 0)));
        flipFrame = frame;
    }

    void CheckBones(RemoteBakes.Slot s, string when)
    {
        double now = AnimClock.Now;
        int n = 0;
        foreach (var c in s.Skel.GetChildren())
        {
            if (c is not BoneAttachment3D att || att.UseExternalSkeleton || att.OverridePose || att.GetChildCount() == 0) continue;
            int bone = s.Skel.FindBone(att.BoneName);
            if (bone < 0 || !s.Player.CanPoseBone(bone)) continue;
            var want = s.Player.BoneGlobal(bone, now);
            var got = att.Transform;
            float d = got.Origin.DistanceTo(want.Origin);
            float r = (got.Basis.X - want.Basis.X).Length() + (got.Basis.Y - want.Basis.Y).Length() + (got.Basis.Z - want.Basis.Z).Length();
            if (d > 0.01f || r > 1e-3f) fails.Add($"{when}: {att.Name} on {att.BoneName} sits {d:F2} away (basis {r:F3}) from its bone's baked pose");
            n++;
        }
        if (n == 0) fails.Add($"{when}: no bone attachment to check");
        GD.Print($"remote bake weapon: {when}: {n} attachments checked");
    }

    void Done(string fail)
    {
        if (fail != null) fails.Add(fail);
        GD.Print($"remote bake weapon: {flipsChecked} flips checked on the bake, {moved} attachments re-pointed");
        GD.Print($"remote bake weapon: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.Take(8)))}");
        layer = null;
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
