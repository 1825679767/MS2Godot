using System.Numerics;

namespace Ms2.Ui.Skills;

/// <summary>
/// The shake of a hit npc: CNpcVibrate (CNpc +0xe18, unit_14108e1e0_npcactorandvibrate.cpp:417-466). A hit by the own
/// player arms it (<see cref="OnHit"/>, CNpc::vfunc_33) and the npc's update moves its drawn position by
/// <see cref="Update"/> each frame until the end time (CNpc update :2419-2424 sets the entity position property
/// 0xfd95ca52 to the moved point; the npc's own position, vfunc_18, is not changed).
/// Deliberate improvement (default-on): the original CNpcVibrate::Update (@0x14108e300) offset the npc by a new random
/// unit vector times constant Amp on every rendered frame, strobing 2.4x-4x faster at 144-240 fps and snapping off at End.
/// By default (<c>originalMode = false</c>), <see cref="Update"/> runs a framerate-independent damped oscillation tuned to
/// 60 fps cadence (28 Hz, just below the 30 Hz Nyquist limit, with quadratic decay <c>(1 - u)^2</c> from peak <see cref="Amp"/>
/// to 0). Passing <c>originalMode = true</c> runs the exact original per-frame random jitter. Holds no objects, so a hit
/// and a frame allocate nothing.
/// </summary>
public sealed class NpcVibrate
{
    /// <summary>Oscillation frequency (Hz) of the default framerate-independent damped shake: just below the 60 fps
    /// Nyquist limit (30 Hz) so 60 fps alternates side-to-side every frame with no aliasing while 144/240 fps follow the
    /// exact same trajectory without high-fps strobing.</summary>
    public const float DampedFrequencyHz = 28f;

    /// <summary>Perpendicular ellipse ratio of the damped shake: keeps the motion primarily back-and-forth along the
    /// impact axis while preventing zero-displacement phase aliasing at any framerate and keeping |offset| &lt;= Amp.</summary>
    public const float DampedPerpScale = 0.5f;

    /// <summary>m_fStart, m_fEnd: the game time the shake was armed at and ends at, in seconds.</summary>
    public float Start, End;
    /// <summary>m_fAmp: the shake's distance, in field units.</summary>
    public float Amp;
    /// <summary>m_bActive (IsActive @0x14108e280).</summary>
    public bool Active;

    float axisX, axisY, spin;
    bool hasAxis;

    /// <summary>CNpcVibrate::Start (@0x14108e2a0).</summary>
    public void Arm(float start, float end, float amp)
    {
        Start = start; End = end; Amp = amp; Active = true; hasAxis = false;
    }

    /// <summary>CDamageRecord::GetTotalDamage (@0x14175ac30, skillrecord.cpp:565): the sum of the record's hit values, as
    /// read (AddDamage keeps every pair, a miss too).</summary>
    public static long TotalDamage(Ms2.Net.Packets.Hit[] hits)
    {
        long total = 0;
        for (int k = 0; k < hits.Length; k++) total += hits[k].Damage;
        return total;
    }

    /// <summary>
    /// The shake part of CNpc::vfunc_33 (@0x141097c40, :1858-1870): a hit whose total (CDamageRecord::GetTotalDamage,
    /// skillrecord.cpp:565, the sum of the packet's hit values) is below 0, by the own player (owner kind 1,
    /// WorldService::FUN_141bd19d0), arms the shake for the row's damagedVibrateDuration with its damagedVibrateAmp times the
    /// attack's damagedVibrateRatio (the row's amp alone when the record has no attack). A duration or amp of 0 or less
    /// arms nothing. True when it armed.
    /// </summary>
    public bool OnHit(float now, long totalDamage, bool byLocalPlayer, float duration, float rowAmp, SkillAttackDamage attack)
    {
        if (totalDamage >= 0 || !byLocalPlayer) return false;
        float amp = rowAmp;
        if (attack != null) amp *= attack.DamagedVibrateRatio;
        if (!(0f < duration && 0f < amp)) return false;
        Arm(now, now + duration, amp);
        return true;
    }

    /// <summary>
    /// Advances the shake at <paramref name="time"/> and offsets <paramref name="pos"/> (z up). At or after
    /// <see cref="End"/> it turns off and leaves the point alone (returning false).
    /// With <paramref name="originalMode"/> false (default), evaluates a framerate-independent damped oscillation at
    /// <see cref="DampedFrequencyHz"/> with quadratic decay <c>(1 - u)^2</c> from initial peak <see cref="Amp"/> to 0 along
    /// a per-hit random XY axis. With <paramref name="originalMode"/> true, runs CNpcVibrate::Update (@0x14108e300): a fresh
    /// random unit XY direction times constant <see cref="Amp"/> each frame.
    /// </summary>
    public bool Update(float time, ref Vector3 pos, Random rnd, bool originalMode = false)
    {
        if (!Active) return false;
        if (!(time < End)) { Active = false; return false; }
        if (originalMode)
        {
            float fx = ((float)rnd.Next(2) - 0.5f) * 2f;
            float fy = ((float)rnd.Next(2) - 0.5f) * 2f;
            var off = new Vector3(rnd.NextSingle() * fx, rnd.NextSingle() * fy, 0f);
            float len = off.Length();
            if (len > 1e-6f) off /= len; else off = Vector3.Zero;
            pos += off * Amp;
            return true;
        }
        if (!hasAxis)
        {
            float fx = ((float)rnd.Next(2) - 0.5f) * 2f;
            float fy = ((float)rnd.Next(2) - 0.5f) * 2f;
            float dx = rnd.NextSingle() * fx, dy = rnd.NextSingle() * fy;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len > 1e-6f) { axisX = dx / len; axisY = dy / len; }
            else { axisX = 1f; axisY = 0f; }
            spin = rnd.Next(2) == 0 ? 1f : -1f;
            hasAxis = true;
        }
        float dur = End - Start;
        float elapsed = MathF.Max(0f, time - Start);
        float u = dur > 0f ? Math.Clamp(elapsed / dur, 0f, 1f) : 1f;
        float env = (1f - u) * (1f - u);
        float phase = 2f * MathF.PI * DampedFrequencyHz * elapsed;
        float along = MathF.Cos(phase);
        float across = DampedPerpScale * MathF.Sin(phase);
        float perpX = -axisY * spin, perpY = axisX * spin;
        float mag = Amp * env;
        pos += new Vector3((axisX * along + perpX * across) * mag, (axisY * along + perpY * across) * mag, 0f);
        return true;
    }
}
