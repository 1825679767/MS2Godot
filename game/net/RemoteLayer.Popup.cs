using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

public sealed partial class RemoteLayer
{
    /// <summary>
    /// The other player whose PC body is <paramref name="colliderId"/> (a mount's body is not a PC: FUN_141a8ab90's
    /// DynamicCast&lt;PC&gt; fails on a Ridee), as PopUpMenu (uipartydialog.cpp:1973) reads it: the object id (the
    /// entity key), the position (vfunc_18, MS2 axes), the level, character id, profile image (FUN_141028be0 of the
    /// picture), name, alive (IsDead == 0), job group, job code and the trophy sum of the PC's proxy tally
    /// (FindProxyObject(...)->GetTally()->Sum(), uipartydialog.cpp:2004-2008; 0 without a proxy). Null when no such PC.
    /// </summary>
    public (int ObjectId, PopupMenuTarget Target)? PopupTargetOf(ulong colliderId, Func<long, string, string> profileImage)
    {
        foreach (var r in users.Values)
            if (r.Pc != null && r.Pc.Body.GetInstanceId() == colliderId) return (r.ObjectId, PopupTargetOf(r, profileImage));
        return null;
    }

    /// <summary>The same by the player's object id; null when it is not in the field.</summary>
    public PopupMenuTarget PopupTargetOf(int objectId, Func<long, string, string> profileImage) =>
        users.TryGetValue(objectId, out var r) && r.Pc != null ? PopupTargetOf(r, profileImage) : null;

    PopupMenuTarget PopupTargetOf(Remote r, Func<long, string, string> profileImage) => new()
    {
        World = r.Pc.Position,
        Level = r.Level, CharacterId = r.CharacterId, Image = profileImage(r.CharacterId, r.Picture ?? ""),
        Name = r.Name ?? "", Alive = !r.Pc.States.Dead, Online = true, JobGroup = r.Pc.JobGroup, JobCode = r.Job,
        Trophy = ProxyTrophy?.Invoke(r.ObjectId) ?? 0,
    };

    /// <summary>A proxy's trophy sum by object id (CProxyGameObject::GetTally()->Sum()); null without a proxy. The live session's own
    /// tally by default, replaceable by a check.</summary>
    public Func<int, int?> ProxyTrophy { get; set; } = id => LiveSession.Instance?.Me.ProxyTrophySum(id);

    /// <summary>The pet whose capsule is <paramref name="colliderId"/> (<see cref="NpcLayer.PetOfCollider"/>); null for none.</summary>
    public (int ObjectId, int OwnerObjectId, Ms2.Net.Packets.FieldAddPet Add, System.Numerics.Vector3 Pos)? PetOfCollider(ulong colliderId) =>
        npcs.PetOfCollider(colliderId);

    /// <summary>WorldService::FUN_141bd1530 for StateSkill's couple branch (stateskill.cpp:1928-1985): the other player of
    /// a character id with what the branch reads of it (GetObjectId, vfunc_77 the name, FUN_141656a80 the character id,
    /// vfunc_18 the feet in MS2 axes, vfunc_20 the rotation in degrees). Null when no such PC.</summary>
    public Ms2.Ui.Skills.CouplePeer CouplePeerOf(long characterId)
    {
        foreach (var r in users.Values)
        {
            if (r.Pc == null || r.CharacterId != characterId) continue;
            return new Ms2.Ui.Skills.CouplePeer(r.ObjectId, r.CharacterId, r.Name ?? "", r.Pc.Position,
                new System.Numerics.Vector3(0f, 0f, r.Pc.RotationZ));
        }
        return HeldOfCharacter(characterId) is { } h ? HeldPeer(h) : null;
    }

    /// <summary>A player held for its gear prep as the couple branch reads it: its add's place and rotation.</summary>
    static Ms2.Ui.Skills.CouplePeer HeldPeer(Ms2.Net.Packets.FieldAddUser h) =>
        new(h.ObjectId, h.User.CharacterId, h.User.Name ?? "", h.Position, new System.Numerics.Vector3(0f, 0f, h.Rotation.Z));

    /// <summary>WorldService::FindPCById for the couple state: the other player of an object id as
    /// <see cref="CouplePeerOf"/> gives it; null when none.</summary>
    public Ms2.Ui.Skills.CouplePeer CouplePeerByObject(int objectId) =>
        users.TryGetValue(objectId, out var r) && r.Pc != null
            ? new Ms2.Ui.Skills.CouplePeer(r.ObjectId, r.CharacterId, r.Name ?? "", r.Pc.Position, new System.Numerics.Vector3(0f, 0f, r.Pc.RotationZ))
            : HeldAdd(objectId) is { } h ? HeldPeer(h) : null;

    /// <summary>What the own couple state reads of its partner (StateCoupleEmotion's GetPartner: the feet, GetCurStateId,
    /// FUN_14166cc80 the sub, the partner state's GetAniIndex); null when the PC is not in the field. A player held for its
    /// gear prep is here at its add's place with no state yet.</summary>
    public CouplePartnerView? CouplePartnerOf(int objectId) =>
        users.TryGetValue(objectId, out var r) ? r.Pc != null ? new CouplePartnerView(r.Pc.Position, r.Pc.States.Cur, r.Pc.States.Sub, r.Pc.States.CoupleAni) : null
        : HeldAdd(objectId) is { } held ? new CouplePartnerView(held.Position, 0, 0, -1) : null;

    /// <summary>A scripted live run's line on another player: its state, emotion, hp, stance, head bar and the name tag's and
    /// bar's emotion offsets and screen heights (the run's remote offset check).</summary>
    public string WatchLine(int objectId) =>
        users.TryGetValue(objectId, out var r) && r.Pc != null
            ? $"state {r.Pc.States.Cur:x} emotion {r.Pc.States.EmotionId} hp {r.HpCur}/{r.HpMax} battle {r.InBattle} " +
              $"bar {(r.Bar is { } b ? $"active {b.Active} shown {b.Shown}" : "none")} hp bar extra {r.Pc.HpBarExtra}; " +
              $"tag {tags.WatchLine(r.Root)}; bar {bars.WatchLine(r.Root)}" +
              (r.Pc.States.Cur == Ms2.Net.Replay.RemotePcStates.StateGlide ? $"; glide row {r.Pc.States.Glide?.RowId} sub {r.Pc.States.Sub} fx {r.Pc.States.GlideEffectId}" : "")
            : "-";

    /// <summary>The other player's gender (CoupleEmotionAnimInfo::Init's partner gender), -1 when none.</summary>
    public int GenderOf(int objectId) => users.TryGetValue(objectId, out var r) ? r.Gender : HeldAdd(objectId)?.User.Gender ?? -1;

    /// <summary>The couple state's partner of any PC: the own PC's view when the id is the own object id.</summary>
    public CouplePartnerView? AnyCouplePartner(int objectId)
    {
        if (objectId != 0 && objectId == Tracker.SelfObjectId)
            return LiveSession.Instance?.OwnPlayer is { } me && IsInstanceValid(me) ? me.CoupleView : null;
        return CouplePartnerOf(objectId);
    }

    /// <summary>PC::GetGender of any PC by object id, -1 when none.</summary>
    public int AnyGender(int objectId)
    {
        if (objectId != 0 && objectId == Tracker.SelfObjectId)
            return LiveSession.Instance?.OwnPlayer is { } me && IsInstanceValid(me) ? me.Gender : -1;
        return GenderOf(objectId);
    }

    /// <summary>The path nif loader the couple states use (set by the HUD, which holds the nif spec).</summary>
    public static Func<string, string, string, Ms2.Ui.Skills.CouplePath> CouplePathLoader;
}
