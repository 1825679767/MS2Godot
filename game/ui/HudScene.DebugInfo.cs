using Godot;
using Ms2.Ui;
using Ms2.Ui.DebugInfo;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The tester's bug-report text: <c>/debuginfo</c> in the chat and the F12 key both run <see cref="CopyDebugInfo"/>, which reads the
/// game's state once, builds the text (<see cref="DebugInfoText"/>), puts it on the clipboard and shows a notice. Nothing runs per frame;
/// the log lines come from <see cref="DebugLogTail"/>'s ring.
/// </summary>
public partial class HudScene
{
    /// <summary>The key that copies the text: key id 0x56 (F12, NiInputKeyboard KEY_F12), which the default key table (DefaultKey.xml) binds to no action.</summary>
    const int DebugInfoKeyId = 0x56;

    /// <summary>The text copied, for checks; empty before the first copy.</summary>
    internal string LastDebugInfo { get; private set; } = "";

    /// <summary>F12 copies the text unless the player bound the key to an action.</summary>
    bool DebugInfoKey(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.F12 }) return false;
        if (hudModel?.Keys is { } keys && keys.TryGetBinding(DebugInfoKeyId, out var bound) && bound.Type != 0) return false;
        CopyDebugInfo();
        return true;
    }

    /// <summary>Builds the bug-report text, copies it and shows the notice. The one method behind the chat command and the key.</summary>
    internal void CopyDebugInfo()
    {
        string text;
        try { text = DebugInfoText.Build(GatherDebugInfo(out var secrets, out var servers), secrets, servers); }
        catch (System.Exception ex)
        {
            GD.PushWarning("debug info: " + ex.Message);
            SystemText?.ShowMessage("Could not collect the debug info", SystemTextController.Warning, 0);
            return;
        }
        LastDebugInfo = text;
        DisplayServer.ClipboardSet(text);
        SystemText?.ShowMessage("Debug info copied to the clipboard. Paste it into the bug report.", SystemTextController.Info, 0);
    }

    DebugInfoReport GatherDebugInfo(out System.Collections.Generic.IEnumerable<string> secrets, out System.Collections.Generic.IEnumerable<string> servers)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var (commit, dirty) = DebugInfoText.SplitBuildVersion(
            typeof(HudScene).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false) is [System.Reflection.AssemblyInformationalVersionAttribute v, ..] ? v.InformationalVersion : null);
        var window = GetWindow();
        string locale = "";
        try { locale = LobbyFeatures.LocaleOf(assets.Packs); } catch (System.Exception ex) { GD.PushWarning("debug info data set: " + ex.Message); }
        string patch = ReadPatchVersion();
        var r = new DebugInfoReport
        {
            Commit = commit, Dirty = dirty,
            Engine = (string)Engine.GetVersionInfo()["string"],
            Os = OS.GetName() + " " + OS.GetVersionAlias(),
            Renderer = $"{RenderingServer.GetVideoAdapterName()} ({RenderingServer.GetCurrentRenderingMethod()}, {RenderingServer.GetCurrentRenderingDriverName()})",
            WindowWidth = window.Size.X, WindowHeight = window.Size.Y,
            DataSet = DebugInfoText.DataSetName(locale, patch != null),
            PatchVersion = patch,
            Profile = live == null ? null : live.GameProfile.IsGms2 ? "GMS2" : "KMS",
            Fps = (float)Engine.GetFramesPerSecond(),
            Log = DebugLogTail.Lines(),
            VerboseLog = Ms2Godot.Net.LiveSession.LogPackets || Ms2Godot.Net.LiveSession.LiveCheck,
        };
        if (player != null && IsInstanceValid(player) && GetTree().GetFirstNodeInGroup(Field.Group) is Field f)
        {
            var p = player.GlobalPosition;   // Godot axes; the game's are (x, -z, y)
            r.InField = true;
            r.MapId = XblockFieldId();
            r.MapName = MapName();
            r.Channel = LiveChannel();
            r.X = p.X; r.Y = -p.Z; r.Z = p.Y;
            r.FacingDeg = player.FacingRotZ;
            r.CameraYawDeg = Mathf.RadToDeg(f.CameraYaw);
            r.CameraPitchDeg = Mathf.RadToDeg(f.CameraPitch);
            r.CameraDistance = f.CameraDistance;
        }
        secrets = live?.LogSecrets() ?? System.Array.Empty<string>();
        servers = live?.ServerAddresses() ?? System.Array.Empty<string>();
        return r;
    }

    /// <summary>The patch package's version: the first line of the data folder's <see cref="DebugInfoText.PatchMarkerFile"/>; null when the data has none.</summary>
    internal static string ReadPatchVersion()
    {
        try
        {
            string path = System.IO.Path.Combine(Settings.DataDir, DebugInfoText.PatchMarkerFile);
            if (!System.IO.File.Exists(path)) return null;
            using var reader = new System.IO.StreamReader(path);
            string line = reader.ReadLine()?.Trim();
            return string.IsNullOrEmpty(line) ? null : line;
        }
        catch (System.Exception ex) { GD.PushWarning("debug info patch version: " + ex.Message); return null; }
    }
}
