using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The snowman event widget, UISnowmanEventDialog (0x4f5d, movie uisnowmaneventdialog) as <see cref="SnowmanEventDialogController"/> over the
/// session's <see cref="SnowmanBoard"/>. It has no menu entry: the game scene opens it while an event is held (uiservice.cpp:775, GetSnowman != null)
/// and the event's start opens it (GameEventSnowmanCli::OnStart @0x140ce5470), the event's end closes it (vfunc_6); a replaced context (kind 3)
/// remakes the open widget on the new one. The EventReward packet's modes 12
/// and 13 are read by the widget while it is up (FUN_140e96c50 @0x140e96c50): the reward notices of its item list. Each frame runs its 1 s tick (vfunc_72).
/// </summary>
public partial class HudScene
{
    SnowmanEventDialogController snowman;
    MovieDialog snowmanMovie;
    Action unwatchSnowman;
    SnowmanEvent snowmanBuilt;      // the context the open widget was made from

    bool SnowmanOpen => snowman != null && !snowman.IsClosed && snowmanMovie != null;
    /// <summary>Scripted runs: whether the widget is up.</summary>
    public bool SnowmanOpenScripted => SnowmanOpen;

    void CloseSnowmanMovie()
    {
        if (snowman != null && snowmanMovie != null) snowman.CloseAtOnce();     // vfunc_67: the value listeners come off
        if (snowmanMovie != null) { snowmanMovie.Host.Unload(); snowmanMovie.QueueFree(); snowmanMovie = null; }
        snowman = null;
    }

    /// <summary>Once per scene: the event's start and end, and the grant packet's modes 12 and 13.</summary>
    void WatchSnowman()
    {
        if (unwatchSnowman != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action changed = () =>
        {
            var cur = live.Snowmen.Current;
            if (cur == null) { if (SnowmanOpen) snowman.Close(); }
            else if (!SnowmanOpen) OpenSnowman();
            else if (!ReferenceEquals(cur, snowmanBuilt)) { CloseSnowmanMovie(); OpenSnowman(); }   // kind 3: vfunc_6 closes, OnStart opens on the new context
        };
        live.Snowmen.Changed += changed;
        Action<EventRewardGrant> granted = g =>
        {
            if (g.Mode is not (12 or 13) || !SnowmanOpen) return;                // FUN_140e96c50 runs only while the movie is loaded
            foreach (var (itemId, value) in g.Items) EnsureRewardNotify().ShowItemReward(itemId, value);   // FUN_141abf6e0 (FindRewardNotify 20061)
        };
        live.EventRewardGranted += granted;
        unwatchSnowman = () =>
        {
            live.Snowmen.Changed -= changed;
            live.EventRewardGranted -= granted;
            CloseSnowmanMovie();
            unwatchSnowman = null;
        };
        changed();                                                   // opened with the game scene (uiservice.cpp:775)
    }

    /// <summary>FUN_141924680 (uidialog.cpp:445): the movie made when it is not up and an event is held; also at each field entry, whose
    /// unload closed it (uiservice.cpp:775).</summary>
    void OpenSnowman()
    {
        if (SnowmanOpen || Ms2Godot.Net.LiveSession.Instance is not { Snowmen.Current: not null } live) return;
        CloseSnowmanMovie();
        var c = new SnowmanEventDialogController(live.SnowmanBoard);
        snowmanBuilt = live.Snowmen.Current;
        c.ReadLayout(snowmanBuilt?.Layout);                          // OnStart: FUN_140e96a90(m_e0) before the movie opens
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (snowmanMovie == m) { snowmanMovie = null; snowman = null; }
        };
        snowman = c; snowmanMovie = m;
        GD.Print($"snowman event: load={m.Loaded} rows={c.RowCount}");
        uiRoot.AddChild(m);
    }

    /// <summary>vfunc_72, once per 1000 ms while the widget is up.</summary>
    void TickSnowman()
    {
        if (SnowmanOpen) snowman.Tick((long)Time.GetTicksMsec());
    }

    /// <summary>Scripted runs: the state of the widget, for the log.</summary>
    public string SnowmanText() =>
        $"snowman open={SnowmanOpen} event={Ms2Godot.Net.LiveSession.Instance?.Snowmen.Current?.Id} rows={snowman?.RowCount} updates={snowman?.UpdateCount}";
}
