using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>The pets' proxies (ProxyGameObj modes 9 to 11, scenestategame.cpp:11422-11447): what the minimap marks as pets.</summary>
public partial class LiveSession
{
    readonly Ms2.Ui.Hud.PetProxies petProxies = new();

    /// <summary>The field's pet proxies now, by object id.</summary>
    public Ms2.Ui.Hud.PetProxies PetProxies => petProxies;

    void KeepPetProxy(ProxyGameObj p) => petProxies.Apply(p.Command, p.ObjectId, p.Extra, p.TemplateId, new Ms2.Formats.Model.Vec3(p.Position.X, p.Position.Y, p.Position.Z));

    /// <summary>The object is a pet of the field, someone's or a wild one.</summary>
    public bool IsPetObject(int objectId) => remote?.PetOwnerOrNone(objectId) is >= 0;

    /// <summary>The placed npc's or pet's position in Godot coordinates, null when it is not in the field.</summary>
    public Godot.Vector3? NpcGodotPosition(int objectId) => remote?.NpcGodotPosition(objectId);
}
