using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The npc shop drawn natively: the picture of <see cref="ShopWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>) in each of
/// its five forms. A form is a symbol of the player's own UI pack; its parts stand where that symbol places them.
/// </summary>
public sealed partial class ShopCanvas : NativeWindowCanvas
{
    /// <summary>What differs between the forms: the window's symbol and its two kinds of cells.</summary>
    sealed record Skin(string Dialog, string Cell, string NewCell);

    static readonly Skin[] Skins =
    {
        new("UIShopDialog", "UIShopDialog_renderer_item", "UIShopDialog_renderer_item_new"),
        new("UIShopDialogWander", "UIShopDialog_renderer_item_wander", "UIShopDialog_renderer_item_wander_new"),
        new("UIShopDialogStar", "UIShopDialog_renderer_item", "UIShopDialog_renderer_item_new"),
        new("UIShopDialogPSSB", "UIShopDialog_renderer_item_wander", "UIShopDialog_renderer_item_wander_new"),
        new("UIShopDialogGacha", "UIShopDialog_renderer_item_gacha", "UIShopDialog_renderer_item_wander_new"),
    };

    const string Field = "export_input_text_for_rbtn", SaleTag = "export_market_saletag", CellSlot = "export_slot", Emblem = "UIShopDialog_emblem_";
    const string PlainTab = "export_btn_tab", WoodTab = "UIShopDialog_tab_wander", Strike = "UIShopDialog_mc_textstrike", Talker = "m_npcImage", Truck = "m_resetAni";
    const string WornSlot = "UIShopDialog_equipslot", PoseIcon = "export_avatar_control_pose_0";
    const int PulseFrames = 80, TalkerFrames = 200, SparkleFrames = 180, ShineFrames = 150, CoinPanels = 4;
    /// <summary>The shop shows the ribbons a little smaller than their picture (measured in the original window, both data sets).</summary>
    static readonly Transform2D TagSize = new(0, new Vector2(0.86f, 0.86f), 0, Vector2.Zero);
    static readonly string[] SaleTags = { "None", "New", "Hot", "Event", "Sale" };
    static readonly (string Member, string Child)[] Covers =
    {
        ("requireGuildTrophy", "m_requireGuildTrophy"), ("m_requireGuildNpc", "m_requireGuildNpc"), ("requireAchieve", "m_requireNoIcon"),
        ("requireChampionShipInfo", "m_requireNoIcon"), ("requireFame", "m_requireFame"),
    };
    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa);
    static readonly StringName NodeName = "ShopCanvas";

    public const string Movie = "uishopdialog";

    /// <summary>The address of the figure's picture: the owner's avatar in the size of the form's picture place.</summary>
    public static string AvatarUrl(object owner) => $"img://{owner}:avatar/434/575";

    /// <summary>Whether this pack's coin line has its own coin picture, so its text is the number alone.</summary>
    public static bool HasCoinIcon(NativePictures pics) => pics.ClassOf("UIShopDialogGacha", "m_coinInfo") is { } line && pics.TransformOf(line, "m_icon") != null;

    /// <summary>One of the shown products. The price stands on a layer of its own, so a light on the button leaves it alone.</summary>
    sealed class Cell
    {
        public DrawLayer Ground, Slot, Front, BuyLight, Price, Tag, Letters;
        public Part Buy, Preview, Frame;
    }

    sealed class WornItem
    {
        public Part Base, Delete;
        public DrawLayer Slot;
    }

    readonly ShopWindowHost host;
    readonly ShopWindow win;
    readonly string avatar;
    readonly ShopForm form;
    readonly Skin skin;
    readonly ShopLayout at;
    readonly Cell[] cells = new Cell[ShopLayout.Cells];
    readonly List<Part> tabs = new(), lines = new();
    readonly List<WornItem> worn = new();
    readonly Part[] poses = new Part[ShopLayout.PoseCount];
    DrawLayer panel, shine, back, sweep, head, talker, sparkle, talk, figure, poseBack, search, searchAdd, track, gauge, truck, resetTexts, resetLight, resetPrice, coinText;
    Part usable, go, scrollUp, scrollDown, thumb, reset, coins, unequip, myEquip, mainItems, close, guide;
    string tabSymbol, scrollSymbol;
    float thumbNatural = 25;
    bool truckDrawn;

    /// <summary><paramref name="avatar"/>: the address of the picture of the player's figure.</summary>
    public ShopCanvas(ShopWindowHost host, ShopForm form, string avatar, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win, this.form, this.avatar) = (host, host.Window, form, avatar);
        (skin, at) = (Skins[(int)form], ShopLayout.Of(form));
        Name = NodeName;
    }

    // ---- pictures

    static readonly Transform2D Id = Transform2D.Identity;
    static Transform2D PlaceIn(NativePictures pics, string symbol, string child) => pics.TransformOf(symbol, child) ?? Id;
    static int BackFrame(NativePictures pics, string dialog, bool restocks) => pics.State(dialog, restocks ? "reset" : "normal").End;

    static NativePicture Back(NativePictures pics, ShopForm form, int frame) => form == ShopForm.Gacha
        ? pics.Part("UIShopDialogGacha", "back", static (n, c) => c != Efc && n is null or "m_bg" or "m_mouseIconBg" or "m_mouseRClick" or "m_mouseWheel", frame, Id)
        : pics.Part(Skins[(int)form].Dialog, "back", static (n, c) => c != Efc && n is null or "m_panel", frame, Id);

    static NativePicture ChildAt(NativePictures pics, string symbol, string child, int frame) => pics.Part(symbol, child, (n, _) => n == child, frame, Id);
    static NativePicture Band(NativePictures pics, string cell) => pics.Part(cell, "band", static (n, _) => n == null, 0, Id);

    static Transform2D SearchPlace(ShopLayout at) => new(new Vector2((float)at.Search.Width / 90, 0), new Vector2(0, 1), Vector2.Zero);
    static Transform2D Wide(float scale) => new(new Vector2(scale, 0), new Vector2(0, 1), Vector2.Zero);
    static NativePicture TabFace(NativePictures pics, string tab, int frame, Transform2D place) =>
        pics.Part(tab, "tab", static (n, _) => n is not ("m_new" or "m_count" or "m_redCircle"), frame, place);
    /// <summary>The mark of a tab with something new. The tabs' own mark names its picture by a file the packs hold under this name.</summary>
    static NativePicture TabNew(NativePictures pics, string tab) => pics.Get("export_icon_new", 0, pics.TransformOf(tab, "m_new") ?? Id);
    static NativePicture LineFace(NativePictures pics, string line, int frame) =>
        pics.Part(line, "line", static (n, _) => n is not ("m_symbol" or "m_foldArrow"), frame, Id);
    static NativePicture BuyFace(NativePictures pics, string buy, int frame, Transform2D place) =>
        pics.Part(buy, "face", static (n, _) => n != "m_layerTop", frame, place);
    static string TabOf(ShopForm form) => form is ShopForm.Plain or ShopForm.Star ? PlainTab : WoodTab;
    /// <summary>The picture of a line of the category column: one for a line of its own and one for a line under another.</summary>
    static string LineOf(ShopForm form, bool under) => form switch
    {
        ShopForm.Plain or ShopForm.Star => under ? "export_renderer_category_low" : "export_renderer_category_symbol",
        ShopForm.Gacha => under ? "UIShopDialog_renderer_gacha_category" : "UIShopDialog_renderer_gacha_category_symbol",
        _ => under ? "UIShopDialog_renderer_category" : "UIShopDialog_renderer_category_symbol",
    };
    static float TabNatural(ShopForm form) => form is ShopForm.Plain or ShopForm.Star ? 72 : 141;

    /// <summary>Everything a shop of any form can show, asked for before the first one opens.</summary>
    public static void Ask(NativePictures pics)
    {
        AskTitleLight(pics);
        foreach (var form in Enum.GetValues<ShopForm>()) Ask(pics, form);
        foreach (var symbol in BagSlotLook.Symbols) pics.Get(symbol, 0);
        Rests(pics, SaleTag, f => pics.Get(SaleTag, f, TagSize));
        Rests(pics, "export_btn_search");
        Rests(pics, "export_btn_cancel_s");
        pics.Get(Strike, 0);
    }

    static void Ask(NativePictures pics, ShopForm form)
    {
        var (dialog, cell, newCell) = Skins[(int)form];
        var at = ShopLayout.Of(form);
        Back(pics, form, BackFrame(pics, dialog, false));
        Back(pics, form, BackFrame(pics, dialog, true));
        foreach (var child in new[] { "m_title", "m_notice", "m_resetNotice", "m_resetText", "m_resetAniEnd", "m_money" })
            if (pics.ClassOf(dialog, child) != null || pics.TransformOf(dialog, child) != null) ChildAt(pics, dialog, child, BackFrame(pics, dialog, true));
        foreach (var child in new[] { "m_close", "m_webGuideButton", "m_checkEnableItems", "m_unequipAll", "m_showMyEquip", "m_showMainItems" })
            if (pics.ClassOf(dialog, child) is { } button) Rests(pics, button, f => pics.Get(button, f));
        if (pics.ClassOf(dialog, "m_resetListButton") is { } reset) Rests(pics, reset, f => BuyFace(pics, reset, f, Id));

        string tab = TabOf(form);
        var tabPlace = Wide((float)at.Tab.Width / TabNatural(form));
        Rests(pics, tab, f => { TabFace(pics, tab, f, tabPlace); TabFace(pics, tab, f, Id); });
        TabNew(pics, tab);
        foreach (var line in new[] { LineOf(form, false), LineOf(form, true) }) Rests(pics, line, f => LineFace(pics, line, f));
        Rests(pics, Field, f => pics.Get(Field, f, SearchPlace(at)));
        pics.Get(Field, 0);
        if (pics.ClassOf(dialog, "m_scroll") is { } scroll)
            foreach (var child in new[] { "upArrow", "downArrow", "thumb", "track" })
                if (pics.ClassOf(scroll, child) is { } part) Rests(pics, part);

        AskCell(pics, cell);
        AskCell(pics, newCell);
        if (pics.ClassOf(dialog, "m_resetGauge") is { } gauge)
        {
            GaugeGround(pics, dialog, gauge);
            GaugeBar(pics, dialog, gauge);
        }
        for (int f = pics.FramesOf(dialog, Truck) - 1; f >= 0; f--) TruckAt(pics, dialog, f);
        if (form == ShopForm.Wander && pics.ClassOf(dialog, Talker) is { } npc)
            foreach (var gender in new[] { "boy", "girl" })
                for (int f = TalkerFrames - 1; f >= 0; f--) pics.Get(npc, pics.State(npc, gender).End, PlaceIn(pics, dialog, Talker), f);
        if (form == ShopForm.Gacha) AskCapsules(pics, dialog);
    }

    static void AskCell(NativePictures pics, string cell)
    {
        if (pics.ClassOf(cell, "m_bg") is { } bg) Rests(pics, bg, f => pics.Get(bg, f, PlaceIn(pics, cell, "m_bg")));
        else ChildAt(pics, cell, "m_bg", 0);
        if (pics.ClassOf(cell, "m_bg_deco") is { } deco) Rests(pics, deco, f => pics.Get(deco, f, PlaceIn(pics, cell, "m_bg_deco")));
        Band(pics, cell);
        foreach (var child in new[] { "textField", "m_remain", "m_starPoint", "m_givePoint", "m_soldOut", "m_requireGuildTrophy", "m_requireGuildNpc", "m_requireNoIcon" })
            if (pics.TransformOf(cell, child) != null) ChildAt(pics, cell, child, 0);
        var over = pics.State(cell, "over");
        for (int f = over.First; f <= over.End; f++) ChildAt(pics, cell, "m_over", f);
        if (pics.ClassOf(cell, "m_requireFame") is { } fame) Rests(pics, fame);
        if (pics.ClassOf(cell, "m_buy") is { } buy) Rests(pics, buy, f => BuyFace(pics, buy, f, PlaceIn(pics, cell, "m_buy")));
        if (pics.ClassOf(cell, "m_preview") is { } button) Rests(pics, button, f => pics.Get(button, f, PlaceIn(pics, cell, "m_preview")));
        Only(pics, CellSlot, "m_defaultSlotBg");
    }

    static void AskCapsules(NativePictures pics, string dialog)
    {
        if (pics.ClassOf(dialog, "m_panel") is { } coin)
            for (int i = 1; i <= CoinPanels; i++)
                for (int f = 0; f < ShineFrames; f++) pics.Get(coin, pics.State(coin, "_" + i).End, PlaceIn(pics, dialog, "m_panel"), f);
        if (pics.ClassOf(dialog, "m_coinInfo") is { } line)
        {
            Rests(pics, line, f => CoinLine(pics, line, f));
            if (pics.ClassOf(line, "m_icon") is { } icon)
                for (int i = 1; i <= CoinPanels; i++) pics.Get(icon, pics.State(icon, "_" + i).End, PlaceIn(pics, line, "m_icon"));
        }
        if (pics.ClassOf(dialog, "m_actionList") is { } actions)
        {
            pics.Part(actions, "back", static (n, _) => n == null, 0, PlaceIn(pics, dialog, "m_actionList"));
            for (int i = 1; i <= ShopLayout.PoseCount; i++)
            {
                if (pics.ClassOf(actions, "m_pose0" + i) is { } pose) Rests(pics, pose);
                pics.Get(PoseIcon + i, 0);
            }
        }
        if (pics.ClassOf(WornSlot, "m_slot") is { } slot) Rests(pics, slot, f => WornGround(pics, slot, f));
    }

    static NativePicture WornGround(NativePictures pics, string slot, int frame) => pics.Part(slot, "ground", static (n, _) => n is not ("m_iconLayer" or "m_topLayer"), frame, Id);
    static NativePicture GaugeGround(NativePictures pics, string dialog, string gauge) =>
        pics.Part(gauge, "ground", static (n, _) => n is not ("m_status" or "m_mask"), 0, PlaceIn(pics, dialog, "m_resetGauge"));
    static NativePicture GaugeBar(NativePictures pics, string dialog, string gauge) =>
        pics.Part(gauge, "bar", static (n, _) => n == "m_status", 0, PlaceIn(pics, dialog, "m_resetGauge"));
    /// <summary>A frame of the truck that rides along the gauge, where it stands at the gauge's left end.</summary>
    static NativePicture TruckAt(NativePictures pics, string dialog, int frame) =>
        pics.Part(dialog, Truck, static (_, _) => true, frame, Id, Truck, nested: frame);

    // ---- layers

    protected override void Make()
    {
        (tabSymbol, scrollSymbol) = (TabOf(form), pics.ClassOf(skin.Dialog, "m_scroll"));
        panel = NewLayer(); shine = NewLayer(true);
        back = NewLayer(); sweep = NewLayer(true); head = NewLayer();
        talker = NewLayer(); sparkle = NewLayer(true); talk = NewLayer();
        figure = NewLayer(); poseBack = NewLayer();
        usable = NewPart(pics.ClassOf(skin.Dialog, "m_checkEnableItems"), 0, DrawUsable);
        search = NewLayer(); searchAdd = NewLayer(true);
        go = NewPart("export_btn_search", 0, DrawGo);
        if (at.UsableInFront) RenderingServer.CanvasItemSetDrawIndex(usable.Layer.Id, 1000);
        for (int i = 0; i < cells.Length; i++) cells[i] = new Cell { Ground = NewLayer() };
        string buy = pics.ClassOf(skin.Cell, "m_buy"), preview = pics.ClassOf(skin.NewCell, "m_preview");
        for (int i = 0; i < cells.Length; i++)
        {
            var c = cells[i];
            var (x, y) = CellAt(i);
            c.Slot = NewLayer();
            c.Front = NewLayer();
            c.Preview = NewPart(preview, i, DrawCellButton);
            c.Buy = NewPart(buy, i, DrawBuy);
            c.BuyLight = NewLayer(true);
            c.Price = NewLayer();
            c.Tag = NewLayer();
            c.Letters = NewLayer();
            c.Frame = NewPart(skin.Cell, i, DrawCellFrame);
            var slot = pics.PlaceOf(skin.Cell, "m_slot") ?? new Vector2(45, 23);
            RenderingServer.CanvasItemSetTransform(c.Slot.Id, new Transform2D(0, new Vector2(x, y) + slot));
        }
        track = NewLayer();
        scrollUp = NewPart(ScrollPartOf("upArrow", Up), (int)ShopPart.ScrollUp, DrawScrollPart);
        thumb = NewPart(ScrollPartOf("thumb", Thumb), (int)ShopPart.Thumb, DrawScrollPart);
        scrollDown = NewPart(ScrollPartOf("downArrow", Down), (int)ShopPart.ScrollDown, DrawScrollPart);
        if (pics.Get(thumb.Symbol, 0).Bounds.Size.Y is > 0 and var h) thumbNatural = h;
        gauge = NewLayer(); truck = NewLayer(); resetTexts = NewLayer();
        if (pics.ClassOf(skin.Dialog, "m_resetListButton") is { } button) { reset = NewPart(button, 0, DrawResetButton); resetLight = NewLayer(true); resetPrice = NewLayer(); }
        if (form == ShopForm.Gacha)
        {
            unequip = NewPart(pics.ClassOf(skin.Dialog, "m_unequipAll"), 0, p => DrawLabelled(p, "m_unequipAll", "$s_shop_gacha_btn_unequip_all"));
            myEquip = NewPart(pics.ClassOf(skin.Dialog, "m_showMyEquip"), 0, p => DrawLabelled(p, "m_showMyEquip", "$s_shop_gacha_btn_myequip"));
            mainItems = NewPart(pics.ClassOf(skin.Dialog, "m_showMainItems"), 0, p => DrawLabelled(p, "m_showMainItems", "$s_shop_gacha_btn_show_mainitems"));
            string actions = pics.ClassOf(skin.Dialog, "m_actionList");
            for (int i = 0; i < poses.Length; i++) poses[i] = NewPart(pics.ClassOf(actions, "m_pose0" + (i + 1)), i, DrawPose);
            coins = NewPart(pics.ClassOf(skin.Dialog, "m_coinInfo"), 0, p =>
            {
                DrawPicture(p.Layer, CoinLine(pics, p.Symbol, p.Frame), pics.PlaceOf(skin.Dialog, "m_coinInfo") ?? Vector2.Zero);
            });
        }
        coinText = NewLayer();
        close = NewPart(pics.ClassOf(skin.Dialog, "m_close"), 0, p => DrawChild(p, "m_close"));
        if (pics.ClassOf(skin.Dialog, "m_webGuideButton") is { } help) guide = NewPart(help, 0, p => DrawChild(p, "m_webGuideButton"));
    }

    string ScrollPartOf(string child, string plain) => (scrollSymbol == null ? null : pics.ClassOf(scrollSymbol, child)) ?? plain;

    // ---- drawing

    static Vector2 V(ShopBox b) => new((float)b.X, (float)b.Y);
    Vector2 CellAt(int shown) => V(at.CellAt(shown));

    string StateOf(ShopHit hit, bool enabled = true) => !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string SelectedStateOf(ShopHit hit) => win.Hover != hit ? "selected_up" : win.Pressed == hit ? "selected_down" : "selected_over";

    protected override void Fill()
    {
        var d = win.TakeDirty();
        uint changed = win.TakeCells(), lit = win.TakeLit() & ~changed;
        if ((d & ShopDirty.Back) != 0) DrawBack();
        if ((d & ShopDirty.Talk) != 0) DrawTalk();
        if ((d & (ShopDirty.Tabs | ShopDirty.Lights)) != 0) DrawTabs((d & ShopDirty.Tabs) != 0);
        if ((d & (ShopDirty.Categories | ShopDirty.Lights)) != 0) DrawLines((d & ShopDirty.Categories) != 0);
        if ((d & ShopDirty.Usable) != 0) Show(usable, win.UsableOnly ? SelectedStateOf(new ShopHit(ShopPart.Usable)) : StateOf(new ShopHit(ShopPart.Usable)));
        if ((d & ShopDirty.Search) != 0) DrawSearch();
        for (int i = 0; i < cells.Length; i++)
        {
            if ((changed >> i & 1) != 0) DrawCell(i);
            else if ((lit >> i & 1) != 0) DrawCellLights(i, false);
        }
        if ((d & ShopDirty.Scroll) != 0) DrawScroll();
        if ((d & ShopDirty.Close) != 0) Show(close, StateOf(new ShopHit(ShopPart.Close)));
        if ((d & ShopDirty.Guide) != 0 && guide != null) { if (win.GuideShown) Show(guide, StateOf(new ShopHit(ShopPart.Guide))); else Hide(guide); }
        if ((d & (ShopDirty.Reset | ShopDirty.Back)) != 0) DrawReset((d & ShopDirty.Back) != 0);
        if ((d & (ShopDirty.Gauge | ShopDirty.Back)) != 0) DrawGauge();
        if ((d & ShopDirty.Coins) != 0) DrawCoins();
        if (form != ShopForm.Gacha) return;
        if ((d & ShopDirty.Buttons) != 0)
        {
            Press(unequip, StateOf(new ShopHit(ShopPart.UnequipAll)), true);
            Press(myEquip, StateOf(new ShopHit(ShopPart.MyEquip)), true);
            if (win.MainItemsShown) Press(mainItems, StateOf(new ShopHit(ShopPart.MainItems)), true); else Hide(mainItems);
        }
        if ((d & ShopDirty.Poses) != 0) DrawPoses();
        if ((d & ShopDirty.Worn) != 0) DrawWorn();
        if ((d & ShopDirty.Figure) != 0) DrawFigure();
    }

    /// <summary>A part drawn again only when its state is another one, unless what it says changed too.</summary>
    void Turn(Part p, string state, bool all) { if (all || p.State != state) Show(p, state); }

    /// <summary><see cref="Turn"/> for a button with a "release" state. The movie lets "down" run on into it where the two follow each
    /// other, so a held button rests at the end of "release"; let go under the mouse it shows "release", not "over" from its dark start,
    /// and keeps it while the shop waits for its answer.</summary>
    void Press(Part p, string state, bool all)
    {
        if (!pics.Timeline(p.Symbol).Labels.ContainsKey("release")) { Turn(p, state, all); return; }
        if ((state == "over" || !win.Enabled) && p.State is ("down" or "release")) state = "release";
        Turn(p, state, all);
        if (state == "down" && pics.State(p.Symbol, "down").End + 1 == pics.State(p.Symbol, "release").First) p.Rest = pics.State(p.Symbol, "release").End;
    }

    void DrawChild(Part p, string child) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), pics.PlaceOf(skin.Dialog, child) ?? Vector2.Zero);

    void DrawLabelled(Part p, string child, string label)
    {
        DrawChild(p, child);
        var t = pics.Get(p.Symbol, p.Frame).Texts;
        if (t.Count > 0) DrawFitting(p.Layer, t[0], assets.Str(label), pics.PlaceOf(skin.Dialog, child) ?? Vector2.Zero, false);
    }

    void DrawBack()
    {
        back.Clear(); sweep.Clear(); head.Clear();
        int frame = BackFrame(pics, skin.Dialog, win.GaugeShown);
        if (form == ShopForm.Gacha) DrawCapsulePanel();
        DrawPicture(back, Back(pics, form, frame), Vector2.Zero);
        if (form == ShopForm.Plain) DrawTitleLight(back, sweep);
        var start = win.Opened;
        if (start == null) return;
        if (form == ShopForm.Plain && !string.IsNullOrEmpty(start.Icon) && pics.Has(Emblem + start.Icon))
            DrawPicture(head, pics.Get(Emblem + start.Icon, 0), pics.PlaceOf(skin.Dialog, "m_emblem") ?? new Vector2(9, -14));
        DrawDialogText(head, "m_title", start.Title.StartsWith('$') ? assets.Str(start.Title) : start.Title, frame);
        DrawDialogText(head, "m_notice", win.Notice, frame, true);
    }

    void DrawDialogText(DrawLayer l, string child, string s, int frame, bool middle = false)
    {
        var pic = ChildAt(pics, skin.Dialog, child, frame);
        DrawPicture(l, pic, Vector2.Zero);
        if (pic.Texts.Count == 0 || string.IsNullOrEmpty(s)) return;
        // a title stretched along its line is a wider field, its letters and margins stay as they are
        var t = pic.Texts[0] with { Scale = new Vector2(pic.Texts[0].Scale.Y, pic.Texts[0].Scale.Y) };
        if (s.Contains('<')) DrawRich(l, t, s, Vector2.Zero, middle: middle, shrinks: true); else DrawFitting(l, t, s, Vector2.Zero, middle);
    }

    /// <summary>A text that is made smaller when its field has no room for it, as the movie's own fields do.</summary>
    void DrawFitting(DrawLayer l, PictureText t, string s, Vector2 place, bool middle)
    {
        if (DrawnWidth(t, s) <= t.Rect.Size.X - 4) DrawText(l, middle ? Middle(t) : t, s, place);
        else DrawRich(l, t, s.Replace("&", "&amp;").Replace("<", "&lt;"), place, null, true, shrinks: true);
    }

    /// <summary>The capsule shop's panel: one of four pictures, over which only a light moves.</summary>
    void DrawCapsulePanel()
    {
        panel.Clear(); shine.Clear();
        if (win.Opened == null || pics.ClassOf(skin.Dialog, "m_panel") is not { } coin) return;
        int frame = pics.State(coin, "_" + win.Opened.GachaUi).End;
        var place = PlaceIn(pics, skin.Dialog, "m_panel");
        DrawPicture(panel, pics.Get(coin, frame, place), Vector2.Zero);
        FlipBook(shine, coin, frame, place, ShineFrames, true);
    }

    /// <summary>A picture whose inner clips run, as the rendering server's own flip book: it costs no frame here. Equal pictures
    /// beside each other are one slice.</summary>
    void FlipBook(DrawLayer l, string symbol, int frame, Transform2D place, int frames, bool add)
    {
        for (int f = 0; f < frames;)
        {
            var pic = pics.Get(symbol, frame, place, f);
            int end = f + 1;
            while (end < frames && Same(pic, pics.Get(symbol, frame, place, end), add)) end++;
            RenderingServer.CanvasItemAddAnimationSlice(l.Id, frames / Fps, f / Fps, end / Fps);
            pic.Draw(l.Id, Vector2.Zero, Colors.White, add);
            f = end;
        }
    }

    static bool Same(NativePicture a, NativePicture b, bool add)
    {
        if (ReferenceEquals(a, b)) return true;
        int i = 0, j = 0;
        for (; ; i++, j++)
        {
            while (i < a.Quads.Count && a.Quads[i].Add != add) i++;
            while (j < b.Quads.Count && b.Quads[j].Add != add) j++;
            if (i == a.Quads.Count || j == b.Quads.Count) return i == a.Quads.Count && j == b.Quads.Count;
            PictureQuad p = a.Quads[i], q = b.Quads[j];
            if (!ReferenceEquals(p.Tex, q.Tex) || p.Src != q.Src || p.Dst != q.Dst || p.Xf != q.Xf || p.Mul != q.Mul) return false;
        }
    }

    void DrawTalk()
    {
        if (form != ShopForm.Wander || win.Opened == null || pics.ClassOf(skin.Dialog, Talker) is not { } npc) return;
        talker.Clear(); sparkle.Clear(); talk.Clear();
        if (string.IsNullOrEmpty(win.Opened.Gender)) return;
        int frame = pics.State(npc, win.Opened.Gender).End;
        var place = PlaceIn(pics, skin.Dialog, Talker);
        FlipBook(talker, npc, frame, place, TalkerFrames, false);
        FlipBook(sparkle, npc, frame, place, SparkleFrames, true);
        var t = pics.Get(npc, frame, place).Texts;
        if (t.Count > 0) DrawRich(talk, t[^1], win.Talk, Vector2.Zero, shrinks: true);
    }

    // ---- tabs and categories

    void DrawTabs(bool all)
    {
        while (tabs.Count < win.Tabs.Count) tabs.Add(NewPart(tabSymbol, tabs.Count, DrawTab));
        for (int i = 0; i < tabs.Count; i++)
        {
            if (i >= win.Tabs.Count) { Hide(tabs[i]); continue; }
            var hit = new ShopHit(ShopPart.Tab, i);
            Turn(tabs[i], i == win.SelectedTab ? SelectedStateOf(hit) : StateOf(hit), all);
        }
    }

    void DrawTab(Part p)
    {
        var place = new Vector2((float)(at.Tab.X + p.Index * at.TabStep), pics.PlaceOf(skin.Dialog, "m_tab")?.Y ?? (float)at.Tab.Y);
        DrawPicture(p.Layer, TabFace(pics, tabSymbol, p.Frame, Wide((float)at.Tab.Width / TabNatural(form))), place);
        var own = TabFace(pics, tabSymbol, p.Frame, Id).Texts;
        if (own.Count > 0)
        {
            var t = own[0];
            if (!at.Wood) t = t with { Rect = new Rect2(1, t.Rect.Position.Y, (float)at.Tab.Width - 2, t.Rect.Size.Y) };
            DrawFitting(p.Layer, t, assets.Str(win.Tabs[p.Index].Label), place, false);
        }
        if (win.IsNew(p.Index)) DrawPicture(p.Layer, TabNew(pics, tabSymbol), place);
    }

    void DrawLines(bool all)
    {
        while (lines.Count < win.Lines.Count) lines.Add(NewPart(LineOf(form, false), lines.Count, DrawLine));
        for (int i = 0; i < lines.Count; i++)
        {
            if (i >= win.Lines.Count) { if (all) Hide(lines[i]); continue; }
            var hit = new ShopHit(ShopPart.Category, i);
            string symbol = LineOf(form, win.Lines[i].Depth > 0);
            if (lines[i].Symbol != symbol) (lines[i].Symbol, lines[i].State) = (symbol, null);
            Turn(lines[i], i == win.SelectedLine ? SelectedStateOf(hit) : StateOf(hit), all);
        }
    }

    void DrawLine(Part p)
    {
        var place = V(at.CategoryAt(p.Index));
        var face = LineFace(pics, p.Symbol, p.Frame);
        DrawPicture(p.Layer, face, place);
        // the wood column's lower rows keep their text at the top of its field
        if (face.Texts.Count > 0) DrawFitting(p.Layer, face.Texts[0], win.Lines[p.Index].Name, place, !at.Wood || win.Lines[p.Index].Depth == 0);
    }

    // ---- the check box and the search field

    void DrawUsable(Part p)
    {
        var pic = pics.Get(p.Symbol, p.Frame);
        string label = assets.Str("$s_shop_check_enable_item");
        float width = pic.Texts.Count > 0 ? DrawnWidth(pic.Texts[0], label) : 0;
        win.UsableWidth = 27 + width + 6;
        var place = new Vector2((float)win.UsableBox.X, pics.PlaceOf(skin.Dialog, "m_checkEnableItems")?.Y ?? (float)at.Usable.Y);
        DrawPicture(p.Layer, pic, place);
        if (pic.Texts.Count > 0) DrawText(p.Layer, pic.Texts[0], label, place, null, true);
    }

    void DrawGo(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), V(at.SearchGo));

    void DrawSearch()
    {
        search.Clear(); searchAdd.Clear();
        var (corner, place) = (V(at.Search), SearchPlace(at));
        if (win.SearchFocused)
        {
            int frame = pics.State(Field, "focused").End;
            for (int f = 0; f < PulseFrames; f++)
            {
                var pic = pics.Get(Field, frame, place, f);
                RenderingServer.CanvasItemAddAnimationSlice(search.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
                pic.Draw(search.Id, corner, Colors.White);
                if (!pic.HasAdd) continue;
                RenderingServer.CanvasItemAddAnimationSlice(searchAdd.Id, PulseFrames / Fps, f / Fps, (f + 1) / Fps);
                pic.Draw(searchAdd.Id, corner, Colors.White, true);
            }
        }
        else
        {
            DrawPicture(search, pics.Get(Field, pics.State(Field, win.Hover.Part == ShopPart.Search ? "over" : "default").End, place), corner);
            var t = pics.Get(Field, 0).Texts;
            if (string.IsNullOrEmpty(win.SearchText) && t.Count > 0)
                DrawText(search, t[0] with { Rect = new Rect2(t[0].Rect.Position, new Vector2((float)at.Search.Width - 20, t[0].Rect.Size.Y)), Style = t[0].Style.AsInput() },
                    assets.Str("$s_shop_notice_search"), corner, HintColor);
        }
        Show(go, StateOf(new ShopHit(ShopPart.SearchGo)));
    }

    // ---- the products

    protected override void DrawSlot(int shown)
    {
        if (shown < cells.Length) DrawSlotLook(cells[shown].Slot, shown, win.Look(shown), false);
        else if (shown - cells.Length is var i && i < worn.Count && i < win.Worn.Count) DrawSlotLook(worn[i].Slot, shown, win.Worn[i].Look, false);
    }

    protected override BagSlotLook ShownLook(int shown) =>
        shown < cells.Length ? win.Look(shown) : shown - cells.Length < win.Worn.Count ? win.Worn[shown - cells.Length].Look : null;

    static string TextOf(ShopRow row, string name) => row[name] as string ?? "";

    void DrawCell(int i)
    {
        var c = cells[i];
        c.Ground.Clear(); c.Front.Clear(); c.Price.Clear(); c.Tag.Clear(); c.Letters.Clear();
        DrawSlot(i);
        var row = win.Shown(i);
        if (row == null)
        {
            c.BuyLight.Clear();
            Hide(c.Buy); Hide(c.Preview); Hide(c.Frame);
            return;
        }
        bool isNew = ShopWindow.ShowsOnly(row), soldOut = !isNew && win.IsSoldOut(row);
        string cell = isNew ? skin.NewCell : skin.Cell, look = TextOf(row, "bgFrame");
        var place = CellAt(i);

        if (form == ShopForm.Gacha && !isNew) DrawPicture(c.Ground, Band(pics, cell), place);
        DrawCellClip(c.Ground, cell, "m_bg", soldOut && at.Wood ? "soldout" : look, place);
        DrawPicture(c.Ground, Only(pics, CellSlot, "m_defaultSlotBg"), place + (pics.PlaceOf(cell, "m_slot") ?? Vector2.Zero));
        if (!isNew && DrawCellClip(c.Front, cell, "m_bg_deco", look, place) is { Texts.Count: > 0 } deco) DrawText(c.Front, deco.Texts[0], TextOf(row, "bgSaleText"), place);

        DrawName(c.Front, cell, TextOf(row, "label"), place);
        if (isNew)
        {
            var band = Band(pics, cell);
            DrawPicture(c.Front, band, place);
            if (band.Texts.Count > 0) DrawText(c.Front, band.Texts[0], assets.Str("$s_shop_label_new"), place);
        }
        else
        {
            DrawCellText(c.Front, cell, "m_remain", TextOf(row, "remain"), place);
            DrawCellText(c.Front, cell, "m_starPoint", TextOf(row, "starPoint"), place);
            foreach (var (member, child) in Covers) DrawCover(c.Front, cell, row, member, child, place);
            if (soldOut) DrawCellText(c.Front, cell, "m_soldOut", assets.Str("$s_shop_soldout"), place);
            else DrawPrice(c.Price, row, cell, place);
        }
        DrawSaleTag(c.Tag, c.Letters, cell, row, place);
        DrawCellLights(i, true);
        if (!isNew) DrawCellText(c.Tag, cell, "m_givePoint", TextOf(row, "givePointText"), place);
    }

    /// <summary>A clip of the cell in the frame of a label; null when this form's cell has none.</summary>
    NativePicture DrawCellClip(DrawLayer l, string cell, string child, string label, Vector2 place)
    {
        NativePicture pic;
        if (pics.ClassOf(cell, child) is { } clip) pic = pics.Get(clip, pics.State(clip, label).First, PlaceIn(pics, cell, child));
        else if (pics.TransformOf(cell, child) != null) pic = ChildAt(pics, cell, child, 0);
        else return null;
        DrawPicture(l, pic, place);
        return pic;
    }

    void DrawCellText(DrawLayer l, string cell, string child, string s, Vector2 place, bool middle = false)
    {
        if (s.Length == 0 || pics.TransformOf(cell, child) == null) return;
        var pic = ChildAt(pics, cell, child, 0);
        DrawPicture(l, pic, place);
        if (pic.Texts.Count > 0) DrawRich(l, pic.Texts[0], s, place, null, middle, shrinks: true);
    }

    /// <summary>The product's name. The wood cells are larger than their place in the list; the movie makes their name field
    /// smaller by hand and larger again by its scale, so a line there holds fewer letters. A name of too many lines is drawn
    /// smaller until all of it shows.</summary>
    void DrawName(DrawLayer l, string cell, string s, Vector2 place) => DrawRich(l, NameField(cell), s, place, null, true, shrinks: true);

    PictureText NameField(string cell)
    {
        var name = ChildAt(pics, cell, "textField", 0).Texts[0];
        return at.Wood ? name with { Rect = WoodName, Scale = WoodName.Size / new Vector2(140, 46) } : name;
    }

    static readonly Rect2 WoodName = new(1.1f, 83.4f, 140 * 158f / 150, 46 * 197f / 189);

    /// <summary>The cover over a product the player does not meet a requirement of.</summary>
    void DrawCover(DrawLayer l, string cell, ShopRow row, string member, string child, Vector2 place)
    {
        string s = TextOf(row, member);
        if (s.Length == 0 || pics.TransformOf(cell, child) == null) return;
        var pic = child == "m_requireFame" && pics.ClassOf(cell, child) is { } fame
            ? pics.Get(fame, pics.State(fame, TextOf(row, "requireFameAlliance")).End) : ChildAt(pics, cell, child, 0);
        DrawPicture(l, pic, place);
        if (pic.Texts.Count > 0) DrawRich(l, pic.Texts[0], s, place, shrinks: true);
    }

    static PictureText Find(NativePicture pic, string name)
    {
        foreach (var t in pic.Texts) if (t.Name == name) return t;
        return null;
    }

    void DrawPrice(DrawLayer l, ShopRow row, string cell, Vector2 place)
    {
        if (pics.ClassOf(cell, "m_buy") is { } buy)
            DrawPrices(l, BuyFace(pics, buy, pics.State(buy, "up").End, PlaceIn(pics, cell, "m_buy")), TextOf(row, "salePriceText"), TextOf(row, "priceText"), place);
    }

    /// <summary>A button's price and, struck through, the one before a discount.</summary>
    void DrawPrices(DrawLayer l, NativePicture face, string price, string before, Vector2 place)
    {
        if (Find(face, "m_salePrice") is { } now) DrawRich(l, now, price, place);
        if (string.IsNullOrEmpty(before) || Find(face, "m_originalPrice") is not { } old) return;
        DrawRich(l, old, before, place);
        float width = DrawnWidth(old, before) + 4, end = old.Rect.End.X + 2;
        DrawPicture(l, pics.Get(Strike, 0, Wide(width / 49)), place + new Vector2(end - width, old.Rect.Position.Y + 9));
    }

    void DrawSaleTag(DrawLayer l, DrawLayer letters, string cell, ShopRow row, Vector2 place)
    {
        int tag = row["saleTag"] is int t ? t : 0;
        if (tag <= 0 || tag >= SaleTags.Length || pics.PlaceOf(cell, "m_saleTag") is not { } corner) return;
        string name = SaleTags[tag];
        var pic = pics.Get(SaleTag, pics.State(SaleTag, name).End, TagSize);
        DrawPicture(l, pic, place + corner);
        if (pic.Texts.Count == 0 || pic.Texts[0].Turned is not { } turned) return;
        // the letters run along the ribbon: a layer of their own that stands turned
        RenderingServer.CanvasItemSetTransform(letters.Id, turned.Place.Translated(place + corner));
        DrawFitting(letters, pic.Texts[0] with { Rect = turned.Box, Scale = Vector2.One }, assets.Str("$s_saletag_" + name.ToLowerInvariant()), Vector2.Zero, false);
    }

    /// <summary>The parts of a cell the mouse changes.</summary>
    void DrawCellLights(int i, bool all)
    {
        var c = cells[i];
        var row = win.Shown(i);
        if (row == null) return;
        int index = win.FirstCell + i;
        bool isNew = ShopWindow.ShowsOnly(row);
        if (isNew || win.IsSoldOut(row)) { if (all) { Hide(c.Buy); c.BuyLight.Clear(); } }
        else Press(c.Buy, StateOf(new ShopHit(ShopPart.Buy, index)), all);
        LightButton(c.Preview, ShopPart.Preview, win.HasPreview(row));
        // the frame around the product under the mouse, also while the mouse is on one of its buttons
        if (win.Hover.OnProduct && win.Hover.Index == index) Turn(c.Frame, "over", all); else PutOut(c.Frame);

        void LightButton(Part p, ShopPart part, bool shown)
        {
            if (shown && p.Symbol != null) Turn(p, StateOf(new ShopHit(part, index)), all);
            else if (all) Hide(p);
        }
    }

    // every kind of cell fades its frame in alike
    void DrawCellFrame(Part p)
    {
        if (win.Shown(p.Index) is { } row) DrawPicture(p.Layer, ChildAt(pics, ShopWindow.ShowsOnly(row) ? skin.NewCell : skin.Cell, "m_over", p.Frame), CellAt(p.Index));
    }

    /// <summary>A part that is not seen in its state "up": the next state plays from its start.</summary>
    static void PutOut(Part p)
    {
        p.Layer.Clear();
        p.State = "up";
        p.First = p.Rest = p.Frame = 0;
    }

    void DrawCellButton(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, PlaceIn(pics, win.Shown(p.Index) is { } row && ShopWindow.ShowsOnly(row) ? skin.NewCell : skin.Cell, "m_preview")), CellAt(p.Index));

    void DrawBuy(Part p)
    {
        var c = cells[p.Index];
        DrawPressable(p, c.BuyLight, c.Price, PlaceIn(pics, skin.Cell, "m_buy"), CellAt(p.Index));
    }

    /// <summary>A button with a light that adds itself; its price moves down with it while it is held.</summary>
    void DrawPressable(Part p, DrawLayer light, DrawLayer price, Transform2D inner, Vector2 place)
    {
        var pic = BuyFace(pics, p.Symbol, p.Frame, inner);
        DrawPicture(p.Layer, pic, place);
        light.Clear();
        if (pic.HasAdd) DrawPicture(light, pic, place, true);
        float rest = Find(BuyFace(pics, p.Symbol, pics.State(p.Symbol, "up").End, inner), "m_salePrice")?.Rect.Position.Y ?? 0;
        float now = Find(pic, "m_salePrice")?.Rect.Position.Y ?? rest;
        RenderingServer.CanvasItemSetTransform(price.Id, new Transform2D(0, new Vector2(0, now - rest)));
    }

    // ---- the scroll bar

    void DrawScroll()
    {
        var s = win.Scroll;
        track.Clear();
        if (scrollSymbol != null && pics.ClassOf(scrollSymbol, "track") is { } ground)
        {
            float natural = pics.Get(ground, 0).Bounds.Size.Y;
            if (natural > 0) DrawPicture(track, pics.Get(ground, pics.State(ground, "up").End, High((float)s.Track / natural)), new Vector2((float)s.X, (float)(s.Y + s.Arrow)));
        }
        bool runs = s.ThumbHeight > 0;
        Show(scrollUp, StateOf(new ShopHit(ShopPart.ScrollUp), runs && s.First > 0));
        Show(scrollDown, StateOf(new ShopHit(ShopPart.ScrollDown), runs && s.First < s.Last));
        // a held thumb stays lit wherever the mouse is
        if (runs) Show(thumb, s.Dragging ? "down" : win.Hover.Part == ShopPart.Thumb ? "over" : "up"); else Hide(thumb);
    }

    static Transform2D High(float scale) => new(new Vector2(1, 0), new Vector2(0, scale), Vector2.Zero);

    void DrawScrollPart(Part p)
    {
        var s = win.Scroll;
        var (y, place) = (ShopPart)p.Index switch
        {
            ShopPart.ScrollUp => (s.Y, Id),
            ShopPart.ScrollDown => (s.Y + s.Arrow + s.Track, Id),
            _ => (s.ThumbY, High((float)s.ThumbHeight / thumbNatural)),
        };
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, place), new Vector2((float)s.X, (float)y));
    }

    // ---- the restock line

    void DrawReset(bool texts)
    {
        int frame = BackFrame(pics, skin.Dialog, true);
        if (win.ResetButtonShown && reset != null)
        {
            // a click puts this one out at once: it is dark for as long as the shop waits for its answer, where a price button stays lit
            if (win.Enabled) Press(reset, StateOf(new ShopHit(ShopPart.Reset)), true); else Turn(reset, "up", true);
        }
        else if (reset != null) { Hide(reset); resetLight.Clear(); }
        resetTexts.Clear();
        resetPrice?.Clear();
        if (win.ResetLine is not { } line || !win.GaugeShown) return;
        if (!string.IsNullOrEmpty(line.Notice)) DrawDialogText(resetTexts, "m_resetNotice", line.Notice, frame, true);
        if (!win.ResetButtonShown || reset == null) return;
        DrawDialogText(resetTexts, "m_resetText", assets.Str("$s_shop_reset"), frame, true);
        DrawPrices(resetPrice, BuyFace(pics, reset.Symbol, pics.State(reset.Symbol, "up").End, Id), line.Price, line.OriginalPrice, V(at.Reset));
    }

    void DrawResetButton(Part p) => DrawPressable(p, resetLight, resetPrice, Id, V(at.Reset));

    void DrawGauge()
    {
        gauge.Clear();
        bool runs = win.GaugeShown && !win.TimerOver;
        RenderingServer.CanvasItemSetVisible(truck.Id, runs);
        if (!win.GaugeShown || pics.ClassOf(skin.Dialog, "m_resetGauge") is not { } bar) return;
        DrawPicture(gauge, GaugeGround(pics, skin.Dialog, bar), Vector2.Zero);
        float from = (float)(at.Gauge.X + win.GaugeAt), end = (float)at.Gauge.Right;
        if (from < end)
            GaugeBar(pics, skin.Dialog, bar).Draw(gauge.Cut(new Rect2(from, (float)at.Gauge.Y, end - from, (float)at.Gauge.Height)), Vector2.Zero, Colors.White);
        if (win.TimerOver) DrawPicture(gauge, ChildAt(pics, skin.Dialog, "m_resetAniEnd", BackFrame(pics, skin.Dialog, true)), Vector2.Zero);
        if (!runs) return;
        if (!truckDrawn)
        {
            truckDrawn = true;
            int frames = pics.FramesOf(skin.Dialog, Truck);
            for (int f = 0; f < frames; f++)
            {
                RenderingServer.CanvasItemAddAnimationSlice(truck.Id, frames / Fps, f / Fps, (f + 1) / Fps);
                TruckAt(pics, skin.Dialog, f).Draw(truck.Id, Vector2.Zero, Colors.White);
            }
        }
        RenderingServer.CanvasItemSetTransform(truck.Id, new Transform2D(0, new Vector2((float)win.GaugeAt, 0)));
    }

    // ---- the capsule shop's figure

    void DrawCoins()
    {
        coinText.Clear();
        string child = form == ShopForm.Gacha ? "m_coinInfo" : form == ShopForm.Star ? "m_money" : null;
        if (child == null) return;
        if (coins != null) Show(coins, StateOf(new ShopHit(ShopPart.Coins)));
        var pic = ChildAt(pics, skin.Dialog, child, 0);
        if (coins == null) DrawPicture(coinText, pic, Vector2.Zero);
        if (pic.Texts.Count > 0) DrawRich(coinText, pic.Texts[0].Inside, win.Coins, Vector2.Zero);
        // the line's own coin, one picture for each kind of capsule
        if (coins != null && win.Opened != null && pics.ClassOf(coins.Symbol, "m_icon") is { } icon)
            DrawPicture(coinText, pics.Get(icon, pics.State(icon, "_" + win.Opened.GachaUi).End, PlaceIn(pics, coins.Symbol, "m_icon")),
                pics.PlaceOf(skin.Dialog, child) ?? Vector2.Zero);
    }

    static NativePicture CoinLine(NativePictures pics, string line, int frame) =>
        pics.Part(line, "line", static (n, _) => n != "m_icon", frame, Id);

    void DrawFigure()
    {
        figure.Clear();
        if (!win.FigureShown || image(avatar) is not { } picture) return;
        figure.Pages.Add(picture);
        var place = pics.PlaceOf(skin.Dialog, "m_renderTarget") ?? new Vector2(257, 297);
        RenderingServer.CanvasItemAddTextureRect(figure.Id, new Rect2(place, picture.GetSize()), picture.GetRid());
    }

    void DrawPoses()
    {
        poseBack.Clear();
        if (!win.PosesShown) { foreach (var p in poses) Hide(p); return; }
        DrawPicture(poseBack, pics.Part(pics.ClassOf(skin.Dialog, "m_actionList"), "back", static (n, _) => n == null, 0, PlaceIn(pics, skin.Dialog, "m_actionList")), Vector2.Zero);
        for (int i = 0; i < poses.Length; i++)
        {
            var hit = new ShopHit(ShopPart.Pose, i);
            Show(poses[i], i == win.SelectedPose ? SelectedStateOf(hit) : StateOf(hit));
        }
    }

    void DrawPose(Part p)
    {
        var place = V(ShopLayout.Pose(p.Index));
        DrawPicture(p.Layer, pics.Get(PoseIcon + (p.Index + 1), 0), place);
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), place);
    }

    void DrawWorn()
    {
        string ground = pics.ClassOf(WornSlot, "m_slot");
        while (worn.Count < win.Worn.Count)
        {
            int i = worn.Count;
            var w = new WornItem { Base = NewPart(ground, i, DrawWornGround), Slot = NewLayer(), Delete = NewPart("export_btn_cancel_s", i, DrawWornDelete) };
            RenderingServer.CanvasItemSetTransform(w.Slot.Id, new Transform2D(0, V(ShopLayout.Worn(i))));
            worn.Add(w);
        }
        for (int i = 0; i < worn.Count; i++)
        {
            var w = worn[i];
            if (i >= win.Worn.Count) { Hide(w.Base); Hide(w.Delete); w.Slot.Clear(); continue; }
            Press(w.Base, StateOf(new ShopHit(ShopPart.Worn, i)), true);
            Show(w.Delete, StateOf(new ShopHit(ShopPart.WornDelete, i)));
            DrawSlot(cells.Length + i);
        }
    }

    void DrawWornGround(Part p) => DrawPicture(p.Layer, WornGround(pics, p.Symbol, p.Frame), V(ShopLayout.Worn(p.Index)));
    void DrawWornDelete(Part p) => DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame), V(ShopLayout.WornDelete(p.Index)));
}
