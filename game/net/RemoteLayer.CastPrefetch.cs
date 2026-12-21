using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

// Another player's first cast, made ready at its spawn: the casts it can make (CastPrefetch.Casts: its normal attacks and the
// skills its book lists) have their body sequences read and sampled on a worker, their effect files queued in the field's effect
// preload and their effect sounds decoded on the pool threads, so the first cast takes them ready instead of reading them in its
// frame.
public sealed partial class RemoteLayer
{
    /// <summary>The (gender, job code, skill, level) casts already made ready, packed by <see cref="CastKey"/> (main thread
    /// only): a plain long key, so the spawn does not compile a tuple set's methods on its first use.</summary>
    readonly HashSet<long> castsPrefetched = new();
    /// <summary>Sequences queued for the worker and effect files handed to the preload and the sounds, by <see cref="PrefetchCasts"/>.</summary>
    public int CastSeqsPrefetched, CastFilesPrefetched;
    /// <summary>Of <see cref="CastFilesPrefetched"/>, the files of the casts' chained skills and additional effects (listed by
    /// <see cref="EffectPreload.AddSkill"/>, not a file of the cast itself).</summary>
    public int CastChainFiles;

    /// <summary>The tab skills one player adds at most (<see cref="PrefetchCasts"/>): those it levelled highest.</summary>
    public const int RemoteSkillsPerPlayer = 8;
    /// <summary>The body sequences and effect files the field's players add at most to the prefetch, the normal attacks
    /// included (<see cref="PrefetchCasts"/>): past them only the normal attacks are added.</summary>
    public const int RemoteSeqBudget = 64, RemoteFileBudget = 128;
    /// <summary>The tab skills left out by the per-player count or the field's budget (for the gate).</summary>
    public int CastSkillsSkipped;

    /// <summary>
    /// The casts <paramref name="u"/> can make, made ready on the worker paths (main thread, at the spawn after the body's
    /// actions are loaded): its normal attacks (<see cref="CastPrefetch.Casts"/>), then at most
    /// <see cref="RemoteSkillsPerPlayer"/> of the skills its tab lists, the highest levelled first (tab order between equal
    /// levels), while the field's <see cref="RemoteSeqBudget"/> sequences and <see cref="RemoteFileBudget"/> files last: a
    /// crowded field's players do not queue every skill of every job. Per cast: each motion's body sequence goes to
    /// <see cref="ActionAnims.Prefetch"/> (read, parsed and sampled on a worker, taken by <see cref="SkillAnim"/>), the skill
    /// to the field's effect preload as another player's (<see cref="EffectPreload.AddSkill"/>: its effect files and those of
    /// the skills it chains to and the additional effects it gives, their textures and flipbook frames decoded on the
    /// preload's workers and built in its budgeted main-thread step, as for an npc's), and the files' effect sounds to
    /// <see cref="FieldAudio.PredecodeEffectSounds"/> with the player's job code. A cast already made ready for the gender
    /// and job is skipped; a cast that comes before its data is ready plays as it does without this.
    /// </summary>
    void PrefetchCasts(FieldAddUser u, byte gender, ActionAnims anims)
    {
        if (anims == null || u?.User == null) return;
        skillMotions ??= Ms2.Formats.World.SkillTable.For(packs);
        int job = u.User.JobCode;
        var all = CastPrefetch.Casts(packs, u.Equips, null);
        int normal = all.Count;
        // the tab's levelled skills, highest level first and tab order between equal levels, picked one pass each (no list
        // of new tuples sorted: nothing new compiles at a spawn)
        var skills = u.Skills;
        int levelled = 0;
        for (int i = 0; i < skills.Count; i++)
            if (skills[i].Level > 0 && skills[i].Id > 0) levelled++;
        if (levelled > 0)
        {
            var picked = new bool[skills.Count];
            for (int n = Math.Min(RemoteSkillsPerPlayer, levelled); n > 0; n--)
            {
                int best = -1;
                for (int i = 0; i < skills.Count; i++)
                    if (skills[i].Level > 0 && skills[i].Id > 0 && !picked[i] && (best < 0 || skills[i].Level > skills[best].Level)) best = i;
                picked[best] = true;
                all.Add((skills[best].Id, skills[best].Level));
            }
            CastSkillsSkipped += Math.Max(0, levelled - RemoteSkillsPerPlayer);
        }
        var seqs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        for (int i = 0; i < all.Count; i++)
        {
            var (id, level) = all[i];
            long key = CastKey(gender, job, id, level);
            if (castsPrefetched.Contains(key)) continue;
            oneCast.Clear();
            oneCast.Add((id, level));
            var castSeqs = CastPrefetch.Sequences(skillMotions, oneCast);
            castSeqs.RemoveAll(seq => seen.Contains(seq) || skillAnims.ContainsKey((gender, seq)));
            var castFiles = new List<string>(EffectPreload.SkillFiles(skillMotions, id, Math.Max(1, level)));
            // a tab skill past the field's budget is left to its first cast; the normal attacks always go
            if (i >= normal && (castSeqsQueued + seqs.Count + castSeqs.Count > RemoteSeqBudget
                || CastFilesPrefetched + files.Count + castFiles.Count > RemoteFileBudget)) { CastSkillsSkipped++; continue; }
            castsPrefetched.Add(key);
            foreach (var seq in castSeqs) seen.Add(seq);
            seqs.AddRange(castSeqs);
            files.AddRange(castFiles);
            picks.Add((id, level));
        }
        castSeqsQueued += seqs.Count;
        bakes?.Expect(gender, seqs);   // the pose bake takes them in (RemoteBakes.Expect)
        CastSeqsPrefetched += anims.Prefetch(seqs);
        var preload = npcs.Preload;
        if (preload == null) { CastFilesPrefetched += files.Count; picks.Clear(); return; }
        // each picked cast is listed as the own pc's are (EffectPreload.AddSkill): its files, and the files of the skills its
        // attacks chain to (actionSkill) and of the additional effects they give (actionAdditional, the level's), which a cast
        // plays as its chain fires and its buffs land; each skill and level is walked once per field (AddSkill's own record)
        int from = preload.NpcFiles.Count;
        foreach (var (id, level) in picks) preload.AddSkill(id, level, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        picks.Clear();
        var listedFiles = preload.NpcFiles;
        HashSet<string> own = null;
        for (int i = from; i < listedFiles.Count; i++)
        {
            own ??= new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            if (own.Add(listedFiles[i])) { files.Add(listedFiles[i]); CastChainFiles++; }
        }
        if (files.Count == 0) return;
        CastFilesPrefetched += files.Count;
        FieldAudio.Instance?.PredecodeEffectSounds(preload.Table, files, job);
    }

    /// <summary>The casts <see cref="PrefetchCasts"/> took for one player (its normal attacks and tab skills in the budget).</summary>
    readonly List<(int Id, int Level)> picks = new();

    /// <summary>The sequences the field's players asked for (the budget's count; a sequence the body had is not queued).</summary>
    int castSeqsQueued;
    readonly List<(int Id, int Level)> oneCast = new(1);

    /// <summary>Gender (4 bits), job code (12), skill id (32) and level (16) in one key.</summary>
    static long CastKey(byte gender, int job, int id, int level) =>
        ((long)(gender & 0xF) << 60) | ((long)(job & 0xFFF) << 48) | ((long)(uint)id << 16) | (ushort)level;

    /// <summary>The bodies' queued sequences not read yet are dropped and the ready ones let go (the field left).</summary>
    void DropCastPrefetch()
    {
        foreach (var b in bodies.Values) b.anims?.DropPrefetch();
    }
}
