using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// One row of the friends window, as <see cref="CommunityController"/> hands it out: the drawn windows read the same rows the
/// movie gets, by the same names.
/// </summary>
public sealed record CommunityRow
{
    /// <summary>The first row of the players nearby: the page of the VIP service, not a player.</summary>
    public bool Vip { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Picture { get; init; } = "";
    /// <summary>Level and job.</summary>
    public string Info { get; init; } = "";
    /// <summary>Channel and map, or why there is none.</summary>
    public string State { get; init; } = "";
    public string Address { get; init; } = "";
    public string TodayMemo { get; init; } = "";
    public string Message { get; init; } = "";
    public string Memo { get; init; } = "";
    public int Trophy { get; init; }
    public bool Offline { get; init; }
    public bool Waiting { get; init; }
    public bool New { get; init; }
    public bool Friend { get; init; }
    public bool Party { get; init; }
    public bool HomeOpen { get; init; }

    public static CommunityRow Of(Dictionary<string, object> row)
    {
        string Text(string key) => row.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";
        bool Set(string key) => row.TryGetValue(key, out var v) && v != null && Rt.ToNumber(v) != 0;
        return new()
        {
            Vip = Set("isVIPGM"),
            Id = Text("buddysn"),
            Name = Text("charname"),
            Picture = Text("imgpath"),
            Info = Text("charinfo"),
            State = Text("state"),
            Address = Text("address"),
            TodayMemo = Text("todaymemo"),
            Message = Text("msg"),
            Memo = Text("memo"),
            Trophy = row.TryGetValue("trophyTotal", out var t) && t != null ? Rt.ToInt32(t) : 0,
            Offline = Set("offline"),
            Waiting = Set("isWaiting"),
            New = Set("isNew"),
            Friend = Set("isBuddy"),
            Party = Set("isParty"),
            HomeOpen = Set("homeVisitEnable"),
        };
    }
}

/// <summary>
/// What <see cref="CommunityController"/> asks of a drawn friends window, in place of the calls into the movie. What the player does
/// comes back under the names of the movie's callbacks.
/// </summary>
public interface ICommunityWindow
{
    AsObject Open(UiHost host);
    bool CoversStage { get; }
    (double Width, double Height) CentredSize { get; }

    /// <summary>Opens on a tab: the window reports the change, which builds the tab's rows.</summary>
    void SelectTab(int tab);
    int RowCount { get; }
    void SetRows(IEnumerable<CommunityRow> rows);
    void AddRow(CommunityRow row);
    void UpdateRow(CommunityRow row);
    void RemoveRow(string id);
    void SetPicture(string id, string path);
    void SetMemo(string id, string memo);
    /// <summary>Starts typing in a blocked player's note; <paramref name="again"/> after the typed one was refused.</summary>
    void EditMemo(string id, bool again);
    /// <summary>Ends the typing in a note as Enter does, which sends it.</summary>
    void EndMemo(string id);
    /// <summary>Escape: the typing in a note ends and the old one stays; false when none is typed.</summary>
    bool DropMemo();
    void SetNew(int tab, bool isNew, int count);
    void SetCount(string text);
}
