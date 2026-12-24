using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>An emoticon the preview shows.</summary>
public readonly record struct ChatEmoticonPicture(uint Id, string ImagePath, int Width, int Height, bool Favorite);

/// <summary>
/// What the chat windows (<see cref="IChatView"/>) and the group chats (<see cref="IGroupChatView"/>) have in common for their
/// controller: a place, a typed line (astextinput.cpp) and the preview of an emoticon.
/// </summary>
public interface ITalkView
{
    /// <summary>Takes the parts of the loaded movie, or makes the window; gives the clip the dialog's place and layer work on,
    /// null when that is the movie's.</summary>
    AsObject Open(UiHost host);

    /// <summary>The window's place and size are the player's, read from and saved to the window's file. False for a chat that
    /// stands in a place of its own: the file then keeps what it had.</summary>
    bool Placed { get; }
    /// <summary>ASUIComponent::SetSizeInt (asuicomponent.cpp:188).</summary>
    void SetSize(int width, int height);
    /// <summary>UIDialog::SetTopMostLayer (@0x1419235d0).</summary>
    void ToFront();

    // ---- the typed line

    bool HasInput { get; }
    bool InputFocused { get; }
    /// <summary>GiveFocus / the stage without a focus.</summary>
    void FocusInput(bool on);
    string InputText { get; }
    string InputHtml { get; set; }
    int MaxInput { get; set; }
    /// <summary>The changed text is shown now, not with the next frame.</summary>
    void InputChanged();
    void SelectInput(int begin, int end);

    // ---- the emoticon

    void OpenEmoticonPreview(IReadOnlyList<ChatEmoticonPicture> emoticons);
    void CloseEmoticonPreview();
}
