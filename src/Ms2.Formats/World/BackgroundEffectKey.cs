using System.Numerics;

namespace Ms2.Formats.World;

/// <summary>
/// A "bgEffect_&lt;file&gt;" animation text key: CGlobalKeyTextCallback::TextKeyEvent @0x140997f80
/// (animationcallbackmanager.cpp:398-427) inserts that effect with the caster kind 7 (background). A listener that is not a
/// character gives no owner, node or place, so what the effect draws sits at the map's origin and its view tests are made
/// there. Only its camera shakes are played here, and those are measured from the model that has the key
/// (<see cref="Shakes"/>), our own choice.
/// </summary>
public static class BackgroundEffectKey
{
    const string Prefix = "bgEffect_";

    /// <summary>The caster kind of the key's effects (:405).</summary>
    public const int Kind = 7;

    /// <summary>The effect file a text key names; null for another key, or one with no file (InsertEffect refuses an empty
    /// name, effectservice.cpp:1265).</summary>
    public static string File(string key) =>
        key != null && key.Length > Prefix.Length && key.StartsWith(Prefix, StringComparison.Ordinal) ? key[Prefix.Length..] : null;

    /// <summary>
    /// The vibrate parts one play of the key's effect makes, into <paramref name="into"/> (cleared first). CreateEffect
    /// (effectservice.cpp:287-330) tests each at the request's place against the background's vibrate distance of the graphics
    /// quality (1500 to 3000), and the camera shakes for a <paramref name="viewer"/> nearer than that.
    /// Our own choice: the place is <paramref name="at"/>, the model's own (a tomb's). In the original it stays the map's
    /// origin, as the request has no node or transform (Unk_SkipCheck's m_pos, effectskipmgr.cpp:122): a tomb beside the
    /// player shook nothing on most of a map, and one far away shook the camera of a player at the origin.
    /// </summary>
    public static List<EffectPart> Shakes(IReadOnlyList<EffectPart> parts, EffectSkipTable skip, Vector3 at, Vector3? viewer, uint tick, List<EffectPart> into)
    {
        var owner = EffectOwner.OfKind(Kind);
        EffectRandom.PlayList(parts, 0, tick, into, owner);
        for (int i = into.Count - 1; i >= 0; i--)
        {
            var p = into[i];
            if (p.TypeId != EffectSkipTable.TypeVibrate || p.SkippedFor(owner) || skip != null && skip.PartOutOfView(p, Kind, at, viewer))
                into.RemoveAt(i);
        }
        return into;
    }
}
