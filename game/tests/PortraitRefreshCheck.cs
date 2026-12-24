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
/// <item>a worn part dragged in an edit page dresses it once, when the page is left.</item>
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
            await Reshaped(fails, pv, second, cap);
            await Face(fails, packs, pv, second);
        }
        finally
        {
            instance.SetValue(null, null);
            await Frames(1);
            first.Free();
            second.Free();
        }
    }

    /// <summary>A worn part dragged in an edit page dresses the portrait only when the page is left.</summary>
    async System.Threading.Tasks.Task Reshaped(List<string> fails, PortraitView pv, LiveSession live, int cap)
    {
        var hat = new EquipItem { Id = cap, Uid = 9002, Slot = EquipSlot.CP, Appearance = new float[13] };
        live.Me.ReplaceWorn(new[] { hat }, null);
        await Frames(2);
        var edit = new Ms2.Ui.Hud.BeautyCustomize(new Ms2.Ui.Hud.BeautyOwnAvatar(live.Me, _ => 0));
        edit.SelectUid(hat.Uid);
        int n = pv.Recopies, told = 0;
        live.OwnLookReshaped += () => told++;
        for (int i = 1; i <= 3; i++)
        {
            float turn = i * 10;
            if (!edit.ReshapeEditItem(a => { a[11] = turn; return true; })) { fails.Add("reshape: the hat is not worn"); return; }
            await Frames(2);
        }
        if (told != 3) fails.Add($"reshape: the body was told {told} times, expected 3");
        if (pv.Recopies != n) fails.Add($"reshape: the portrait was dressed {pv.Recopies - n} times during the drag, expected 0");
        live.OwnEditPageLeft();
        await Frames(2);
        if (pv.Recopies != n + 1) fails.Add($"reshape: the page left gave {pv.Recopies - n} copies, expected 1");
        double With(bool copy)
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < 20; i++) { if (copy) pv.MarkDirty(); pv._Process(0); }
            return System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds / 20;
        }
        With(true);
        GD.Print($"portrait refresh: a frame {With(false):0} us, with a copy {With(true):0} us");
    }

    /// <summary>The portrait's face takes the own pc's emotion (ClonePC::FUN_141087850, clonepc.cpp:507-519), again after its models
    /// were made anew, and goes back with it.</summary>
    async System.Threading.Tasks.Task Face(List<string> fails, PackSet packs, PortraitView pv, LiveSession live)
    {
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, _, bodyDir) = Look.PlayerLook.Build(builder, packs);
        var own = Player.Create(visual, anim, new Ms2Godot.Movement.NxController.FaceGrids());
        own.Gender = bodyDir == "male" ? 0 : 1;
        AddChild(own);
        own.SetProcess(false);
        own.SetPhysicsProcess(false);
        own.SetFace(Look.FaceTexture.For(visual, builder, packs, own.Gender));
        var bound = typeof(LiveSession).GetField("player", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        bound.SetValue(live, own);
        try
        {
            var face = pv.FaceForTests;
            var names = face?.Group?.Names.Where(n => own.FaceEmotion?.Group?.Find(n) != null && n != face.Rest).Take(2).ToList();
            if (names is not { Count: 2 }) { fails.Add("face: no two emotions both faces have"); return; }
            foreach (var name in names)
            {
                own.FaceEmotion.Play(name, true, (long)Time.GetTicksMsec(), effects: false);
                await Frames(2);
                if (face.Current != name) fails.Add($"face: the own pc plays {name}, the portrait {face.Current}");
            }
            RaiseOwnLookChanged(live);
            await Frames(2);
            if (pv.FaceForTests.Current != names[1]) fails.Add($"face: dressed again, the portrait plays {pv.FaceForTests.Current}, not {names[1]}");
            own.FaceEmotion.ToRest(true, (long)Time.GetTicksMsec());
            await Frames(2);
            if (pv.FaceForTests.Current != own.FaceEmotion.Current) fails.Add($"face: the own pc is back at {own.FaceEmotion.Current}, the portrait plays {pv.FaceForTests.Current}");
            GD.Print($"portrait refresh: the face followed {string.Join(", ", names)} and back to {own.FaceEmotion.Current}");
        }
        finally { bound.SetValue(live, null); own.Free(); }
    }

    /// <summary>Fires <paramref name="live"/>'s OwnLookChanged as its RedressOwn / OnSetCraftMode / worn enchant do.</summary>
    static void RaiseOwnLookChanged(LiveSession live) =>
        ((Action)typeof(LiveSession).GetField("OwnLookChanged", System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic)!.GetValue(live))?.Invoke();
}
