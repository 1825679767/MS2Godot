using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot;

/// <summary>
/// The own pc's StateWeddingEmotion (0x47, client/ms2/stateweddingemotiondata.cpp:16-125): entered by
/// <c>WeddingManager::PlayEmotion(1)</c> (proposal <c>Emotion_HandKiss_A</c>) and <c>WeddingManager::OnMode27Accept</c>
/// (<see cref="WeddingEmotionTable"/> animation sequences). The state holds the player in place and returns to
/// <c>StateIdle</c> (1) when the animation sequence finishes or duration expires, or when <c>PlayEmotion(3)</c> stops it.
/// </summary>
public partial class Player
{
    WeddingEmotionPlayback weddingEmotion;
    double weddingEmotionLeft = -1;
    byte[] weddingEmotionTail;
    string weddingEmotionAnim;
    bool weddingEmotionUseTable;
    uint weddingEmotionCode;

    /// <summary>
    /// StateWeddingEmotion::vfunc_4 (@0x140ac67e0, stateweddingemotiondata.cpp:16-54): enters state 0x47 unless dead
    /// or already in 0x47 without <paramref name="data"/>.<see cref="WeddingEmotionPayload.Force"/>. Drops held item
    /// when <see cref="WeddingEmotionPayload.KeepHeldItem"/> is false, then plays the first animation or returns to Idle.
    /// </summary>
    public void EnterWeddingEmotion(WeddingEmotionPayload data, WeddingEmotionTable table)
    {
        if (DeadFlag) return;
        if (State == MoveState.WeddingEmotion && !data.Force) return;
        CancelSkillSequence();                              // the vfunc_59 leaves StateSkill (State::vfunc_5): the own cast ends
        Enter(MoveState.WeddingEmotion);
        if (!data.KeepHeldItem) HeldStateEntered?.Invoke(HeldItemState.TriggerEmotion);
        weddingEmotionTail = Ms2.Net.Packets.StateSync.WeddingEmotionTail(
            data.UseTable, data.Loop, (int)(data.DurationMs / 1000f), unchecked((int)data.Code), data.KeepHeldItem);
        weddingEmotionAnim = data.UseTable ? null : data.Anim;
        weddingEmotionUseTable = data.UseTable;
        weddingEmotionCode = data.Code;
        weddingEmotion = new WeddingEmotionPlayback(data, table, (long)(gameTime * 1000));
        string first = weddingEmotion.StartAnimation();
        if (first == null) { Enter(MoveState.Idle); return; }
        PlayWeddingEmotionAnim(first, restart: false);
    }

    /// <summary>WeddingManager::PlayEmotion(3) (@0x141b869f0, weddingmanager.cpp:1143-1149): leaves state 0x47 back to Idle.</summary>
    public void ExitWeddingEmotionToIdle()
    {
        if (State == MoveState.WeddingEmotion) Enter(MoveState.Idle);
    }

    /// <summary>WeddingManager::FacePartner (@0x141b8a4c0, weddingmanager.cpp:1186): turns the own pc toward a world position.</summary>
    public void FaceWorldPoint(Godot.Vector3 point)
    {
        float dx = point.X - GlobalPosition.X;
        float dz = point.Z - GlobalPosition.Z;
        if (dx * dx + dz * dz > 1e-6f)
            targetYawDeg = Godot.Mathf.RadToDeg(Godot.Mathf.Atan2(dx, dz));
    }

    void PlayWeddingEmotionAnim(string name, bool restart)
    {
        weddingEmotionLeft = -1;
        if (string.IsNullOrEmpty(name) || Anims == null || Anim == null) { Enter(MoveState.Idle); return; }
        string key = Anims.Sequence(name);
        if (key == null) return;
        PlaySequence(key, 1f, restart: restart);
        weddingEmotionLeft = Anim.GetAnimation(key).Length + System.Math.Max(blendHold, 0f);
    }

    /// <summary>StateWeddingEmotion::EndOfSequence (@0x140ac6d10, stateweddingemotiondata.cpp:74-109).</summary>
    void WeddingEmotionUpdate(float dt)
    {
        kVel = Godot.Vector3.Zero;
        if (weddingEmotionLeft < 0 || weddingEmotion == null) return;
        weddingEmotionLeft -= dt;
        if (weddingEmotionLeft > 0) return;
        if (weddingEmotion.NextAnimation((long)(gameTime * 1000)) is not { } next)
        {
            Enter(MoveState.Idle);
            return;
        }
        PlayWeddingEmotionAnim(next.Anim, next.Restart);
    }

    void WeddingEmotionExit()
    {
        weddingEmotion = null;
        weddingEmotionLeft = -1;
        weddingEmotionTail = null;
        weddingEmotionAnim = null;
        weddingEmotionUseTable = false;
        weddingEmotionCode = 0;
    }
}
