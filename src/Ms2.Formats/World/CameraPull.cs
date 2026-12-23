namespace Ms2.Formats.World;

/// <summary>
/// The npcs or the placed props that ask the camera to stand farther back while the own player is near them: the loops of
/// the world update (WorldService, worldservice_1.cpp:9690-9800). The client walks every npc proxy each frame; ours keeps
/// only the ones whose data asks for it, and measures them again only when the player or one of them moved.
/// </summary>
public sealed class CameraExtraSources
{
    /// <summary>The flat model a placed prop's CameraExtraDistance and checkCameraDistance come from (0x2ea80520).</summary>
    public const string PropModel = "MS2MapProperties";
    /// <summary>How far past its range the source that holds the camera now still counts: this share of the range, at most
    /// <see cref="MostEdge"/>. Deviation: the client has one edge for both ways, so its camera swings while the player
    /// walks along the edge or the npc shifts over it.</summary>
    public const float EdgeShare = 0.1f, MostEdge = 150f;

    /// <summary>One npc or prop: its extra distance, its range and its place in the ground plane.</summary>
    public sealed class Source
    {
        internal CameraExtraSources Owner;
        internal float X, Z;
        public float Extra { get; internal init; }
        public float Range { get; internal init; }

        /// <summary>The source stands here now.</summary>
        public void Move(float x, float z)
        {
            if (x == X && z == Z) return;
            X = x;
            Z = z;
            if (Owner != null) Owner.stale = true;
        }
    }

    readonly List<Source> sources = new();
    bool stale = true, lastFound;
    float lastX, lastZ, lastHeld, lastStart, lastBest;

    public int Count => sources.Count;
    /// <summary>The distances measured so far, for the checks.</summary>
    public long Measured { get; private set; }

    /// <summary>Adds a source; null, and nothing added, when its data asks for nothing (the client's range &gt; 0).</summary>
    public Source Add(float extra, float range, float x, float z)
    {
        if (!(range > 0f) || !(extra > 0f)) return null;
        var s = new Source { Owner = this, Extra = extra, Range = range, X = x, Z = z };
        sources.Add(s);
        stale = true;
        return s;
    }

    /// <summary>The source is gone: the npc's proxy left the field, or the prop's entity was removed.</summary>
    public void Remove(Source s)
    {
        if (s == null || s.Owner != this) return;
        s.Owner = null;
        sources.Remove(s);
        stale = true;
    }

    /// <summary>The field's placed props (WorldService m_6d8, filled as an entity is added, worldservice_1.cpp:10478-10501): an
    /// entity of <see cref="PropModel"/> whose CameraExtraDistance is over <paramref name="playerHeight"/> with a range.</summary>
    public void AddProps(IReadOnlyList<FieldEntity> entities, float playerHeight)
    {
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!e.HasMixin(PropModel)) continue;
            float extra = (float)e.Number("CameraExtraDistance");
            if (!(extra > playerHeight)) continue;
            var at = e.Position;
            Add(extra, (float)e.Number("checkCameraDistance"), (float)at.X, (float)-at.Y);
        }
    }

    /// <summary>Raises <paramref name="best"/> to the largest extra distance whose source has the player in range (planar, the
    /// height does not count); false when none is larger. <paramref name="held"/> is the extra distance the camera has now.</summary>
    public bool Best(float x, float z, float held, ref float best)
    {
        if (sources.Count == 0) return false;
        if (!stale && x == lastX && z == lastZ && held == lastHeld && best == lastStart)
        {
            best = lastBest;
            return lastFound;
        }
        stale = false;
        lastX = x; lastZ = z; lastHeld = held; lastStart = best;
        bool found = false;
        for (int i = 0; i < sources.Count; i++)
        {
            var s = sources[i];
            if (!(s.Extra > best)) continue;
            float range = s.Range;
            if (s.Extra == held) range += MathF.Min(range * EdgeShare, MostEdge);
            float dx = s.X - x, dz = s.Z - z;
            Measured++;
            if (dx * dx + dz * dz > range * range) continue;
            best = s.Extra;
            found = true;
        }
        lastBest = best;
        lastFound = found;
        return found;
    }
}

/// <summary>
/// The extra distance over the farthest zoom (CTargetCameraMode m_b4) and the glide to it (m_98 with m_5c, at the speed scale
/// m_b8), which the follow camera and the look-center camera, a CTargetCameraMode too, share.
/// </summary>
public struct CameraPull
{
    /// <summary>vfunc_8's zoom step for the glide (m_84 = +-10, targetcameramode.cpp:206-217), and its decay outside a blocked view.</summary>
    const float Push = 10f, Decay = 0.9f;
    const float FrameRate = 60f;
    /// <summary>The longest frame the glide takes whole, as the zoom input's (fTime clamped to 1/15): a hitch is no jump.</summary>
    const float LongestFrame = 1f / 15f;

    /// <summary>m_b4.</summary>
    public float Extra;
    /// <summary>m_b8 (FUN_14183cc50): the constants' CameraExtraMoveScaleByMonster or CameraExtraMoveScaleByMap.</summary>
    public float Scale;
    /// <summary>m_98 while m_5c is set: the distance the camera glides to, null for none.</summary>
    public float? To;
    // the player's own distance, from which a source pulled the camera; it goes back there
    float? own;
    bool returning;

    public CameraPull(float extra) { Extra = extra; Scale = 1f; To = null; own = null; returning = false; }

    /// <summary>
    /// The end of the world update (worldservice_1.cpp:9844-9870): the best extra distance over the sources in range, or the
    /// player height without one, becomes the camera's. A larger one is taken at once; it goes back only when none is left
    /// (best is the player height), not from a larger source to a smaller one. The camera glides (vfunc_21) when the zoom is at
    /// or past the farthest (m_50 &gt;= m_54), else only the limit moves. <paramref name="wide"/> is the farthest zoom of the
    /// wider zoom option (<paramref name="farthest"/> when it is off): a player who stands between the two is pulled as far as
    /// the original goes, never inwards.
    /// Deviation: the camera goes back to the distance the player had. The client always glides to the farthest zoom with the
    /// player height on it, so a view at 1100 ends at 1300 after a boss, and one the player had zoomed in to 1150 near the
    /// boss is pushed out as the boss leaves.
    /// </summary>
    public void Set(float best, float playerHeight, float scale, float distance, float farthest, float wide)
    {
        Scale = scale;
        bool grow = Extra < best;
        if (!grow && !(Extra > best && playerHeight >= best)) return;
        Extra = best;
        if (distance < farthest) return;
        float limit = wide + best;
        if (grow)
        {
            float from = own ??= distance;
            returning = false;
            To = from >= wide ? limit : MathF.Max(distance, farthest + best);
        }
        else if (own is { } back)
        {
            returning = true;
            To = MathF.Min(back, limit);
        }
        else if (distance > limit) To = limit;
        if (To == distance)
        {   // there already: no glide, and a zoom by hand under way goes on
            To = null;
            if (returning) Stop();
        }
    }

    /// <summary>
    /// One pass of the glide (vfunc_8, targetcameramode.cpp:206-247): the distance moves by 10 * 0.9 * scale (no decay while the
    /// view is blocked) along the line to the target per 60 fps frame, the scale only from the farthest zoom on; the ground
    /// distance takes its share of that line, whose angle from the up axis is <paramref name="pitch"/>. A glide out that
    /// reaches the farthest zoom from under it ends there (:509-514). It ends on the target itself, where the client jumps the
    /// last 5 units; and it runs on time, so a glide is as long at any frame rate and while the player walks, where the
    /// client's step also carries the target's own.
    /// </summary>
    public float Step(float distance, float farthest, float pitch, float dt, bool blocked)
    {
        if (To is not { } to) return distance;
        float cos = MathF.Cos(pitch);
        float step = Push * (blocked ? 1f : Decay) * (distance >= farthest ? Scale : 1f)
            * Math.Clamp(dt, 0f, LongestFrame) * FrameRate / MathF.Sqrt(1f + cos * cos);
        float next = MathF.Abs(to - distance) <= step ? to : distance + MathF.CopySign(step, to - distance);
        if (distance < farthest && next >= farthest) { To = null; return farthest; }
        if (next == to)
        {
            To = null;
            if (returning) { own = null; returning = false; }
        }
        return next;
    }

    /// <summary>No glide; the distance was set, or the player zooms by hand.</summary>
    public void Stop() { To = null; own = null; returning = false; }

    /// <summary>The farthest zoom moved under a glide (vfunc_16 clamps m_98, targetcameramode.cpp:420-424): one that ran to the
    /// limit runs to the new limit, any other stays within it.</summary>
    public void LimitMoved(float before, float now)
    {
        if (To is { } to) To = to == before ? now : MathF.Min(to, now);
    }
}
