using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>Draws <see cref="PhoneEnchantWindow"/>. The result's film is the desktop window's own (<see cref="EnchantFilm"/>), larger,
/// over the item's half.</summary>
sealed partial class PhoneEnchantCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneEnchantCanvas";
    const int ChosenSlot = 0, OutcomeSlot = 1;

    public PhoneEnchantWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();
    readonly List<(string Name, object Value)> members = new();
    readonly EnchantFilm film;
    DrawLayer root;
    bool filmShown;

    /// <summary><paramref name="clips"/> are the pictures of the enchant movie, for the film.</summary>
    public PhoneEnchantCanvas(PhoneEnchantHost host, UiAssets assets, PhoneSet set, NativePictures clips, Func<string, Texture2D> image, Action<string> missing)
        : base(EnchantCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        film = new EnchantFilm(this, clips, assets.Str, host.Window.State);
        Name = NodeName;
    }

    BagSlotLook Look(string binding)
    {
        members.Clear();
        look.Read(binding != null && Window.State.SlotMembers(binding, members) ? members : null);
        return look;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part) => part.Binding == null ? null : Look(part.Binding);

    // ---- the film

    string BindingOf(int shown) => shown == ChosenSlot ? Window.State.Shown?.EnchantItem : Window.State.Outcome?.Binding;
    protected override BagSlotLook ShownLook(int shown) => Look(BindingOf(shown));
    protected override void DrawSlot(int shown)
    {
        if (root != null) DrawSlotLook(shown == ChosenSlot ? film.Chosen : film.Outcome, shown, Look(BindingOf(shown)), false);
    }

    protected override void DrawPicture(PhoneArea area, DrawLayer layer)
    {
        base.DrawPicture(area, layer);
        if (area != Window.Item || root != null || !Window.ShowsFilm) return;
        var box = area.Box.Less(Window.M.S(6));      // inside the area's own line
        float scale = Math.Min(box.W / (float)EnchantWindow.PanelWidth, box.H / (float)EnchantWindow.PanelHeight);
        var inside = NewLayer(false, layer);
        RenderingServer.CanvasItemSetCustomRect(inside.Id, true, new Rect2(box.X, box.Y, box.W, box.H));
        RenderingServer.CanvasItemSetClip(inside.Id, true);
        root = NewLayer(false, inside);
        RenderingServer.CanvasItemSetTransform(root.Id, new Transform2D(0, new Vector2(scale, scale), 0,
            new Vector2(box.X + (box.W - scale * (float)EnchantWindow.PanelWidth) / 2, box.Y + (box.H - scale * (float)EnchantWindow.PanelHeight) / 2)));
        film.Make(root, -EnchantFilm.PanelHole.Position);
        filmShown = true;
    }

    protected override void Fill()
    {
        base.Fill();
        if (root == null) return;
        if (filmShown != Window.ShowsFilm)
        {
            filmShown = Window.ShowsFilm;
            RenderingServer.CanvasItemSetVisible(root.Id, filmShown);
        }
        var what = Window.TakeFilm();
        if (!filmShown || what == EnchantDirty.None) return;
        if ((what & (EnchantDirty.Info | EnchantDirty.Result)) != 0)
        {
            DrawSlot(ChosenSlot);
            DrawSlot(OutcomeSlot);
            film.DrawResult();
        }
        film.Step();
    }
}
