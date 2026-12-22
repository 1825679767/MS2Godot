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
        if (!enabled) return Drawn(name, NameKind.Player);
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
        if (!enabled) return Drawn(name, NameKind.Group);
        if (groupLabels.TryGetValue(name, out string label)) return label;
        label = $"{StreamerMode.HiddenClubLabel} {groupLabels.Count + 1}";
        groupLabels[name] = label;
        groups[label] = name;
        return label;
    }

    /// <summary>The text to draw for a guild's name: the name with the mode off, else the neutral word.</summary>
    public string GuildLabel(string name, bool enabled)
    {
        if (!enabled && !string.IsNullOrEmpty(name)) Drawn(name, NameKind.Guild);
        return StreamerMode.GuildName(name, enabled);
    }

    /// <summary>What a drawn name belongs to.</summary>
    public enum NameKind : byte { Player, Group, Guild }

    const int DrawnCount = 16;
    readonly (string Name, NameKind Kind)[] drawn = new (string, NameKind)[DrawnCount];
    int drawnAt;

    // The names last given out unhidden. A fixed ring: the mode is off nearly always, and then this must cost nothing.
    string Drawn(string name, NameKind kind)
    {
        ref var last = ref drawn[(drawnAt + DrawnCount - 1) % DrawnCount];
        if (last.Kind == kind && last.Name == name) return name;
        drawn[drawnAt] = (name, kind);
        drawnAt = (drawnAt + 1) % DrawnCount;
        return name;
    }

    /// <summary>The names last drawn unhidden that <paramref name="text"/> holds, the longest first: null for none. For a finished
    /// line whose maker asked for its names just before, so that it can still be hidden when the mode goes on.</summary>
    public List<(string Name, NameKind Kind)> DrawnIn(string text)
    {
        List<(string Name, NameKind Kind)> found = null;
        foreach (var d in drawn)
            if (d.Name != null && text.Contains(d.Name, StringComparison.Ordinal) && found?.Contains(d) != true)
                (found ??= new()).Add(d);
        found?.Sort(static (a, b) => b.Name.Length - a.Name.Length);
        return found;
    }

    /// <summary><paramref name="text"/> with the given names replaced, outside its html tags: a link keeps what it sends.</summary>
    public static string Hide(string text, List<(string Name, NameKind Kind)> found, Func<string, NameKind, string> label)
    {
        var sb = new System.Text.StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length;)
        {
            if (text[i] == '<' && text.IndexOf('>', i) is var end and > 0)
            {
                sb.Append(text, i, end + 1 - i);
                i = end + 1;
                continue;
            }
            int hit = -1;
            for (int n = 0; n < found.Count && hit < 0; n++)
                if (string.CompareOrdinal(text, i, found[n].Name, 0, found[n].Name.Length) == 0) hit = n;
            if (hit < 0) { sb.Append(text[i++]); continue; }
            sb.Append(label(found[hit].Name, found[hit].Kind));
            i += found[hit].Name.Length;
        }
        return sb.ToString();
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
