using System.Globalization;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone shop's picture: its parts, the goods and the bag's items in their slots, and the capsule shop's character.</summary>
sealed partial class PhoneShopCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneShopCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneShopWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();
    readonly List<(string, object)> members = new();
    readonly Func<string, Texture2D> image;
    readonly string owner;
    string figure;
    PhoneRect figureOf;

    public PhoneShopCanvas(PhoneShopHost host, string owner, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(ShopCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set, this.image, this.owner) = (host.Window, set, image, owner);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (area == Window.Popup || part.Slot < 0) return null;
        if (area == Window.Doll) return part.Slot < Window.Shop.Worn.Count ? Window.Shop.Worn[part.Slot].Look : null;
        if (part.Binding == PhoneShopWindow.EquippedKey)
        {
            members.Clear();
            look.Read(Window.WornMembers(members) ? members : null);
        }
        else if (Window.Selling)
        {
            if (Window.Bag is not { } bag) return null;
            members.Clear();
            look.Read(bag.Controller.BuildSlotMembers(part.Slot, area == Window.Goods, members) ? members : null);
        }
        else if (part.Slot < Window.Shop.Rows.Count) look.Read(Window.Shop.Rows[part.Slot].Members);
        else return null;
        return look;
    }

    protected override void DrawPicture(PhoneArea area, DrawLayer layer)
    {
        if (area != Window.Doll || area == null || Window.Figure is not { Empty: false } f) return;
        if (figure == null || figureOf != f) (figure, figureOf) = (string.Create(CultureInfo.InvariantCulture, $"img://{owner}:avatar/{f.W}/{f.H}"), f);
        if (image(figure) is not { } tex) return;
        layer.Pages.Add(tex);
        RenderingServer.CanvasItemAddTextureRect(layer.Id, new Rect2(f.X, f.Y, f.W, f.H), tex.GetRid());
    }
}
