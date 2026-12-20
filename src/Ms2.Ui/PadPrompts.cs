using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>
/// The button art a game pad prompt draws. The client picks the icon set (export_icon_key_xbox_* or export_icon_key_dual_*) from the pad
/// it found (MS2InputService::GetPadKindName, <see cref="PadKinds.KindName"/>); <see cref="PadPromptStyle"/> lets the player pick the set
/// instead. The style changes only the art: the buttons that are read, the default key rows and the quick slot behaviour follow the pad.
/// A set draws the same names as the other (dup..rsdown, start, back, and the eight analog-axis names x1h0..x2v1 that neither set exports),
/// so only the four face buttons need a translation, because the icon names are letters whose button differs per set: the Xbox
/// a / b / x / y are the south / east / west / north buttons, the PlayStation set's b / x / a / y are its Cross / Circle / Square / Triangle
/// (the south / east / west / north buttons, <see cref="GamePadKeys"/>).
/// </summary>
public static class PadPrompts
{
    /// <summary>The icon layout name (the "xbox" / "dual" part of the icon names) a prompt draws for the pad of <paramref name="padKind"/>.</summary>
    public static string Layout(PadPromptStyle style, int padKind) => style switch
    {
        PadPromptStyle.Xbox => "xbox",
        PadPromptStyle.PlayStation => "dual",
        _ => PadKinds.KindName(padKind),
    };

    /// <summary>
    /// The pad kind the prompts around the screen follow (the HUD slot captions, the guide's device sheet): the pad's own kind with
    /// <see cref="PadPromptStyle.Auto"/> and while no pad is connected (<see cref="PadKinds.None"/> stays none, so a keyboard player
    /// keeps the keyboard sheet), else the kind of the chosen set.
    /// </summary>
    public static int Effective(PadPromptStyle style, int padKind)
    {
        if (padKind == PadKinds.None) return PadKinds.None;
        return style switch
        {
            PadPromptStyle.Xbox => PadKinds.XInput,
            PadPromptStyle.PlayStation => PadKinds.Dual,
            _ => padKind,
        };
    }

    /// <summary>The SDL face button (Godot JoyButton 0 south, 1 east, 2 west, 3 north) icon <paramref name="name"/> draws in <paramref name="layout"/>; -1 for a name that is no face button.</summary>
    public static int FaceButtonOfIcon(string layout, string name) => (layout, name) switch
    {
        ("xbox", "a") => 0, ("xbox", "b") => 1, ("xbox", "x") => 2, ("xbox", "y") => 3,
        ("dual", "b") => 0, ("dual", "x") => 1, ("dual", "a") => 2, ("dual", "y") => 3,
        _ => -1,
    };

    /// <summary>The name of the face button <paramref name="button"/> (0..3) icon in <paramref name="layout"/>; null for another button.</summary>
    public static string FaceIconOfButton(string layout, int button) => (layout, button) switch
    {
        ("xbox", 0) => "a", ("xbox", 1) => "b", ("xbox", 2) => "x", ("xbox", 3) => "y",
        ("dual", 0) => "b", ("dual", 1) => "x", ("dual", 2) => "a", ("dual", 3) => "y",
        _ => null,
    };

    /// <summary>
    /// The icon name of the pad key whose key table name is <paramref name="name"/>, read for a pad of layout <paramref name="padLayout"/>,
    /// drawn in layout <paramref name="layout"/>: a face button keeps its button (the south one is the Xbox "a" and the PlayStation "b"),
    /// every other name is the same in both sets. No allocation.
    /// </summary>
    public static string IconName(string padLayout, string layout, string name)
    {
        if (padLayout == layout) return name;
        int button = FaceButtonOfIcon(padLayout, name);
        return button < 0 ? name : FaceIconOfButton(layout, button) ?? name;
    }
}
