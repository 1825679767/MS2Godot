using System.Collections.Generic;
using Godot;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The display server's on-screen keyboard (android, web): the one place that opens and closes it and knows its height.
/// <see cref="FrontEndPadLayer"/> decides when. For tests at a desktop MS2_TOUCH_KEYBOARD (window pixels) or <see cref="Test"/> stands
/// for a keyboard of that height: nothing is asked of the display server and every call is noted in <see cref="Calls"/>.
/// </summary>
internal static class SystemKeyboard
{
    static float testHeight =
        float.TryParse(TestHooks.Env(Hook.TOUCH_KEYBOARD), System.Globalization.CultureInfo.InvariantCulture, out float h) && h > 0f ? h : 0f;

    /// <summary>The on-screen keyboard used on this platform: the display server's own on android/web, Steam's floating keyboard on
    /// Linux when Steam asks for it (SteamDeck / SDL_ENABLE_STEAM_SCREEN_KEYBOARD, see <see cref="OskPlatform"/>), else none
    /// (Windows, desktop Linux outside Steam).</summary>
    public static OskPath Path { get; private set; } = testHeight > 0f ? OskPath.Native : OskPlatform.Choose(
        DisplayServer.HasFeature(DisplayServer.Feature.VirtualKeyboard), OS.GetName() == "Linux", DisplayServer.GetName() == "headless",
        System.Environment.GetEnvironmentVariable);

    /// <summary>A noted call: a show with what it asked for, or a hide. The text is noted by its length only.</summary>
    public readonly record struct Call(bool Show, DisplayServer.VirtualKeyboardType Kind, int TextLength, int MaxLength, int SelectionStart, int SelectionEnd);

    /// <summary>The calls of a test run in their order; null outside of one.</summary>
    public static List<Call> Calls { get; private set; } = testHeight > 0f ? new() : null;
    static bool testUp;
    static ulong testComes, testGoes;

    /// <summary>A phone's keyboard goes and comes in its own time, in ms: after a hide the stand-in is there for the first of them, a show brings
    /// it after the second. Zero: at once.</summary>
    public static (ulong Goes, ulong Comes) TestSlow { get; set; }
    static bool TestThere => Time.GetTicksMsec() is var now && (testUp ? now >= testComes || now < testGoes : now < testGoes);

    /// <summary>A check's stand-in keyboard, <paramref name="height"/> window pixels high; the variable is read before a check starts.</summary>
    public static void Test(Node any, float height)
    {
        (testHeight, Path) = (height, OskPath.Native);
        Calls ??= new();
        FrontEndPadLayer.Ensure(any)?.WatchFocus();
    }

    /// <summary>A test's real keyboard at the device.</summary>
    public static bool TestHardwareKeyboard { get; set; }

    /// <summary>The player types on real keys, and the device shows no keyboard. Only android knows; the web server says always so.</summary>
    public static bool HardwareKeyboard => Calls != null ? TestHardwareKeyboard : OnAndroid && DisplayServer.HasHardwareKeyboard();
    static readonly bool OnAndroid = OS.GetName() == "Android";

    public static void Show(in PadVirtualKeyboard.Target target, Rect2 rect)
    {
        var kind = target.Password ? DisplayServer.VirtualKeyboardType.Password
            : target.Numeric || target.Amount ? DisplayServer.VirtualKeyboardType.Number
            : target.Multiline ? DisplayServer.VirtualKeyboardType.Multiline
            : target.Url ? DisplayServer.VirtualKeyboardType.Url
            : DisplayServer.VirtualKeyboardType.Default;
        if (Calls != null)
        {
            if (!testUp) testComes = Time.GetTicksMsec() + TestSlow.Comes;
            testUp = true;
            Calls.Add(new Call(true, kind, target.Text?.Length ?? 0, target.MaxLength, target.SelectionStart, target.SelectionEnd));
            return;
        }
        DisplayServer.VirtualKeyboardShow(target.Text, rect, kind, target.MaxLength, target.SelectionStart, target.SelectionEnd);
    }

    public static void Hide()
    {
        if (Calls != null)
        {
            testGoes = TestThere ? Time.GetTicksMsec() + TestSlow.Goes : 0;
            testUp = false;
            Calls.Add(new Call(false, default, 0, 0, 0, 0));
            return;
        }
        DisplayServer.VirtualKeyboardHide();
    }

    /// <summary>A test's player closes the keyboard itself (its back or done key): the field keeps the focus and the game is not told.</summary>
    public static void CloseByPlayer() => (testUp, testGoes) = (false, 0);

    /// <summary>How much of the window's lower part the keyboard covers, in window pixels; 0 while it is away.</summary>
    public static float Height => Path != OskPath.Native ? 0f : Calls != null ? (TestThere ? testHeight : 0f) : DisplayServer.VirtualKeyboardGetHeight();
}
