using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// HomeBlockManager (homeblockmanager.cpp): the home blocks the server lists (HomeBlock 0x138) and their sends
/// (SendOp::HomeBlock 0xC1). Two maps like the client's: by id (m_byId, a std::map, so the list runs in id order) and by
/// character id (m_byAccount, keyed on m_28); an insert keeps an entry already there. The UIBuddyEventDispatcher calls
/// slot12 (added), slot13 (memo) and slot14 (removed) are <see cref="Added"/>, <see cref="MemoChanged"/> and
/// <see cref="Removed"/>.
/// </summary>
public sealed class HomeBlockBook
{
    sealed class Row
    {
        public HomeBlockEntry Entry;
        public string Memo;
    }

    readonly SortedDictionary<ulong, Row> byId = new();
    readonly Dictionary<long, Row> byCharacter = new();

    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>The text to draw for a player's name in a line, notice or box (streamer mode's label, <see cref="UiModel.ShownName"/>).
    /// The book, its answers and the dialogs' refreshes keep the name.</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>ShowSystemNotice(text, 1, 1): HomeMessage(id, 1, 1, name) and FUN_141275260(id, 1, 1).</summary>
    public event Action<string> Notice;
    public event Action<long> Added;
    public event Action<long> MemoChanged;
    public event Action Removed;

    public int Count => byId.Count;

    /// <summary>OnPacket (@0x140a46b90).</summary>
    public void Apply(HomeBlockPacket packet)
    {
        switch (packet)
        {
            case HomeBlockPacket.List l:
                // FUN_140a46c60: inserts without a notice.
                foreach (var e in l.Entries) Insert(e);
                break;
            case HomeBlockPacket.Added a:
                // OnAdd -> FUN_140a479a0: insert, HomeMessage(0xd57, name), slot12(id).
                Insert(a.Entry);
                Notice?.Invoke(F(0xd57, a.Entry.Name ?? ""));
                Added?.Invoke(a.Entry.Id);
                break;
            case HomeBlockPacket.Removed r:
            {
                // OnRemove -> FUN_140a47b30: id 0 or an unknown id does nothing.
                if (r.Id == 0 || !byId.TryGetValue(unchecked((ulong) r.Id), out var row)) break;
                byId.Remove(unchecked((ulong) row.Entry.Id));
                byCharacter.Remove(row.Entry.CharacterId);
                Notice?.Invoke(F(0xd58, row.Entry.Name ?? ""));
                Removed?.Invoke();
                break;
            }
            case HomeBlockPacket.MemoChanged m:
            {
                // FUN_140a47130: HomeMessage(0xd59, name) before the memo is set, then slot13(id).
                if (m.Id == 0 || !byId.TryGetValue(unchecked((ulong) m.Id), out var row) || row == null) break;
                Notice?.Invoke(F(0xd59, row.Entry.Name ?? ""));
                row.Memo = m.Memo ?? "";
                MemoChanged?.Invoke(row.Entry.Id);
                break;
            }
            case HomeBlockPacket.Result res:
                // OnResult: 0..6 are 0xd5a..0xd60.
                if (res.Code is >= 0 and <= 6) Notice?.Invoke(Common(0xd5a + res.Code) ?? "");
                break;
        }
    }

    void Insert(HomeBlockEntry e)
    {
        var row = new Row { Entry = e, Memo = e.Memo ?? "" };
        byId.TryAdd(unchecked((ulong) e.Id), row);
        byCharacter.TryAdd(e.CharacterId, row);
    }

    string F(int id, string name) => ClientFormat.Format(Common(id) ?? "", ShownName(name));

    /// <summary>FindById (@0x140a47490) as its community row; FindBuddyById (@0x140a477f0).</summary>
    public BuddyInfo FindBuddyById(long id) => byId.TryGetValue(unchecked((ulong) id), out var r) ? r.Entry.ToBuddy(r.Memo) : null;
    /// <summary>FindById (@0x140a47490): the entry, null for none.</summary>
    public HomeBlockEntry FindById(long id) => byId.TryGetValue(unchecked((ulong) id), out var r) ? r.Entry with { Memo = r.Memo } : null;
    /// <summary>FindByAccountId (@0x140a47580): keyed on the character id (m_28).</summary>
    public HomeBlockEntry FindByCharacterId(long characterId) => byCharacter.TryGetValue(characterId, out var r) ? r.Entry with { Memo = r.Memo } : null;
    /// <summary>FUN_140a47670: every entry as its community row, in id order.</summary>
    public List<BuddyInfo> Buddies() => byId.Values.Select(r => r.Entry.ToBuddy(r.Memo)).ToList();
    /// <summary>Clear (@0x140a47940), at the character select.</summary>
    public void Clear() { byId.Clear(); byCharacter.Clear(); }

    /// <summary>FUN_140a46f00(id, memo): mode 2.</summary>
    public void RequestAdd(long id, string memo) => Send(HomeBlockRequest.Add(id, memo));
    /// <summary>RequestRemove (@0x140a47060): mode 3.</summary>
    public void RequestRemove(long id) => Send(HomeBlockRequest.Remove(id));
    /// <summary>FUN_140a47c80(id, memo): mode 5.</summary>
    public void RequestMemo(long id, string memo) => Send(HomeBlockRequest.EditMemo(id, memo));
}
