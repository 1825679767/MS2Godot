using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// StateAutoInteraction (state 0x39, client/ms2/stateinteractdata.cpp:675-810) and CSmartPushAutoInteraction
/// (smartpush.cpp:1176-1255) on the live session: starts auto-gather/mining/farming/breeding on SmartPush OK,
/// dismounts with RideOffActionAutoInteraction (type 17) when riding, runs the 2000 ms casting bar and
/// "Object_React_C" animation, and sends SendOp::SmartPush(pushId, count, recipeId, true) on finish.
/// </summary>
public partial class LiveSession
{
    AutoInteractionState autoInteraction;
    Func<int, int> autoGatherRecipeType;

    /// <summary>The own player's StateAutoInteraction (0x39) state machine.</summary>
    public AutoInteractionState AutoInteraction => autoInteraction ??= new AutoInteractionState(new AutoInteractionHost(this));

    /// <summary>True while StateAutoInteraction (0x39) is running on the local player.</summary>
    public bool AutoInteracting => autoInteraction is { IsCasting: true };

    /// <summary>CSmartPushAutoInteraction::FUN_140dd3a70 (smartpush.cpp:1176-1200): starts StateAutoInteraction or rides off first.</summary>
    public void StartAutoInteraction(int pushId, int count, int recipeId) => AutoInteraction.Start(pushId, count, recipeId);

    /// <summary>MyPC::vfunc_121 case 0x11 (mypc.cpp:3512-3521): enters StateAutoInteraction (0x39) after a RideOffActionAutoInteraction dismount.</summary>
    void AutoInteractionAfterRideOff(RideOffAction action)
    {
        if (action is RideOffAutoInteraction a) AutoInteraction.Enter(a.Value28, a.Value2C, a.Value30);
    }

    /// <summary>Cancels StateAutoInteraction on local state transitions (skill cast, ride-on, teleport, disconnect).</summary>
    public void CancelAutoInteraction() => autoInteraction?.Cancel();

    /// <summary>Cancels StateAutoInteraction on server state change unless the server set 0x39 (State::vfunc_25).</summary>
    void LeaveAutoInteractionForServerState(int state)
    {
        if (state != AutoInteractionState.StateId) autoInteraction?.Cancel();
    }

    /// <summary>CSmartPushAutoInteractObject::vfunc_6 + FUN_140dd3dd0 (smartpush.cpp:1209-1255): nearby gathering recipe for mastery kind.</summary>
    public int FindNearbyGatheringRecipeForSmartPush(int masteryKind)
    {
        if (InteractObjects == null || player == null || !IsInstanceValid(player)) return 0;
        autoGatherRecipeType ??= id => MasteryRecipesNow.Find(id)?.Type ?? 0;
        return InteractObjects.FindNearbyGatheringRecipe(FieldPortals.ToMs2(player.GlobalPosition), masteryKind, autoGatherRecipeType);
    }

    /// <summary>CSmartPushAutoInteractObject::vfunc_14 (smartpush.cpp:1224-1255) and
    /// CSmartPushAutoFunctionCubeObject::vfunc_14 (smartpush.cpp:1286-1320): nearby recipe for an AutoInteraction
    /// SmartPush reply without vfunc_6 cooldown, home-change, or gathering-effect filters.</summary>
    public int FindAutoInteractionRecipeForSmartPush(string content) => content switch
    {
        "AutoMining" or "AutoMiningBuff" => FindNearbyGatheringRecipeRaw(3),
        "AutoGathering" or "AutoGatheringBuff" => FindNearbyGatheringRecipeRaw(4),
        "AutoBreeding" or "AutoBreedingBuff" => FindNearestFunctionCubeRecipeRaw(5),
        "AutoFarming" or "AutoFarmingBuff" => FindNearestFunctionCubeRecipeRaw(6),
        _ => 0,
    };

    int FindNearbyGatheringRecipeRaw(int masteryKind)
    {
        if (InteractObjects == null || player == null || !IsInstanceValid(player)) return 0;
        autoGatherRecipeType ??= id => MasteryRecipesNow.Find(id)?.Type ?? 0;
        return InteractObjects.FindNearbyGatheringRecipe(FieldPortals.ToMs2(player.GlobalPosition), masteryKind, autoGatherRecipeType, checkEffect: false);
    }

    /// <summary>CSmartPushAutoInteraction::vfunc_3 (smartpush.cpp:1144-1147): counts inventory items by tag when present, else by item id.</summary>
    public int CountInventoryItemForSmartPush(ItemDataTable itemTable, uint itemId, string tag)
    {
        if (itemTable == null) return 0;
        if (!string.IsNullOrEmpty(tag))
        {
            int tagId = ItemTags.ByName(tag);
            if (tagId != 0) return InventoryCount.ByTag(Items, itemTable, tagId, 0, CharacterId, ServerTime);
        }
        return InventoryCount.ById(Items, itemTable, (int)itemId, 0, CharacterId, ServerTime);
    }

    sealed class AutoInteractionHost(LiveSession s) : IAutoInteractionHost
    {
        public bool HasPlayer => s.selfObject >= 0 && s.player != null && IsInstanceValid(s.player);
        public bool IsRiding => HasPlayer && s.player.Mount != null;
        public bool HasHeldItem => s.HeldItem.Held;
        public long NowMs => (long)Time.GetTicksMsec();

        public void DropHeldItem() => s.HeldItem.SendRequestCube(s.Send);   // PC::SendRequestCube() (stateinteractdata.cpp:697)

        public int ActionValueOf(int pushId) =>
            CaptionTables().SmartPush.Get(pushId)?.ActionValue ?? 0;

        public string CommonText(string key) =>
            CaptionTables().Common(key) ?? "";

        public bool StartCasting(ICastingEventListener listener, string text, int durationMs)
        {
            if (s.CastingBar == null) return false;
            s.CastingBar.StartCastingText(listener, text ?? "", durationMs, showTime: false, activeBar: true, endText: "");
            return true;
        }

        public void CancelCasting() => s.CastingBar?.Cancel();

        public void PlayAnimation(string animName, bool loop)
        {
            if (HasPlayer) s.player.StartInteractAnim(animName, loop);
        }

        public void StopAnimation()
        {
            if (HasPlayer) s.player.StopInteractAnim();
        }

        public void Send(IOutPacket packet) => s.Send(packet);

        public void RideOffForAutoInteraction(int pushId, ushort count, int recipeId)
        {
            var ride = s.player?.Mount?.Data;
            var outcome = RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 0, false,
                new RideOffAutoInteractionRequest(pushId, count, recipeId), s.Send);
            if (outcome == RideOff.Outcome.CantRide) s.SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
        }
    }
}
