using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The phone's party search on the stage of the dialogs. What it reports reaches <see cref="PartySearchDialogController"/> as the
/// movie's callbacks do, so its rules and packets are the same ones as with a mouse.</summary>
public sealed class PhonePartySearchHost : PhoneWindowHost
{
    public readonly PhonePartySearchWindow Window;
    readonly PartySearchDialogController controller;
    PhoneTextLine search;

    public PhonePartySearchHost(PartySearchDialogController controller, PhonePartySearchWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var party = window.Party;
        party.Opening = Build;
        party.Report = (name, args) => Send(name, args);
        party.RowsOf = controller.RowsFrom;
        party.AskPage = controller.AskPage;
        party.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        window.Translate = Localize;
        window.OwnListing = PhoneMarkup.Text(controller.Common(0xb35) ?? "");
        controller.Native = party;
    }

    protected override void Built(AsMovieClip e)
    {
        search = WrittenLine(e, "m_inputSearch", Window.SearchTextSize, PartySearchState.SearchChars);
        Window.Party.TakeField(search);
        search.Changed += PlaceAgain;       // the cross that clears a text stands in its field
        search.FocusChanged += on => { if (!on) Window.SearchLeft(); };
        Window.Start();
    }

    protected override void Placed(double x, double y, double scale)
    {
        Window.OnStage = (px, py) => ((px - x) / scale, (py - y) / scale);
        if (search != null) PlaceField(search.Field, Window.SearchTextBox, Window.SearchTextSize);
    }

    public override void Release()
    {
        if (controller.Native == Window.Party) controller.Native = null;
        Window.Closed();
    }
}

/// <summary>The phone's page to make a listing in.</summary>
public sealed class PhonePartyRegisterHost : PhoneWindowHost
{
    public readonly PhonePartyRegisterWindow Window;
    readonly PartySearchRegisterDialogController controller;
    PhoneTextLine title;

    public PhonePartyRegisterHost(PartySearchRegisterDialogController controller, PhonePartyRegisterWindow window)
        : base(controller.Movie, window, StoreWindowHost.StageWidth, StoreWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var listing = window.Listing;
        listing.Opening = Build;
        listing.RegisterAsked = controller.OnRegisterClicked;
        listing.RemoveAsked = controller.OnRemoveClicked;
        listing.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        window.Translate = Localize;
        window.Moved = PlaceAgain;
        controller.Native = listing;
    }

    protected override void Built(AsMovieClip e)
    {
        title = WrittenLine(e, "m_inputTitle", Window.LineSize, PartyRegisterState.TitleChars);
        Window.Listing.TakeField(title);
        Window.Start();
    }

    protected override void Placed(double x, double y, double scale)
    {
        if (title != null) PlaceField(title.Field, Window.TitleBox, Window.LineSize);
    }

    public override void Release()
    {
        if (controller.Native == Window.Listing) controller.Native = null;
        Window.Closed();
    }
}
