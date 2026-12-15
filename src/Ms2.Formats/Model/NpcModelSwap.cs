namespace Ms2.Formats.Model;

/// <summary>
/// The sequence an npc's new actor starts with after CNpc::FUN_1410951d0 (@0x1410951d0,
/// unit_14108e1e0_npcactorandvibrate.cpp:1608-1613) changes its kfm through GameObject::ChangeModel (gameobject.cpp:331-345,
/// the asset property 0x12383cea). Gamebryo's AnimationService::HandleEntityUpdatedMessage (AnimationService.cpp:646-684) then
/// runs ReplaceAsset (:1368-1388): RemoveEntityFromAssetData -> UnsetActorManager (:1322-1350) keeps the old actor's target
/// sequence, else its current one, as a sequence id (:1333-1337), not a name. SetActorManager (:1276-1318) keeps that id for
/// the new kfm; only without one does it look up the entity's InitialSequence property (:1291-1304), which PCBase::vfunc_9
/// (pcbase.cpp:835-839) set to "Idle_A" when the actor's entity was attached. SetActorSceneGraph (:1391-1406) then calls
/// SetTargetAnimation(id) on the new actor: an id the new kfm lacks plays nothing until the next PlayAnimation (the next
/// sync block's sequence).
/// </summary>
public static class NpcModelSwap
{
    /// <summary>The entity InitialSequence of a PCBase actor (pcbase.cpp:838).</summary>
    public const string InitialSequence = "Idle_A";

    /// <summary>
    /// The sequence id the new actor of <paramref name="kfm"/> plays: the old actor's sequence id
    /// <paramref name="oldSequence"/> (-1 for none) when the new kfm has a sequence of that id, -1 when it does not, and the
    /// InitialSequence's id (-1 when the kfm lacks it) when there was no old sequence.
    /// </summary>
    public static int StartSequence(KfmFile kfm, int oldSequence)
    {
        if (kfm == null) return -1;
        if (oldSequence >= 0) return kfm.ById(oldSequence)?.Id ?? -1;
        return kfm.ByName(InitialSequence)?.Id ?? -1;
    }
}
