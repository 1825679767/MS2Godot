using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIAdPushLimitedDialog (client/ms2/uiadpushlimiteddialog.cpp:96-465; UI id 0x4f35, movie uiadpushlimiteddialog):
/// maximized offer window for an <see cref="AdPushEntityLimitedBundle"/>, resolving optional Merat banners through
/// <see cref="AdBannerStore.FindByName"/> and <see cref="BannerImages"/> (UGC kind 0xcf), forwarding buy clicks, and
/// minimizing back to the badge stack.
/// </summary>
public sealed class AdPushLimitedDialogController : UiController
{
    /// <summary>UIAdPushLimitedDialog::vfunc_48 (uiadpushlimiteddialog.h).</summary>
    public const int UiId = 0x4f35;
    /// <summary>UGC download kind for limited-bundle shop banner images (uiadpushlimiteddialog.cpp:384).</summary>
    public const int BannerUgcKind = 0xcf;

    public override string Movie => "uiadpushlimiteddialog";
    protected override bool TweenEnabled => true;   // UIAdPushLimitedDialog ctor: SetTweenEnabled(1) (uiadpushlimiteddialog.cpp:104)
    protected override string EntityMethod => "initData";
    public override string TypeName => "AdPushLimitedDialog";     // GetTypeName @0x140e020f0 (:115)
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiadpushlimiteddialog.cpp:103)
    public override int LoadLayer => CommonDepth.Dialog;          // m_2c = 0x19 (:105)

    /// <summary>Owning limited bundle entity (m_spOwner).</summary>
    public AdPushEntityLimitedBundle Owner { get; private set; }
    /// <summary>Resolved banner image path (m_spBanner->m_strImgPath).</summary>
    public string BannerImagePath { get; private set; } = "";
    /// <summary>True when a matching banner was found but its image is still downloading (m_bBannerEmpty, :386).</summary>
    public bool BannerEmpty { get; private set; }
    /// <summary>Title shown in the offer header (premium name or $s_adpush_title_free / $s_adpush_title_default, :135-143).</summary>
    public string Title { get; private set; } = "";

    /// <summary>Current server time in unix seconds for MeratMarketRows.Limited.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>Optional event-adjusted sale price lookup (SaleEvents.SalePrice).</summary>
    public Func<MeratPremiumProduct, long> SalePrice;

    /// <summary>Raised on onClickBuy (UIAdPushLimitedDialog::OnClickBuy @0x140e039c0, :416-462).</summary>
    public event Action<AdPushEntityLimitedBundle> BuyRequested;
    /// <summary>Raised on onClickBuy with parsed ASClickOutData product key and optional priceType (:423-434).</summary>
    public event Action<AdPushEntityLimitedBundle, MeratKey, int?> BuyClick;
    /// <summary>Raised on onClickMinMax (AdPushLimitedDialog.setMinMax) or onCloseDialog (vfunc_69, :306-311).</summary>
    public event Action<AdPushEntityLimitedBundle, bool> MinimizeToggled;

    bool loaded;
    object maxComp, limitedRenderer;
    BannerImages boundImages;
    string pendingBannerUrl = "";

    /// <summary>
    /// UIAdPushLimitedDialog::SetOwner (@0x140e03420, :365-390): binds the bundle and resolves any Merat ad banner
    /// matching the product's icon/banner name via <see cref="AdBannerStore.FindByName"/>.
    /// </summary>
    public void SetOwner(AdPushEntityLimitedBundle owner, AdBannerStore banners = null, BannerImages images = null,
        int language = 0, long nowSeconds = 0)
    {
        UnsubscribeBanner();
        Owner = owner;
        BannerEmpty = false;
        BannerImagePath = "";
        pendingBannerUrl = "";
        if (owner?.Product?.Premium is not { } p) return;

        Title = ResolveTitle(p.Name, p.SalePrice);
        if (banners != null && !string.IsNullOrEmpty(p.Icon))
        {
            var banner = banners.FindByName(AdBannerStore.Merat, p.Icon, language, nowSeconds);
            if (banner != null && !string.IsNullOrEmpty(banner.Str40) && images != null)
            {
                pendingBannerUrl = banner.Str40;
                string cached = images.Request(BannerUgcKind, pendingBannerUrl);
                if (cached.Length > 0)
                {
                    BannerImagePath = cached;
                }
                else
                {
                    BannerEmpty = true;
                    boundImages = images;
                    boundImages.Ready += OnBannerDownloadReady;
                }
            }
        }
    }

    /// <summary>UIAdPushLimitedDialog::OnLoadComplete (@0x140e02140, :135-143): default title fallback.</summary>
    public static string ResolveTitle(string name, long salePrice) =>
        !string.IsNullOrEmpty(name) ? name : salePrice == 0 ? "$s_adpush_title_free" : "$s_adpush_title_default";

    /// <summary>Builds the AS3 initData payload matching ASMeratMarketLimitedProduct (:128-148).</summary>
    public Dictionary<string, object> BuildInitData()
    {
        var prod = Owner?.Product;
        var p = prod?.Premium;
        string title = p != null ? ResolveTitle(p.Name, p.SalePrice) : "$s_adpush_title_default";
        Title = title;
        bool hasBanner = BannerImagePath.Length > 0;
        Dictionary<string, object> row = null;
        if (prod != null && p != null && Model != null)
        {
            var banner = hasBanner ? new MeratBanner { ImgPath = BannerImagePath } : null;
            var env = new MeratRowEnv
            {
                Model = Model,
                Now = ServerTime(),
                SalePrice = SalePrice ?? (m => m.SalePrice),
            };
            row = MeratMarketRows.Limited(prod, banner, env);
        }
        row ??= new Dictionary<string, object>
        {
            ["productOID"] = prod != null ? MeratMarketRows.Key(prod.Key) : "",
            ["productUIType"] = 4,
            ["type"] = hasBanner ? "banner" : "normal",
            ["bgPath"] = hasBanner ? BannerImagePath : (p != null && p.BannerTag > 0 ? "bg" + p.BannerTag : "bg1"),
            ["itemName"] = p?.Name ?? "",
            ["price"] = (p?.Price ?? 0).ToString(),
            ["salePrice"] = (p?.SalePrice ?? 0).ToString(),
            ["priceType"] = (int)(p?.Currency ?? 1),
            ["remain"] = Owner?.RemainText ?? "",
        };
        row["minimize"] = false;
        row["title"] = title;
        return row;
    }

    /// <summary>UIAdPushLimitedDialog::OnLoadComplete (@0x140e02140, :121-153): caches m_maxComp / m_limitedRenderer and pushes initData.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        loaded = true;
        if (Owner?.Product == null || Host == null) return;
        maxComp = Host.Child("m_maxComp");
        limitedRenderer = maxComp != null ? Host.Child("m_limitedRenderer", maxComp) : null;
        if (Owner.HasMaximizePos && Host.Entity != null)
        {
            // UIAdPushLimitedDialog::vfunc_54 (@0x140e02c50, uiadpushlimiteddialog.cpp:259-267): restore saved position.
            Host.Set(Host.Entity, "x", (double)Owner.MaximizeX);
            Host.Set(Host.Entity, "y", (double)Owner.MaximizeY);
        }
        Host.Invoke("initData", BuildInitData());
    }

    /// <summary>UIAdPushLimitedDialog::vfunc_43 (@0x140e03010, uiadpushlimiteddialog.cpp:314-362): restores on-stage saved
    /// (MaximizeX, MaximizeY) position or applies multi-bundle stagger offset when opened fresh without a badge.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        if (Owner is { HasMaximizePos: true } && Owner.MaximizeX >= 0 && Owner.MaximizeX <= stageW
            && Owner.MaximizeY >= 0 && Owner.MaximizeY <= stageH)
        {
            Host.Set(Host.Entity, "x", (double)Owner.MaximizeX);
            Host.Set(Host.Entity, "y", (double)Owner.MaximizeY);
            return;
        }
        base.Layout(stageW, stageH);
        if (!PlacedFromFile && Owner is { HasMaximizePos: false, Badge: null, GroupSize: > 1 })
        {
            double w = Rt.ToNumber(Host.Get(Host.Entity, "width"));
            double h = Rt.ToNumber(Host.Get(Host.Entity, "height"));
            if (w <= 0) w = 400;
            if (h <= 0) h = 300;
            var (dx, dy) = ComputeStaggerOffset(Owner.Index, Owner.GroupSize, w, h);
            double x = Rt.ToNumber(Host.Get(Host.Entity, "x"));
            double y = Rt.ToNumber(Host.Get(Host.Entity, "y"));
            Host.Set(Host.Entity, "x", x + dx);
            Host.Set(Host.Entity, "y", y + dy);
        }
    }

    /// <summary>UIAdPushLimitedDialog::FUN_140e036e0 (@0x140e036e0, :394-413): applies newly downloaded banner image;
    /// updates m_limitedRenderer via updateData when already loaded (:407-412).</summary>
    public void OnBannerImageReady(string imgPath)
    {
        if (Owner == null || string.IsNullOrEmpty(imgPath)) return;
        BannerImagePath = imgPath;
        bool wasEmpty = BannerEmpty;
        BannerEmpty = false;
        if (!loaded || Host == null) return;
        if (wasEmpty)
            Host.Invoke("initData", BuildInitData());
        else if (limitedRenderer != null)
            Host.Invoke(limitedRenderer, "updateData", BuildInitData());
    }

    /// <summary>UIAdPushLimitedDialog::vfunc_49 (@0x140e02e90, uiadpushlimiteddialog.cpp:291-303): limited-bundle package
    /// tooltip (ASTooltip::FUN_1409e3190, withName = false).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (Owner?.Product?.Premium is not { } prem || Model == null) return null;
        var tip = new ItemTooltip(Model, 4) { Localize = k => Host?.Player?.Translate?.Invoke(k) ?? k };
        return tip.FillLimitedBundle(prem, withName: false) ? tip.Data : null;
    }

    /// <summary>UIAdPushLimitedDialog::vfunc_43 (@0x140e03010, uiadpushlimiteddialog.cpp:335-355): multi-bundle stagger offset.</summary>
    public static (int X, int Y) ComputeStaggerOffset(int index, int groupSize, double width, double height)
    {
        if (groupSize <= 1) return (0, 0);
        int x = 0;
        if (groupSize > 2)
        {
            int half = (index / 2) % 2;
            int w = (int)(width * 0.5);
            x = half == 0 ? -w : w;
        }
        int h = (int)(height * 0.5);
        int y = (index % 2) == 0 ? -h : h;
        return (x, y);
    }

    protected override (float X, float Y) WindowDragOrigin()
    {
        if (Host?.Entity is Ms2.Avm2.Flash.AsDisplayObject d)
        {
            var b = d.GetBounds(d);
            float ox = b.X < -10.0 ? (float)b.X : 0f;
            float oy = b.Y < -10.0 ? (float)b.Y : 0f;
            return (ox, oy);
        }
        return (0f, 0f);
    }

    protected override void OnAfterStopDrag() => SavePosition();

    void SavePosition()
    {
        if (Owner == null || Host?.Entity == null) return;
        float x = (float)Rt.ToNumber(Host.Get(Host.Entity, "x"));
        float y = (float)Rt.ToNumber(Host.Get(Host.Entity, "y"));
        Owner.SetMaximizePos(x, y);
    }

    /// <summary>UIAdPushLimitedDialog::vfunc_69 (@0x140e02fc0, :306-311) and vfunc_77 (@0x140e02620, :168-184):
    /// intercepted before UIDialog::DialogCallback so X minimizes back to the badge stack and drag stop saves position.</summary>
    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase))
        {
            Owner?.SetMinimized(true);
            if (Owner != null) MinimizeToggled?.Invoke(Owner, true);
            return true;
        }
        return base.OnCallbackBeforeDialog(name, args);
    }

    /// <summary>UIAdPushLimitedDialog::vfunc_28 (@0x140e02890, :211-233).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "onClickBuy", StringComparison.OrdinalIgnoreCase))
        {
            if (Owner != null)
            {
                var (oid, priceType) = ParseClickOutData(args);
                BuyRequested?.Invoke(Owner);
                BuyClick?.Invoke(Owner, oid, priceType);
            }
            return true;
        }
        if (string.Equals(name, "onClickMinMax", StringComparison.OrdinalIgnoreCase))
        {
            bool minimized = args != null && args.Length > 0 && args[0] is bool b ? b : true;
            Owner?.SetMinimized(minimized);
            if (Owner != null) MinimizeToggled?.Invoke(Owner, minimized);
            return true;
        }
        return base.OnCallback(name, args);
    }

    (MeratKey Oid, int? PriceType) ParseClickOutData(object[] args)
    {
        if (args == null || args.Length == 0 || Rt.IsNullish(args[0])) return (default, null);
        object arg = args[0];
        if (arg is string s) return (MeratMarketRows.ParseKey(s), null);
        if (Host == null) return (default, null);
        MeratKey oid = default;
        var rawOid = Host.Get(arg, "productOID");
        if (!Rt.IsNullish(rawOid)) oid = MeratMarketRows.ParseKey(Rt.ToString(rawOid) ?? "");
        else
        {
            var data = Host.Get(arg, "data");
            if (!Rt.IsNullish(data))
            {
                var inner = Host.Get(data, "productOID");
                if (!Rt.IsNullish(inner)) oid = MeratMarketRows.ParseKey(Rt.ToString(inner) ?? "");
            }
        }
        // ASClickOutData (uimeratmarketcommon.cpp:740-745, 1454-1469; uiadpushlimiteddialog.cpp:424, 433-434):
        // the buy button's priceType lives under arg.buyBtnData.priceType (fallback to flat arg.priceType).
        int? priceType = null;
        var buyBtn = Host.Get(arg, "buyBtnData");
        object pt = !Rt.IsNullish(buyBtn) ? Host.Get(buyBtn, "priceType") : null;
        if (Rt.IsNullish(pt)) pt = Host.Get(arg, "priceType");
        if (!Rt.IsNullish(pt))
        {
            int v = (int)Rt.ToNumber(pt);
            if (v is 1 or 2) priceType = v;
        }
        return (oid, priceType);
    }

    /// <summary>UIAdPushLimitedDialog::vfunc_26 / vfunc_67 (@0x140e02590, @0x140e02740, :156-165, :193-208): saves position, drops banner hook and state.</summary>
    public override void Close()
    {
        SavePosition();
        loaded = false;
        maxComp = null;
        limitedRenderer = null;
        UnsubscribeBanner();
        BannerEmpty = false;
        BannerImagePath = "";
        Owner = null;
        if (Host != null) base.Close();
    }

    void OnBannerDownloadReady(int kind, string url, string path)
    {
        if (kind != BannerUgcKind || !string.Equals(url, pendingBannerUrl, StringComparison.Ordinal)) return;
        UnsubscribeBanner();
        OnBannerImageReady(path);
    }

    void UnsubscribeBanner()
    {
        if (boundImages == null) return;
        boundImages.Ready -= OnBannerDownloadReady;
        boundImages = null;
    }
}
