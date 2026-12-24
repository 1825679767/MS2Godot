using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

// The minimap drawn by the engine (ours): NativeMinimap answers the calls this controller makes on its movie.
public sealed partial class MinimapController
{
    NativeMinimap native;
    /// <summary>The minimap without its movie, null while the movie shows it.</summary>
    public NativeMinimap Native => native;
    /// <summary>The native minimap was made: it wants its canvas.</summary>
    public Action<NativeMinimap> NativeMade;
    /// <summary>Whether the player's files have a mark's picture; without one no mark is made, as in the movie.</summary>
    public Func<string, bool> NativeHasMark = _ => true;
    /// <summary>The box of a mark's picture about its place, by its name and frame: what of it the mouse finds.</summary>
    public Func<string, string, RectD> NativeMarkBox = (_, _) => new RectD(-9, -9, 18, 18);

    bool wasNative, everLoaded;
    /// <summary>The first build in the other form takes over the size, the zoom and the strengths of the form before.</summary>
    bool carries;
    (float Right, float Y)? carriedPlace;
    (long Uid, int Color, Vec3 Pos)[] carriedPings = Array.Empty<(long, int, Vec3)>();

    protected internal override void OnUnload()
    {
        OnTabKeyUp();       // the held key's large map is not what the next form or field begins with
        base.OnUnload();
        if (uiInitialized && !InHomeField && Host?.Entity is AsDisplayObject e && Host.Invoke("getSaveData") is AsObject save)
        {
            carried = (Rt.ToInt32(Host.Get(save, "width")), Rt.ToInt32(Host.Get(save, "height")), Num(Host.Get(save, "scale")), Rt.ToInt32(Host.Get(save, "bgAlpha")),
                Rt.ToInt32(Host.Get(save, "mapAlpha")), Rt.ToBoolean(Host.Get(save, "minimize")));
            carriedPlace = ((float)(e.x + carried.Width), (float)e.y);
        }
        native?.Remove();
        native = null;
    }

    (int Width, int Height, double Scale, int BackAlpha, int MapAlpha, bool Minimize) carried;

    /// <summary>The movie or its stand-in is loaded: what the marks held belongs to the form before.</summary>
    void StartForm()
    {
        bool now = PartHost != null, switched = everLoaded && now != wasNative;
        (everLoaded, wasNative) = (true, now);
        native = null;
        if (switched)
        {
            // none while the movie's picture is still on its way: those of the form before that stay carried
            if (pings.Count > 0) carriedPings = pings.Where(p => p.Value.Clip != null).Select(p => (p.Key, p.Value.Color, p.Value.Pos)).ToArray();
            LetGo();
            if (carriedPlace != null)
            {
                carries = true;
                (SavedWidth, SavedHeight, SavedBgAlpha, SavedMapAlpha) = (carried.Width, carried.Height, carried.BackAlpha, carried.MapAlpha);
                Minimize = carried.Minimize;     // not what a field without a map forces
                if (carried.Scale > 0) SavedScale = (float)carried.Scale;
            }
        }
        if (now) native = new NativeMinimap(Host, this);
    }

    /// <summary>The window has its data and its picture is asked for.</summary>
    void FormStarted()
    {
        if (native != null)
        {
            native.Align(Host.Player.StageW);
            NativeMade?.Invoke(native);
            native.FieldLoaded();
        }
        if (carries && carriedPlace is { } at && Host.Entity is AsDisplayObject e) (e.x, e.y) = (at.Right - SavedWidth, at.Y);
        carries = false;
        carriedPlace = null;
        foreach (var name in stormMarkers.Keys.ToArray())
            if (stormMarkers[name] is { Clip: null } m) { stormMarkers.Remove(name); AddStormMarker(name, m.Radius, m.Pos); }
        if (string.IsNullOrEmpty(ImageName)) CarryPings();      // else with the marks, which come with the picture
    }

    /// <summary>The pings of the form before, once the marks are made (<see cref="BuildEntities"/> begins without any).</summary>
    void CarryPings()
    {
        if (carriedPings.Length == 0) return;
        var all = carriedPings;
        carriedPings = Array.Empty<(long, int, Vec3)>();
        var sound = SystemSound;
        SystemSound = null;      // they were heard when they came
        try { foreach (var (uid, color, pos) in all) AddPing(uid, color, pos); }
        finally { SystemSound = sound; }
    }

    void LetGo()
    {
        FieldClip = playerClip = arrow = maxPanel = null;
        pingListenersOn = channelListenerOn = null;
        lastRefresh = 0;
        (tabHeld, padTabHeld) = (false, false);
        foreach (var m in Marks) m.Clip = null;
        pinClips.Clear();
        foreach (var m in buddyMarks.Values) m.Clip = null;
        foreach (var o in others) o.Clip = null;
        foreach (var n in npcs) (n.Clip, n.Kept) = (null, false);
        foreach (var e in named) e.Clip = null;
        foreach (var m in stormMarkers.Values) m.Clip = null;
        pings.Clear();
        if (home != null) home.Clip = null;
    }

    /// <summary>The map's middle or scale changed: the picture follows at once, not with the next refresh.</summary>
    internal void Recentre()
    {
        if (fieldLoaded && native != null) RefreshLocalPlayer();
    }

    /// <summary>The player opened the channel list.</summary>
    internal void ChannelListShown() => ChannelListOpened?.Invoke();

    /// <summary>In the stage's upper right corner, as the movie's alignment puts it.</summary>
    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (native == null) return PartHost == null && base.AlignEntity(stageW, stageH);
        native.Align(stageW);
        return true;
    }
}
