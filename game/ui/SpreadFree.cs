using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// Frees released node trees (a closed dialog, <see cref="MovieDialog.QueueFree"/>) a share of each frame at a time,
/// instead of the whole tree in the one frame's delete queue. Each step takes the last leaf of the oldest tree out of the
/// tree and deletes it (children before their parent, the last child first, so no node moves among its siblings) until
/// the frame's share is spent; the root goes last. The share is <see cref="FrameShareMs"/> of the frame's time, or more
/// when the queued trees would otherwise not be gone within <see cref="MaxFrames"/> frames of their release: the frame
/// frees at least the nodes that keep every tree, with the trees queued before it, on time (the trees go oldest first,
/// so a tree's due frame is met only when the ones before it are gone too). Measured (dialog reopen check, three runs): a
/// world map released alone, 6107-6165 nodes, goes in 30 frames of about 205 nodes at 1.0-7.4 ms (49-64 ms in all); a close
/// all of the world map, the bag, the character and the quest log, 9054-9080 nodes, in 30-31 frames of about 300 nodes at
/// 1.0-7.5 ms (57-77 ms).
/// The trees are already out of every registry and not drawn, so the order and the frames it takes change nothing on
/// screen. A tree freed some other way meanwhile (its scene went) is dropped.
/// </summary>
public static class SpreadFree
{
    /// <summary>The main-thread time a frame gives the queue at least (1 ms; the dialog reopen check sets 0 to see the
    /// deadline's share alone).</summary>
    public static double FrameShareMs { get; internal set; } = 1.0;

    /// <summary>The frames a released tree may take at most, from the frame after its release.</summary>
    public const int MaxFrames = 30;

    sealed class Tree
    {
        public Node Root;
        public ulong Due;                  // the last process frame (Engine.GetProcessFrames) it may take
        public int Left;                   // its nodes still to free: the count its owner gave, then counted again if low
    }

    static readonly Queue<Tree> trees = new();
    static Node at;                        // where the walk is in the oldest tree
    static SceneTree hooked;

    /// <summary>The trees still being freed (tests, the perf gate's kept-object read).</summary>
    public static int Pending => trees.Count;

    /// <summary>The nodes freed and the time spent, since the start (tests, measurements).</summary>
    public static long Freed { get; private set; }
    public static double SpentMs { get; private set; }

    /// <summary>The times a tree's given count ran out before its root and the rest was counted (tests).</summary>
    public static int Recounts { get; private set; }

    /// <summary>
    /// Queues <paramref name="root"/>'s tree; <paramref name="nodes"/> is its node count as its owner knows it (the view's
    /// nodes, <see cref="As3View.NodeCount"/>), so the queue does not walk the tree to count it. A count that runs out before
    /// the root is reached is made good by counting what is left then.
    /// </summary>
    public static void Add(Node root, int nodes)
    {
        trees.Enqueue(new Tree { Root = root, Due = Engine.GetProcessFrames() + MaxFrames, Left = Math.Max(nodes, 1) });
        if (hooked == null && Engine.GetMainLoop() is SceneTree tree) { hooked = tree; tree.ProcessFrame += Step; }
    }

    /// <summary>
    /// The nodes this frame has to free so every queued tree is gone by its due frame: the trees go oldest first, so the
    /// nodes of a tree and of every tree before it are shared out over that tree's frames left, and the most of those is
    /// what the frame frees at least.
    /// </summary>
    static int Share(ulong frame)
    {
        long sum = 0, must = 0;
        foreach (var t in trees)
        {
            if (!GodotObject.IsInstanceValid(t.Root)) continue;
            sum += Math.Max(t.Left, 1);
            long frames = t.Due > frame ? (long)(t.Due - frame) + 1 : 1;
            must = Math.Max(must, (sum + frames - 1) / frames);
        }
        return (int)Math.Min(must, int.MaxValue);
    }

    /// <summary>One frame's share, at the start of the frame's process.</summary>
    static void Step()
    {
        long start = Stopwatch.GetTimestamp(), end = start + (long)(FrameShareMs * Stopwatch.Frequency / 1000);
        ulong frame = Engine.GetProcessFrames();
        int must = Share(frame);
        while (trees.Count > 0)
        {
            var t = trees.Peek();
            var root = t.Root;
            if (!GodotObject.IsInstanceValid(root)) { trees.Dequeue(); at = null; continue; }
            if (at == null || !GodotObject.IsInstanceValid(at)) at = root;
            for (int n; (n = at.GetChildCount()) > 0;) at = at.GetChild(n - 1);
            var leaf = at;
            if (leaf == root) { trees.Dequeue(); at = null; }
            else
            {
                at = leaf.GetParent();
                if (t.Left <= 1)
                {
                    // the given count was low: what is left is counted, and the frame's share follows it
                    t.Left = Count(root);
                    Recounts++;
                    must = Math.Max(must, Share(frame));
                }
            }
            leaf.GetParent()?.RemoveChild(leaf);
            leaf.Free();
            Freed++;
            t.Left--;
            must--;
            if (must <= 0 && Stopwatch.GetTimestamp() >= end) break;
        }
        SpentMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (trees.Count == 0) Unhook();
    }

    static int Count(Node n)
    {
        int k = 1;
        for (int i = 0, c = n.GetChildCount(); i < c; i++) k += Count(n.GetChild(i));
        return k;
    }

    static void Unhook()
    {
        if (hooked == null) return;
        if (GodotObject.IsInstanceValid(hooked)) hooked.ProcessFrame -= Step;
        hooked = null;
    }
}
