using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The picture of the phone's black market: its parts, and the goods and the bag's items in their slots.</summary>
sealed partial class PhoneMarketCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneMarketCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneMarketWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();
    readonly List<(string, object)> members = new();

    public PhoneMarketCanvas(PhoneMarketHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(BlackMarketCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (area == Window.Popup || part.Slot < 0) return null;
        members.Clear();
        if (part.Binding == PhoneTradeWindow.EquippedKey) look.Read(Window.WornMembers(members) ? members : null);
        else if (part.Binding == PhoneMarketWindow.SaleKey) look.Read(Window.State.Sale?.Slot);
        else if (Window.Selling)
        {
            if (Window.Bag is not { } bag) return null;
            look.Read(bag.Controller.BuildSlotMembers(part.Slot, true, members) ? members : null);
        }
        else if (Window.State.GoodsAt(part.Slot) is { } goods) look.Read(goods.Slot);
        else return null;
        return look;
    }
}
