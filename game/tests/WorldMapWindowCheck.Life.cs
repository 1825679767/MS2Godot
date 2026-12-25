using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part life: the option "Original windows" changed while the map is open, what the window costs open and closed, and what
/// closed windows leave behind. --part texts: every caption at both text sizes, in the language of the run.</summary>
public partial class WorldMapWindowDriver
{
    const int Openings = 18, WarmUp = 6;

    async Task CheckLife()
    {
        // the movie opens in the frame in which a native window went
        Settings.OriginalInventory = false;
        await OpenFresh(false);
        foreach (bool original in new[] { true, false })
        {
            Settings.OriginalInventory = original;
            await OpenFresh(original);
            Check(Win == null == original, $"original windows {original}: the next open builds it");
            Settings.OriginalInventory = !original; await Frames(3);
            Check(Win == null == original && Movie.IsVisibleInTree(), $"original windows {original}: the open window stays as it is");
            await Click(At(WorldMapWindow.TabX + WorldMapWindow.TabStep + 90, WorldMapWindow.TabY + 20)); await Drawn();
            Check(Movie != null && Map is { IsClosed: false, SelectedWorld: 103 }, $"original windows {original}: the open window still takes the mouse");
            await CloseWindow();
            Check(Movie == null, $"original windows {original}: the open window still closes");
        }

        Settings.OriginalInventory = false;
        await CheckIdle();

        // the field behind the windows adds and frees effects of its own while they open
        var field = hud.GetNodeOrNull("Field");
        if (field != null) field.ProcessMode = ProcessModeEnum.Disabled;
        var kept = new List<WeakReference>();
        (double Nodes, double Orphans, double Objects, double Textures) first = default;
        for (int i = 0; i < Openings; i++)
        {
            await OpenAndClose(i, kept);
            if (i + 1 == WarmUp) first = await Counts();
        }
        var last = await Counts();
        if (field != null) field.ProcessMode = ProcessModeEnum.Inherit;
        GD.Print($"world map window: {Openings} openings, nodes {first.Nodes} -> {last.Nodes}, orphans {first.Orphans} -> {last.Orphans}, objects {first.Objects} -> {last.Objects}, textures {first.Textures / 1048576:0.0} -> {last.Textures / 1048576:0.0} MB");
        Check(kept.All(w => !w.IsAlive), $"{kept.Count(w => w.IsAlive)} players and canvases of closed windows are kept, the last one among them: {kept[^1].IsAlive || kept[^2].IsAlive}");
        Check(last.Nodes <= first.Nodes && last.Orphans <= first.Orphans, "nodes of closed windows are kept");
        Check(last.Objects <= first.Objects + (Openings - WarmUp) / 2, "objects of closed windows are kept");
        Check(last.Textures <= first.Textures + (4 << 20), "textures of closed windows are kept");
    }

    /// <summary>What a frame allocates in which nothing else happens (<see cref="IdleFrames"/>).</summary>
    async Task<long> BytesAFrame(int frames)
    {
        await Seconds(0.6);
        return await IdleFrames.Bytes(this, frames);
    }

    /// <summary>The scene's own frames before the map was open: the HUD starts its last parts some seconds after it is there, so
    /// this waits until two measures say the same.</summary>
    async Task<long> BytesBefore()
    {
        long last = await BytesAFrame(60);
        for (int i = 0; i < 6; i++)
        {
            await Seconds(4);
            long now = await BytesAFrame(60);
            if (now == last) break;
            last = now;
        }
        return last;
    }

    async Task CheckIdle()
    {
        long closed = await BytesBefore();
        await OpenFresh(false);
        var canvas = Canvases(Movie).OfType<WorldMapCanvas>().Single();
        // the first island has a ship that flies over it, the others nothing that moves
        await Click(On(WorldMapSpot.Island, 1)); await Away(); await Drawn();
        await Seconds(1);
        long open = await BytesAFrame(60);
        Check(!canvas.IsProcessing(), "an open map at rest runs no frames");
        await Move(At(WorldMapWindow.ListX + 150, WorldMapWindow.ListY + 2.5 * WorldMapWindow.RowHeight));
        long over = await BytesAFrame(60);
        Check(!canvas.IsProcessing(), "a lit row at rest runs no frames");
        await Click(On(WorldMapSpot.Island, 0)); await Away(); await Drawn();
        long flying = await BytesAFrame(60);
        await CloseWindow();
        long after = await BytesAFrame(60);
        GD.Print($"world map window: a frame allocates {closed} bytes before the first open, {open} open, {over} with the mouse over a row, {flying} with what flies, {after} closed again");
        Check(new[] { open, over, flying, after }.All(b => b <= closed + 64), $"an idle frame allocates more with the map: {closed}, {open}, {over}, {flying}, {after} bytes");
    }

    /// <summary>One opening with a lit row, a dragged map or the settings open at the moment it closes, some before the pictures are in.</summary>
    async Task OpenAndClose(int i, List<WeakReference> kept)
    {
        Call("ToggleWorldMap");
        await Frames(4);
        Remember(kept);
        if (i % 4 == 0) await Drawn();
        await Move(i % 3 == 1 ? At(700, 600) : At(WorldMapWindow.ListX + 150, WorldMapWindow.ListY + 15 + i % 8 * WorldMapWindow.RowHeight));
        if (i % 3 == 1) { Button(MouseButton.Left, true); await Frames(2); await Move(At(600, 560)); }
        if (i % 3 == 2) await Click(On(WorldMapSpot.Settings));
        if (i % 2 == 0) { Map.Close(); await Seconds(0.5); } else await CloseWindow();
        if (i % 3 == 1) { Button(MouseButton.Left, false); await Frames(1); }
        await Away();
        Check(Movie == null, $"opening {i}: the window is gone");
    }

    // not in the async method: its state would hold them
    [MethodImpl(MethodImplOptions.NoInlining)]
    void Remember(List<WeakReference> kept)
    {
        kept.Add(new WeakReference(Movie.Host.Player));
        kept.Add(new WeakReference(Canvases(Movie).OfType<WorldMapCanvas>().Single()));
    }

    async Task<(double Nodes, double Orphans, double Objects, double Textures)> Counts()
    {
        for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Frames(5); }
        double Get(Performance.Monitor m) => Performance.GetMonitor(m);
        return (Get(Performance.Monitor.ObjectNodeCount), Get(Performance.Monitor.ObjectOrphanNodeCount), Get(Performance.Monitor.ObjectCount), Get(Performance.Monitor.RenderTextureMemUsed));
    }

    // ---- the texts

    /// <summary>The layers with a text that is cut at its field, by the name of the field that has the layer.</summary>
    static List<string> Cut(object owner)
    {
        var used = typeof(DrawLayer).GetField("cutsUsed", Private)!;
        var names = new List<string>();
        void One(string name, object o)
        {
            if (o == null) return;
            foreach (var l in new[] { o }.Concat(o is DrawLayer ? Array.Empty<object>() : o.GetType().GetFields().Where(f => f.FieldType == typeof(DrawLayer)).Select(f => f.GetValue(o))).OfType<DrawLayer>())
                if ((int)used.GetValue(l)! > 0) names.Add(name);
        }
        foreach (var f in owner.GetType().GetFields(Private))
            if (f.GetValue(owner) is System.Collections.IEnumerable and not string and var list) { int i = 0; foreach (var o in list) One($"{f.Name} {i++}", o); }
            else One(f.Name, f.GetValue(owner));
        return names;
    }

    async Task CheckTexts()
    {
        foreach (int size in new[] { 100, 150 })
        {
            Settings.TextSize = size;
            await OpenFresh(false);
            var canvas = Canvases(Movie).OfType<WorldMapCanvas>().Single();
            int looked = 0;
            async Task Look(string at)
            {
                await Seconds(0.15);
                looked++;
                foreach (string part in Cut(canvas).Concat(Cut(canvas.Map).Select(n => "map " + n))) Check(false, $"text {size} {at}: a text of {part} is cut");
                if (shotDir != null) { using var image = await Shot(); image.SavePng(System.IO.Path.Combine(shotDir, $"text{size}-{at}.png")); }
            }
            for (int island = 0; island < Win.Islands; island++)
            {
                await Click(On(WorldMapSpot.Island, island)); await Away(); await Drawn();
                await Look("island" + island);
                // the names over the whole map, a view at a time
                foreach (var f in Win.Fields.Where(f => !f.Scenery).OrderByDescending(f => f.Name.Length).Take(6).ToList())
                {
                    Win.View.Centre(f.X + f.Width / 2, f.Y + f.Height / 2);
                    Map.OnCallback("onMouseClickTile", new object[] { f.Field, false });
                    await Look($"island{island}-{f.Field}");
                }
            }
            await Click(On(WorldMapSpot.Island, 0));
            await Click(On(WorldMapSpot.Settings)); await Away();
            await Look("options");
            await Click(On(WorldMapSpot.FilterOk));
            await Click(On(WorldMapSpot.MissionToggle)); await Away();
            await Look("goals");
            GD.Print($"world map window texts: size {size}, {looked} places");
            await CloseWindow();
        }
    }
}
