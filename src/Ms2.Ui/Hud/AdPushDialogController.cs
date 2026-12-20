using System;
using System.Collections.Generic;
using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// AdPushEntityLimitedBundle (unnamed/unit_140e3efd0_uiadpushdialog.cpp:845-1060): one limited-time bundle entry managed by
/// <see cref="AdPushDialogController"/>, tracking remaining time, minimized badge state, and maximized offer dialog position.
/// </summary>
public sealed class AdPushEntityLimitedBundle
{
    public const int EntityKind = 1;

    public AdPushEntityLimitedBundle(int id, MeratProduct product, bool minimized = false, int index = 0, int groupSize = 1)
    {
        Id = id;
        Product = product ?? throw new ArgumentNullException(nameof(product));
        Minimized = minimized;
        Index = index;
        GroupSize = groupSize;
    }

    public int Id { get; }
    public int Kind => EntityKind;
    public bool IsTick => true;
    public MeratProduct Product { get; private set; }
    public bool Minimized { get; private set; }
    /// <summary>m_n4c: position index within the pushed bundle batch (unit_140e3efd0_uiadpushdialog.cpp:451).</summary>
    public int Index { get; }
    /// <summary>m_n50: total bundles in the pushed batch (:450).</summary>
    public int GroupSize { get; }
    public long EndTime { get; private set; }
    public bool ShowRemain { get; private set; }
    public string RemainText { get; private set; } = "";
    public float MaximizeX { get; private set; }
    public float MaximizeY { get; private set; }
    /// <summary>True once <see cref="SetMaximizePos"/> recorded a dragged/saved dialog position (uiadpushlimiteddialog.cpp:263).</summary>
    public bool HasMaximizePos { get; private set; }
    public bool Removed { get; private set; }
    long lastRemainSeconds = -1;
    /// <summary>m_badge: the AdPushLimitedMin clip returned by addLimitedBundle (unit_140e3efd0_uiadpushdialog.cpp:969).</summary>
    internal object Badge;
    /// <summary>m_remain: m_badge.m_remainTime TextField (:894).</summary>
    internal object RemainField;

    /// <summary>Raised when <see cref="Minimized"/> changes so the host toggles badge vs offer window.</summary>
    public event Action<AdPushEntityLimitedBundle, bool> MinimizedChanged;
    /// <summary>Raised when the bundle expires or sells out (vfunc_3).</summary>
    public event Action<AdPushEntityLimitedBundle> Expired;

    /// <summary>AdPushEntityLimitedBundle::vfunc_1 (@0x140e42d40, :942-955): initializes end time from Value104.</summary>
    public void Activate(long nowSeconds)
    {
        int remain = Product.Premium?.Value104 ?? 0;
        if (EndTime == 0)
        {
            if (remain > 0) EndTime = nowSeconds + remain;
        }
        else if (remain == 0)
        {
            EndTime = 0;
        }
        ShowRemain = EndTime > 0;
        if (ShowRemain) UpdateRemainTime(nowSeconds);
    }

    /// <summary>AdPushEntityLimitedBundle::SetMinimized (@0x140e42a20, :899-903).</summary>
    public void SetMinimized(bool minimized)
    {
        if (Minimized == minimized) return;
        Minimized = minimized;
        MinimizedChanged?.Invoke(this, minimized);
    }

    /// <summary>AdPushEntityLimitedBundle::SetMaximizePos (@0x140e42c90, :929-933).</summary>
    public void SetMaximizePos(float x, float y)
    {
        MaximizeX = x;
        MaximizeY = y;
        HasMaximizePos = true;
    }

    /// <summary>AdPushEntityLimitedBundle::Update (@0x140e42740, :871-880): updates product and removes when sold out.</summary>
    public bool Update(MeratProduct item)
    {
        if (item?.Premium == null || Product.Premium == null) return false;
        if (Product.Premium.Id != item.Premium.Id) return false;
        Product = item;
        if (MeratProductRules.IsSoldOut(item.Premium))
        {
            Remove();
            return true;
        }
        return false;
    }

    /// <summary>AdPushEntityLimitedBundle::UpdateRemainTime (@0x140e42a60, :906-926): updates HH:MM:SS text; returns false when expired.</summary>
    public bool UpdateRemainTime(long nowSeconds)
    {
        if (!ShowRemain) return true;
        long left = EndTime - nowSeconds;
        if (left < 0)
        {
            Remove();
            return false;
        }
        if (left == lastRemainSeconds) return true;
        lastRemainSeconds = left;
        RemainText = FormatRemainTime(left);
        return true;
    }

    /// <summary>Formats remaining seconds as HH:MM:SS (2 digits for hours &lt; 100, unpadded for &gt;= 100; :918-923).</summary>
    public static string FormatRemainTime(long totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        long hours = totalSeconds / 3600;
        long minutes = (totalSeconds % 3600) / 60;
        long seconds = totalSeconds % 60;
        string h = hours < 100
            ? hours.ToString("D2", CultureInfo.InvariantCulture)
            : hours.ToString(CultureInfo.InvariantCulture);
        return string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}:{2:D2}", h, minutes, seconds);
    }

    public void Remove()
    {
        if (Removed) return;
        Removed = true;
        Expired?.Invoke(this);
    }
}

/// <summary>
/// UIAdPushDialog (unnamed/unit_140e3efd0_uiadpushdialog.cpp; UI id 0x4f34, movie uiadpushdialog): floating HUD stack of
/// limited-time bundle badges and DT reward event notifications.
/// </summary>
public sealed class AdPushDialogController : UiController
{
    /// <summary>UIAdPushDialog::vfunc_48 (@0x140e457c0).</summary>
    public const int UiId = 0x4f34;
    /// <summary>Refresh bitmask flags (m_nFlags &gt;= 7, :486-496): 1 = loaded, 2 = local PC ready, 4 = bundles arrived.</summary>
    public const uint FlagLoaded = 1, FlagLocalPc = 2, FlagBundlesReady = 4, AllReadyFlags = 7;

    public override string Movie => "uiadpushdialog";
    protected override string EntityMethod => "addLimitedBundle";
    public override string TypeName => "AdPushDialog";        // GetTypeName @0x140e3f2f0 (:224)
    /// <summary>The ctor's SetFlag(0, 1) (unit_140e3efd0_uiadpushdialog.cpp:207): always on (UIDialog::vfunc_56), so the Esc key, the field Esc's
    /// open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846; CUIService::IsDialogClosable,
    /// uiservice.cpp:1005).</summary>
    public override bool AlwaysOn => true;
    /// <summary>No SetTweenEnabled in the ctor (@0x140e3efd0): m_c4 stays 0, so UIDialog::OnLoadComplete (uidialog.cpp:701) never
    /// invokes startOpen and the align widget's place (table/alignwidget.xml, top right) is not tweened back to the movie's y.</summary>
    protected override bool TweenEnabled => false;
    public override int LoadLayer => CommonDepth.Dialog;

    readonly Dictionary<int, AdPushEntityLimitedBundle> pending = new();
    readonly Dictionary<int, AdPushEntityLimitedBundle> active = new();
    readonly List<AdPushEntityLimitedBundle> tickScratch = new();
    readonly HashSet<int> productIds = new();                 // m_sns
    int nextEntityId = 1;
    long lastTickMs = -1000;
    object limitedBundle;                                     // m_limitedBundle (ASDialog)
    bool showStateDirty = true;                               // m_nShowState bit 1 (:204, :248)

    /// <summary>m_nFlags: activation runs once all 3 flags (7) are set.</summary>
    public uint RefreshFlags { get; private set; }
    /// <summary>Active bundle entities.</summary>
    public IReadOnlyDictionary<int, AdPushEntityLimitedBundle> Entities => active;
    /// <summary>Pending bundle entities waiting for <see cref="AllReadyFlags"/>.</summary>
    public IReadOnlyDictionary<int, AdPushEntityLimitedBundle> Pending => pending;

    /// <summary>Current server time in unix seconds.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>Whether the local player is ready (MyPC::FUN_14123bea0, unit_140e3efd0_uiadpushdialog.cpp:492).</summary>
    public Func<bool> LocalPlayerReady;
    /// <summary>Optional CMeratMarketMan::IsPushableProduct gate (unit_140e3efd0_uiadpushdialog.cpp:441-446).</summary>
    public Func<MeratProduct, bool> CanPush;
    /// <summary>Requests limited ad list on open (SendMeretMarketMode103(1), :236).</summary>
    public Action RequestAdList;
    /// <summary>Raised when an entity activates and is ready to show its badge or maximized offer dialog.</summary>
    public event Action<AdPushEntityLimitedBundle> BundleActivated;
    /// <summary>Raised when an entity is removed (expired or sold out).</summary>
    public event Action<AdPushEntityLimitedBundle> BundleRemoved;
    /// <summary>Raised when DTReward event change requests show/retry (OnNotifyGameEventChanged, :541-560).</summary>
    public event Action DtRewardRetryRequested;

    public override void OnLoadComplete()
    {
        limitedBundle = Host?.Child("m_limitedBundle");
        base.OnLoadComplete();
        if (limitedBundle != null)
        {
            Host.Invoke(limitedBundle, "addEventListener", "dirtyPos",
                (Func<object[], object>)(_ => { Host.RT.Guard("adpush dirtyPos", OnDirtyPos); return null; }),
                false, 0, false);
        }
        RequestAdList?.Invoke();
        Refresh(FlagLoaded);
    }

    void OnDirtyPos()
    {
        if (Host?.Entity == null) return;
        showStateDirty = true;
        FixPosition();
    }

    /// <summary>UIAdPushDialog::vfunc_43 (unit_140e3efd0_uiadpushdialog.cpp:398-410): repositions badge stack on stage resize.</summary>
    public override void Layout(double stageW, double stageH) => FixPosition(stageW, stageH);

    /// <summary>UIAdPushDialog::FixPosition (@0x140e42250, unit_140e3efd0_uiadpushdialog.cpp:808-842): clamps or resets m_limitedBundle inside stage bounds.</summary>
    public void FixPosition(double stageW = 0, double stageH = 0)
    {
        if (limitedBundle == null || Host?.Player == null) return;
        showStateDirty = false;
        if (stageW <= 0 && Host.Player.Stage != null) stageW = Rt.ToNumber(Host.Get(Host.Player.Stage, "stageWidth"));
        if (stageH <= 0 && Host.Player.Stage != null) stageH = Rt.ToNumber(Host.Get(Host.Player.Stage, "stageHeight"));
        if (stageW <= 0) stageW = 1280;
        if (stageH <= 0) stageH = 720;
        double x = Rt.ToNumber(Host.Get(limitedBundle, "x"));
        double y = Rt.ToNumber(Host.Get(limitedBundle, "y"));
        const double margin = 100.0;
        if (!PlacedFromFile || x < margin || x > stageW + margin || y < 0 || y > stageH)
        {
            var (dx, dy) = DefaultBadgePosition(stageW);
            Host.Set(limitedBundle, "x", (double)dx);
            Host.Set(limitedBundle, "y", (double)dy);
        }
    }

    /// <summary>UIAdPushDialog::AddBundle (@0x140e406c0, :437-456): registers a limited bundle deduplicated by product id.</summary>
    public AdPushEntityLimitedBundle AddBundle(MeratProduct product, bool minimized = false) =>
        AddBundle(product, 0, 1, minimized);

    /// <summary>UIAdPushDialog::AddBundle (@0x140e406c0, :437-456): registers a limited bundle (type 3) deduplicated by product id.</summary>
    public AdPushEntityLimitedBundle AddBundle(MeratProduct product, int index, int groupSize, bool minimized = false)
    {
        if (product is not { Kind: 0, Premium: { Type: 3 } prem }) return null;
        if (CanPush != null && !CanPush(product)) return null;
        int sn = prem.Id;
        if (sn > 0 && !productIds.Add(sn)) return null;

        int id = nextEntityId++;
        var entity = new AdPushEntityLimitedBundle(id, product, minimized, index, groupSize);
        entity.Expired += OnEntityExpired;
        pending[id] = entity;
        if ((RefreshFlags & AllReadyFlags) == AllReadyFlags)
            Refresh(0);
        return entity;
    }

    /// <summary>UIAdPushDialog::Refresh (@0x140e40b20, :486-518): activates pending entities once flags reach 7.</summary>
    public bool Refresh(uint flags)
    {
        RefreshFlags |= flags;
        if ((RefreshFlags & FlagLocalPc) == 0 && LocalPlayerReady?.Invoke() == true)
            RefreshFlags |= FlagLocalPc;
        if ((RefreshFlags & AllReadyFlags) < AllReadyFlags) return false;
        if (pending.Count == 0) return true;

        long now = ServerTime();
        var batch = new List<AdPushEntityLimitedBundle>(pending.Values);
        pending.Clear();
        foreach (var entity in batch)
        {
            entity.Activate(now);
            if (entity.Removed) continue;
            active[entity.Id] = entity;
            entity.MinimizedChanged += OnEntityMinimizedChanged;
            SyncBadge(entity);
            BundleActivated?.Invoke(entity);
        }
        return true;
    }

    void OnEntityMinimizedChanged(AdPushEntityLimitedBundle entity, bool minimized)
    {
        if (entity == null || entity.Removed) return;
        entity.Activate(ServerTime());
        if (entity.Removed) return;
        SyncBadge(entity);
    }

    /// <summary>AdPushEntityLimitedBundle::vfunc_1 (@0x140e42d40, unit_140e3efd0_uiadpushdialog.cpp:956-1002): creates/shows
    /// the minimized badge via addLimitedBundle and wires clickMaximize, or hides the badge when maximized.</summary>
    void SyncBadge(AdPushEntityLimitedBundle entity)
    {
        if (Host?.Entity == null || entity == null) return;
        if (entity.Minimized)
        {
            if (entity.Badge == null)
            {
                var data = Host.Obj(
                    ("iconPath", entity.Product.Premium?.Icon ?? ""),
                    ("visible", true),
                    ("id", entity.Id),
                    ("showRemainTime", entity.ShowRemain));
                var badge = Host.Invoke("addLimitedBundle", data);
                if (!Rt.IsNullish(badge))
                {
                    entity.Badge = badge;
                    entity.RemainField = Host.Child("m_remainTime", badge);
                    Host.Invoke(badge, "addEventListener", "clickMaximize",
                        (Func<object[], object>)(_ => { Host.RT.Guard("adpush maximize", () => entity.SetMinimized(false)); return null; }),
                        false, 0, false);
                }
            }
            UpdateBadgeRemainText(entity);
        }
        if (entity.Badge != null)
        {
            Host.SetVisible(entity.Badge, entity.Minimized);
            DispatchBadgeShowHide(entity.Badge, entity.Minimized);
        }
    }

    void DispatchBadgeShowHide(object badge, bool show)
    {
        if (Host?.RT == null || Rt.IsNullish(badge)) return;
        var evClass = Host.RT.GetClass("flash.events.Event");
        if (evClass == null) return;
        var ev = evClass.Construct(show ? "show" : "hide", false, false);
        Host.Invoke(badge, "dispatchEvent", ev);
    }

    void UpdateBadgeRemainText(AdPushEntityLimitedBundle entity)
    {
        if (Host == null || entity?.RemainField == null || !entity.ShowRemain) return;
        Host.Set(entity.RemainField, "text", entity.RemainText ?? "");
    }

    void RemoveBadge(AdPushEntityLimitedBundle entity)
    {
        if (entity?.Badge == null) return;
        if (Host?.Entity != null) Host.Invoke("removeLimitedBundle", entity.Badge);
        entity.Badge = null;
        entity.RemainField = null;
    }

    /// <summary>UIAdPushDialog::vfunc_49 (@0x140e40400, unit_140e3efd0_uiadpushdialog.cpp:385-395) ->
    /// AdPushEntityLimitedBundle::vfunc_8 (@0x140e43a00, :1093-1101): limited bundle package tooltip for badge id.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || Model == null) return null;
        int id = (int)Rt.ToNumber(args[0]);
        if (!active.TryGetValue(id, out var entity) || entity.Product?.Premium == null) return null;
        var tip = new ItemTooltip(Model, 4) { Localize = k => Host?.Player?.Translate?.Invoke(k) ?? k };
        return tip.FillLimitedBundle(entity.Product.Premium, entity.Minimized) ? tip.Data : null;
    }

    /// <summary>UIAdPushDialog::RemoveEntityKey (@0x140e409b0, :459-468).</summary>
    public bool RemoveEntityKey(int id)
    {
        pending.Remove(id);
        return active.Remove(id);
    }

    /// <summary>UIAdPushDialog::RemoveBundle (@0x140e40a30, :471-483).</summary>
    public bool RemoveBundle(AdPushEntityLimitedBundle bundle)
    {
        if (bundle == null) return false;
        bundle.MinimizedChanged -= OnEntityMinimizedChanged;
        RemoveBadge(bundle);
        RemoveEntityKey(bundle.Id);
        int sn = bundle.Product?.Premium?.Id ?? 0;
        if (sn > 0) productIds.Remove(sn);
        BundleRemoved?.Invoke(bundle);
        return true;
    }

    /// <summary>UIAdPushDialog::UpdateBundles (@0x140e40de0, :521-538): propagates updated product counts and drops sold-out items.</summary>
    public void UpdateBundles(MeratProduct item)
    {
        if (item == null || active.Count == 0) return;
        var list = new List<AdPushEntityLimitedBundle>(active.Values);
        foreach (var b in list)
            b.Update(item);
    }

    /// <summary>UIAdPushDialog::vfunc_72 (@0x140e3f450, :241-261): fixes position if dirty and ticks remaining time every 1000ms.</summary>
    public void Tick(long tickMs)
    {
        if ((Host != null && IsClosed) || active.Count == 0) return;
        if (showStateDirty) FixPosition();
        if (tickMs - lastTickMs < 1000) return;
        lastTickMs = tickMs;
        long now = ServerTime();
        tickScratch.Clear();
        foreach (var kv in active) tickScratch.Add(kv.Value);
        for (int i = 0; i < tickScratch.Count; i++)
        {
            var b = tickScratch[i];
            if (b.IsTick && b.UpdateRemainTime(now))
                UpdateBadgeRemainText(b);
        }
        tickScratch.Clear();
    }

    /// <summary>UIAdPushDialog::MaximizeAll (@0x140e411d0, :577-588) -> AdPushEntityLimitedBundle::vfunc_11 (@0x140e43bc0,
    /// :1121-1127): despite the recovered name, vfunc_11 minimizes every non-minimized active bundle.</summary>
    public void MaximizeAll() => MinimizeAll();

    /// <summary>Minimizes every active bundle (AdPushEntityLimitedBundle::vfunc_11, :1121-1127).</summary>
    public void MinimizeAll()
    {
        foreach (var b in active.Values)
            b.SetMinimized(true);
    }

    /// <summary>UIAdPushDialog::OnNotifyGameEventChanged (@0x140e41000, :541-560).</summary>
    public void OnNotifyGameEventChanged(string eventName, int type, bool hasDtReward)
    {
        if (!string.Equals(eventName, "DTReward", StringComparison.Ordinal)) return;
        if ((type == 0 && hasDtReward) || type == 1)
            DtRewardRetryRequested?.Invoke();
    }

    /// <summary>UIAdPushDialog::FixPosition (@0x140e41e70, :808-842): default position when out of stage bounds.</summary>
    public static (float X, float Y) DefaultBadgePosition(double stageW) => ((float)(stageW * 0.83), 28f);

    /// <summary>UIAdPushDialog::CloseAll (@0x140e418e0, :725-739): clears all active and pending bundles.</summary>
    public void CloseAll()
    {
        var all = new List<AdPushEntityLimitedBundle>(active.Values);
        all.AddRange(pending.Values);
        active.Clear();
        pending.Clear();
        productIds.Clear();
        foreach (var b in all)
        {
            b.MinimizedChanged -= OnEntityMinimizedChanged;
            RemoveBadge(b);
            BundleRemoved?.Invoke(b);
        }
    }

    /// <summary>Clears all active and pending bundles when the dialog closes.</summary>
    public override void Close()
    {
        CloseAll();
        lastTickMs = -1000;
        showStateDirty = false;
        limitedBundle = null;
        if (Host != null) base.Close();
    }

    void OnEntityExpired(AdPushEntityLimitedBundle bundle) => RemoveBundle(bundle);
}
