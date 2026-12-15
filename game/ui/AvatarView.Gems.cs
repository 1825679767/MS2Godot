using System.Runtime.CompilerServices;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The gem states of a window avatar: ItemPreview::ApplyItemToAvatar's gem branch (itempreview.cpp:613-620: a gem of type 5, 8
/// or 6) -> UIAvatarPC::FUN_1418bc110 -> AvatarPC::EquipItem (@0x1409f4d80, avatarpc.cpp:610-623), which wears the gem
/// (PCGemEquip::EquipItem) and then enters the gem's state: 5 the tomb (FUN_1409f68e0), 8 fishing (FUN_1409f6950), 6 swimming
/// (FUN_1409f6db0).
/// </summary>
public sealed partial class AvatarView
{
    /// <summary>The tables a gem state reads, once per pack set: the tomb and swim gems of CItemGemPropertyTable, the fishing
    /// rods of CFishingTable, and the GemTombStone (0x67) / GemSwim (0x68) features the tomb and the swim name ask for.</summary>
    sealed class GemTables
    {
        public TombGems Tombs;
        public SwimGems Swims;
        public FishingRods Rods;
        public bool TombFeature, SwimFeature;
        public string SwimAction;      // the action table's WATER_SWIM sequence (vfunc_123(0x31))
    }

    static readonly ConditionalWeakTable<PackSet, GemTables> gemTables = new();

    static GemTables GemTablesOf(PackSet packs) => gemTables.GetValue(packs, p => new GemTables
    {
        Tombs = TombGems.Load(p),
        Swims = SwimGems.Load(p),
        Rods = FishingRods.Load(p),
        TombFeature = Feature(p, TombGems.Feature),
        SwimFeature = Feature(p, SwimGems.Feature),
        SwimAction = Movement.ActionAnims.ActionSequence(p, Movement.ActionAnims.Act.WaterSwim),
    });

    static bool Feature(PackSet packs, int id)
    {
        try { return LobbyFeatures.IsEnabledByName(packs, FeatureTable.Names[id - 1]); }
        catch (System.Exception ex) { GD.PushWarning($"avatar view: feature {id}: {ex.Message}"); return false; }
    }

    const string FishingStart = "Fishing_Start_A", FishingIdle = "Fishing_Idle_A";

    int gemKind, gemItem, gemData;        // the gem state the avatar is in (0 for none), its gem item and the gem's data id
    Node3D gemRoot;                       // the window world's node the preview tomb is made under (not the turned copy)
    Movement.PlayerTombstone tomb;
    bool tombHides;                       // FUN_1409f68e0's SetEnabled(false): the copy is not drawn while the tomb shows
    int heldRod, chairModel, chairEffect, swimEffect;
    bool fishingIdle;                     // StateFishing's sub: false 0x75 (the start sequence), true 0x76 (the idle)
    string swimSequence;                  // the swim's sequence name (the gem's "SwimRun_{kf}" or the action table's), null for none
    SwimGems.Gem swimGem;                 // the worn swim gem's row (PC::GetSwimGem), null for none or the feature off
    double gemPos;
    const int ActWaterSwim = 0x31;        // the swim action StateSwim::vfunc_9 asks the name and the effect of

    /// <summary>
    /// AvatarPC::EquipItem's gem branch for the gem item <paramref name="itemId"/> of type <paramref name="kind"/> whose data id
    /// (the CItem's gem id, ItemPreview::CreatePreviewItem's copy) is <paramref name="dataId"/>; any other kind does nothing.
    /// The same gem again does nothing (the state already runs it). The gem state leaves with a re-dress (the hosts play it
    /// again after <see cref="Refreshed"/>), another gem, or another action.
    /// <list type="bullet">
    /// <item>5, FUN_1409f68e0 (avatarpc.cpp:1027-1034): SetEnabled(false) hides the avatar and PC::FUN_14165cac0 makes the
    /// tomb at ZERO (<see cref="Movement.PlayerTombstone.BuildInWindow"/>); with the GemTombStone feature off the plain tomb.</item>
    /// <item>8, FUN_1409f6950 (avatarpc.cpp:1037-1068): SetEnabled(true) and StateFishing (0x2d) with the gem's rod. vfunc_4
    /// (statefishingdata.cpp:201-222) takes the worn fishing gem's data id, else the state data's rod (FUN_140ddb620, :443-461),
    /// and EquipRod (:464-539): no rod row ends the state (vfunc_59(1): the idle); else the rod item put on as a Variant 3
    /// item (an AvatarPC, class 0x6200044) in the right hand (data whose rod items name no preset: the row's itemCode, <see
    /// cref="Net.HeldTool"/>), the row's chair nif hung on the avatar (AvatarPC::AddExternalNode)
    /// and its chair effect played on the avatar. The sequence (vfunc_9, :385-413) is Fishing_Start_A, then at its end
    /// Fishing_Idle_A (EndOfSequence for a ClonePC, :305-350). The guide is made only while IsFishing (the own player's), never
    /// on the avatar.</item>
    /// <item>6, FUN_1409f6db0: StateSwim (0x1b). vfunc_9 (stateswim.cpp:228-263) with no ridee: PC::GetSwimAnimName(0x31), the
    /// worn swim gem's "SwimRun_{kf}" (the GemSwim feature on and a row), else the action table's swim (vfunc_123(0x31));
    /// each start of it starts the swim effect again (FUN_1417fb440, :323-335: GetSwimEffectName(0x31), the gem's runEffect or
    /// the gender's tube, on the avatar).</item>
    /// </list>
    /// </summary>
    public void PlayGem(int kind, int itemId, int dataId)
    {
        if (copy == null || anim == null || kind is not (TombGems.GemType or FishingRods.GemType or SwimGems.GemType)) return;
        if (gemKind == kind && gemItem == itemId && gemData == dataId) return;
        DropGem(true);
        // the state change leaves the action the avatar played (the instrument state's exit, the emotion, the ride or glide)
        LeaveInstrument();
        emotion = null;
        EndItemActions();
        var t = GemTablesOf(packs);
        anims ??= Movement.ActionAnims.Body(packs, builder, md, anim, bodyDir);
        gemKind = kind; gemItem = itemId; gemData = dataId;
        if (kind == TombGems.GemType) EnterTomb(t);
        else if (kind == FishingRods.GemType) EnterFishing(t);
        else EnterSwim(t);
    }

    /// <summary>The gem's data id (CreateGem's Param1), the item's own id when it has none.</summary>
    int GemRowId => gemData != 0 ? gemData : gemItem;

    void EnterTomb(GemTables t)
    {
        tombHides = true;
        copy.Visible = false;
        if (gemRoot == null || !IsInstanceValid(gemRoot))
        {
            gemRoot = new Node3D { Name = "GemRoot" };
            view.AddChild(gemRoot);
        }
        // pc.cpp:4058-4064: the worn gem of type 5 when the feature is on; a gem with no row still is the gem (no effects).
        // The gem's row is its data id's (CreateGem(subtype, Param1), itempreview.cpp:250): half the KMS tomb items name
        // another tomb's row there.
        var worn = t.TombFeature ? new TombGems.Worn(gemItem, t.Tombs.Find(GemRowId)) : null;
        // the tomb's own builder: Build adds the tomb's archive to its texture look order, which the shared UI builder keeps
        tomb = Movement.PlayerTombstone.BuildInWindow(gemRoot, packs, new ModelBuilder(builder.Spec, packs), worn, EffectLayer());
        if (tomb != null) PortraitView.OwnLights(tomb, PortraitView.ModelViewLightDir);
    }

    void EnterFishing(GemTables t)
    {
        var rod = t.Rods.FindForGem(GemRowId);
        if (rod == null) { IdleBody(); gemKind = 0; return; }   // EquipRod's vfunc_59(1)
        // the rod item, or the row's itemCode where the rod items name no preset (Net.HeldTool)
        var (rodItem, rodSlot) = Net.HeldTool.Rod(Net.HeldTool.Tables(packs), rod);
        if (rodItem != 0 && dressedItems != null && Look.PlayerLook.HoldOn(copy, dressedItems,
                new Ms2.Net.Packets.EquipItem { Id = rodItem, Slot = rodSlot, Amount = 1, Variant = 3 }))
            heldRod = rodItem;
        var fx = EffectLayer();
        if (FishingRods.ModelPath(rod.Chair) is { } chair)
        {
            try { chairModel = fx.HangModel(chair.Archive, chair.Entry, copy); }
            catch (System.Exception ex) { GD.PushWarning($"avatar view: fishing chair {rod.Chair}: {ex.Message}"); }
        }
        if (!string.IsNullOrEmpty(rod.ChairEffect))
            chairEffect = fx.SpawnOn(rod.ChairEffect, copy, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        fishingIdle = false;
        PlaySequence(FishingStart, true);
        gemPos = 0;
    }

    void EnterSwim(GemTables t)
    {
        swimGem = t.SwimFeature ? t.Swims.Find(GemRowId) : null;
        swimSequence = swimGem != null && !string.IsNullOrEmpty(swimGem.Kf) ? "SwimRun_" + swimGem.Kf : t.SwimAction;
        if (anims.Sequence(swimSequence) == null) swimSequence = null;   // no kf: nothing plays and no effect starts (bPlayed false)
        TickSwim(true);
    }

    /// <summary>StateSwim::vfunc_9's play: the swim sequence when it is not playing (PlayAnimation without bForce), and with each
    /// start the run effect again (FUN_1417fb440 stops the last one first). Nothing is made while it plays on.</summary>
    void TickSwim(bool first)
    {
        if (swimSequence == null) return;
        if (!first && anim.IsPlaying()) return;
        if (PlaySequence(swimSequence, first) == null) return;
        if (swimEffect != 0) effects?.FadeOut(swimEffect, 0);
        swimEffect = EffectLayer().SpawnOn(SwimGems.EffectName(ActWaterSwim, swimGem, bodyDir == "male" ? 0 : 1), copy,
            Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
    }

    /// <summary>StateFishing::EndOfSequence for a ClonePC (statefishingdata.cpp:305-350): the start's end gives the idle, the
    /// idle plays on: only the start (sub 0x75) moves on (:345-353), nothing is read once the idle plays.</summary>
    void TickFishing()
    {
        if (fishingIdle) return;
        bool ended = !anim.IsPlaying();
        double pos = anim.CurrentAnimationPosition;
        if (!ended && playingLoops) ended = pos + 1e-4 < gemPos && gemPos <= playingLength + 1e-4;
        gemPos = pos;
        if (!ended) return;
        fishingIdle = true;
        PlaySequence(FishingIdle, true);
        gemPos = 0;
    }

    void TickGem()
    {
        if (anim == null || anims == null) return;
        if (gemKind == FishingRods.GemType) TickFishing();
        else if (gemKind == SwimGems.GemType) TickSwim(false);
    }

    void IdleBody()
    {
        if (anim.HasAnimation("idle")) { anim.Play("idle"); playing = "idle"; }
    }

    /// <summary>The gem state left: the tomb freed (the avatar drawn again), the rod taken off (<paramref name="redress"/>; a
    /// model built again has none), the chair and the state's effects stopped.</summary>
    void DropGem(bool redress)
    {
        if (gemKind == 0 && tomb == null && heldRod == 0 && chairModel == 0 && chairEffect == 0 && swimEffect == 0) return;
        if (tomb != null) { if (IsInstanceValid(tomb)) tomb.QueueFree(); tomb = null; }
        if (tombHides) { tombHides = false; if (copy != null) copy.Visible = !modelHidden; }
        if (chairModel != 0) { effects?.FadeOut(chairModel, 0); chairModel = 0; }
        if (chairEffect != 0) { effects?.FadeOut(chairEffect, 0); chairEffect = 0; }
        if (swimEffect != 0) { effects?.FadeOut(swimEffect, 0); swimEffect = 0; }
        if (heldRod != 0 && redress && copy != null && dressedItems != null) Look.PlayerLook.HoldOn(copy, dressedItems, null);
        heldRod = 0;
        bool wasState = gemKind is FishingRods.GemType or SwimGems.GemType;
        gemKind = 0; gemItem = 0; gemData = 0;
        swimSequence = null; swimGem = null;
        if (redress && wasState && copy != null && anim != null) IdleBody();
    }

#if MS2_TESTHOOKS
    /// <summary>The gem state the avatar is in: its type (5 tomb, 8 fishing, 6 swim; 0 none) and gem item (for the checks).</summary>
    public (int Kind, int Item) GemState => (gemKind, gemItem);
    /// <summary>Whether the preview tomb is in the window's world and the avatar is hidden for it (for the checks).</summary>
    public bool TombShown => tomb != null && IsInstanceValid(tomb) && tomb.IsInsideTree();
    /// <summary>The preview tomb's gem row id (0 for the plain tomb or none) and whether the avatar is drawn (for the checks).</summary>
    public bool CopyDrawn => copy != null && copy.Visible;
    /// <summary>Whether the fishing rod's chair model hangs on the avatar, and its chair effect is kept (for the checks).</summary>
    public (bool Chair, bool Effect) FishingChair => (chairModel != 0 && effects != null && effects.IsKept(chairModel),
        chairEffect != 0 && effects != null && effects.IsKept(chairEffect));
    /// <summary>Whether the swim run effect is kept (for the checks).</summary>
    public bool SwimEffectShown => swimEffect != 0 && effects != null && effects.IsKept(swimEffect);
    /// <summary>The tomb node (for the checks).</summary>
    public Movement.PlayerTombstone PreviewTomb => tomb;
    /// <summary>Whether the gem's data id names its table row (the tomb or swim row with the feature on, the fishing rod) and
    /// whether that gem's feature is on (for the checks).</summary>
    public (bool Row, bool Feature) GemRow
    {
        get
        {
            var t = GemTablesOf(packs);
            return gemKind switch
            {
                TombGems.GemType => (t.Tombs.Find(GemRowId) != null, t.TombFeature),
                SwimGems.GemType => (t.Swims.Find(GemRowId) != null, t.SwimFeature),
                FishingRods.GemType => (t.Rods.FindForGem(GemRowId) != null, true),
                _ => (false, false),
            };
        }
    }
    /// <summary>The rod item held in the right hand for the fishing gem (0 for none; for the checks).</summary>
    public int HeldRod => heldRod;
#endif
}
