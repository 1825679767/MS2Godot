#if MS2_TESTHOOKS
using System;
using System.IO;

namespace Ms2Godot;

/// <summary>
/// Android has no environment a test run can set (an app is started by an intent), so the test, perf and live-run hooks
/// (<see cref="TestHooks"/>) read their variables from a file: testhooks.env in the app's own folder on the shared storage
/// (/storage/emulated/&lt;user&gt;/Android/data/&lt;package&gt;/files, which `adb push` fills; user 0 is the device owner, a
/// second user or a work profile has its own number), one NAME=value per line, '#' starts a
/// comment. Loaded into the process environment by the module initializer (<see cref="Precompiled"/>), before the first
/// read of any variable, and with no Godot call (none may be made there); a variable already set wins. Only in builds
/// with the test hooks (never the release export), and only on Android.
/// </summary>
static class AndroidTestEnv
{
    public static void Load()
    {
        if (!OperatingSystem.IsAndroid()) return;
        try
        {
            // the package name is the process name (the first field of the command line)
            var cmd = File.ReadAllText("/proc/self/cmdline");
            var pkg = cmd.Split('\0', 2)[0];
            if (pkg.Length == 0 || pkg.Contains('/') || pkg.Contains(':')) return;
            var file = $"/storage/emulated/{User()}/Android/data/{pkg}/files/testhooks.env";
            if (!File.Exists(file)) return;
            foreach (var raw in File.ReadAllLines(file))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var name = line[..eq].Trim();
                if (Environment.GetEnvironmentVariable(name) == null) Environment.SetEnvironmentVariable(name, line[(eq + 1)..]);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The Android user the app runs as: its uid is user * 100000 + app id (the real uid, the first number of the
    /// Uid: line of /proc/self/status); 0 when it cannot be read.</summary>
    static int User()
    {
        foreach (var line in File.ReadLines("/proc/self/status"))
        {
            if (!line.StartsWith("Uid:", StringComparison.Ordinal)) continue;
            var f = line[4..].Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
            return f.Length > 0 && int.TryParse(f[0], out int uid) && uid >= 0 ? uid / 100000 : 0;
        }
        return 0;
    }
}
#endif
