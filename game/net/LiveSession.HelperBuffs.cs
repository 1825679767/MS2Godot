using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The own mount's and the own construction guide's AdditionalCliLists. Both are PCBase actors of their own: the Ridee the ride
// on makes (PCBase::vfunc_120, pcbase.cpp:3290-3345) and the guide OnGuideObject makes (scenestategame.cpp:12256-12317), each
// registered by its object id (WorldService::OnObjectCreated), so OnBuff finds them by the packet's owner id
// (FUN_141bd1200, scenestategame.cpp:7591-7603) and the buff goes to their own list (HelperBuffRouter). Each list runs the
// whole AdditionalCliList::Update as its own actor (HelperBuffRouter.Update): its keep effects on that actor's node, its stun
// latch, which the owner's own Unk_PCMove gate reads (FUN_141683ef0, unit_141682f80.cpp:509-511: the mount's keys stop while
// the mount is stunned, the guide's while the guide is), and its alpha, hide reason 3 and scale on that actor's body.
public partial class LiveSession
{
    HelperBuffRouter helperBuffs;

    /// <summary>The own mount's and guide's lists; made with the first helper buff.</summary>
    HelperBuffRouter HelperBuffs => helperBuffs ??= new HelperBuffRouter { NewList = NewHelperList };

    /// <summary>The own mount's list, null without a mount or before its first buff.</summary>
    public AdditionalBuffList OwnRideeBuffs => helperBuffs?.Ridee;

    /// <summary>The own construction guide's list, null without a guide or before its first buff.</summary>
    public AdditionalBuffList OwnGuideBuffs => helperBuffs?.Guide;

    /// <summary>The level rows the helper lists read; the shared AdditionalEffect table unless a check sets it.</summary>
    internal System.Func<uint, ushort, AdditionalLevelData> HelperBuffLevelOf;

    /// <summary>The own mount's object id (the ride on's OnRide id, <see cref="RemoteLayer.OwnRideeObjectId"/>), 0 without one.</summary>
    int OwnRideeId => remote?.OwnRideeObjectId ?? 0;

    /// <summary>The own construction guide's object id (OnGuideObject's nGuideId of a guide whose owner is the local pc), 0
    /// without one.</summary>
    int OwnGuideId => CubeCraft.Guide is { } g && CubeCraft.Owner is { IsLocal: true } ? g.Id : 0;

    /// <summary>The own mount's list stun (FUN_1409709b0 of the ridee's list), for <see cref="Ms2.Ui.InputBlock.RideeStunned"/>.</summary>
    public bool OwnRideeStunned => helperBuffs != null && helperBuffs.RideeStunned(OwnRideeId);

    /// <summary>The own guide's list stun, for <see cref="Ms2.Ui.InputBlock.GuideStunned"/>.</summary>
    public bool OwnGuideStunned => helperBuffs != null && helperBuffs.GuideStunned(OwnGuideId);

    /// <summary>OnBuff's owner (<see cref="HelperBuffRouter.Route"/>) for a packet: the own pc, its mount, its guide or another actor.</summary>
    HelperBuffRouter.Owner BuffOwner(BuffPacket b) => HelperBuffRouter.Route(b.OwnerObjectId, selfObject, OwnRideeId, OwnGuideId);

    /// <summary>CSceneStateGame::OnBuff (FUN_141bd1200, scenestategame.cpp:7591-7603): the packet goes to its owner actor's list,
    /// the own pc's, the own mount's or the own guide's (<see cref="BuffOwner"/>); another actor's buff is the remote layer's.</summary>
    void OnBuff(BuffPacket b)
    {
        var owner = BuffOwner(b);
        if (owner == HelperBuffRouter.Owner.Own)
        {
            if (LiveCheck) GD.Print($"live: own buff {b.Describe()}");
            LastOwnBuff = b;
            if (b.Mode == BuffPacket.Remove) remote?.OwnBuffRemoving(b.OwnerObjectId, b.Key, OwnBuffList?.Find(b.Key));
            if (OwnBuffList != null) OwnBuffList.QueuedRemovals = remote?.OwnRemovals;   // the field's queue, null without one
            OwnBuff(b);
        }
        else if (owner != HelperBuffRouter.Owner.Other) OwnHelperBuff(owner, b);   // the own mount's or guide's own list
#if MS2_TESTHOOKS
        else OtherBuffReceived?.Invoke(b);
#endif
    }

    /// <summary>OnBuff (scenestategame.cpp:7591-7603) whose owner is the own mount or the own guide: its list takes the packet
    /// (Add, Remove or DecodeModifyPacket).</summary>
    void OwnHelperBuff(HelperBuffRouter.Owner kind, BuffPacket b)
    {
        HelperBuffs.Apply(kind, b);
        if (LiveCheck) GD.Print($"live: own {(kind == HelperBuffRouter.Owner.Ridee ? "mount" : "guide")} buff {b.Describe()}");
    }

    /// <summary>A helper's new list: the shared level rows, the server tick, the session's effect service (the keep effects
    /// hang on the helper's node, <see cref="OwnHelperNode"/>) and the helper's body.</summary>
    AdditionalBuffList NewHelperList(HelperBuffRouter.Owner kind, int id)
    {
        var levelOf = HelperBuffLevelOf ??= Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir),
            GameOptions.StringLanguage).Additional.GetLevel;
        return new AdditionalBuffList(levelOf)
        {
            ServerTick = () => GameSession is { } gs ? unchecked((uint)gs.ServerTick) : 0,
            Effects = BuffEffects,
            Body = kind == HelperBuffRouter.Owner.Ridee ? new RideeBuffBody(this) : new GuideBuffBody(this),
        };
    }

    /// <summary>The own mount went or another came (each place that sets <see cref="RemoteLayer.OwnRideeObjectId"/>): the
    /// Ridee's list goes with it (PCBase::vfunc_15's ClearAll, pcbase.cpp:873).</summary>
    void DropOwnRideeBuffs() => helperBuffs?.DropRidee();

    /// <summary>The own guide went (OnGuideObject's removal): its list goes with it.</summary>
    internal void DropOwnGuideBuffs() => helperBuffs?.DropGuide();

    /// <summary>Both helpers went with the field (a new field's RemoteLayer, the own pc made again).</summary>
    void DropOwnHelperBuffs() => helperBuffs?.DropAll();

    /// <summary>The node a buff effect of the own mount or guide hangs on (SetActor of its object id): the mount's visual or
    /// the guide's model root, null for any other id or while that model is not in.</summary>
    internal Node3D OwnHelperNode(int objectId)
    {
        if (objectId == 0) return null;
        if (objectId == OwnRideeId) return player is { } p && IsInstanceValid(p) && p.Mount?.Visual is { } v && IsInstanceValid(v) ? v : null;
        if (objectId == OwnGuideId && constructionGuides != null && CubeCraft.Guide is { } g) return constructionGuides.RootOf(g);
        return null;
    }

    /// <summary>
    /// The helpers' AdditionalCliList::Update each frame with the own pc's (<see cref="HelperBuffRouter.Update"/>): a held list
    /// of a helper that is gone goes first (the backstop of the drops at ride on, ride off, swap, guide removal and field
    /// change); nothing runs while neither helper has a list.
    /// </summary>
    void HelperBuffUpdate()
    {
        if (helperBuffs == null) return;
        helperBuffs.Sync(OwnRideeId, OwnGuideId);
        helperBuffs.Update(!Me.Dead, (float)GetProcessDeltaTime());
    }

    /// <summary>
    /// The own mount's body as its list's alpha pass sets it (the Ridee's PCBase parts): AddHideReason(3) / RemoveHideReason(3)
    /// (pcbase.cpp:1154-1170, its ApplyHideReasons hides the ridee and its shadow), vfunc_31's shadow, vfunc_42's alpha and
    /// vfunc_52's scale (pcbase.cpp:1060-1081). Not a PC nor the MyPC, so FUN_140972770 never skips it for a dead owner, and
    /// IsBattleRiding is 0: the ridee rides nothing, its m_spB10 is null (pcbase.cpp:3182-3187).
    /// </summary>
    sealed class RideeBuffBody : IBuffBody
    {
        readonly LiveSession s;
        public RideeBuffBody(LiveSession s) => this.s = s;
        Mount Mount => s.player is { } p && IsInstanceValid(p) ? p.Mount : null;
        public bool IsPc => false;
        public bool IsLocalPlayer => false;
        public bool IsDead => s.Me.Dead;   // the ridee's current hp is its rider's (pcbase.cpp:3317-3320, :2383-2384)
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) { if (Mount?.Visual is { } v) FieldShadows.SetShadowEnabled(v, on); }
        public void SetListHidden(bool hidden) { }   // the name tag's buff hide: the ridee has no name tag of its own
        public void SetHideReason3(bool on) => Mount?.SetHideReason(Mount.BuffHideReason, on);
        public void SetAlpha(float alpha) { if (Mount?.Visual is { } v) NodeFade.Set(v, alpha, true); }
        public void SetScale(float multiplier, float dt) => Mount?.SetBuffScale(multiplier, dt);
    }

    /// <summary>
    /// The own construction guide's body as its list's alpha pass sets it, as <see cref="RideeBuffBody"/> (CGuideObject is a
    /// PCBase, cubecraft_1.h:68; IsBattleRiding 0, it rides nothing). Its model can be made again (the field's actors went);
    /// the new root takes the hide, alpha and scale the list last gave.
    /// </summary>
    sealed class GuideBuffBody : IBuffBody
    {
        readonly LiveSession s;
        Node3D applied;
        bool hidden, shadowOff;
        float alpha = 1f, ratio = 1f;
        public GuideBuffBody(LiveSession s) => this.s = s;

        /// <summary>The guide's model root, with the last hide, alpha and scale given again when it is a new one.</summary>
        Node3D Root()
        {
            var root = s.OwnHelperNode(s.OwnGuideId);
            if (root == null || ReferenceEquals(root, applied)) return root;
            applied = root;
            if (hidden) root.Visible = false;
            if (shadowOff) FieldShadows.SetShadowEnabled(root, false);
            if (alpha < 1f) NodeFade.Set(root, alpha, true);
            if (ratio != 1f) root.Scale = Vector3.One * ratio;
            return root;
        }
        public bool IsPc => false;
        public bool IsLocalPlayer => false;
        public bool IsDead => false;   // its own copy of the owner's stats at set up (cubecraft_1.cpp:368-373)
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on)
        {
            shadowOff = !on;
            if (Root() is { } r) FieldShadows.SetShadowEnabled(r, on);
        }
        public void SetListHidden(bool on) { }   // no name tag
        public void SetHideReason3(bool on)
        {
            hidden = on;
            if (Root() is { } r) r.Visible = !on;   // the guide has no other hide reason here
        }
        public void SetAlpha(float a)
        {
            alpha = a;
            if (Root() is { } r) NodeFade.Set(r, a, true);
        }
        public void SetScale(float multiplier, float dt)
        {
            var r = Root();
            if (ratio == multiplier) return;
            ratio = BuffScale.Ease(ratio, multiplier, dt);
            if (r != null) r.Scale = Vector3.One * ratio;
        }
    }
}
