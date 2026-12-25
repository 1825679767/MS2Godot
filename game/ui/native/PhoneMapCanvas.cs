using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone world map's picture: the page's parts, and in its large part the map (<see cref="MapPainter"/>), whose pictures are
/// the desktop window's own.</summary>
sealed partial class PhoneMapCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneMapCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneMapWindow Window { get; }
    public PhoneSet Set { get; }
    readonly PhoneMapHost host;
    readonly NativeWindowArt mapArt;
    DrawLayer cut, ground;
    MapPainter map;
    bool let;

    public PhoneMapCanvas(PhoneMapHost host, UiAssets assets, PhoneSet set, NativeWindowArt mapArt, Func<string, Texture2D> image, Action<string> missing)
        : base(WorldMapCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (this.host, Window, Set, this.mapArt) = (host, host.Window, set, mapArt);
        Name = NodeName;
        mapArt.Opened();
    }

    /// <summary>The map of the page, for a check.</summary>
    public MapPainter Map => map;

    public static void Ask(NativePictures p)
    {
        WorldMapCanvas.MapGround(p);
        MapPainter.Ask(p);
    }

    protected override string Lacks => base.Lacks ?? mapArt.Pictures.Broken;

    protected override void DrawPicture(PhoneArea area, DrawLayer layer)
    {
        if (area != Window.MapArea || map != null) return;
        var box = Window.MapBox;
        cut = NewLayer(false, layer);
        RenderingServer.CanvasItemSetCustomRect(cut.Id, true, new Rect2(box.X, box.Y, box.W, box.H));
        RenderingServer.CanvasItemSetClip(cut.Id, true);
        // the ground stays while the map moves over it, as on the desktop
        ground = NewLayer(false, cut);
        var picture = WorldMapCanvas.MapGround(mapArt.Pictures);
        var size = picture.Bounds.Size;
        float k = Math.Max(box.W / Math.Max(1, size.X), box.H / Math.Max(1, size.Y));
        RenderingServer.CanvasItemSetTransform(ground.Id, new Transform2D(new Vector2(k, 0), new Vector2(0, k), new Vector2(box.X, box.Y) - picture.Bounds.Position * k));
        NativeWindowCanvas.DrawPicture(ground, picture, Vector2.Zero);
        map = new MapPainter(this, mapArt.Pictures, text, assets, Window.Map, cut);
    }

    protected override void Fill()
    {
        bool first = map == null;
        base.Fill();
        if (map == null) return;
        var d = Window.TakeDirty();
        if (first) d = WorldMapDirty.All;
        if (d == 0) return;
        if ((d & WorldMapDirty.View) != 0) map.Place();
        if ((d & WorldMapDirty.Fields) != 0) map.Fields();
        else if ((d & WorldMapDirty.Marks) != 0) map.Marks();
        if ((d & WorldMapDirty.Flying) != 0) map.Flying();
        else if ((d & WorldMapDirty.View) != 0) map.PlaceFlying();
        // the chosen field has the light the mouse gives one on the desktop
        if ((d & (WorldMapDirty.Fields | WorldMapDirty.Lit)) != 0) map.Lit(Window.Chosen, MapMark.None, false, false);
        if (!Filled) mapArt.Drawn();
    }

    protected override bool Moves => base.Moves || map is { Moves: true };
    protected override void Move(double delta)
    {
        base.Move(delta);
        map?.Move(delta);
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part) => host.SlotLook(part.Binding);

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete && !let)
        {
            let = true;
            map?.Release();
            mapArt?.Closed();
        }
        base._Notification(what);
    }
}
