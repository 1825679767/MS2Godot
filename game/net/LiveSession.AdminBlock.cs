using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    Ms2.Ui.BlockBook blocks;
    /// <summary>CSceneStateGame::GetBlockManager (CBlockManager): the account blocks of the AdminBlock packets, checked
    /// against this session's server clock; the HUD sets its notice line and boxes.</summary>
    public Ms2.Ui.BlockBook Blocks => blocks ??= new Ms2.Ui.BlockBook
    {
        ServerNow = () => ServerTime, ZoneOffset = () => Ms2.Net.MsTime.CalcZoneOffset,
    };

    /// <summary>CSceneStateGame::OnAdminBlock @0x141721c90: CBlockManager::OnBlockPacket.</summary>
    void OnAdminBlock(AdminBlockPacket packet)
    {
        GD.Print($"live: admin block {packet}");
        Blocks.Apply(packet);
    }
}
