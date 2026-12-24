using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone form of the small friend window, over <see cref="CommunityQueryController"/>. Its two text fields keep the runtime's
/// editing and input method and are seen while they are typed in; else the window writes their texts.
/// </summary>
public sealed class PhoneCommunityQueryHost : PhoneWindowHost
{
    public readonly PhoneCommunityQueryWindow Window;
    readonly CommunityQueryController controller;
    AsTextField name, memo;

    public PhoneCommunityQueryHost(CommunityQueryController controller, PhoneCommunityQueryWindow window)
        : base(controller.Movie, window, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        window.Translate = Localize;
        window.Model.Report = (what, args) => Send(what, args);
        window.Model.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        window.CloseAsked = window.Model.Cancel;
        window.FieldAsked = isName => Focus(isName ? name : memo);
        window.FieldsPlaced = PlaceAgain;
        controller.Native = window.Model;
    }

    void Focus(AsTextField f)
    {
        PlaceAgain();
        f.visible = true;
        Player.SetFocus(f, null);
        f.setSelection(f.text.Length, f.text.Length);
    }

    protected override void Built(AsMovieClip e)
    {
        AsTextField Box(string field, int most, Action<bool> focused)
        {
            var f = TextInput(e, field, Window.TextSize, most);
            f.visible = false;
            Listen(f, "change", _ => Window.Refresh());
            Listen(f, "focusIn", _ => { focused(true); Window.Refresh(); });
            Listen(f, "focusOut", _ => { f.visible = false; focused(false); Window.Refresh(); });
            return f;
        }
        name = Box("m_inputID", CommunityQueryModel.NameMaxChars, on => Window.NameFocused = on);
        memo = Box("m_inputMemo", CommunityQueryModel.MemoMaxChars, on => Window.MemoFocused = on);
        Window.Model.TakeFields(Player, name, memo);
    }

    protected override void Placed(double x, double y, double scale)
    {
        if (name != null && !Window.NameBox.Empty) PlaceField(name, Window.NameBox, Window.TextSize);
        if (memo != null && !Window.MemoBox.Empty) PlaceField(memo, Window.MemoBox, Window.TextSize);
    }

    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
        Window.Closed();
    }
}
