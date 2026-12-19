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
    /// <summary>Builds the pick; <paramref name="confirmed"/> gets the language index once, on a click or Enter on the focused button.</summary>
    public static Control Build(int[] offered, int preselected, System.Action<int> confirmed)
    {
        var center = new CenterContainer { Name = "LanguagePick" };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var panel = StartupBackdrop.MakeFormPanel();
        center.AddChild(panel);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);
        box.AddChild(new Label { Name = "Title", Text = "Language", HorizontalAlignment = HorizontalAlignment.Center });
        box.AddChild(new Label
        {
            Name = "Hint", Text = "Choose the language of the game. You can change it later in the options.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Center, Modulate = new Color(1, 1, 1, 0.75f),
        });
        bool done = false;
        Button focus = null;
        foreach (int lang in offered)
        {
            int l = lang;
            var b = new Button { Name = "Lang_" + GameOptionLocale.LanguageCode(l), Text = LanguageChoice.NativeName(l), CustomMinimumSize = new Vector2(0, 36) };
            b.Pressed += () => { if (done) return; done = true; confirmed(l); };
            box.AddChild(b);
            if (l == preselected) focus = b;
        }
        focus ??= box.GetChild(2) as Button;
        if (focus != null) focus.Ready += focus.GrabFocus;
        return center;
    }
}
