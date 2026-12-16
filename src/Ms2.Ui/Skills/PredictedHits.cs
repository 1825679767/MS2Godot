namespace Ms2.Ui.Skills;

/// <summary>
/// The own hits whose feedback already played at the local hit check (the "Instant hit feedback" option; not in the
/// original client, which plays an own hit's flash, shake and spark only when the server's SkillDamage comes back; its hit
/// sound already plays at the check, in both). Cosmetic only: the server's numbers still decide. Each entry is one hit
/// request's serial (the SkillDamage's cast uid echoes it), its attack point and one target; the reply for that key takes
/// it (<see cref="Take"/>) so its spark, flash and shake are not played a second time, while its damage numbers, HP and
/// kill go on as always. A request the server drops (no reply) expires after <see cref="TtlMs"/>.
/// A fixed ring: adding never allocates, and past <see cref="Capacity"/> live entries the oldest is overwritten.
/// </summary>
public sealed class PredictedHits
{
    /// <summary>The entries kept: more than the targets of the hits in flight over one round trip.</summary>
    public const int Capacity = 32;

    /// <summary>How long an unreplied entry waits for its SkillDamage (milliseconds).</summary>
    public const uint TtlMs = 2000;

    struct Entry
    {
        public long Serial;
        public int Target;
        public uint At;
        public byte Attack;
        public bool Live;
    }

    readonly Entry[] ring = new Entry[Capacity];
    int next, live;

    /// <summary>Only attacks with damage are predicted: the reply plays an own hit's records and its npc's flash and shake
    /// only for damage (<see cref="HitRecordGate.Damages"/>, HasDamage @0x1407e0f40; NpcLayer.Hit's totalDamage below 0),
    /// so a debuff, pull or taunt keeps the reply's path.</summary>
    public static bool Predicts(SkillAttackDamage attack) => attack is { HasDamage: true };

    /// <summary>True when no entry is marked live (expired ones may still count until a <see cref="Take"/> drops them): the
    /// reply needs no clock read and no scan. The option turned off leaves the hits in flight to their replies.</summary>
    public bool IsEmpty => live == 0;

    /// <summary>Records that the hit (<paramref name="serial"/>, <paramref name="attack"/>) on <paramref name="target"/>
    /// played its feedback at <paramref name="nowMs"/>; the oldest entry gives way when the ring is full.</summary>
    public void Add(long serial, byte attack, int target, uint nowMs)
    {
        ref var e = ref ring[next];
        if (!e.Live) live++;
        e.Serial = serial; e.Attack = attack; e.Target = target; e.At = nowMs; e.Live = true;
        next = (next + 1) % Capacity;
    }

    /// <summary>Whether the reply's key was predicted and is still live; a match is used up (a second reply for the same
    /// key plays as usual). Expired entries are dropped on the way.</summary>
    public bool Take(long serial, byte attack, int target, uint nowMs)
    {
        if (live == 0) return false;
        for (int i = 0; i < Capacity; i++)
        {
            ref var e = ref ring[i];
            if (!e.Live) continue;
            if (nowMs - e.At > TtlMs) { e.Live = false; live--; continue; }
            if (e.Serial != serial || e.Attack != attack || e.Target != target) continue;
            e.Live = false;
            live--;
            return true;
        }
        return false;
    }

    /// <summary>The live, unexpired entries at <paramref name="nowMs"/>.</summary>
    public int Pending(uint nowMs)
    {
        int n = 0;
        for (int i = 0; i < Capacity; i++) if (ring[i].Live && nowMs - ring[i].At <= TtlMs) n++;
        return n;
    }

    /// <summary>Drops every entry (a field change).</summary>
    public void Clear()
    {
        for (int i = 0; i < Capacity; i++) ring[i].Live = false;
        next = 0;
        live = 0;
    }
}
