using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Avm2.Flash;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// Logic of one portal countdown tooltip (<c>CPortal::CreateTooltip</c> @0x14169b890, <c>CPortal::UpdateTooltip</c>
/// @0x14169bd40, <c>CPortal::FUN_14169c280</c> @0x14169c280, portal.cpp:178-319; backed by <c>UIDebugTooltip</c> UI 0x4e71,
/// movie <c>CubeUGCHead</c>, layer 2, uidebugtooltip.cpp:29-222).
/// <para>
/// Created for portal types 3 (Event), 6 (Quest), 10 and 0x10 (UgcOx) when <c>m_nEndTime &gt; 0</c>, with <c>m_68 = 0</c>
/// so it stays visible even when <c>g_nDebugUI == 0</c>. Every frame it formats <c>MM:SS</c> from
/// <c>m_nEndTime - GetServerTick()</c> (appending <c>s_msg_item_open_massive_portal_tooltip</c> when the portal carries an
/// owner name), sets <see cref="Flashing"/> when under 500 ms remain, clamps to <c>00:00</c> at expiry, and hides while
/// <c>m_nEventTime</c> (start tick) has not passed.
/// </para>
/// </summary>
public sealed class PortalTooltip
{
    /// <summary>UIDebugTooltip::vfunc_52 (@0x14191ada0, uidebugtooltip.cpp:162): setFontSize(0x12).</summary>
    public const int FontSize = 18;
    /// <summary>UIDebugTooltip::vfunc_52 (@0x14191ada0, uidebugtooltip.cpp:163): setFontColor(0x3df0fb).</summary>
    public const int FontColor = 0x3df0fb;
    /// <summary>UIDebugTooltip::vfunc_52 (@0x14191ada0, uidebugtooltip.cpp:159): SetAlpha(100.0f) -> AS3 alpha 1.0.</summary>
    public const double Alpha = 1.0;
    /// <summary>CPortal::UpdateTooltip (@0x14169bd40, portal.cpp:258): fade-out threshold in ms.</summary>
    public const uint FadeThresholdMs = 500;
    /// <summary>CPortal::UpdateTooltip (portal.cpp:263): FUN_14028d280(500) = 0.5 s linear fade from alpha 1 to 0.</summary>
    public const float FadeDurationSeconds = FadeThresholdMs * 0.001f;
    /// <summary>CPortal::UpdateTooltip (portal.cpp:276): suffix key for open-massive portals with an owner name.</summary>
    public const string MassiveTooltipKey = "s_msg_item_open_massive_portal_tooltip";

    /// <summary>
    /// Linear alpha curve for <c>FUN_140ae1e80(pNode, 1.0f, 0.0f, 0.0f, 0.5f, id)</c>
    /// (breakableobject.cpp:99-107, alphaanimation.cpp:249-310): ramps from 1 to 0 over <paramref name="durationSeconds"/>.
    /// </summary>
    public static float FadeAlpha(float elapsedSeconds, float durationSeconds = FadeDurationSeconds)
    {
        if (durationSeconds <= 0f) return 0f;
        if (elapsedSeconds <= 0f) return 1f;
        if (elapsedSeconds >= durationSeconds) return 0f;
        return 1f - elapsedSeconds / durationSeconds;
    }

    // Preformatted MM:SS strings for 0..600 s (covers all 5-minute quest portals and typical event portals with 0 allocs).
    static readonly string[] CachedTimes = BuildCachedTimes(600);

    static string[] BuildCachedTimes(int maxSeconds)
    {
        var arr = new string[maxSeconds + 1];
        for (int s = 0; s <= maxSeconds; s++)
            arr[s] = $"{s / 60:D2}:{s % 60:D2}";
        return arr;
    }

    static string FormatTime(int seconds)
    {
        if (seconds <= 0) return CachedTimes[0];
        return seconds < CachedTimes.Length ? CachedTimes[seconds] : $"{seconds / 60:D2}:{seconds % 60:D2}";
    }

    /// <summary>CPortal::FUN_14169c280 / UpdateTooltip (portal.cpp:245, 303-317): portal types that show a countdown tooltip.</summary>
    public static bool SupportsTooltip(byte type) => type is 3 or 6 or 10 or 0x10;

    /// <summary>CPortal::CreateTooltip (portal.cpp:180, 303-317): true when a registered portal creates a countdown tooltip.</summary>
    public static bool ShouldCreate(LivePortal portal) =>
        portal != null && portal.HasEntity && SupportsTooltip(portal.Type) && portal.EndTick != 0;

    readonly string massiveSuffix;
    readonly Action<LivePortal> onFade;
    uint endTime;
    int lastSecond = int.MinValue;

    public LivePortal Portal { get; }
    public Vector3 WorldPosition { get; }
    /// <summary>UIDebugTooltip::m_88: formatted countdown text.</summary>
    public string Text { get; private set; } = "";
    /// <summary>UIDebugTooltip::m_78: shown flag (true from CreateTooltip until removal).</summary>
    public bool Shown { get; private set; }
    /// <summary>UIDebugTooltip::m_7c: dirty flag (flushed once per second or on show).</summary>
    public bool Dirty { get; private set; }
    /// <summary>CPortal::m_bFlash (+0x1b0, portal.cpp:258-264): set once when remaining time drops below 500 ms.</summary>
    public bool Flashing { get; private set; }
    /// <summary>True while m_nEventTime (StartTick) has not yet passed (portal.cpp:281-297: vfunc_8(0)).</summary>
    public bool EventHidden { get; private set; }
    /// <summary>Remaining countdown deadline (m_nEndTime); cleared to 0 once reached.</summary>
    public uint EndTime => endTime;
    /// <summary>Screen visibility after event-time gating and camera projection.</summary>
    public bool Visible { get; private set; }
    public float ScreenX { get; private set; }
    public float ScreenY { get; private set; }

    public PortalTooltip(LivePortal portal, string massiveFormat = null, string targetMapName = null, Action<LivePortal> onFade = null,
        string shownOwner = null)
    {
        Portal = portal ?? throw new ArgumentNullException(nameof(portal));
        WorldPosition = new Vector3((float)portal.Position.X, (float)portal.Position.Y, (float)portal.Position.Z);
        this.onFade = onFade;
        endTime = unchecked((uint)portal.EndTick);
        if (!string.IsNullOrEmpty(portal.OwnerName) && !string.IsNullOrEmpty(massiveFormat))
            massiveSuffix = ClientFormat.Format(massiveFormat, shownOwner ?? portal.OwnerName, targetMapName ?? "");
        else
            massiveSuffix = "";
        Shown = true;
        Dirty = true;
    }

    public void Hide()
    {
        Shown = false;
        Dirty = false;
        Visible = false;
    }

    public void MarkClean() => Dirty = false;

    /// <summary>
    /// CPortal::UpdateTooltip (@0x14169bd40, portal.cpp:243-298): updates countdown text, fade flag and start-tick visibility.
    /// Allocates 0 bytes on steady frames and on every second tick within 0..600 s without an owner suffix.
    /// </summary>
    public void Tick(uint serverTick)
    {
        if (endTime != 0)
        {
            if (serverTick >= endTime)
            {
                endTime = 0;
                lastSecond = -1;
                Text = massiveSuffix.Length == 0 ? CachedTimes[0] : CachedTimes[0] + massiveSuffix;
                Dirty = true;
            }
            else
            {
                uint remain = endTime - serverTick;
                int seconds = (int)(remain * 0.001f);
                if (!Flashing && remain < FadeThresholdMs)
                {
                    Flashing = true;
                    onFade?.Invoke(Portal);
                }
                if (seconds != lastSecond)
                {
                    lastSecond = seconds;
                    string time = FormatTime(seconds);
                    Text = massiveSuffix.Length == 0 ? time : time + massiveSuffix;
                    Dirty = true;
                }
            }
        }
        EventHidden = Portal.EventTime != 0 && serverTick <= unchecked((uint)Portal.EventTime);
    }

    /// <summary>CPortal::UpdateTooltip + UIDebugTooltip::vfunc_15 / UpdateScreenPosition (uidebugtooltip.cpp:171-215).</summary>
    public void Frame(uint serverTick, CubeUgcHeadProject project, float movieScale)
    {
        Tick(serverTick);
        if (!Shown || EventHidden || project == null)
        {
            Visible = false;
            return;
        }
        if (project(WorldPosition, out float sx, out float sy))
        {
            Visible = true;
            ScreenX = sx * movieScale;
            ScreenY = sy * movieScale;
        }
        else
        {
            Visible = false;
        }
    }
}

/// <summary>
/// AS3 controller for one portal countdown <c>UIDebugTooltip</c> (<c>uicubeugchead</c>, UI 0x4e71, layer 2,
/// uidebugtooltip.cpp:29-222). Flushes <c>setData</c> / <c>setAdditional</c> / <c>setFontSize</c> / <c>setFontColor</c>
/// only when the displayed text changes, then positions the root <see cref="AsDisplayObject"/> directly with 0 B/frame allocation.
/// </summary>
public sealed class PortalTooltipController : UiController
{
    public override string Movie => "uicubeugchead";
    protected override string EntityMethod => "setData";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.NameTag;   // LoadSwf(2, 0, 0)
    public override bool VisibleOnLoad => false;            // m_58 = 0
    /// <summary>UIDebugTooltip::GetTypeName (@0x14191a9a0, uidebugtooltip.cpp:44): "CubeUGCHead".</summary>
    public override string TypeName => "CubeUGCHead";

    public PortalTooltip Tooltip { get; }
    AsDisplayObject cachedDisplay;
    float placedX = float.NaN, placedY = float.NaN;
    bool? placedVisible;
    bool initialized;

    public PortalTooltipController(PortalTooltip tooltip) => Tooltip = tooltip;

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        cachedDisplay = Host?.Entity as AsDisplayObject;
    }

    /// <summary>UIDebugTooltip::vfunc_52 (@0x14191ada0, uidebugtooltip.cpp:146-166): alpha, setData, setAdditional, setFontSize, setFontColor.</summary>
    public void ApplyData()
    {
        if (Host?.Entity == null) return;
        bool init = !initialized;
        if (init)
        {
            if (cachedDisplay != null) cachedDisplay.alpha = PortalTooltip.Alpha;
            else Host.Set(Host.Entity, "alpha", PortalTooltip.Alpha);
        }
        Host.Invoke(Host.Entity, "setData", Tooltip.Text, "");
        if (init)
        {
            initialized = true;
            Host.Invoke(Host.Entity, "setAdditional", "", 0);
            Host.Invoke(Host.Entity, "setFontSize", (double)PortalTooltip.FontSize);
            Host.Invoke(Host.Entity, "setFontColor", (double)PortalTooltip.FontColor);
        }
        Tooltip.MarkClean();
    }

    /// <summary>Per-frame update with zero heap allocation on steady frames.</summary>
    public void SyncFrame(uint serverTick, CubeUgcHeadProject project, float movieScale)
    {
        if (Host?.Entity == null) return;
        Tooltip.Frame(serverTick, project, movieScale);
        if (Tooltip.Dirty) ApplyData();
        ApplyEntityVisible(Tooltip.Visible);
        if (Tooltip.Visible) Place(Tooltip.ScreenX, Tooltip.ScreenY);
    }

    void ApplyEntityVisible(bool visible)
    {
        if (placedVisible == visible) return;
        placedVisible = visible;
        if (cachedDisplay != null) cachedDisplay.visible = visible;
        else Host.Set(Host.Entity, "visible", visible);
    }

    void Place(float x, float y)
    {
        if (x == placedX && y == placedY) return;
        placedX = x;
        placedY = y;
        if (cachedDisplay != null)
        {
            cachedDisplay.x = x;
            cachedDisplay.y = y;
        }
        else
        {
            Host.Set(Host.Entity, "x", (double)x);
            Host.Set(Host.Entity, "y", (double)y);
        }
    }
}

/// <summary>
/// Tracks active portal countdown tooltips for a field's <see cref="LivePortals"/> (CPortal::CreateTooltip / ~CPortal /
/// UpdateTooltip, portal.cpp:150-319, worldservice_1.cpp:9868-9869, 10516), in a flat list for zero-allocation per-frame
/// updates.
/// </summary>
public sealed class PortalTooltips : IDisposable
{
    readonly LivePortals portals;
    readonly Func<string> massiveFormat;
    readonly Func<int, string> mapName;
    readonly Action<LivePortal> notifyFade;
    readonly Func<string, string> shownName;
    readonly Dictionary<int, PortalTooltip> byId = new();
    readonly List<PortalTooltip> list = new();

    public Action<PortalTooltip> Added;
    public Action<PortalTooltip> Removed;

    public PortalTooltips(LivePortals portals, Func<string> massiveFormat = null, Func<int, string> mapName = null,
        Func<string, string> shownName = null)
    {
        this.portals = portals ?? throw new ArgumentNullException(nameof(portals));
        this.massiveFormat = massiveFormat;
        this.mapName = mapName;
        this.shownName = shownName;
        notifyFade = portals.NotifyFade;
        portals.Added += OnPortalAdded;
        portals.Removed += OnPortalRemoved;
        var existing = portals.All;
        for (int i = 0; i < existing.Count; i++) OnPortalAdded(existing[i]);
    }

    public void Dispose()
    {
        portals.Added -= OnPortalAdded;
        portals.Removed -= OnPortalRemoved;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var t = list[i];
            t.Hide();
            Removed?.Invoke(t);
        }
        list.Clear();
        byId.Clear();
    }

    public int Count => list.Count;
    public IReadOnlyList<PortalTooltip> All => list;
    public PortalTooltip Find(int portalId) => byId.TryGetValue(portalId, out var t) ? t : null;

    void OnPortalAdded(LivePortal p)
    {
        if (!PortalTooltip.ShouldCreate(p)) return;
        if (byId.TryGetValue(p.Id, out var old))
        {
            old.Hide();
            list.Remove(old);
            byId.Remove(p.Id);
            Removed?.Invoke(old);
        }
        string fmt = string.IsNullOrEmpty(p.OwnerName) ? null : massiveFormat?.Invoke();
        string map = string.IsNullOrEmpty(p.OwnerName) ? null : mapName?.Invoke(p.TargetMap);
        var tip = new PortalTooltip(p, fmt, map, notifyFade, fmt == null ? null : shownName?.Invoke(p.OwnerName));
        byId[p.Id] = tip;
        list.Add(tip);
        Added?.Invoke(tip);
    }

    void OnPortalRemoved(LivePortal p)
    {
        if (p == null || !byId.Remove(p.Id, out var tip)) return;
        tip.Hide();
        list.Remove(tip);
        Removed?.Invoke(tip);
    }

    /// <summary>Updates every active portal tooltip in place with zero heap allocation per frame.</summary>
    public void TickAll(uint serverTick, CubeUgcHeadProject project, float movieScale)
    {
        for (int i = 0; i < list.Count; i++)
            list[i].Frame(serverTick, project, movieScale);
    }
}
