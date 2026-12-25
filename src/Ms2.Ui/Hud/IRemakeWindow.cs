using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The answer the attribute window waits for.</summary>
public enum RemakeWait { None, Open, Select, Remake }

/// <summary>What the attribute window shows of the chosen item.</summary>
public sealed class RemakeInfo
{
    /// <summary>In its rank's colour (html).</summary>
    public string ItemName;
    /// <summary>How often the item's attributes were changed.</summary>
    public string Count;
    public string EnchantItem;
    public string SaleDesc;
    public List<EnchantSlotLine> Ingredients = new();
    /// <summary>The meso the missing crystal fragments cost, null for none.</summary>
    public string Fee;
    /// <summary>The bonus attributes, one row each (html).</summary>
    public string Option;
    public uint OptionCount;
    public long Uid;
    /// <summary>One attribute of this kind of item can be kept.</summary>
    public bool EnableLock;

    /// <summary>The object the movie's playEnchant takes.</summary>
    public AsObject ToAs(UiHost host)
    {
        var m = new List<(string, object)>
        {
            ("itemName", ItemName), ("remakeCount", Count), ("enchantItem", EnchantItem), ("saleDesc", SaleDesc),
            ("ingredient", Ingredients.ConvertAll(s => (object)host.Obj(("binding", s.Binding), ("countText", s.Count)))),
        };
        if (Fee != null) m.Add(("remakeFee", Fee));
        m.Add(("option", Option));
        m.Add(("optionCount", OptionCount));
        m.Add(("guid", Uid.ToString(CultureInfo.InvariantCulture)));              // FUN_140719530
        m.Add(("enableLock", EnableLock));
        return host.Obj(m.ToArray());
    }
}

/// <summary>What the server's answer to a change shows: the attributes before and after, of which one set is kept.</summary>
public sealed class RemakeResult
{
    public string ItemName, Count, Binding, Before, After;
    public long Uid;
    /// <summary>How many attributes each set has; the movie isn't told.</summary>
    public uint BeforeCount, AfterCount;

    /// <summary>The object of the movie's setEnchantResult.</summary>
    public AsObject ToAs(UiHost host) => host.Obj(("itemName", ItemName), ("remakeCount", Count), ("binding", Binding),
        ("remakeStat0", Before), ("remakeStat1", After), ("selectedStatIndex", 0));
}

/// <summary>The attributes the item has now.</summary>
public sealed class RemakeFinal
{
    public string Text, Binding;
    /// <summary>How many attributes it has; the movie isn't told.</summary>
    public uint OptionCount;

    /// <summary>The object of the movie's selectComplete.</summary>
    public AsObject ToAs(UiHost host) => host.Obj(("remakeStatFinal", Text), ("binding", Binding));
}

/// <summary>The attribute window drawn without its movie: what <see cref="ItemRemakeOptionDialogController"/> tells it. The window
/// answers through the same callbacks as the movie.</summary>
public interface IRemakeWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    AsObject Open(UiHost host);
    /// <summary>The window covers the whole stage (a phone's), also with a talk open.</summary>
    bool CoversStage => false;
    /// <summary>The window is empty and waits for an item.</summary>
    void Start();
    /// <summary>The items whose attributes can be changed, by their slot bindings.</summary>
    void SetItems(IReadOnlyList<string> bindings);
    /// <summary>The server answered for an item.</summary>
    void Show(RemakeInfo info);
    /// <summary>What is held of the materials has changed.</summary>
    void Update(RemakeInfo info);
    /// <summary>The server's answer, or the one left from before the window opened: the film starts.</summary>
    void Result(RemakeResult result);
    /// <summary>One set is kept.</summary>
    void Applied(RemakeFinal final);
    /// <summary>The chosen item is taken out.</summary>
    void Reset();
    /// <summary>A slot's item is filled again.</summary>
    void SlotChanged(string binding);
    /// <summary>The key that closes windows: true when the window has taken it.</summary>
    bool StepBack() => false;
}
