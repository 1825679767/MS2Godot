using System.Collections.Generic;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

// The force zones (WorldService::FUN_141bc8420) for the other PCs shown here: PCBase::vfunc_68 runs it in every PC's move.
public sealed partial class RemoteLayer
{
    /// <summary>The field's region skill objects, FUN_141bc8420's first zones: the ones the field gave the own player
    /// (Player.ForceRegions); null without them.</summary>
    public Func<RegionSkillObjects> ForceRegionsOf = static () => LiveSession.Instance?.OwnPlayer?.ForceRegions;
    /// <summary>The field's ladders and ropes, the own player's list (<see cref="Ms2Godot.Movement.Climbables"/>), for the
    /// other players' climbing states.</summary>
    readonly RemoteClimbs climbs = new(static () => LiveSession.Instance?.OwnPlayer?.Climbs);

    /// <summary>FUN_141bc8420's npc zones (<see cref="NpcLayer.ForceSources"/>), filled once a frame for every PC.</summary>
    readonly List<ForceZone.Source> forceNpcs = new();

    /// <summary>The zones a shown PC and its ridee read in this frame's moves (RemotePc.Move): the client's WorldService
    /// holds one set for every actor (worldservice_1.cpp:5503-5608).</summary>
    void GiveForceZones(Remote r, RegionSkillObjects regions)
    {
        r.Pc.ForceRegions = regions;
        r.Pc.ForceNpcs = forceNpcs;
        if (r.Ridee == null) return;
        r.Ridee.ForceRegions = regions;
        r.Ridee.ForceNpcs = forceNpcs;
    }

    /// <summary>The npc zones of this frame, for the shown PCs and the own player (Player.ForceNpcs).</summary>
    void FillForceZones()
    {
        npcs.ForceSources(forceNpcs);
        if (ForcedPc() is not { } own) return;
        own.ForceNpcs.Clear();
        own.ForceNpcs.AddRange(forceNpcs);
    }
}
