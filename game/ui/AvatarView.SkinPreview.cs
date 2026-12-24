using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Caster = Ms2.Audio.SoundMusicEffectState;

namespace Ms2Godot.Ui;

/// <summary>
/// The Mushking skin window's preview on the window avatar (<see cref="AvatarSkinPreview"/> keeps the client's order):
/// <list type="bullet">
/// <item>Tail: the PC's default tail object (TailEffectDefaultID 101, made by the PC ctor) asked for 3 links of the skin's
/// tail row (SetTailEffect), played by the window's own effect layer (<see cref="WindowEffects"/>). The avatar is an AvatarPC
/// (class 0x6200044), so its link nodes hang under the avatar's root, placed behind it once, and ride with it without ever
/// following (taileffectobject.cpp:166-169, :295; <see cref="TailEffectChain.OwnerRooted"/>). A pick that names a
/// row first removes them (FUN_141663ea0).</item>
/// <item>Turn reset (vfunc_20): the turned object's root rotation back to none (the mount while riding, else the avatar),
/// its place kept; the window's angles stay, so the next drag turns from them again.</item>
/// <item>Mount (ShowRidee): the riding row's model for the avatar's gender (<see cref="Mount.Load"/>, the field's build) at
/// the avatar's place and turn, playing Idle_A, lit by its own pair (<see cref="PortraitView.OwnLights"/>), with the row's
/// loopEffect (<see cref="Ms2.Ui.RideeLoopEffect"/>); the avatar on its seat each frame (RideeInterpolator), playing the
/// row's rider idle (StateRide), hidden for a hideRider row. While riding, a drag turns the mount (UIAvatarPC::vfunc_23 is
/// the ridee), about the avatar's pivot.</item>
/// <item>Glide (StateGlide): the glide row's idle sequence and idle effect on the avatar (the field's glide start,
/// PlayerGlide); the avatar stays where it stands: StateGlide's move is ClonePC::vfunc_68 (@0x141086ea0, clonepc.cpp:312) =
/// false and AvatarPC does not override it, and with no input StateGlide::vfunc_8 never picks the run sequence
/// (stateglide.cpp:109-156). The item preview (ItemPreview::ApplyItemToAvatar, FUN_1418bced0) and the Mushking Royale skin
/// window enter it alike.</item>
/// </list>
/// A re-dress (the window's equip list) builds the avatar again: its rider or glide sequence, its glide effect and its
/// hide are put back on the new model.
/// </summary>
public sealed partial class AvatarView
{
    AvatarSkinPreview skin;
    WindowEffects effects;
    PcTails tailLinks;
    TailEffectChain tail;
    TailEffectTable tails;
    Mount mount;
    int glideEffect;

    /// <summary>The preview's state (for the checks); null before the first pick.</summary>
    public AvatarSkinPreview SkinPreview => skin;
    /// <summary>The tail's links alive now (for the checks).</summary>
    public int TailLinkCount => tail?.LinkCount ?? 0;
    /// <summary>The tail row shown (for the checks); 0 for none.</summary>
    public int TailRow => tail?.Data?.Id ?? 0;
    /// <summary>The mount's model (for the checks); null when not riding.</summary>
    public Node3D MountModel => mount?.Visual;
    /// <summary>The window's effect layer (for the checks); null before an effect.</summary>
    public WindowEffects Effects => effects;

    WindowEffects EffectLayer()
    {
        if (effects == null || !IsInstanceValid(effects))
        {
            effects = new WindowEffects(packs, builder.Spec);
            view.AddChild(effects);
        }
        return effects;
    }

    /// <summary>FUN_141663ea0: the tail's count 0 and its links removed.</summary>
    public void StopSkinTail()
    {
        skin?.StopTail();
        tail?.Clear();
    }

    /// <summary>UIAvatarPC::FUN_1418bd150(3, <paramref name="tailId"/>): the turn reset, the idle state, then the tail of
    /// <paramref name="tailId"/> with <see cref="AvatarSkinPreview.TailLinks"/> links (a row the table lacks keeps the
    /// tail's row).</summary>
    public void PreviewSkinTail(int tailId)
    {
        if (copy == null || view == null) return;
        skin ??= new AvatarSkinPreview();
        skin.Tail();
        ResetTurn();
        if (!skin.Riding)
        {
            LeaveItemStates();      // FUN_1409f4cf0's vfunc_59(1, 0, 0, 0) (avatarpc.cpp:603-608): the idle state ends the one before
            StopGlideEffect();
            PlayIdle();
        }
        tails ??= TailEffectTable.Load(packs);
        if (tail == null)
        {
            // the PC ctor makes the tail object only when the default row is there (pc.cpp:734-737)
            if (tails.Find(AvatarSkinPreview.DefaultTail) is not { } row) return;
            // kind 0: a link's request leaves the kind at 0, only the actor is the owner (taileffectobject.cpp:177-182)
            tailLinks = new PcTails(EffectLayer(), TailEffectTable.Empty, copy);
            tail = new TailEffectChain(tailLinks, row, ownerRooted: true);     // AvatarPC: GetClassID() == 0x6200044
        }
        tail.SetCount(AvatarSkinPreview.TailLinks);
        tail.SetData(tails.Find(tailId), TailOwnerNow());
    }

    /// <summary>AvatarPC::ShowRidee of mount item <paramref name="itemId"/> (riding row <paramref name="rideId"/>).</summary>
    public void PreviewSkinRide(int itemId, bool isRideItem, int rideId)
    {
        if (copy == null || view == null) return;
        skin ??= new AvatarSkinPreview();
        if (!skin.Ride(itemId, isRideItem, rideId)) return;
        LeaveItemStates();
        StopGlideEffect();
        DropMount();
        Mount m;
        try { m = Mount.Load(packs, ModelBuilder.Ui(packs, nifXml), rideId, bodyDir == "male" ? 0 : 1); }
        catch (Exception ex) { GD.PushWarning($"avatar view: riding {rideId}: {ex.Message}"); return; }
        mount = m;
        view.AddChild(m.Visual);
        PortraitView.OwnLights(m.Visual, PortraitView.ModelViewLightDir);
        m.PlaySequence("Idle_A");
        var fx = EffectLayer();
        // kind 0: AvatarRidee::vfunc_12 plays the loopEffect with kind 0 and the ridee as the actor (avatarpc.cpp:1365-1371)
        m.LoopFx.Start(m.Data.LoopEffect, fx, path => fx.SpawnOn(path, m.Visual, Caster.CasterSystem, sound: true), h => fx.FadeOut(h, 0));
        Turn();   // the mount at the avatar's place and turn (ShowRidee's SetPosition / SetDirection)
        ApplyRider();
    }

    /// <summary>AvatarPC::FUN_1409f42a0: the glide state with <paramref name="row"/> (null: no glide row, the idle).</summary>
    public void PreviewSkinGlide(GlideData row)
    {
        if (copy == null || view == null) return;
        skin ??= new AvatarSkinPreview();
        if (!skin.Glide(row)) return;
        LeaveItemStates();
        ApplyGlide();
    }

    /// <summary>The ride and the glide are states of their own: the gem's, the instrument's and the emotion's end first.</summary>
    void LeaveItemStates()
    {
        DropGem(true);
        LeaveInstrument();
        emotion = null;
    }

    void ApplyGlide()
    {
        StopGlideEffect();
        var row = skin?.Gliding;
        if (row == null) { PlayIdle(); return; }
        anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
        if (string.IsNullOrEmpty(row.AniIdle) || PlaySequence(row.AniIdle, true) == null) PlayIdle();
        // kind 0: StateGlide's idle effect request sets kind 0, the owner as the actor (stateglide.cpp:144-149)
        if (!string.IsNullOrEmpty(row.EffectIdle)) glideEffect = EffectLayer().SpawnOn(row.EffectIdle, copy, Caster.CasterSystem);
    }

    void StopGlideEffect()
    {
        if (glideEffect != 0) effects?.FadeOut(glideEffect, 0);
        glideEffect = 0;
    }

    void PlayIdle()
    {
        if (anim != null && anim.HasAnimation("idle")) { anim.Play("idle"); playing = "idle"; }
    }

    /// <summary>The rider on the mount: its idle ride sequence, its hide for a hideRider row, on the seat.</summary>
    void ApplyRider()
    {
        if (mount == null || copy == null) return;
        copy.Visible = !modelHidden && !mount.Data.HideRider;
        anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
        if (PlaySequence(Ms2.Net.Replay.StateRideAnim.For(1, 0, mount.Data.Rider), true) == null) PlayIdle();
        FollowSeat();
    }

    void FollowSeat() => copy.GlobalTransform = mount.Seat().ScaledLocal(copy.Scale);

    /// <summary>The drag while riding: the mount turned by <paramref name="r"/> about the avatar's pivot.</summary>
    bool TurnMount(Basis r)
    {
        if (mount?.Visual == null) return false;
        float ms = mount.Data.Scale;
        var p = new Vector3(0, pivot * modelScale, 0);
        mount.Visual.Transform = new Transform3D(r.Scaled(new Vector3(ms, ms, ms)), p - r * p);
        FollowSeat();
        return true;
    }

    /// <summary>vfunc_20(0, 0, 0): the turned object's root rotation back to none, its place kept.</summary>
    void ResetTurn()
    {
        if (mount?.Visual is { } mv)
        {
            float ms = mount.Data.Scale;
            mv.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(ms, ms, ms)), mv.Transform.Origin);
            FollowSeat();
            return;
        }
        copy.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(modelScale, modelScale, modelScale)), copy.Transform.Origin);
    }

    TailOwner TailOwnerNow()
    {
        var g = copy.GlobalPosition;
        // Godot (x, y, z) is the client's (x, -z, y); a turn about Godot +y is the client's about +z (PcTails.Tick)
        return new TailOwner(0, new System.Numerics.Vector3(g.X, -g.Z, g.Y), copy.GlobalRotation.Y, copy.Scale.X);
    }

    /// <summary>The preview's frame: the rider on its seat, then the tail (PC::Update after the ridee's).</summary>
    void TickSkinPreview()
    {
        if (copy == null) return;
        if (mount != null) FollowSeat();
        if (tail != null && tail.Count + tail.LinkCount > 0) tail.Update(TailOwnerNow());
    }

    /// <summary>A rebuilt avatar takes the preview's sequence, effect and hide again.</summary>
    void ReapplySkinPreview()
    {
        if (skin == null || copy == null) return;
        tailLinks?.MoveOwnerRoot(copy);
        if (mount != null) ApplyRider();
        else if (skin.Gliding != null) ApplyGlide();
    }

    /// <summary>The shop's next avatar (ItemPreview::InitWithItem / InitWithItems make a new PC avatar, Show My Equip and Unequip All
    /// ReapplyPose): no mount and no glide. Call it before the <see cref="Refresh"/> that builds the model again, which ends the
    /// emotion and the instrument and puts the pose back.</summary>
    public void EndItemActions()
    {
        DropMount();
        StopGlideEffect();
        skin = null;
    }

    void DropMount()
    {
        if (mount == null) return;
        mount.LoopFx.Stop(effects, h => effects?.FadeOut(h, 0));
        if (IsInstanceValid(mount.Visual)) mount.Visual.QueueFree();
        mount = null;
        // the rider leaves the seat: drawn again (a hideRider mount hid it) and back at its own turn
        if (copy != null && IsInstanceValid(copy)) { copy.Visible = !modelHidden && !tombHides; Turn(); }
    }

    void EndSkinPreview()
    {
        tail?.Destroy();
        tail = null;
        DropMount();
        StopGlideEffect();
    }
}
