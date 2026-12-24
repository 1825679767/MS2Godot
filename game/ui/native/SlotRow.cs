using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Quick slots drawn from a <see cref="NativeSlotRow"/>, each where its owner put it: the main bar's, or the touch buttons'. All
/// slots' grounds lie under all icons and so on, so pictures of one atlas page go to the renderer together; the slots do not
/// overlap. A slot is drawn again only for what it marked. The owner lets the time pass (<see cref="NativeSlotRow.Step"/>), so a
/// cooldown goes on while the row is hidden.
/// </summary>
public sealed partial class SlotRow : NativeWindowCanvas
{
    public const string Movie = "uimainplayerinfo";
    const string Slot = "playerinfo_slot_skill", Ground = Slot + "/m_bg", KeyClip = Slot + "/m_shortcutKey", Ready = Slot + "/m_skillReady",
        Over = "UIMainPlayerInfo_fla.item_slot_over_69", Recharge = Slot + "/m_recharge",
        Flash = Recharge + "/m_chargeCompleteEffect", GaugeName = "m_gauge", Gauge = Recharge + "/" + GaugeName, Lock = "export_slot_lock", FlashName = "m_chargeCompleteEffect";
    /// <summary>The clips over the icon of a skill that takes a slot's place, by the skill's element.</summary>
    static string ElementClip(uint element) => element < Elements.Length ? "export_effect_icon_element_" + Elements[element] : null;
    static readonly string[] Elements = { "none", "fire", "ice", "thunder", "holy", "dark", "poison" };

    /// <summary>What a slot draws, bottom first.</summary>
    enum Band { Ground, Under, Icon, Cover, Key, Ready, Recharge, Flash, Number, Clock, Element }
    static readonly int Bands = Enum.GetValues<Band>().Length;

    readonly NativeSlotRow row;
    readonly DrawLayer[,] layers;
    DrawLayer[] bands;
    NativePicture ground, recharge;
    PictureText keyText;
    Vector2 iconAt, keyAt, readyAt, rechargeAt, gaugeAt, flashAt;
    int over = -1;

    public SlotRow(NativeSlotRow row, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, row, assets, art, image, missing)
    {
        this.row = row;
        layers = new DrawLayer[row.Slots.Count, Bands];
        Name = "SlotRow";
    }

    /// <summary>The pictures of the common row's slots (pick up, attack, jump) while nothing is in them, and their place in the slot:
    /// measured on the running movie, which puts them on the slot's ground.</summary>
    static readonly string[] StandIns = { "slot_skill_itempickup", "slot_skill_fight", "slot_skill_jump" };
    static readonly Transform2D StandInAt = new(new Vector2(1.5034f, 0), new Vector2(0, 1.5034f), new Vector2(-1.067f, -1.067f));

    static NativePicture StandIn(NativePictures pics, int slot) =>
        slot >= NativeBarSlots.Common && slot < NativeBarSlots.Count && StandIns[slot - NativeBarSlots.Common] is var symbol && pics.Has(symbol)
            ? pics.Get(symbol, 0, StandInAt) : null;

    /// <summary>The pictures of a slot, flattened before the first one is drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        for (int i = NativeBarSlots.Common; i < NativeBarSlots.Count; i++) StandIn(pics, i);
        pics.Get(Ground);
        pics.Get(KeyClip);
        RechargePlate(pics);
        for (int f = NativeSlot.FlashLast; f >= NativeSlot.FlashFirst; f--) pics.Get(Flash, f);
        for (int f = pics.Timeline(Ready).Frames - 1; f >= 0; f--) pics.Get(Ready, f);
        for (int f = pics.Timeline(Over).Frames - 1; f >= 0; f--) pics.Get(Over, f);
        pics.Get(Gauge, 1);
        pics.Get(Clock, 1);
        pics.Get(Lock);
        foreach (string symbol in BagSlotLook.Symbols) if (pics.Has(symbol)) pics.Get(symbol);
        for (uint e = 0; e < Elements.Length; e++)
            if (ElementClip(e) is { } clip && pics.Has(clip))
                for (int f = 0; f < ElementFrames; f += ElementHold) ElementPicture(pics, clip, f);
    }

    /// <summary>An element's clip turns through 23 pictures, each for 3 frames.</summary>
    const int ElementFrames = 69, ElementHold = 3;

    /// <summary>One of the clips is the turning one itself, the others hold it.</summary>
    static NativePicture ElementPicture(NativePictures pics, string clip, int f) =>
        pics.Timeline(clip).Frames > 1 ? pics.Get(clip, f) : pics.Get(clip, 0, Transform2D.Identity, f);

    protected override string SlotLight => Over;
    protected override BagSlotLook ShownLook(int shown) => row.Slots[shown].Look;

    protected override void Make()
    {
        (ground, recharge) = (pics.Get(Ground), RechargePlate(pics));
        if (pics.Get(KeyClip) is { Texts.Count: > 0 } key) keyText = key.Texts[0];
        iconAt = PlaceOf("m_iconLayer");
        keyAt = PlaceOf("m_shortcutKey");
        readyAt = PlaceOf("m_skillReady");
        rechargeAt = PlaceOf("m_recharge");
        gaugeAt = pics.PlaceOf(Recharge, GaugeName) ?? Vector2.Zero;
        flashAt = rechargeAt + (pics.PlaceOf(Recharge, FlashName) ?? Vector2.Zero);
        bands = new DrawLayer[Bands];
        for (int b = 0; b < Bands; b++)
        {
            bands[b] = NewLayer(b == (int)Band.Flash);
            if (b == (int)Band.Cover) MakeGlow();
        }
    }

    /// <summary>The plate and the number of the uses left, without what moves on it.</summary>
    static NativePicture RechargePlate(NativePictures pics) =>
        pics.Part(Recharge, "plate", (name, _) => name != GaugeName && name != FlashName, 0, Transform2D.Identity);

    Vector2 PlaceOf(string child) => pics.PlaceOf(Slot, child) ?? Vector2.Zero;

    protected override void Fill()
    {
        for (int i = 0; i < row.Slots.Count; i++)
        {
            var s = row.Slots[i];
            var what = s.TakeMarks();
            if (what == NativeSlot.Marks.None) continue;
            if ((what & NativeSlot.Marks.Place) != 0)
            {
                if (layers[i, 0] == null)
                {
                    DrawPicture(Of(i, Band.Ground), ground, Vector2.Zero);
                    if (StandIn(pics, i) is { } stand) DrawPicture(Of(i, Band.Ground), stand, Vector2.Zero);
                }
                PlaceSlot(i);
            }
            if ((what & NativeSlot.Marks.Look) != 0) DrawSlot(i);
            if ((what & NativeSlot.Marks.Icon) != 0 && layers[i, (int)Band.Icon] is { } icon) Place(icon, Band.Icon, s);
            if ((what & NativeSlot.Marks.Key) != 0) DrawKey(i, s.Key);
            if ((what & NativeSlot.Marks.Clock) != 0) DrawTime(i, s);
            if ((what & NativeSlot.Marks.Recharge) != 0) DrawRecharge(i, s);
            if ((what & NativeSlot.Marks.Ready) != 0) DrawReady(i, s);
            if ((what & NativeSlot.Marks.Flash) != 0) DrawFlash(i, s);
            if ((what & NativeSlot.Marks.Element) != 0) DrawElement(i, s.Element);
            if ((what & NativeSlot.Marks.Over) != 0 || over == i && (what & NativeSlot.Marks.Place) != 0) LightOn(i, s);
        }
        row.Drawn();
    }

    // ---- where the slots stand

    /// <summary>A slot's item in a band, made with the first thing it shows there.</summary>
    DrawLayer Of(int i, Band band)
    {
        ref var l = ref layers[i, (int)band];
        if (l != null) return l;
        l = NewLayer(bands[(int)band]);
        if (band == Band.Flash) RenderingServer.CanvasItemSetUseParentMaterial(l.Id, true);
        Place(l, band, row.Slots[i]);
        return l;
    }

    /// <summary>The slot's item in a band emptied, null while it never showed anything there and shows nothing now.</summary>
    DrawLayer Again(int i, Band band, bool shows)
    {
        if (!shows && layers[i, (int)band] == null) return null;
        var l = Of(i, band);
        l.Clear();
        return shows ? l : null;
    }

    void Place(DrawLayer l, Band band, NativeSlot s)
    {
        var at = SlotAt(s);
        if (band is Band.Under or Band.Icon or Band.Cover)
        {
            // only the icon itself shrinks, around its middle
            float size = band == Band.Icon ? (float)s.IconScale : 1, room = (1 - size) * IconRoom / 2;
            at *= new Transform2D(new Vector2(size, 0), new Vector2(0, size), iconAt + new Vector2(room, room));
        }
        RenderingServer.CanvasItemSetTransform(l.Id, at);
        RenderingServer.CanvasItemSetVisible(l.Id, s.Shown);
        RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, (float)s.Alpha));
    }

    static Transform2D SlotAt(NativeSlot s) => new(new Vector2((float)s.Scale, 0), new Vector2(0, (float)s.Scale), new Vector2((float)s.X, (float)s.Y));

    void PlaceSlot(int i)
    {
        for (int b = 0; b < Bands; b++) if (layers[i, b] is { } l) Place(l, (Band)b, row.Slots[i]);
    }

    const float IconRoom = 60;

    // ---- what they show

    protected override void DrawSlot(int shown)
    {
        var look = row.Slots[shown].Look;
        if (look.Empty && layers[shown, (int)Band.Icon] == null) return;
        var over = Of(shown, Band.Cover);
        DrawSlotLook(Of(shown, Band.Under), Of(shown, Band.Icon), over, shown, look, row.Slots[shown].Dragged);
        if (row.Slots[shown].Gray && !string.IsNullOrEmpty(look.Icon)) DrawPicture(over, pics.Get(Lock), Vector2.Zero);
    }

    void DrawKey(int i, string key)
    {
        if (keyText != null && Again(i, Band.Key, key.Length > 0) is { } l) DrawText(l, keyText, key, keyAt);
    }

    void DrawTime(int i, NativeSlot s)
    {
        if (Again(i, Band.Clock, s.Remain > 0 && s.Recharge < 1) is { } l) DrawClock(l, iconAt, s.Look, s.Remain, s.Total);
    }

    void DrawRecharge(int i, NativeSlot s)
    {
        var number = Again(i, Band.Number, s.Recharge >= 0);
        if (Again(i, Band.Recharge, s.Recharge >= 0) is not { } l) return;
        DrawPicture(l, recharge, rechargeAt);
        // the gauge fills with the time of the cooldown, also while the disc over the icon does not show
        if (s.Remain > 0 && pics.Get(Gauge, 1) is { Quads.Count: > 0 } half)
            DrawDisc(l, half.Quads[0], GaugeRoom, true, rechargeAt + gaugeAt, 0, BagWindow.CooldownStep(s.Remain, s.Total) * MathF.Tau / BagWindow.CooldownSteps);
        if (recharge.Texts.Count > 0) DrawText(number, recharge.Texts[0], NumberOf(s.Recharge), rechargeAt, whole: true);
    }

    static readonly Vector2 GaugeRoom = new(28, 31);

    static string NumberOf(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A picture that grows and fades when a cooldown is over.</summary>
    void DrawReady(int i, NativeSlot s)
    {
        if (Again(i, Band.Ready, s.ReadyMs >= 0) is { } l)
            DrawPicture(l, pics.Get(Ready, s.ReadyFrame), readyAt);
    }

    /// <summary>The light over the number of uses each time it changes.</summary>
    void DrawFlash(int i, NativeSlot s)
    {
        if (Again(i, Band.Flash, s.FlashMs >= 0 && s.Recharge >= 0) is { } l) pics.Get(Flash, s.FlashFrame).Draw(l.Id, flashAt, Colors.White, true);
    }

    /// <summary>The element's clip turns by itself: its pictures are slices of one item that the renderer plays.</summary>
    void DrawElement(int i, uint? element)
    {
        string clip = element is { } e ? ElementClip(e) : null;
        if (Again(i, Band.Element, clip != null && pics.Has(clip)) is not { } l) return;
        for (int f = 0; f < ElementFrames; f += ElementHold)
        {
            RenderingServer.CanvasItemAddAnimationSlice(l.Id, ElementFrames / Fps, f / Fps, (f + ElementHold) / Fps);
            DrawPicture(l, ElementPicture(pics, clip, f), Vector2.Zero);
        }
    }

    void LightOn(int i, NativeSlot s)
    {
        if (s.Over) over = i;
        else if (over == i) over = -1;
        else return;
        GlowShows(over < 0 ? 1 : s.Shown ? (float)s.Alpha : 0);
        GlowOn(over, over < 0 ? Vector2.Zero : new Vector2((float)s.X, (float)s.Y) + iconAt * (float)s.Scale, (float)s.Scale);
    }
}
