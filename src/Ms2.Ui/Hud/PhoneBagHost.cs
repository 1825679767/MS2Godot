using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone bag on the stage of the dialogs. Its player holds the search text field, which keeps the runtime's editing and input
/// method; the window draws the text while nobody types. What the window reports reaches <see cref="InventoryController"/> as the
/// movie's callbacks do, so the bag's rules and its packets are the same ones.
/// </summary>
public sealed class PhoneBagHost : PhoneWindowHost
{
    public readonly PhoneBagWindow Window;
    public AsTextField Search { get; private set; }
    readonly InventoryController controller;

    public PhoneBagHost(InventoryController controller, PhoneBagWindow window)
        : base(controller.Movie, window, BagWindowHost.StageWidth, BagWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Opening = Build;
        window.Report = (name, args) => Send(name, args);
        window.TabSelected = controller.SelectTabButton;
        window.SlotMembers = (slot, list) => controller.BuildSlotMembers(slot, true, list);
        window.ItemAt = controller.ShownUidAt;
        window.Translate = Localize;
        window.CloseAsked = () => Send("onCloseDialog");
        window.SearchFocus = Focus;
        window.WindowFocus = on => Player.SetFocus(on ? Entity : null, null);
        window.SearchTextSet = text => { if (Search != null && Search.text != text) Search.text = text; };
        controller.Native = window;
    }

    void Focus(bool on)
    {
        if (on) Search.visible = true;
        Player.SetFocus(on ? Search : null, null);
    }

    protected override void Built(AsMovieClip e)
    {
        var f = Search = Make<AsTextField>("flash.text.TextField");
        f.name = "m_inputSearch";
        f.type = "input";
        f.maxChars = BagWindow.SearchMaxChars;
        var format = Make<AsTextFormat>("flash.text.TextFormat");
        format.font = "$Font_SD_Neo_1"; format.size = Window.SearchTextSize; format.color = PhoneKit.White; format.align = "left";
        f.defaultTextFormat = format;
        f.visible = false;
        e.addChild(f);
        Listen(f, "change", _ => { Window.SearchChanged(f.text); controller.OnSearchTextChanged(); });
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => { f.visible = false; Window.SearchFocusChanged(false); });
        Window.Start();
    }

    /// <summary>The field's text has the window's size in pixels, whatever the stage's scale is.</summary>
    protected override void Placed(double x, double y, double scale)
    {
        if (Search == null) return;
        const double Margin = 2;   // of a text field around its text
        var box = Window.SearchTextBox;
        double line = Window.SearchTextSize * 1.25;
        Search.scaleX = Search.scaleY = 1 / scale;
        Search.x = (box.X - Margin - x) / scale;
        Search.y = (box.Y + (box.H - line) / 2 - Margin - y) / scale;
        Search.width = box.W / scale;
        Search.height = (line + 2 * Margin) / scale;
    }

    protected override long ItemIn(string binding) => controller.FindSlotItem(binding)?.Uid ?? 0;

    /// <summary>Without the window the controller is as after its movie's unload: what it still sends the released host does nothing.</summary>
    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
        Window.Closed();
    }
}
