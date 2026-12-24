namespace Ms2Godot.Net;

/// <summary>The other players the party window's spectate can watch (UIPartyDialog onCameraClick, uipartydialog.cpp:651-662).</summary>
public partial class LiveSession
{
    /// <summary>WorldService::FUN_141bd1530: the pc of that character id now in the field, or null. The own pc is not among
    /// the other players; the party window shows no camera icon on the own slot (FillMemberObject flag 0x100).</summary>
    public Ms2.Ui.Hud.ObservedPc PcOfCharacter(long characterId)
    {
        if (remote == null) return null;
        foreach (var pc in remote.Pcs)
            if (pc.CharacterId == characterId) return new Ms2.Ui.Hud.ObservedPc(pc.ObjectId, pc.Name);
        return null;
    }

    /// <summary>The watched pc's place for the camera (<see cref="RemoteLayer.RootPositionOf"/>); null when it is gone.</summary>
    public Godot.Vector3? PcCameraPosition(int objectId) => remote?.RootPositionOf(objectId);

    /// <summary>The watched pc (<see cref="RemoteLayer.PcOf"/>); null when it is gone.</summary>
    public RemotePc PcOf(int objectId) => remote?.PcOf(objectId);

    /// <summary>The watched pc's rotation z in degrees (<see cref="RemoteLayer.UserRotZ"/>); null when it is gone.</summary>
    public float? PcRotZ(int objectId) => remote?.UserRotZ(objectId);

    /// <summary>A local trigger camera's turn of the watched pc (<see cref="RemoteLayer.SetUserRotZ"/>).</summary>
    public void SetPcRotZ(int objectId, float rotZ) => remote?.SetUserRotZ(objectId, rotZ);

    /// <summary>CameraMgr::SetTarget's FUN_1416781a0 on the watched pc (<see cref="RemoteLayer.SetUserCameraMode"/>).</summary>
    public void SetPcCameraMode(int objectId, int mode) => remote?.SetUserCameraMode(objectId, mode);

    /// <summary>The watched pc's buff hide (<see cref="RemoteLayer.UserBuffHidden"/>).</summary>
    public bool PcBuffHidden(int objectId) => remote?.UserBuffHidden(objectId) ?? false;

    /// <summary>Another player whose figure the screen does not show (<see cref="RemoteLayer.UserUnseen"/>).</summary>
    public bool PcUnseen(int objectId) => remote?.UserUnseen(objectId) ?? false;
}
