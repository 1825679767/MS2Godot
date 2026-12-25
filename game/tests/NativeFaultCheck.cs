using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// The engine's own readers and poses where something is missing or wrong (res://tests/native_fault_check.tscn): keyframe files with
/// values out of any range, a model file whose texture coordinates are fewer than its vertices, a body whose model has no clip it
/// can play (with a display only: a headless run draws no frame), and models nobody holds any more while no frame is drawn (a run
/// without a display, on Linux only: it reads the process' memory). Exit code 0 when all hold.
/// </summary>
public partial class NativeFaultCheck : Node
{
    const string Archive = "Resource/Model/Npc", Boss = "23000089_b_blackbean";
    readonly List<string> fails = new();

    public override async void _Ready()
    {
        try { await Run(); } catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "native faults: ALL OK" : $"native faults: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Expect(bool ok, string what) { GD.Print((ok ? "ok   " : "NOT  ") + what); if (!ok) fails.Add(what); }

    async Task Run()
    {
        Settings.NativeNpcPoses = true;
        if (!NativePoses.On || !NativeMeshes.Use(true)) { fails.Add("this engine has no pose or model module"); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        string entry = packs.List(Archive).First(x => x.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase) && x.Contains(Boss, StringComparison.OrdinalIgnoreCase));
        var kfm = KfmFile.Load(packs, Archive, entry);
        var nif = packs.Read(Archive, KfmFile.Resolve(entry, kfm.Nif));
        ModelData Data() => ModelData.Load(NifFile.Load(mb.Spec, nif));
        var kfs = kfm.Sequences.Select(s => (s.Id, s.Name, Entry: KfmFile.ResolveIn(entry[..entry.LastIndexOf('/')], s.KfPath)))
            .Where(s => packs.Exists(Archive, s.Entry)).Select(s => (s.Id, s.Name, Raw: packs.Read(Archive, s.Entry))).ToList();

        Keys(mb, Data(), kfm.Root, kfs[0]);
        // most models have one stream for all of a vertex; the first npcs with one for the texture coordinates alone
        if (!packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).Take(400).Any(e => ShortUv(mb, packs.Read(Archive, e))))
            fails.Add("no mesh with a stream of its own for its texture coordinates");
        if (DisplayServer.GetName() == "headless") Freed(Data(), kfm.Root, kfs);
        else await NoClip(mb, Data(), kfm);
    }

    static void Put(byte[] b, int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at), v);
    static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    unsafe void Keys(ModelBuilder mb, ModelData md, string root, (int Id, string Name, byte[] Raw) kf)
    {
        var file = NifFile.Load(mb.Spec, kf.Raw);
        int DurationAt()
        {
            int at = file.BlockSpan[file.Blocks.FindIndex(b => b.Type == "NiSequenceData")].start;
            return at + 8 + 4 * (int)U32(kf.Raw, at + 4) + 4;
        }
        bool Finite(byte[] raw, string what)
        {
            var b = AnimBake.MakeLive(md, root);
            b.AddClip(kf.Id, raw, kf.Name, true);
            if (!b.TryClip(kf.Id, out var c)) { Expect(true, what + ": refused"); return true; }
            var pal = new float[b.Entries.Count * 8];
            var s = new NativePoses.State { Model = b.Live.Own.Pointer, Active = 1 };
            foreach (int loop in new[] { AnimBake.LoopRepeat, AnimBake.LoopHold, AnimBake.LoopPingPong })
            {
                s.Cur = new() { Clip = c.Native, Phase = 0.2, Rate = 1, Loop = loop };
                NativePoses.PaletteOf(&s, 1.0, pal);
                if (!pal.All(float.IsFinite)) return false;
            }
            GC.KeepAlive(b);
            return float.IsFinite(c.Duration);
        }
        var bytes = (byte[])kf.Raw.Clone();
        Put(bytes, DurationAt(), float.PositiveInfinity);
        Expect(Finite(bytes, "a clip without an end"), "a clip whose length is no number stands still");
        bytes = (byte[])kf.Raw.Clone();
        int moved = 0;
        for (int i = 0; i < file.Blocks.Count; i++)
        {
            // the value an evaluator holds where it has no keys: its position and scale
            int value = file.Blocks[i].Type switch { "NiTransformEvaluator" => 24, "NiBSplineTransformEvaluator" or "NiBSplineCompTransformEvaluator" => 40, _ => 0 };
            if (value == 0) continue;
            // the spline's handles: none, so that the held value counts
            if (value == 40) for (int k = 0; k < 3; k++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(file.BlockSpan[i].start + 24 + 48 + k * 4), 0xffff);
            for (int k = 0; k < 3; k++) Put(bytes, file.BlockSpan[i].start + value + k * 4, 2.9e38f);
            moved++;
        }
        Expect(moved > 1 && Finite(bytes, "huge values"), $"{moved} bones moved to the end of the numbers leave a finite pose");
    }

    /// <summary>A whole and well formed file in which one stream of texture coordinates is half as long as the vertices; false for a file that has none to cut.</summary>
    bool ShortUv(ModelBuilder mb, byte[] nif)
    {
        var file = NifFile.Load(mb.Spec, nif);
        foreach (var (mesh, i) in file.Blocks.Select((b, i) => (b, i)).Where(x => x.b.Type == "NiMesh"))
            foreach (var r in mesh.Structs("Datastreams"))
            {
                var names = r.Structs("Component Semantics").Select(c => file.StrField(c, "Name")).ToArray();
                if (names.Length != 1 || names[0] != "TEXCOORD") continue;
                int at = (int)r.Int("Stream"), start = file.BlockSpan[at].start, len = file.BlockSpan[at].len, bytes = (int)U32(nif, start), cut = bytes / 16 * 8;
                // the data is followed by one byte (whether it can be streamed)
                int data = start + len - 1 - bytes;
                var o = nif[..(data + bytes - cut)].Concat(nif[(data + bytes)..]).ToArray();
                BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(start), (uint)(bytes - cut));
                BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(SizeAt(nif, at)), (uint)(len - cut));
                var m = ModelData.Load(NifFile.Load(mb.Spec, o)).Meshes.FirstOrDefault(x => x.Block == i);
                if (m?.Geometry is not { } g) continue;
                int uv = g.Count(MeshArray.Uv0);
                using var made = NativeMeshes.Make(m, m.Skinned ? NativeMeshes.JointMapOf(m, null) : null, false);
                Expect((uv == 0 || uv == g.Vertices * 2) && made != null, $"a mesh of {g.Vertices} vertices with texture coordinates for half of them: {uv} read, {(made != null ? "drawn without" : "no mesh")}");
                return true;
            }
        return false;
    }

    /// <summary>Where the header has the size of block <paramref name="block"/>.</summary>
    static int SizeAt(byte[] b, int block)
    {
        int o = Array.IndexOf(b, (byte)'\n') + 1;
        uint version = U32(b, o);
        int blocks = (int)U32(b, o + 9);
        o += 13;
        if (version >= 0x14090001u) o += 4 + (int)U32(b, o);
        int types = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o));
        o += 2;
        for (int i = 0; i < types; i++) o += 4 + (int)U32(b, o);
        return o + blocks * 2 + block * 4;
    }

    void Freed(ModelData md, string root, List<(int Id, string Name, byte[] Raw)> kfs)
    {
        if (!File.Exists("/proc/self/statm")) return;
        static long Resident() => long.Parse(File.ReadAllText("/proc/self/statm").Split(' ')[1]) * System.Environment.SystemPageSize;
        long made = 0;
        void Some(int n)
        {
            for (int k = 0; k < n; k++)
            {
                One();
                GC.Collect(); GC.WaitForPendingFinalizers();
                NativePoses.Clock(AnimClock.Now);
            }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void One()
        {
            var b = AnimBake.MakeLive(md, root);
            foreach (var (id, name, raw) in kfs) b.AddClip(id, raw, name, false);
            made += b.LiveBytes;
        }
        Some(4);
        long before = Resident(), from = made;
        Some(60);
        long grown = Resident() - before, all = made - from;
        Expect(grown < all / 4, $"60 dropped models of {all / 60 / 1024} KB of clips each, with no frame drawn: the process grew by {grown / 1048576.0:F1} of {all / 1048576.0:F1} MB");
    }

    async Task NoClip(ModelBuilder mb, ModelData md, KfmFile kfm)
    {
        var b = AnimBake.MakeLive(md, kfm.Root);
        if (!b.FinishLive(mb)) { fails.Add("no live form: " + b.Refused); return; }
        var body = mb.Build(md, "body", b.StandIns);
        AddChild(body);
        var player = b.Apply(body, false, NativePoses.Slot.Of(b.Live));
        for (int k = 0; k < 4; k++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var stats = NativePoses.Stats();
        Expect(stats.Length > 0 && stats[0] == 1, $"a body with no clip is posed (posed {(stats.Length > 0 ? stats[0] : -1)} of {(stats.Length > 1 ? stats[1] : -1)})");
        int bone = Enumerable.Range(0, md.Bones.Count).First(x => md.Bones[x].Parent > 0 && md.Bones[x].World.S != 0 && ModelBuilder.ToGodot(md.Bones[x].World).Origin.Length() > 1f);
        var want = ModelBuilder.ToGodot(md.Bones[bone].World);
        Expect(player.CanPoseBone(bone) && player.BoneGlobal(bone, AnimClock.Now).Origin.DistanceTo(want.Origin) < 0.05f, $"its bone {md.Bones[bone].Name} is where the model has it at rest");
        player.Rest();
        for (int k = 0; k < 2; k++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Expect(NativePoses.Stats()[0] == 0, "and no more once it rests");
        GC.KeepAlive(b);
    }
}
