using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The enchant window's phone layout under its controller, which hears from it what it hears from the desktop window
/// (<see cref="EnchantWindowHost"/>).</summary>
public sealed class PhoneEnchantHost : PhoneWindowHost
{
    public readonly PhoneEnchantWindow Window;
    readonly ItemEnchantDialogController controller;

    public PhoneEnchantHost(ItemEnchantDialogController controller, PhoneEnchantWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Translate = Localize;
        window.Tip = binding => controller.GetSlotTooltip(binding) as IReadOnlyDictionary<string, object>;
        window.CloseAsked = controller.Close;
        var state = window.State;
        state.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        state.Report = (name, args) => Send(name, args);
        state.SlotMembers = controller.SlotMembers;
        state.Wait = () => controller.Book?.Waits ?? Items.EnchantWait.None;
        state.WaitEnded = controller.WaitEnded;
        controller.Native = window.Seam;
    }

    public override void Release()
    {
        if (controller.Native == Window.Seam) controller.Native = null;
        Window.Closed();
    }
}
