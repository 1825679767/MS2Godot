using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Godot;
using Ms2.Formats.Model;

namespace Ms2Godot;

/// <summary>
/// The engine's own player of the client's keyframe files (its ms2_pose module, class MS2PoseServer): it keeps a kf's keys as
/// they are in the file, evaluates every visible body's pose once a frame on the engine's worker threads and hands the poses to
/// the renderer as one texture, the one the baked skinning shader (ms2_bake_skin) reads. Nothing is sampled, baked or kept
/// between starts. The bodies' states (<see cref="State"/>) are plain memory both sides see, so a playing body costs no engine call.
/// Only an engine built with the module has it; <see cref="On"/> is false without, and the other routes draw.
/// </summary>
public static unsafe class NativePoses
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct BoneDesc { public int Parent, Driven; public fixed float P[3]; public fixed float Q[4]; public float S; public fixed float RestP[3]; public fixed float RestQ[4]; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct EntryDesc { public int Bone; public fixed float Q[4]; public fixed float P[3]; public float S; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct ClipInfo { public double Duration; public int Loop, Channels, Moving; public long Bytes; }
    /// <summary>A clip being played: at the clock it stands at phase + rate * (clock - start), in seconds of the clip.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Playing { public nint Clip; public double Phase, Start, Rate; public int Loop, Pad; }
    /// <summary>A body's state: written here, read by the pose tasks from the copy the engine takes before it draws.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct State
    {
        public nint Model;
        public Playing Cur, Prev;
        public double FadeStart, FadeLength, FreeStart;
        public fixed float Centre[3];
        public float Radius;
        public int Active, Column, Row, Reserved;
    }
    /// <summary>A bone: rotation, position, uniform scale.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Pose
    {
        public Quaternion Q; public Vector3 T; public float S;
        public readonly Transform3D Transform => new(new Basis(Q).Scaled(new Vector3(S, S, S)), T);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Core
    {
        public int Version, StateSize;
        public delegate* unmanaged<BoneDesc*, int, byte*, EntryDesc*, int, nint> ModelCreate;
        public delegate* unmanaged<nint, void> ModelFree;
        public delegate* unmanaged<nint, byte*, long, byte*, ClipInfo*, byte*, int, nint> ClipRead;
        public delegate* unmanaged<nint, Pose*, byte*, int, double, int, nint> ClipSampled;
        public delegate* unmanaged<nint, nint, void> ClipFill;
        public delegate* unmanaged<nint, nint, void> ClipFree;
        public delegate* unmanaged<State*, double, Pose*, void> PoseBones;
        public delegate* unmanaged<State*, double, int, Pose*, void> PoseBone;
        public delegate* unmanaged<nint, nint, double, Pose*, byte*, void> ClipLocals;
        public delegate* unmanaged<nint, nint, float*, int, int, float*, void> ClipBounds;
        public delegate* unmanaged<State*, double, float*, void> Palette;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Server
    {
        public Core* Core;
        public State* States;
        public double* Clock;
        public nint Self;
        public delegate* unmanaged<nint, nint, float*, int*, int> SlotAdd;
        public delegate* unmanaged<nint, int, void> SlotFree;
        public delegate* unmanaged<nint, nint, void> ModelFree;
    }

    const int CoreVersion = 1;
    static readonly StringName ClassName = "MS2PoseServer", GetApi = "get_api", GetTexture = "get_texture", SetCamera = "set_camera", GetStats = "get_stats";
    static Server* server;
    static bool looked;

    /// <summary>The route is asked for (<see cref="Settings.NativeNpcPoses"/>) and this engine has the module. First read on the
    /// main thread (it makes the engine's object); any thread may read it after.</summary>
    public static bool On => Settings.NativeNpcPoses && Load();

    static bool Load()
    {
        if (looked) return server != null;
        looked = true;
        if (!ClassDB.ClassExists(ClassName)) { GD.Print("npc animation: this engine build cannot play the client's keyframe files itself (no MS2PoseServer); the npcs move by skeletons"); return false; }
        // the poses are in a texture of the rendering device's: none on OpenGL (a headless run draws nothing and needs none)
        if (RenderingServer.GetRenderingDevice() == null && DisplayServer.GetName() != "headless") { GD.Print("npc animation: no rendering device; the npcs move by skeletons"); return false; }
        var s = (Server*)(nint)ClassDB.ClassCallStatic(ClassName, GetApi).AsInt64();
        if (s->Core->Version != CoreVersion || s->Core->StateSize != sizeof(State))
        {
            GD.PushWarning($"native poses: the engine's module is version {s->Core->Version}, state {s->Core->StateSize} bytes; the game's {CoreVersion}, {sizeof(State)}");
            return false;
        }
        Texture = ClassDB.ClassCallStatic(ClassName, GetTexture);
        server = s;
        return true;
    }

    /// <summary>The texture every body's pose is in.</summary>
    internal static Variant Texture { get; private set; }

    /// <summary>What the last drawn frame did: bodies posed, bodies there, the pose tasks' time in microseconds over all threads,
    /// the texture's bytes, width and height (for logs and checks); empty when the route is off.</summary>
    public static double[] Stats() => server == null ? Array.Empty<double>() : ClassDB.ClassCallStatic(ClassName, GetStats).AsFloat64Array();

    // what finalizers left: an engine call belongs to the main thread
    static readonly ConcurrentQueue<Slot.Held> slots = new();
    static readonly ConcurrentQueue<Owned> models = new();

    /// <summary>The clock (<see cref="AnimClock.Set"/>, main thread): the time the frame's poses are taken at. What bodies and
    /// models nobody holds any more had in the engine is given back here.</summary>
    internal static void Clock(double now)
    {
        if (server == null) return;
        *server->Clock = now;
        while (slots.TryDequeue(out var s)) { server->SlotFree(server->Self, s.Index); s.Model.Users--; Let(s.Model); }
        while (models.TryDequeue(out var m)) { m.Dropped = true; Let(m); }
    }

    static void Let(Owned m)
    {
        if (!m.Dropped || m.Users > 0 || m.Pointer == 0) return;
        server->ModelFree(server->Self, m.Pointer);
        m.Pointer = 0;
    }

    static Camera3D camera;
    /// <summary>The camera the field is seen by: a body far outside its view is posed every fourth frame.</summary>
    public static void View(Camera3D c)
    {
        if (ReferenceEquals(c, camera) || server == null) return;
        camera = c;
        ClassDB.ClassCallStatic(ClassName, SetCamera, c);
    }

    /// <summary>A model in the engine and how many bodies play it; freed once nobody holds it and no body is left.</summary>
    internal sealed class Owned { public nint Pointer; public int Users; public bool Dropped; }

    /// <summary>A body's place in the pose texture and its state. It goes back to the engine when nothing holds it any more.</summary>
    internal sealed class Slot
    {
        internal readonly record struct Held(int Index, Owned Model);
        readonly Held held;
        public readonly State* At;
        /// <summary>The value the shader's clip state takes for it: its row, for good.</summary>
        public readonly float Code;

        Slot(Held h, float code) { held = h; Code = code; At = server->States + h.Index; }
        ~Slot() => slots.Enqueue(held);

        /// <summary>A place for a body of <paramref name="m"/> (main thread); null when the engine has none left.</summary>
        public static Slot Of(Model m)
        {
            float code; int width;
            int at = server->SlotAdd(server->Self, m.Own.Pointer, &code, &width);
            if (at < 0) return null;
            m.Own.Users++;
            GC.KeepAlive(m);
            return new Slot(new Held(at, m.Own), code);
        }
    }

    /// <summary>The texels a palette of <paramref name="entries"/> entries takes in the texture (as the engine rounds them).</summary>
    internal static int RowWidth(int entries) => Math.Max(16, entries * 2 + 15 & ~15);

    /// <summary>A model's bones, palette and clips in the engine. A worker thread may make it and read its clips.</summary>
    internal sealed class Model
    {
        public readonly Owned Own = new();
        readonly int bones;

        public Model(BoneDesc[] desc, byte[] names, EntryDesc[] entries)
        {
            bones = desc.Length;
            fixed (BoneDesc* b = desc) fixed (byte* n = names) fixed (EntryDesc* e = entries)
                Own.Pointer = server->Core->ModelCreate(b, desc.Length, n, e, entries.Length);
        }
        ~Model() => models.Enqueue(Own);

        /// <summary>The sequence <paramref name="name"/> of a kf file as the engine reads it; 0 when it cannot, with why.</summary>
        public nint Read(byte[] kf, string name, out ClipInfo info, out string why)
        {
            var err = stackalloc byte[160];
            err[0] = 0;
            nint c;
            fixed (byte* p = kf) fixed (byte* n = Encoding.Latin1.GetBytes((name ?? "") + "\0")) fixed (ClipInfo* i = &info)
                c = server->Core->ClipRead(Own.Pointer, p, kf.Length, n, i, err, 160);
            GC.KeepAlive(this);   // collected during the call, the model could be freed under it
            why = c == 0 ? Marshal.PtrToStringUTF8((nint)err) : null;
            return c;
        }

        /// <summary>The clip's bones hold what the playing clip has no keys for, where no clip filled in before did.</summary>
        public void Fill(nint clip) { server->Core->ClipFill(Own.Pointer, clip); GC.KeepAlive(this); }

        /// <summary>The clip of the nif's own controllers from <paramref name="frames"/> poses of every bone.</summary>
        public void Free(Pose[] poses, byte[] mask, int frames, double duration, int loop)
        {
            fixed (Pose* p = poses) fixed (byte* m = mask)
                server->Core->ClipFree(Own.Pointer, server->Core->ClipSampled(Own.Pointer, p, m, frames, duration, loop));
            GC.KeepAlive(this);
        }

        /// <summary>The box the entries' boxes stay in over the clip.</summary>
        public Aabb Bounds(nint clip, float[] boxes, int samples)
        {
            var o = stackalloc float[6];
            fixed (float* b = boxes) server->Core->ClipBounds(Own.Pointer, clip, b, boxes.Length / 6, samples, o);
            GC.KeepAlive(this);
            if (o[0] > o[3]) return default;
            var lo = new Vector3(o[0], o[1], o[2]);
            return new Aabb(lo, new Vector3(o[3], o[4], o[5]) - lo);
        }
    }

    internal static void Bones(State* s, double now, Pose[] into) { fixed (Pose* p = into) server->Core->PoseBones(s, now, p); }
    /// <summary>The palette as the shader reads it, 8 floats an entry (for the checks).</summary>
    internal static void PaletteOf(State* s, double now, float[] into) { fixed (float* p = into) server->Core->Palette(s, now, p); }
    internal static Pose Bone(State* s, double now, int bone) { Pose p; server->Core->PoseBone(s, now, bone, &p); return p; }
}
