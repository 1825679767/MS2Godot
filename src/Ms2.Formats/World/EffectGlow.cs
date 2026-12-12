using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// The path tracer's lights of glowing skill and attack effects (our own graphics option, "Effect glow lights", path tracing
/// only): an effect whose additive or self-lit parts glow lights what stands around it, as a lamp's lit parts do
/// (<see cref="NightLamps.Emitter"/>). The client has no such light; the rule is our own:
/// <list type="bullet">
/// <item>Each glowing effect gives off what its glowing parts show this frame (<see cref="Source"/>): their textures' mean
/// emitted colour (Pixels.GlowTexels.Emitted, once per texture) times the part's colour and alpha, over the parts' surface, at
/// the power-weighted centre of those parts. So the light follows the parts, fades with their alpha and goes out with them.</item>
/// <item>That surface is a lamp's physical light (<see cref="NightLamps.Power"/>) at one scale for every effect,
/// <see cref="Scale"/>, under the lamps' one since an effect's glow is drawn over the scene rather than standing for a lamp.</item>
/// <item>An effect whose file has its own light part (type "light", the field light it starts) gets none: that light is
/// already its light (<see cref="IGlowing.OwnLight"/>).</item>
/// <item>At most <see cref="Cap"/> at once, and never more than the tracer's light buffer has left beside the sun, the field's
/// and effect lights and the lamps (<see cref="Budget"/>), so no lamp is ever dropped for one. They are the brightest by
/// what they give the camera's surroundings (power over the squared distance, <see cref="Score"/>); one already lit keeps
/// its light until another beats it by <see cref="Hold"/>, so two near ones do not trade places frame to frame.</item>
/// <item>The lights are a pool of <see cref="Cap"/> slots (<see cref="ISink"/>): a slot's node is made the first time it is
/// needed and then only moved, set and hidden.</item>
/// </list>
/// With the option off, or the tracer off, nothing registers and the per-frame step returns at once (<see cref="Registry{T}.On"/>).
/// </summary>
public static class EffectGlow
{
    /// <summary>The most effect glow lights at once.</summary>
    public const int Cap = 8;
    /// <summary>The path tracer's light buffer (RT_LIGHTS_MAX): it lights from at most this many lights per frame.</summary>
    public const int TracerLights = 64;
    /// <summary>How much brighter an effect's glow is as a light than its art shows it (<see cref="NightLamps.Power"/>'s scale;
    /// the lamps' is <see cref="NightLamps.TracedScale"/>). Fitted so a glowing attack lights a wall beside it about as bright
    /// as its own drawn glow there, and no wall in front of a boss's attack clips to white. Measured at 60 (the gain beside the
    /// effect against its drawn glow's halo, about +20 luma): the priest's heavens explosion fits at 2.8 times that, the heavy
    /// gunner's laser cannon at 1.5, the wizard's lightning shock and Black Bean's ride above 4; at 3 times the priest and the
    /// laser blow out more pixels than their drawn glow does, so 2 times.</summary>
    public const double Scale = 120;
    /// <summary>The distance (field units) under which a nearer effect scores no higher: a camera inside an effect.</summary>
    public const double Near = 150;
    /// <summary>How much a lit effect's score is raised while it keeps its light: another must beat it by this much.</summary>
    public const double Hold = 1.5;
    /// <summary>The longest reach (field units) of an effect's light.</summary>
    public const double MaxRange = 4000;
    /// <summary>The smallest and largest light size (field units, the sphere the tracer's falloff is flat inside).</summary>
    public const float MinSize = 10, MaxSize = 150;

    /// <summary>How many glow lights the tracer's buffer has room for beside <paramref name="others"/> lights (the sun, the
    /// field's and effect lights, the lamps and the own light), at most <see cref="Cap"/>.</summary>
    public static int Budget(int others) => Math.Clamp(TracerLights - others, 0, Cap);

    /// <summary>What one glowing effect gives off this frame: <see cref="At"/> its glowing parts' centre (Godot's y-up, field
    /// units), <see cref="R"/> <see cref="G"/> <see cref="B"/> their mean emitted radiance (linear) over <see cref="Surface"/>
    /// (field units squared), and <see cref="Size"/> the light's size (field units).</summary>
    public struct Source
    {
        public Vec3 At;
        public float R, G, B;
        public double Surface;
        public float Size;
    }

    /// <summary>One glow light as the engine light takes it: an omni light at <see cref="At"/> (y-up, field units), its colour
    /// (linear, the brightest channel 1), its energy (at one metre), reach and size (field units), inverse square.</summary>
    public struct Light : IEquatable<Light>
    {
        public Vec3 At;
        public float R, G, B, Energy, Range, Size;
        public readonly bool Equals(Light o) => At == o.At && R == o.R && G == o.G && B == o.B && Energy == o.Energy && Range == o.Range && Size == o.Size;
        public override readonly bool Equals(object obj) => obj is Light l && Equals(l);
        public override readonly int GetHashCode() => HashCode.Combine(At, R, G, B, Energy, Range, Size);
    }

    /// <summary>The light of <paramref name="s"/> at <paramref name="metresPerUnit"/>; false when dark.</summary>
    public static bool LightOf(in Source s, double metresPerUnit, out Light light)
    {
        light = default;
        Span<float> e = stackalloc float[3], c = stackalloc float[3];
        e[0] = s.R; e[1] = s.G; e[2] = s.B;
        double energy = NightLamps.Power(e, s.Surface, metresPerUnit, 1f, Scale, c);
        if (energy <= 0) return false;
        double range = Math.Min(Math.Max(Math.Sqrt(energy / NightLamps.TracedFloor) / metresPerUnit, 2.0 * s.Size), MaxRange);
        light = new Light
        {
            At = s.At, R = c[0], G = c[1], B = c[2], Energy = (float)energy, Range = (float)range,
            Size = Math.Clamp(s.Size, MinSize, MaxSize),
        };
        return true;
    }

    /// <summary>What an effect gives the camera's surroundings, for the pick: its power (the brightest channel times the
    /// surface, as <see cref="NightLamps.Power"/> grows) over the squared distance to <paramref name="camera"/>, no nearer
    /// than <see cref="Near"/>.</summary>
    public static double Score(in Source s, Vec3 camera)
    {
        double dx = s.At.X - camera.X, dy = s.At.Y - camera.Y, dz = s.At.Z - camera.Z;
        double d2 = Math.Max(dx * dx + dy * dy + dz * dz, Near * Near);
        return Math.Max(s.R, Math.Max(s.G, s.B)) * s.Surface / d2;
    }

    /// <summary>A glowing effect the registry holds.</summary>
    public interface IGlowing
    {
        /// <summary>Its place in the registry (-1 when out), the registry's.</summary>
        int GlowIndex { get; set; }
        /// <summary>Its identity while registered (the registry's), which keeps its light across frames.</summary>
        int GlowId { get; set; }
        /// <summary>Its effect file has its own light part: it gets no glow light.</summary>
        bool OwnLight { get; }
        /// <summary>What it gives off this frame; false when nothing of it glows now.</summary>
        bool Sample(out Source s);
    }

    /// <summary>The engine side of the light pool: slot <c>0..Cap-1</c>'s node is made once (<see cref="Make"/>), then set and
    /// hidden.</summary>
    public interface ISink
    {
        void Make(int slot);
        void Show(int slot, in Light light);
        void Hide(int slot);
    }

    /// <summary>The glowing effects in the field and the pool of their lights. <see cref="On"/> while the path tracer lights the
    /// field with the option on; off, <see cref="Enter"/> takes nothing and <see cref="Frame"/> returns at once.</summary>
    public sealed class Registry<T> where T : class, IGlowing
    {
        readonly List<T> live = new();
        Source[] src = new Source[32];
        int[] ids = new int[32];
        readonly int[] held = new int[Cap];
        readonly bool[] made = new bool[Cap], shown = new bool[Cap];
        readonly Light[] last = new Light[Cap];
        readonly int[] pick = new int[Cap];
        readonly double[] pickScore = new double[Cap];
        int serial;

        public Registry() => Array.Fill(held, -1);

        /// <summary>Whether glow lights run (the tracer lights the field and the option is on).</summary>
        public bool On;
        /// <summary>The registered effects.</summary>
        public int Count => live.Count;
        /// <summary>How many times <see cref="Frame"/> ran its step, and how many effects it sampled (for the off-path check).</summary>
        public long Frames, Samples;
        /// <summary>How many lights are shown now, and how many slot nodes were ever made.</summary>
        public int Shown, Made;

        /// <summary>Registers <paramref name="t"/> (an effect entering the scene); false when off, already in, or it has its own light.</summary>
        public bool Enter(T t)
        {
            if (!On || t.OwnLight || t.GlowIndex >= 0) return false;
            t.GlowIndex = live.Count;
            t.GlowId = ++serial;
            live.Add(t);
            return true;
        }

        /// <summary>Drops <paramref name="t"/> (an effect leaving the scene); its light goes out at the next frame.</summary>
        public void Leave(T t)
        {
            int i = t.GlowIndex;
            if (i < 0) return;
            t.GlowIndex = -1;
            if (i >= live.Count || !ReferenceEquals(live[i], t)) return;
            int end = live.Count - 1;
            if (i != end)
            {
                live[i] = live[end];
                live[i].GlowIndex = i;
            }
            live.RemoveAt(end);
        }

        /// <summary>One frame: samples every registered effect, picks at most <paramref name="budget"/> (at most
        /// <see cref="Cap"/>) by <see cref="Score"/> from <paramref name="camera"/> with <see cref="Hold"/> for the lit
        /// ones, and sets the pool's slots (a slot set only when its light changed, hidden when it lost its effect).</summary>
        public void Frame(ISink sink, Vec3 camera, int budget, double metresPerUnit)
        {
            if (!On) return;
            Frames++;
            budget = Math.Clamp(budget, 0, Cap);
            int n = 0;
            for (int i = 0; i < live.Count; i++)
            {
                if (n == src.Length)
                {
                    Array.Resize(ref src, n * 2);
                    Array.Resize(ref ids, n * 2);
                }
                Samples++;
                if (!live[i].Sample(out src[n])) continue;
                ids[n++] = live[i].GlowId;
            }
            // the best `budget` by score, the lit ones raised by Hold (an insertion into at most Cap places)
            int k = 0;
            for (int i = 0; i < n && budget > 0; i++)
            {
                double s = Score(src[i], camera);
                if (!(s > 0)) continue;
                if (Array.IndexOf(held, ids[i]) >= 0) s *= Hold;
                if (k == budget && s <= pickScore[k - 1]) continue;
                int j = k < budget ? k++ : k - 1;
                while (j > 0 && pickScore[j - 1] < s) { pickScore[j] = pickScore[j - 1]; pick[j] = pick[j - 1]; j--; }
                pickScore[j] = s; pick[j] = i;
            }
            // a slot whose effect is still picked keeps it; the others are freed, then the new picks take the free slots
            for (int slot = 0; slot < Cap; slot++)
            {
                if (held[slot] < 0) continue;
                bool kept = false;
                for (int j = 0; j < k; j++)
                    if (ids[pick[j]] == held[slot]) { kept = true; break; }
                if (!kept) Free(sink, slot);
            }
            for (int j = 0; j < k; j++)
            {
                int i = pick[j], slot = Array.IndexOf(held, ids[i]);
                if (slot < 0)
                {
                    slot = Array.IndexOf(held, -1);
                    held[slot] = ids[i];
                }
                if (!LightOf(src[i], metresPerUnit, out var l)) { Free(sink, slot); continue; }
                if (shown[slot] && l.Equals(last[slot])) continue;
                if (!made[slot]) { sink.Make(slot); made[slot] = true; Made++; }
                sink.Show(slot, l);
                last[slot] = l;
                if (!shown[slot]) { shown[slot] = true; Shown++; }
            }
        }

        void Free(ISink sink, int slot)
        {
            held[slot] = -1;
            if (!shown[slot]) return;
            shown[slot] = false;
            Shown--;
            sink.Hide(slot);
        }

        /// <summary>Turns glow lights off: every effect leaves, every light is hidden (the nodes stay the caller's to free).</summary>
        public void Clear(ISink sink)
        {
            On = false;
            foreach (var t in live) t.GlowIndex = -1;
            live.Clear();
            for (int slot = 0; slot < Cap; slot++) Free(sink, slot);
        }

        /// <summary>Forgets the pool's nodes (the caller freed them: the field left).</summary>
        public void Forget()
        {
            Array.Fill(made, false);
            Array.Fill(shown, false);
            Array.Fill(held, -1);
            Shown = Made = 0;
        }
    }
}
