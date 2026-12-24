using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The npc talk drawn natively: the picture of <see cref="TalkWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>). Its layers
/// form a small tree (the scrolled text in its cut, the reward in the text), so what slides, fades or scrolls only gets another
/// place and opacity, and is not drawn again.
/// </summary>
public sealed partial class TalkCanvas : NativeWindowCanvas
{
    public const string Movie = "uitalkcinematic";
    const string Body = "talk_entity_body", Typing = "talk_label_typing", ScriptPart = "talk_entity_script";
    const string EndButton = "talk_button_esc", NextButton = "talk_button_next", Row = "talk_button_distractor";
    const string Gift = "talk_movie_reward", MaidGift = "talk_movie_reward_maid", LuckyGift = "talk_movie_reward_maid_jackpot";
    const string Spark = "export_effect_particle1", LuckySpark = "export_effect_particle3";
    const string Bar = "export_scroll", Text = "textField";
    static readonly StringName NodeName = "TalkCanvas";
    /// <summary>Frames of the movie's clips at which their parts have come to rest.</summary>
    const int BarsIn = 30, GiftIn = 58, MaidGiftIn = 48;
    static readonly string[] Icons =
    {
        "talk_icon_distractor", "talk_icon_job", "talk_icon_quest_accept", "talk_icon_quest_accept_epic", "talk_icon_quest_accept_event", "talk_icon_quest_accept_repeat",
        "talk_icon_quest_progress", "talk_icon_quest_progress_epic", "talk_icon_quest_progress_event", "talk_icon_quest_progress_repeat",
        "talk_icon_quest_complete", "talk_icon_quest_complete_epic", "talk_icon_quest_complete_event", "talk_icon_quest_complete_repeat", "talk_icon_epic_quest_complete",
    };

    readonly TalkWindowHost host;
    readonly TalkWindow win;
    readonly Func<HtmlImage, TextNode.ImageBox> box;
    readonly List<Part> rows = new();
    readonly DrawLayer[] items = new DrawLayer[TalkPageReward.MaxItems], itemGrounds = new DrawLayer[TalkPageReward.MaxItems], itemLooks = new DrawLayer[TalkPageReward.MaxItems];
    readonly TalkClip[] itemShines = new TalkClip[TalkPageReward.MaxItems], itemSparks = new TalkClip[TalkPageReward.MaxItems];
    readonly BagSlotLook[] looks = new BagSlotLook[TalkPageReward.MaxItems];
    readonly TalkClip[] sparks = new TalkClip[2];
    readonly string container, itemClass;
    readonly TalkScenery scenery;
    TalkClip luckySpark;
    DrawLayer lower, panel, page, name, view, content, body, choices, gift, giftLine, giftTitle, values, valuesLight, track, upper;
    Part end, next, up, down, thumb;
    int itemsDrawn;
    (double X, double Width) barsFor;

    public TalkCanvas(TalkWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        Name = NodeName;
        (container, itemClass) = Classes(pics);
        scenery = new TalkScenery(win, pics, image, NewLayer);
        box = im => TextNode.BoxOf(assets, Movie, Movie, im);
        for (int i = 0; i < looks.Length; i++) looks[i] = new BagSlotLook();
        win.Measure = RowsOf;
    }

    /// <summary>The rows a text takes: its lines, and by its height when it is larger than the original's. One that reaches less than a
    /// quarter into another row does not take it, what follows begins as much lower instead.</summary>
    (int Rows, double Over) RowsOf(string html)
    {
        var laid = Laid(BodyField(), html, box);
        if (!LargeText) return (laid.Count, 0);
        double height = laid.Height + FieldEdges;
        int rows = Math.Max(laid.Count, (int)Math.Ceiling(height / TalkWindow.RowHeight - 0.25));
        return (rows, height - rows * TalkWindow.RowHeight);
    }
    /// <summary>The room a text field leaves above and below its lines.</summary>
    const double FieldEdges = 4;

    static (string Container, string Item) Classes(NativePictures p) => (p.ClassOf(Body, "m_container"), p.ClassOf(Gift, "m_rewardItem1"));

    static Vector2 At(double x, double y) => new((float)x, (float)y);

    // ---- the pictures

    static NativePicture OneOf(NativePictures p, string symbol, string child, int frame, Transform2D place) => p.Part(symbol, child, (n, _) => n == child, frame, place);
    static NativePicture OneOf(NativePictures p, string symbol, string child, int frame) => OneOf(p, symbol, child, frame, Transform2D.Identity);
    /// <summary>A bar over the whole width of the screen.</summary>
    static NativePicture CutOf(NativePictures p, string container, string child, double width) =>
        OneOf(p, container, child, BarsIn, new Transform2D(new Vector2((float)(width / TalkWindow.Width), 0), new Vector2(0, 1), Vector2.Zero));
    static NativePicture PanelOf(NativePictures p, string container) => p.Part(container, "panel", static (n, _) => n == null, BarsIn, Transform2D.Identity);
    static NativePicture LineOf(NativePictures p, string gift) => p.Part(gift, "line", static (n, c) => n == null && c == null, RestOf(gift), Transform2D.Identity);
    static NativePicture GroundOf(NativePictures p, string item) => p.Part(item, "ground", static (n, _) => n == null, 9, Transform2D.Identity);
    static NativePicture ShineOf(NativePictures p, string item, int frame) => p.Part(item, "shine", static (n, _) => n is "effect1" or "effect2", frame, Transform2D.Identity);
    static NativePicture IconOf(NativePictures p, string icon) => p.Part(Gift, icon, (n, _) => n == icon, 0, Transform2D.Identity, "m_defaultDummy", outer: GiftIn);
    static int RestOf(string gift) => gift == Gift ? GiftIn : MaidGiftIn;
    const int ShineFrames = 30;

    /// <summary>Everything the window can show, prepared before it is first opened.</summary>
    public static void Ask(NativePictures p)
    {
        var (container, item) = Classes(p);
        TalkScenery.Ask(p);
        CutOf(p, container, "m_lowerCut", TalkWindow.Width); CutOf(p, container, "m_upperCut", TalkWindow.Width);
        PanelOf(p, container);
        OneOf(p, ScriptPart, "m_npc", 0);
        p.Get(Typing);
        foreach (string s in new[] { EndButton, NextButton, Up, Down, Thumb })
            for (int f = p.Timeline(s).Frames - 1; f >= 0; f--) p.Get(s, f);
        for (int f = p.Timeline(Row).Frames - 1; f >= 0; f--) p.Get(Row, f);
        foreach (string s in Icons) Rests(p, s);
        p.Fitted(Bar, "track", 0, At(TalkWindow.ScrollWidth, TalkWindow.ScrollTrack));
        foreach (string gift in new[] { Gift, MaidGift, LuckyGift })
        {
            LineOf(p, gift);
            foreach (string s in gift == Gift ? new[] { "m_rewardTitle", "m_defaultDummy" } : new[] { "m_maidDummy" }) OneOf(p, gift, s, RestOf(gift));
        }
        foreach (var (icon, _, _) in GainIcons) if (icon != null) IconOf(p, icon);
        GroundOf(p, item);
        GroundOf(p, p.ClassOf(LuckyGift, "m_rewardItem1"));
        for (int f = 0; f < ShineFrames; f++) ShineOf(p, item, f);
        foreach (string s in new[] { Spark, LuckySpark })
            for (int f = p.Timeline(s).Frames - 1; f >= 0; f--) p.Get(s, f);
        foreach (string s in BagSlotLook.Symbols) p.Get(s);
    }

    // ---- the fields the texts stand in

    PictureText Named(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return new PictureText(name, new Rect2(0, 0, 1, 1), default, Vector2.One, default, "");
    }

    PictureText bodyField;
    /// <summary>The text's field at the largest size whose lines, with the space between them, are no higher than a row.</summary>
    PictureText BodyField()
    {
        if (bodyField != null) return bodyField;
        var t = Named(pics.Get(Typing), Text);
        float size = t.Style.Size, high = assets.LineRatios(t.Style.FontClass).Height;
        while (size > 1 && size * high + (t.Style.Leading ?? 0) > TalkWindow.RowHeight + 0.01) size--;
        return bodyField = t with { Style = t.Style.OfSize(size) };
    }

    static string Plain(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;");

    // ---- layers, from the back to the front

    protected override void Make()
    {
        scenery.MakeFade();
        lower = NewLayer();
        panel = NewLayer();
        scenery.MakePortraits();
        page = NewLayer();
        end = NewPart(EndButton, 0, DrawButton, NewLayer(inside: page));
        next = NewPart(NextButton, 1, DrawButton, NewLayer(inside: page));
        view = NewLayer(inside: page);
        var cut = new Rect2(At(TalkWindow.ViewX, TalkWindow.ViewY), At(TalkWindow.ViewWidth, TalkWindow.ViewHeight));
        RenderingServer.CanvasItemSetCustomRect(view.Id, true, cut);
        RenderingServer.CanvasItemSetClip(view.Id, true);
        content = NewLayer(inside: view);
        body = NewLayer(inside: content);
        choices = NewLayer(inside: content);
        gift = NewLayer(inside: content);
        giftLine = NewLayer(inside: gift);
        giftTitle = NewLayer(inside: gift);
        values = NewLayer(inside: gift);
        valuesLight = NewLayer(true, gift);
        for (int i = 0; i < sparks.Length; i++) sparks[i] = new TalkClip(NewLayer(true, gift), Spark, 2);
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = NewLayer(inside: gift);
            itemGrounds[i] = NewLayer(inside: items[i]);
            itemLooks[i] = NewLayer(inside: itemGrounds[i]);
            Place(itemLooks[i], TalkWindow.SlotX, TalkWindow.SlotY);
            itemShines[i] = new TalkClip(NewLayer(true, items[i]), null);
            if (i == 0) luckySpark = new TalkClip(NewLayer(true, items[i]), LuckySpark);
            itemSparks[i] = new TalkClip(NewLayer(true, items[i]), Spark);
            Place(itemSparks[i].Layer, 166, 83.6, 1, -1.2, -1.2);
        }
        track = NewLayer(inside: page);
        up = NewPart(Up, 0, DrawBar, NewLayer(inside: page));
        down = NewPart(Down, 1, DrawBar, NewLayer(inside: page));
        thumb = NewPart(Thumb, 2, DrawBar, NewLayer(inside: page));
        name = NewLayer(inside: page);
        upper = NewLayer();
        scenery.MakeFirework();
    }

    static void Place(DrawLayer l, double x, double y, double alpha = 1, double scaleX = 1, double? scaleY = null) => TalkScenery.Place(l, x, y, alpha, scaleX, scaleY);
    static void Fade(DrawLayer l, double alpha) => TalkScenery.Fade(l, alpha);
    void Play(TalkClip c, double at) => c.Play(pics, at);
    static void DrawAll(DrawLayer l, NativePicture p) => TalkClip.DrawAll(l, p);

    protected override void Fill()
    {
        var d = win.TakeDirty();
        if (d == TalkDirty.All) { win.Remeasure(); d |= win.TakeDirty(); }     // the text's lines at the size it is drawn with now
        if (!Filled) DrawPicture(panel, PanelOf(pics, container), Vector2.Zero);
        DrawCuts();
        if ((d & TalkDirty.Page) != 0) DrawPage();
        if ((d & TalkDirty.Choices) != 0) DrawChoices();
        if ((d & TalkDirty.Buttons) != 0) { ShowButton(end, win.EndText, TalkSpot.End, true); ShowButton(next, win.NextText, TalkSpot.Next, true); }
        scenery.Draw(d);
        if ((d & (TalkDirty.Items | TalkDirty.Page)) != 0) DrawItems((d & TalkDirty.Page) != 0);
        if ((d & (TalkDirty.Scroll | TalkDirty.Page)) != 0) DrawScroll();
        if ((d & TalkDirty.Hover) != 0) LightUp();
        if ((d & (TalkDirty.Motion | TalkDirty.Page)) != 0) Pose();
    }

    // ---- the bars

    void DrawCuts()
    {
        var now = (win.ScreenX, win.ScreenWidth);
        if (now == barsFor) return;
        barsFor = now;
        lower.Clear(); upper.Clear();
        DrawPicture(lower, CutOf(pics, container, "m_lowerCut", win.ScreenWidth), At(win.ScreenX, 0));
        DrawPicture(upper, CutOf(pics, container, "m_upperCut", win.ScreenWidth), At(win.ScreenX, 0));
    }

    // ---- the page

    void DrawPage()
    {
        name.Clear();
        var field = Named(OneOf(pics, ScriptPart, "m_npc", 0), Text);
        field = field with { Rect = new Rect2(At(TalkWindow.NameX, TalkWindow.NameY), field.Rect.Size) };
        if (win.Npc.Contains('\n')) DrawRich(name, field, Plain(win.Npc), Vector2.Zero); else DrawText(name, field, win.Npc, Vector2.Zero);
        body.Clear();
        if (win.Script.Length > 0) DrawLaid(body, BodyField(), Laid(BodyField(), win.Script, box), At(TalkWindow.TextX, TalkWindow.ViewY));
        DrawGift();
    }

    string StateOf(TalkHit hit) => win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";

    void DrawChoices()
    {
        int n = win.ChoiceCount;
        while (rows.Count < n) rows.Add(NewPart(Row, rows.Count, DrawRow, NewLayer(inside: choices)));
        for (int i = 0; i < rows.Count; i++) if (i < n) Show(rows[i], RowState(i)); else if (rows[i].State != null) Hide(rows[i]);
    }

    /// <summary>The choice with the focus keeps its look under the mouse.</summary>
    string RowState(int i) => i == win.Focus ? "selected_up" : StateOf(new TalkHit(TalkSpot.Choice, i));

    void DrawRow(Part p)
    {
        var choice = win.Choices[p.Index];
        var at = At(TalkWindow.TextX + TalkWindow.ChoiceX, TalkWindow.ViewY + win.TextHeight + p.Index * TalkWindow.RowHeight);
        var pic = pics.Get(Row, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if (!string.IsNullOrEmpty(choice.Icon) && pics.Has(choice.Icon)) DrawPicture(p.Layer, pics.Get(choice.Icon, pics.State(choice.Icon, p.State is "up" ? "up" : "over").End), at);
        var field = Named(pic, Text);
        DrawLaid(p.Layer, field, Laid(field, choice.Text, box), at, true);
    }

    void ShowButton(Part p, string text, TalkSpot spot, bool again)
    {
        if (text == null || !win.ButtonsShown) { if (p.State != null) Hide(p); return; }
        string state = StateOf(new TalkHit(spot));
        if (again || p.State != state) Show(p, state);
    }

    void DrawButton(Part p)
    {
        bool ends = p.Index == 0;
        var at = At(ends ? win.EndX : TalkWindow.NextX, TalkWindow.ButtonY);
        var pic = pics.Get(p.Symbol, p.Frame);
        DrawPicture(p.Layer, pic, at);
        if ((ends ? win.EndText : win.NextText) is { Length: > 0 } text) DrawLaid(p.Layer, Named(pic, Text), Laid(Named(pic, Text), Plain(text), box), at);
    }

    /// <summary>The parts under the mouse, and the ones it left.</summary>
    void LightUp()
    {
        for (int i = 0; i < win.ChoiceCount; i++) if (rows[i].State != RowState(i)) Show(rows[i], RowState(i));
        ShowButton(end, win.EndText, TalkSpot.End, false);
        ShowButton(next, win.NextText, TalkSpot.Next, false);
        ShowBar(false);
    }

    // ---- the scroll bar

    void DrawScroll()
    {
        Place(content, 0, -win.FirstRow * TalkWindow.RowHeight);
        track.Clear();
        if (win.HasScroll) DrawPicture(track, pics.Fitted(Bar, "track", 0, At(TalkWindow.ScrollWidth, TalkWindow.ScrollTrack)), At(TalkWindow.ScrollX, TalkWindow.ScrollY + TalkWindow.ScrollArrow));
        ShowBar(true);
    }

    void ShowBar(bool again)
    {
        if (!win.HasScroll) { Off(up); Off(down); Off(thumb); return; }
        On(up, win.FirstRow == 0 ? "disabled" : StateOf(new TalkHit(TalkSpot.ScrollUp)));
        On(down, win.FirstRow == win.Scroll.Last ? "disabled" : StateOf(new TalkHit(TalkSpot.ScrollDown)));
        On(thumb, win.Pressed.Part == TalkSpot.ScrollThumb ? "down" : StateOf(new TalkHit(TalkSpot.ScrollThumb)));
        void On(Part p, string state) { if (again || p.State != state) Show(p, state); }
        static void Off(Part p) { if (p.State != null) Hide(p); }
    }

    void DrawBar(Part p)
    {
        double y = p == up ? TalkWindow.ScrollY : p == down ? TalkWindow.ScrollY + TalkWindow.ScrollArrow + TalkWindow.ScrollTrack : win.Scroll.ThumbY;
        var place = p == thumb ? new Transform2D(new Vector2(1, 0), new Vector2(0, (float)(TalkWindow.ScrollThumb / 25)), Vector2.Zero) : Transform2D.Identity;
        DrawPicture(p.Layer, pics.Get(p.Symbol, p.Frame, place), At(TalkWindow.ScrollX, y));
    }

    // ---- the reward

    /// <summary>What stands behind an amount: a child of the reward's clip, how high it hangs there, and how far under its line's top it goes.</summary>
    static readonly (string Child, double Y, double Under)[] GainIcons =
    {
        (null, 0, 0), ("iconMeso", 40, 5), ("iconKarma", 5, 5), ("iconLu", 5, 7), (null, 0, 0), ("iconMeso", 40, 5), (null, 0, 0), ("iconMerat", 42, 7),
    };
    static readonly string[] GainFields = { "tfExp", "tfMeso", "tfKarma", "tfLu", "tfGuildExp", "tfGuildFund", "tfFamePoint", "tfMerat" };
    const double IconX = 130, IconGap = 5;

    static string GiftOf(TalkPageReward r) => !r.ByMaid ? Gift : r.Jackpot == true ? LuckyGift : MaidGift;

    void DrawGift()
    {
        giftLine.Clear(); giftTitle.Clear(); values.Clear(); valuesLight.Clear();
        if (win.Reward is not { } r) return;
        string symbol = GiftOf(r);
        DrawPicture(giftLine, LineOf(pics, symbol), Vector2.Zero);
        if (win.HasTitle && !string.IsNullOrEmpty(r.Title))
        {
            var t = Named(OneOf(pics, symbol, "m_rewardTitle", GiftIn), "m_text");
            DrawText(giftTitle, t with { Rect = new Rect2(new Vector2(0, t.Rect.Position.Y), t.Rect.Size) }, r.Title, Vector2.Zero);
        }
        DrawValues(values, r, symbol);
        DrawValues(valuesLight, r, symbol);
    }

    void DrawValues(DrawLayer l, TalkPageReward r, string symbol)
    {
        var fields = OneOf(pics, symbol, r.ByMaid ? "m_maidDummy" : "m_defaultDummy", RestOf(symbol));
        for (int i = 0; i < win.Values.Count; i++)
        {
            var (gain, text) = win.Values[i];
            double y = win.LineY(i);
            var t = Named(fields, r.ByMaid ? gain == TalkGain.Exp ? "tfExp" : "tfMood" : GainFields[(int)gain]);
            t = t with { Rect = new Rect2(At(0, y), t.Rect.Size) };
            var (icon, iconY, under) = r.ByMaid ? default : GainIcons[(int)gain];
            string line = gain == TalkGain.GuildFund ? text + "  " : text;
            DrawText(l, t, line, Vector2.Zero, whole: icon != null);
            if (icon == null) continue;
            DrawPicture(l, IconOf(pics, icon), At(FieldWidth(t, line) + IconGap - IconX, y + under - TalkWindow.ValueY - iconY));
        }
    }

    void DrawItems(bool again)
    {
        if (again) itemsDrawn = 0;
        int there = 0;
        while (there < win.ItemCount && win.ItemShown(there)) there++;
        for (int i = 0; i < items.Length; i++)
        {
            if (i >= there) { if (again) { itemGrounds[i].Clear(); itemLooks[i].Clear(); looks[i].Clear(); } continue; }
            if (i < itemsDrawn) continue;
            itemGrounds[i].Clear();
            // an item that could not be made leaves its place empty
            if (win.Reward.Items[i] == null) { itemLooks[i].Clear(); continue; }
            string item = GiftOf(win.Reward) == LuckyGift ? pics.ClassOf(LuckyGift, "m_rewardItem1") : itemClass;
            DrawPicture(itemGrounds[i], GroundOf(pics, item), Vector2.Zero);
            host.ReadItem(i, looks[i]);
            DrawSlot(i);
        }
        itemsDrawn = there;
    }

    protected override void DrawSlot(int shown) => DrawSlotLook(itemLooks[shown], shown, looks[shown], false);
    protected override BagSlotLook ShownLook(int shown) => looks[shown];

    // ---- what moves

    static double Out(double t) => t >= 1 ? 1 : t <= 0 ? 0 : 1 - (1 - t) * (1 - t);

    void Pose()
    {
        Place(lower, 0, win.LowerShift, win.LowerAlpha);
        Place(upper, 0, win.UpperShift, win.UpperAlpha);
        Fade(page, win.ScriptAlpha);
        PoseGift();
        scenery.Pose();
    }

    void PoseGift()
    {
        Place(gift, TalkWindow.TextX, TalkWindow.ViewY + win.TextHeight + TalkWindow.RewardGap, win.Reward == null ? 0 : 1);
        if (win.Reward is not { } r)
        {
            foreach (var s in sparks) Play(s, -1);
            for (int i = 0; i < items.Length; i++) { Play(itemSparks[i], -1); PlayShine(i, -1); }
            Play(luckySpark, -1);
            return;
        }
        double f = win.RewardFrame, came = Out((f - TalkWindow.ValuesAt) / TalkWindow.SlideTime), titled = Out((f - TalkWindow.TitleAt) / TalkWindow.SlideTime);
        Fade(giftLine, Math.Min(1, f / TalkWindow.SlideTime));
        Place(giftTitle, 0.15 + 204 * (1 - titled), 0, titled);
        double x = !r.ByMaid ? 0.15 + 280.5 * (1 - came) : win.ItemCount == 0 ? 370.65 * (1 - came) : 90.15 + 280.5 * (1 - came);
        Place(values, x, 0, came);
        Place(valuesLight, x, 0, f < TalkWindow.ShineFrom ? came : Math.Max(0, 1 - (f - TalkWindow.ShineFrom) / TalkWindow.ShineTime));
        if (r.ByMaid) { Place(sparks[0].Layer, 289.2, 110.6, 1, -1.44); Place(sparks[1].Layer, 30, -16.1, 1, 1.44); }
        else { Place(sparks[0].Layer, 199.2, 153.6, 1, -1.44); Place(sparks[1].Layer, -60, 26.9, 1, 1.44); }
        foreach (var s in sparks) Play(s, TalkClip.Age(f, TalkWindow.FirstItemAt));
        for (int i = 0; i < items.Length; i++)
        {
            double at = f - win.ItemAt(i);
            bool there = i < win.ItemCount && at >= 0 && r.Items[i] != null;
            Place(items[i], there ? win.ItemX(i) : 0, win.ItemTop, there ? 1 : 0);
            double slid = Out(at / TalkWindow.SlideTime);
            Place(itemGrounds[i], 100 * (1 - slid), 0, slid);
            if (i == 0) Place(luckySpark.Layer, 100 * (1 - slid) - 14, -14, slid, 2.174);
            PlayShine(i, there ? at : -1);
            // the item's sparks run from the reward's start, and show once it stands in its place
            Play(itemSparks[i], there && at >= TalkWindow.SlideTime ? f : -1);
        }
        Play(luckySpark, win.Lucky && win.ItemShown(0) ? win.LuckyFrame % pics.Timeline(LuckySpark).Frames : -1);
    }

    void PlayShine(int item, double at)
    {
        var c = itemShines[item];
        int f = at < 0 || at >= ShineFrames ? -1 : (int)at;
        if (f == c.Frame) return;
        c.Frame = f;
        c.Layer.Clear();
        if (f >= 0) DrawAll(c.Layer, ShineOf(pics, itemClass, f));
    }
}
