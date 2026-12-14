using System;
using Godot;
using Ms2.Formats.World;
using Ms2.Net.Replay;

namespace Ms2Godot.Net;

/// <summary>
/// Another PC's body side of StateEmotion / StateEmotionIdle (<see cref="RemotePcStates"/>, stateemotionidle.cpp:196-870):
/// the skill row, the face item's emotion group (m_spD10, PC::vfunc_69's face item), the body's emotion sequences and the
/// name tag offset. The face is the PC's own face emotion (<see cref="FaceEmotion"/>, RemotePcFace.cs).
/// The HP bar offset m_f174 (<see cref="HpBarOffset"/>) moves the PC's world HP bar and its party bar
/// (PCBase::FUN_141670390, pcbase.cpp:2327-2334, read by uihpbar.cpp:243, uishieldbar.cpp:197 and uitamingbar.cpp:177).
/// </summary>
public sealed partial class RemotePc : IEmotionBody
{
    /// <summary>SkillDataTableCli::GetSkillData of an emotion skill id, null without a row.</summary>
    public Func<int, EmotionRow> EmotionRowOf;
    /// <summary>The PC's face item's emotion group (m_spD10) now, null without one.</summary>
    public Func<EmotionGroup> EmotionGroupOf;
    /// <summary>m_f170 (FUN_141670330): added to OffsetPcNametag for the PC's name tag.</summary>
    public Action<float> NameTagOffset;
    /// <summary>m_f174 (FUN_141670360): added to OffsetPcHpbar for the PC's HP bar (PCBase::FUN_141670390, pcbase.cpp:2327-2334).</summary>
    public Action<float> HpBarOffset;
    /// <summary>The PC's m_f174 now, which a bar made later (the party member's bar is made on demand) starts with.</summary>
    public float HpBarExtra { get; private set; }

    public EmotionRow Row(int id) => EmotionRowOf?.Invoke(id);

    public string Animation(string name, int kind) => Ms2.Ui.Skills.EmotionCast.Animation(EmotionGroupOf?.Invoke(), name, kind);

    /// <summary>PCBase::PlayAnimation(name, 1, bForce, false) outside the action table: the kf's own cycle (0 loop, 1 back
    /// and forth, 2 clamp); with <paramref name="force"/> the sequence starts over even when it is the one playing.</summary>
    public EmotionPlay Play(string sequence, bool force)
    {
        if (Anims == null || Anim == null) return default;
        string key = Anims.Sequence(sequence);
        if (key == null || !Anim.HasAnimation(key)) return default;
        if (!force && key == currentName && Anim.IsPlaying()) return default;
        var a = Anim.GetAnimation(key);
        Anims.Kf.TryGetValue(key, out var kf);
        bool loop = kf == null || kf.Cycle == 0;   // the clip runs by this cycle already (ClipCache)
        bool same = key == currentName;
        PlayBlended(key, 1f);
        Anim.SpeedScale = 1f;
        if (same) Anim.Seek(0, true);
        currentAct = -1; currentName = key; textKeys.Restart();
        SequenceBegun();
        return new EmotionPlay(true, a.Length, loop, kf != null ? SequenceEndClock.EndKey(kf.TextKeys) : -1);
    }

    /// <summary>StateEmotionIdle's FUN_141670330 / FUN_141670360 (stateemotionidle.cpp:230-231, :248-249): the name tag's and
    /// the HP bar's offsets.</summary>
    void IEmotionBody.Offsets(float nameTag, float hpBar)
    {
        NameTagOffset?.Invoke(nameTag);
        HpBarExtra = hpBar;
        HpBarOffset?.Invoke(hpBar);
    }

    /// <summary>FUN_14166ef10(anim, 1, 0, false) on this PC's face (<see cref="Ms2.Ui.FaceEmotion.Play"/>).</summary>
    public void Face(string anim) => FaceEmotion?.Play(anim, false, FaceMs);

    /// <summary>FUN_14166f8f0(0, nB) on this PC's face (<see cref="Ms2.Ui.FaceEmotion.ToRest"/>).</summary>
    public void FaceRest(bool force = true) => FaceEmotion?.ToRest(force, FaceMs);
}
