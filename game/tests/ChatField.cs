using Ms2.Avm2.Flash;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>For the checks that type into a chat window.</summary>
static class ChatField
{
    /// <summary>The field a player types in: the native window's own, or the one inside the movie's input. Null without one.</summary>
    public static AsTextField Of(MovieDialog chat) => (chat?.Host.Entity as AsContainer)?.getChildByName("m_textInput") switch
    {
        AsTextField own => own,
        { } input => chat.Host.Get(input, "textField") as AsTextField,
        _ => null,
    };
}
