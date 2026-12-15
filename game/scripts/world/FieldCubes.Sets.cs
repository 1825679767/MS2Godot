using Godot;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The placed cubes' set items and house effect (<see cref="CubeSetEffects"/>, CubeMapInformationService f440 / f348 / f338):
/// a cube's entity load runs its house effect and set membership, then every set once the field's cubes are in (the field's
/// own cubes at <see cref="BindSets"/>, a LoadCubes batch's once the batch is in, each later one at its Placed change); a
/// removal or replacement runs its set (FUN_1410bec60). A set piece's aniWork / aniIdle plays on the cube's actor; one not spawned yet plays it when it spawns.
/// </summary>
public sealed partial class FieldCubes : CubeSetEffects.IView
{
    CubeSetEffects sets;
    System.Func<CubeSetEffects.HouseFacts> houseFacts;
    // the sequence a set pass played on a cell's actor last (the actor spawned later, or made again, plays it)
    readonly System.Collections.Generic.Dictionary<int, string> setSequences = new();

    /// <summary>The set and house effects' tables: the ugcmapsetitem sets, the item's housing setItemID, the effect count
    /// limit, the common resource's TROPHY_BUFF path and the field facts the house effect reads (live: the field's UGC map, its
    /// indoor flag and the own account; none offline). The cubes placed already load now and every set runs (f248 on).</summary>
    public void BindSets(Ms2.Ui.Items.UgcMapSetItemTable table, System.Func<int, uint> setItemOf, int limit, string houseEffect,
        System.Func<CubeSetEffects.HouseFacts> facts)
    {
        sets?.Clear();
        cells.BatchLoaded -= RunSetsAfterLoad;
        cells.BatchLoaded += RunSetsAfterLoad;
        sets = new CubeSetEffects(cells, table, setItemOf, itemOf, limit, houseEffect, this);
        houseFacts = facts;
        var f = facts?.Invoke() ?? default;
        foreach (int key in cells.PlacedKeys)
            if (cells.TryCubeItemAtKey(key, out var item) && item != null && item.ItemId != 0) sets.Loaded(key, item.ItemId, f, false);
        sets.RunAll();
    }

    // OnChanged's part: a placed cube loads (its sets run unless a LoadCubes batch is placing it), a removed one leaves its set
    void SetsChanged(CubeChange c)
    {
        if (sets == null) return;
        if (c.Kind is CubeChangeKind.Removed or CubeChangeKind.MapRemoved) setSequences.Remove(c.Key);
        sets.Changed(c, houseFacts);
    }

    // a LoadCubes batch is in (f248, cubemapinformationservice_3.cpp:5708-5709): every set runs once
    void RunSetsAfterLoad() => sets?.RunAll();

    void ClearSets()
    {
        cells.BatchLoaded -= RunSetsAfterLoad;
        sets?.Clear();
        sets = null;
        setSequences.Clear();
    }

    // a spawned actor plays the sequence its set gave it before
    void PlaySetSequence(int key, AnimatedNode node)
    {
        if (setSequences.TryGetValue(key, out var seq)) node.Actor?.PlayAnimation(seq, force: true);
    }

    bool CubeSetEffects.IView.IsActor(int key)
    {
        if (animByCell.ContainsKey(key) || kfmWaiting.ContainsKey(key)) return true;
        if (!placed.TryGetValue(key, out var p) || p.Entity == null) return false;
        return p.Entity.Raw.ModelName == "MS2FunctionCubeKFM" || (p.Entity.Flat != null && p.Entity.Flat.Mixins.Contains("Actor"));
    }

    void CubeSetEffects.IView.PlayAnimation(int key, string sequence)
    {
        if (string.IsNullOrEmpty(sequence)) return;
        setSequences[key] = sequence;
        if (animByCell.TryGetValue(key, out var node)) node.Actor?.PlayAnimation(sequence, force: true);
    }

    // the effect at the entity root, m_nObject 0 (cubemapinformationservice_3.cpp:2932, :5121): no set row names an
    // effectNode (CubeSetEffectsTests.EverySetRowWorksWhenCompleteAndIdlesWhenNot)
    int CubeSetEffects.IView.Spawn(int key, string effect, string node)
    {
        if (effects == null || !placed.TryGetValue(key, out var p) || p.Entity == null) return 0;
        return effects.Spawn(effect, p.Entity.Transform, false, 0);
    }

    void CubeSetEffects.IView.Stop(int handle) => effects?.FadeOut(handle, 0);

#if MS2_TESTHOOKS
    /// <summary>The live harness: the kept set and house effects at a cell, and the actor sequence its set played.</summary>
    public string SetsScripted(int key)
        => $"set {(sets?.SetEffectAt(key) ?? 0)} house {(sets?.HouseEffectAt(key) ?? 0)} seq {(setSequences.TryGetValue(key, out var s) ? s : "-")}";
#endif
}
