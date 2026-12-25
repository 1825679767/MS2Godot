using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/clip_shared.tscn) that the bodies of one npc model share its clips (<see cref="ClipCache"/>):
/// two npcs of one row play the same sequences, on the engine's route and on the skeleton's; the second body makes no clip of its own, both players hold the same clip
/// object for each, each clip keeps the loop mode of its kf's cycle, and no play on one body clears the other player's track
/// caches. Quits with 0 when all hold, else 1.
/// </summary>
public partial class ClipSharedCheck : Node3D
{
    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        var fails = new List<string>();
        int npcId = new[] { 21000001, 21000002, 21000003, 11000001 }.FirstOrDefault(id => table.Find(id) != null);
        if (npcId == 0) { Done(fails, "no npc row", 0); return; }
        // both routes: two bodies the engine poses share the model's copies with no bone track, two skeleton bodies its full clips
        // (the engine's first: the layer reads the model once, and for it only while the setting is on)
        bool setting = Settings.NativeNpcPoses;
        int played = 0;
        string head = $"npc {npcId}:";
        foreach (bool baked in ModelRoutes.Routes())
        {
            Settings.NativeNpcPoses = baked;
            int first = baked ? 3 : 1, second = first + 1;
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = first, NpcId = npcId }));
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = second, NpcId = npcId }));
            var (n1, c1) = Pair(npcs, packs, first, second, baked, fails);
            played += n1;
            head += $" {(baked ? "engine" : "skeleton")} {n1} sequences on two bodies, {c1} cache clears;";
        }
        Settings.NativeNpcPoses = setting;
        Done(fails, head, played);
    }

    /// <summary>Plays every named sequence of the model on <paramref name="first"/>, then on <paramref name="second"/>.</summary>
    static (int Played, int Clears) Pair(NpcLayer npcs, PackSet packs, int first, int second, bool baked, List<string> fails)
    {
        string route = baked ? "engine" : "skeleton";
        var a = Player(npcs, first);
        var b = Player(npcs, second);
        if (a == null || b == null) { fails.Add($"{route}: an npc has no player"); return (0, 0); }
        foreach (int id in new[] { first, second })
            if ((BakedPlayer.Of(npcs.RootOf(id)?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault()) != null) != baked)
                fails.Add($"{route}: npc {id} is not on the {route} route");
        string kfm = npcs.ModelOf(first)?.Kfm;
        string entry = kfm == null ? null : packs.List(NpcLayer.NpcArchive).FirstOrDefault(e => e.EndsWith("/" + kfm.ToLowerInvariant() + ".kfm"));
        if (entry == null) { fails.Add($"{route}: the npc has no kfm"); return (0, 0); }
        var names = Ms2.Formats.Model.KfmFile.Load(packs.Read(NpcLayer.NpcArchive, entry)).Sequences.Select(q => q.Name).Where(q => !string.IsNullOrEmpty(q)).ToList();
        int clears = 0;
        a.CachesCleared += () => clears++;
        int played = 0;
        foreach (var n in names)
        {
            string ka = npcs.PlaySequence(first, n);
            if (ka == null) continue;
            var clip = a.GetAnimation(ka);
            var mode = clip.LoopMode;
            int made = NpcLayer.ClipsMade, before = clears;
            string kb = npcs.PlaySequence(second, n);
            played++;
            if (kb != ka) { fails.Add($"{route} {n}: the second body plays {kb}, the first {ka}"); continue; }
            if (NpcLayer.ClipsMade != made) fails.Add($"{route} {n}: the second body made {NpcLayer.ClipsMade - made} clips");
            if (!ReferenceEquals(b.GetAnimation(kb), clip)) fails.Add($"{route} {n}: the bodies hold two clips");
            if (clip.LoopMode != mode) fails.Add($"{route} {n}: the play changed the clip's loop mode from {mode} to {clip.LoopMode}");
            if (clears != before) fails.Add($"{route} {n}: the second body's play cleared the first player's caches {clears - before} times");
        }
        return (played, clears);
    }

    static AnimationPlayer Player(NpcLayer layer, int id) =>
        layer.RootOf(id)?.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();

    void Done(List<string> fails, string head, int played)
    {
        if (played == 0 && fails.Count == 0) fails.Add("no sequence played");
        GD.Print($"clip shared: {head}");
        foreach (var f in fails) GD.PrintErr("clip shared: " + f);
        GD.Print(fails.Count == 0 ? "clip shared: OK" : "clip shared: FAIL");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
