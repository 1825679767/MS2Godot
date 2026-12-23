using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--life: the option "Original windows" switched while the window is open, and what fifty openings leave behind.</summary>
public partial class SkillWindowDriver
{
    const int Openings = 50, WarmUp = 10;

    async Task CheckLife()
    {
        bool original = Settings.OriginalInventory;
        foreach (bool on in new[] { !original, original })
        {
            Settings.OriginalInventory = on;
            await Reopen();
            Check(Book.Native == null == on, $"original window {on}: the next open builds it");
            Settings.OriginalInventory = !on; await Frames(3);
            Check(Book.Native == null == on && Dialog.IsVisibleInTree(), $"original window {on}: the open window stays as it is");
        }
        Settings.OriginalInventory = original;
        bool native = Book.Native != null;
        if (native) await CheckHidden();

        // the people in the field talk meanwhile, and their speech bubbles are nodes too
        foreach (var f in hud.GetChildren().OfType<Field>()) f.ProcessMode = ProcessModeEnum.Disabled;
        var kept = new List<WeakReference>();
        (double Nodes, double Orphans, double Objects, double Textures) first = default;
        for (int i = 0; i < Openings; i++)
        {
            await OpenAndClose(i, kept);
            if (i + 1 == WarmUp) first = await Counts();
        }
        var last = await Counts();
        int alive = kept.Count(w => w.IsAlive);
        GD.Print($"skill window: {Openings} openings, {alive} players alive, nodes {first.Nodes} -> {last.Nodes}, orphans {first.Orphans} -> {last.Orphans}, objects {first.Objects} -> {last.Objects}, textures {first.Textures / 1048576:0.0} -> {last.Textures / 1048576:0.0} MB");
        Check(alive <= 1, $"{alive} players of closed windows are kept");
        Check(last.Nodes <= first.Nodes && last.Orphans <= first.Orphans, "nodes of closed windows are kept");
        Check(last.Objects <= first.Objects + Openings / 2, "objects of closed windows are kept");
        Check(last.Textures <= first.Textures + (4 << 20), "textures of closed windows are kept");
        if (native) await CheckClosedAtOnce();
        if (native) await CheckPages();
    }

    /// <summary>Windows closed in the frame they open, before they were drawn, leave no node.</summary>
    async Task CheckClosedAtOnce()
    {
        double Orphans() => Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
        double before = Orphans();
        for (int i = 0; i < 3; i++)
        {
            typeof(HudScene).GetMethod("OpenSkillBook", Private)!.Invoke(hud, null); Book.CloseAtOnce();
            typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null); Field<InventoryController>("inventory").CloseAtOnce();
            await Frames(5);
        }
        Check(Orphans() <= before, $"windows closed in the frame they open: {Orphans() - before} nodes are kept");
    }

    /// <summary>A window hidden in the middle of an animation asks for no frames, and goes on when it is shown.</summary>
    async Task CheckHidden()
    {
        var canvas = Canvases(Dialog).First();
        Move(At(SkillWindow.TabX + SkillWindow.TabStep + 30, SkillWindow.TabY + 16)); await Frames(2);
        bool ran = canvas.IsProcessing();
        Dialog.Visible = false; await Frames(3);
        Check(ran && !canvas.IsProcessing(), $"a hidden window runs no frames (before {ran}, after {canvas.IsProcessing()})");
        Dialog.Visible = true; await Frames(1);
        bool again = canvas.IsProcessing();
        await Seconds(1);
        Check(again && !canvas.IsProcessing(), $"shown again it ends its animation and rests (shown {again}, a second later {canvas.IsProcessing()})");
    }

    static IEnumerable<NativeWindowCanvas> Canvases(Node n) =>
        n.GetChildren().SelectMany(Canvases).Concat(n is NativeWindowCanvas c ? new[] { c } : Array.Empty<NativeWindowCanvas>());

    /// <summary>One opening with a tooltip, a dragged skill and a button held at the moment it closes.</summary>
    async Task OpenAndClose(int i, List<WeakReference> kept)
    {
        typeof(HudScene).GetMethod("OpenSkillBook", Private)!.Invoke(hud, null);
        await Frames(4);
        Remember(kept);
        var s = Book.Jobs.GetSkills(false, true).First(s => s.Data != null && !s.IsSubSkill && s.JobLevel == Book.JobLevel && s.Data.UiX >= 0 && s.Learned);
        Move(SkillAt(s, 40, 43)); await Frames(i % 5 == 0 ? 25 : 2);
        if (i % 3 != 0)
        {
            Button(MouseButton.Left, true); await Frames(1);
            if (i % 3 == 1) for (int n = 1; n <= 3; n++) { Move(SkillAt(s, 40 + n * 12, 43), MouseButtonMask.Left); await Frames(1); }
        }
        if (i % 2 == 0) Book.CloseAtOnce();
        else { Book.Close(); await Seconds(0.3); }
        await Frames(3);
        if (i % 3 != 0) { Button(MouseButton.Left, false); await Frames(1); }
        Move(new Vector2(3, 3)); await Frames(2);
        Check(Dialog == null, $"opening {i}: the window is gone");
    }

    // not in the async method: its state would hold the player
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void Remember(List<WeakReference> kept) => kept.Add(new WeakReference(Dialog.Host.Player));

    async Task<(double Nodes, double Orphans, double Objects, double Textures)> Counts()
    {
        for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Frames(5); }
        double Get(Performance.Monitor m) => Performance.GetMonitor(m);
        return (Get(Performance.Monitor.ObjectNodeCount), Get(Performance.Monitor.ObjectOrphanNodeCount), Get(Performance.Monitor.ObjectCount), Get(Performance.Monitor.RenderTextureMemUsed));
    }

    /// <summary>How many texts of the native window are cut at their fields.</summary>
    static int Cuts(Node dialog)
    {
        var used = typeof(DrawLayer).GetField("cutsUsed", Private)!;
        return Canvases(dialog).Sum(c => ((List<DrawLayer>)typeof(NativeWindowCanvas).GetField("layers", Private)!.GetValue(c)!).Sum(l => (int)used.GetValue(l)!));
    }
}
