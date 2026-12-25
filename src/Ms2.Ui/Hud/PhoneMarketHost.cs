using System.Globalization;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone's black market on the stage of the dialogs. Its player holds the search field, which keeps the runtime's editing and
/// input method; every number is asked for by the window itself. What the player does reaches
/// <see cref="BlackMarketDialogController"/> through the same <see cref="IBlackMarketActions"/> as the desktop window's.
/// </summary>
public sealed class PhoneMarketHost : PhoneWindowHost
{
    public readonly PhoneMarketWindow Window;
    public AsTextField Search { get; private set; }
    readonly BlackMarketDialogController controller;

    public PhoneMarketHost(BlackMarketDialogController controller, PhoneMarketWindow window) : base(controller.Movie, window, 1600, 1200)
    {
        (this.controller, Window) = (controller, window);
        var state = window.State;
        state.Actions = controller;
        state.Opening = Build;
        state.Translate = window.Translate = Localize;
        state.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        state.Write = (f, text) =>
        {
            if (f != MarketField.Name) return;
            if (Search != null && Search.text != text) { Search.text = text; Search.setSelection(text.Length, text.Length); }
            window.ShowName();
        };
        state.Focus = (f, _) => Focus(f == MarketField.Name);
        window.Tip = (id, laidOut) => controller.GetUserData(laidOut ? "getRegisterItemTooltip" : "getEquipmentItemTooltip", new object[] { Number(id) }) is { Count: > 0 } tip ? (IReadOnlyDictionary<string, object>)tip : null;
        window.Preview = id => { if (controller.ItemOf(id, false) is { } item) controller.OpenPreview(item); };
        window.Link = id => controller.GetUserData("OnSlotShiftClick", new object[] { "MarketSN", Number(id) });
        controller.Native = state;
    }

    static string Number(long id) => ((ulong)id).ToString(CultureInfo.InvariantCulture);

    void Focus(bool on)
    {
        if (Search == null) return;
        if (on) Search.visible = true;
        Player.SetFocus(on ? Search : null, null);
    }

    protected override void Built(AsMovieClip e)
    {
        var f = Search = TextInput(e, "m_inputName", Window.SearchTextSize, 50);
        f.visible = false;
        f.text = Window.State.Text(MarketField.Name);
        Listen(f, "change", _ => Window.SearchTyped(f.text));
        Listen(f, "focusIn", _ => Window.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => { f.visible = false; Window.SearchFocusChanged(false); });
        Window.Start();
    }

    protected override void Placed(double x, double y, double scale)
    {
        if (Search != null && !Window.SearchBox.Empty) PlaceField(Search, Window.SearchTextBox, Window.SearchTextSize);
    }

    /// <summary>The search came or went with the page that is shown.</summary>
    public void PlaceSearch() => PlaceAgain();

    public override void Release()
    {
        if (controller.Native == Window.State) controller.Native = null;
        Window.Closed();
    }
}
