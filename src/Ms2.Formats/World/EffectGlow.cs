using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// The path tracer's lights of glowing skill and attack effects (our own graphics option, "Effect glow lights", path tracing
/// only): an effect whose additive parts glow lights what stands around it, as a lamp's lit parts do
/// (<see cref="NightLamps.Emitter"/>). The client has no such light; the rule is our own:
/// <list type="bullet">
/// <item>Each glowing effect gives off what its glowing parts show this frame (<see cref="Source"/>): their textures' mean
/// emitted colour (Pixels.GlowTexels.Emitted, once per texture) times the part's colour and alpha, over the parts' surface, at
/// the power-weighted centre of those parts. So the light follows the parts, fades with their alpha and goes out with them.</item>
/// <item>That surface is a lamp's physical light (<see cref="NightLamps.Power"/>) at one scale for every effect,
/// <see cref="Scale"/>, under the lamps' one since an effect's glow is drawn over the scene rather than standing for a lamp.
/// A long beam is one point light, and its whole surface in one point would wash out the wall beside its middle, so a part
/// longer than wide counts only the share of its length as long as it is wide, at least <see cref="MaxSize"/>
/// (<see cref="LitSurface"/>).</item>
/// <item>An effect whose file has its own light part (type "light", the field light it starts) gets none: that light is
/// already its light (<see cref="IGlowing.OwnLight"/>).</item>
/// <item>At most <see cref="Cap"/> at once, and never more than the tracer's light buffer has left beside the sun, the field's
/// and effect lights and the lamps (<see cref="Budget"/>), so no lamp is ever dropped for one. They are the brightest by
/// what they give the camera's surroundings (power over the squared distance, <see cref="Score"/>); one already lit keeps
/// its light until another beats it by <see cref="Hold"/>, so two near ones do not trade places frame to frame.</item>
/// <item>A light never steps: one coming in rises from dark over <see cref="FadeTime"/> and one going out (its effect not
/// picked, gone, dark, or the budget dropped) falls to dark over the same time from its last light, then its slot is free.
/// A new pick waits for room while the fading ones still take the budget.</item>
/// <item>The lights are a pool of <see cref="Cap"/> slots (<see cref="ISink"/>): a slot's node is made the first time it is
/// needed and then only moved, set and hidden.</item>
/// </list>
/// With the option off, or the tracer off, nothing registers and the per-frame step returns at once (<see cref="Registry{T}.On"/>).
/// </summary>
public static class EffectGlow
{
    /// <summary>The most effect glow lights at once.</summary>
    public const int Cap = 8;
    /// <summary>The path tracer's light buffer (RT_LIGHTS_MAX, render_raytracing.h): it lights from at most this many lights
    /// per frame, keeping the ones nearest the camera.</summary>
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
    /// <summary>How long (seconds) a light takes to rise from dark to its full light, or to fall back.</summary>
    public const double FadeTime = 0.2;
    /// <summary>The most particles of one system sampled per frame (<see cref="ParticleStep"/>).</summary>
    public const int ParticleSamples = 32;

    /// <summary>The surface of <paramref name="s"/> its one point light stands for: all of it unless its glowing parts lie
    /// longer than <see cref="MaxSize"/> (<see cref="Source.Length"/>), then the share of its length as long as it is wide
    /// (<see cref="Source.Width"/>), at least MaxSize. So a long thin beam lights the wall beside its middle as its middle
    /// does, while a wide burst, as wide as it is long, keeps all of it.</summary>
    public static double LitSurface(in Source s) =>
        s.Length > MaxSize ? s.Surface * Math.Max(MaxSize, s.Width) / s.Length : s.Surface;

    /// <summary>Every how many particles of <paramref name="count"/> one is sampled: at most <see cref="ParticleSamples"/>.</summary>
    public static int ParticleStep(int count) => Math.Max(1, (count + ParticleSamples - 1) / ParticleSamples);

    /// <summary>How many particles the sample at <paramref name="i"/> stands for (the last one only those left).</summary>
    public static int ParticleShare(int count, int i, int step) => Math.Max(0, Math.Min(step, count - i));

    /// <summary>How a part's own surface lies about its place: the second moments (field units squared, about its centre,
    /// by surface) along and across the axes.</summary>
    public struct Moments
    {
        public double XX, YY, ZZ, XY, XZ, YZ;

        /// <summary>A surface lying <paramref name="extent2"/> (squared, root mean square) about its centre the same every way.</summary>
        public static Moments Round(double extent2) => new() { XX = extent2 / 3, YY = extent2 / 3, ZZ = extent2 / 3 };

        /// <summary>Its spread along its longest axis and along the next one (root of the two largest eigenvalues).</summary>
        public readonly void Axes(out double length, out double width)
        {
            // eigenvalues of a symmetric 3x3 (the trigonometric solution)
            double q = (XX + YY + ZZ) / 3, p1 = XY * XY + XZ * XZ + YZ * YZ;
            double p2 = (XX - q) * (XX - q) + (YY - q) * (YY - q) + (ZZ - q) * (ZZ - q) + 2 * p1;
            double e1 = q, e2 = q;
            if (p2 > 1e-12 * (q * q + 1))
            {
                double pp = Math.Sqrt(p2 / 6), bx = (XX - q) / pp, by = (YY - q) / pp, bz = (ZZ - q) / pp;
                double bxy = XY / pp, bxz = XZ / pp, byz = YZ / pp;
                double det = bx * (by * bz - byz * byz) - bxy * (bxy * bz - byz * bxz) + bxz * (bxy * byz - by * bxz);
                double phi = Math.Acos(Math.Clamp(det / 2, -1, 1)) / 3;
                e1 = q + 2 * pp * Math.Cos(phi);
                double e3 = q + 2 * pp * Math.Cos(phi + 2 * Math.PI / 3);
                e2 = 3 * q - e1 - e3;
            }
            length = Math.Sqrt(Math.Max(0, e1));
            width = Math.Sqrt(Math.Max(0, e2));
        }

        internal readonly bool Finite => double.IsFinite(XX) && double.IsFinite(YY) && double.IsFinite(ZZ)
            && double.IsFinite(XY) && double.IsFinite(XZ) && double.IsFinite(YZ);
    }

    /// <summary>The sums one effect's glowing parts make in its own space: the power-weighted place and second moments, the
    /// radiance times the surface, and the surface.</summary>
    public struct Sums
    {
        double px, py, pz, pw, er, eg, eb, area;
        Moments m;

        /// <summary>Adds a part at <paramref name="x"/> <paramref name="y"/> <paramref name="z"/> giving off <paramref name="r"/>
        /// <paramref name="g"/> <paramref name="b"/> (linear) over <paramref name="surface"/>, its own surface lying as
        /// <paramref name="own"/> about that place; a dark, empty or non-finite one adds nothing.</summary>
        public void Add(double x, double y, double z, double r, double g, double b, double surface, in Moments own = default)
        {
            if (!(surface > 0) || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)) return;
            double pow = Math.Max(r, Math.Max(g, b)) * surface;
            if (!(pow > 0) || !double.IsFinite(pow)) return;
            px += x * pow; py += y * pow; pz += z * pow; pw += pow;
            bool o = own.Finite;
            m.XX += (x * x + (o ? own.XX : 0)) * pow; m.YY += (y * y + (o ? own.YY : 0)) * pow; m.ZZ += (z * z + (o ? own.ZZ : 0)) * pow;
            m.XY += (x * y + (o ? own.XY : 0)) * pow; m.XZ += (x * z + (o ? own.XZ : 0)) * pow; m.YZ += (y * z + (o ? own.YZ : 0)) * pow;
            er += r * surface; eg += g * surface; eb += b * surface; area += surface;
        }

        /// <summary>The surface summed so far.</summary>
        public readonly double Surface => area;

        /// <summary>The parts' place (their power-weighted centre), mean radiance and surface, and how their power lies about
        /// that place (<see cref="Moments.Axes"/>: along its longest axis and the next); false when nothing glows.</summary>
        public readonly bool Result(out Vec3 at, out float r, out float g, out float b, out double surface, out double length, out double width)
        {
            at = default; r = g = b = 0; surface = length = width = 0;
            if (!(pw > 0) || !(area > 0)) return false;
            at = new Vec3(px / pw, py / pw, pz / pw);
            var c = new Moments
            {
                XX = m.XX / pw - at.X * at.X, YY = m.YY / pw - at.Y * at.Y, ZZ = m.ZZ / pw - at.Z * at.Z,
                XY = m.XY / pw - at.X * at.Y, XZ = m.XZ / pw - at.X * at.Z, YZ = m.YZ / pw - at.Y * at.Z,
            };
            c.Axes(out length, out width);
            r = (float)(er / area); g = (float)(eg / area); b = (float)(eb / area);
            surface = area;
            return true;
        }
    }

    /// <summary>One texture's mean emitted colour as read off the main thread: <see cref="Value"/> null until read, and
    /// <see cref="Failed"/> when the read threw (read again for the next effect that plays it).</summary>
    public sealed class Emission
    {
        static readonly float[] Dark = new float[3];
        public volatile float[] Value;
        public volatile bool Failed;

        /// <summary>Runs the read (on the reading thread): a null result is dark; a throwing read leaves the emission unread and
        /// marks it failed, so its next asker reads it again.</summary>
        public void Fill(Func<float[]> read)
        {
            try { Value = read() ?? Dark; }
            catch (Exception) { Failed = true; }
        }
    }

    /// <summary>The textures' emission of one pack set: each texture is read once (the first asker reads it, an asker during
    /// the read shares it), and a failed read is read again by its next asker. Asked from one thread.</summary>
    public sealed class EmissionCache
    {
        readonly Dictionary<string, Emission> map = new();

        /// <summary>How many reads were handed out.</summary>
        public int Reads { get; private set; }

        /// <summary>The emission of <paramref name="key"/> in <paramref name="e"/>; true when none is read or reading, and the
        /// caller then reads it (<see cref="Emission.Fill"/>, on a pool thread).</summary>
        public bool Get(string key, out Emission e)
        {
            if (map.TryGetValue(key, out e) && !e.Failed) return false;
            e = new Emission();
            map[key] = e;
            Reads++;
            return true;
        }
    }

    /// <summary>Whether one play of an effect lights itself: a light part among the parts it plays
    /// (<paramref name="played"/>, EffectRandom.PlayList: a random part's one picked child) that <paramref name="owner"/>'s
    /// filters do not refuse. Such an effect gets no glow light; a light part only among a random part's unpicked children
    /// does not count.</summary>
    public static bool OwnLight(IReadOnlyList<EffectPart> played, in EffectOwner owner)
    {
        for (int i = 0; i < played.Count; i++)
        {
            var p = played[i];
            if (p.Type == "light" && p.Light != null && !p.SkippedFor(owner)) return true;
        }
        return false;
    }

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
        /// <summary>How the glowing power lies about <see cref="At"/> along its longest axis and along the next (root mean
        /// square, field units).</summary>
        public double Length, Width;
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
        double energy = NightLamps.Power(e, LitSurface(s), metresPerUnit, 1f, Scale, c);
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
    /// lit surface, as <see cref="NightLamps.Power"/> grows) over the squared distance to <paramref name="camera"/>, no nearer
    /// than <see cref="Near"/>.</summary>
    public static double Score(in Source s, Vec3 camera)
    {
        double dx = s.At.X - camera.X, dy = s.At.Y - camera.Y, dz = s.At.Z - camera.Z;
        double d2 = Math.Max(dx * dx + dy * dy + dz * dz, Near * Near);
        return Math.Max(s.R, Math.Max(s.G, s.B)) * LitSurface(s) / d2;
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
        // each slot: the effect it lights (its id, -1 free; kept while its light goes out), its weight (0 dark to 1 full), its
        // light at full weight, what it shows, and this frame's sample of its effect (-1 none) and whether it is lit (picked)
        readonly int[] held = new int[Cap];
        readonly double[] weight = new double[Cap];
        readonly Light[] full = new Light[Cap], last = new Light[Cap];
        readonly bool[] made = new bool[Cap], shown = new bool[Cap], lit = new bool[Cap];
        readonly int[] current = new int[Cap];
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

        /// <summary>Drops <paramref name="t"/> (an effect leaving the scene); its light goes out over <see cref="FadeTime"/>
        /// from the next frame.</summary>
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

        /// <summary>One frame of <paramref name="dt"/> seconds: samples every registered effect, picks at most
        /// <paramref name="budget"/> (at most <see cref="Cap"/>) by <see cref="Score"/> from <paramref name="camera"/> with
        /// <see cref="Hold"/> for the lit ones, and sets the pool's slots: a picked effect's light rises to full over
        /// <see cref="FadeTime"/> and follows it, one no longer picked (or gone, or dark) falls to dark over the same time and
        /// then frees its slot. A new pick takes a slot only while the slots in use (the fading ones too) are under the
        /// budget. A slot is set only when what it shows changed.</summary>
        public void Frame(ISink sink, Vec3 camera, int budget, double metresPerUnit, double dt = 1.0 / 60)
        {
            if (!On) return;
            Frames++;
            budget = Math.Clamp(budget, 0, Cap);
            double step = dt > 0 && double.IsFinite(dt) ? Math.Min(1.0, dt / FadeTime) : 0;
            Array.Fill(current, -1);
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
                ids[n] = live[i].GlowId;
                int at = Array.IndexOf(held, ids[n]);
                if (at >= 0) current[at] = n;
                n++;
            }
            // the best `budget` by score, the held ones raised by Hold (an insertion into at most Cap places)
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
            int used = 0;
            for (int slot = 0; slot < Cap; slot++)
            {
                lit[slot] = false;
                if (held[slot] >= 0) used++;
            }
            // a picked effect keeps its slot (and comes back up if it was going out); a new one takes a free slot while
            // there is room
            for (int j = 0; j < k; j++)
            {
                int i = pick[j], slot = Array.IndexOf(held, ids[i]);
                if (slot < 0)
                {
                    if (used >= budget) continue;   // no room until a light going out is dark
                    slot = Array.IndexOf(held, -1);
                    held[slot] = ids[i];
                    weight[slot] = 0;
                    used++;
                }
                if (LightOf(src[i], metresPerUnit, out var l)) { full[slot] = l; lit[slot] = true; }
            }
            for (int slot = 0; slot < Cap; slot++)
            {
                if (held[slot] < 0) continue;
                if (lit[slot]) weight[slot] = Math.Min(1.0, weight[slot] + step);
                else
                {
                    // going out: it follows its effect while that still glows, else holds its last light
                    if (current[slot] >= 0 && LightOf(src[current[slot]], metresPerUnit, out var l)) full[slot] = l;
                    weight[slot] -= step;
                    if (weight[slot] <= 0) { Free(sink, slot); continue; }
                }
                var show = full[slot];
                show.Energy = (float)(show.Energy * weight[slot]);
                if (shown[slot] && show.Equals(last[slot])) continue;
                if (!made[slot]) { sink.Make(slot); made[slot] = true; Made++; }
                sink.Show(slot, show);
                last[slot] = show;
                if (!shown[slot]) { shown[slot] = true; Shown++; }
            }
        }

        void Free(ISink sink, int slot)
        {
            held[slot] = -1;
            weight[slot] = 0;
            if (!shown[slot]) return;
            shown[slot] = false;
            Shown--;
            sink.Hide(slot);
        }

        /// <summary>Turns glow lights off: every effect leaves, every light is hidden at once (the whole scene changes; the
        /// nodes stay the caller's to free).</summary>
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
            Array.Fill(weight, 0);
            Shown = Made = 0;
        }
    }
}
