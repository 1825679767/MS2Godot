using Ms2.Formats.Options;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>The window of the settings profiles, opened from the options' Backup section.</summary>
sealed class SettingsProfilesWindow : IProfilesHost
{
    public const string NodeName = "SettingsProfilesLayer";
    GraphicOptionPage.DisplayState? before;

    public static OwnWindow Open() => OwnWindow.Open(NodeName, new ProfilesView(new SettingsProfilesWindow()));

    public List<SettingsProfile> List() => SettingsBackupHost.Profiles.List();
    public string Refusal(string name) => SettingsBackupHost.Profiles.Refusal(name);
    public bool HasKeys => SettingsBackupHost.HasKeys;
    public void Save(string name, bool keys) => SettingsBackupHost.SaveProfile(name, keys);
    public void Remove(string name) => SettingsBackupHost.Profiles.Remove(name);

    public (string Waits, bool Display) Load(SettingsProfile profile)
    {
        var result = SettingsBackupHost.LoadProfile(profile);
        before = result.DisplayBefore;
        return (SettingsWaits.Text(result.Waits), before != null);
    }

    public void EndDisplay(bool keep)
    {
        if (!keep && before is { } was) SettingsBackupHost.RevertDisplay(was);
        before = null;
    }
}
