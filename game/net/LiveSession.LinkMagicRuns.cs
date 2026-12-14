#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Ms2.Net;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's link magic step (MS2_LIVE_COMBAT_STEP, linkmagic:&lt;skill id&gt;): the server sends no SkillDamage mode 8, so
/// the step hands the raw packet to the same handler a socket packet takes (CSceneStateGame::FUN_14171e9a0). One link from the
/// own player to the nearest npc, one from that npc to the own player; both beams must spawn and stay, then both destroys take
/// them out.
/// </summary>
public partial class LiveSession
{
    /// <summary>SkillDamage mode 8: i64 tag, u8 create, then i32 skill, u16 level, i32 owner, i32 caster.</summary>
    void InjectLinkMagic(long tag, bool create, int skill = 0, int level = 0, int owner = 0, int caster = 0)
    {
        var b = new List<byte> { 8 };
        for (int i = 0; i < 8; i++) b.Add((byte)(tag >> (8 * i)));
        b.Add(create ? (byte)1 : (byte)0);
        if (create)
        {
            I32(b, skill);
            b.Add((byte)level); b.Add((byte)(level >> 8));
            I32(b, owner);
            I32(b, caster);
        }
        InjectInbound(Inbound.SkillDamage, b);
    }

    internal async Task<bool> LinkMagicStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("linkmagic:")) return false;
        int skill = int.Parse(step[10..]);
        if (remote == null || player == null) { check($"{step}: no field", false); return true; }
        FieldNpcs.Placed near = null;
        float best = float.MaxValue;
        foreach (var n in remote.Npcs)
        {
            if (n.ObjectId == 0 || n.Root == null || !GodotObject.IsInstanceValid(n.Root)) continue;
            float d = n.Root.GlobalPosition.DistanceTo(player.GlobalPosition);
            if (d < best) { best = d; near = n; }
        }
        check($"{step}: an npc in the field", near != null);
        if (near == null) return true;
        int made = remote.LinkMagicsMade, spawned = remote.LinkRaysSpawned;
        const long Out = 0x4C494E4B0001, Back = 0x4C494E4B0002;
        InjectLinkMagic(Out, true, skill, 1, selfObject, near.ObjectId);
        InjectLinkMagic(Back, true, skill, 1, near.ObjectId, selfObject);
        await until(() => remote.LinkRaysSpawned >= spawned + 2, 120);
        await frames(20);
        var now = remote.LinksNow;
        GD.Print($"live: link magic step skill {skill}: npc {near.ObjectId} ({near.Row?.Id}) at {best:0} m, made {remote.LinkMagicsMade - made}, " +
                 $"beams spawned {remote.LinkRaysSpawned - spawned}, now {now.Links} links {now.Shown} shown");
        shot($"linkmagic_{skill}.png");
        check($"{step}: both links made", remote.LinkMagicsMade - made == 2);
        check($"{step}: both beams spawned and shown", remote.LinkRaysSpawned - spawned == 2 && now.Shown == 2);
        InjectLinkMagic(Out, false);
        InjectLinkMagic(Back, false);
        await frames(10);
        now = remote.LinksNow;
        GD.Print($"live: link magic step skill {skill}: after the destroys {now.Links} links {now.Shown} shown");
        shot($"linkmagic_{skill}_gone.png");
        check($"{step}: the destroys take both out", now.Links == 0 && now.Shown == 0);
        return true;
    }
}
#endif
