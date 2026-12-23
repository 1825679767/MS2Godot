using System;
using System.Collections.Generic;
using Ms2.Quest;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>The live field's portal marks: one per portal the server registered (<see cref="LivePortals"/>).</summary>
public sealed partial class MinimapController
{
    /// <summary>
    /// The portals' marks of a live field: WorldService's proxies are the registered portals (RegisterPortal's
    /// AddProxyObject, worldservice_1.cpp:9106-9110), so a portal the xblock holds but the server never lists has no proxy and
    /// no mark, and a spawned one (no xblock entity) has its mark. The portals registered now are marked, then each later
    /// register adds its mark (AddProxy) and each remove takes it away (RemoveProxy). Returns the unwatch.
    /// </summary>
    public Action WatchPortals(LivePortals portals, MinimapIcons icons, int fieldId)
    {
        Icons = icons;
        foreach (var lp in portals.All) AddPortal(PortalMark(icons, fieldId, lp, HomeIconFor, f => BestPortalQuest(icons, f)));
        Action<LivePortal> added = lp => AddPortal(PortalMark(icons, fieldId, lp, HomeIconFor, f => BestPortalQuest(icons, f)));
        Action<LivePortal> removed = lp => RemovePortal(lp.Id);
        portals.Added += added;
        portals.Removed += removed;
        return () => { portals.Added -= added; portals.Removed -= removed; };
    }

    /// <summary>
    /// A registered portal's mark (AddProxy -> UpdatePortal(true), uiminimapentity.cpp:3275): the destination is the entity's
    /// target prop (FUN_14169d280, 0xa162d321: the packet's map when it sent one, else the xblock's TargetFieldSN); the point
    /// is the portal's at the add (UpdateProxyPosition returns for kind 4, so the entity does not follow a later move); the
    /// flags are FUN_14169d1d0 (the minimap flag and IsShown). Null for a portal into the field itself.
    /// </summary>
    public static Mark PortalMark(MinimapIcons icons, int fieldId, LivePortal lp, Func<int, string> homeIcon = null, Func<int, MinimapIcons.PortalQuest> quest = null)
    {
        int type = lp.Type, id = lp.Id;
        int Target() => lp.TargetMap != 0 ? lp.TargetMap : (int)(lp.Entity?.Number("TargetFieldSN") ?? 0);
        bool Flags() => lp.Minimap && lp.Shown;
        MinimapIcons.Entity Resolve() => icons.Portal(fieldId, Target(), type, Flags(), true, homeIcon?.Invoke(Target()), lp.Shown, quest?.Invoke(Target()), id);
        // everything Resolve reads: RefreshPortal runs FromPortal only when this moved
        int Inputs() => HashCode.Combine(Flags(), lp.Shown, Target(), homeIcon?.Invoke(Target()), quest?.Invoke(Target()));
        int Dest() => Target() > 0 && icons.IsIndoor(Target()) ? Target() : 0;
        if (Resolve() is not { } e) return null;
        var at = lp.Position;
        return new Mark
        {
            Entity = e, Position = () => at, ShowGuide = true, HasPortal = true, PortalType = type, PortalId = id,
            PortalVisible = Flags, FromPortal = Resolve, PortalInputs = Inputs, PortalDest = Dest, PortalTarget = Target,
            PortalName = () => icons.PortalName(fieldId, Target(), type, id),
        };
    }

    readonly Dictionary<int, (int Stamp, int Windows, MinimapIcons.PortalQuest Quest)> portalQuests = new();

    /// <summary>CQuestMaskTable::CheckNpc(group, npc) for a portal's destination: false hides the npc from
    /// GetBestNpcQuestState. Every quest event bumps the quest stamp, which drops the cached answers.</summary>
    public Func<int, int, bool> PortalNpcMaskPass = (_, _) => true;

    /// <summary>The quest state's NpcFieldOpen (FUN_1406fbb50's server-time check) for a timed (npc, field) pair.</summary>
    public Func<int, int, bool> NpcFieldOpen = (_, _) => false;

    /// <summary>FieldMeta.NpcWindowStamp at the server's time: another number once a window opened or closed, which drops the kept
    /// portal quests.</summary>
    public Func<int> NpcWindowStamp = () => 0;

    /// <summary>
    /// FindPortalNpc's quest half (uiminimapentity.cpp:399-415, CQuestManager::GetBestNpcQuestState @0x1416d1800): the best
    /// quest state (the highest score, the first npc on a tie) among the npcs of the portal's destination field, as the
    /// quest icon the portal is then drawn with; null when none has a quest. The kept answer drops at each quest event and when an
    /// npc's time window opens or closes; the portal itself is redrawn at the next InvalidateEntities, as in the client.
    /// The candidates are GetGroupNpcs(the current field, the destination) minus the npcs the quest masks hide
    /// (CQuestMaskTable::CheckNpc(group, npc), <see cref="PortalNpcMaskPass"/>) and the npcs outside their active time window
    /// (<see cref="MinimapIcons.GroupNpcs"/>).
    /// </summary>
    MinimapIcons.PortalQuest BestPortalQuest(MinimapIcons icons, int field)
    {
        int windows = NpcWindowStamp();
        if (portalQuests.TryGetValue(field, out var cached) && cached.Stamp == questStamp && cached.Windows == windows) return cached.Quest;
        NpcQuestMarks.Minimap best = NpcQuestMarks.Minimap.None;
        int bestNpc = 0;
        foreach (int id in icons.GroupNpcs(FieldId, field))
            if (PortalNpcMaskPass(field, id) && NpcQuest(id) is { HasQuest: true } q && q.Score > best.Score) { best = q; bestNpc = id; }
        var found = best.HasQuest ? new MinimapIcons.PortalQuest(best.Frame ?? "", best.Layer ?? "", best.Guide ?? "", bestNpc) : null;
        portalQuests[field] = (questStamp, windows, found);
        return found;
    }

    /// <summary>The field's icon tables the portals are read with, for the text of a portal drawn as its field's npc.</summary>
    public MinimapIcons Icons;

    /// <summary>
    /// UIMinimapEntityProxyPortal::GetText (vfunc_5 @0x141a33680, uiminimapentity.cpp:767-797) by the entity's m_state: 2 the homes
    /// behind the door (<see cref="BuildHousingText"/>), 1 the people behind it (<see cref="BuildFieldText"/>), else the portal's name
    /// in s_minimap_tooltip_portal (0x73d), as it is now: the server may have given the portal another destination; none without a name.
    /// </summary>
    string PortalText(Mark m) => m.Entity switch
    {
        null => "",
        { PortalState: 2 } => BuildHousingText(m.PortalDest?.Invoke() ?? 0),
        { PortalState: 1 } e => BuildFieldText(m.PortalTarget?.Invoke() ?? 0, e.Npc, e.NpcQuest),
        { } e => (m.PortalName != null ? m.PortalName() : e.Label) is { Length: > 0 } place ? ClientFormat.Format(Model.Tables.Common("s_minimap_tooltip_portal"), place) : "",
    };

    /// <summary>
    /// UIMinimapEntityProxyPortal::BuildFieldText @0x141a33e30 (uiminimapentity.cpp:850-925), read when the tooltip is asked for: under
    /// the field's name (s_minimap_tooltip_function_portal) the quest text or the function line of the npc the mark is drawn with
    /// (centred while it is the only one with a function), then the quest text of each other npc with a quest and the function line of
    /// each other npc of the field that has a minimap icon. The quests' npcs are GetGroupNpcs' behind the quest masks
    /// (CQuestManager @0x1416d16c0).
    /// </summary>
    public string BuildFieldText(int field, int selected, bool quest)
    {
        if (Icons is not { } icons) return "";
        var group = icons.GroupNpcs(FieldId, field);
        var visible = new List<NpcRow>();
        foreach (int id in group)
            if (icons.MinimapNpcOf(id, field) is { } r) visible.Add(r);
        var text = new System.Text.StringBuilder();
        if (quest) text.Append(NpcQuest(selected).Text);
        else if (icons.NpcRowOf(selected) is { } own) text.Append(NpcFunctionTooltip(own, visible.Count > 1 ? "left" : "center", false));
        foreach (int id in group)
            if (!(quest && id == selected) && PortalNpcMaskPass(field, id) && NpcQuest(id) is { HasQuest: true } q) text.Append(q.Text);
        foreach (var r in visible)
            if (quest || r.Id != selected) text.Append(NpcFunctionTooltip(r, "left", false));
        return ClientFormat.Format(Model.Tables.Common("s_minimap_tooltip_function_portal"), icons.MapName(field) ?? "", text.ToString());
    }
}
