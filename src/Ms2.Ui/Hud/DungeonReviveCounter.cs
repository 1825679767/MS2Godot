using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// Dungeon HUD remaining-revives counter ("Revives x/y"), shown whenever the local player is inside a dungeon room with
/// <see cref="DungeonRoomData.DefaultRevivalLimitCount"/> &gt; 0 and updated as <c>DungeonReviveCount</c>
/// (<c>DAT_143ab2950</c>, <c>scenestategame.cpp:5074</c>) changes. Intentional improvement over the original client
/// (which only displayed remaining dungeon revives on Button 1 of <c>UIRevivalDialog</c> after dying,
/// <c>uirevivaldialog.cpp:787</c>). Remaining count is computed in signed arithmetic and clamped to <c>[0, limit]</c>.
/// </summary>
public sealed class DungeonReviveCounterState
{
    public bool Visible { get; private set; }
    public int Remaining { get; private set; }
    public int Limit { get; private set; }
    public bool Exhausted => Visible && Remaining == 0;
    public string Text { get; private set; } = "";

    /// <summary>Signed remaining revives clamped to <c>[0, limit]</c> (0 when <paramref name="limit"/> &lt;= 0 or used &gt;= limit).</summary>
    public static int ComputeRemaining(int limit, int used)
    {
        if (limit <= 0) return 0;
        long left = (long)limit - (long)used;
        if (left <= 0) return 0;
        return left > limit ? limit : (int)left;
    }

    /// <summary>Updates the counter for a room revival limit and revives used; returns true only when visible state or
    /// displayed counts changed (allocates nothing when unchanged).</summary>
    public bool Update(int limit, int used)
    {
        if (limit <= 0)
        {
            if (!Visible) return false;
            Reset();
            return true;
        }
        int rem = ComputeRemaining(limit, used);
        if (Visible && Limit == limit && Remaining == rem) return false;
        Visible = true;
        Limit = limit;
        Remaining = rem;
        Text = $"Revives {rem}/{limit}";
        return true;
    }

    /// <summary>Updates the counter from a <see cref="DungeonRoomData"/> row (null or limit 0 hides it).</summary>
    public bool UpdateRoom(DungeonRoomData room, int used)
    {
        int limit = room is { DefaultRevivalLimitCount: > 0 }
            ? (int)Math.Min(room.DefaultRevivalLimitCount, int.MaxValue)
            : 0;
        return Update(limit, used);
    }

    public void Reset()
    {
        Visible = false;
        Remaining = 0;
        Limit = 0;
        Text = "";
    }
}
