using System.Globalization;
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
    /// <summary>
    /// Depth layer whose visibility this HUD badge follows (<see cref="CommonDepth.Timer"/>). Unlike
    /// <see cref="CommonDepth.UpperHud"/> (which stays visible in Beauty Shop and Mini-Game subscenes per
    /// <c>uiscenegame.cpp:422-440</c>, <c>uiservice.cpp:830-850</c>), <see cref="CommonDepth.Timer"/> hides across
    /// Cutscenes, Photo Mode, Hide UI, NPC Talk, Beauty Shop, and Mini-Game subscenes (<c>uiservice.cpp:1808</c>).
    /// </summary>
    public const int DepthLayer = CommonDepth.Timer;

    public bool Visible { get; private set; }
    public bool LayerVisible { get; private set; } = true;
    /// <summary>True when inside a limited-revive room AND the field HUD depth layer is visible.</summary>
    public bool EffectiveVisible => Visible && LayerVisible;
    public int Remaining { get; private set; }
    public int Limit { get; private set; }
    public bool Exhausted => Visible && Remaining == 0;
    public string Text { get; private set; } = "";

    /// <summary>Updates HUD layer visibility; returns true only when <see cref="EffectiveVisible"/> changed.</summary>
    public bool SetLayerVisible(bool visible)
    {
        bool was = EffectiveVisible;
        LayerVisible = visible;
        return EffectiveVisible != was;
    }

    /// <summary>
    /// Subscribes to <paramref name="layers"/> for <see cref="DepthLayer"/> so the badge follows field HUD visibility
    /// across Cutscenes, Photo Mode, Hide UI, NPC Talk, Beauty Shop, and Mini-Games. Returns an unwatch delegate.
    /// </summary>
    public Action WatchLayer(MovieLayers layers, Action<bool> onEffectiveVisibleChanged)
    {
        if (layers == null) return static () => { };
        LayerVisible = layers.IsVisible(DepthLayer);
        onEffectiveVisibleChanged?.Invoke(EffectiveVisible);
        void OnChanged(int layer, bool on)
        {
            if (layer != DepthLayer) return;
            if (SetLayerVisible(on)) onEffectiveVisibleChanged?.Invoke(EffectiveVisible);
        }
        layers.Changed += OnChanged;
        return () => layers.Changed -= OnChanged;
    }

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
        Text = string.Create(CultureInfo.InvariantCulture, $"Revives {rem}/{limit}");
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
