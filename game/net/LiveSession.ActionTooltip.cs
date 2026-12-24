using Godot;
using Ms2.Formats.Model;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// The action key's current action as the tooltip (UIActionTooltip 0x4e5c) reads it: the key (m_nCur), the caption
// (vfunc_6) and the target point (vfunc_12).
public partial class LiveSession
{
    /// <summary>
    /// The client key (m_nCur) of the poll's current action: the interact part splits into gathering (4), hold (6), taxi (8),
    /// interact npc (0x11) and interact (0x12) by what its poll picked; <see cref="Ms2.Ui.Hud.ActionTooltipController.NoAction"/>
    /// for none.
    /// </summary>
    public int ActionKeyCode(ActionKeyTarget target) => target switch
    {
        ActionKeyTarget.FunctionCube => FunctionCubeActionState.ActionKey,
        ActionKeyTarget.HomemadeCube => HomemadeCubeActionState.ActionKey,
        ActionKeyTarget.Interact => InteractObjects is { IsGatheringCurrent: true } ? 4
            : holdPolled ? 6 : userFindPolled ? QuestUserFindAction.ActionKey : taxiPolled ? 8 : pullPolled ? 0xd : npcPolled ? 0x11 : 0x12,
        ActionKeyTarget.Hold => 6,
        ActionKeyTarget.QuestUserFind => QuestUserFindAction.ActionKey,
        ActionKeyTarget.PullWeapon => 0xd,
        ActionKeyTarget.RegistUgc => RegistUgcActionState.ActionKey,
        ActionKeyTarget.PutDownLiftable => 0xc,
        ActionKeyTarget.Portal => 0x13,
        ActionKeyTarget.Talk => 0x14,
        ActionKeyTarget.Lift => 0x15,
        ActionKeyTarget.BillBoard => 0x18,
        ActionKeyTarget.Banner => BannerActionState.ActionKey,
        ActionKeyTarget.Reactor => 0x1a,
        ActionKeyTarget.HoldPc => 0x1b,
        ActionKeyTarget.TreeWatering => TreeWateringAction.ActionKey,
        ActionKeyTarget.PickUp => 0x1d,
        ActionKeyTarget.Fishing => 5,
        ActionKeyTarget.FittingDoll => 0xe,   // FittingDollAction::vfunc_5 (@0x14095ba40, actionkeyobject.cpp:2126)
        ActionKeyTarget.Nurturing => NurturingState.ActionKey,
        ActionKeyTarget.ReleasePc => ReleasePcAction.Key,
        _ => Ms2.Ui.Hud.ActionTooltipController.NoAction,
    };

    int pickUpItem;                   // the drop the poll found, 0 for none
    int pickUpCaptionItem = -1;
    string pickUpCaption;

    /// <summary>PickUpAction::vfunc_1 (the global actionkeyobject.cpp:3326): a living own player whose move gate passes, with a drop in reach.</summary>
    public bool PollPickUp()
    {
        pickUpItem = GlobalSurvivalKind != 0 && selfObject >= 0 && !Me.Dead && drops != null && MoveGatePasses() ? drops.NearestItem() : 0;
        return pickUpItem != 0;
    }

    /// <summary>PickUpAction::vfunc_6 (:3340): s_action_pickup with the drop's name.</summary>
    string PickUpCaption()
    {
        if (pickUpItem == 0) return "";
        if (pickUpItem != pickUpCaptionItem || pickUpCaption == null)
        {
            pickUpCaptionItem = pickUpItem;
            var t = CaptionTables();
            pickUpCaption = Ms2.Quest.ClientFormat.Format(t.Common("s_action_pickup") ?? "", t.ItemName(pickUpItem));
        }
        return pickUpCaption;
    }

    /// <summary>The action key manager's vfunc_3 for the interact (0x12) and billboard (0x18) actions when the current action changed
    /// from <paramref name="wasCode"/> to <paramref name="now"/> (Unk_ActionKeyManager::Update, actionkeyobject.cpp:575-588;
    /// <see cref="LiveInteractObjects.LeaveAction"/>). Other keys have their own handlers in the poll.</summary>
    public void LeaveActionKey(int wasCode, ActionKeyTarget now)
    {
        if ((wasCode != 0x12 && wasCode != 0x18) || ActionKeyCode(now) == wasCode) return;
        InteractObjects?.LeaveAction(wasCode == 0x18);
    }

    /// <summary>
    /// The current action's vfunc_6 for the tooltip, by key: gathering 4 (the counted names), hold 6, taxi 8, put down 0xc, interact npc
    /// 0x11, interact 0x12, portal 0x13, lift 0x15, billboard 0x18, reactor 0x1a, hold pc 0x1b; each kept while what it
    /// reads stays the same. The talk's (0x14) is the field talk's (NpcTalk.TalkActionCaption).
    /// </summary>
    public string ActionKeyCaption(int code)
    {
        switch (code)
        {
            case FunctionCubeActionState.ActionKey:
                var fc = functionCubeAction.Current;
                if (fc == null) return "";
                if (fc.Id != functionCubeCaptionId || fc.ItemId != functionCubeCaptionItem || functionCubeCaption == null)
                {
                    functionCubeCaptionId = fc.Id;
                    functionCubeCaptionItem = fc.ItemId;
                    var t = CaptionTables();
                    functionCubeCaption = functionCubeAction.Caption(FieldCubeCells()?.Functions, t.Common, t.ItemName);
                }
                return functionCubeCaption;
            case HomemadeCubeActionState.ActionKey: return HomemadeCubeCaption();
            case NurturingState.ActionKey: return NurturingCaption();
            case 4: return InteractObjects?.GatheringCaption() ?? "";
            case 6: return HoldCaption(CaptionTables());
            case QuestUserFindAction.ActionKey: return QuestUserFindCaption();
            case 0x11:
                var npc = InteractNpcs?.Current;
                if (npc == null) return "";
                if (!ReferenceEquals(npc, npcCaptionNpc) || npcCaption == null)
                {
                    npcCaptionNpc = npc;
                    npcCaption = ActionCaption.Interact(CaptionTables().Common(0x634) ?? "", npc.Row?.Name ?? "");
                }
                return npcCaption;
            case 5: return CaptionTables().Common(0x658) ?? "";            // FishingAction::vfunc_6 (@0x14095d000, :836)
            case 0xd: return CaptionTables().Common(0x63c) ?? "";           // PullObjectWeaponAction::vfunc_6 (@0x14095a940, :1960)
            case 0xc: return CaptionTables().Common(0x63d) ?? "";           // PutDownLiftableAction::vfunc_6 (@0x14095add0, :2017)
            case 8: return CaptionTables().Common(0x64a) ?? "";            // TaxiStationAction::vfunc_6 (@0x14095bfb0, :824)
            case RegistUgcActionState.ActionKey: return UgcBannerCaption(); // RegistUgcAction::vfunc_6 (@0x140959ae0, :1779)
            case 0x12: return InteractObjects?.ActionPickCaption(billBoard: false) ?? "";
            case 0x18: return InteractObjects?.ActionPickCaption(billBoard: true) ?? "";
            case BannerActionState.ActionKey: return BannerActionCaption();
            case 0x13:
                var p = PortalAction.Current;
                if (p == null) return "";
                if (!ReferenceEquals(p, portalCaptionPortal) || p.TargetMap != portalCaptionTarget || p.HasEntity != portalCaptionEntity || portalCaption == null)
                {
                    portalCaptionPortal = p;
                    portalCaptionTarget = p.TargetMap;
                    portalCaptionEntity = p.HasEntity;
                    portalCaption = ActionCaption.Portal(CaptionTables(), p.HasEntity, p.Type, p.TargetMap, PortalCaptionField);
                }
                return portalCaption;
            case 0x15:
                var lift = Liftables.Find(Liftables.Polled);
                if (!ReferenceEquals(lift, liftCaptionLift) || lift?.ItemId != liftCaptionItem || liftCaption == null)
                {
                    liftCaptionLift = lift;
                    liftCaptionItem = lift?.ItemId;
                    liftCaption = ActionCaption.Lift(CaptionTables(), lift != null, lift?.ItemId ?? 0);
                }
                return liftCaption;
            // HoldPCAction::vfunc_6 (@0x14095cad0, :2373-2378): s_action_hold_pc while a player is kept (m_n18)
            case TreeWateringAction.ActionKey: return TreeWateringCaption();
            case 0x1d: return PickUpCaption();
            case ReleasePcAction.Key: return ReleasePcCaption();
            case 0x1b: return HoldPc.Target != 0 ? CaptionTables().Common(HoldPcAction.LabelKey) ?? "" : "";
            case 0x1a:
                var r = polledReactor != 0 ? reactors?.Get(polledReactor) : null;
                var state = r?.State;
                if (polledReactor != reactorCaptionId || !ReferenceEquals(state, reactorCaptionState) || reactorCaption == null)
                {
                    reactorCaptionId = polledReactor;
                    reactorCaptionState = state;
                    var t = CaptionTables();
                    reactorCaption = reactors?.Caption(polledReactor, t.Common) ?? "";
                }
                return reactorCaption;
            case 0xe:
            {
                var doll = PolledFittingDollUid != 0 ? FittingDolls.Get(PolledFittingDollUid) : null;
                if (doll == null) return "";
                if (PolledFittingDollUid != fittingDollCaptionUid || doll.ItemId != fittingDollCaptionItem || fittingDollCaption == null)
                {
                    fittingDollCaptionUid = PolledFittingDollUid;
                    fittingDollCaptionItem = doll.ItemId;
                    var t = CaptionTables();
                    fittingDollCaption = Ms2.Ui.Hud.FittingDollStore.ActionCaption(t.Common(0x646) ?? "", t.ItemName(doll.ItemId));
                }
                return fittingDollCaption;
            }
        }
        return "";
    }
    LivePortal portalCaptionPortal;
    int portalCaptionTarget;
    bool portalCaptionEntity;
    string portalCaption;
    object liftCaptionLift;
    int? liftCaptionItem;
    string liftCaption;
    InteractNpcEntry npcCaptionNpc;
    string npcCaption;
    int reactorCaptionId;
    object reactorCaptionState;
    string reactorCaption;
    string functionCubeCaptionId;
    int functionCubeCaptionItem;
    string functionCubeCaption;
    long fittingDollCaptionUid;
    int fittingDollCaptionItem;
    string fittingDollCaption;

    /// <summary>The current action's vfunc_12: the interact npc's, the interact object's and the billboard's position, the
    /// polled reactor's (ReactorAction::vfunc_12 @0x14095fb80); none for the actions that keep ActionKeyObject's.</summary>
    public Vec3? ActionKeyTargetPoint(int code)
    {
        switch (code)
        {
            case 0x11: return InteractNpcs?.Current?.Position;                                 // InteractNpcAction::vfunc_12 (@0x140959630)
            case 0x13:                                                                             // PortalAction::vfunc_12 (@0x140956060): +75 for type 5
                if (PortalAction.Current is not { } pc) return null;
                return pc.Type == 5 ? pc.Position with { Z = pc.Position.Z + 75 } : pc.Position;
            case 0x12: return InteractObjects?.ActionPick(billBoard: false)?.Position;          // InteractAction::vfunc_12 (@0x140958d50)
            case 0x18: return InteractObjects?.ActionPick(billBoard: true)?.Position;           // the billboard keeps InteractAction's
            case 0x1a:
                if (polledReactor == 0 || reactors?.Get(polledReactor) is not { } r) return null;
                return new Vec3(r.Position.X, r.Position.Y, r.Position.Z);
            case 0xe:
                if (PolledFittingDollUid == 0 || FittingDolls.Get(PolledFittingDollUid) is not { } fd) return null;
                return new Vec3(fd.Position.X, fd.Position.Y, fd.Position.Z);
        }
        return null;
    }

    /// <summary>The current action's vfunc_10, the refresh ask (actionkeyobject.cpp:556-560): HoldAction's m_n18,
    /// FunctionCubeAction's m_n20 (vfunc_10 @0x14095b690, :2027), and FittingDollAction's m_n18 (@0x14095bbf0).</summary>
    public bool ActionKeyRefreshAsked(int code) =>
        (code == 6 && Hold.Refresh)
        || (code == FunctionCubeActionState.ActionKey && functionCubeAction.Changed)
        || (code == 0xe && FittingDollRefresh);

    /// <summary>The current action's vfunc_7 (the title the tooltip compares): InteractAction's object id
    /// (@0x140958c50, the billboard keeps it), ReactorAction's "reactor" (@0x14095faa0); "" for the rest.</summary>
    public string ActionKeyTitle(int code) => code switch
    {
        0x12 => InteractObjects?.ActionPick(billBoard: false)?.Name ?? "",
        0x18 => InteractObjects?.ActionPick(billBoard: true)?.Name ?? "",
        0x1a => "reactor",
        _ => "",
    };

    /// <summary>GetLocalPlayer: the own pc is in the field.</summary>
    public bool HasLocalPlayer => player != null && IsInstanceValid(player);

    static Ms2.Formats.World.FieldData PortalCaptionField(int id)
    {
        try { return Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id); } catch { return null; }
    }

    static Ms2.Ui.GameTables CaptionTables() =>
        Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
}
