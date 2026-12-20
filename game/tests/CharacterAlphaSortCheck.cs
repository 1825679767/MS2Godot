using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/char_alpha_sort.tscn, headless or on a display) of <see cref="CharacterAlphaSort.Update"/>: two worn player looks share a
/// view, play idle_a, and the camera moves on some frames and holds on others.
/// <list type="bullet">
/// <item>after every update, each registered mesh's SortingOffset is exactly the offset its inputs give read anew
/// (<see cref="CharacterAlphaSort.FreshOffset"/>: the viewport's camera, each bone's pose, the skeleton's and the mesh's
/// transforms and box);</item>
/// <item>one update reads the one viewport's camera once, each skeleton's transform at most once and each bone's pose at most
/// once, however many of the skeleton's meshes read it;</item>
/// <item>with the camera held and the poses paused, an update writes no offset;</item>
/// <item>each skinned mesh's sort box is the box the rendering server makes for the instance at the pose (its surface's bone
/// boxes moved by the skin's bone matrices), not the mesh's rest box;</item>
/// <item>a fade (NodeFade) on one look: its opaque meshes swapped into the blended form are listed with the offsets their inputs
/// give, and the restore takes them out with offset 0 (GitHub issue #226).</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class CharacterAlphaSortCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        if (Drawn) RenderingServer.FramePreDraw += CountPreDraw;
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (Drawn) RenderingServer.FramePreDraw -= CountPreDraw;
        GD.Print($"char alpha sort: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>
    /// Each skinned mesh's sort box (the box the last update took Godot's sort point from) against the one the rendering server
    /// itself makes for the instance (MeshStorage::mesh_get_aabb): the surface's bone_aabbs moved by the skin's bone matrices
    /// as the server holds them, merged, the mesh's box when none is used. Also how far the mesh's rest box centre lies from
    /// it (the sort point the rest box gave before).
    /// </summary>
    void GodotSkinBoxes(List<string> fails)
    {
        int compared = 0; float worst = 0, restWorst = 0; string worstAt = null, restAt = null;
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
        {
            var (node, _, _) = CharacterAlphaSort.At(i);
            if (!IsAncestorOf(node) || node.Skin == null || node.CustomAabb.Size != Vector3.Zero) continue;
            var skeletonRid = node.GetSkinReference()?.GetSkeleton() ?? default;
            if (!skeletonRid.IsValid) { fails.Add($"godot box: {node.Name} has no skin reference"); continue; }
            var surface = RenderingServer.MeshGetSurface(node.Mesh.GetRid(), 0);
            if (!surface.TryGetValue("bone_aabbs", out var v)) { fails.Add($"godot box: {node.Name}'s surface has no bone boxes"); continue; }
            var boneBoxes = v.AsGodotArray();
            Aabb godot = default; bool any = false;
            for (int j = 0; j < boneBoxes.Count; j++)
            {
                var b = boneBoxes[j].AsAabb();
                if (b.Size == new Vector3(-1, -1, -1)) continue;
                var x = RenderingServer.SkeletonBoneGetTransform(skeletonRid, j) * b;
                godot = any ? godot.Merge(x) : x;
                any = true;
            }
            if (!any || godot.Size == Vector3.Zero) godot = node.Mesh.GetAabb();
            var ours = CharacterAlphaSort.SortBox(i);
            float d = ours.GetCenter().DistanceTo(godot.GetCenter());
            float rest = node.Mesh.GetAabb().GetCenter().DistanceTo(godot.GetCenter());
            compared++;
            if (d > worst) { worst = d; worstAt = node.Name; }
            if (rest > restWorst) { restWorst = rest; restAt = node.Name; }
            if (d > 0.01f) fails.Add($"godot box: {node.Name} sorts at {ours.GetCenter()}, the server's box centre is {godot.GetCenter()}");
        }
        GD.Print($"char alpha sort: posed godot box: {compared} skinned meshes, worst centre difference {worst} ({worstAt}); the rest box centre lay up to {restWorst} off ({restAt})");
        if (compared == 0) fails.Add("godot box: no skinned mesh compared");
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        int before = CharacterAlphaSort.Count;
        var players = new List<AnimationPlayer>();
        var visuals = new List<Node3D>();
        for (int k = 0; k < 2; k++)
        {
            var (visual, _, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
            visual.Position = new Vector3(k * 60f, 0, 0);
            AddChild(visual);
            visuals.Add(visual);
            var player = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            player.GetAnimationLibrary("").AddAnimation("idle", ModelBuilder.BuildAnimation(builder.LoadKf($"{bodyDir}/idle_a.kf"), md));
            player.Play("idle");
            player.Seek(0.2 * k, true);
            players.Add(player);
        }
        var camera = new Camera3D { Position = new Vector3(30f, 120f, 260f), Far = 5000f };
        AddChild(camera);
        camera.LookAt(new Vector3(30f, 90f, 0), Vector3.Up);
        camera.MakeCurrent();
        await Frames(3);

        int n = CharacterAlphaSort.Count - before;
        var skels = new HashSet<Skeleton3D>();
        var bonesOf = new Dictionary<Skeleton3D, HashSet<int>>();
        int boneReadsPerItem = 0, skinBoxes = 0;
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
        {
            var (node, skel, bones) = CharacterAlphaSort.At(i);
            if (!IsAncestorOf(node) || skel == null) continue;
            skels.Add(skel);
            if (!bonesOf.TryGetValue(skel, out var set)) bonesOf[skel] = set = new HashSet<int>();
            if (bones != null) { set.UnionWith(bones); boneReadsPerItem += bones.Length; }
            // a skinned mesh's Godot box reads its binds' bones too (the same per-frame pose reads)
            if (CharacterAlphaSort.BoxOf(i).boxBones is { } boxBones) { set.UnionWith(boxBones); boneReadsPerItem += boxBones.Length; skinBoxes++; }
        }
        int distinctBones = bonesOf.Values.Sum(s => s.Count);
        GD.Print($"char alpha sort: {n} meshes on {skels.Count} skeletons ({skinBoxes} with a posed Godot box), {boneReadsPerItem} bone reads by mesh, {distinctBones} distinct bones");
        if (skinBoxes == 0) fails.Add("no skinned mesh takes the box the skeleton's pose gives Godot");
        if (n < 2 || skels.Count != 2) { fails.Add($"{n} meshes registered on {skels.Count} skeletons: the looks give nothing to check"); return; }
        if (distinctBones >= boneReadsPerItem) fails.Add("no bone is read by two meshes of one skeleton: the shared read is not checked");

        // moving: the camera turns on even frames, holds on odd ones; the poses run
        int worstFrame = -1; float worst = 0; int checkedOffsets = 0;
        for (int f = 0; f < 40; f++)
        {
            if (f % 2 == 0) camera.Position += new Vector3(1.5f, 0.25f, -1f);
            int cr = CharacterAlphaSort.CameraReads, sr = CharacterAlphaSort.SkeletonReads, pr = CharacterAlphaSort.PoseReads;
            await Frames(1);
            int dc = CharacterAlphaSort.CameraReads - cr, ds = CharacterAlphaSort.SkeletonReads - sr, dp = CharacterAlphaSort.PoseReads - pr;
            if (dc != 1) fails.Add($"frame {f}: {dc} camera reads for one viewport");
            if (ds > skels.Count) fails.Add($"frame {f}: {ds} skeleton transform reads for {skels.Count} skeletons");
            if (dp > distinctBones) fails.Add($"frame {f}: {dp} bone pose reads for {distinctBones} distinct bones");
            for (int i = 0; i < CharacterAlphaSort.Count; i++)
            {
                var (node, _, _) = CharacterAlphaSort.At(i);
                if (!IsAncestorOf(node)) continue;
                float want = CharacterAlphaSort.FreshOffset(i), got = node.SortingOffset;
                checkedOffsets++;
                if (got != want)
                {
                    float d = Math.Abs(got - want);
                    if (d > worst) { worst = d; worstFrame = f; }
                    if (fails.Count < 20) fails.Add($"frame {f}: {node.Name} offset {got}, its inputs give {want}");
                }
            }
        }
        GD.Print($"char alpha sort: moving 40 frames, {checkedOffsets} offsets checked, worst difference {worst} (frame {worstFrame})");

        // held: the camera still and the poses paused; the first frame may still write the last move's offsets
        foreach (var p in players) p.Pause();
        await Frames(2);
        int ow = CharacterAlphaSort.OffsetWrites;
        await Frames(5);
        int held = CharacterAlphaSort.OffsetWrites - ow;
        GD.Print($"char alpha sort: held 5 frames, {held} offsets written");
        if (held != 0) fails.Add($"{held} offsets written over 5 frames with nothing moving");
        GodotSkinBoxes(fails);

        // unstarted BakedPlayer (cur == null before Play/Mirror, as when entering a field with baked mount NPCs):
        // BonePose falls back to the skeleton's pose instead of throwing in BakedPlayer.Frames
        var unstartedSkel = skels.First();
        new BakedPlayer(null, System.Array.Empty<Rid>()).Bind(unstartedSkel);
        camera.Position += new Vector3(1f, 0f, 0f);
        await Frames(1);
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
        {
            var (node, sk, _) = CharacterAlphaSort.At(i);
            if (sk != unstartedSkel || !IsAncestorOf(node)) continue;
            float want = CharacterAlphaSort.FreshOffset(i), got = node.SortingOffset;
            if (got != want) fails.Add($"unstarted baked player: {node.Name} offset {got}, expected {want}");
        }

        // per-frame BonePose interop probe: bounds are checked against cached Pose.Length, never Skel.GetBoneCount()
        var posesType = typeof(CharacterAlphaSort).GetNestedType("Poses", BindingFlags.NonPublic);
        var bonePoseMethod = posesType?.GetMethod("BonePose", BindingFlags.Public | BindingFlags.Instance);
        if (bonePoseMethod == null) fails.Add("interop probe: CharacterAlphaSort.Poses.BonePose not found");
        else
        {
            int boneCountCalls = CountCalls(bonePoseMethod, typeof(Skeleton3D), nameof(Skeleton3D.GetBoneCount));
            int bonePoseCalls = CountCalls(bonePoseMethod, typeof(Skeleton3D), nameof(Skeleton3D.GetBoneGlobalPose));
            GD.Print($"char alpha sort: BonePose IL calls: GetBoneCount={boneCountCalls}, GetBoneGlobalPose={bonePoseCalls}");
            if (bonePoseCalls != 1) fails.Add($"interop probe: expected 1 Skeleton3D.GetBoneGlobalPose call in BonePose, found {bonePoseCalls}");
            if (boneCountCalls != 0) fails.Add($"interop probe: BonePose calls Skeleton3D.GetBoneCount {boneCountCalls} time(s); must use cached Pose.Length");
        }

        // a fade on the first look: SetNodeAlpha turns its opaque meshes' blending on (alphaanimation.cpp:478-545), so each is
        // an alpha object with its own key while faded (NodeFade swaps it into the blended form)
        var faded = visuals[0];
        var swapped = faded.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(m => m.HasMeta(NodeFade.Swap)).ToHashSet();
        NodeFade.Set(faded, 0.6f, true);
        camera.Position += new Vector3(0.5f, 0f, 0f);
        await Frames(1);
        int listed = 0;
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
        {
            var (node, _, _) = CharacterAlphaSort.At(i);
            if (!swapped.Contains(node)) continue;
            listed++;
            float want = CharacterAlphaSort.FreshOffset(i), got = node.SortingOffset;
            if (got != want) fails.Add($"faded: {node.Name} offset {got}, its inputs give {want}");
        }
        GD.Print($"char alpha sort: fade: {listed} of {swapped.Count} swapped meshes sorted");
        if (listed < 2) fails.Add($"faded: {listed} of the {swapped.Count} swapped meshes are sorted");
        NodeFade.Set(faded, 1f, true);
        await Frames(1);
        for (int i = 0; i < CharacterAlphaSort.Count; i++)
            if (CharacterAlphaSort.At(i).node is { } still && swapped.Contains(still)) fails.Add($"restored: {still.Name} is still sorted");
        foreach (var m in swapped)
            if (m.SortingOffset != 0f) fails.Add($"restored: {m.Name} keeps offset {m.SortingOffset}");
    }

    static int CountCalls(MethodBase method, Type calleeType, string calleeName)
    {
        var single = new Dictionary<byte, OpCode>();
        var multi = new Dictionary<byte, OpCode>();
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (f.GetValue(null) is not OpCode op) continue;
            ushort v = unchecked((ushort)op.Value);
            if (v < 0x100) single[(byte)v] = op;
            else if ((v & 0xff00) == 0xfe00) multi[(byte)(v & 0xff)] = op;
        }
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il == null) return -1;
        int count = 0;
        for (int i = 0; i < il.Length;)
        {
            byte b = il[i++];
            OpCode op = b == 0xfe ? multi[il[i++]] : single[b];
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: i += 1; break;
                case OperandType.InlineVar: i += 2; break;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: i += 4; break;
                case OperandType.InlineMethod:
                {
                    int token = BitConverter.ToInt32(il, i);
                    i += 4;
                    var resolved = method.Module.ResolveMethod(token);
                    if (resolved != null && resolved.DeclaringType == calleeType && resolved.Name == calleeName)
                        count++;
                    break;
                }
                case OperandType.InlineI8:
                case OperandType.InlineR: i += 8; break;
                case OperandType.InlineSwitch:
                {
                    int n = BitConverter.ToInt32(il, i);
                    i += 4 + n * 4;
                    break;
                }
            }
        }
        return count;
    }

    /// <summary>A run on a display draws every frame, so FramePreDraw (the game's caller) runs the update; a headless run draws
    /// nothing and the check calls it in its place.</summary>
    static readonly bool Drawn = DisplayServer.GetName() != "headless";

    int preDraws;
    void CountPreDraw() => preDraws++;

    /// <summary>Runs <paramref name="count"/> frames, each with exactly one <see cref="CharacterAlphaSort.Update"/>: on a display
    /// the frame's own (FramePreDraw), counted on the main thread and waited for by the next frame's process, which comes before
    /// that frame's draw and before the animations advance; headless, one call after the frame's process. Calling it on a
    /// display as well made two updates a frame, and every read counted twice. FramePostDraw is not used as the wait: with the
    /// separate render thread it is sent from that thread and reaches the main thread a frame early or late, so one wait could
    /// span zero or two updates.</summary>
    async System.Threading.Tasks.Task Frames(int count)
    {
        if (Drawn)
        {
            int target = preDraws + count;
            while (preDraws < target) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            return;
        }
        for (int i = 0; i < count; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CharacterAlphaSort.Update();
        }
    }
}
