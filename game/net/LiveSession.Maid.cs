using System;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// FieldMaid (CSceneStateGame::OnFieldMaid, scenestategame.cpp:1714), UserMaid (OnUserMaid, :1717) and MaidCraftItem
/// (CNetworkService, networkservice.cpp:693): read here into <see cref="Maids"/>; the HUD's maid dialog follows its events.
/// </summary>
public partial class LiveSession
{
    public event Action<FieldMaidPacket> FieldMaidReceived;
    public event Action<UserMaidPacket> UserMaidReceived;
    public event Action<MaidCraftItemPacket> MaidCraftItemReceived;

    Ms2.Ui.MaidBook maids;
    /// <summary>CFieldMaidManager, CUserMaidManager and CManufactureManager's records.</summary>
    public Ms2.Ui.MaidBook Maids => maids ??= new Ms2.Ui.MaidBook();

    /// <summary>CFieldMaidManager::OnPacket (@0x14127e250).</summary>
    void OnFieldMaid(FieldMaidPacket packet)
    {
        GD.Print($"live: field maid {packet}");
        Maids.Apply(packet);
        FieldMaidReceived?.Invoke(packet);
    }

    /// <summary>CUserMaidManager::OnPacket (@0x14127e550).</summary>
    void OnUserMaid(UserMaidPacket packet)
    {
        GD.Print($"live: user maid {packet}");
        Maids.Apply(packet);
        if (packet is UserMaidPacket.Property p) remote?.MarkNpcTagDirty(p.NpcObjectId);   // maidmanager.cpp:171-177
        UserMaidReceived?.Invoke(packet);
    }

    /// <summary>CManufactureManager::OnPacket: the records are kept (the open status window 0x4ec9 refills on them); the HUD
    /// gives the result and reward modes to the open manufacture dialog (0x4ec0).</summary>
    void OnMaidCraftItem(MaidCraftItemPacket packet)
    {
        GD.Print($"live: maid craft item {packet}");
        Maids.Apply(packet);
        MaidCraftItemReceived?.Invoke(packet);
    }

    /// <summary>The world's unload (worldservice_1.cpp:10017): CFieldMaidManager::RemoveAllMaids.</summary>
    void NewFieldMaids() => maids?.ClearField();
}
