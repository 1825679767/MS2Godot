using Ms2.Ui.Hud;

namespace Ms2.Ui.Shop;

/// <summary>The npc shop's five looks, by the header's shop type.</summary>
public enum ShopForm { Plain, Wander, Star, Pssb, Gacha }

/// <summary>One button of the shop's tab bar: the group it shows (0 purchase, 1 buy back, 2 new items), its label and tooltip
/// (string table keys).</summary>
public sealed record ShopTabButton(int Group, string Label, string Tooltip);

/// <summary>One line of the category column: its name, its level under the first column, and its place among the lines beside it
/// (the lower number stands higher).</summary>
public sealed record ShopCategoryRow(string Name, int Depth, int Priority);

/// <summary>One product of the list: its kind (0 product, 1 star item, 2 new item), its serial and item id, and the members the
/// slot and the cell show (<see cref="Items.ItemSlot"/>'s, then the shop's own).</summary>
public sealed record ShopRow(int Kind, int Serial, uint ItemId, List<(string Name, object Value)> Members)
{
    /// <summary>The member's value, the last one set under the name; null when the row has none.</summary>
    public object this[string name]
    {
        get
        {
            for (int i = Members.Count - 1; i >= 0; i--) if (Members[i].Name == name) return Members[i].Value;
            return null;
        }
    }
}

/// <summary>What the shop opens with. <paramref name="Icon"/> is the npc's emblem, <paramref name="Gender"/> "boy", "girl" or empty,
/// <paramref name="GachaUi"/> the capsule shop's emblem number.</summary>
public sealed record ShopStart(ShopForm Form, string Title, string Icon, string Gender, bool UsableOnly,
    IReadOnlyList<ShopTabButton> Tabs, string Notice, int GachaUi);

/// <summary>The restock line: whether the shop restocks at all, its note, and the restock button with its price (and the price
/// before a discount, else empty).</summary>
public sealed record ShopResetLine(bool Enabled, string Notice, bool Button, string Price, string OriginalPrice);

/// <summary>
/// The window <see cref="ShopController"/> drives when the npc shop is not its movie (<see cref="BagUiMode.Native"/>): what the
/// controller otherwise sets on the movie's objects. The controller keeps the products, the checks and the packets; the window only
/// shows them and reports input back through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface IShopWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on. The shop's
    /// form sizes it.</summary>
    Ms2.Avm2.AsObject Open(UiHost host, ShopForm form);

    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The panel's lower edge and the window's right edge, from the clip's origin.</summary>
    double Bottom { get; }
    double Right { get; }
    /// <summary>The window is a phone's page over the whole stage.</summary>
    bool CoversStage => false;
    /// <summary>The Escape key: true when the window closed something of its own and stays open.</summary>
    bool StepBack() => false;

    void Start(ShopStart start);
    /// <summary>Takes input or ignores it while an answer of the server is awaited.</summary>
    void SetEnabled(bool on);
    /// <summary>What the npc of a <see cref="ShopForm.Wander"/> shop says (html).</summary>
    void SetTalk(string html);
    void SetWebGuide(bool shown);

    void SetReset(ShopResetLine line);
    void SetResetPrice(bool shown, string price, string originalPrice);
    /// <summary>The seconds to the next restock and between two of them: the bar runs down by itself.</summary>
    void SetTimer(uint left, uint interval);
    /// <summary>The restock time is over: the bar stands at its end until the next <see cref="SetTimer"/>.</summary>
    void EndTimer();
    /// <summary>Called each frame while the shop is open: moves the restock gauge on.</summary>
    void Tick();

    /// <summary>The "new" mark of a tab.</summary>
    void SetNew(int group, bool on);
    /// <summary>The category column; the window selects the line it shows first and reports it as a click on it does, by its
    /// place in <paramref name="rows"/> (-1 without a line).</summary>
    void SetCategories(IReadOnlyList<ShopCategoryRow> rows);
    void SetProducts(IReadOnlyList<ShopRow> rows, bool shuffled);
    void AddProduct(ShopRow row);
    /// <summary>Lists a product anew at its place, found by its kind and serial: the list can have changed since the purchase was
    /// asked for. Nothing when it is not listed.</summary>
    void UpdateProduct(ShopRow row);
    /// <summary>Takes a product off the list by its serial.</summary>
    void RemoveProduct(int serial);

    string SearchText { get; }
    bool SearchFocused { get; }
    void ClearSearch();

    /// <summary>The coins of a capsule shop: html with the coin's picture, or the plain count beside the window's own.</summary>
    void SetCoins(string text);
    /// <summary>Whether this data set's window draws the coin itself, so its count is plain.</summary>
    bool OwnCoinIcon { get; set; }
    /// <summary>The player's figure and its pose buttons.</summary>
    void ShowAvatar(bool on);
    void SetPoses(bool shown);
    void SetMainItemsButton(bool shown);
    /// <summary>A worn item beside the figure: its slot number, the slot's members and its tooltip.</summary>
    void SetWorn(int slot, List<(string Name, object Value)> members, Func<AsTooltip> tooltip);
    void RemoveWorn(int slot);
    void ClearWorn();
}
