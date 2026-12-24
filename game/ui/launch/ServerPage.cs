using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Launch;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui.Launch;

/// <summary>One look of the page before the login: the desktop's window, the page for fingers, or the plain one that needs no art of
/// the client. What it shows and does is the <see cref="ServerBrowser"/>'s.</summary>
abstract partial class ServerPage : Control
{
    protected ServerBrowser Servers { get; }
    protected ServerPage(ServerBrowser servers)
    {
        Servers = servers;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    /// <summary>A key, or the pad's press as one: whether the page used it.</summary>
    internal abstract bool Pressed(InputEventKey key);
    /// <summary>The part the keys and the pad stand on, by name; for the checks.</summary>
    internal abstract string FocusName { get; }
    /// <summary>The screen's size, the interface's or the texts' changed.</summary>
    internal virtual void Relayout() { }
    /// <summary>Where the logo stands on the screen, empty = the page has no room for it.</summary>
    internal virtual Rect2 LogoRoom => default;
    /// <summary>The streamer mode went on or off.</summary>
    internal virtual void StreamingChanged() { }
}

/// <summary>
/// The two text fields of the dialog: the engine's own, over the boxes the page draws, so that writing in any script, the clipboard
/// and a device's keyboard work in them as in every other field.
/// </summary>
sealed class ServerFields
{
    readonly ServerBrowser servers;
    readonly LineEdit[] edits = new LineEdit[2];
    internal IReadOnlyList<LineEdit> Edits => edits;
    readonly PhoneInk ink;
    bool shown;

    /// <param name="took">A field got the keys, by a press on it.</param>
    public ServerFields(Control on, ServerBrowser servers, UiAssets assets, Color color, Color hint, Action<int> took)
    {
        this.servers = servers;
        ink = new PhoneInk(assets, _ => 0);
        using var none = new StyleBoxEmpty();
        for (int i = 0; i < edits.Length; i++)
        {
            int n = i;
            var e = edits[i] = new LineEdit
            {
                Name = i == 0 ? "ServerName" : "ServerAddress", Flat = true, CaretBlink = true, ContextMenuEnabled = false, Visible = false,
                MaxLength = i == 0 ? ServerBrowser.NameLength : ServerBrowser.AddressLength,
                VirtualKeyboardType = i == 0 ? LineEdit.VirtualKeyboardTypeEnum.Default : LineEdit.VirtualKeyboardTypeEnum.Url,
            };
            foreach (var s in new[] { "normal", "focus", "read_only" }) e.AddThemeStyleboxOverride(s, none);
            e.AddThemeColorOverride("font_color", color);
            e.AddThemeColorOverride("caret_color", color);
            e.AddThemeColorOverride("font_placeholder_color", hint);
            e.AddThemeConstantOverride("minimum_character_width", 0);
            e.TextChanged += text => { if (n == 0) servers.NameText = text; else servers.AddressText = text; };
            e.FocusEntered += () => took(n);
            on.AddChild(e);
        }
    }

    public bool Typing => edits[0].HasFocus() || edits[1].HasFocus();

    /// <summary>The fields come with their texts or go; neither is readable on a stream.</summary>
    public void Follow()
    {
        bool now = servers.HasFields;
        if (now && !shown) { edits[0].MaxLength = servers.NameRoom; edits[0].Text = servers.NameText; edits[1].Text = servers.AddressText; }
        if (!now && Typing) { edits[0].ReleaseFocus(); edits[1].ReleaseFocus(); }
        shown = now;
        edits[0].Visible = edits[1].Visible = now;
        edits[0].Secret = edits[1].Secret = servers.Streaming();
        edits[1].PlaceholderText = servers.Text(LaunchText.AddressHint);
    }

    public void Focus(int field) { var e = edits[field]; if (!e.Visible || e.HasFocus()) return; e.GrabFocus(); e.CaretColumn = e.Text.Length; }
    public void Release() { foreach (var e in edits) if (e.HasFocus()) e.ReleaseFocus(); }

    /// <summary>Puts a field into its box, the capitals of its line in the box's middle as the drawn labels have theirs.</summary>
    public void Place(int field, Rect2 box, Font font, int size, float side)
    {
        var e = edits[field];
        e.AddThemeFontOverride("font", font);
        e.AddThemeFontSizeOverride("font_size", size);
        using var line = new TextLine();
        line.AddString("H", font, size);
        float up = line.GetLineAscent(), down = line.GetLineDescent();
        float middle = (int)((box.Size.Y - up - down) / 2) + up + (float)(ink.Drop(size) - ink.Cap(size) / 2);
        e.Size = new Vector2(box.Size.X - 2 * side, box.Size.Y);
        e.Position = new Vector2(MathF.Round(box.Position.X + side), MathF.Round(box.Position.Y + box.Size.Y / 2 - middle));
    }
}
