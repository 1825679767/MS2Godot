using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>The other players' Mushking Royale tails on a global session.</summary>
public sealed partial class RemoteLayer
{
    /// <summary>SyncValue for a player of the field; an unknown one does nothing.</summary>
    public void SetSkins(SyncValueMessage m)
    {
        if (!TakeUser(m.ObjectId, out var r)) return;
        r.Skins.Apply(m);
        ApplyTail(r);
    }

    /// <summary>Pvp 0x76.</summary>
    public void SetTailCount(long characterId, int count)
    {
        TakeHeldByCharacter(characterId);
        if (ByCharacter(characterId) is not { } r) return;
        r.Skins.TailCount = count;
        ApplyTail(r);
    }

    /// <summary>The player's tail as its skins say (PC::ReadTailCount and PC::ApplySkin, @gms 0x140ba8020 and 0x140ba8f50).</summary>
    static void ApplyTail(Remote r) => r.Body?.SetOwnTail(r.Skins.TailCount, r.Skins.TailId);
}
