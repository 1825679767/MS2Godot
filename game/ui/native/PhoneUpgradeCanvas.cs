using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>Draws the phone windows for enchanting and for changing attributes (<see cref="PhoneUpgradeWindow"/>). The result's film is
/// the desktop window's own (<see cref="PanelFilm"/>), larger, over the item's half.</summary>
abstract partial class PhoneUpgradeCanvas : PhoneCanvas
{
    protected const int ChosenSlot = 0, OutcomeSlot = 1;

    readonly PhoneUpgradeWindow window;
    internal PhoneUpgradeWindow Page => window;
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();
    readonly List<(string Name, object Value)> members = new();
    PanelFilm film;
    DrawLayer root;
    bool filmShown;

    protected PhoneUpgradeCanvas(PhoneWindowHost host, PhoneUpgradeWindow window, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(EnchantCanvas.Movie, host, assets, set.Art, set.Ink, image, missing) => (this.window, Set) = (window, set);

    protected abstract PanelFilm NewFilm();
    /// <summary>The slot of the item in the film: the one before the result, or the result's.</summary>
    protected abstract string BindingOf(int shown);
    protected abstract bool SlotMembers(string binding, List<(string Name, object Value)> members);
    /// <summary>What the film has to draw anew: whether it moved, and whether what it shows is another.</summary>
    protected abstract (bool Moved, bool Shown) TakeFilm();

    BagSlotLook Look(string binding)
    {
        members.Clear();
        look.Read(binding != null && SlotMembers(binding, members) ? members : null);
        return look;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part) => part.Binding == null ? null : Look(part.Binding);

    // ---- the film

    protected override BagSlotLook ShownLook(int shown) => Look(BindingOf(shown));
    protected override void DrawSlot(int shown)
    {
        if (root != null) DrawSlotLook(shown == ChosenSlot ? film.Chosen : film.Outcome, shown, Look(BindingOf(shown)), false);
    }

    protected override void DrawPicture(PhoneArea area, DrawLayer layer)
    {
        base.DrawPicture(area, layer);
        if (area != window.Item || root != null || !window.ShowsFilm) return;
        var (box, x, y, scale) = window.FilmPlace;
        var inside = NewLayer(false, layer);
        RenderingServer.CanvasItemSetCustomRect(inside.Id, true, new Rect2(box.X, box.Y, box.W, box.H));
        RenderingServer.CanvasItemSetClip(inside.Id, true);
        root = NewLayer(false, inside);
        RenderingServer.CanvasItemSetTransform(root.Id, new Transform2D(0, new Vector2((float)scale, (float)scale), 0, new Vector2((float)x, (float)y)));
        film = NewFilm();
        film.Make(root, -PanelFilm.PanelHole.Position);
        filmShown = true;
    }

    protected override void Fill()
    {
        base.Fill();
        if (root == null) return;
        if (filmShown != window.ShowsFilm)
        {
            filmShown = window.ShowsFilm;
            RenderingServer.CanvasItemSetVisible(root.Id, filmShown);
        }
        var (moved, shown) = TakeFilm();
        if (!filmShown || !moved && !shown) return;
        if (shown)
        {
            DrawSlot(ChosenSlot);
            DrawSlot(OutcomeSlot);
            film.DrawResult();
        }
        film.Step();
    }
}
