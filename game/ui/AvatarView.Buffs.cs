using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// The window avatar's own effect list: the AvatarPC is a ClonePC of the own player (clonepc.cpp) whose list holds the own
/// continuous keep effects its shown items grant (<see cref="AdditionalBuffList.CloneKeepEffects"/>, ClonePC::vfunc_151), so
/// their keep effects show on the window's model. The list is cloned when the model is built or dressed again (its equip
/// changes mark the AvatarPC, FUN_1409f64c0) and when the character window marks it (AvatarPC::FUN_1409f64a0, m_bDirty, run by
/// AvatarPC::vfunc_53, avatarpc.cpp:822-836). Nothing runs per frame.
/// </summary>
public sealed partial class AvatarView
{
    /// <summary>The avatar's object id in its own list (m_unk_70, CloneFrom's owner).</summary>
    const int CloneOwnerId = 1;
    AdditionalBuffList cloneBuffs;
    Func<AdditionalBuffList> cloneSource;
    Func<int, ItemData> cloneItemOf;
    readonly List<ItemData> cloneShown = new();

    /// <summary>The source PC's list (m_nSourceId's) and the item data of an id: the list is cloned now and on each mark.</summary>
    public void CloneBuffsFrom(Func<AdditionalBuffList> source, Func<int, ItemData> itemOf)
    {
        cloneSource = source;
        cloneItemOf = itemOf;
        MarkBuffsDirty();
    }

    /// <summary>AvatarPC::FUN_1409f64a0 then vfunc_53: ClonePC::vfunc_151 over the items the model is dressed in (vfunc_152's
    /// shown items, FUN_1411e3000(list, 4, 0, false)).</summary>
    public void MarkBuffsDirty()
    {
        if (cloneSource == null || copy == null || !IsInsideTree()) return;
        cloneBuffs ??= new AdditionalBuffList(static (_, _) => null) { Effects = new CloneEffects(this) };
        cloneShown.Clear();
        if (dressedItems != null)
            foreach (var e in dressedItems)
                if (cloneItemOf?.Invoke(e.Id) is { } d) cloneShown.Add(d);
        cloneBuffs.CloneKeepEffects(cloneSource(), cloneShown, CloneOwnerId);
    }

#if MS2_TESTHOOKS
    /// <summary>The cloned effects' keep effect handles kept in the window now (for the checks).</summary>
    public int ClonedKeepEffectsShown
    {
        get
        {
            int n = 0;
            if (cloneBuffs != null && effects != null)
                foreach (var b in cloneBuffs.Buffs)
                    if (b.KeepEffect != 0 && effects.IsKept(b.KeepEffect)) n++;
            return n;
        }
    }
#endif

    /// <summary>The clone list's effects on the window's model: the field's FUN_1411a49c0 / InsertEffect on the owner's node, here
    /// the avatar in the window's effect layer. The kind is the caster's (FUN_141bd19d0, additionalcli_1.cpp:346-424): only
    /// self-cast effects are cloned (FUN_14096d6b0) and CloneFrom makes the avatar their caster (additionalcli_1.cpp:103-114),
    /// so it is the AvatarPC's kind 1 (AvatarPC::vfunc_58, avatarpc.cpp:743-747).</summary>
    sealed class CloneEffects : IBuffMotionEffects
    {
        readonly AvatarView view;
        public CloneEffects(AvatarView view) => this.view = view;

        public int Keep(string effect, int ownerId, int casterId)
        {
            if (view.copy == null) return 0;
            try { return view.EffectLayer().SpawnOn(effect, view.copy, Ms2.Audio.SoundMusicEffectState.CasterMyPc); }
            catch (Exception ex) { GD.PushWarning($"avatar view: keep effect {effect}: {ex.Message}"); return 0; }
        }

        public void Insert(string effect, int ownerId, int casterId)
        {
            if (view.copy == null) return;
            try { view.EffectLayer().InsertOn(effect, view.copy, Ms2.Audio.SoundMusicEffectState.CasterMyPc); }
            catch (Exception ex) { GD.PushWarning($"avatar view: effect {effect}: {ex.Message}"); }
        }

        public void Stop(int id) => view.effects?.FadeOut(id, 0);

        public bool OwnerShown(int ownerId) => view.copy != null;
    }
}
