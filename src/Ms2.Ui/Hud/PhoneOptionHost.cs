using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone options on the stage of the dialogs. The rules are the form's (<see cref="GameOptionController.Form"/>), so what a change
/// does is the same as with a mouse. Its player holds the search's text field, which keeps the runtime's editing and input method; the
/// window draws the text while nobody types.
/// </summary>
public sealed class PhoneOptionHost : PhoneWindowHost
{
    const int EnterKey = 13, SearchMaxChars = 60;

    public readonly PhoneOptionWindow Window;
    /// <summary>The search field.</summary>
    public AsTextField Search { get; private set; }
    readonly GameOptionController controller;

    public PhoneOptionHost(GameOptionController controller, PhoneOptionWindow window)
        : base(controller.Movie, window, OptionWindowHost.StageWidth, OptionWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Opening = Build;
        window.CloseAsked = () => { if (!controller.IsClosed) controller.Form.Close(); };
        window.SearchTextSet = text => { if (Search != null && Search.text != text) { Search.text = text; Search.setSelection(text.Length, text.Length); } };
        window.SearchFocus = Focus;
        controller.Native = window;
    }

    void Focus(bool on)
    {
        if (on)
        {
            PlaceAgain();
            Search.visible = true;
        }
        Player.SetFocus(on ? Search : null, null);
    }

    protected override void Built(AsMovieClip e)
    {
        var f = Search = TextInput(e, "m_optionSearch", Window.SearchTextSize, SearchMaxChars);
        f.text = Window.Form.Query;
        f.visible = false;
        Listen(f, "change", _ => Window.SearchChanged(f.text));
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => { f.visible = false; Window.SearchFocusChanged(false); });
        // the matches are there already: the key only puts the keyboard away
        Player.Call(f, "addEventListener", new object[]
        {
            "keyDown", new AsPlainFunction(Player.RT, new NativeMethod("options.keyDown", (_, a) =>
            {
                if (a.Length > 0 && a[0] is AsKeyboardEvent k && (int)k.keyCode == EnterKey) Focus(false);
                return Rt.Undef;
            })),
        });
    }

    protected override void Placed(double x, double y, double scale)
    {
        if (Search != null && !Window.SearchTextBox.Empty) PlaceField(Search, Window.SearchTextBox, Window.SearchTextSize);
    }

    public override void Release()
    {
        Window.Leave();
        if (controller.Native == Window) controller.Native = null;
    }
}
