using System;
using System.Collections.Generic;
using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

/// <summary>
/// The pets' share of WorldService's proxies (CSceneStateGame::FUN_14172f500, scenestategame.cpp:11422-11447): mode 9 adds one by its
/// object id with the pet's npc id and point, 11 moves it, 10 takes it away. The proxies go with the field.
/// </summary>
public sealed class PetProxies
{
    public sealed class Proxy
    {
        public int ObjectId, NpcId;
        public Vec3 Position;
    }

    readonly Dictionary<int, Proxy> all = new();

    public IReadOnlyCollection<Proxy> All => all.Values;
    public event Action<Proxy> Added;
    public event Action<int> Removed;

    /// <summary>A proxy that comes again replaces the one held (WorldService::AddProxyObject @0x141bc9aa0, worldservice_1.cpp:5180: SetAt).
    /// <paramref name="skinId"/> is the number after the object id, which makes the proxy a pet's when it is set (CProxyGameObject @0x1416c21c0).</summary>
    public void Apply(byte mode, int objectId, int skinId, int npcId, Vec3 position)
    {
        switch (mode)
        {
            case 9 when skinId != 0:
                var p = new Proxy { ObjectId = objectId, NpcId = npcId, Position = position };
                if (all.Remove(objectId)) Removed?.Invoke(objectId);
                all[objectId] = p;
                Added?.Invoke(p);
                break;
            case 10:
                if (all.Remove(objectId)) Removed?.Invoke(objectId);
                break;
            case 11:
                if (all.TryGetValue(objectId, out var held)) held.Position = position;
                break;
        }
    }

    /// <summary>The field was left.</summary>
    public void Clear()
    {
        if (all.Count == 0) return;
        var ids = new List<int>(all.Keys);
        all.Clear();
        foreach (int id in ids) Removed?.Invoke(id);
    }
}
