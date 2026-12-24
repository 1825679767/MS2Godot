using System;
using Godot;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>The other players' PvP info (CPvPInfo) and their relation to the local player (PC::vfunc_122).</summary>
public sealed partial class RemoteLayer
{
    /// <summary>Pvp 'd' on another player (CPvPInfo::ReadPointTeamMode, scenestategame.cpp:4997); false when no PC of the
    /// field has the id (FindPCById's null: the packet does nothing).</summary>
    public bool SetPvpInfo(int objectId, Ms2.Ui.Skills.PvpInfo pvp)
    {
        CatchUp(objectId, npc: false);
        if (!users.TryGetValue(objectId, out var r)) return false;
        r.Pvp = pvp;
        return true;
    }

    /// <summary>FindPCById(object id) over the other players, then vfunc_77: the player's name; null when none is here.</summary>
    public string NameOfUser(int objectId) => users.TryGetValue(objectId, out var r) ? r.Name ?? "" : HeldAdd(objectId) is { } h ? h.User.Name ?? "" : null;

    /// <summary>WorldService::FUN_141bd1530 (worldservice_1.cpp:6211) over the other players, then vfunc_77: the name of the
    /// field's player with this character id; null when none is here.</summary>
    public string NameOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return r.Name ?? "";
        return HeldOfCharacter(characterId) is { } h ? h.User.Name ?? "" : null;
    }

    /// <summary>The other players in the observer state whose watched character is this one.</summary>
    public int ObserversOf(long characterId)
    {
        int n = 0;
        if (characterId != 0)
            foreach (var r in users.Values)
                if (r.Pc is { } pc && pc.States.ObservedCharacterId == characterId) n++;
        return n;
    }

    /// <summary>WorldService::FUN_141bd1530 over the other players: the object id of the field's player with this character id;
    /// null when none is here.</summary>
    public int? ObjectOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return r.ObjectId;
        return HeldOfCharacter(characterId)?.ObjectId;
    }

    /// <summary>StateMicroGameRps::GetPlayedCard of another player: the card its state 0x3c sync carries, -1 when none.</summary>
    public int RpsCardOf(int objectId) => users.TryGetValue(objectId, out var r) && r.Pc != null ? r.Pc.States.RpsCard : -1;

    /// <summary>WorldService::FUN_141bd1530 over the other players, then PC::GetSubJob: the job code of the field's player with this
    /// character id; null when none is here.</summary>
    public int? SubJobOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return r.Job;
        return HeldOfCharacter(characterId)?.User.Job;
    }

    /// <summary>WorldService::FUN_141bd1530 over the other players, then MyPC::vfunc_122 (pc.cpp:3112): whether the field's player
    /// with this character id is hostile to the local player; null when none is here.</summary>
    public bool? HostileOfCharacter(long characterId)
    {
        TakeHeldByCharacter(characterId);     // the relation reads the shown player's states: a held one is dressed for it
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return PcHostileToOwn(r);
        return null;
    }

    /// <summary>WorldService::FUN_141bd1530 over the other players, then PC::FUN_1416612e0: the profile picture key of the field's
    /// player with this character id; null when none is here.</summary>
    public string PictureOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return r.Picture ?? "";
        return HeldOfCharacter(characterId) is { } h ? h.User.Picture ?? "" : null;
    }

    /// <summary>WorldService::FUN_141bd1530 over the other players, then vfunc_77, GetSubJob and CPvPInfo::GetPoint: the name, job
    /// code and PvP point of the field's player with this character id (the team tables' row and team, Pvp 0x6d); null when none
    /// is here.</summary>
    public (string Name, int Job, int Point)? PvpRowOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return (r.Name ?? "", r.Job, r.Pvp.Point);
        return HeldOfCharacter(characterId) is { } h ? (h.User.Name ?? "", h.User.Job, h.PvpPoint) : null;
    }

    /// <summary>WorldService::FUN_141bd1530 over the other players, then vfunc_77, PC::GetGuildName, GetSubJob and the hp pair
    /// (FUN_141670a00(4) / FUN_141670a30(4)): the guild battle dialog's slot of the field's player with this character id; null
    /// when none is here.</summary>
    public Ms2.Ui.Hud.GuildBattlePc? GuildBattlePcOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
            if (r.CharacterId == characterId) return new Ms2.Ui.Hud.GuildBattlePc(r.CharacterId, r.Name ?? "", r.GuildName ?? "", r.Job, r.HpCur, r.HpMax);
        return HeldOfCharacter(characterId) is { } h
            ? new Ms2.Ui.Hud.GuildBattlePc(characterId, h.User.Name ?? "", h.User.GuildName ?? "", h.User.Job, h.Stats[2].Health, h.Stats[0].Health)
            : null;
    }

    /// <summary>PC::vfunc_77 and GetSubJob of the field's player with this object id (the hide and seek result rows); null when none
    /// is here.</summary>
    public (string Name, int Job)? NameJobOfObject(int objectId) =>
        users.TryGetValue(objectId, out var r) ? (r.Name ?? "", r.Job) : HeldAdd(objectId) is { } h ? (h.User.Name ?? "", h.User.Job) : null;

    /// <summary>
    /// WorldService::FUN_141bc9fb0 over other players for StateObserver (stateobserver.cpp:154-207): fills
    /// <paramref name="into"/> without allocating. Positions are in client space (z up).
    /// </summary>
    public void FillObservableProxies(System.Collections.Generic.List<Ms2.Ui.Hud.ObservableProxy> into)
    {
        var party = LiveSession.Instance?.Party is { PartyId: not 0 } p ? p : null;
        foreach (var r in users.Values)
        {
            if (r.Root == null || !IsInstanceValid(r.Root)) continue;
            var g = r.Root.GlobalPosition;
            into.Add(new Ms2.Ui.Hud.ObservableProxy(r.CharacterId, r.ObjectId, r.Name ?? "", r.Pc?.States.Cur ?? 0,
                new System.Numerics.Vector3(g.X, -g.Z, g.Y), party?.Find(r.CharacterId) != null));
        }
    }

    /// <summary>Live client-space position (z up) of another player by character id (WorldService::FUN_141bd1530 -> vfunc_18); null when absent.</summary>
    public System.Numerics.Vector3? ClientPositionOfCharacter(long characterId)
    {
        foreach (var r in users.Values)
        {
            if (r.CharacterId != characterId || r.Root == null || !IsInstanceValid(r.Root)) continue;
            var g = r.Root.GlobalPosition;
            return new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        }
        return null;
    }

    /// <summary>~PC (pc.cpp:759-761): a leaving player whose CPvPInfo has a point hands its character id to
    /// CPVPManager::ForwardToEntries (FUN_14101c0b0: its team table row goes offline).</summary>
    public Action<long> PvpPcLeft;

    /// <summary>The PvP info of another player (the live run's view); null when there is no such player.</summary>
    public Ms2.Ui.Skills.PvpInfo? PvpOf(int objectId) => users.TryGetValue(objectId, out var r) ? r.Pvp : null;

    /// <summary>Zero-allocation snapshot for UIMinimapDialog::RefreshOtherPlayer (uiminimapentity.cpp:3127-3184).</summary>
    public (bool Found, int StateId, Ms2.Ui.Skills.PvpInfo Pvp, bool BuffHidden, bool Dead) MinimapPcInfo(int objectId) =>
        users.TryGetValue(objectId, out var r)
            ? (true, r.Pc?.States.Cur ?? 0, r.Pvp, r.Buffs?.IsHidden ?? false, r.Pc?.States.Dead ?? false)
            : default;

    /// <summary>Another player of the field by name (the live run's view): its object id, root, the own relation and its
    /// name tag colour now; null when there is none.</summary>
    public (int ObjectId, Node3D Root, bool Hostile, Color? TagColor, long Hp)? PcByName(string name)
    {
        foreach (var r in users.Values)
            if (r.Name == name && r.Root != null && IsInstanceValid(r.Root))
                return (r.ObjectId, r.Root, PcHostileToOwn(r.ObjectId), tags?.ColorOf(r.Root), r.HpCur);
        return null;
    }

    /// <summary>Another player's head bar now (the live run's view).</summary>
    public string PcBarLine(int objectId) =>
        !users.TryGetValue(objectId, out var r) ? "no pc" : r.Bar is not { } b ? $"no bar (can {CanPcBar(r)})" :
        $"active {b.Active}, shown {b.Shown}, drawn {b.Drawn}, rank {b.Rank}, friendly {b.Friendly}, monster option {bars.MonsterGauge}";

    /// <summary>NameTagColorPCHostile as the tags read it, for checks.</summary>
    public Color? HostileTagColor => tags?.HostileColor;

    /// <summary>
    /// The local player's PC::vfunc_122 on another player (pc.cpp:3112, <see cref="Ms2.Ui.Skills.SkillHit.PcHostile"/> with the
    /// field's pkMode), the name tag's NameTagColorPCHostile test (PC::vfunc_53, pc.cpp:4459); false for an id that is no
    /// other player here or without the own relation (<see cref="LiveSession.OwnPcRelation"/>).
    /// </summary>
    bool PcHostileToOwn(int objectId) => users.TryGetValue(objectId, out var r) && PcHostileToOwn(r);

    /// <summary>OnTombstone's pet part (scenestategame.cpp:9649-9659): FindPCById finds the pc (the own one or another player here),
    /// then its pet leaves StateSummonRevive (<see cref="NpcLayer.PetTombHit"/>). Returns the pet's object id, 0 without one.</summary>
    public int PetTombHit(int pcObjectId) =>
        pcObjectId != 0 && (pcObjectId == Tracker.SelfObjectId || HasUserOrHeld(pcObjectId)) ? npcs.PetTombHit(pcObjectId) : 0;

    /// <summary>OnPetRenamed's field pet (<see cref="NpcLayer.RenamePet"/>).</summary>
    public bool RenamePet(int ownerObjectId, string name) => npcs.RenamePet(ownerObjectId, name);

    /// <summary>OnPetLevelUp (petmanager.cpp:982-996): FindPCById finds the owner (the own pc or another player here), then its
    /// pet's level up effect (<see cref="NpcLayer.PetLevelUpEffect"/>). False without the owner or its pet.</summary>
    public bool PetLevelUpEffect(int ownerObjectId, long uid, string effect) =>
        ownerObjectId != 0 && (ownerObjectId == Tracker.SelfObjectId || HasUserOrHeld(ownerObjectId)) && npcs.PetLevelUpEffect(ownerObjectId, uid, effect);

    /// <summary>The same for a player not yet in the table (its spawn, PC::vfunc_10).</summary>
    bool PcHostileToOwn(Remote r)
    {
        var live = LiveSession.Instance;
        var ownOf = live?.OwnPcRelation;
        if (ownOf == null || r.Pc == null) return false;
        int objectId = r.ObjectId;
        if (live.GlobalSurvivalKind is var kind and not 0)
            return Ms2.Ui.Skills.SurvivalFieldRules.Hostile(kind, live.Party is { PartyId: not 0 } party && party.Find(r.CharacterId) != null);
        bool pk = FieldPkMode() != 0;
        // off a pk field a PC without a point, hide-and-seek side or water gun team is never hostile (PvPPoint differs, or both teams
        // are 1): the name tags ask this per player per frame, so skip building the two candidates on the fields where it cannot be true
        if (!pk && !live.OwnPvp.HasPoint && live.WaterGunInfos.Count == 0 && !live.HasHideAndSeekRecords) return false;
        var own = ownOf();
        var other = PcCandidate(objectId, r, live.Party, live);
        return Ms2.Ui.Skills.SkillHit.PcHostile(own, other, pk);
    }

    /// <summary>The own field's <see cref="LiveSession.GlobalSurvivalKind"/>; none without a session.</summary>
    static int SurvivalKind() => LiveSession.Instance?.GlobalSurvivalKind ?? 0;

    /// <summary>The current field's CFieldData::GetPkMode, read once per field.</summary>
    int FieldPkMode()
    {
        int? fieldId = LiveSession.Instance?.FieldId;
        if (fieldId != tombPkField)
        {
            tombPkField = fieldId;
            tombPkMode = 0;
            try { if (fieldId is int fid) tombPkMode = FieldData.FindById(packs, fid)?.PkMode ?? 0; }
            catch (Exception ex) { GD.PushWarning($"field pk mode: {ex.Message}"); }
        }
        return tombPkMode;
    }
}
