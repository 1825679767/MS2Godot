namespace Ms2.Ui.Hud;

public sealed partial class MinimapController
{
    /// <summary>
    /// Another channel of the map comes in under the minimap that stays (docs/server-extensions.md, SeamlessChannel; not the
    /// original client's, whose minimap is opened again for the field it loads): every entity of the old channel's objects goes,
    /// that is the other players, the npcs, the interact objects, the pings and the storm markers. The old server's object ids mean
    /// nothing on the new one and may name another object there, so a mark that stayed would also keep the new object's away. What
    /// is the map's or the character's (the image, the taxi, the friends' homes, the own arrow) stays. The next refresh makes the
    /// new channel's interact objects (<see cref="InvalidateEntities"/>).
    /// </summary>
    public void ChannelLeft()
    {
        bool movie = Host?.Entity != null;
        foreach (var o in others)
        {
            if (o.Clip != null && movie) Host.Invoke("removeEntity", o.Clip, CharId(o.CharacterId));
            o.Clip = null;
        }
        others.Clear();
        if (movie)
        {
            foreach (var p in pings.Values) if (p.Clip != null) Host.Invoke("removeEntity", p.Clip, "");
            foreach (var m in stormMarkers.Values) if (m.Clip != null) Host.Invoke("removeEntity", m.Clip, "");
            RemoveNpcAndNamedEntities();
        }
        pings.Clear();
        carriedPings = [];
        stormMarkers.Clear();
        npcs.Clear();
        named.Clear();
        InvalidateEntities();
    }
}
