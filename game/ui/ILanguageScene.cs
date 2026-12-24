namespace Ms2Godot.Ui;

/// <summary>Ours: a scene that can build its UI again in another language without a restart (the login screen, character select).
/// The field's cannot: its HUD is built once per session, so a language chosen there waits for the next scene.</summary>
public interface ILanguageScene
{
    /// <summary>Builds the scene again in the language now in use.</summary>
    void ReloadForLanguage();

    /// <summary>The scene is in the middle of something a reload would throw away (a login on its way, an open question, options edited but
    /// not saved): the language waits until it is not, or until the next scene change.</summary>
    bool LanguageReloadHeld { get; }

    /// <summary>What holds the reload in both scenes: a request to the server under way, options edited and not saved, a message box that
    /// waits for an answer. A plain notice does not (the box layer outlives the scene).</summary>
    static bool Held(FrontEndOptions options) =>
        Net.LiveSession.Instance?.Busy == true
        || options is { IsOpen: true, Dialog: { } dialog } && !dialog.IsNoPageChanged()
        || Ms2.Ui.Hud.MessageBoxQueue.Current() is { } box && (box.Listener != null || box.Callback != null);
}
