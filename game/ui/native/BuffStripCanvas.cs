using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The player's own buffs and debuffs, drawn from <see cref="BuffStrip"/>: per icon four canvas items (its place, the picture, the
/// used time with the border, the two texts), so a second that passes draws one text or one ring again and an icon that slides or
/// fades draws nothing again. The layout, the pictures and the text formats come from the player's own movie files.
/// </summary>
public sealed partial class BuffStripCanvas : NativeWindowCanvas
{
    public const string Movie = "component_v1";

    const string Icon = "export_additional_effect", Cooldown = "m_cooldown", Slot = "m_icon1", Ring = "export_slot_cooltime_bg";
    const string CooldownPath = Icon + "/" + Cooldown, SlotPath = CooldownPath + "/" + Slot, BorderPath = CooldownPath + "/buffBorder";
    const string TimeField = "m_textField", CountField = "m_textCountField";
    static readonly StringName NodeName = "BuffStripCanvas";

    sealed class Look
    {
        public DrawLayer Root, Picture, Front, Texts;
        public bool Shown;
    }

    sealed class Row
    {
        public BuffIconRow Icons;
        public DrawLayer Layer;
        public readonly List<Look> Looks = new();
    }

    readonly BuffStrip strip;
    readonly Transform2D[] appear = new Transform2D[BuffIcon.RingFirst];
    Transform2D cooldown;
    Color shade;
    Row buffs, debuffs;
    NativePicture blank, ring, red, yellow;
    PictureText time, count;

    public BuffStripCanvas(BuffStrip strip, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, strip, assets, art, image, missing)
    {
        this.strip = strip;
        Name = NodeName;
    }

    /// <summary>The pictures of an icon, flattened before the first one is drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Get(Icon, 0);
        pics.Get(SlotPath, 0);
        RingOf(pics);
        Border(pics, "red");
        Border(pics, "yellow");
    }

    /// <summary>The font of an icon's texts, null when the player's files name none.</summary>
    public static string FontOf(NativePictures pics)
    {
        foreach (var t in pics.Get(Icon, 0).Texts) if (t.Name == TimeField) return t.Style.FontClass;
        return null;
    }

    /// <summary>The half disc over the used time. The cooldown clip only lends it its colour: it turns two of them behind masks.</summary>
    static NativePicture RingOf(NativePictures pics)
    {
        var half = pics.Get(Ring, 0);
        if (half.Quads.Count == 0 || pics.ColorOf(CooldownPath, Ring) == null) pics.Fail("no disc in " + CooldownPath);
        return half;
    }

    static NativePicture Border(NativePictures pics, string label) => pics.Get(BorderPath, pics.FrameOf(BorderPath, label));

    protected override void Make()
    {
        cooldown = pics.TransformAt(Icon, Cooldown, 0) ?? Transform2D.Identity;
        for (int i = 0; i < appear.Length; i++) appear[i] = cooldown * (pics.TransformAt(CooldownPath, Slot, i) ?? Transform2D.Identity);
        (blank, ring, red, yellow) = (pics.Get(SlotPath, 0), RingOf(pics), Border(pics, "red"), Border(pics, "yellow"));
        shade = pics.ColorOf(CooldownPath, Ring) ?? Colors.White;
        foreach (var t in pics.Get(Icon, 0).Texts)
            if (t.Name == TimeField) time = t;
            else if (t.Name == CountField) count = t;
        buffs = new Row { Icons = strip.Buffs, Layer = NewLayer() };
        debuffs = new Row { Icons = strip.Debuffs, Layer = NewLayer() };
    }

    protected override void Fill()
    {
        Fill(buffs);
        Fill(debuffs);
        strip.Drawn();
    }

    void Fill(Row row)
    {
        var icons = row.Icons;
        if (icons.TakeMoved()) RenderingServer.CanvasItemSetTransform(row.Layer.Id, new Transform2D(0, new Vector2(icons.X, icons.Y)));
        for (int i = 0; i < icons.Count; i++)
        {
            var mark = icons.Take(i);
            if (mark == BuffIconMark.None) continue;
            if (i == row.Looks.Count) row.Looks.Add(NewLook(row));
            var look = row.Looks[i];
            if (icons[i] is { } icon) Draw(look, icon, mark);
            else if (look.Shown) Hide(look);
        }
    }

    Look NewLook(Row row)
    {
        var root = NewLayer(row.Layer);
        var look = new Look { Root = root, Picture = NewLayer(root), Front = NewLayer(root), Texts = NewLayer(root), Shown = true };
        RenderingServer.CanvasItemSetTransform(look.Front.Id, cooldown);
        return look;
    }

    /// <summary>A free slot keeps its items for the next icon, without the textures of the last one.</summary>
    static void Hide(Look look)
    {
        look.Shown = false;
        RenderingServer.CanvasItemSetVisible(look.Root.Id, false);
        look.Picture.Clear();
        look.Front.Clear();
        look.Texts.Clear();
    }

    void Draw(Look look, BuffIcon icon, BuffIconMark mark)
    {
        if ((mark & BuffIconMark.Place) != 0)
        {
            var root = look.Root.Id;
            RenderingServer.CanvasItemSetTransform(root, new Transform2D(0, new Vector2(icon.X, icon.Y)));
            RenderingServer.CanvasItemSetModulate(root, new Color(1, 1, 1, (float)icon.Alpha));
            RenderingServer.CanvasItemSetDrawIndex(root, icon.Order);
            RenderingServer.CanvasItemSetVisible(root, icon.Visible);
            look.Shown = true;
        }
        if ((mark & BuffIconMark.Appear) != 0)
            RenderingServer.CanvasItemSetTransform(look.Picture.Id, appear[Math.Min(icon.Frame, appear.Length) - 1]);
        if ((mark & BuffIconMark.Picture) != 0) DrawPicture(look.Picture, icon.Picture);
        if ((mark & BuffIconMark.Ring) != 0) DrawFront(look.Front, icon);
        if ((mark & BuffIconMark.Texts) != 0)
        {
            look.Texts.Clear();
            if (time != null) DrawText(look.Texts, time, icon.Text, Vector2.Zero);
            if (count != null) DrawText(look.Texts, count, icon.Count, Vector2.Zero);
        }
    }

    void DrawPicture(DrawLayer l, string path)
    {
        l.Clear();
        DrawPicture(l, blank, Vector2.Zero);
        if (image(path) is not { } picture) return;
        l.Pages.Add(picture);
        RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(Vector2.Zero, picture.GetSize()), picture.GetRid());
    }

    void DrawFront(DrawLayer l, BuffIcon icon)
    {
        l.Clear();
        if (icon.Frame < BuffIcon.RingFirst) return;
        if (icon.UsedDegrees > 0 && ring.Quads.Count > 0)
        {
            var half = ring.Quads[0];
            half.Mul *= shade;
            DrawDisc(l, half, Vector2.Zero, 0, Mathf.DegToRad(icon.UsedDegrees));
        }
        var border = icon.Border switch { BuffBorder.Red => red, BuffBorder.Yellow => yellow, _ => null };
        if (border != null) DrawPicture(l, border, Vector2.Zero);
    }
}
