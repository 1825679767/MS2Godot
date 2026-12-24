using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What the movies of the chat window and of the group chat have alike: the text input "m_textInput" and the emoticon's
/// preview.</summary>
public abstract class MovieTalkView : ITalkView
{
    protected UiHost Host { get; private set; }

    public virtual AsObject Open(UiHost on)
    {
        Host = on;
        return null;
    }

    /// <summary>The movie's object of that name, null when it has none.</summary>
    protected AsObject Child(string name) => Host.Child(name) as AsObject;
    protected int Number(object on, string name) => (int)Rt.ToNumber(Host.Get(on, name));

    /// <summary>ASUIComponent::vfunc_24(true): invalidate, then validateNow.</summary>
    protected void Validate(AsObject c)
    {
        Host.Invoke(c, "invalidate");
        Host.Invoke(c, "validateNow");
    }

    /// <summary>ASUIComponent::SetFocused (asuicomponent.cpp:123): losing it clears the stage focus.</summary>
    protected void SetFocused(AsObject c, int n)
    {
        Host.Set(c, "focused", n);
        if (n == 0) Host.Set(Host.Player.Stage, "focus", null);
    }

    public bool Placed => true;
    public void SetSize(int width, int height) => Host.Invoke("setSize", width, height);
    public void ToFront() => Host.Invoke("setTopMostLayer");

    AsObject Input => Child("m_textInput");

    public bool HasInput => Input != null;
    public bool InputFocused => Input is { } input && Rt.ToNumber(Host.Get(input, "focused")) != 0;      // GetFocused (asuicomponent.cpp)
    public void FocusInput(bool on) => SetFocused(Input, on ? 1 : 0);
    public string InputText => Rt.ToString(Host.Get(Input, "text"));
    public string InputHtml { get => Rt.ToString(Host.Get(Input, "htmlText")); set => Host.Set(Input, "htmlText", value); }
    public int MaxInput { get => Number(Input, "maxChars"); set => Host.Set(Input, "maxChars", (double)(float)value); }      // SetMaxChars
    public void InputChanged() => Validate(Input);
    public void SelectInput(int begin, int end)
    {
        if (Host.Get(Input, "textField") is AsObject tf) Host.Invoke(tf, "setSelection", begin, end);
    }

    public void OpenEmoticonPreview(IReadOnlyList<ChatEmoticonPicture> emoticons)
    {
        var rows = new List<object>();
        foreach (var e in emoticons)
            rows.Add(new Dictionary<string, object>
            {
                ["id"] = e.Id, ["imgPath"] = e.ImagePath, ["width"] = e.Width, ["height"] = e.Height, ["favorite"] = e.Favorite,
            });
        Host.Invoke("openChatEmoticonPreview", new Dictionary<string, object> { ["emoticonDatas"] = rows });
    }
    public void CloseEmoticonPreview() => Host.Invoke("closeChatEmoticonPreview");
}
