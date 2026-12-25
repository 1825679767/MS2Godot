using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// A window at the smith's laid out for fingers, in the three parts all of them have: the item with its values left, the items to choose
/// from in the middle, and what the work takes with the large button under it at the right thumb. Holding a slot shows its item.
/// </summary>
public abstract class PhoneUpgradeWindow : PhoneWindow
{
    /// <summary>The width it needs at the reference height between the safe edges.</summary>
    public const int LayoutWidth = ItemWidth + ItemsLeast + MaterialsWidth + 2 * 16;
    const int ItemWidth = 904, ItemsLeast = 800, MaterialsWidth = 760;
    /// <summary>The numbers of the materials' slots, after every number a slot of a list can have.</summary>
    const int MaterialSlot = 10000;
    /// <summary>All pictures of the client the window shows, to be made before it opens.</summary>
    public static readonly string[] Pictures = Array.Empty<string>();

    protected readonly PhoneArea item, items, materials;
    public PhoneArea Item => item;
    public PhoneArea Items => items;
    public PhoneArea Materials => materials;

    public Func<string, string> Translate = static key => key;
    /// <summary>The tooltip of a slot's item; null without one.</summary>
    public Func<string, IReadOnlyDictionary<string, object>> Tip = static _ => null;
    protected string T(string key) => Translate(key);

    protected readonly PhoneSheet values = new();
    readonly PhoneSheet details = new();

    protected PhoneUpgradeWindow(PhoneKit kit) : base(kit)
    {
        int g = M.Gap, left = M.S(ItemWidth), right = M.S(MaterialsWidth);
        item = AddArea("item", Inside.X, left, true);
        items = AddArea("items", Inside.X + left + g, Inside.W - left - right - 2 * g, true);
        materials = AddArea("materials", Inside.Right - right, right, true);
        int close = M.S(248);
        CloseEdges = new PhoneRect(materials.Box.Right - close, materials.Box.Y, close, materials.Box.H);
    }

    public void Closed() => Rest();

    // ---- the film

    /// <summary>The film of a result stands over the item's half.</summary>
    public abstract bool ShowsFilm { get; }

    /// <summary>Where the film's panel stands and how large: whole, in the middle of the item's half and inside its line.</summary>
    public (PhoneRect Box, double X, double Y, double Scale) FilmPlace
    {
        get
        {
            var box = item.Box.Less(M.S(6));
            double scale = Math.Min(box.W / EnchantWindow.PanelWidth, box.H / EnchantWindow.PanelHeight);
            return (box, box.X + (box.W - scale * EnchantWindow.PanelWidth) / 2, box.Y + (box.H - scale * EnchantWindow.PanelHeight) / 2, scale);
        }
    }

    // ---- changes

    protected void Fill(string binding)
    {
        foreach (var a in Areas)
        {
            foreach (var p in a.Parts) if (p.Binding == binding) MarkSlot(a, p.Slot);
            if (a.List != null) foreach (var p in a.List.Parts) if (p.Binding == binding) MarkSlot(a, p.Slot);
        }
    }

    /// <summary>Back: what is open over the window first, then the window.</summary>
    protected bool TakeBack()
    {
        Back();
        return true;
    }

    // ---- layout

    protected abstract void BuildItem();
    protected abstract void BuildItems();
    protected abstract void BuildMaterials();

    protected override void Build(PhoneArea a)
    {
        if (a == item) BuildItem();
        else if (a == items) BuildItems();
        else if (a == materials) BuildMaterials();
    }

    /// <summary>An area's room down to where the big button of the others ends.</summary>
    protected PhoneRect Whole(PhoneArea a) => ContentOf(a) with { H = FootTop + M.Foot - ContentTop };

    protected static void NoList(PhoneArea a)
    {
        a.List.Clear();
        (a.List.View, a.List.Bar, a.List.Content) = (default, default, 0);
        a.List.Sized();
    }

    /// <summary>The item's slot and name, over a line in a second colour; the room below them.</summary>
    protected PhoneRect Head(string name, string binding)
    {
        var line = PhoneMarkup.Plain(name ?? "", PhoneKit.White);
        values.Name = PhoneMarkup.Text(name ?? "");
        values.NameColor = line.Count > 0 && line[0].Runs.Count > 0 ? line[0].Runs[0].Color : PhoneKit.White;
        (values.Slot, values.Binding) = (0, binding);
        var room = Whole(item);
        item.List.Clear();
        item.List.Bar = default;
        SheetHead(item, values, room with { H = M.Foot });
        Holds(item.Parts[0], binding, tapped: true);
        return new PhoneRect(room.X, room.Y + M.Foot + M.Gap, room.W, room.H - M.Foot - M.Gap);
    }

    /// <summary>The bag's items, in as many whole rows as the area has room for.</summary>
    protected void Bag(IReadOnlyList<string> bindings, Action<long> tap, Func<long, bool> chosen)
    {
        if (bindings.Count == 0) { NoList(items); return; }
        var room = Whole(items);
        int g = M.Gap, rows = Math.Max(1, (int)Math.Floor((room.H + g) / (double)(M.S(188) + g) + 0.02)), cell = (room.H - (rows - 1) * g) / rows;
        Grid(items, room, cell, bindings, tap, chosen);
    }

    protected void Grid(PhoneArea a, PhoneRect room, int cell, IReadOnlyList<string> bindings, Action<long> tap, Func<long, bool> chosen)
    {
        int g = M.Gap, columns = Math.Max(1, (room.W + g) / (cell + g)), wide = columns * (cell + g) - g;
        string area = a.Name;
        Kit.Slots(a.List, room with { X = room.X + (room.W - wide) / 2, W = wide }, columns, cell, bindings.Count, i => area + " " + i,
            i => { if (i < bindings.Count) tap(EnchantWindowState.UidOf(bindings[i])); });
        for (int i = 0; i < a.List.Parts.Count; i++)
        {
            var p = a.List.Parts[i];
            Holds(p, bindings[i], tapped: false);
            p.Chosen = chosen(EnchantWindowState.UidOf(bindings[i]));
        }
        a.List.Bar = a.List.Content > a.List.View.H ? new PhoneRect(a.Box.Right - M.S(11), a.List.View.Y, M.S(6), a.List.View.H) : default;
    }

    /// <summary>The slot shows this item; holding it, or a tap where a tap does nothing else, opens what the item is.</summary>
    void Holds(PhonePart p, string binding, bool tapped)
    {
        p.Binding = binding;
        p.Hold = () => ShowDetails(binding);
        if (tapped) p.Tap = p.Hold;
    }

    int MaterialCell(int places) => Math.Min(M.S(176), (ContentOf(materials).W - (places - 1) * M.Gap) / places);

    /// <summary>What the work takes, each in its place of <paramref name="places"/>, with how much of it the player has; the counts in
    /// letters of one size.</summary>
    protected void MaterialRow(int places, IReadOnlyList<(string Name, int Place, EnchantSlotLine Line)> taken)
    {
        var room = ContentOf(materials);
        int cell = MaterialCell(places), most = M.Text(34), pitch = PhoneKit.LinePitch(most), letters = most;
        // with room to spare every material stands in the middle of its share; else they fill the row
        int share = room.W / places, first = cell + 2 * M.Gap <= share ? (share - cell) / 2 : 0, step = (room.W - cell - 2 * first) / (places - 1);
        // the count keeps clear of its neighbour, and of the edge
        int wider = Math.Min(step - M.Gap, cell + 2 * first - 2 * M.Gap);
        // the count keeps its colours, which tell what is missing
        var counts = new PhoneRun[taken.Count][];
        double Wide(PhoneRun[] runs) => runs.Sum(r => Kit.Width(r.Text, letters));
        for (int i = 0; i < counts.Length; i++)
        {
            var text = PhoneMarkup.Plain(taken[i].Line.Count ?? "", PhoneKit.White);
            counts[i] = text.Count > 0 ? text[0].Runs.ToArray() : Array.Empty<PhoneRun>();
            if (Wide(counts[i]) is var wide && wide > wider) letters = Math.Max(M.Least / 2, (int)(letters * wider / wide));
        }
        for (int i = 0; i < counts.Length; i++)
        {
            var (name, place, line) = taken[i];
            if (line.Binding == null) continue;
            var box = new PhoneRect(room.X + first + place * step, room.Y, cell, cell);
            var p = Kit.SlotAt(name, MaterialSlot + place, box, null);
            Holds(p, line.Binding, tapped: true);
            materials.Parts.Add(p);
            if (counts[i].Length > 0)
                materials.Parts.Add(Kit.Line(name + " count", counts[i], letters, box.X + (int)Math.Round((cell - Wide(counts[i])) / 2), box.Bottom, pitch));
        }
    }

    /// <summary>The price under the materials; where the room below it begins.</summary>
    protected int Fee(string fee, int places)
    {
        var room = ContentOf(materials);
        int y = room.Y + MaterialCell(places) + PhoneKit.LinePitch(M.Text(34));
        materials.Parts.Add(Kit.Text("fee", PhoneMarkup.Text(fee ?? ""), M.Text(38), PhoneKit.White, room.X + room.W / 2, y + M.Text(56) / 2, PhoneAlign.Middle, room.W - 2 * M.Gap));
        return y + M.Text(56);
    }

    // ---- what an item is

    void ShowDetails(string binding)
    {
        if (binding == null || Tip(binding) is not { } tip) return;
        details.Clear();
        ItemSheet.Fill(details, tip, "", "");
        (details.Slot, details.Binding) = (0, binding);
        details.Main = new PhoneKit.Cell("item ok", T("$s_worldmap_setting_ok"), ClosePopup, Look: PhoneLook.Yellow);
        OpenPopup("item", items.Box, () =>
        {
            PopupPanel(items.Box.X, items.Box.Y, items.Box.W, items.Box.H);
            BuildSheet(Popup, details);
        });
    }
}
