using Ms2.Quest;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone quest journal on the stage of the dialogs. What it reports reaches <see cref="QuestDialogController"/> as the movie's
/// callbacks do, so its rules and its packets are the same ones as with a mouse.
/// </summary>
public sealed class PhoneQuestHost : PhoneWindowHost
{
    public readonly PhoneQuestWindow Window;
    readonly QuestDialogController controller;

    public PhoneQuestHost(QuestDialogController controller, PhoneQuestWindow window)
        : base(controller.Movie, window, QuestWindowHost.StageWidth, QuestWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var quests = window.Quests;
        quests.Opening = host =>
        {
            quests.Factions = host.Model.IsFeatureEnabled(Feature.FameContents);
            var e = Build(host);
            window.Start();
            return e;
        };
        quests.Report = (name, args) => Send(name, args);
        quests.CanTrack = () => Send("CanAdd") is { } can && Ms2.Avm2.Rt.ToBoolean(can);
        quests.LinkAsked = address => QuestWindowHost.Follow(controller, address);
        quests.SlotMembers = controller.SlotMembers;
        quests.Translate = Localize;
        quests.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        quests.GuideAsked = controller.OpenGuide;
        if (controller.Log != null) window.Notes = new QuestNotes(controller.Log);
        window.MostTracked = () => controller.Guide()?.MaxCount ?? MostWithoutGuide;
        window.ItemTooltip = slot => controller.GetSlotTooltip(slot) as IReadOnlyDictionary<string, object>;
        controller.Native = quests;
    }

    /// <summary>What a tracker allows before it exists.</summary>
    static readonly int MostWithoutGuide = new QuestGuideController().MaxCount;

    public override void Release()
    {
        if (controller.Native == Window.Quests) controller.Native = null;
        Window.Closed();
    }
}
