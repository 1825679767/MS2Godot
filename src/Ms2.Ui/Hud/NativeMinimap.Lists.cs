using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>A portrait in the minimap's row of players.</summary>
public sealed class MinimapPlayer
{
    /// <summary>The character id as the movie has it, a text.</summary>
    public string CharacterId { get; internal init; }
    public string Image { get; internal set; }
    public AsTooltip Tooltip { get; internal set; }
}

/// <summary>A row of the channel list or of the icon list, or a part of the channel list's scroll bar.</summary>
public sealed class MinimapRow
{
    /// <summary>The channel's number, or the layer's.</summary>
    public int Id { get; internal init; }
    /// <summary>Its place in the list, from 0.</summary>
    public int Index { get; internal set; }
    public string Text { get; internal set; } = "";
    /// <summary>What the button shows once it is chosen.</summary>
    internal string Chosen { get; set; } = "";
    /// <summary>The icon list: the layer's name, the end of its icon's name and whether it shows.</summary>
    public string Layer { get; internal init; }
    public string Icon { get; internal init; }
    public bool On { get; internal set; }
    public ScrollPart Scroll { get; internal init; }
    /// <summary>The icon list: how wide the row is, once it was measured.</summary>
    internal double Wide = double.NaN;
}

// the row of players and the two lists
public sealed partial class NativeMinimap
{
    // ---- players

    public List<MinimapPlayer> Players { get; } = new();
    /// <summary>The first shown row of them.</summary>
    public int FirstPlayerRow { get; private set; }
    public int PlayersInRow => Math.Max(1, (int)((Width - PlayersLess + 1) / PlayerStep));
    int PlayerRows => (Players.Count + PlayersInRow - 1) / PlayersInRow;

    void ScrollPlayers(int by)
    {
        int first = Math.Clamp(FirstPlayerRow + by, 0, Math.Max(0, PlayerRows - 1));
        if (first == FirstPlayerRow) return;
        FirstPlayerRow = first;
        Mark(Marks.Players);
        HitsChanged();
    }

    RectD PlaceOf(MinimapPlayer p)
    {
        int i = Players.IndexOf(p), row = i / PlayersInRow - FirstPlayerRow;
        return i < 0 || row != 0 || !HasPlayerRow ? Nowhere : new RectD(PlayersX + i % PlayersInRow * PlayerStep, PlayersY, PlayerSize, PlayerSize);
    }

    MinimapPlayer PlayerAt(double x, double y)
    {
        int column = (int)Math.Floor((x - PlayersX) / PlayerStep), i = FirstPlayerRow * PlayersInRow + column;
        return column >= 0 && column < PlayersInRow && i < Players.Count && In(PlaceOf(Players[i]), x, y) ? Players[i] : null;
    }

    void PlayersChanged()
    {
        ScrollPlayers(0);
        Mark(Marks.Players);
        if (mouseInside) HitsChanged();
    }

    // ---- the lists

    /// <summary>The button whose list is open (<see cref="Channel"/>, <see cref="Search"/>), null for none.</summary>
    public Part Open { get; private set; }
    public List<MinimapRow> ChannelRows { get; } = new();
    public List<MinimapRow> IconRows { get; } = new();
    /// <summary>The chosen channel's place in the list.</summary>
    public int SelectedRow { get; private set; }
    /// <summary>The bar of the channel list; its thumb is half the track, however long the list is.</summary>
    public ListScroll Channels { get; } = new() { MinThumb = ChannelTrack / 2, MaxThumb = ChannelTrack / 2 };
    const double ChannelTrack = MostChannels * RowHeight + 2 - 2 * ScrollArrow;

    public const int MostChannels = 10;
    public const double RowHeight = 26, IconRowStep = 28, ScrollArrow = 25, ScrollWidth = 24;
    /// <summary>A row of the channel list alone, and beside the scroll bar.</summary>
    public const double RowWidth = 150, RowBesideScroll = 126;
    const double ChannelListX = -1, ChannelListY = 28, ChannelListWidth = 160, ChannelRowInset = 5, ScrollX = 131,
        IconListRight = 6, IconListY = 26, IconRowInset = 6, IconRowLess = 67;

    static readonly MinimapRow[] ScrollRows = Enum.GetValues<ScrollPart>().Select(p => new MinimapRow { Scroll = p }).ToArray();
    static readonly MinimapRow Between = new() { Index = -1 };

    /// <summary>How wide the words of a row of the icon list are drawn: each row is as wide as its words, the list as its widest row.</summary>
    public Func<string, double> RowWordsWide
    {
        get => rowWordsWide;
        set { rowWordsWide = value; foreach (var r in IconRows) r.Wide = double.NaN; }
    }
    Func<string, double> rowWordsWide = static _ => 116;

    double IconRowWidth(MinimapRow r) => double.IsNaN(r.Wide) ? r.Wide = Math.Ceiling(rowWordsWide(r.Text) + IconRowLess) : r.Wide;

    double IconListWidth()
    {
        double w = 0;
        foreach (var r in IconRows) w = Math.Max(w, IconRowWidth(r));
        return w;
    }

    /// <summary>The button whose list is to be seen: a closed channel list is on its way up for a few frames.</summary>
    public Part Shown => Open ?? (listGoes ? Channel : null);
    bool listGoes;

    public RectD ListPlace => Shown == Channel
        ? new RectD(ChannelListX, ChannelListY, ChannelListWidth, Math.Min(ChannelRows.Count, MostChannels) * RowHeight + 12)
        : Open == Search && IconListWidth() is var wide ? new RectD(Width - IconListRight - wide, IconListY, wide, IconRows.Count * IconRowStep + 14) : Nowhere;

    public RectD PlaceOf(MinimapRow r)
    {
        var list = ListPlace;
        if (r.Scroll != ScrollPart.None || r.Index < 0) return Nowhere;
        if (Open == Search) return new RectD(list.X + IconRowInset, list.Y + IconRowInset + r.Index * IconRowStep, Math.Min(IconRowWidth(r), list.W - IconRowInset), RowHeight);
        int shown = r.Index - Channels.First;
        return shown < 0 || shown >= MostChannels ? Nowhere : new RectD(list.X + ChannelRowInset, list.Y + ChannelRowInset + shown * RowHeight, Channels.Last > 0 ? RowBesideScroll : RowWidth, RowHeight);
    }

    MinimapRow ListAt(double x, double y)
    {
        if (Open == null || !In(ListPlace, x, y)) return null;
        if (Open == Channel && Channels.Last > 0 && Channels.PartAt(x, y) is var part and not ScrollPart.None) return ScrollRows[(int)part];
        foreach (var r in Open == Channel ? ChannelRows : IconRows) if (In(PlaceOf(r), x, y)) return r;
        return Between;
    }

    ScrollPart ScrollPartUnderMouse()
    {
        var (x, y) = Mouse();
        return Open == Channel ? Channels.PartAt(x, y) : ScrollPart.None;
    }

    /// <summary>Opens the button's list, or closes it.</summary>
    void Toggle(Part button)
    {
        bool open = Open != button;
        CloseList();
        if (!open || button == Channel && ChannelRows.Count == 0) return;
        (Open, listGoes, ListFrame, listMs) = (button, false, 0, 0);
        if (button == Channel) { PlaceScroll(); Channels.MoveTo(SelectedRow - MostChannels + 1); }
        ListChanged();
        if (button == Channel) owner.ChannelListShown();
    }

    void CloseList()
    {
        if (Open == null) return;
        listGoes = Open == Channel && !Minimized;
        (Open, ListFrame, listMs) = (null, ListFrames, ListFrames * FrameMs);
        Channels.Release();
        ListChanged();
    }

    /// <summary>The channels are built again: an open list closes, or stays for an answer to its own opening.</summary>
    internal void KeepList(bool keep, Action build)
    {
        if (!keep) { if (Open == Channel) CloseList(); }
        build();
    }

    void ListChanged()
    {
        Mark(Marks.List | Marks.Buttons);
        HitsChanged();
        if (mouseInside) Hover();
    }

    void PlaceScroll()
    {
        int shown = Math.Min(ChannelRows.Count, MostChannels);
        Channels.Place(ChannelListX + ScrollX, ChannelListY + ChannelRowInset, ScrollWidth, ScrollArrow, shown * RowHeight + 2 - 2 * ScrollArrow);
        Channels.SetRows(ChannelRows.Count, shown);
    }

    void Pick(MinimapRow r)
    {
        if (r.Scroll != ScrollPart.None || r.Index < 0) return;
        if (r.Layer == null)
        {
            CloseList();
            if (r.Index == SelectedRow) return;
            Select(r.Index);
            Send("OnChangeChannel", r.Id);
            return;
        }
        r.On = !r.On;
        ShowLayer(r.Layer, r.On);
        Mark(Marks.List);
        Send("OnCheckIcon", r.Layer, r.On);
    }

    void Select(int row)
    {
        SelectedRow = row;
        ChannelText = row >= 0 && row < ChannelRows.Count ? ChannelRows[row].Chosen : "";
        Mark(Marks.Titles | Marks.List);
    }

    void ShowLayer(string layer, bool on)
    {
        int i = Array.IndexOf(Layers, layer);
        if (i < 0 || layerShown[i] == on) return;
        layerShown[i] = on;
        hoverStale = true;
        Mark(Marks.Order);
    }
}
