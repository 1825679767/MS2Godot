using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Shop;

/// <summary>
/// The phone shop on the stage of the dialogs. Its player holds the search field, which keeps the runtime's editing and input
/// method. What the window reports reaches <see cref="ShopController"/> as the movie's callbacks do.
/// </summary>
public sealed class PhoneShopHost : PhoneWindowHost
{
    public readonly PhoneShopWindow Window;
    public AsTextField Search { get; private set; }
    readonly ShopController controller;

    public PhoneShopHost(ShopController controller, PhoneShopWindow window)
        : base(controller.Movie, window, ShopWindowHost.StageWidth, ShopWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var shop = window.Shop;
        shop.Opening = (host, form) => Build(host);
        shop.Report = (name, args) => Send(name, Array.ConvertAll(args, Shape));
        shop.SearchFocus = Focus;
        shop.SearchTextSet = text => { if (Search != null && Search.text != text) { Search.text = text; Search.setSelection(text.Length, text.Length); } };
        shop.CloseAsked = window.CloseAsked = () => Send("onCloseDialog");
        shop.GuideAsked = controller.OpenGuide;
        window.Translate = Localize;
        window.Tip = row => controller.GetTooltip(new object[] { "", RowObject(row) }) as IReadOnlyDictionary<string, object>;
        controller.Native = shop;
    }

    // the controller asks a product or a worn item by name, as it asks the movie's rows
    object Shape(object arg) => arg switch
    {
        ShopRow row => RowObject(row),
        ShopWorn item => Host.Obj(item.Members.ToArray()),
        _ => arg,
    };
    AsObject RowObject(ShopRow row) => Host.Obj(("serialID", row.Serial), ("itemID", row.ItemId), ("productType", row.Kind));

    void Focus(bool on)
    {
        if (on) Search.visible = true;
        Player.SetFocus(on ? Search : null, null);
    }

    protected override void Built(AsMovieClip e)
    {
        var f = Search = TextInput(e, "m_inputSearch", Window.SearchTextSize, ShopWindow.SearchMaxChars);
        f.visible = false;
        Listen(f, "change", _ => Window.Shop.SearchChanged(f.text));
        Listen(f, "focusIn", _ => Window.Shop.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => { f.visible = false; Window.Shop.SearchFocusChanged(false); });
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
        if (controller.Native == Window.Shop) controller.Native = null;
        Window.Closed();
    }
}
