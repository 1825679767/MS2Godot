using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>
/// BirthdayCard (in 0x111) and WeddingBillboard (in 0x12A). The birthday card's mode 1 gives a player's birthday
/// (CSceneStateGame::OnBirthdayCard @0x14173c7a0); the wedding billboard's list goes to the open UIWeddingBillboardDialog (its own raw
/// handler, registered from its OnLoadComplete until its close), so a list with no dialog open is read and dropped.
/// </summary>
public partial class LiveSession
{
    /// <summary>A wedding billboard packet read; the open billboard dialog subscribes while it is open.</summary>
    public event Action<WeddingBillboardMessage> WeddingBillboardReceived;
    /// <summary>The last birthday given for the own player (0 for none yet), for the live check.</summary>
    public long OwnBirthdayGiven { get; private set; }

    /// <summary>OnBirthdayCard: mode 1 reads the player's object id and birthday (WorldService::FindPCById, PC::FUN_141660000 sets
    /// m_n11e8); other modes are not read. Another player's birthday is not kept, as nothing in the client reads it: the only readers
    /// of m_n11e8 are PC::FUN_141660030 (pc.cpp:1974) and GetBirthday (uibirthdaycarddialog.cpp:125), and both run on the local
    /// player only (UIBirthdayCardDialog::FUN_140bb9960, uibirthdaycarddialog.cpp:105-115, takes WorldService::GetLocalPlayer;
    /// CNametagSymbolTable::CheckCondition, nametagsymboltable.cpp:236-242, takes GetLocalPlayer too; the remote name tags'
    /// symbol line takes the insignia id the server sent, never a condition). So a birthday of another object has no effect.</summary>
    void OnBirthdayCard(RawPacket p)
    {
        var m = BirthdayCardMessage.Read(p.Reader());
        if (m is not BirthdayCardMessage.Set s) { ReadNotApplied("BirthdayCard", ((BirthdayCardMessage.Other)m).Mode); return; }
        Godot.GD.Print($"live: BirthdayCard mode 1: object {s.ObjectId} birthday {s.Birthday} (own object {selfObject})");
        if (s.ObjectId == selfObject && Me.User != null) { Me.User.Birthday = s.Birthday; OwnBirthdayGiven = s.Birthday; }
        // another object: PC::FUN_141660000 stores it on that PC, which no reader asks (see above); nothing to apply
    }

    /// <summary>SendOp::BirthdayCard, SendOp::WeddingBillboard and SendOp::Wedding (the married couple's window) through FUN_140710590.</summary>
    public void SendBirthdayWedding(IOutPacket packet) { Godot.GD.Print($"live: sent {packet.GetType().Name}"); Send(packet); }

    /// <summary>The raw handler of UIWeddingBillboardDialog (FUN_140fc3300): handed to the open dialog.</summary>
    void OnWeddingBillboard(RawPacket p)
    {
        var m = WeddingBillboardMessage.Read(p.Reader());
        if (WeddingBillboardReceived == null) { ReadNotApplied("WeddingBillboard", 0); return; }
        WeddingBillboardReceived.Invoke(m);
    }

    /// <summary>
    /// FUN_1411a5110(group, name, "", 1, no position, 1.0, 0): the greeting sound, object kind 1 with no transform, so it is not placed
    /// and not view-tested (<see cref="FieldAudio.PlaySoundEventNoPlace"/>).
    /// </summary>
    public void PlayBirthdaySound(string group, string name) => FieldAudio.Instance?.PlaySoundEventNoPlace(group + "/" + name, 1);
}
