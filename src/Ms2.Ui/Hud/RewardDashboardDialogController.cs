using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The field rewards window (type name "RewardDashboardDialog", movie uirewarddashboarddialog), which only the data of an extended
/// server has: the fields of <see cref="FieldRewardBook"/> by level band on the left, the picked field's name, level, time, drops
/// left and items with their amounts on the right. The movie is a boss reward preview (BossRewardPreviewDialog) with the list
/// added, so its bag is <see cref="BossRewardPreviewDialogController"/>'s. The game menu's "fieldrewards" entry toggles it.
/// </summary>
public sealed class RewardDashboardDialogController : UiController
{
    public const string Name = "RewardDashboardDialog";
    public const string MovieName = "uirewarddashboarddialog";
    public override string Movie => MovieName;
    protected override string EntityMethod => "alignment";
    public override string TypeName => Name;

    /// <summary>The game menu entry's m_isEnabled (<see cref="GameMenuDef.EnabledBy"/>): <see cref="Offered"/>.</summary>
    public const string OfferedName = "RewardDashboardDialog::Offered";

    /// <summary>Whether the entry and the window are there: offline (null), or on a game connection to a server of the extended dialect. The
    /// same data on any other server has no rewards to show. That the data names the entry and has the movie is <see cref="GameMenuTable"/>'s check.</summary>
    public static bool Offered(bool? extendedServer) => extendedServer != false;

    /// <summary>The level the last, open ended band starts at.</summary>
    public const int OpenBand = 70;

    public FieldRewardBook Book;
    /// <summary>A map's level (&lt;drop maplevel&gt;), 0 for a map without one: such a map is not listed.</summary>
    public Func<int, int> MapLevel = _ => 0;

    /// <summary>The picked map, kept over a close; -1 for none.</summary>
    public int SelectedMap { get; private set; } = -1;

    readonly List<string> slots = new();
    readonly List<Item> items = new();
    readonly List<int> amounts = new();
    FieldRewardBook watched;
    int bagMap = -1;      // the map the bag shows, -1 for none

    public IReadOnlyList<Item> Items => items;
    public IReadOnlyList<int> Amounts => amounts;
    public IReadOnlyList<string> Slots => slots;

    /// <summary>A level's band: tens from 1-9 up, 70 and more one band without an upper level (0).</summary>
    public static (int Min, int Max) Band(int level)
    {
        if (level >= OpenBand) return (OpenBand, 0);
        int ten = level / 10 * 10;
        return (ten == 0 ? 1 : ten, ten + 9);
    }

    /// <summary>The listed fields in the order of their level (of one level: the packet's order), each with its band.</summary>
    public List<(FieldRewardField Field, (int Min, int Max) Band)> Listed()
    {
        if (Book == null) return new();
        return Book.Fields.Select(f => (Field: f, Level: MapLevel(f.MapId))).Where(e => e.Level > 0)
            .OrderBy(e => e.Level).Select(e => (e.Field, Band(e.Level))).ToList();
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Watch(Book);
        FillList();
    }

    /// <summary>The HUD goes with its windows still open (no unload runs then): the session's book no longer calls this controller.</summary>
    public void Unwatch() => Watch(null);

    void Watch(FieldRewardBook book)
    {
        if (watched != null) watched.Changed -= OnChanged;
        watched = book;
        if (watched != null) watched.Changed += OnChanged;
    }

    /// <summary>A new snapshot fills the list again; an update only the picked field's numbers.</summary>
    void OnChanged(int mapId)
    {
        if (mapId < 0) FillList();
        else if (mapId == SelectedMap) ShowNumbers(mapId);
    }

    /// <summary>An update changes amounts and drops, never the items: the slots stay as they are, so an item's tooltip stays up.</summary>
    void ShowNumbers(int mapId)
    {
        if (Host?.Entity == null) return;
        if (bagMap != mapId || Book?.Find(mapId) is not { } f) { ShowField(mapId); return; }
        SetInfo(f, MapLevel(mapId));
        for (int i = 0; i < items.Count; i++)
            foreach (var e in f.Items)
                if (e.ItemId == items[i].ItemId) amounts[i] = e.Amount;
        Host.Invoke(Host.Entity, "setAmounts", amounts);
    }

    /// <summary>setFieldList: a heading row (id -1) per band, then its maps, and the picked map. The movie picks that map, or the first
    /// one, and calls OnSelectField back.</summary>
    void FillList()
    {
        if (Host?.Entity == null) return;
        var rows = new List<object>();
        (int, int)? band = null;
        foreach (var (field, b) in Listed())
        {
            if (band != b) rows.Add(Row(("id", -1), ("levelMin", b.Min), ("levelMax", b.Max)));
            band = b;
            rows.Add(Row(("id", field.MapId), ("label", Model.Tables.MapName(field.MapId) ?? "")));
        }
        Host.Invoke(Host.Entity, "setFieldList", rows, SelectedMap);
        if (rows.Count > 0) return;
        SelectedMap = -1;
        ClearField();
    }

    static Dictionary<string, object> Row(params (string Key, object Value)[] members) => members.ToDictionary(m => m.Key, m => m.Value);

    /// <summary>setFieldInfo, the bag and setAmounts of one map; a map that is not in the snapshot or has no level clears the side.</summary>
    void ShowField(int mapId)
    {
        if (Host?.Entity == null) return;
        SelectedMap = mapId;
        int level = MapLevel(mapId);
        if (Book?.Find(mapId) is not { } f || level <= 0) { ClearField(); return; }
        SetInfo(f, level);
        FillBag(f.Items);
        bagMap = mapId;
        Host.Invoke(Host.Entity, "setAmounts", amounts);
    }

    void SetInfo(FieldRewardField f, int level)
    {
        var band = Band(level);
        Host.Invoke(Host.Entity, "setFieldInfo", Row(("mapId", f.MapId), ("name", Model.Tables.MapName(f.MapId) ?? ""),
            ("levelMin", band.Min), ("levelMax", band.Max), ("secondsLeft", Book.SecondsLeft), ("dropsLeft", f.DropsLeft),
            ("nextRefillSeconds", Book.NextRefillSeconds), ("refills", Book.Refills), ("refilled", Book.Refilled)));
    }

    void ClearField()
    {
        Host.Invoke(Host.Entity, "clearField");
        FillBag(Array.Empty<FieldRewardItem>());
    }

    /// <summary>The bag of 18 slots over the items that can be made, and their amounts; an item without data takes no slot. The root's
    /// rewardId binds the slots.</summary>
    void FillBag(IReadOnlyList<FieldRewardItem> list)
    {
        ClearBag();
        foreach (var e in list)
        {
            if (Item.Create(Model.Tables.Items, e.ItemId, e.Rarity) is not { } item) continue;
            item.LimitTrades(e.TradeCount);
            items.Add(item);
            amounts.Add(e.Amount);
        }
        for (int i = 0; i < BossRewardPreviewDialogController.SlotCount; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{Name}.{i}");
            Model.ItemSlots[name] = new ItemInfoSlot(name, i < items.Count ? items[i] : null, i,
                BossRewardPreviewDialogController.IconType, BossRewardPreviewDialogController.Flags);
            slots.Add(name);
        }
        Host.Set(Host.Entity, "rewardId", Name);
    }

    void ClearBag()
    {
        foreach (var n in slots) Model?.UnregisterItemSlot(n);
        slots.Clear();
        items.Clear();
        amounts.Clear();
        bagMap = -1;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == Name ? slots : Array.Empty<string>();

    public override bool OnCallback(string name, object[] args)
    {
        if (name == "OnSelectField")
        {
            if (args.Length > 0 && args[0] is int or uint or double) ShowField(Rt.ToInt32(args[0]));
            return true;
        }
        return name == "OnClockTick" || base.OnCallback(name, args);   // once a second; the changes come by event here
    }

    protected internal override void OnUnload()
    {
        Watch(null);
        ClearBag();
        base.OnUnload();
    }
}
