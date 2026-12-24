using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part life: the option "Original windows" changed while the journal is open, what it costs open and closed, and what closed
/// windows leave behind. --part texts: every caption at both text sizes, in the language of the run.</summary>
public partial class QuestWindowDriver
{
    const int Openings = 18, WarmUp = 6;

    static IEnumerable<NativeWindowCanvas> Canvases(Node n) =>
        n.GetChildren().SelectMany(Canvases).Concat(n is NativeWindowCanvas c ? new[] { c } : Array.Empty<NativeWindowCanvas>());

    async Task CheckLife()
    {
        foreach (bool original in new[] { true, false })
        {
            Settings.OriginalInventory = original;
            await OpenFresh(original);
            Check(Win == null == original, $"original windows {original}: the next open builds it");
            Settings.OriginalInventory = !original; await Frames(3);
            Check(Win == null == original && Movie.IsVisibleInTree(), $"original windows {original}: the open window stays as it is");
            await Tab(2, 1); await Click(At(QuestWindow.ListX + 200, QuestWindow.ListY + 48)); await Seconds(0.3);
            Check(Movie != null && Log is { IsClosed: false }, $"original windows {original}: the open window still takes the mouse");
            await CloseWindow();
            Check(Movie == null, $"original windows {original}: the open window still closes");
        }

        // the same journal opens again in the frame its native window went: the original must not be laid out by that one
        Settings.OriginalInventory = false;
        await OpenFresh(false);
        Settings.OriginalInventory = true;
        Call("OpenQuestLog", 0); await Seconds(1);
        Check(Log is { Native: null, IsClosed: false } && Movie?.Host.Child("m_questList") != null, "the original opens over the native window's journal");
        await CloseWindow();
        Check(Movie == null, "the original that took the native window's place closes");

        Settings.OriginalInventory = false;
        await CheckIdle();

        var kept = new List<WeakReference>();
        (double Nodes, double Orphans, double Objects, double Textures) first = default;
        for (int i = 0; i < Openings; i++)
        {
            await OpenAndClose(i, kept);
            if (i + 1 == WarmUp) first = await Counts();
        }
        var last = await Counts();
        GD.Print($"quest window: {Openings} openings, nodes {first.Nodes} -> {last.Nodes}, orphans {first.Orphans} -> {last.Orphans}, objects {first.Objects} -> {last.Objects}, textures {first.Textures / 1048576:0.0} -> {last.Textures / 1048576:0.0} MB");
        Check(kept.Count(w => w.IsAlive) == 0, $"{kept.Count(w => w.IsAlive)} players and canvases of closed windows are kept, the last one among them: {kept[^1].IsAlive || kept[^2].IsAlive}");
        Check(last.Nodes <= first.Nodes && last.Orphans <= first.Orphans, "nodes of closed windows are kept");
        Check(last.Objects <= first.Objects + (Openings - WarmUp) / 2, "objects of closed windows are kept");
        Check(last.Textures <= first.Textures + (4 << 20), "textures of closed windows are kept");
    }

    /// <summary>What a frame allocates in which nothing else happens: the lowest tenth of single frames.</summary>
    async Task<long> BytesAFrame(int frames)
    {
        await Seconds(0.6);
        var each = new long[frames];
        for (int i = 0; i < frames; i++)
        {
            long at = GC.GetAllocatedBytesForCurrentThread();
            await Frames(1);
            each[i] = GC.GetAllocatedBytesForCurrentThread() - at;
        }
        Array.Sort(each);
        return each[frames / 10];
    }

    async Task CheckIdle()
    {
        long closed = await BytesAFrame(60);
        await OpenFresh(false); await Away();
        long open = await BytesAFrame(60);
        var canvas = Canvases(Movie).OfType<QuestCanvas>().Single();
        Check(!canvas.IsProcessing() && !Win.Dirty, $"an open journal at rest runs no frames (runs {canvas.IsProcessing()}, to draw {Win.Dirty})");
        // the mouse at rest over a row and over a slot
        await Move(At(QuestWindow.ListX + 200, QuestWindow.ListY + 48));
        long over = await BytesAFrame(60);
        Check(!canvas.IsProcessing(), "a lit row at rest runs no frames");
        await CloseWindow();
        long after = await BytesAFrame(60);
        GD.Print($"quest window: a frame allocates {closed} bytes before the first open, {open} open, {over} with the mouse over a row, {after} closed again");
        Check(open <= closed + 64 && over <= closed + 64 && after <= closed + 64, $"an idle frame allocates more with the journal: {closed}, {open}, {over}, {after} bytes");
    }

    /// <summary>One opening with a lit row, a held button or the options open at the moment it closes.</summary>
    async Task OpenAndClose(int i, List<WeakReference> kept)
    {
        Call("OpenQuestLog", 0);
        await Frames(4);
        Remember(kept);
        await Move(At(QuestWindow.ListX + 200, QuestWindow.ListY + 16 + i % 8 * QuestWindow.RowHeight));
        if (i % 3 == 1) { Button(MouseButton.Left, true); await Frames(2); }
        if (i % 3 == 2) await Click(At(1018, 74));
        if (i % 2 == 0) { Log.Close(); await Seconds(0.5); } else await CloseWindow();
        if (i % 3 == 1) { Button(MouseButton.Left, false); await Frames(1); }
        await Away();
        Check(Movie == null, $"opening {i}: the window is gone");
    }

    // not in the async method: its state would hold them
    [MethodImpl(MethodImplOptions.NoInlining)]
    void Remember(List<WeakReference> kept)
    {
        kept.Add(new WeakReference(Movie.Host.Player));
        kept.Add(new WeakReference(Canvases(Movie).OfType<QuestCanvas>().Single()));
    }

    async Task<(double Nodes, double Orphans, double Objects, double Textures)> Counts()
    {
        for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Frames(5); }
        double Get(Performance.Monitor m) => Performance.GetMonitor(m);
        return (Get(Performance.Monitor.ObjectNodeCount), Get(Performance.Monitor.ObjectOrphanNodeCount), Get(Performance.Monitor.ObjectCount), Get(Performance.Monitor.RenderTextureMemUsed));
    }

    // ---- the texts

    /// <summary>The layers of the canvas with a text that is cut at its field, by the name of the canvas' field that has the layer.</summary>
    static List<string> Cut(QuestCanvas canvas)
    {
        var used = typeof(DrawLayer).GetField("cutsUsed", Private)!;
        bool Has(DrawLayer l) => l != null && (int)used.GetValue(l)! > 0;
        var names = new List<string>();
        foreach (var f in typeof(QuestCanvas).GetFields(Private))
            switch (f.GetValue(canvas))
            {
                case DrawLayer l when Has(l): names.Add(f.Name); break;
                case System.Collections.IEnumerable list and not string:
                    int i = 0;
                    foreach (var o in list) { if (Has(o as DrawLayer ?? LayerOf(o))) names.Add($"{f.Name} {i}"); i++; }
                    break;
                case { } o when Has(LayerOf(o)): names.Add(f.Name); break;
            }
        return names;
    }

    static DrawLayer LayerOf(object part) => part?.GetType().GetField("Layer")?.GetValue(part) as DrawLayer;

    async Task CheckTexts()
    {
        var tips = new Dictionary<int, bool>();     // by quest: does its row explain a cut name
        foreach (int size in new[] { 100, 150 })
        {
            Settings.TextSize = size;
            await OpenFresh(false);
            var canvas = Canvases(Movie).OfType<QuestCanvas>().Single();
            int looked = 0, named = 0;
            async Task Look(string at)
            {
                await Seconds(0.15);
                looked++;
                foreach (string part in Cut(canvas))
                {
                    // a name too long for its row has a tooltip with the whole of it
                    if (part.StartsWith("rows ", StringComparison.Ordinal) && Win.TooltipText(new QuestHit(QuestSpot.Row, Win.List.First + int.Parse(part[5..]))) != null) continue;
                    Check(false, $"text {size} {at}: a text of {part} is cut");
                }
                for (int i = 0; i < Win.RowCount; i++)
                {
                    var n = Win.Row(i);
                    if (!Quest(n)) continue;
                    bool tip = Win.TooltipText(new QuestHit(QuestSpot.Row, i)) != null;
                    named++;
                    if (size == 100) tips[(int)n.Id] = tip;
                    else if (tips.TryGetValue((int)n.Id, out bool was)) Check(tip == was, $"text {size}: the tooltip of quest {n.Id} is {tip}, at 100 it is {was}");
                }
                if (shotDir != null) await TakeText($"text{size}-{at}");
            }
            for (int t = 0; t < Win.Tabs; t++)
                for (int s = 0; s < 3; s++)
                {
                    if (t is 1 or 3 && s == 2) continue;
                    await Tab(t, s);
                    await Look($"tab{t}-{s}");
                    int row = First(Win, Quest);
                    if (row < 0) continue;
                    var (x, y) = Row(Win, row);
                    await Click(At(x, y)); await Away();
                    await Look($"tab{t}-{s}-quest");
                }
            await Tab(0, 1);
            // every button of the journal, three at a time
            for (int from = 0; from < EveryButton.Length; from += 3)
            {
                int skip = from;
                Log.Detail.Buttons = (_, _) => EveryButton.Skip(skip).Take(3).ToArray();
                int row = First(Win, Quest);
                Log.SelectQuest((int)Win.Row(row).Id);
                await Look("buttons-" + from);
                Check(Win.Actions.Count == Math.Min(3, EveryButton.Length - from), $"text {size}: the buttons from {from} show");
            }
            await Click(At(1018, 74)); await Away();
            await Look("options");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using (var all = GetViewport().GetTexture().GetImage())
            {
                // nothing is drawn between the end of the options' texts and the panel's edge
                double right = QuestWindow.BoxX + QuestWindow.BoxWidth;
                var ink = new DrawnInk(all).Box(Screen(Unit(right, QuestWindow.BoxY + 4, 8, QuestWindowState.Settings * QuestWindow.BoxStep - 4)));
                Check(ink == null, $"text {size}: an option's text runs out of the panel ({ink})");
            }
            GD.Print($"quest window texts: size {size}, {looked} places, {named} names, tooltips at {tips.Values.Count(v => v)} of {tips.Count}");
            await CloseWindow();
        }
    }

    async Task TakeText(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        Vector2 from = At(-8, -8), to = At(QuestWindow.Width + 8, QuestWindow.Height + 8);
        using var image = all.GetRegion(new Rect2I((Vector2I)from.Round(), (Vector2I)(to - from).Round()).Intersection(new Rect2I(Vector2I.Zero, all.GetSize())));
        image.SavePng(Path.Combine(shotDir, name + ".png"));
    }
}
