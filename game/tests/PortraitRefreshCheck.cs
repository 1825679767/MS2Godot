using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/portrait_refresh.tscn) of the game menu's face portrait copying the own items again
/// (PortraitPC: the item events mark it, ClonePC::FUN_1410873b0 clonepc.cpp:420; vfunc_53 portraitpc.cpp:240-244 calls
/// vfunc_149 portraitpc.cpp:145-174, which copies CollectShownItems):
/// <list type="bullet">
/// <item>without a mark the copy is not dressed again, however many frames pass;</item>
/// <item>marked, the next frame dresses the copy in the source's items: a cap put on hangs its model on the copy, once;</item>
/// <item>marked again after the cap is taken off, the copy wears no cap;</item>
/// <item>a stand-in session put in <see cref="LiveSession.Instance"/> is subscribed and marks the copy once (the own
/// AddUser's CreatePortraitPC); its <see cref="LiveSession.OwnLookChanged"/> dresses the copy again, once;</item>
/// <item>a second session in its place (a relog) is subscribed in turn and marks once; the first session's change no longer
/// dresses the copy, the second's does.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class PortraitRefreshCheck : Node
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"portrait refresh: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var models = packs.Exists("Xml", "itemmodel/113.xml") ? PackXml.Parse(packs.Read("Xml", "itemmodel/113.xml"))
            : Ms2.Formats.World.PerFileTable.ItemModels(packs, 113);
        var caps = (models?.Descendants("ItemModel") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
            .Select(e => (int)e.Attribute("id")).Where(i => i / 100000 == 113).ToList();
        if (caps.Count == 0) { fails.Add("no cap models"); return; }
        var pv = PortraitView.Create(packs, Settings.NifXml);
        if (pv == null) { fails.Add("no portrait built"); return; }
        AddChild(pv);
        await Frames(2);
        var start = Look.PlayerLook.OfflineWorn?.Where(i => i.Slot != EquipSlot.CP).ToList() ?? new List<EquipItem>();
        IEnumerable<EquipItem> shown = start;
        pv.Source = () => (shown, null);
        int before = pv.Recopies;
        await Frames(3);
        if (pv.Recopies != before) fails.Add($"unmarked: the copy was dressed {pv.Recopies - before} times");

        var copy = pv.CopyForTests;
        int cap = 0;
        foreach (int c in caps.Prepend(11300000).Distinct())
        {
            shown = start.Append(new EquipItem { Id = c, Uid = 9001, Slot = EquipSlot.CP }).ToList();
            pv.MarkDirty();
            await Frames(2);
            if (Look.PlayerLook.BuiltItemOn(copy, EquipSlot.CP) == c) { cap = c; break; }
        }
        if (cap == 0) { fails.Add("marked: no cap put on hangs on the copy"); return; }
        int once = pv.Recopies;
        await Frames(3);
        if (pv.Recopies != once) fails.Add($"after the copy: dressed {pv.Recopies - once} more times unmarked");
        GD.Print($"portrait refresh: cap {cap} on the copy after {once - before} copies");

        shown = start;
        pv.MarkDirty();
        await Frames(2);
        int off = Look.PlayerLook.BuiltItemOn(copy, EquipSlot.CP);
        if (off != 0) fails.Add($"cap taken off and marked: the copy still wears {off}");
        if (pv.Recopies != once + 1) fails.Add($"cap taken off: {pv.Recopies - once} copies, expected 1");

        // The live session: the view listens to LiveSession.Instance's OwnLookChanged and follows a new one (a relog).
        var instance = typeof(LiveSession).GetProperty("Instance")!;
        var first = new LiveSession();
        var second = new LiveSession();
        try
        {
            int n = pv.Recopies;
            instance.SetValue(null, first);
            await Frames(2);
            if (pv.Recopies != n + 1) fails.Add($"session attached: {pv.Recopies - n} copies, expected 1");

            n = pv.Recopies;
            shown = start.Append(new EquipItem { Id = cap, Uid = 9001, Slot = EquipSlot.CP }).ToList();
            RaiseOwnLookChanged(first);
            await Frames(2);
            if (pv.Recopies != n + 1) fails.Add($"own look changed: {pv.Recopies - n} copies, expected 1");
            if (Look.PlayerLook.BuiltItemOn(copy, EquipSlot.CP) != cap) fails.Add("own look changed: the cap is not on the copy");

            n = pv.Recopies;
            instance.SetValue(null, second);
            await Frames(2);
            if (pv.Recopies != n + 1) fails.Add($"relog: {pv.Recopies - n} copies, expected 1");

            n = pv.Recopies;
            shown = start;
            RaiseOwnLookChanged(first);
            await Frames(2);
            if (pv.Recopies != n) fails.Add($"relog: the old session's change dressed the copy {pv.Recopies - n} times");
            RaiseOwnLookChanged(second);
            await Frames(2);
            if (pv.Recopies != n + 1) fails.Add($"relog: the new session's change gave {pv.Recopies - n} copies, expected 1");
            if (Look.PlayerLook.BuiltItemOn(copy, EquipSlot.CP) != 0) fails.Add("relog: the new session's change left the cap on");
        }
        finally
        {
            instance.SetValue(null, null);
            await Frames(1);
            first.Free();
            second.Free();
        }
    }

    /// <summary>Fires <paramref name="live"/>'s OwnLookChanged as its RedressOwn / OnSetCraftMode / worn enchant do.</summary>
    static void RaiseOwnLookChanged(LiveSession live) =>
        ((Action)typeof(LiveSession).GetField("OwnLookChanged", System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic)!.GetValue(live))?.Invoke();
}
