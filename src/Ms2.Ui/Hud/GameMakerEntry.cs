using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// When the Design Lab's console (<see cref="GameMakerMainDialogController"/>) opens. The Design Lab is our own feature: the
/// retail client has the dialog and no opener. The field enter carries the instance type (RequestFieldEnter), and the room of
/// the GameMaker type (5) opens the console; a field enter that is not known (no packet yet) falls back to the map id.
/// The field unload closes it with every other dialog that is not kept (<see cref="DialogGates.CloseClosable"/>).
/// </summary>
public static class GameMakerEntry
{
    /// <summary>Whether the entry opens the console: a Design Lab room, with the local player made and the console not open yet.
    /// The GMS2 profile never opens it: that game has no Design Lab, and its server does not know the Ugd packets.</summary>
    public static bool Decide(int mapId, int? instanceType, bool hasLocalPlayer, bool open, bool isGms2 = false)
        => !isGms2 && hasLocalPlayer && !open && DesignLabField.IsDesignLab(mapId, instanceType);

    /// <summary>Whether the browse dialog or the script editor opens: only from the open console, never on the GMS2 profile (the
    /// console stays shut there, and its server does not know the Ugd packets).</summary>
    public static bool MayOpenLabDialog(bool consoleOpen, bool isGms2) => consoleOpen && !isGms2;

    /// <summary>Whether a Ugd answer belongs to the browse dialog (the published subs 0x28-0x2D); the rest are the console's.</summary>
    /// <summary>Whether the player's GM grade (the field enter's byte) is a GM's: 50 or more, as the server grades its GM accounts.
    /// Only a GM is offered Hide and Unhide in the browse dialog (the server refuses anyone else).</summary>
    public static bool IsGmGrade(int grade) => grade >= 50;

    public static bool IsBrowseAnswer(short sub) => sub >= Ms2.Net.Packets.UgdSub.Browse && sub <= Ms2.Net.Packets.UgdSub.Hide;
}
