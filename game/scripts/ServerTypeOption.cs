using Godot;

namespace Ms2Godot;

/// <summary>
/// Sets the start server type before any scene reads a feature level (autoload): the client's <c>-env:&lt;type&gt;</c> argument
/// (unit_1414b1230.cpp:318-319, FUN_1414b1f10) or the [game] env setting (<see cref="Settings.ServerType"/>). The client's
/// feature manager copies it at startup (featuremanager.cpp:720-725) and the levels stay that type's for the whole session; the
/// server list's type only changes the live type name. Without either the type stays Live.
/// </summary>
public partial class ServerTypeOption : Node
{
    public override void _EnterTree()
    {
        var type = Settings.ServerType;
        if (string.IsNullOrEmpty(type)) return;
        Ms2.Ui.LobbyFeatures.SetStartServerType(type);
        GD.Print("server type " + Ms2.Ui.LobbyFeatures.StartServerType + " (feature levels)");
    }
}
