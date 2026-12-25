using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>Draws the phone friends window.</summary>
sealed partial class PhoneCommunityCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneCommunityCanvas";
    public PhoneCommunityWindow Window { get; }
    public PhoneSet Set { get; }

    public PhoneCommunityCanvas(PhoneCommunityHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(CommunityCanvas.Movie, host, assets, set.Art, set.Ink, image, missing) => (Window, Set, Name) = (host.Window, set, NodeName);
}

/// <summary>Draws the phone form of the small friend window.</summary>
sealed partial class PhoneCommunityQueryCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneCommunityQueryCanvas";
    public PhoneCommunityQueryWindow Window { get; }
    public PhoneSet Set { get; }

    public PhoneCommunityQueryCanvas(PhoneCommunityQueryHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Action<string> missing)
        : base(CommunityQueryCanvas.Movie, host, assets, set.Art, set.Ink, image, missing) => (Window, Set, Name) = (host.Window, set, NodeName);
}
