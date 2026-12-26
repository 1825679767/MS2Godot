using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The npc shop: UIShopDialog (0x4e3b, movie uishopdialog) with its C++ side as <see cref="ShopController"/>.
/// Live: <see cref="WatchShop"/> subscribes to <see cref="Ms2Godot.Net.LiveSession.ShopReceived"/> (Inbound 0x51) and
/// <see cref="Ms2Godot.Net.LiveSession.TalkUiOpen"/> (CNpc::OpenTalkUi kind 1); command 0 opens the movie with the
/// header already read so initShop picks the right shop variant, and Outbound 0x28 goes out through the session.
/// Offline: <see cref="OpenShop"/> opens the fixture gear shop (<see cref="UiFixture.GearShop"/>) for display / --shop shots.
/// </summary>
public partial class HudScene
{
    MovieDialog shopMovie;
    ShopController shop;
    ShopController liveShop;
    string shopShot;                            // --shop all|weapons|armor|buyback: the fixture gear shop on that filter or tab
    bool shopWatched;
    readonly ShopOpenGate openGate = new();
    Action unwatchShop;
    ShopPacketLine shopLine;

    bool ShopOpen => shop != null && !shop.IsClosed;

    /// <summary>True while the npc shop window is open (a live run logs it).</summary>
    public bool ShopWindowOpen => ShopOpen;

    ShopController CreateShopController(Ms2Godot.Net.LiveSession live)
    {
        long Now() => live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var c = new ShopController
        {
            BoundModel = hudModel,
            Categories = ShopCategoryTable.Of(assets.Packs),
            Npcs = World.FieldContents.Npcs(assets.Packs),
            ServerTime = Now,
            Region = () => LobbyFeatures.RegionOf(assets.Packs),
            WeaponFilter = () => MarketWeaponFilter(live),
            SaleEvents = live?.SaleEvents ?? new Ms2.Ui.Shop.ShopSaleEvents(),
            ShopEvents = live?.NpcShopEvents ?? new Ms2.Ui.Shop.NpcShopEventValues(),
            ShopSeedResetTime = Ms2.Ui.FeatureElements.Constants(assets.Packs).Int("ShopSeedResetTime", 0),
            ItemUseError = itemUse.Error,
            EmptySlotCount = tab => live?.Inventory?.Cells(tab).Count(cell => cell.Empty) ?? 0,
            ItemTab = id => live?.Inventory?.TabOfItem(id) ?? -1,
            InventoryTabName = InventoryTabName,
            SurvivalRefused = SurvivalItemRefused,
            FindInventorySlotItem = key => inventory?.FindSlotItem(key),
            SellInventoryItem = item => inventory?.TrySellItem(item),
            Wearer = () => live != null ? live.Me.ToPcInfo(Now()) : OfflineMe().ToPcInfo(Now()),
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            LinkShopItem = (itemId, rarity, _, _) =>
            {
                if (Ms2.Ui.Items.Item.Create(hudModel.Tables.Items, itemId, rarity) is { } it) ChatLog.LinkItem(it);
            },
            LinkPlainItem = (itemId, rarity) =>
            {
                if (Ms2.Ui.Items.Item.Create(hudModel.Tables.Items, itemId, rarity) is { } it) ChatLog.LinkItem(it);
            },
            SystemNotice = SystemNoticeText,
            IsPreviewHudOn = () => itemPreviewHudOn,
            GuildNpcName = (kind, level) => WindowTables.GuildTables(assets.Packs, GameOptions.StringLanguage).Npcs.Get(kind, level) is { } npc
                ? hudModel.Tables.StringTableText(0x3f, npc.StringKey) : null,
            PreviewItem = item => OpenItemPreview(item, 1),    // ItemPreviewMgr::OpenPreview(item, 1) (uishopdialog.cpp:2603)
            // UIShopDialog::ReadPurchaseResult (@0x141afa2f0, uishopdialog.cpp:1850): FUN_1412751b0(text, 0x14) chat line only
            NoticeWithType = (text, kind) => ChatLog.AddSystemLine(text, kind),
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            SoldLine = (item, count) => ChatLog.AddSoldItemLine(item, count),
        };
        if (live != null)
        {
            c.IsGms2 = live.GameProfile.IsGms2;
            c.ShopShutdownCheck = () => live.ContentShutdown.IsShutdown(10);   // uishopdialog.cpp:2080
            c.IsSaleRestricted = live.SaleItemsRestricted.IsRestricted;         // uishopdialog.cpp:2109
            c.BindLiveState(
                () => live.Guilds, () => live.Achieves, () => AchieveTextsFor(live.Achieves), () => live.Me,
                () => live.Items.All, PlayingScoreUid, hudModel.Tables.Items, itemUse.Error,
                () => live.CharacterId, () => live.ServerTime, () => live.Fame, hudModel.Tables.Fame, hudModel.Tables.StringTableText, live.OwnItemUsePc);
            c.LevelCap = () => live.Factors.LevelCap;
            // FUN_1418ffba0 (uicommon.cpp:1196-1200): plot indoor size from FUN_1408a0d30(1, sal, plotId) and package size from UgcMapPackages
            c.UgcHome = () => ShopController.UgcHomeState.From(live.Home, live.UgcMaps());
            c.PackageIndoorSize = data => ShopController.ResolvePackageIndoorSize(data, ugcPackages ??= new Ms2.Formats.World.UgcMapPackages(assets.Packs));
            c.BindLiveNetwork(live.SendShop, live.EndTalk);   // Close calls it only while a talk is open: SendNpcTalkMode0 sends NpcTalk 0 and clears the talk (m_nTalking 0, ResetTalk)
            c.ShowLackMeratAsk = () => SmartPushNotices.ShowLackMeratAsk();
            c.PlayerTalking = () => live.IsTalking();     // MyPC::FUN_141527e60 (UIShopDialog::vfunc_72 closes the shop once it is false)
            BindMeratQueue(live, c);
        }
        else
        {
            c.Request += (name, _) => GD.Print($"shop: {name} is not sent (display only)");
        }
        c.OpenDialog += id =>
        {
            // a phone's shop shows the player's money on top and covers the pocket, which would be left standing in the field after it
            if (id == TokenPocketController.UiId) { if (!TokenPocketOpen && PhoneShopSet() == null) OpenTokenPocket(); }
            else if (id == MaidRecipeListDialogController.UiId) { }      // opened by OpenMaidRecipe with the maid id and the position
            else GD.Print($"shop: dialog 0x{id:x} is not in this HUD");
        };
        c.OpenMaidRecipe = OpenMaidRecipeList;
        c.OpenInteriorPreview = OpenInteriorPreviewAt;
        c.OpenInventoryState = () => (inventory, inventory != null && !inventory.IsClosed);
        c.InventoryWindowPos += _ =>
        {
            if (c.CoversStage) return;      // a phone's shop has the bag inside it; it asks while it loads, before it is the open shop
            if (inventory == null || inventory.IsClosed) OpenInventory();
            shop?.PlaceBesideOpenedInventory(inventory);
        };
        return c;
    }

    void WatchShop()
    {
        if (shopWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        shopWatched = true;
        liveShop ??= CreateShopController(live);
        void Take(ShopPacket p)
        {
            liveShop.OnShopPacket(p);
            if (p.Command == 0 && openGate.OnHeader(ShopOpen)) OpenLiveShop();       // the header only fills the shop (uishopdialog.cpp:1580)
        }
        var line = shopLine = new ShopPacketLine(id => hudModel.Tables.Items.HasLoaded(id), ids => hudModel.Tables.PrefetchItems(ids), Take);
        void OnOpen(int id)
        {
            if (id == ShopController.UiId && openGate.OnAnswer(liveShop.Info.ShopId != 0, ShopOpen)) OpenLiveShop();
        }
        void OnClose(int id)
        {
            if (id != ShopController.UiId) return;
            openGate.Cancel();
            if (ShopOpen) shop.Close();
        }
        void OnSystemShop(SystemShopPacket p) => SystemShopFlow.OnSystemShop(p, liveShop, key => hudModel.Tables.Common(key),
            () => { if (openGate.OnAnswer(liveShop.Info.ShopId != 0, ShopOpen)) OpenLiveShop(); }, MessageBoxQueue.Show);
        live.ShopReceived += line.Add;
        live.MeretMarketReceived += liveShop.OnMeretMarket;
        live.SystemShopReceived += OnSystemShop;
        live.TalkUiOpen += OnOpen;
        live.TalkUiClose += OnClose;
        live.TalkOver += openGate.Cancel;                 // a wait for the header ends with its talk (walk away, npc gone, Esc, field change)
        live.EventStates.Changed += liveShop.GameEventChanged;   // UIShopDialog::GameEventChanged (NotifyGameEventChanged)
        // OnBuyFailed's RefreshAfterBuyFailure (meratmarketman.cpp:2693): the failed product shown again in the open markets
        var held = live.MeratHeld;
        liveShop.BuyFailed = held.RefreshAfterBuyFailure;
        Action<Ms2.Net.Packets.MeratProduct, bool> buyFailedRefresh = (p, ugc) =>
        {
            MeratMarketDialog?.OnProductSelected(p);
            if (ugc) BlueprintMarketDialog?.OnProductChanged(p);
        };
        held.BuyFailedRefresh += buyFailedRefresh;
        unwatchShop = () =>
        {
            held.BuyFailedRefresh -= buyFailedRefresh;
            liveShop.BuyFailed = null;
            live.ShopReceived -= line.Add;
            line.Clear();
            live.MeretMarketReceived -= liveShop.OnMeretMarket;
            live.SystemShopReceived -= OnSystemShop;
            live.EventStates.Changed -= liveShop.GameEventChanged;
            live.TalkUiOpen -= OnOpen;
            live.TalkUiClose -= OnClose;
            live.TalkOver -= openGate.Cancel;
            openGate.Cancel();
            shopWatched = false;
        };
    }

    void OpenLiveShop()
    {
        if (GuideRefusesOpen("ShopDialog") || liveShop == null) return;
        if (shopMovie != null) { ReleaseShopAvatar(); shopMovie.Host.Unload(); shopMovie.QueueFree(); shopMovie = null; }
        BindBoxAnswers();
        var m = NewShopView(liveShop, ReplaceShopView);
        // CItemBreakManager::ForwardPacketToDialog (itembreakmanager.cpp:360): a dismantle result refreshes the open shop's coin count
        var unfollow = Ms2Godot.Net.LiveSession.Instance is { } session ? liveShop.FollowItemBreak(session.BreakManager) : null;
        liveShop.Unloaded += OnLiveShopUnloaded;
        void OnLiveShopUnloaded()
        {
            unfollow?.Invoke();
            liveShop.Unloaded -= OnLiveShopUnloaded;
            FreeShopMovie();
        }
        shop = liveShop; shopMovie = m;
        HookShopAvatar(m, liveShop);
        uiRoot.AddChild(m);
        liveShop.PlaceBesideInventory(inventory, inventory != null && !inventory.IsClosed);
    }

    /// <summary>The closed shop's view goes: the one it has now, which a changed screen may have put in place of its first.</summary>
    void FreeShopMovie()
    {
        if (shopMovie is not { } m) return;
        shopMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }

    /// <summary>The packets whose items are read by now, then UIShopDialog::vfunc_72 each frame (timer rollover, zero allocations).</summary>
    void ShopTick()
    {
        shopLine?.Step();
        if (ShopOpen) shop.Process();
    }

    /// <summary>UIShopDialog's keys: Enter searches when m_inputSearch is focused (vfunc_13).</summary>
    bool ShopKeys(InputEventKey k)
    {
        if (!ShopOpen || !ViewShown(shopMovie)) return false;
        if (k.Keycode != Key.Enter || !shop.OnEnterKey()) return false;
        PhoneShop?.Sought();
        return true;
    }

    /// <summary>
    /// Opens the npc shop over the fixture gear shop (<see cref="UiFixture.GearShop"/>, in the shop packet's shape): the
    /// header before the movie loads, the products after, as the server's commands 0 and 1 arrive. Buy, sell and restock
    /// requests are only logged.
    /// </summary>
    void OpenShop()
    {
        if (GuideRefusesOpen("ShopDialog")) return;
        long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var (info, products) = UiFixture.GearShop(Now());
        ShowShop(info, products);
    }

    /// <summary>Opens a shop without a session: this header and these products.</summary>
    void ShowShop(Ms2.Net.Packets.ShopInfo info, Ms2.Net.Packets.ShopProduct[] products)
    {
        if (shopMovie != null) { ReleaseShopAvatar(); shopMovie.Host.Unload(); shopMovie.QueueFree(); shopMovie = null; }
        var c = CreateShopController(null);
        c.ReadShopInfo(info);
        var m = NewShopView(c, ReplaceShopView);
        c.ReadProducts(products);
        // the movie goes when the close tween ends (OnEndClose -> Unload), as the other dialogs' movies do
        c.Unloaded += () => { if (shop == c) FreeShopMovie(); };
        shop = c; shopMovie = m;
        HookShopAvatar(m, c);
        uiRoot.AddChild(m);
        c.PlaceBesideInventory(inventory, inventory != null && !inventory.IsClosed);      // as OpenLiveShop
    }

    /// <summary>
    /// The gacha shop's avatar (UIShopDialog's ItemPreview over the player, uishopdialog.cpp:888): the movie's loadRenderTarget loads
    /// "img://&lt;movie&gt;:avatar/&lt;w&gt;/&lt;h&gt;"; the view is the character window's paper doll (<see cref="AvatarView"/>) with the farthest
    /// zoom ItemPreview::ResetCamera sets (<see cref="ShopController.PreviewMinDistance"/>), dressed in the player's own items with
    /// the preview items over them. It is built again only when the preview's list changes.
    /// </summary>
    void HookShopAvatar(MovieDialog m, ShopController c)
    {
        string avatar = "img://" + m.Host.Id + ":avatar/";
        AvatarView view = null;
        c.RotateLimit = avatarLimit ??= Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(assets.Packs);
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase) || c.Avatar == null || c.Preview == null) return null;
                if (view == null && AvatarView.SizeOf(url) is { } size
                    && (view = AvatarView.Create(assets.Packs, Settings.NifXml, size, c.Avatar, ShopController.PreviewMinDistance,
                        own => c.Preview?.Dress(own, null) ?? own)) != null)
                {
                    AddChild(view);
                    var shown = view;
                    c.Preview.Changed += shown.Refresh;
                    // ApplyItemToAvatar's action branches (itempreview.cpp:604-612): a new action item makes a new avatar, the action is
                    // played on each model built (FUN_140d3d0d0 per list item on the avatar load)
                    var acting = c.Preview.ActionItem;
                    c.Preview.Changed += () =>
                    {
                        var next = c.Preview?.ActionItem;
                        if (ReferenceEquals(next, acting)) return;
                        acting = next;
                        if (IsInstanceValid(shown)) shown.EndItemActions();
                    };
                    shown.Refreshed += () => { if (acting != null) PlayShopAction(shown, c.PreviewAction); };
                    if (acting != null) PlayShopAction(shown, c.PreviewAction);
                }
                return view?.Image;
            };
        c.Unloaded += OnUnloaded;
        releaseShopAvatar = () =>
        {
            c.Unloaded -= OnUnloaded;
            view?.QueueFree();
            view = null;
            c.CloseAvatar();
        };

        void OnUnloaded()
        {
            c.Unloaded -= OnUnloaded;
            view?.QueueFree();
            view = null;
            releaseShopAvatar = null;
        }
    }

    /// <summary>ApplyItemToAvatar's action branch for the shop avatar: FUN_1418bced0 glide, FUN_1418bce80 emotion, FUN_1418bcfc0
    /// instrument, FUN_1418bd050 ride (the item preview's calls, <see cref="BuildItemPreviewView"/>, and the skin window's ride), the gem
    /// branch's FUN_1418bc110 (AvatarPC::EquipItem of the tomb, fishing or swim gem, itempreview.cpp:613-620).</summary>
    void PlayShopAction(AvatarView v, Ms2.Ui.Hud.ItemPreviewAction a)
    {
        if (a == null || !IsInstanceValid(v)) return;
        if (a.Glide) v.PreviewSkinGlide((slotGlides ??= Ms2.Ui.Skills.GlideDataTable.Shared(assets.Packs)).Find(a.GlideItemId));
        else if (a.Emotion != null) v.PlayEmotion(a.Emotion);
        else if (a.Instrument is { } row) v.PlayInstrument(a.InstrumentItemId, row, hudModel.Tables.CommonResource);
        else if (a.RideItemId != 0) v.PreviewSkinRide(a.RideItemId, true, a.RideId);
        else if (a.GemKind != 0) v.PlayGem(a.GemKind, a.GemItemId, a.GemDataId);
    }

    /// <summary>The teardown of the shop avatar the open shop has (view freed, preview dropped), or null.</summary>
    Action releaseShopAvatar;

    /// <summary>
    /// The shop's movie is taken away without a Close (a second shop open, the old dialog freed at once): its avatar goes with it
    /// (UIShopDialog::vfunc_26 / vfunc_67 unload the render target and release m_spPreview, uishopdialog.cpp:1366-1375, 708), so the old
    /// view stops rendering and a new dialog starts from no preview.
    /// </summary>
    void ReleaseShopAvatar()
    {
        var release = releaseShopAvatar;
        releaseShopAvatar = null;
        release?.Invoke();
    }

    /// <summary>The shot's filter or tab, picked through the movie's own list and tab bar (their change events call back).</summary>
    void PickShopView(string view)
    {
        if (shopMovie == null || shop?.ShopView == null) return;
        var h = shopMovie.Host;
        var native = NativeShop;
        if (view == "buyback")
        {
            if (native != null) native.PickTab(1); else h.Set(h.Get(shop.ShopView, "m_tab"), "selectedIndex", 1);
            return;
        }
        // shopcategory.xml category 5: the Weapons and Armor tabs' name ids
        int nameId = view switch { "weapons" => 2017, "armor" => 2018, _ => 0 };
        if (nameId == 0) return;
        int row = shop.Tabs(0).ToList().FindIndex(r => r.Tab.NameId == nameId);
        if (row < 0) return;
        if (native != null) native.PickCategory(row); else h.Set(h.Get(shop.ShopView, "m_categoryList"), "selectedIndex", row);
    }

    /// <summary>Scripted runs: a window point on the first shown star item row (productType 1, the rows whose getTooltip is
    /// the merat tooltip) of the open shop; null when none shows.</summary>
    public Vector2? ShopStarRowPointScripted()
    {
        if (!ShopOpen || shopMovie?.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject root) return null;
        if (NativeShop is { } native) return NativeShopPoint(native, 1);
        return StarRow(root) is { } row ? WindowPoint(shopMovie, row) : null;
    }

    /// <summary>Scripted runs: the open shop lists its star items again (RefreshPremium) after a debug packet added one.</summary>
    public void ShopRefreshStarItemsScripted() { if (ShopOpen) shop.RefreshPremium(); }

    /// <summary>Scripted runs: the item id and rarity of the open shop's first own product (an item its list already shows).</summary>
    public (int Id, int Rarity) ShopFirstItemScripted() =>
        ShopOpen && shop.Products(0).Values.FirstOrDefault(p => p.Item != null) is { } p ? (p.Record.ItemId, p.Record.Rarity) : (0, 0);

    /// <summary>Scripted runs: whether the open shop holds the star item of this product id.</summary>
    public bool ShopHasStarItemScripted(int productId) => ShopOpen && shop.FindMeratItem(productId) != null;

    /// <summary>Scripted runs: the productType of every shown shop row that carries a serial (on itself or as its data), for the log.</summary>
    public string ShopRowKindsScripted()
    {
        if (!ShopOpen || shopMovie?.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject root) return "";
        if (NativeShop is { } native) return NativeShopKinds(native);
        var kinds = new List<string>();
        void Walk(Ms2.Avm2.Flash.AsDisplayObject o, string at)
        {
            if (o == null || !o.visible) return;
            foreach (var (d, on) in new[] { ((object)o, "self"), (shopMovie.Host.Get(o, "data"), "data") })
                if (!Ms2.Avm2.Rt.IsNullish(d) && !Ms2.Avm2.Rt.IsNullish(shopMovie.Host.Get(d, "serialID")))
                    kinds.Add($"{o.name}:{on}:{Ms2.Avm2.Rt.ToInt32(shopMovie.Host.Get(d, "productType"))}");
            if (o is Ms2.Avm2.Flash.AsContainer c) for (int i = 0; i < c.Children.Count; i++) Walk(c.Children[i], at);
        }
        Walk(root, "");
        return string.Join(" ", kinds.Take(12));
    }

    Ms2.Avm2.Flash.AsDisplayObject StarRow(Ms2.Avm2.Flash.AsDisplayObject o)
    {
        if (o == null || !o.visible) return null;
        // a list row keeps the slot object on itself or as its data
        foreach (var d in new[] { (object)o, shopMovie.Host.Get(o, "data") })
            if (!Ms2.Avm2.Rt.IsNullish(d) && Ms2.Avm2.Rt.ToInt32(shopMovie.Host.Get(d, "productType")) == 1
                && !Ms2.Avm2.Rt.IsNullish(shopMovie.Host.Get(d, "serialID"))) return o;
        if (o is Ms2.Avm2.Flash.AsContainer c)
            for (int i = 0; i < c.Children.Count; i++) if (StarRow(c.Children[i]) is { } hit) return hit;
        return null;
    }
}
