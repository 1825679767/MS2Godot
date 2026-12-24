using System.Globalization;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Shop;

// the capsule shop's character: what it wears, its poses, and the buttons that dress it
public sealed partial class PhoneShopWindow
{
    /// <summary>Where the character stands, in pixels; empty without one.</summary>
    public PhoneRect Figure { get; private set; }

    void BuildDoll()
    {
        int g = M.Gap;
        var c = ContentOf(Doll);
        var list = Doll.List;
        list.Clear();
        list.Bar = default;
        list.View = default;
        list.Content = 0;
        Figure = default;
        string wait = Shop.Enabled ? null : Own("wait");
        if (!Shop.FigureShown) { list.Sized(); return; }
        var cells = new List<PhoneKit.Cell>
        {
            new("take all off", T("$s_shop_gacha_btn_unequip_all"), Shop.UnequipAll, wait),
            new("own things", T("$s_shop_gacha_btn_myequip"), Shop.ShowMyEquip, wait),
        };
        if (Shop.MainItemsShown) cells.Add(new("main items", T("$s_shop_gacha_btn_show_mainitems"), Shop.ShowMainItems, wait));
        Kit.ButtonRow(Doll.Parts, "dress", FootOf(Doll), cells, M.Small);
        int bottom = FootTop - g;
        if (Shop.PosesShown)
        {
            var poses = new List<PhoneKit.Cell>();
            for (int i = 0; i < ShopLayout.PoseCount; i++)
            {
                int n = i;
                string icon = PosePicture + (i + 1).ToString(CultureInfo.InvariantCulture);
                bool drawn = Kit.Font.Shape(icon) > 0;
                poses.Add(new("pose " + i, drawn ? null : Shown(i + 1), () => Shop.PickPose(n), Icon: drawn ? icon : null, Look: Shop.SelectedPose == i ? PhoneLook.CellOn : PhoneLook.Grey));
            }
            bottom -= M.Button;
            Kit.ButtonRow(Doll.Parts, "poses", new PhoneRect(c.X, bottom, c.W, M.Button), poses, M.S(40), M.S(84));
            bottom -= g;
        }
        // the things tried on stand in a column beside the character: a tap takes one off
        int slot = Math.Max(M.S(132), M.Tap), pitch = slot + g, high = bottom - c.Y;
        var view = new PhoneRect(c.Right - slot, c.Y, slot, Math.Max(1, (high + g) / pitch) * pitch - g);
        list.View = view;
        list.Row = pitch;
        list.Rim = M.Rim;
        for (int i = 0; i < Shop.Worn.Count; i++)
        {
            int n = i;
            long worn = Shop.Worn[i].Slot;
            var p = Kit.SlotAt("worn " + i, i, new PhoneRect(0, i * pitch, slot, slot), () => { if (Shop.Enabled) Shop.Unequip(n); });
            p.Binding = WornKey + i.ToString(CultureInfo.InvariantCulture);
            p.Key = "worn " + worn;
            list.Parts.Add(p);
        }
        list.Content = Math.Max(0, Shop.Worn.Count * pitch - g);
        list.Sized();
        if (list.Content > view.H) list.Bar = new PhoneRect(Doll.Box.Right - M.S(11), view.Y, M.S(6), view.H);
        Figure = new PhoneRect(c.X, c.Y, c.W - slot - g, high);
        Doll.Parts.Add(new PhonePart { Name = "figure", Kind = PhoneKind.Field, Look = PhoneLook.None, Box = Figure, Slide = Turn });
    }

    // the character is turned by a finger as by the mouse's left button

    bool turning;
    double turnedFrom;

    void Turn(double at)
    {
        double x = at * Figure.W;
        if (!turning)
        {
            (turning, turnedFrom) = (true, x);
            Shop.Report?.Invoke("OnAvatarMouseDown", new object[] { 0 });
            return;
        }
        Shop.Report?.Invoke("OnAvatarMouseMove", new object[] { 0, x - turnedFrom, 0.0 });
    }

    void TurnEnded()
    {
        if (!turning || Pressing) return;
        turning = false;
        Shop.Report?.Invoke("OnAvatarMouseUp", []);
    }
}
