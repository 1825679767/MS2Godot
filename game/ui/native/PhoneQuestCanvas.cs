using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone quest journal's picture: its parts, and the item slots of the goals and rewards as the controller fills them.</summary>
sealed partial class PhoneQuestCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneQuestCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneQuestWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();

    public PhoneQuestCanvas(PhoneQuestHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(QuestCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (part.Binding == null) return null;
        Window.Quests.ReadSlot(part.Binding, look);
        return look;
    }
}
