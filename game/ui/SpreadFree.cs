using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// Frees released node trees (a closed dialog, <see cref="MovieDialog.QueueFree"/>) a share of each frame at a time,
/// instead of the whole tree in the one frame's delete queue. Each step takes the last leaf of the oldest tree out of the
/// tree and deletes it (children before their parent, the last child first, so no node moves among its siblings) until
/// the frame's share is spent; the root goes last. A tree whose nodes cost more to free than the share allows for (the
/// world map's, about 1900 nodes, took 30 frames) gets more of the frame, so each tree is gone within
/// <see cref="MaxFrames"/> frames of its release. The trees are already out of every registry and not drawn, so the order
/// and the frames it takes change nothing on screen. A tree freed some other way meanwhile (its scene went) is dropped.
/// </summary>
public static class SpreadFree
{
    /// <summary>The main-thread time a frame gives the queue (a full bag, about 2100 nodes and 8-11 ms, takes about ten
    /// frames).</summary>
    public const double FrameShareMs = 1.0;

    /// <summary>The frames a released tree may take at most, from the frame after its release.</summary>
    public const int MaxFrames = 10;

    sealed class Tree
    {
        public Node Root;
        public ulong Due;                  // the last process frame (Engine.GetProcessFrames) it may take
        public int Left = -1;              // its nodes still to free, counted when its walk starts
    }

    static readonly Queue<Tree> trees = new();
    static Node at;                        // where the walk is in the oldest tree
    static SceneTree hooked;

    /// <summary>The trees still being freed (tests).</summary>
    public static int Pending => trees.Count;

    /// <summary>The nodes freed and the time spent, since the start (tests, measurements).</summary>
    public static long Freed { get; private set; }
    public static double SpentMs { get; private set; }

    public static void Add(Node root)
    {
        trees.Enqueue(new Tree { Root = root, Due = Engine.GetProcessFrames() + MaxFrames });
        if (hooked == null && Engine.GetMainLoop() is SceneTree tree) { hooked = tree; tree.ProcessFrame += Step; }
    }

    /// <summary>One frame's share, at the start of the frame's process.</summary>
    static void Step()
    {
        long start = Stopwatch.GetTimestamp(), end = start + (long)(FrameShareMs * Stopwatch.Frequency / 1000);
        ulong frame = Engine.GetProcessFrames();
        Tree paced = null;                 // the tree whose least share of this frame is set
        int must = 0;                      // the nodes it still has to free this frame to be gone by its due frame
        while (trees.Count > 0)
        {
            var t = trees.Peek();
            var root = t.Root;
            if (!GodotObject.IsInstanceValid(root)) { trees.Dequeue(); at = null; continue; }
            if (t.Left < 0) { t.Left = Count(root); at = null; }
            if (paced != t)
            {
                paced = t;
                ulong frames = t.Due > frame ? t.Due - frame + 1 : 1;
                must = (int)(((ulong)t.Left + frames - 1) / frames);
            }
            if (at == null || !GodotObject.IsInstanceValid(at)) at = root;
            for (int n; (n = at.GetChildCount()) > 0;) at = at.GetChild(n - 1);
            var leaf = at;
            if (leaf == root) { trees.Dequeue(); at = null; }
            else at = leaf.GetParent();
            leaf.GetParent()?.RemoveChild(leaf);
            leaf.Free();
            Freed++;
            t.Left--;
            if (must > 0) must--;
            if ((must == 0 || leaf == root) && Stopwatch.GetTimestamp() >= end) break;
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
