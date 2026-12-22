using System;
using System.Collections.Generic;
using Ms2.Formats.Options;

namespace Ms2.Ui;

/// <summary>
/// The player names the windows show in streamer mode, and the way back. The guild, club, group chat and community movies use a row's
/// drawn name as its key: they keep their rows by it and send it back with the member's action (uiguilddialog.cpp:811-910,
/// uigroupmessenger.cpp:981). One label for everybody would merge the rows and lose the player, so each player gets a label of
/// their own ("Player 1", "Player 2", in the order first shown) and <see cref="Real"/> gives the name behind a label the movie sends.
/// The labels are the same in every window of a <see cref="UiModel"/> and stay for the session.
/// </summary>
public sealed class StreamerNames
{
    readonly Dictionary<string, string> labels = new(StringComparer.Ordinal), names = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> groupLabels = new(StringComparer.Ordinal), groups = new(StringComparer.Ordinal);
    string self;

    /// <summary>The text to draw for a player: the name with the mode off, else their label ("" for no name).</summary>
    public string Label(string name, bool isSelf, bool enabled)
    {
        if (string.IsNullOrEmpty(name)) return "";
        if (!enabled) return name;
        if (isSelf)
        {
            self = name;
            return StreamerMode.NeutralSelfLabel;
        }
        if (labels.TryGetValue(name, out string label)) return label;
        label = StreamerMode.LobbyCharacterName(name, labels.Count, true);
        labels[name] = label;
        names[label] = name;
        return label;
    }

    /// <summary>The name behind a text a movie sent back. A text that is no label is the name itself: the mode is off, or was
    /// when the row was drawn. The numbered labels hold a space, which no character name has, so they are known in both modes;
    /// the own label could be a name and counts only with the mode on. Never for a name the user typed.</summary>
    public string Real(string shown, bool enabled)
    {
        if (shown == null) return "";
        if (names.TryGetValue(shown, out string name)) return name;
        return enabled && self != null && shown == StreamerMode.NeutralSelfLabel ? self : shown;
    }

    /// <summary>The name behind a text of a field the user can type in: only the numbered labels count, "You" may be a player's name.</summary>
    public string RealTyped(string text) => text == null ? "" : names.TryGetValue(text, out string name) ? name : text;

    /// <summary>The text to draw for a club's or a group chat's name: the name with the mode off, else its own "Club N", for the
    /// same reason as a player's (the group chat bar sends the name back, uigroupmessengerbrowser.cpp:1578).</summary>
    public string GroupLabel(string name, bool enabled)
    {
        if (string.IsNullOrEmpty(name)) return "";
        if (!enabled) return name;
        if (groupLabels.TryGetValue(name, out string label)) return label;
        label = $"{StreamerMode.HiddenClubLabel} {groupLabels.Count + 1}";
        groupLabels[name] = label;
        groups[label] = name;
        return label;
    }

    /// <summary>The real target of a "/whisper Player 1 text" or "/club Club 1 text" line: <paramref name="target"/> is the line after
    /// the command. A label is two words, so it is looked for before the line is cut at spaces. False when it starts with no label.</summary>
    public bool TryTarget(string target, bool group, out string label, out string name)
    {
        label = name = "";
        int space = target?.IndexOf(' ') ?? -1;
        if (space <= 0) return false;
        int end = target.IndexOf(' ', space + 1);
        label = end < 0 ? target : target.Substring(0, end);
        return (group ? groups : names).TryGetValue(label, out name);
    }

    /// <summary>The club's or group chat's name behind a text a movie sent back. Only with the mode on: a chat's name is free text and
    /// may itself be "Club 1", so with the mode off, where the windows draw the names, the text is the name.</summary>
    public string RealGroup(string shown, bool enabled) =>
        shown == null ? "" : enabled && groups.TryGetValue(shown, out string name) ? name : shown;
}
