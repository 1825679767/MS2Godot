using System.Globalization;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The bar of the group chats' windows drawn natively: the picture of <see cref="GroupChatBarHost"/>'s bar
/// (<see cref="NativeWindowCanvas"/>).</summary>
public sealed partial class GroupChatBarCanvas : NativeWindowCanvas
{
    public const string Movie = "uigroupmessengerbrowser";

    const string Dialog = "group_messenger_browser_dialog", Window = "btn_group_chat_b", New = "btn_group_chat_a";
    const string Count = "UIGroupMessengerBrowser_fla.group_chat_no_8";
    // the frames of a button's states and of a window's button while the window is shown; those of the count for one, two and three digits
    const int StateStep = 10, States = 3, Shown = 40, DigitStep = 10, MostDigits = 3;
    const string Cut = "...";

    static readonly StringName NodeName = "GroupChatBarCanvas";
    static readonly Func<string, string, bool> Face = (name, _) => name != "m_number";
    static readonly Vector2 CountAt = new(96, -2);

    readonly GroupChatBar bar;
    DrawLayer ground, buttons;

    public GroupChatBarCanvas(GroupChatBarHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Bar, assets, art, image, missing)
    {
        Name = NodeName;
        bar = host.Bar;
    }

    /// <summary>What the bar shows, flattened on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        for (int windows = 0; windows <= GroupMessengerBrowserController.MaxWindows; windows++) pics.Fitted(Dialog, "m_background", 0, Room(windows));
        for (int state = 0; state < States; state++)
        {
            Button(pics, Window, state * StateStep);
            Button(pics, Window, Shown + state * StateStep);
            Button(pics, New, state * StateStep);
        }
        for (int digits = 0; digits < MostDigits; digits++) pics.Get(Count, digits * DigitStep);
    }

    static Vector2 Room(int windows) => new((float)GroupChatBar.WidthWith(windows), (float)GroupChatBar.Height);
    static NativePicture Button(NativePictures pics, string symbol, int at) => pics.Part(symbol, "face", Face, at, Transform2D.Identity);

    protected override void Make()
    {
        ground = NewLayer();
        buttons = NewLayer();
    }

    protected override void Fill()
    {
        if (!bar.TakeDirty()) return;
        ground.Clear();
        buttons.Clear();
        if (bar.Lit)
        {
            DrawPicture(ground, pics.Fitted(Dialog, "m_background", 0, Room(bar.Windows.Count)), Vector2.Zero);
            var grip = pics.Fitted(Dialog, "m_line", 0, GripSize);
            DrawPicture(ground, grip, new Vector2(((float)bar.Width - GripSize.X) / 2, GripTop));
        }
        for (int i = 0; i < bar.Windows.Count; i++)
        {
            var w = bar.Windows[i];
            var at = At(i);
            DrawButton(Window, bar.StateOf(new(GroupBarPart.Window, i)) * StateStep + (w.Minimized ? 0 : Shown), w.Name, at);
            if (w.Unread == 0) continue;
            string count = w.Unread.ToString(CultureInfo.InvariantCulture);
            var badge = pics.Get(Count, (Math.Min(count.Length, MostDigits) - 1) * DigitStep);
            DrawPicture(buttons, badge, at + CountAt);
            DrawText(buttons, badge.Texts[0], count, at + CountAt);
        }
        DrawButton(New, bar.StateOf(new(GroupBarPart.New)) * StateStep, bar.NewLabel, At(bar.Windows.Count));
    }

    static readonly Vector2 GripSize = new(18, 8);
    const float GripTop = 12;

    static Vector2 At(int button) => GroupChatBar.ButtonRect(button) is var r ? new Vector2((float)r.X, (float)r.Y) : default;

    void DrawButton(string symbol, int frame, string label, Vector2 at)
    {
        var face = Button(pics, symbol, frame);
        DrawPicture(buttons, face, at);
        DrawText(buttons, face.Texts[0], OneLine(face.Texts[0], label), at);
    }

    /// <summary>A name with no room on its button ends in dots.</summary>
    string OneLine(PictureText t, string s)
    {
        float room = t.Rect.Size.X - 4;
        if (string.IsNullOrEmpty(s) || TextWidth(t, s) <= room) return s;
        for (int length = s.Length - 1; length > 0; length--)
        {
            if (char.IsHighSurrogate(s[length - 1])) continue;
            string cut = string.Concat(s.AsSpan(0, length), Cut);
            if (TextWidth(t, cut) <= room) return cut;
        }
        return Cut;
    }
}
