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
}
