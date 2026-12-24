using System.Numerics;

namespace Ms2.Net.Replay;

/// <summary>
/// The records another player's guide object (construction guide, skill magic guide) still has to play.
/// Without a <see cref="Clock"/> this is the client's own queue (<see cref="SyncRecordQueue"/>).
/// <para>
/// With one it is a deliberate departure. A guide's record holds the point where it was made and goes out up to
/// <see cref="Hold"/> later (IsRecordDue, state.cpp:411-423) with its age. The client plays it when it comes, so a flight is
/// drawn too long or too short by the difference of the two records' ages and lateness: at 350 units a second a short
/// tap flies up to 35 units past its end on an even connection, more on an uneven one, and steps back. Here a record is played
/// <see cref="Hold"/> plus the connection's delay (<see cref="PlayoutClock"/>) after it was made, within the frame, so the
/// flight between two records lasts as long as it did for its owner. A record that ends a flight is stamped by the flight itself:
/// a guide goes straight at one speed (<see cref="Speed"/>) between two records, so the way between their points is
/// the time between them, however late the second one came.
/// </para>
/// Use per frame: <see cref="Begin"/>, <see cref="Take"/> until it returns false, then move for <see cref="Rest"/>.
/// No allocation but the lists' growth.
/// </summary>
public sealed class GuidePlayout
{
    /// <summary>The longest a guide's record waits at its sender: the traffic limit without an event, 100 ms.</summary>
    public const double Hold = 0.1;
    /// <summary>The most a late record's motion is caught up, seconds.</summary>
    public const float MaxBehind = NpcPlayout<int>.MaxAhead;

    struct Held { public SyncRecord Record; public double Due; }

    /// <summary>The connection's playout clock; null plays as the client does. Set before the first record.</summary>
    public PlayoutClock Clock;
    /// <summary>The guide's speed on the ground, units a second; 0: its records are stamped by their age alone.</summary>
    public float Speed;

    readonly SyncRecordQueue direct = new();
    readonly List<Held> held = new();
    double now, cursor, lastMade, lastDue = double.NegativeInfinity;
    Vector3 lastPoint;
    bool lastFlies;
    float frame;
    bool asked;

    /// <summary>Nothing left to play.</summary>
    public bool Idle => held.Count == 0 && direct.Idle;

    /// <summary>A record as it is read. It never plays before the one that came before it.</summary>
    public void Push(SyncRecord r)
    {
        if (Clock == null) { direct.Push(r); return; }
        double sent = now - Math.Clamp(r.Time, 0, NpcPlayout<int>.MaxLateness), made = sent - Clock.Typical;
        if (lastFlies && Speed > 0f)
        {
            float dx = r.Position.X - lastPoint.X, dy = r.Position.Y - lastPoint.Y;
            double flown = lastMade + MathF.Sqrt(dx * dx + dy * dy) / Speed;
            // one that stood against a wall or the world's end flew longer than its way: its record is taken as any other
            if (flown >= sent - NpcPlayout<int>.MaxLateness) made = Math.Min(flown, sent);
        }
        lastMade = made;
        lastPoint = r.Position;
        lastFlies = r.Move != Vector2.Zero;
        lastDue = Math.Max(lastDue, made + Hold + Clock.Delay);
        held.Add(new Held { Record = r, Due = lastDue });
    }

    /// <summary>Starts a frame of <paramref name="seconds"/>.</summary>
    public void Begin(float seconds)
    {
        frame = seconds;
        cursor = now;
        now += seconds;
        asked = false;
    }

    /// <summary>
    /// The next record of this frame, false when there is none. <paramref name="before"/>: how long the guide still moves by its
    /// old input first; <paramref name="behind"/>: how long the record should already have been playing (it came late).
    /// Both are 0 without a clock.
    /// </summary>
    public bool Take(out SyncRecord r, out float before, out float behind)
    {
        before = behind = 0f;
        r = null;
        if (Clock == null)
        {
            if (asked) return false;
            asked = true;
            r = direct.Next(frame);
            return r != null;
        }
        if (held.Count == 0 || held[0].Due > now) return false;
        double due = held[0].Due;
        r = held[0].Record;
        held.RemoveAt(0);
        if (due >= cursor) { before = (float)(due - cursor); cursor = due; }
        else behind = Math.Min((float)(cursor - due), MaxBehind);
        return true;
    }

    /// <summary>What is left of the frame after the records taken from it.</summary>
    public float Rest => Clock == null ? frame : (float)(now - cursor);
}
