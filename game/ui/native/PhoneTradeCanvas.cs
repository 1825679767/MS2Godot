using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone's trade page as a picture: its parts, the items of both offers and those of the bag in their slots.</summary>
sealed partial class PhoneTradeCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneTradeCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhonePlayerTradeWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();
    readonly List<(string, object)> members = new();

    public PhoneTradeCanvas(PhoneTradeHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(TradeCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (part.Slot < 0) return null;
        if (!Window.OfBag(area, part))
            return part.Binding == null ? null : Window.Trade.ReadSlot(TradeState.Numbered(part.Binding.StartsWith(TradeDialogController.MyBag + ".", StringComparison.Ordinal), part.Slot));
        if (Window.Bag is not { } bag) return null;
        members.Clear();
        look.Read(bag.Controller.BuildSlotMembers(part.Slot, area == Window.Goods, members) ? members : null);
        return look;
    }
}
