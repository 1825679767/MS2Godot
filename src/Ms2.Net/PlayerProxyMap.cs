using System;
using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2.Net;

/// <summary>
/// The players of WorldService's proxy map (m_930, CProxyGameObject by proxy id): the 0x7E commands 3 (add), 4 (remove) and 5
/// (update) of CSceneStateGame::FUN_14172f500 (scenestategame.cpp:11335-11392). The own character's proxy is one of them. The
/// client finds a player's proxy by a walk over the map (FindProxyObjectByOwner, worldservice_1.cpp:5211); here an index by
/// character id gives the same proxy without the walk.
/// </summary>
public sealed class PlayerProxyMap {
    readonly Dictionary<int, ProxyGameObj> byId = new();
    readonly Dictionary<long, ProxyGameObj> byCharacter = new();

    public int Count => byId.Count;
    public Dictionary<int, ProxyGameObj>.ValueCollection All => byId.Values;

    /// <summary>AddProxyObject (worldservice_1.cpp:5180): the map's entry of that proxy id is set.</summary>
    public void Add(ProxyGameObj p) {
        if (byId.TryGetValue(p.ObjectId, out var old)) Remove(old.ObjectId);
        byId[p.ObjectId] = p;
        byCharacter[p.CharacterId] = p;
    }

    /// <summary>RemoveProxyObject (:5188); the removed proxy, null for an unknown id. A character that has come back under a new
    /// proxy id before its old one goes keeps the new one.</summary>
    public ProxyGameObj Remove(int objectId) {
        if (!byId.Remove(objectId, out var gone)) return null;
        if (byCharacter.TryGetValue(gone.CharacterId, out var held) && ReferenceEquals(held, gone)) {
            byCharacter.Remove(gone.CharacterId);
            foreach (var p in byId.Values) if (p.CharacterId == gone.CharacterId) byCharacter[p.CharacterId] = p;
        }
        return gone;
    }

    /// <summary>Command 5 on the held proxy (<see cref="ProxyGameObj.Take"/>); it, or null for an unknown id.</summary>
    public ProxyGameObj Update(ProxyGameObj update) {
        if (!byId.TryGetValue(update.ObjectId, out var held)) return null;
        held.Take(update);
        return held;
    }

    /// <summary>FindProxyObjectByOwner (:5211); null for none and for id 0.</summary>
    public ProxyGameObj ByCharacter(long characterId) => characterId != 0 ? byCharacter.GetValueOrDefault(characterId) : null;

    /// <summary>FindProxyObjectByName (:5225): the exact name.</summary>
    public ProxyGameObj ByName(string name) {
        foreach (var p in byId.Values) if (p.Name == name) return p;
        return null;
    }

    public void Clear() { byId.Clear(); byCharacter.Clear(); }
}
