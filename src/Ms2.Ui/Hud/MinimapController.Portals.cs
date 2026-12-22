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
        MinimapIcons.Entity Resolve() => icons.Portal(fieldId, Target(), type, Flags(), true, homeIcon?.Invoke(Target()), lp.Shown, quest?.Invoke(Target()));
        // everything Resolve reads: RefreshPortal runs FromPortal only when this moved
        int Inputs() => HashCode.Combine(Flags(), lp.Shown, Target(), homeIcon?.Invoke(Target()), quest?.Invoke(Target()));
        int Dest() => Target() > 0 && icons.IsIndoor(Target()) ? Target() : 0;
        if (Resolve() is not { } e) return null;
        var at = lp.Position;
        return new Mark
        {
            Entity = e, Position = () => at, ShowGuide = true, HasPortal = true, PortalType = type, PortalId = id,
            PortalVisible = Flags, FromPortal = Resolve, PortalInputs = Inputs, PortalDest = Dest,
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
        foreach (int id in icons.GroupNpcs(FieldId, field))
            if (PortalNpcMaskPass(field, id) && NpcQuest(id) is { HasQuest: true } q && q.Score > best.Score) best = q;
        var found = best.HasQuest ? new MinimapIcons.PortalQuest(best.Frame ?? "", best.Layer ?? "", best.Guide ?? "") : null;
        portalQuests[field] = (questStamp, windows, found);
        return found;
    }
}
