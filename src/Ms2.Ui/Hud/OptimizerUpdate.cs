namespace Ms2.Ui.Hud;

/// <summary>
/// COptimizer's update switch, COptimizer::IsUpdateEnabled (optimizer.cpp:639-650): on while both flags are on.
/// <list type="bullet">
/// <item>m_nUpdateOn2 is the field's &lt;ui showHitEffect&gt; (CFieldDataCli m_nShowHitEffect, fielddatacli.cpp:233, 1 by default),
/// set at the field's load (WorldService::FUN_141bcda90 -&gt; COptimizer::FUN_141c1ca80, worldservice_1.cpp:6695):
/// <see cref="FieldShowHitEffect"/>.</item>
/// <item>m_nUpdateOn goes off when a boss npc of class 3 or 4 enters the field (CNpc::vfunc_10,
/// unit_14108e1e0_npcactorandvibrate.cpp:534-537: AddSuppressor for every boss, then FUN_14109ac50(0) for class 3/4 with
/// friendly 0), and on again when the last boss leaves the suppressor set (CNpc::vfunc_14 :613-614 -&gt;
/// COptimizer::RemoveSuppressor, optimizer.cpp:625-636: SetSuppressed(0), FUN_14109ac50(1)). A boss's death keeps it in the
/// set; its object's release takes it out.</item>
/// </list>
/// COptimizer::Reset (optimizer.cpp:526-533, from WorldService::FUN_141bbc580 at the field change, worldservice_1.cpp:9990)
/// clears the set and turns m_nUpdateOn on: one instance per field.
/// The suppressor set is keyed by the npc entity (egf::EntityID), so a key names one npc object, not its object id.
/// </summary>
public sealed class OptimizerUpdate
{
    readonly HashSet<long> suppressors = new();
    bool updateOn = true;

    /// <summary>m_nUpdateOn2: the field's showHitEffect (true when the row leaves it out).</summary>
    public bool FieldShowHitEffect { get; set; } = true;

    /// <summary>COptimizer::IsUpdateEnabled: both flags on.</summary>
    public bool Enabled => FieldShowHitEffect && updateOn;

    /// <summary>m_nSuppressed: a boss is in the set (COptimizer::SetSuppressed).</summary>
    public bool Suppressed => suppressors.Count != 0;

    /// <summary>COptimizer::SetSuppressed (optimizer.cpp:576) from AddSuppressor (:615, the set empty before) and RemoveSuppressor
    /// (:625, the set empty after): the players' hide (<see cref="PlayerOptimizer.SetSuppressed"/>).</summary>
    public System.Action<bool> SuppressedChanged;

    /// <summary>CNpc::vfunc_10 for a boss npc (CNpcData::IsBoss: friendly 0, class 3 and up): AddSuppressor, then for class 3
    /// or 4 m_nUpdateOn off.</summary>
    public void BossAdded(long entity, int npcClass)
    {
        bool first = suppressors.Count == 0;
        suppressors.Add(entity);
        if (first) SuppressedChanged?.Invoke(true);
        if (npcClass == 3 || npcClass == 4) updateOn = false;
    }

    /// <summary>CNpc::vfunc_14 for a boss npc: RemoveSuppressor, which with an empty set does nothing and turns m_nUpdateOn on
    /// once the set becomes empty.</summary>
    public void BossRemoved(long entity)
    {
        if (suppressors.Count == 0) return;
        suppressors.Remove(entity);
        if (suppressors.Count != 0) return;
        SuppressedChanged?.Invoke(false);
        updateOn = true;
    }

    /// <summary>The suppressor key of an npc object: its object id and its spawn count of that id.</summary>
    public static long EntityKey(int objectId, int life) => ((long)life << 32) | (uint)objectId;
}
