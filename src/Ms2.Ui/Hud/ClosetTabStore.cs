using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>One closet tab (UIClosetDialog's CTab: the layer m_1c, the index, the key id m_20, the name and the saved slots).</summary>
public sealed class ClosetTab
{
    public int Index, Layer, KeyId;
    public string Name = "";
    public List<WardrobeSlot> Slots = new();
    /// <summary>CTab::IsEmpty: a tab the server never described (no info).</summary>
    public bool HasInfo;
    /// <summary>CTab::ItemsEmpty: no saved slot.</summary>
    public bool ItemsEmpty => Slots.Count == 0;

    public static ClosetTab From(WardrobeTab t) => new() { Index = t.Index, Layer = t.Layer, KeyId = t.KeyId, Name = t.Name ?? "", Slots = t.Slots.ToList(), HasInfo = true };
}

/// <summary>
/// UIClosetDialog's m_tabs (client/ms2/uiclosetdialog.cpp). The client's dialog object lives as long as the game scene: its
/// packet handler is registered in the constructor, and closing the window drops the movie and leaves the tabs, with the names
/// and shortcut key ids the player gave them (OnAddConfirmed @0x140bdf500, OnRenameConfirmed @0x140bdf9f0, AssignKey
/// @0x140be03a0 write the tab itself; the server is not asked again). Here the window's controller is made per open, so the
/// tabs live in the game session and every open works on the same objects.
/// <para>
/// ResetTabs (@0x140be18a0) empties them; its one caller is UISceneGame::vfunc_49 (@0x141ac74f0, uiscenegame.cpp:211-230), the
/// end of the game scene: <see cref="Clear"/> is in the character's leave and in the session reset.
/// </para>
/// </summary>
public sealed class ClosetTabStore
{
    readonly SortedList<int, ClosetTab> tabs = new();
    int limit = int.MaxValue;

    /// <summary>The tabs there are, in index order.</summary>
    public IList<ClosetTab> All => tabs.Values;
    public int Count => tabs.Count;

    /// <summary>MaxClosetMaxCount, the size ReceiveTab (:963) gives m_tabs: a tab past it is dropped. A tab that came before the
    /// table was read is dropped here.</summary>
    public int Limit
    {
        get => limit;
        set
        {
            limit = Math.Max(1, value);
            for (int i = tabs.Count - 1; i >= 0 && tabs.Keys[i] >= limit; i--) tabs.RemoveAt(i);
        }
    }

    /// <summary>The tab at an index (null when none was received or created).</summary>
    public ClosetTab At(int index) => tabs.TryGetValue(index, out var t) ? t : null;

    /// <summary>The tab takes its index; false when the index is out of range.</summary>
    public bool Put(ClosetTab t)
    {
        if (t.Index < 0 || t.Index >= limit) return false;
        tabs[t.Index] = t;
        return true;
    }

    /// <summary>ReceiveTab (@0x140bddcf0): the server's tab replaces the one at its index.</summary>
    public bool Receive(WardrobeTab t) => t != null && Put(ClosetTab.From(t));

    /// <summary>FindTab (@0x140be0da0): the first tab with info that has the shortcut key id, null for none and for id 0, a tab
    /// without a shortcut (uiclosetdialog.cpp:1473).</summary>
    public ClosetTab Find(long keyId)
    {
        if (keyId == 0) return null;
        for (int i = 0; i < tabs.Count; i++)
            if (tabs.Values[i] is { HasInfo: true } t && t.KeyId == keyId) return t;
        return null;
    }

    /// <summary>TabName (@0x140be1a00; keytable.cpp:1404, stringtable.cpp:820): the name of a key id's tab, "" for none.</summary>
    public string NameOf(long keyId) => Find(keyId)?.Name ?? "";

    /// <summary>SendApply (@0x140be0f50): in the battle state only the notice s_closet_msg_cant_use_when_battle_state, asked before
    /// the slots; a tab without a saved item sends nothing; else the tab's put on is sent.</summary>
    public static bool Apply(ClosetTab tab, bool inBattle, Action battleNotice, Action<IOutPacket> send)
    {
        if (inBattle) { battleNotice(); return false; }
        if (tab.ItemsEmpty) return false;
        send(WardrobeRequest.ApplyTab(tab.Index, tab.Layer));
        return true;
    }

    /// <summary>RequestById (@0x140be1910): the tab of a shortcut key id is put on, with the window open or closed. False when
    /// no tab has the id or <see cref="Apply"/> sends nothing.</summary>
    public bool RequestById(long keyId, bool inBattle, Action battleNotice, Action<IOutPacket> send) =>
        Find(keyId) is { } t && Apply(t, inBattle, battleNotice, send);

    /// <summary>ResetTabs (@0x140be18a0): the game session ended.</summary>
    public void Clear() => tabs.Clear();
}
