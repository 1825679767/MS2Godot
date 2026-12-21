namespace Ms2.Net.Replay;

/// <summary>
/// The effect keys of a PC body's sequences, PCBase::TextKeyEvent's middle branches (@0x14166bf40, pcbase.cpp:1009-1031):
/// a key "effect_&lt;xml&gt;" inserts that effect on the PC (CEffectService::InsertEffect with m_strName the xml, the PC's
/// object kind and SetActor of the PC; nothing keeps it), a key "ani_eff_&lt;xml&gt;" spawns a kept one (FUN_1411a49c0) whose
/// handle, when not 0, goes to m_vecD28 with the sequence in m_unk_d20. PCBase::AnimActivated (@0x14166bec0, :989-995)
/// removes the kept ones (FUN_141679e90 @0x141679e90, :3592-3599: CEffectService::FUN_1411a6060 on each, d20 reset) when
/// another sequence than d20 starts; ~PCBase does it too (:831). The keys are the kfm's: Jump_Damg_A (FALL_DAMAGE) carries
/// Eff_Female_DropDamg / Eff_Male_DropDamg, the voice of a fall that hurts; Damg_* and Down_* the hit voices; Ladder_* the
/// ladder sounds.
/// The kept ids are numbered again in each field's effect layer, so each is removed only in the layer it spawned in.
/// STILL-OPEN: the insert's m_bEmotion (the PC in state 0x35) is not read by anything here.
/// </summary>
public sealed class PcEffectKeys
{
    public const string EffectPrefix = "effect_", KeptPrefix = "ani_eff_";

    readonly List<(int Id, object Layer)> kept = new();   // m_vecD28
    string keptSequence;                                    // m_unk_d20

    /// <summary>InsertEffect on the PC: the xml path (as "CH/Emotion/Eff_Female_DropDamg.xml").</summary>
    public Action<string> Insert;
    /// <summary>FUN_1411a49c0 on the PC: the kept id, 0 when nothing spawned.</summary>
    public Func<string, int> Spawn;
    /// <summary>FUN_1411a6060: a kept effect stops at once.</summary>
    public Action<int> Remove;
    /// <summary>The field's effect layer now (null without one).</summary>
    public Func<object> Layer;

    /// <summary>One key of <paramref name="sequence"/>: whether it was an effect key (played or not).</summary>
    public bool Key(string key, string sequence)
    {
        if (key == null) return false;
        if (key.StartsWith(EffectPrefix, StringComparison.Ordinal))
        {
            if (key.Length > EffectPrefix.Length) Insert?.Invoke(Cut(key, EffectPrefix.Length));
            return true;
        }
        if (key.StartsWith(KeptPrefix, StringComparison.Ordinal))
        {
            int id = key.Length > KeptPrefix.Length && Spawn != null ? Spawn(Cut(key, KeptPrefix.Length)) : 0;
            if (id != 0)
            {
                keptSequence = sequence;
                kept.Add((id, Layer?.Invoke()));
            }
            return true;
        }
        return false;
    }

    /// <summary>PCBase::AnimActivated: a sequence other than the kept ones' removes them.</summary>
    public void Activated(string sequence)
    {
        if (keptSequence != sequence) Clear();
    }

    /// <summary>FUN_141679e90: every kept effect removed.</summary>
    public void Clear()
    {
        if (kept.Count > 0)
        {
            object now = Layer?.Invoke();
            foreach (var (id, layer) in kept)
                if (ReferenceEquals(layer, now)) Remove?.Invoke(id);
            kept.Clear();
        }
        keptSequence = null;
    }

    /// <summary>
    /// The xml path after a key's prefix, cut once per key text and shared by every body: a looping sequence passes the same
    /// keys at each pass (an npc's step effects, a corpse's looping death sequence), and the cut was a new string at each
    /// (88 B for "effect_NPC/Common/Eff_NPC_Step_Grass.xml"). The data's anikeyinfo files carry 3564 effect keys and 24
    /// ani_eff_ keys; past <see cref="MaxCutNames"/> texts a key is cut at each pass as before.
    /// </summary>
    static string Cut(string key, int prefix)
    {
        if (cutNames.TryGetValue(key, out var name)) return name;
        name = key[prefix..];
        if (cutNames.Count < MaxCutNames) cutNames.TryAdd(key, name);
        return name;
    }
    /// <summary>The key texts whose cut path is kept (<see cref="Cut"/>).</summary>
    public const int MaxCutNames = 8192;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> cutNames = new(StringComparer.Ordinal);
    /// <summary>The cut paths kept (the tests' view).</summary>
    public static int CutNamesHeld => cutNames.Count;

    /// <summary>The kept effects not yet removed.</summary>
    public int KeptCount => kept.Count;
}
