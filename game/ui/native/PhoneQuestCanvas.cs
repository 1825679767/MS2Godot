using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone quest journal's picture: its parts, and the item slots of the goals and rewards as the controller fills them.</summary>
sealed partial class PhoneQuestCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneQuestCanvas";
    readonly QuestWindowState quests;
    readonly BagSlotLook look = new();

    public PhoneQuestCanvas(PhoneQuestHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(QuestCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        quests = host.Window.Quests;
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (part.Binding == null) return null;
        quests.ReadSlot(part.Binding, look);
        return look;
    }
}
