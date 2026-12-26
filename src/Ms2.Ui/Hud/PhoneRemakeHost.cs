using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The Change Attributes window's phone layout under its controller, which hears from it what it hears from the desktop window
/// (<see cref="RemakeWindowHost"/>).</summary>
public sealed class PhoneRemakeHost : PhoneWindowHost
{
    public readonly PhoneRemakeWindow Window;
    readonly ItemRemakeOptionDialogController controller;

    public PhoneRemakeHost(ItemRemakeOptionDialogController controller, PhoneRemakeWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Translate = Localize;
        window.Tip = binding => controller.GetSlotTooltip(binding) as IReadOnlyDictionary<string, object>;
        window.CloseAsked = () =>
        {
            controller.Close();
            controller.Leave?.Invoke();
        };
        var state = window.State;
        state.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        state.Report = (name, args) => Send(name, args);
        state.SlotMembers = controller.SlotMembers;
        state.Wait = () => controller.Waits;
        state.LockAllowed = controller.LockEnabled;
        controller.Native = window.Seam;
    }

    public override void Release()
    {
        if (controller.Native == Window.Seam) controller.Native = null;
        Window.Closed();
    }
}
