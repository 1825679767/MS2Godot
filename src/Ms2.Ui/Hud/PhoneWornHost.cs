using Ms2.Ui.Items;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The stage side of the character's half of the phone bag: <see cref="MyInfoController"/> runs as with its own window, on a stage
/// that shows nothing and takes no taps; what it says to the window goes to <see cref="PhoneWorn"/>.
/// </summary>
public sealed class PhoneWornHost : NativeWindowHost
{
    sealed class Nothing : INativeWindow
    {
        public bool Pressing => false;
        public bool Counting => false;
        public void Advance(double dt) { }
        public void Wake() { }
        public void MouseMove(double x, double y) { }
        public void MouseGone() { }
        public void MouseDown(double x, double y) { }
        public void MouseUp(double x, double y, bool shift) { }
        public void RightDown(double x, double y) { }
        public void RightUp(double x, double y) { }
        public bool Wheel(double x, double y, int notches) => false;
        public void PressedOutside() { }
    }

    public readonly PhoneWorn Worn;
    readonly MyInfoController controller;

    public PhoneWornHost(MyInfoController controller, PhoneWorn worn)
        : base(controller.Movie, new Nothing(), CharacterWindowHost.StageWidth, CharacterWindowHost.StageHeight)
    {
        (this.controller, Worn) = (controller, worn);
        worn.Opening = Build;
        worn.Report = (name, args) => Send(name, args);
        worn.SlotMembers = controller.SlotMembers;
        worn.ItemAt = controller.ItemIn;
        worn.Item = controller.ShownItem;
        worn.Tooltip = controller.GetSlotTooltip;
        worn.Translate = Localize;
        worn.CloseAsked = () => Send("onCloseDialog");
        worn.GuideAsked = controller.OpenGuide;
        worn.ClosetAsked = controller.OpenCloset;
        controller.Native = worn;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => default;
    protected override WindowLook? Finds(double x, double y) => null;

    public override void Release()
    {
        if (controller.Native == Worn) controller.Native = null;
    }
}
