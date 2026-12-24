using Ms2.Formats.Text;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// CDynamicBanWordManager (commonfiles/dynamicbanwordmanager.cpp): the ban words the running server gives, beside the data's own
/// tables. Only a received chat line passes them (UIMessengerBrowser::vfunc_84, uimessenger.cpp:2842-2851). The original keeps
/// the list as long as the program runs; ours belongs to the session, so another server's words never stay, and a server that
/// knows its version sends it again.
/// </summary>
public sealed class DynamicBanWords
{
    readonly SortedDictionary<int, DynamicBanwordMessage.Entry> byId = new();   // the client's map walks by id
    BanWordFilter filter;

    /// <summary>GetCurrentVersion (@0x14034a1b0): 0 without a list.</summary>
    public long Version { get; private set; }
    public int Count => byId.Count;

    /// <summary>Read (@0x14034a2c0): mode 0 drops the list, 1 replaces it, 2 changes the held one word by word.</summary>
    public void Apply(DynamicBanwordMessage m)
    {
        switch (m.Mode)
        {
            case DynamicBanwordMessage.Clear:
                Clear();
                break;
            case DynamicBanwordMessage.Load:
                byId.Clear();
                foreach (var e in m.Entries) byId[e.Id] = e;
                Build(m.Version, m.Entries);   // in the packet's order: of two entries with one word the later one counts
                break;
            case DynamicBanwordMessage.Change:
                foreach (var e in m.Entries)
                    if (e.Change == DynamicBanwordMessage.Remove) byId.Remove(e.Id);
                    else if (e.Change == DynamicBanwordMessage.Set) byId[e.Id] = e;
                Build(m.Version, byId.Values);
                break;
        }
    }

    public void Clear()
    {
        byId.Clear();
        filter = null;
        Version = 0;
    }

    /// <summary>FUN_140349d00 (@0x140349d00): a mask entry gives its replacement, or a '*' for each letter without one; any other
    /// type gives none, which hides the line.</summary>
    void Build(long version, IEnumerable<DynamicBanwordMessage.Entry> entries)
    {
        filter = new BanWordFilter();
        Version = version;
        foreach (var e in entries)
            filter.Insert(e.Word, e.Type != DynamicBanwordMessage.Mask ? ""
                : string.IsNullOrEmpty(e.Replacement) ? new string('*', e.Word?.Length ?? 0) : e.Replacement);
    }

    /// <summary>FilterText (@0x14034a230): the line to show, null for a line that is not shown.</summary>
    public string Filter(string text) =>
        filter == null ? text : filter.Filter(text, out string shown) == BanWordFilter.Result.Dropped ? null : shown;
}
