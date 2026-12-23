using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check: the kill counter (uikillcount) shown by three quick kills, its movie ticked by hand and synced. The
/// grade clip's particle flipbooks (export_effect_particle1, m_particle01/02) stop on their frame 60, an empty frame after
/// the last image's removal: once stopped there, no node of the view under a particle clip draws anything. The same holds
/// for a second show after the first one's hide, which reuses the grade clip (GitHub issue #99). What draws is read from
/// the view on both of its paths (<see cref="As3View.DrawnUnder"/>: nodes, or rendering server items). With a display
/// (not headless) the window is also read back from its viewport with each particle clip shown and hidden, the other
/// particle clip (drawn at the same place) hidden meanwhile: a playing clip changes pixels, a stopped one changes none, and
/// the second show draws each clip as the first one did. A full garbage collection runs between the shows: an item of the
/// rendering server path holds only the RID of the texture it draws, so the entry has to keep the texture itself. The
/// second show reads no atlas: the counter's view keeps the ones the first show drew from, the one of the images that
/// come and go with each kill too (<see cref="KillCountController.KeepsAtlases"/>). A field's leave after the second show lets
/// them go (<see cref="KillCountController.Unload"/>): the third show reads that one again.
/// </summary>
public partial class KillCountParticleCheck : Node
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"kill count particles: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static IEnumerable<AsDisplayObject> Tree(AsDisplayObject o)
    {
        yield return o;
        if (o is AsContainer c) foreach (var ch in c.Children) foreach (var x in Tree(ch)) yield return x;
    }

    SubViewport vp;
    MovieDialog dlg;

    async System.Threading.Tasks.Task Drawn()
    {
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>The pixel channels a particle clip changes when it alone is shown (the other particle clips, drawn at the
    /// same place, hidden meanwhile); -1 headless. A read counts only when the window drew the same with the clip shown
    /// before and after it was hidden (nothing else moved in between); else it is read again. The window as read with the clip
    /// shown is left in <see cref="lastShown"/>.</summary>
    async System.Threading.Tasks.Task<int> PixelsOf(AsDisplayObject p, List<AsMovieClip> parts)
    {
        if (DisplayServer.GetName() == "headless") return -1;
        foreach (var o in parts) if (o != p) o.visible = false;
        int n = -2;
        for (int tries = 0; tries < 8 && n == -2; tries++)
        {
            dlg.View.Sync();
            await Drawn();
            var shown = vp.GetTexture().GetImage().GetData();
            p.visible = false;
            dlg.View.Sync();
            await Drawn();
            var hidden = vp.GetTexture().GetImage().GetData();
            p.visible = true;
            dlg.View.Sync();
            await Drawn();
            var again = vp.GetTexture().GetImage().GetData();
            if (Diff(shown, again) != 0) continue;
            n = Diff(shown, hidden);
            lastShown = shown;
        }
        foreach (var o in parts) o.visible = true;
        dlg.View.Sync();
        return n;
    }

    byte[] lastShown;
    static int Diff(byte[] a, byte[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length && i < b.Length; i++) if (Math.Abs(a[i] - b[i]) > 2) n++;
        return n;
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        uint now = 100_000;
        var c = new KillCountController { TickMs = () => now, Random45 = () => 4, Balloon = _ => { } };
        var model = new UiModel(GameTables.Shared(assets.Packs, assets.Language));
        dlg = new MovieDialog(assets, c, model, new Vector2(1920, 1080));
        dlg.View.AutoPlay = false;
        vp = new SubViewport { Size = new Vector2I(1920, 1080), RenderTargetUpdateMode = SubViewport.UpdateMode.Always, TransparentBg = false };
        AddChild(vp);
        vp.AddChild(dlg);
        GD.Print($"kill count particles: {(dlg.View.Rs ? "rendering server items" : "nodes")}");
        if (!dlg.Loaded) { fails.Add("uikillcount did not load"); return; }
        var player = dlg.Player;
        void Frame() { player.Tick(); dlg.View.Sync(); }
        for (int i = 0; i < 30; i++) Frame();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        const long self = 0x1000_0001;
        var root = (AsDisplayObject)dlg.Host.Entity;
        // one show, then (GitHub issue #99) the window passes, the hide plays out and the effect removes itself; a second
        // show reuses the same grade clip and must play its particles out again
        var firstShow = new Dictionary<string, byte[]>();
        int firstReads = 0;
        for (int show = 1; show <= 3; show++)
        {
            int reads = UiAssets.AtlasMainReads;
            for (int k = 0; k < 3; k++) { now += 500; c.OnHitRecord(self, self, true, 1000, 0, false, 20, 20); for (int i = 0; i < 3; i++) Frame(); }
            if (c.Shown != 3) fails.Add($"show {show}: the counter shows {c.Shown}, not 3");
            var parts = Tree(root).OfType<AsMovieClip>().Where(m => m.InstanceName is "m_particle01" or "m_particle02").ToList();
            if (parts.Count != 2) { fails.Add($"show {show}: {parts.Count} particle clips, not 2"); return; }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var p in parts)
            {
                var drawn = dlg.View.DrawnUnder(p);
                if (drawn is not { Count: > 0 }) fails.Add($"show {show}: {p.InstanceName} draws nothing while it plays (frame {p.currentFrame})");
                int px = await PixelsOf(p, parts);
                GD.Print($"kill count particles: show {show} {p.InstanceName} playing frame {p.currentFrame} drawn {drawn?.Count ?? 0} ({string.Join(", ", (drawn ?? new()).Take(3))}) pixels {(px == -1 ? "not read (headless)" : px == -2 ? "not steady" : px.ToString())}");
                if (px == -2) fails.Add($"show {show}: {p.InstanceName}: the window never drew the same twice");
                if (px == 0) fails.Add($"show {show}: {p.InstanceName} changes no pixel while it plays (frame {p.currentFrame})");
                if (px > 0 && show == 1) firstShow[p.InstanceName] = lastShown;
                if (px > 0 && show == 2 && firstShow.TryGetValue(p.InstanceName, out var first) && Diff(first, lastShown) is int d and > 0)
                    fails.Add($"show 2: {p.InstanceName} draws {d} pixel channels unlike show 1 (frame {p.currentFrame})");
            }
            for (int t = 0; t < 70; t++) Frame();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var p in parts)
            {
                var drawn = dlg.View.DrawnUnder(p) ?? new List<string>();
                int px = await PixelsOf(p, parts);
                GD.Print($"kill count particles: show {show} {p.InstanceName} frame {p.currentFrame} playing {p.isPlaying} children {p.Children.Count} drawn {drawn.Count} pixels {(px == -1 ? "not read (headless)" : px == -2 ? "not steady" : px.ToString())}");
                if (px == -2) fails.Add($"show {show}: {p.InstanceName}: the window never drew the same twice");
                if (px > 0) fails.Add($"show {show}: {p.InstanceName} stopped on frame 60 still changes {px} pixel channels");
                if (p.isPlaying || p.currentFrame != 60) fails.Add($"show {show}: {p.InstanceName} at frame {p.currentFrame}, playing {p.isPlaying}: not stopped on frame 60");
                if (drawn.Count > 0) fails.Add($"show {show}: {p.InstanceName} stopped on frame 60 still draws {string.Join(", ", drawn.Take(5))}");
            }
            reads = UiAssets.AtlasMainReads - reads;
            GD.Print($"kill count particles: show {show} read {reads} atlases");
            if (show == 1) firstReads = reads;
            else if (firstReads == 0) fails.Add("show 1 read no atlas: the second show's count proves nothing");
            else if (show == 2 && reads != 0) fails.Add($"show 2 read {reads} atlases again");
            else if (show == 3 && reads == 0) fails.Add("the atlases of the first field were still held after its leave");
            if (show < 3)
            {
                now += 5000;
                if (show == 1) c.Process(); else c.Unload();
                for (int i = 0; i < 40; i++) Frame();
                if (root.visible) fails.Add("the counter is still shown after its hide played out");
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                await Drawn();
            }
        }
    }
}
