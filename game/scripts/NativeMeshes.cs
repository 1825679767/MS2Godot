using System;
using System.Runtime.InteropServices;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot;

/// <summary>
/// The engine's own reader of the client's model files (its ms2_nif module, class MS2NifServer): it takes a mesh's vertex,
/// skin and index arrays straight from the nif's bytes and makes the engine's mesh of them on the thread that asks. What a mesh is
/// drawn with (materials, controllers, tags) stays with <see cref="ModelData"/> and <see cref="ModelBuilder"/>. The values are those of
/// <see cref="ModelData.Load"/> to the bit. Only an engine built with the module has it; without it, or with
/// <see cref="Settings.NativeMeshes"/> off, the models are read as before.
/// </summary>
public static unsafe class NativeMeshes
{
    [StructLayout(LayoutKind.Sequential)]
    struct Request { public int Block, Flags; public fixed double R[9]; public fixed double T[3]; public double S; public int* Joints; public int JointCount, Pad; }
    [StructLayout(LayoutKind.Sequential)]
    struct Info { public int Vertices, Flags; public fixed int Counts[12]; public int Pad; }
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfo { public int Blocks, Types, Strings, Roots; public uint Version, UserVersion; }
    [StructLayout(LayoutKind.Sequential)]
    struct Core
    {
        public int Version, RequestSize;
        public delegate* unmanaged<byte*, long, FileInfo*, byte*, int, nint> Open;
        public delegate* unmanaged<nint, void> Close;
        public delegate* unmanaged<nint, int, int*, int*, int*, int> Block;
        public delegate* unmanaged<nint, Request*, Info*, byte*, int, nint> MeshRead;
        public delegate* unmanaged<nint, int, void*> MeshPart;
        public delegate* unmanaged<nint, Info*, void> MeshInfo;
        public delegate* unmanaged<nint, void> MeshFree;
        public delegate* unmanaged<nint, byte*, int, void> MeshJoints;
        public delegate* unmanaged<nint, int*, int, float*, byte*, void> MeshBoxes;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Server { public Core* Core; public int SurfaceSize, Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct Surface { public nint Mesh; public int* JointMap; public int JointCount, Flags; }

    const int CoreVersion = 2;
    const int Skinned = 1, ToRoot = 2;   // Request.Flags
    const int Empty = 2, Shared = 8;     // Info.Flags
    const int WithUv2 = 1, WithColor = 2, WithSkin = 4, OnBone = 8;   // Surface.Flags
    static readonly StringName ClassName = "MS2NifServer", GetApi = "get_api", MakeMesh = "make_mesh";
    static Core* core;
    static bool looked;

    /// <summary>The route is on: asked for, and this engine has the module.</summary>
    public static bool On => ModelData.MeshReader != null;

    /// <summary>Puts the reader in place when the route is asked for (main thread, before the first model is read; once).</summary>
    public static void Start()
    {
        if (looked) return;
        looked = true;
        if (!Settings.NativeMeshes) return;
        if (!ClassDB.ClassExists(ClassName)) { GD.Print("models: this engine build cannot read the client's model files itself (no MS2NifServer); the game's own reader makes the meshes"); return; }
        var s = (Server*)(nint)ClassDB.ClassCallStatic(ClassName, GetApi).AsInt64();
        if (s->Core->Version != CoreVersion || s->Core->RequestSize != sizeof(Request) || s->SurfaceSize != sizeof(Surface))
        {
            GD.PushWarning($"native meshes: the engine's module is version {s->Core->Version}, the game's {CoreVersion}");
            return;
        }
        core = s->Core;
        ModelData.MeshReader = new Reader();
    }

    /// <summary>For the checks: the models read from now on come from this reader, or from <see cref="ModelData.Load"/>'s own. False
    /// when the engine has none.</summary>
    internal static bool Use(bool on)
    {
        if (core == null) { looked = false; Settings.NativeMeshes = true; Start(); }
        ModelData.MeshReader = on && core != null ? new Reader() : null;
        return core != null;
    }

    sealed class Reader : IMeshReader
    {
        public IMeshFile Open(byte[] nif)
        {
            var pin = GCHandle.Alloc(nif, GCHandleType.Pinned);
            var err = stackalloc byte[128];
            err[0] = 0;
            FileInfo info;
            nint at = core->Open((byte*)pin.AddrOfPinnedObject(), nif.Length, &info, err, 128);
            if (at != 0) return new Opened(at, pin);
            pin.Free();
            EngineCalls.WarnOnce("nif:" + Marshal.PtrToStringUTF8((nint)err), "native meshes: file not read: " + Marshal.PtrToStringUTF8((nint)err));
            return null;
        }
    }

    sealed class Opened : IMeshFile
    {
        nint file;
        GCHandle pin;
        public Opened(nint file, GCHandle pin) { this.file = file; this.pin = pin; }

        public MeshGeometry Read(int block, bool skinned, int[] joints, Xform? toRoot, out bool empty, out bool shared)
        {
            var q = new Request { Block = block, Flags = skinned ? Skinned : 0, JointCount = joints?.Length ?? 0 };
            if (toRoot is { } x)
            {
                q.Flags |= ToRoot;
                for (int k = 0; k < 9; k++) q.R[k] = x.R[k];
                q.T[0] = x.T.X; q.T[1] = x.T.Y; q.T[2] = x.T.Z;
                q.S = x.S;
            }
            var err = stackalloc byte[128];
            err[0] = 0;
            Info info;
            nint m;
            fixed (int* j = joints) { q.Joints = j; m = core->MeshRead(file, &q, &info, err, 128); }
            empty = m != 0 && (info.Flags & Empty) != 0;
            shared = m != 0 && (info.Flags & Shared) != 0;
            if (m != 0) return new Held(m, info);
            EngineCalls.WarnOnce("mesh:" + Marshal.PtrToStringUTF8((nint)err), $"native meshes: block {block} not read: " + Marshal.PtrToStringUTF8((nint)err));
            return null;
        }

        public void Dispose()
        {
            if (file == 0) return;
            core->Close(file);
            file = 0;
            pin.Free();
        }
    }

    /// <summary>A mesh's arrays in the engine's memory, freed when nothing holds it any more (plain memory: any thread may).</summary>
    sealed class Held : MeshGeometry
    {
        readonly Info info;
        readonly long bytes;
        public readonly nint At;
        /// <summary>The engine mesh a worker made ahead of its first use (<see cref="Ahead"/>), until <see cref="NativeMeshes.Take"/> has it.</summary>
        public ArrayMesh Made;

        public Held(nint at, Info info)
        {
            At = at;
            this.info = info;
            Vertices = info.Vertices;
            for (int k = 0; k < 12; k++) bytes += info.Counts[k] * 4L;
            if (bytes > 0) GC.AddMemoryPressure(bytes);   // the collector sees only this small object
        }
        ~Held()
        {
            core->MeshFree(At);
            if (bytes > 0) GC.RemoveMemoryPressure(bytes);
        }

        public override int Count(MeshArray part) { fixed (Info* i = &info) return i->Counts[(int)part]; }
        public override void Copy(MeshArray part, Span<float> to) { new ReadOnlySpan<float>(core->MeshPart(At, (int)part), Count(part)).CopyTo(to); GC.KeepAlive(this); }
        public override void Copy(MeshArray part, Span<int> to) { new ReadOnlySpan<int>(core->MeshPart(At, (int)part), Count(part)).CopyTo(to); GC.KeepAlive(this); }
        public override void Joints(Span<byte> used) { fixed (byte* u = used) core->MeshJoints(At, u, used.Length); GC.KeepAlive(this); }
    }

    /// <summary>The engine mesh of <paramref name="m"/> in the character form of <see cref="ModelBuilder.MeshArrays"/> (no material),
    /// its joints given as <paramref name="jointMap"/> has them: a bone of the model to a slot of the skin or the palette; one entry
    /// for a rigid mesh that moves with a bone, null for a mesh with no bones. Null when the engine does not hold its arrays. A worker calls it under
    /// <see cref="EngineCalls.Gate"/>'s rule.</summary>
    public static ArrayMesh Make(ModelMesh m, int[] jointMap, bool uv2)
    {
        if (m.Geometry is not Held h) return null;
        var s = new Surface { Mesh = h.At, JointCount = jointMap?.Length ?? 0 };
        s.Flags = (uv2 ? WithUv2 : 0) | (m.VertexColors.Any ? WithColor : 0) | (jointMap == null ? 0 : m.Skinned ? WithSkin : OnBone);
        ArrayMesh made;
        fixed (int* j = jointMap) { s.JointMap = j; made = ClassDB.ClassCallStatic(ClassName, MakeMesh, (long)(nint)(&s)).As<ArrayMesh>(); }
        GC.KeepAlive(h);
        return made;
    }

    /// <summary>On the worker that read <paramref name="md"/>: the engine meshes its bodies will draw with, in the form
    /// <see cref="ModelBuilder.SharedMesh"/> makes, so that the main thread only gives them their materials.</summary>
    public static void Ahead(ModelData md)
    {
        if (!On) return;
        foreach (var m in md.Meshes)
        {
            if (m.Geometry is not Held { Made: null } h || m.Shimmer || m.Lines) continue;
            if (!EngineCalls.Enter()) return;
            try { h.Made = Make(m, m.Skinned ? JointMapOf(m, null) : null, ModelBuilder.DetailOnUv2(m)); System.Threading.Interlocked.Increment(ref MadeAhead); }
            finally { EngineCalls.Leave(); }
        }
    }

    /// <summary>The meshes <see cref="Ahead"/> made and those a build took (checks).</summary>
    internal static int MadeAhead, TakenAhead;

    /// <summary>The engine mesh of <paramref name="m"/> with the skin's own list of bones: the one made ahead, or a new one (null as
    /// <see cref="Make"/>). Main thread.</summary>
    public static ArrayMesh Take(ModelMesh m, bool skin, bool uv2)
    {
        if (m.Geometry is Held { Made: { } made } h && (skin || !m.Skinned) && uv2 == ModelBuilder.DetailOnUv2(m)) { h.Made = null; TakenAhead++; return made; }
        return Make(m, m.Skinned && skin ? JointMapOf(m, null) : null, uv2);
    }

    /// <summary>Grows the boxes (6 floats each: lowest, highest) of the entries <paramref name="m"/>'s vertices move with, by the map
    /// <see cref="Make"/> takes; false when the engine does not hold its arrays.</summary>
    public static bool Boxes(ModelMesh m, int[] jointMap, float[] boxes, byte[] any)
    {
        if (m.Geometry is not Held h) return false;
        fixed (int* j = jointMap) fixed (float* b = boxes) fixed (byte* a = any) core->MeshBoxes(h.At, j, jointMap.Length, b, a);
        GC.KeepAlive(h);
        return true;
    }

    /// <summary>Each skin bind's box of the vertices weighted to it, as <see cref="CharacterAlphaSort"/> has them (an unused bind's size
    /// -1; null for a mesh with none), without taking an array out; false when the engine does not hold its arrays.</summary>
    public static bool BindBoxes(ModelMesh m, out Aabb[] boxes)
    {
        boxes = null;
        if (m.Geometry is not Held || !m.Skinned || m.SkinJoints is not { } map) return false;
        var raw = new float[map.Used.Length * 6];
        var any = new byte[map.Used.Length];
        if (!Boxes(m, JointMapOf(m, null), raw, any)) return false;
        int n = any.Length;
        while (n > 0 && any[n - 1] == 0) n--;
        if (n == 0) return true;
        boxes = new Aabb[n];
        for (int b = 0; b < n; b++)
        {
            if (any[b] == 0) { boxes[b].Size = new Vector3(-1, -1, -1); continue; }
            var lo = new Vector3(raw[b * 6], raw[b * 6 + 1], raw[b * 6 + 2]);
            var size = new Vector3(raw[b * 6 + 3], raw[b * 6 + 4], raw[b * 6 + 5]) - lo;
            boxes[b] = new Aabb(lo, size.Max(new Vector3(1e-5f, 1e-5f, 1e-5f)));
        }
        return true;
    }

    /// <summary>The map of <see cref="Make"/> for a skinned mesh: each of the model's bones to what <paramref name="slots"/> has at its place
    /// in the skin's list of used bones (<see cref="SkinJointMap"/>), or to that place itself.</summary>
    public static int[] JointMapOf(ModelMesh m, int[] slots)
    {
        if (m.SkinJoints is not { } map) return null;
        var o = new int[map.At.Length];
        for (int b = 0; b < o.Length; b++) { int k = Math.Max(0, map.At[b]); o[b] = slots == null ? k : slots[k]; }
        return o;
    }
}
