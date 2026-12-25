using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The language pick of a data set the player has not chosen a language on (fresh install, or a data folder whose region has no pick
/// yet; see <see cref="LanguageChoice"/>). Ours: the client has one region and no such screen. One plain panel in the setup screen's
/// own style: a button per language the data offers, each in its own tongue, the preselection (the region's own, the system's UI
/// language on NA) focused and marked, a click confirms. The in-game options Language tab changes the pick later.
/// </summary>
public static class LanguagePick
{
    /// <summary>
    /// The shipped readable font for the Latin names, the setup screen's system chain behind it for the Korean, Japanese and Chinese
    /// ones: the game's own CJK fonts are built from the data (after this screen), so a machine with no CJK system font shows
    /// those three names as boxes. (The TTF is a kept file, not an imported resource: its bytes are read, as UiAssets does.)
    /// </summary>
    public static Font ReadableFont()
    {
        var bytes = Godot.FileAccess.GetFileAsBytes(Ms2Godot.Ui.UiAssets.ReadableFontPath);
        var font = new FontVariation
        {
            BaseFont = bytes is { Length: > 0 }
                ? new FontFile { Data = bytes, Antialiasing = TextServer.FontAntialiasing.Gray, Hinting = TextServer.Hinting.Light, GenerateMipmaps = false }
                : null,
        };
        font.Fallbacks = new Godot.Collections.Array<Font> { StartupBackdrop.LoadUiFont() };   // perf-ok: built once for the pick screen, once per language build
        return font;
    }

    /// <summary>Builds the pick; <paramref name="confirmed"/> gets the language index once, on a click or Enter on the focused button.</summary>
    public static Control Build(int[] offered, int preselected, System.Action<int> confirmed)
    {
        var center = new CenterContainer { Name = "LanguagePick" };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var panel = StartupBackdrop.MakeFormPanel(opaque: true);   // the cover's wordmark must not show through the text
        center.AddChild(panel);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);
        box.AddChild(new Label { Name = "Title", Text = GameOptions.UiText("Language"), HorizontalAlignment = HorizontalAlignment.Center });
        box.AddChild(new Label
        {
            Name = "Hint", Text = GameOptions.UiText("Choose the language of the game. You can change it later in the options."),
            AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 1, 1, 0.75f),
        });
        var font = ReadableFont();
        foreach (var label in new[] { (Label)box.GetChild(0), (Label)box.GetChild(1) }) label.AddThemeFontOverride("font", font);
        bool done = false;
        Button focus = null;
        foreach (int lang in offered)
        {
            int l = lang;
            var b = new Button { Name = "Lang_" + GameOptionLocale.LanguageCode(l), Text = LanguageChoice.NativeName(l), CustomMinimumSize = new Vector2(0, 36) };
            b.AddThemeFontOverride("font", font);
            b.Pressed += () => { if (done) return; done = true; confirmed(l); };
            // a game pad's A is not bound to ui_accept (the front end's pad layer does that for its own screens): confirm it here
            b.GuiInput += e =>
            {
                if (e is InputEventJoypadButton { ButtonIndex: JoyButton.A, Pressed: true }) { b.AcceptEvent(); b.EmitSignal(BaseButton.SignalName.Pressed); }
            };
            box.AddChild(b);
            if (l == preselected) focus = b;
        }
        focus ??= box.GetChild(2) as Button;
        if (focus != null) focus.Ready += focus.GrabFocus;
        return center;
    }
}
