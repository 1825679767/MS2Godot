using Godot;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// The owner an effect is inserted for (CEffectService's NoticeMessage target), as CEffectParam::vfunc_7 @0x14119e940
/// (effectservice.cpp:245-259) and CSoundEventEffect::vfunc_3 @0x141776760 (soundeventmgr.cpp:456-494) read it.
/// NoticeMessage::GetOwnerGender (@0x140a53010) and GetOwnerJobCode (@0x140a53050, noticemessageaccessors.cpp:29-45) read
/// PC::GetGender and PC::GetJobGroupId when the bound owner is a PC, and return 2 otherwise (NPC, prop, or unattached place).
/// </summary>
public static class EffectOwners
{
    sealed class RemoteActor
    {
        public Ms2.Ui.Skills.AdditionalBuffList Buffs;
        public int Gender;
        public int JobCode;
    }

    /// <summary>The buff list, gender and job code of each other PC's nodes (<see cref="Register"/>).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, RemoteActor> remoteActors = new();

    /// <summary>Another PC's nodes an effect can be played on (its body and visual) read <paramref name="buffs"/> for the
    /// sound pitch (PCBase::GetSoundPitch, PC AdditionalCliList) and <paramref name="gender"/>/<paramref name="jobCode"/>
    /// for PC::GetGender/PC::GetJobGroupId (noticemessageaccessors.cpp:29-45). The table holds the nodes weakly.</summary>
    public static void Register(Ms2.Ui.Skills.AdditionalBuffList buffs, Node3D body, Node3D visual,
        int gender = EffectOwner.NonPcGender, int jobCode = EffectOwner.NonPcJobCode)
    {
        if (body == null && visual == null) return;
        var info = new RemoteActor { Buffs = buffs, Gender = gender, JobCode = jobCode };
        if (body != null) remoteActors.AddOrUpdate(body, info);
        if (visual != null) remoteActors.AddOrUpdate(visual, info);
    }

    /// <summary>Nodes an effect is placed on for another node (a tail link for its PC, <see cref="ActAs"/>).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, Node3D> standIns = new();

    /// <summary>The effects played on <paramref name="node"/> are for <paramref name="owner"/>: a tail link's node, whose
    /// request names the owner PC as the actor (SetActor of the owner's object id, taileffectobject.cpp:177-180) while its effect hangs on
    /// the link. <see cref="Of"/> reads the owner in its place. The table holds the nodes weakly.</summary>
    public static void ActAs(Node3D node, Node3D owner)
    {
        if (node != null && owner != null) standIns.AddOrUpdate(node, owner);
    }

    /// <summary>The owner of an effect of caster kind <paramref name="casterKind"/> (SoundMusicEffectState: 1 the own PC) on
    /// <paramref name="actor"/> (null for one at a place; a node of <see cref="ActAs"/> reads as its owner):
    /// <list type="bullet">
    /// <item>When <paramref name="actor"/> is the own PC (body or visual), returns its gender, job code and sound pitch.</item>
    /// <item>When <paramref name="actor"/> is a registered other PC (<see cref="Register"/>), returns its gender, job code and sound pitch.</item>
    /// <item>When <paramref name="actor"/> is null and <paramref name="casterKind"/> is <see cref="EffectOwner.KindMyPc"/>, returns the own PC's gender and job code.</item>
    /// <item>Otherwise (NPC, boss, prop, or unattached non-MyPC place), returns <see cref="EffectOwner.NonPc"/> (gender 2, job code 2).</item>
    /// </list></summary>
    public static EffectOwner Of(int casterKind, Node3D actor)
    {
        if (actor != null && standIns.TryGetValue(actor, out var stood)) actor = stood;
        var live = LiveSession.Instance;
        var me = live?.OwnPlayer;
        bool targetMine = actor != null && me != null && GodotObject.IsInstanceValid(me) && (actor == me || actor == me.Visual);
        if (targetMine)
        {
            int ownPitch = live.OwnBuffList?.SoundPitch ?? 0;
            return live.Me.User is { } u
                ? new EffectOwner(casterKind, u.Gender, u.JobCode, true, SoundPitch: ownPitch)
                : EffectOwner.NonPc(casterKind, true, ownPitch);
        }
        if (actor != null && remoteActors.TryGetValue(actor, out var theirs))
            return new EffectOwner(casterKind, theirs.Gender, theirs.JobCode, false, SoundPitch: theirs.Buffs?.SoundPitch ?? 0);
        if (actor == null && casterKind == EffectOwner.KindMyPc && live?.Me.User is { } myUser)
            return new EffectOwner(casterKind, myUser.Gender, myUser.JobCode, false, SoundPitch: 0);
        return EffectOwner.NonPc(casterKind, false, 0);
    }
}
