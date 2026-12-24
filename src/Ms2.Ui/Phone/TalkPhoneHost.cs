using Ms2.Ui.Hud;

namespace Ms2.Ui.Phone;

/// <summary>
/// The phone's npc talk on the stage of the dialogs. What it reports reaches <see cref="TalkCinematicController"/> as the movie's
/// callbacks do, so a tap sends what the PC window's button sends.
/// </summary>
public sealed class TalkPhoneHost : PhoneWindowHost
{
    public readonly TalkPhoneWindow Talk;
    readonly TalkCinematicController controller;

    public TalkPhoneHost(TalkCinematicController controller, TalkPhoneWindow window) : base(controller.Movie, window, TalkStage.Width, TalkStage.Height)
    {
        (this.controller, Talk) = (controller, window);
        var stage = window.Stage;
        stage.Opening = Build;
        stage.Report = (name, args) => Send(name, args);
        stage.Translate = Localize;
        stage.Speed = () => controller.FrameSpeed;
        window.Picked = at => controller.ChoiceClicked(at, always: true);
        window.TooltipOf = at => stage.Reward?.Items[at] is { } slot && controller.GetSlotTooltip(slot) is { Count: > 0 } tip ? new Dictionary<string, object>(tip) : null;
        controller.Native = window;
    }

    /// <summary>The talk stays under the dialogs opened beside it: a press on it raises nothing.</summary>
    protected override bool RaisedByPress => false;

    public override void Release()
    {
        if (controller.Native == Talk) controller.Native = null;
    }

    readonly List<(string, object)> members = new();
    /// <summary>Reads how a reward item's slot looks; empty for an item that could not be made.</summary>
    public void ReadItem(string name, BagSlotLook look)
    {
        members.Clear();
        bool there = Host?.Model is { } model && name != null && model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, model, model.ItemSlotSources);
        look.Read(there ? members : null);
    }
}
