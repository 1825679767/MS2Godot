using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;

namespace Ms2.Ui;

/// <summary>Which on-screen keyboard <see cref="PadVirtualKeyboard"/> drives on this platform.</summary>
public enum OskPath
{
    /// <summary>No on-screen keyboard: the show/hide requests are only counted.</summary>
    None,
    /// <summary>The display server's own (DisplayServer.VirtualKeyboardShow/Hide: android, web).</summary>
    Native,
    /// <summary>Steam's floating keyboard through its steam://open/keyboard and steam://close/keyboard links (Linux).</summary>
    Steam,
}

/// <summary>
/// Picks the on-screen keyboard for gamepad text entry and builds Steam's keyboard links.
/// <para>Not in the original client (IMEManager::HandleFocus @0x142543f90 only switches the Windows IME; see
/// <see cref="PadVirtualKeyboard"/>). Godot's display server has a virtual keyboard only on android and web; on Linux it
/// prints "Virtual keyboard not supported by this display server." and nothing opens, so a pad-only Steam Deck player
/// could not type.</para>
/// <para>Steam path, without Steamworks: SDL3's X11 driver opens Steam's floating keyboard with the link
/// <c>steam://open/keyboard?XPosition=x&amp;YPosition=y&amp;Width=w&amp;Height=h&amp;Mode=m</c> and closes it with
/// <c>steam://close/keyboard</c> (libsdl-org/SDL src/video/x11/SDL_x11keyboard.c, X11_ShowScreenKeyboard /
/// X11_HideScreenKeyboard, opened through SDL_OpenURL = xdg-open). The rectangle is the text field in window pixels, which
/// the keyboard tries not to cover; Mode is ISteamUtils' EFloatingGamepadTextInputMode (0 single line: Enter dismisses,
/// 1 multiple lines: the player dismisses, 2 email, 3 numeric; partner.steamgames.com/doc/api/ISteamUtils
/// #ShowFloatingGamepadTextInput). SDL uses it only when Steam asks for it: SDL 3.2 read the environment variable
/// <c>SteamDeck=1</c> Steam sets for games it starts on a Deck, SDL 3.4.12 and later read
/// <c>SDL_ENABLE_STEAM_SCREEN_KEYBOARD</c>, which Steam sets for games started in Big Picture / Game Mode (SDL_hints.h);
/// both are honoured here, an explicit SDL_ENABLE_STEAM_SCREEN_KEYBOARD=0 turns it off. The floating keyboard types into
/// the focused window as key presses, so the field keeps its own password mask and restrict/maxChars rules, and Enter
/// reaches the field like a real key.</para>
/// <para>As in SDL, the Steam path goes by the pad alone: with SDL_ENABLE_STEAM_SCREEN_KEYBOARD=1 (Big Picture on a desktop)
/// and a pad in use, every field focus opens Steam's keyboard, even when the player then types on a physical keyboard
/// (South on the focused field opens it again, see <see cref="PadVirtualKeyboard.Reopen"/>).</para>
/// <para>Windows keeps the old behaviour (no on-screen keyboard): the touch keyboard (TabTip) only opens reliably through the
/// undocumented ITipInvocation COM interface, not a simple call.</para>
/// </summary>
public static class OskPlatform
{
    /// <summary>The environment variable SDL 3.4.12+ reads (set by Steam in Big Picture / Game Mode).</summary>
    public const string SteamKeyboardVar = "SDL_ENABLE_STEAM_SCREEN_KEYBOARD";
    /// <summary>The environment variable SDL 3.2 read (set by Steam for games it starts on a Steam Deck).</summary>
    public const string SteamDeckVar = "SteamDeck";
    /// <summary>Closes Steam's floating keyboard.</summary>
    public const string SteamCloseUrl = "steam://close/keyboard";

    /// <summary>
    /// The keyboard for this platform: the display server's own where it has one, Steam's on Linux when Steam asks for it
    /// (<paramref name="env"/> reads an environment variable), else none. Headless runs never open one.
    /// </summary>
    public static OskPath Choose(bool nativeSupported, bool isLinux, bool headless, Func<string, string> env)
    {
        if (headless) return OskPath.None;
        if (nativeSupported) return OskPath.Native;
        if (isLinux && SteamRequested(env)) return OskPath.Steam;
        return OskPath.None;
    }

    /// <summary>Whether Steam asks for its on-screen keyboard (SDL's rule, see the class comment).</summary>
    public static bool SteamRequested(Func<string, string> env)
    {
        if (env == null) return false;
        var hint = env(SteamKeyboardVar);
        if (!string.IsNullOrEmpty(hint)) return IsTrue(hint);
        return IsTrue(env(SteamDeckVar));
    }

    // SDL_GetStringBoolean: "0" and "false" (any case) are false, any other non-empty value is true
    static bool IsTrue(string v) =>
        !string.IsNullOrEmpty(v) && v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase);

    /// <summary>EFloatingGamepadTextInputMode for a field: numeric for a digits-only restrict, else single or multiple lines.</summary>
    public static int SteamMode(in PadVirtualKeyboard.Target t) => t.Numeric ? 3 : t.Multiline ? 1 : 0;

    /// <summary>The steam://open/keyboard link for a field at <paramref name="x"/>,<paramref name="y"/> (window pixels).</summary>
    public static string SteamOpenUrl(int x, int y, int w, int h, int mode) => string.Create(CultureInfo.InvariantCulture,
        $"steam://open/keyboard?XPosition={x}&YPosition={y}&Width={Math.Max(0, w)}&Height={Math.Max(0, h)}&Mode={mode}");

    /// <summary>
    /// Whether an AS3 restrict string allows digits only ("0-9", "0123456789"): such fields (counts, prices) get Steam's
    /// numeric pad. A leading '^' (exclusion) or any other character means a text field.
    /// </summary>
    public static bool DigitsOnly(string restrict)
    {
        if (string.IsNullOrEmpty(restrict) || restrict[0] == '^') return false;
        bool digit = false;
        foreach (var c in restrict)
        {
            if (c is >= '0' and <= '9') digit = true;
            else if (c != '-') return false;
        }
        return digit;
    }

    /// <summary>
    /// Whether a restrict string allows digits and the comma between their groups: the money fields, whose text the movie
    /// writes with commas itself ("0-9 \,^ " takes the blank out again). A device's number keyboard suits them; Steam's
    /// pad stays with <see cref="DigitsOnly"/>.
    /// </summary>
    public static bool AmountOnly(string restrict)
    {
        if (string.IsNullOrEmpty(restrict) || restrict[0] == '^') return false;
        bool digit = false, not = false;
        foreach (var c in restrict)
        {
            if (c == '^') { not = !not; continue; }
            if (not || c is ',' or '\\' or '-' or ' ') continue;
            if (c is < '0' or > '9') return false;
            digit = true;
        }
        return digit;
    }

    static readonly object launchLock = new();
    static Task launchTail = Task.CompletedTask;

    /// <summary>
    /// Opens <paramref name="url"/> with xdg-open off the main thread (Godot's OS.ShellOpen waits for xdg-open, and
    /// xdg-open waits for Steam to take the link). The launches run one after another, so a close never overtakes the
    /// open before it. Errors (no xdg-open, no Steam) are dropped: the field still takes keys from a real keyboard.
    /// </summary>
    public static void LaunchDetached(string url)
    {
        lock (launchLock)
            launchTail = launchTail.ContinueWith(_ => RunXdgOpen(url), TaskScheduler.Default);
    }

    static void RunXdgOpen(string url)
    {
        try
        {
            var psi = new ProcessStartInfo("xdg-open")
            {
                // not redirected: an unread pipe could fill and hold a chatty handler (and every link queued behind it)
                // until the kill; its output goes where the game's own went at its start
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(url);
            Process started = null;
            RuntimeStderr.ForChild(() => started = Process.Start(psi));
            using var proc = started;
            if (proc != null && !proc.WaitForExit(3000))
            {
                // xdg-open is a shell script: a handler it started that still hangs (a steam or gio forwarder) goes with it
                try { proc.Kill(entireProcessTree: true); } catch { }
            }
        }
        catch { }
    }
}
