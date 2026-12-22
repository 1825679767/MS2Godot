using System;
using System.Collections.Generic;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The friends' homes on the minimap (UIMinimapDialog's m_buddies and m_homes, uiminimapentity.cpp): a friend whose home is on
/// this field gets a mark (UIMinimapEntityBuddyHome, type 5, icon friend_home); a friend whose home is on an indoor field a
/// portal here leads to is listed under that field, and that portal is drawn as a home (my_home for the player's own, else
/// friend_home) with the homes in its tooltip.
/// </summary>
public sealed partial class MinimapController
{
    /// <summary>The most homes a portal tooltip lists before it ends with "..." (BuildHousingText :822, UpdatePortal's icon
    /// scan :3380).</summary>
    public const int HomeTooltipLimit = 5;

    /// <summary>CBuddyManager: the friend list the homes come from (UIBuddyEventListener's events feed <see cref="OnBuddyEvent"/>).</summary>
    public BuddyBook Buddies;

    /// <summary>The field the minimap shows (WorldService::GetFieldId).</summary>
    public int FieldId;

    /// <summary>MyPC::GetHomeMapId (@0x141527f80, mypc.cpp:2125-2135): the player's home map when the player has a home.</summary>
    public Func<int?> OwnHomeMapId = () => null;

    /// <summary>CubeMapInformationService::TryGetHouseMarkPosition (@0x1410d33a0) for a plot (CBuddy::FUN_1401cc400): the point of
    /// the field's sale post of that group, else null.</summary>
    public Func<int, Vec3?> HousePosition = _ => null;

    /// <summary>CAddressTable::FormatChecked(home map, plot, apartment, home name) of a friend (GetFriendHomeTooltip :644).</summary>
    public Func<BuddyInfo, string> BuddyHomeAddress = _ => "";

    /// <summary>The string table's map name (CStringTable::FUN_141811980(3, field)).</summary>
    public Func<int, string> MapNameOf = _ => "";

    /// <summary>m_homes: the indoor fields the portals of this field lead to, each with the ids of the friends who live there
    /// (null while none do).</summary>
    readonly Dictionary<int, List<long>> homes = new();

    /// <summary>m_buddies: the friends' home marks of this field by buddy id.</summary>
    readonly Dictionary<long, Mark> buddyMarks = new();

    /// <summary>FindHomeList (@0x141a3b660): the friends listed under a field.</summary>
    public IReadOnlyList<long> HomeList(int field) => homes.TryGetValue(field, out var l) ? l : null;

    /// <summary>The friend home marks now on the minimap.</summary>
    public IReadOnlyCollection<Mark> BuddyMarks => buddyMarks.Values;

    /// <summary>
    /// UpdatePortal's housing icon (FUN_141a44850, uiminimapentity.cpp:3363-3405) for a portal to the indoor field
    /// <paramref name="field"/>: my_home when it is the player's home map, else friend_home when one of the first five homes
    /// listed under it is a friend still on the list, else null.
    /// </summary>
    public string HomeIconFor(int field)
    {
        string icon = null;
        if (OwnHomeMapId() is int own && own == field) icon = "my_home";
        if (icon == null && homes.TryGetValue(field, out var list) && list != null && Buddies != null)
            for (int i = 0, n = Math.Min(list.Count, HomeTooltipLimit); i < n; i++)
                if (Buddies.FindById(list[i]) != null) return "friend_home";
        return icon;
    }

    /// <summary>UIMinimapEntity::GetFriendHomeTooltip (@0x141a32ba0, :641-646): s_worldmap_tooltip_friendhome over the address.</summary>
    public string FriendHomeTooltip(BuddyInfo buddy) =>
        buddy == null ? "" : ClientFormat.Format(Model.Tables.Common("s_worldmap_tooltip_friendhome") ?? "", ShownAddress(BuddyHomeAddress(buddy)));

    /// <summary>
    /// UIMinimapEntityProxyPortal::BuildHousingText (@0x141a33850, :801-847): the own home's address when this is its map, then
    /// the first five listed friends' homes (and "..." past them), one per line, in the portal tooltip with the field's name.
    /// Empty when there is nothing to list (the text stays as it was).
    /// </summary>
    public string BuildHousingText(int field)
    {
        string label = "";
        if (OwnHomeMapId() is int own && own == field)
            label = ClientFormat.Format(Model.Tables.Common("s_worldmap_tooltip_myhome") ?? "", ShownAddress(HomeAddress()));
        string friends = "";
        if (homes.TryGetValue(field, out var list) && list != null && Buddies != null)
        {
            int count = Math.Min(list.Count, HomeTooltipLimit);
            for (int i = 0; i < count; i++)
                if (Buddies.FindById(list[i]) is { } b)
                    friends += (friends.Length > 0 ? "\n" : "") + FriendHomeTooltip(b);
            if (list.Count > count)
                friends += (friends.Length > 0 ? "\n" : "") + ClientFormat.Format(Model.Tables.Common("s_worldmap_tooltip_friendhome") ?? "", "...");
        }
        if (friends.Length > 0) label += (label.Length > 0 ? "\n" : "") + friends;
        if (label.Length == 0) return "";
        string aligned = ClientFormat.Format(Model.Tables.Common("s_minimap_tooltip_normal_alignleft") ?? "", label);
        return ClientFormat.Format(Model.Tables.Common("s_minimap_tooltip_function_portal") ?? "", MapNameOf(field) ?? "", aligned);
    }

    /// <summary>AddPortalHome (@0x141a454d0): the id goes to the tail of the field's list, when the field is one a portal here
    /// leads to (the map is empty before the build, and an unknown field is ignored).</summary>
    void AddPortalHome(int field, long id)
    {
        if (homes.Count == 0 || !homes.TryGetValue(field, out var list)) return;
        (homes[field] = list ?? new List<long>()).Add(id);
    }

    /// <summary>RemovePortalHome (@0x141a455e0): the first entry of the id leaves the field's list.</summary>
    void RemovePortalHome(int field, long id)
    {
        if (homes.Count == 0 || !homes.TryGetValue(field, out var list) || list == null) return;
        list.Remove(id);
    }

    /// <summary>
    /// AddBuddyHome (@0x141a3e2d0, :2748-2763): a friend whose home point is on this field gets a mark (type 5, icon
    /// friend_home, layer home) made through FUN_141a3e7d0; kept as m_buddies[id] when its entity was made.
    /// </summary>
    void AddBuddyHome(BuddyInfo buddy)
    {
        if (buddy == null || !buddy.IsFriend || buddy.HomeMapId <= 0 || HousePosition(buddy.HomePlot) is not { } at) return;
        var id = buddy.Id;
        var m = new Mark
        {
            Entity = new MinimapIcons.Entity("friend_home", "", "home", null, true, false), Position = () => at, GroupType = 5,
            TooltipFunc = () => FriendHomeTooltip(Buddies?.FindById(id)),
        };
        CreateMark(m);
        if (m.Clip != null) buddyMarks[id] = m;
    }

    /// <summary>RemoveEntity of a friend's home mark: removeEntity(clip) and the mark leaves m_buddies. (The client's RemoveEntity,
    /// uiminimapentity.cpp:3655, removes the clip alone and leaves the m_buddies entry; nothing reads the stale entry, so the
    /// dictionary here is kept in step instead.)</summary>
    bool RemoveBuddyMark(long id)
    {
        if (!buddyMarks.Remove(id, out var m)) return false;
        if (m.Clip != null && Host?.Entity != null) Host.Invoke("removeEntity", m.Clip);
        m.Clip = null;
        return true;
    }

    /// <summary>
    /// BuildBuddyHomes (@0x141a3ed50, :2765-2783), after BuildEntities has listed the indoor fields: every friend with a home
    /// map goes under that field, and the ones on this field get their mark.
    /// </summary>
    void BuildBuddyHomes()
    {
        if (Buddies == null) return;
        foreach (var b in Buddies.Buddies)
        {
            if (b == null || !b.IsFriend || b.HomeMapId <= 0) continue;
            AddPortalHome(b.HomeMapId, b.Id);
            if (b.HomeMapId == FieldId) AddBuddyHome(b);
        }
    }

    /// <summary>BuildEntities' part of RemoveAllEntities (RemoveBuddyEntities, ClearEntityContainers' m_homes.RemoveAll) and, after
    /// the proxies are seen, m_homes.SetAt(destination, null) for each indoor destination of a portal.</summary>
    void ClearBuddyHomes()
    {
        foreach (var id in new List<long>(buddyMarks.Keys)) RemoveBuddyMark(id);
        buddyMarks.Clear();
        homes.Clear();
    }

    void ListPortalHomes()
    {
        foreach (var m in Marks)
            if (m.HasPortal && m.PortalDest?.Invoke() is int d && d > 0) homes[d] = null;
    }

    /// <summary>
    /// UIBuddyEventListener's calls (@0x141a385e0 and the ones below it): accepted (vfunc_3) is moved from nothing;
    /// moved (vfunc_10: id, the field the friend was on); removed (vfunc_5) and blocked (vfunc_4, n set) take the home away.
    /// Nothing before the movie (m_30) and the field image.
    /// </summary>
    public void OnBuddyEvent(BuddyEventKind kind, long id, int n)
    {
        if (Host?.Entity == null || !fieldLoaded || Buddies == null) return;
        switch (kind)
        {
            case BuddyEventKind.Accepted: BuddyMoved(id, 0); break;
            case BuddyEventKind.Moved: BuddyMoved(id, n); break;
            case BuddyEventKind.Removed: RemoveBuddyHome(id); break;
            case BuddyEventKind.Blocked: if (n != 0) RemoveBuddyHome(id); break;
        }
    }

    /// <summary>vfunc_buddy_10 (@0x141a385e0, :1616-1643). DELIBERATE DEPARTURE: the client takes the mark of this field away only
    /// when the new home is on this field too or there is none, so a friend who moved from here to another map kept a house on
    /// this minimap; here the mark always goes first, and so does the entry under the field left.</summary>
    void BuddyMoved(long id, int oldField)
    {
        if (Buddies.FindById(id) is not { } b) return;
        int field = b.HomeMapId;
        RemoveBuddyMark(id);
        if (oldField > 0) RemovePortalHome(oldField, id);
        if (field == FieldId) AddBuddyHome(b);
        else if (field > 0) AddPortalHome(field, id);
    }

    /// <summary>RemoveBuddyHome (@0x141a3f9f0, :3738-3752): the friend's mark goes and its entry under the home field. (The
    /// client leaves the entry when there was a mark; a field with a portal back to itself has both, BuildBuddyHomes.)</summary>
    void RemoveBuddyHome(long id)
    {
        if (Buddies.FindById(id) is not { } b || b.HomeMapId <= 0) return;
        RemoveBuddyMark(id);
        RemovePortalHome(b.HomeMapId, id);
    }
}
