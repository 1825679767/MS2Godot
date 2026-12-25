using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// The cubes' scales in flight and as they are now: CCubeMotionManager's scale map (cubemotionmanager.cpp) with the entity
/// property 0x2d7cad2d ("Scale") it writes. AddScale (@0x14115b1e0, :233-238) puts a blend from one scale to another, a new one
/// replacing the entity's old one; Update (@0x14115b540, :383-411) writes from + (to - from) * Unk_EaseOut(ratio) each tick and
/// drops the blend once its timer ran out or its entity is gone. Only the build mode's craft adds any
/// (<see cref="CubeCraftState.RegionCn"/>). Keyed by the cube's cell key; a cube at its own scale has no entry.
/// </summary>
public sealed class CubeScales
{
    /// <summary>The blend's time in FUN_1410aa6f0 and FUN_1410a8af0 (cubecraft_2.cpp:406, :881, :911), milliseconds.</summary>
    public const int Milliseconds = 200;

    struct Blend { public float From, To, Elapsed; }

    readonly Dictionary<int, Blend> blends = new();
    readonly Dictionary<int, float> now = new();
    readonly List<int> step = new();

    /// <summary>The scale the cube at the key was made with (its entity's own "Scale"); null: 1.</summary>
    public Func<int, float> BaseOf;
    /// <summary>A blend started: the field has something to advance.</summary>
    public Action Started;

    /// <summary>The blends in flight.</summary>
    public int Count => blends.Count;

    /// <summary>The cube's scale now (GetPropertyValue 0x2d7cad2d).</summary>
    public float Of(int key) => now.TryGetValue(key, out float s) ? s : Base(key);

    /// <summary>CCubeMotionManager::FUN_14115b4c0 (@0x14115b4c0, :275-278): where the cube's running blend ends.</summary>
    public bool TryTarget(int key, out float to)
    {
        bool runs = blends.TryGetValue(key, out var b);
        to = b.To;
        return runs;
    }

    /// <summary>AddScale from the cube's scale now, over <see cref="Milliseconds"/>.</summary>
    public void Add(int key, float to)
    {
        blends[key] = new Blend { From = Of(key), To = to };
        Started?.Invoke();
    }

    /// <summary>The cube's size against its own scale now (1 = as it was made).</summary>
    public float FactorOf(int key) => now.TryGetValue(key, out float s) && Base(key) is var made && made != 0f ? s / made : 1f;

    /// <summary>The cube at the key is gone: its blend and its scale go with the entity.</summary>
    public void Remove(int key)
    {
        blends.Remove(key);
        now.Remove(key);
    }

    /// <summary>The field ends.</summary>
    public void Clear()
    {
        blends.Clear();
        now.Clear();
    }

    /// <summary>Update's scale pass: every blend advances and hands the cube its size against its own scale
    /// (1 = as it was made).</summary>
    public void Update(float elapsedMs, Action<int, float> apply)
    {
        step.AddRange(blends.Keys);
        foreach (int key in step)
        {
            var b = blends[key];
            b.Elapsed += elapsedMs;
            float value = b.From + (b.To - b.From) * CubeGuide.EaseOut(b.Elapsed / Milliseconds);
            if (b.Elapsed >= Milliseconds) blends.Remove(key); else blends[key] = b;
            if (blends.ContainsKey(key) || value != Base(key)) now[key] = value; else now.Remove(key);
            apply(key, FactorOf(key));
        }
        step.Clear();
    }

    float Base(int key) => BaseOf?.Invoke(key) ?? 1f;
}
