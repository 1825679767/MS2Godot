using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

/// <summary>
/// Another player's death bookkeeping and visuals: the revival flag and confirm count PC::IsRevivalBlocked reads, the tomb
/// (PC m_spFC8, <see cref="PlayerTombstone"/>) and its UITombStoneBar entity (<see cref="Ui.TombGaugeBar"/>, made once per PC
/// by PC::FUN_141657730).
/// </summary>
public sealed class RemoteDeath
{
    /// <summary>PC m_n10e8, m_n10ec and m_n10f0: the confirm end tick and count (FieldAddUser, RevivalConfirm, expired by
    /// PC::FUN_141661ac0) and the revival flag (FieldAddUser, DeadUser, Revival, vfunc_137 with a confirm count).</summary>
    public readonly Ms2.Net.Packets.PcRevival Revival = new();
    /// <summary>The buffs' IsDisableRevivalHere (the PC's AdditionalCliList).</summary>
    public Func<bool> BuffsDisableRevival = () => false;
    /// <summary>PC::IsRevivalBlocked (pc.cpp:2009): a confirm count, the revival flag or the buffs' IsDisableRevivalHere.</summary>
    public bool RevivalBlocked => Revival.Blocked || BuffsDisableRevival();
    /// <summary>PC m_nFF4: the PC was seen dying (PC::vfunc_137 ran it, pc.cpp:4597), cleared by the tomb's break
    /// (FUN_14165d550, pc.cpp:3506); the tomb's entity add starts it in regen when set (PC::FUN_14165c970, pc.cpp:2666).</summary>
    public bool SeenDying { get; private set; }

    /// <summary>PC::vfunc_137 ran the dying (OnDeadUser, or OnUserState 12 on a PC that did not take the state): m_nFF4 and
    /// m_n10f0 (pc.cpp:4597-4599).</summary>
    public void Died()
    {
        SeenDying = true;
        Revival.Died();
    }

    /// <summary>The tomb while it stands, else null or a freed node.</summary>
    public PlayerTombstone Tomb { get; private set; }
    public Ui.TombGaugeBar Bar { get; private set; }

    /// <summary>
    /// StateDead::vfunc_4's PC part (statedead.cpp:107-146; the own-player block FUN_1417b84b0 is MyPC only): the body
    /// (<see cref="RemotePc.EnterDead"/>); the normal death builds the tomb under <paramref name="parent"/>
    /// (PC::FUN_14165cac0: MS2TombStoneDark while the revival is blocked) and shows the bar, made on the first death with
    /// <paramref name="anchor"/> (the PC's Eff_UI point); <paramref name="hostile"/> is the local player's PC::vfunc_122 on this PC;
    /// <paramref name="gem"/> its worn tomb gem (the tomb's skin, pc.cpp:4058-4078).
    /// </summary>
    public void Enter(Node3D parent, PackSet packs, ModelBuilder builder, RemotePc pc, Func<Vector3> anchor, bool inPlace, int reviveAnim, Func<bool> hostile = null,
        Ms2.Ui.TombGems.Worn gem = null)
    {
        pc.EnterDead(inPlace, reviveAnim);
        if (inPlace) return;
        if (Tomb != null && GodotObject.IsInstanceValid(Tomb)) Tomb.QueueFree();
        Tomb = PlayerTombstone.Build(parent, packs, builder, pc.Body, () => pc.States.Cur == Ms2.Net.Replay.RemotePcStates.StateDead, RevivalBlocked,
            SeenDying, gem, cubes: LiveSession.Instance?.FieldCubeCells());
        if (Bar != null) return;
        Bar = new Ui.TombGaugeBar(World.FieldContents.Ui(packs), World.FieldContents.Constants(packs), () => anchor(),
            parent.GetViewport().GetVisibleRect().Size)
        {
            Tomb = () => Tomb, Dead = () => pc.States.Dead, RevivalBlocked = () => RevivalBlocked,
            Hostile = hostile ?? (() => false),
        };
        parent.AddChild(Bar);
    }

    /// <summary>The Tombstone packet's PC::FUN_14165d300 (pc.cpp:3464) on the standing tomb: its hit or break and the bar's
    /// stage; a break (FUN_14165d550) clears <see cref="SeenDying"/>. Returns the stage, null without a tomb or for a break.</summary>
    public int? Hit(int kind, int value, int hitter, Ms2.Formats.World.ClientConstants constants, Vector3? viewer, Func<uint> rand)
    {
        if (Tomb == null || !GodotObject.IsInstanceValid(Tomb)) return null;
        Tomb.PlayPacketSounds(kind, hitter, false, constants, viewer, rand);
        var stage = Tomb.Hit(kind, value);
        if (kind == 0) SeenDying = false;
        return stage;
    }

    /// <summary>The tomb and the bar freed with the PC (UserRemoved, a replacing UserAdded).</summary>
    public void Free()
    {
        if (Tomb != null && GodotObject.IsInstanceValid(Tomb)) Tomb.QueueFree();
        if (Bar != null && GodotObject.IsInstanceValid(Bar)) Bar.QueueFree();
        Tomb = null; Bar = null;
    }
}
