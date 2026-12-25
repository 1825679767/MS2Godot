using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone mailbox's picture: its parts, and the item slots of the open letter as the controller fills them.</summary>
sealed partial class PhoneMailCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneMailCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhoneMailWindow Window { get; }
    public PhoneSet Set { get; }
    readonly BagSlotLook look = new();

    public PhoneMailCanvas(PhoneMailHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(MailCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (part.Binding == null) return null;
        Window.Mail.ReadSlot(part.Binding, look);
        return look;
    }
}

/// <summary>The picture of the phone's page to write a letter.</summary>
sealed partial class PhoneMailSendCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneMailSendCanvas";
    public PhoneMailSendWindow Window { get; }
    public PhoneSet Set { get; }

    public PhoneMailSendCanvas(PhoneMailSendHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(MailSendCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part) => null;
}
