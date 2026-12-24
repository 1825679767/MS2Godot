namespace Ms2.Ui.Hud;

/// <summary>
/// Per-target hit effect throttle based on CMagicService::FUN_14146c990 @0x14146c990 (magicdata.cpp:2991-3025). The
/// original client kept a single last play tick (GameObject +0x11c, 0 at first) and last tick per effect key (m_map120,
/// GameObject::FUN_14123dc30 / FUN_14123dcb0 @0x14123dcb0) shared across every caster, so party members' rapid hits on a
/// boss starved the local player's own hit sparks. Deliberate improvement: each target keeps two independent buckets —
/// one for the local player and own pet (caster kind 1 or 2, <see cref="IsOwn"/>) and one for all other casters — each
/// keeping the original 150 ms object gap and 300 ms per-key gap. Solo play is identical to the original client; in
/// groups other players can no longer suppress local hit feedback. Every caller (arrow bounce-off, mode 1 effectHit
/// FUN_14146b440, mode 5/6 FUN_14146bc80) shares one instance; state goes with the object (<see cref="Remove"/>) and with
/// the field (<see cref="Clear"/>). Under the global client's data nothing asks it: that client has no throttle
/// (<see cref="DamageHitEffects.WithoutThrottle"/>).
/// </summary>
/// <remarks>
/// The client's key is the damage's m_nNameIndex, SkillDataTable::IndexSensors' number for the effectHit name (one per
/// distinct name); here the name itself is the key. An empty name has no number (0): FUN_14146c990 returns without a play.
/// The numbering runs over the skill files in the parallel load's order, so the one name numbered 0 (never played) is not
/// fixed and is not ported.
/// </remarks>
public sealed class HitEffectThrottle
{
    /// <summary>FUN_14146c990's nShort and nLong.</summary>
    public const uint ObjectGapMs = 150, KeyGapMs = 300;

    /// <summary>Whether <paramref name="casterKind"/> (WorldService::GetObjectKind, <see cref="DamageHitEffects.KindOf"/>)
    /// uses the local player's isolated throttle bucket: 1 (local PC) or 2 (local PC's pet).</summary>
    public static bool IsOwn(int casterKind) => casterKind is 1 or 2;

    sealed class Times
    {
        public uint Last;
        public readonly Dictionary<string, uint> ByKey = new(StringComparer.Ordinal);
    }

    sealed class Entry
    {
        public Times Own;
        public Times Other;
    }

    readonly Dictionary<int, Entry> objects = new();

    /// <summary>
    /// Whether the effect <paramref name="key"/> plays on the object <paramref name="objectId"/> at <paramref name="nowMs"/>:
    /// not with an empty key, nor before 150 ms after the bucket's last play on that object, nor before 300 ms after the key's
    /// last play in that bucket (unsigned compares, as GetTickCountMs2 is); a play sets both. <paramref name="own"/> selects
    /// the local-player/own-pet bucket (isolated from other casters).
    /// </summary>
    public bool TryPlay(int objectId, string key, uint nowMs, bool own = false)
    {
        if (string.IsNullOrEmpty(key)) return false;
        if (!objects.TryGetValue(objectId, out var entry)) objects[objectId] = entry = new Entry();
        var t = own ? (entry.Own ??= new Times()) : (entry.Other ??= new Times());
        if (nowMs < t.Last + ObjectGapMs) return false;
        t.ByKey.TryGetValue(key, out uint last);
        if (nowMs < last + KeyGapMs) return false;
        t.Last = nowMs;
        t.ByKey[key] = nowMs;
        return true;
    }

    /// <summary>The object <paramref name="objectId"/> left: its state goes with it (a new object starts at 0).</summary>
    public void Remove(int objectId) => objects.Remove(objectId);

    /// <summary>The field's objects are gone: every state goes.</summary>
    public void Clear() => objects.Clear();

    /// <summary>The objects with a state (for the checks).</summary>
    public int Count => objects.Count;
}
