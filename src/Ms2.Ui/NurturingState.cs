using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>
/// PC state 0x40 StateNurturing (client/ms2/statenurturing.cpp:162-420): plays Gift / Feed / Play animation
/// (GetActionAnimation @0x140ac13a0), opens the casting bar 0x4e72 with NurturingDuration and label key
/// (FillCastInfo @0x140ac1480), collects usable kind-0x0d nurturing cubes within MasteryObjectInteractionDistance on
/// the same cube Z layer (FUN_1408a1360), sets the nearest nest's pet to StateInterActionSpawnObject (0x19) with the sub,
/// sends FunctionCube mode 4 on enter (SendFunctionCubeMode4 @0x140ac1930) and mode 5 on casting finished
/// (SendFunctionCubeMode5 @0x140ac1a70), and restores the pet to StateIdleSpawnObject (1, sub 0xa2) on exit
/// (vfunc_5 @0x140ac0f80). Moving cancels the state into Walk (vfunc_8 @0x140ac11c0).
/// </summary>
public sealed class NurturingState : ICastingEventListener
{
    public const int StateId = 0x40;
    /// <summary>NurturingCubeAction::vfunc_5 (@0x14095e850, actionkeyobject.cpp:2729).</summary>
    public const int ActionKey = 3;
    /// <summary>GetItemCountByTag(0x79, 0) (functioncubeobject.cpp:1951).</summary>
    public const int FeedItemTag = 0x79;
    public const int SubEat = NurturingPetStates.SubEat, SubPlay = NurturingPetStates.SubPlay, SubGift = NurturingPetStates.SubGift;

    /// <summary>CNurturingCubeObject::FUN_14122bda0 (functioncubeobject.cpp:1951): Unk_Inventory::GetItemCountByTag(0x79, 0) &gt; 0,
    /// counting only items usable by the local player (PC::CanUseItem). Zero allocations.</summary>
    public static bool HasUsableFeedItem(ItemBook items, ItemDataTable table, long characterId, long serverTime, PcItemUse.Pc pc = null) =>
        InventoryCount.ByTag(items, table, FeedItemTag, 0, characterId, serverTime, pc) > 0;

    readonly List<FunctionCubes.Cube> activeCubes = new();
    readonly List<string> sendIds = new();

    public bool Active { get; private set; }
    public int Sub { get; private set; }
    public bool CastFinished { get; private set; }
    public FunctionCubes.Cube TargetCube { get; private set; }
    public IReadOnlyList<FunctionCubes.Cube> ActiveCubes => activeCubes;

    /// <summary>StateNurturing::GetActionAnimation (@0x140ac13a0, statenurturing.cpp:314-324).</summary>
    public static string ActionAnimation(int sub) => sub switch
    {
        SubGift => "Functobj_Gift_A01",
        SubEat => "Functobj_Feed_A01",
        SubPlay => "Functobj_Play_A01",
        _ => "Object_React_C",
    };

    /// <summary>StateNurturing::FillCastInfo (@0x140ac1480, statenurturing.cpp:327-340): label string key.</summary>
    public static string CastLabelKey(int sub) => sub switch
    {
        SubGift => "s_action_nurturing_gifting",
        SubEat => "s_action_nurturing_eating",
        SubPlay => "s_action_nurturing_playing",
        _ => "",
    };

    /// <summary>NurturingCubeAction::vfunc_6 (@0x14095e870, actionkeyobject.cpp:2731-2744): action tooltip string key.</summary>
    public static string ActionCaptionKey(bool giftReady, bool ownHome) =>
        giftReady ? "s_action_nurturing_gift" : ownHome ? "s_action_nurturing_eat" : "s_action_nurturing_play";

    /// <summary>
    /// StateNurturing::vfunc_4 (@0x140ac09e0, statenurturing.cpp:171-235): collects usable nurturing cubes in reach and on
    /// the same Z layer, picks the nearest as the target whose pet enters interaction state 0x19, and fills
    /// <paramref name="mode4Ids"/> (a reused list) for SendFunctionCubeMode4.
    /// </summary>
    public void Enter(int sub, Vector3 playerPos, float interactionDistance, FunctionCubes cubes,
        Func<FunctionCubes.Cube, bool> canUse, out FunctionCubes.Cube nearestTarget, out IReadOnlyList<string> mode4Ids)
    {
        Active = true;
        Sub = sub;
        CastFinished = false;
        TargetCube = null;
        activeCubes.Clear();
        sendIds.Clear();
        float nearest = float.MaxValue;
        if (cubes != null)
        {
            foreach (var c in cubes.All)
            {
                if (c.Kind != 0xd || c.Nurture == null) continue;
                float dist = Vector3.Distance(playerPos, c.Position);
                bool inRange = dist < interactionDistance && FunctionCubes.SameCubeLayer(playerPos, c.Position);
                if (!inRange) continue;
                if (canUse != null && !canUse(c)) continue;
                activeCubes.Add(c);
                sendIds.Add(c.Id);
                if (dist < nearest)
                {
                    nearest = dist;
                    TargetCube = c;
                }
            }
        }
        nearestTarget = TargetCube;
        mode4Ids = sendIds;
    }

    /// <summary>StateNurturing::OnCastingFinished (@0x140ac12a0, statenurturing.cpp:306).</summary>
    public void OnCastingFinished()
    {
        if (Active) CastFinished = true;
    }

    public void OnCastingCancelled() { }

    /// <summary>
    /// StateNurturing::vfunc_3 (@0x140ac10c0, statenurturing.cpp:265-287): when OnCastingFinished has fired, fills
    /// <paramref name="mode5Ids"/> with every cube in <see cref="ActiveCubes"/> that still passes <paramref name="canUse"/>
    /// (SendFunctionCubeMode5 @0x140ac1a70) and returns true so the caller cancels the bar, sends mode 5, and returns to Idle.
    /// </summary>
    public bool TryComplete(Func<FunctionCubes.Cube, bool> canUse, out IReadOnlyList<string> mode5Ids)
    {
        if (!Active || !CastFinished)
        {
            mode5Ids = null;
            return false;
        }
        sendIds.Clear();
        for (int i = 0; i < activeCubes.Count; i++)
        {
            var c = activeCubes[i];
            if (canUse == null || canUse(c)) sendIds.Add(c.Id);
        }
        mode5Ids = sendIds;
        return true;
    }

    /// <summary>The reach of the GMS2 cast end (@0x14059b490, constants +0x9e00): NurturingInteractionDistance (Define default 150), not
    /// the MasteryObjectInteractionDistance of the key and of the cast's start.</summary>
    public static float Gms2CastEndDistance(Ms2.Formats.World.ClientConstants constants) =>
        constants?.Float("NurturingInteractionDistance", 150f) ?? 150f;

    /// <summary>
    /// GMS2 StateNurturing::vfunc_3 (@0x14059b490): at cast completion every nest of the field is collected again; those that
    /// pass <paramref name="canUse"/>, stand within <paramref name="interactionDistance"/> and on the player's layer
    /// (0x1404b70f0) are sent, one packet each.
    /// </summary>
    public bool TryCompleteGms2(Vector3 playerPos, float interactionDistance, FunctionCubes cubes,
        Func<FunctionCubes.Cube, bool> canUse, out IReadOnlyList<string> ids)
    {
        ids = null;
        if (!Active || !CastFinished) return false;
        sendIds.Clear();
        if (cubes != null)
            foreach (var c in cubes.All)
            {
                if (c.Kind != 0xd || c.Nurture == null || canUse != null && !canUse(c)) continue;
                if (Vector3.Distance(playerPos, c.Position) > interactionDistance || !FunctionCubes.SameCubeLayer(playerPos, c.Position)) continue;
                sendIds.Add(c.Id);
            }
        ids = sendIds;
        return true;
    }

    /// <summary>StateNurturing::vfunc_5 (@0x140ac0f80, statenurturing.cpp:245-263): returns the target cube (whose pet
    /// returns to StateIdleSpawnObject sub 0xa2) and clears the state.</summary>
    public FunctionCubes.Cube Exit()
    {
        var target = TargetCube;
        Active = false;
        Sub = 0;
        CastFinished = false;
        TargetCube = null;
        activeCubes.Clear();
        sendIds.Clear();
        return target;
    }
}
