namespace Ms2.Ui.Hud;

/// <summary>
/// UIRandomCoupon (client/ms2/uirandomcoupon.cpp, UI id 0x4f99, type name "RandomCoupon", movie uirandomcoupon): the full screen
/// animation of a Merat market random coupon pick, a head up display (UIHeadUpDisplay, not a dialog; layer 4 when shown). The market
/// hands it the pick (SetPick @0x140bfeb50: mode 1 payback / other sale, the number, the coupon kind 1-3 and the text) and the
/// product (SetProduct); the movie's setPaybackPick / setSalePick play it (OnLoadComplete @0x140bfe650); "onButtonShow" gives the
/// picked product to the market's OnProductSelected, "onHide" hides it (vfunc_3: ResetPick). Esc plays the movie's "playClose" once
/// its button is shown (vfunc_13 @0x140bfe930).
/// </summary>
public sealed class RandomCouponController : UiController
{
    public override string Movie => "uirandomcoupon";
    protected override string EntityMethod => "setSalePick";
    protected override bool IsDialog => false;
    /// <summary>The ctor's m_2c 0x23 (uirandomcoupon.cpp:81): the show loads the movie there (UIHeadUpDisplay::vfunc_2,
    /// LoadSwf(m_2c)), then adds the entity to the swf entity manager's layer 4 (vfunc_2 @0x140bfea40).</summary>
    public override int LoadLayer => CommonDepth.GuideEvent;
    public override string TypeName => Name;
    public const string Name = "RandomCoupon";
    public const int UiId = 0x4f99;
    public const int PaybackMode = 1;
    /// <summary>The coupon sounds: kind 1, 2 and 3 (PlayCouponSound @0x140bfec40); anything else plays the first.</summary>
    public static readonly string[] Sounds = { "System_Random_Coupon_01", "System_Random_Coupon_02", "System_Random_Coupon_03" };

    /// <summary>The own pc's move and attack keys: the show takes them (vfunc_2 @0x140bfea40, uirandomcoupon.cpp:171: FUN_141901470(0,
    /// 0x4f99)), the hide gives them back (vfunc_3 @0x140bfea90, :180). The controller is no dialog, so Unloaded never fires for it: a
    /// movie replaced or unloaded without its hide gives them back through <see cref="UiController.GiveKeys"/>.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndAttack, UiId);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    /// <summary>m_nMode (0 none), m_nA, m_nCoupon (1-3) and m_strName.</summary>
    public int Mode { get; private set; }
    public int A { get; private set; }
    public int Coupon { get; private set; } = 1;
    public string PickName { get; private set; } = "";
    /// <summary>m_bButtonShown: the movie's button is up.</summary>
    public bool ButtonShown { get; private set; }
    /// <summary>m_spProduct: the market product the pick gave.</summary>
    public object Product { get; private set; }
    /// <summary>The pick is up (SetPick ran, vfunc_3 not yet).</summary>
    public bool Showing { get; private set; }
    /// <summary>vfunc_3 ended the show: the HUD unloads the movie.</summary>
    public event Action Hidden;

    /// <summary>FindMeratMarketDialog(0x4ec1)->OnProductSelected(product).</summary>
    public Action<object> ProductSelected = _ => { };
    /// <summary>PlaySystemSound(key, "").</summary>
    public Action<string> PlaySound = _ => { };

    /// <summary>SetPick @0x140bfeb50: mode 0 does nothing; else the pick is kept and the show starts (vfunc_2).</summary>
    public void SetPick(int mode, int a, int coupon, string name)
    {
        if (mode == 0) return;
        Mode = mode;
        A = a;
        Coupon = coupon;
        PickName = name ?? "";
        Show();
    }

    /// <summary>SetProduct @0x140bfebf0.</summary>
    public void SetProduct(object product) => Product = product;

    /// <summary>vfunc_2 @0x140bfea40: the coupon sound; the movie plays its pick once loaded.</summary>
    void Show()
    {
        Showing = true;
        keys.Take();
        PlaySound(Sounds[Coupon is >= 1 and <= 3 ? Coupon - 1 : 0]);
        if (Host?.Entity != null) PlayPick();
    }

    /// <summary>OnLoadComplete @0x140bfe650: mode 1 the payback pick, else the sale pick (number, coupon, name).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Mode != 0) PlayPick();
    }

    void PlayPick() => Host.Invoke(Host.Entity, Mode == PaybackMode ? "setPaybackPick" : "setSalePick", (uint)A, (uint)Coupon, PickName);

    /// <summary>vfunc_28 @0x140bfe7e0.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onvibrate":
            case "oneffectpick":
                return true;
            case "onbuttonshow":
                ButtonShown = true;
                if (Product != null) ProductSelected(Product);
                return true;
            case "onhide":
                Hide();
                return true;
        }
        return base.OnCallback(name, args);
    }

    /// <summary>vfunc_13 @0x140bfe930: Esc (or the second key) with the movie up: "playClose" once its button is shown; the key is
    /// taken either way.</summary>
    public override bool EscapeKey()
    {
        if (Host?.Entity == null) return false;
        if (ButtonShown) Host.Invoke(Host.Entity, "playClose");
        return true;
    }

    /// <summary>vfunc_3 @0x140bfea90 and ResetPick @0x140bfeae0.</summary>
    public void Hide()
    {
        Mode = 0; A = 0; Coupon = 1; PickName = ""; Product = null; ButtonShown = false;
        Showing = false;
        keys.Give();
        Hidden?.Invoke();
    }
}
