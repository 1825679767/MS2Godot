using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// The pet's voice line: a monologue balloon with its voice, as the idle pet's sub-states give it.
/// StateIdlePet::PlayPetVoice (@0x1417d0540, stateidle.cpp:994-1003) calls CPet::FUN_140b114e0 (@0x140b114e0,
/// unit_140b0f4c0_petactor.cpp:718-743) once per sub-state (m_nVoiced). FUN_140b114e0(kind) does nothing for the kind
/// already shown (m_nTargetId) or while the pet is not shown (vfunc_127, <see cref="PetActor.Shown"/>). It picks the pet
/// npc's &lt;monologue&gt; of popupState kind (FUN_140856fa0, <see cref="NpcScriptTable.PickMonologue"/>). The first
/// content's text, when not empty, goes in the balloon (ShowChatBalloon) and sets m_nTargetId to the kind and m_nIdleMs to 0.
/// Its voice plays at the pet (CEffectService::PlayVoiceAt). CPet::UpdateIdleTime (@0x140b11320, :684-702) runs each frame.
/// It does nothing in a cut scene's sub scene, without a balloon or while the balloon is kept. Otherwise it counts the frame's
/// ms, and a balloon still shown after MonologueShowTime is closed with m_nTargetId and m_nIdleMs back to 0.
/// StateIdlePet::EndOfSequence (@0x1417cfd60, stateidle.cpp:876-891) clears m_nVoiced at a sequence's end while no balloon
/// is shown, so the next sub-state can speak.
/// </summary>
public sealed class PetVoice
{
    /// <summary>The voice kinds StateIdlePet gives (the popupState of the pet's monologue).</summary>
    public const int Idle = 0x5a,       // FUN_1417cfea0 (:914): sub 1 at an idle sequence's end, every m_intervalA
        Hungry = 0x5f,                  // :922: sub 1, every m_intervalB, with no food item for the auto feed
        Sub2To5 = 0x5c,                 // FUN_1417d0140 (:946): subs 2-5, action 0x27
        Sub0F = 0x5d,                   // FUN_1417d0210 (:957): sub 0xf, action 0x42
        Skill = 0x5e,                   // FUN_1417d02e0 (:968): sub 0x10, action 0x43; OnSkillUse (scenestategame.cpp:3343-3347)
        Revive = 0x60,                  // PlayReviveAnimation (:979): sub 0x11, Revive_A; OnTombstone's pet part
        Sub13 = 0x61;                   // FUN_1417d0470 (:990): sub 0x13, action 0x45
    /// <summary>The tired kind StateSummonExpire gives (statesummon.cpp:874), each PetTiredTime through <see cref="Say"/>
    /// (Ms2.Net.Replay.PetExpireState).</summary>
    public const int Tired = 0x5b;

    /// <summary>One pet's voice state (CPet m_nTargetId / m_nIdleMs, StateIdlePet m_nVoiced).</summary>
    public sealed class Pet
    {
        public int ObjectId;
        public int NpcId;
        /// <summary>m_nTargetId: the kind whose text the balloon shows, 0 for none.</summary>
        public int Shown;
        /// <summary>m_nIdleMs.</summary>
        public int IdleMs;
        /// <summary>StateIdlePet m_nVoiced.</summary>
        public bool Voiced;
    }

    readonly NpcScriptTable scripts;
    /// <summary>MonologueShowTime in ms (FUN_140a35ca0 of the constant).</summary>
    public uint ShowTimeMs = 5000;
    /// <summary>FUN_140767ff0, s_random.</summary>
    public Func<uint> Rand = () => (uint)Random.Shared.Next();
    /// <summary>vfunc_127: the pet is shown (<see cref="PetActor.Shown"/>).</summary>
    public Func<Pet, bool> Visible = _ => true;
    /// <summary>ShowChatBalloon(text) on the pet (the value words, the text, the balloon's start).</summary>
    public Action<Pet, string> ShowBalloon = (_, _) => { };
    /// <summary>The balloon's vfunc_3 (closes it).</summary>
    public Action<Pet> HideBalloon = _ => { };
    /// <summary>PlayVoiceAt(voice, the pet's position).</summary>
    public Action<Pet, string> PlayVoice = (_, _) => { };
    /// <summary>The balloon state: null without a balloon, else (shown = FUN_140f48d40, kept = FUN_1418fb6b0).</summary>
    public Func<Pet, (bool Shown, bool Kept)?> Balloon = _ => (false, false);
    /// <summary>FUN_1422b9ea0: a cut scene's sub scene is up.</summary>
    public Func<bool> InSubScene = () => false;

    public PetVoice(NpcScriptTable scripts) => this.scripts = scripts;

    /// <summary>StateIdlePet::PlayPetVoice: once per sub-state (m_nVoiced).</summary>
    public void Play(Pet p, int kind)
    {
        if (p.Voiced) return;
        Say(p, kind);
        p.Voiced = true;
    }

    /// <summary>CPet::FUN_140b114e0(kind).</summary>
    public void Say(Pet p, int kind)
    {
        if (p.Shown == kind || !Visible(p)) return;
        var script = scripts?.PickMonologue(p.NpcId, kind, Rand);
        if (script == null || script.Contents.Count == 0) return;
        var content = script.Contents[0];
        if (!string.IsNullOrEmpty(content.Text))
        {
            ShowBalloon(p, content.Text);
            p.Shown = kind;
            p.IdleMs = 0;
        }
        if (!string.IsNullOrEmpty(content.VoiceId)) PlayVoice(p, content.VoiceId);
    }

    /// <summary>CPet::UpdateIdleTime(fTime), <paramref name="seconds"/> the frame time.</summary>
    public void Update(Pet p, float seconds)
    {
        if (InSubScene()) return;
        if (Balloon(p) is not { } b || b.Kept) return;
        p.IdleMs += (int)(seconds * 1000.0f);       // FUN_14028d260
        if (b.Shown && (uint)p.IdleMs >= ShowTimeMs)
        {
            HideBalloon(p);
            p.Shown = 0;
            p.IdleMs = 0;
        }
    }

    /// <summary>StateIdlePet::EndOfSequence's voice part: m_nVoiced back to 0 when no balloon is shown. True when it was set
    /// (the sub-state goes back to 1 then).</summary>
    public bool SequenceEnded(Pet p)
    {
        if (Balloon(p) is not { } b || b.Shown) return false;
        bool was = p.Voiced;
        p.Voiced = false;
        return was;
    }
}
