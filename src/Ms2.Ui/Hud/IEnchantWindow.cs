using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>One stat an enchant raises. <paramref name="Before"/> is null where the name text holds the value (KMS).</summary>
public sealed record EnchantOptionLine(string Name, string Before, string After);

/// <summary>A slot of the window by its binding, with its count text.</summary>
public sealed record EnchantSlotLine(string Binding, string Count);

/// <summary>What the enchant window shows of the chosen item. A null field says nothing: an update carries only what it changes.</summary>
public sealed class EnchantInfo
{
    public const string PlainFrame = "Enchant", FailStackFrame = "EnchantFailStack", GaugeFrame = "EnchantExpGauge";

    public uint? Id;
    /// <summary>In its rank's colour (html).</summary>
    public string ItemName;
    /// <summary>The chance, with a second line while a rate event runs.</summary>
    public string Prop;
    public string Desc;                // what a failure does to an item that can break; neither data set has words for it, so the drawn windows leave it out
    public long? Uid;
    public string Frame;
    public string SaleDesc;
    public List<EnchantOptionLine> Options;
    public string EnchantItem;
    public List<EnchantSlotLine> Ingredients;
    /// <summary>The meso the missing onyx costs, "" for none.</summary>
    public string Fee;
    public EnchantSlotLine EquipIngredient;
    /// <summary>The uids of the equipment put in.</summary>
    public IReadOnlyList<long> EquipList;
    public (int Current, int Maximum)? FailStack;
    public int? ExpPercent;
    public string ExpText;

    /// <summary>The object the movie's methods take.</summary>
    public AsObject ToAs(UiHost host)
    {
        var m = new List<(string, object)>();
        void Add(string key, object value) { if (value != null) m.Add((key, value)); }
        AsObject Slot(EnchantSlotLine s) => host.Obj(("binding", s.Binding), ("countText", s.Count));
        if (Id is { } id) m.Add(("id", id));
        Add("itemName", ItemName);
        Add("prop", Prop);
        Add("desc", Desc);
        if (Uid is { } uid) m.Add(("guid", uid.ToString(CultureInfo.InvariantCulture)));
        Add("frame", Frame);
        Add("saleDesc", SaleDesc);
        if (Options != null)
        {
            var list = new List<object>(Options.Count);
            foreach (var o in Options)
                list.Add(o.Before == null ? host.Obj(("statName", o.Name), ("afterStat", o.After))
                    : host.Obj(("statName", o.Name), ("prevStat", o.Before), ("afterStat", o.After)));
            m.Add(("options", list));
        }
        Add("enchantItem", EnchantItem);
        if (Ingredients != null)
        {
            var list = new List<object>(Ingredients.Count);
            foreach (var s in Ingredients) list.Add(Slot(s));
            m.Add(("ingredient", list));
        }
        Add("enchantFee", Fee);
        if (EquipIngredient != null) m.Add(("equipIngredient", Slot(EquipIngredient)));
        if (EquipList != null)
        {
            var uids = new List<object>(EquipList.Count);
            foreach (long u in EquipList) uids.Add(MailTexts.IdText(u));   // FUN_141b71910: the uid as the slot's itemGUID text
            m.Add(("equipList", uids));
        }
        if (FailStack is { } f) m.Add(("failStack", host.Obj(("current", f.Current), ("maximum", f.Maximum))));
        if (ExpPercent is { } p) m.Add(("expPercent", p));
        Add("expText", ExpText);
        return host.Obj(m.ToArray());
    }
}

/// <summary>What the server's answer to an enchant shows.</summary>
public sealed class EnchantResult
{
    public bool Success;
    public string ItemName, Binding;
    /// <summary>The level changed.</summary>
    public bool Diff;
    /// <summary>"+N" in the rank's colour (html).</summary>
    public string PrevLevel, CurLevel;
    /// <summary>A success's stats, null for a failure.</summary>
    public List<string> Stats;
    /// <summary>What a failure gives, null for a success.</summary>
    public string FailDesc;
    /// <summary>A failure a protector took.</summary>
    public bool Protect;

    /// <summary>The object of the movie's setEnchantResult.</summary>
    public AsObject ToAs(UiHost host)
    {
        var m = new List<(string, object)> { ("success", Success ? 1 : 0) };
        if (ItemName != null) { m.Add(("itemName", ItemName)); m.Add(("binding", Binding)); }
        m.Add(("diff", Diff));
        m.Add(("prevLevel", PrevLevel));
        m.Add(("curLevel", CurLevel));
        if (Success) m.Add(("enchantStat", string.Join(",", Stats)));
        else { m.Add(("failDesc", FailDesc)); m.Add(("protect", Protect ? 1 : 0)); }
        return host.Obj(m.ToArray());
    }
}

/// <summary>The enchant window drawn without its movie: what <see cref="ItemEnchantDialogController"/> tells it. The window answers through
/// the same callbacks as the movie.</summary>
public interface IEnchantWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    AsObject Open(UiHost host);
    /// <summary>The window covers the whole stage (a phone's), also with a talk open.</summary>
    bool CoversStage => false;
    /// <summary>The window is empty and waits for an item.</summary>
    void Start(int mode);
    /// <summary>The items that can be enchanted, by their slot bindings.</summary>
    void SetItems(IReadOnlyList<string> bindings);
    /// <summary>The equipment that can be put in, by its slot bindings.</summary>
    void SetIngredients(IReadOnlyList<string> bindings);
    /// <summary>The server answered for an item; null: only the panel's motion plays, over what it shows.</summary>
    void Show(EnchantInfo info);
    /// <summary>The chance, the charges and the equipment put in have changed.</summary>
    void Update(EnchantInfo info);
    /// <summary>The peachy gauge has changed; <paramref name="up"/> when it has grown.</summary>
    void Charge(EnchantInfo info, bool up);
    /// <summary>The server's answer: the film starts.</summary>
    void Result(EnchantResult result);
    /// <summary>The chosen item is taken out.</summary>
    void Reset();
    /// <summary>A slot's item or count is filled again.</summary>
    void SlotChanged(string binding);
    /// <summary>The key that closes windows: true when the window has taken it. The desktop's does nothing, it goes with the talk.</summary>
    bool StepBack() => false;
    /// <summary>What the server gave back is on the talk's reward page, which a window over the whole screen hides.</summary>
    void Reward(string text, long merets) { }
}
