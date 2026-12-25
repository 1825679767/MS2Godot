using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The picture of the phone's party search.</summary>
sealed partial class PhonePartySearchCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhonePartySearchCanvas";
    /// <summary>What it draws, and the pictures and letters it draws it with (for the scripted runs and the picture check).</summary>
    public PhonePartySearchWindow Window { get; }
    public PhoneSet Set { get; }

    public PhonePartySearchCanvas(PhonePartySearchHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(PartySearchCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part) => null;
}

/// <summary>The picture of the phone's page to make a party search's listing in.</summary>
sealed partial class PhonePartyRegisterCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhonePartyRegisterCanvas";
    public PhonePartyRegisterWindow Window { get; }
    public PhoneSet Set { get; }

    public PhonePartyRegisterCanvas(PhonePartyRegisterHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(PartyRegisterCanvas.Movie, host, assets, set.Art, set.Ink, image, missing)
    {
        (Window, Set) = (host.Window, set);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part) => null;
}
