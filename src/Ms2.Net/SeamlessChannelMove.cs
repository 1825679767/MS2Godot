using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Net;

/// <summary>
/// A channel change that keeps the loaded field (docs/server-extensions.md, bit 7): the ask before the Channel request, the word of
/// the server the player leaves and that of the one the player comes to. Not the original client's, whose every GameToGame
/// takes the field down. Without one of the words, or with one that names another map, the move is the client's, loading screen included.
/// </summary>
public sealed class SeamlessChannelMove
{
    int asked, granted;

    /// <summary>An ask went out and its GameToGame has not come.</summary>
    public bool Asks => asked != 0;

    /// <summary>
    /// The ask that goes out right before the Channel request; null (nothing is sent) on a connection without the extension and when
    /// <paramref name="keepableMap"/> is 0, a field that cannot be kept. An earlier ask is over either way.
    /// </summary>
    public SeamlessChannelAsk Ask(ExtensionSet agreed, short channel, int keepableMap)
    {
        Clear();
        if (keepableMap == 0 || !agreed.Has(ServerExtension.SeamlessChannel)) return null;
        asked = keepableMap;
        return new SeamlessChannelAsk(channel, keepableMap);
    }

    /// <summary>The leaving server's word. Only one for the map this client asked to keep counts.</summary>
    public void Granted(SeamlessChannelKept word) => granted = word != null && word.MapId == asked ? asked : 0;

    /// <summary>
    /// A GameToGame came: the map it may keep, or 0 for the loading screen. The ask and the word are used up, so no later move
    /// (a portal, a party's, a GM's) takes them.
    /// </summary>
    public int Take(GameToGame m, int keepableMap)
    {
        int map = granted;
        Clear();
        return m is { Ok: true } && map != 0 && m.FieldId == map && keepableMap == map ? map : 0;
    }

    /// <summary>The ask and the word are over (another field, another session).</summary>
    public void Clear() => asked = granted = 0;

    /// <summary>The coming server's entry keeps <paramref name="map"/>: it said so and it is that map as an open field.</summary>
    public static bool Kept(GameEntry e, int map) =>
        map != 0 && e != null && e.KeptMap == map && Open(e.Field) && e.Field.MapId == map;

    /// <summary>An entry into an open field: no type, instance or dungeon, so nothing of it hangs on the entry itself.</summary>
    public static bool Open(RequestFieldEnter f) =>
        f is { Error: 0, FieldType: 0, InstanceType: 0, DungeonId: 0 } && f.MapId != 0;
}
