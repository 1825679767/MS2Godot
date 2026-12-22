using System;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// Streamer mode for the models of the game's scenes and layers. Every <see cref="UiModel"/> made in game/ goes through
/// <see cref="Model"/>, so a window outside the HUD's own factory (the upper HUD, the message boxes, the tooltips, the front end,
/// the field's movies) follows the setting too, and a player has the same label in all of them.
/// </summary>
public static class StreamerView
{
    /// <summary>The player labels of the session.</summary>
    public static readonly StreamerNames Names = new();

    static readonly Func<bool> mode = static () => Settings.StreamerMode;

    /// <summary>Gives the model the setting and the session's labels.</summary>
    public static UiModel Model(UiModel model)
    {
        model.StreamerMode = mode;
        model.StreamerNames = Names;
        return model;
    }

    /// <summary>The text to draw for a player's name outside a movie's model.</summary>
    public static string ShownName(string name) =>
        Names.Label(name, name == Ms2Godot.Net.LiveSession.Instance?.Me.User?.Name, Settings.StreamerMode);

    /// <summary>The own character's name as drawn ($MyPCName, the own speaker of a talk): null without one.</summary>
    public static string ShownOwnName(string name) => name == null ? null : Names.Label(name, true, Settings.StreamerMode);
}
