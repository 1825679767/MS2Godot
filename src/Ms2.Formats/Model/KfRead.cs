using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

public sealed partial class KfAnimation
{
    /// <summary>
    /// <see cref="Load"/> of the kf <paramref name="bytes"/> without the generic block parse: <see cref="ReadDirect"/>, and the
    /// generic <see cref="NifFile.Load"/> path for a file it does not take. The result is the same either way.
    /// </summary>
    public static KfAnimation Read(NifSpec spec, byte[] bytes, string sequenceName = null)
        => ReadDirect(spec, bytes, sequenceName) ?? Load(NifFile.Load(spec, bytes), sequenceName);

    /// <summary>
    /// The sequence <see cref="Load"/> builds from <c>NifFile.Load(spec, bytes)</c>, read straight from the bytes: the header,
    /// then only the blocks the picked NiSequenceData uses (its evaluators, their key, B-spline and basis data, its text
    /// keys), each read as nif.xml lays it out for <paramref name="spec"/>'s version into the key arrays the curves keep,
    /// with no NifStruct per block or key. Null for a file it does not take: a spec older than 20.5.0.2 (where the layout
    /// differs), a block whose size is not what was read, a referenced block of a type it does not expect, a key or
    /// rotation type the generic path rejects, or any read past the end. The generic path then decides, including the
    /// exceptions it throws. Blocks the sequence does not use are not read, so a bad unused block does not fail here.
    /// </summary>
    public static KfAnimation ReadDirect(NifSpec spec, byte[] bytes, string sequenceName = null)
    {
        if (spec.Version < 0x14050002u) return null;
        var r = new KfDirect(bytes);
        try { return r.Read(sequenceName); }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { return null; }
        finally { r.Return(); }
    }

    /// <summary>The block types the direct reader knows (the type name before any '\x01').</summary>
    enum KfKind : byte
    {
        Other, Sequence, TextKeys, TransformEval, BSplineTransformEval, BSplineCompTransformEval, FloatEval, ConstFloatEval,
        BSplineFloatEval, BSplineCompFloatEval, BoolEval, ConstBoolEval, TransformData, BSplineData, BasisData, FloatData, BoolData,
        /// <summary>A type the generic path reads as a channel but no kf evaluator is (interpolators): not taken.</summary>
        Refuse,
    }

    static readonly (byte[] Name, KfKind Kind)[] KfKinds =
    {
        ("NiSequenceData"u8.ToArray(), KfKind.Sequence),
        ("NiTextKeyExtraData"u8.ToArray(), KfKind.TextKeys),
        ("NiTransformEvaluator"u8.ToArray(), KfKind.TransformEval),
        ("NiBSplineTransformEvaluator"u8.ToArray(), KfKind.BSplineTransformEval),
        ("NiBSplineCompTransformEvaluator"u8.ToArray(), KfKind.BSplineCompTransformEval),
        ("NiFloatEvaluator"u8.ToArray(), KfKind.FloatEval),
        ("NiConstFloatEvaluator"u8.ToArray(), KfKind.ConstFloatEval),
        ("NiBSplineFloatEvaluator"u8.ToArray(), KfKind.BSplineFloatEval),
        ("NiBSplineCompFloatEvaluator"u8.ToArray(), KfKind.BSplineCompFloatEval),
        ("NiBoolEvaluator"u8.ToArray(), KfKind.BoolEval),
        ("NiBoolTimelineEvaluator"u8.ToArray(), KfKind.BoolEval),
        ("NiConstBoolEvaluator"u8.ToArray(), KfKind.ConstBoolEval),
        ("NiTransformData"u8.ToArray(), KfKind.TransformData),
        ("NiKeyframeData"u8.ToArray(), KfKind.TransformData),
        ("NiBSplineData"u8.ToArray(), KfKind.BSplineData),
        ("NiBSplineBasisData"u8.ToArray(), KfKind.BasisData),
        ("NiFloatData"u8.ToArray(), KfKind.FloatData),
        ("NiBoolData"u8.ToArray(), KfKind.BoolData),
        ("NiTransformInterpolator"u8.ToArray(), KfKind.Refuse),
        ("NiPathInterpolator"u8.ToArray(), KfKind.Refuse),
    };

    /// <summary>One direct read: the header's tables (block offsets and sizes, type kinds, string offsets) over the bytes.
    /// A read past the end throws, which <see cref="ReadDirect"/> turns into a fallback.</summary>
    sealed class KfDirect
    {
        readonly byte[] b;
        int nb, ns, nt, idxAt, sizesAt;
        int[] off, str;
        KfKind[] kinds;

        public KfDirect(byte[] bytes) { b = bytes; }

        public void Return()
        {
            if (off != null) ArrayPool<int>.Shared.Return(off);
            if (str != null) ArrayPool<int>.Shared.Return(str);
            off = str = null;
        }

        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at, 4));
        int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at, 4));
        float F(int at) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(at, 4));

        int Size(int block) => (int)U32(sizesAt + 4 * block);
        KfKind Kind(int block) => kinds[BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(idxAt + 2 * block, 2)) & 0x7fff];

        /// <summary>A block ref that must name a block of <paramref name="kind"/>: its offset, or -1 when it does not.</summary>
        int At(int block, KfKind kind) => (uint)block < (uint)nb && Kind(block) == kind ? off[block] : -1;

        /// <summary><see cref="NifFile.Str"/>: the string at index <paramref name="i"/>, null for none.</summary>
        string Str(uint i)
        {
            if (i == 0xFFFFFFFF || i >= (uint)ns) return null;
            int at = str[i];
            return Encoding.Latin1.GetString(b, at + 4, (int)U32(at));
        }

        /// <summary>Whether string <paramref name="i"/> is <paramref name="s"/> (ordinal, Latin-1 as the header is read).</summary>
        bool StrIs(uint i, string s)
        {
            if (i == 0xFFFFFFFF || i >= (uint)ns) return false;
            int at = str[i], len = (int)U32(at);
            if (len != s.Length) return false;
            for (int k = 0; k < len; k++) if (b[at + 4 + k] != s[k]) return false;
            return true;
        }

        /// <summary>The header, as <see cref="NifFile.Load"/> reads it; false for one this reader does not take.</summary>
        bool Header()
        {
            int nl = Array.IndexOf(b, (byte)'\n');
            if (nl < 0) return false;
            int o = nl + 1;
            uint version = U32(o); o += 4;
            o += 1 + 4;                                  // endian, user version
            nb = (int)U32(o); o += 4;
            if (nb < 0) return false;
            if (version >= 0x14090001u) o += 4 + (int)U32(o);  // metadata
            nt = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o, 2)); o += 2;
            kinds = new KfKind[nt];
            for (int i = 0; i < nt; i++)
            {
                int len = (int)U32(o); o += 4;
                var name = b.AsSpan(o, len);
                int cut = name.IndexOf((byte)1);
                if (cut >= 0) name = name[..cut];
                foreach (var (n, k) in KfKinds) if (name.SequenceEqual(n)) { kinds[i] = k; break; }
                o += len;
            }
            idxAt = o; o += 2 * nb;
            sizesAt = o; o += 4 * nb;
            ns = (int)U32(o); o += 4;
            if (ns < 0) return false;
            o += 4;                                      // max string length
            str = ArrayPool<int>.Shared.Rent(ns);
            for (int i = 0; i < ns; i++) { str[i] = o; o += 4 + (int)U32(o); }
            int ng = (int)U32(o); o += 4;
            o += 4 * ng;
            off = ArrayPool<int>.Shared.Rent(nb);
            for (int i = 0; i < nb; i++) { off[i] = o; o += Size(i); }
            return o <= b.Length;
        }

        public KfAnimation Read(string sequenceName)
        {
            if (!Header()) return null;
            // the sequence as Load picks it: by name exactly, then ignoring case, else the first
            int seq = -1;
            if (!string.IsNullOrEmpty(sequenceName))
            {
                for (int i = 0; i < nb && seq < 0; i++) if (Kind(i) == KfKind.Sequence && StrIs(U32(off[i]), sequenceName)) seq = i;
                for (int i = 0; i < nb && seq < 0; i++)
                    if (Kind(i) == KfKind.Sequence && string.Equals(Str(U32(off[i])), sequenceName, StringComparison.OrdinalIgnoreCase)) seq = i;
            }
            for (int i = 0; i < nb && seq < 0; i++) if (Kind(i) == KfKind.Sequence) seq = i;
            if (seq < 0) return null;

            // NiSequenceData (20.5.0.2 on): Name, Num Evaluators, Evaluators, Text Keys, Duration, Cycle Type, Frequency,
            // Accum Root Name, Accum Flags
            int at = off[seq];
            uint nev = U32(at + 4);
            if (nev > (uint)Size(seq) / 4) return null;
            int evAt = at + 8, c = evAt + 4 * (int)nev;
            int tk = I32(c);
            var anim = new KfAnimation { Name = Str(U32(at)), Duration = F(c + 4), Cycle = (int)U32(c + 8) };
            if (c + 24 - at != Size(seq)) return null;
            for (int i = 0; i < (int)nev; i++)
            {
                int ei = I32(evAt + 4 * i);
                if (ei < 0) continue;
                if (ei >= nb || !Evaluator(ei, anim)) return null;
            }
            if (tk >= 0)
            {
                // NiTextKeyExtraData: Name, Num Text Keys, Text Keys (Time, Value)
                int t = At(tk, KfKind.TextKeys);
                if (t < 0) return null;
                uint n = U32(t + 4);
                if (8 + 8L * n != Size(tk)) return null;
                for (int i = 0; i < (int)n; i++) anim.TextKeys.Add((F(t + 8 + 8 * i), Str(U32(t + 12 + 8 * i))));
            }
            return anim;
        }

        /// <summary>One evaluator, as Load's loop takes it (a channel, else a material alpha, else a texture flip); false
        /// when the generic path must decide.</summary>
        bool Evaluator(int ei, KfAnimation anim)
        {
            var kind = Kind(ei);
            int at = off[ei], size = Size(ei);
            // NiEvaluator: Node Name, Property Type, Controller Type, Controller ID, Interpolator ID, Channel Types[4]
            int p = at + 24;
            switch (kind)
            {
                case KfKind.TransformEval:
                {
                    if (size != 24 + 32 + 4) return false;
                    var pose = PoseAt(p);
                    int di = I32(p + 32);
                    var d = new TransformKeys();
                    if (di >= 0 && !TransformData(di, ref d)) return false;
                    var ch = new KfChannel();
                    KeyedChannel(d, pose, ch, b[at + 20] != 0, b[at + 21] != 0, b[at + 22] != 0);
                    return Put(anim, U32(at), ch);
                }
                case KfKind.BSplineTransformEval or KfKind.BSplineCompTransformEval:
                {
                    bool comp = kind == KfKind.BSplineCompTransformEval;
                    if (size != 24 + 16 + 32 + 12 + (comp ? 24 : 0)) return false;
                    double t0 = F(p), t1 = F(p + 4);
                    int di = I32(p + 8), bi = I32(p + 12);
                    var pose = PoseAt(p + 16);
                    // no basis or data: no control points, so a part with a handle cannot be read (the generic path
                    // fails it) and the others keep the pose
                    int nq = bi >= 0 ? Basis(bi) : 0, d = -1, nf = 0, nc = 0;
                    if (nq < 0) return false;
                    if (di >= 0 && ((d = At(di, KfKind.BSplineData)) < 0 || !SplineData(di, out nf, out nc))) return false;
                    bool tOn = b[at + 20] != 0, rOn = b[at + 21] != 0, sOn = b[at + 22] != 0;
                    int h = p + 48, k = p + 60;
                    if (!Cps(tOn, U32(h), nq * 3, comp, d, nf, nc, k, out var cpT)
                        || !Cps(rOn, U32(h + 4), nq * 4, comp, d, nf, nc, k + 8, out var cpR)
                        || !Cps(sOn, U32(h + 8), nq, comp, d, nf, nc, k + 16, out var cpS)) return false;
                    var ch = new KfChannel();
                    BSplineChannel(ch, nq, t0, t1, pose, tOn, rOn, sOn, cpT, cpR, cpS);
                    return Put(anim, U32(at), ch);
                }
                case KfKind.FloatEval or KfKind.ConstFloatEval or KfKind.BSplineFloatEval or KfKind.BSplineCompFloatEval:
                {
                    int want = kind switch { KfKind.FloatEval or KfKind.ConstFloatEval => 28, KfKind.BSplineFloatEval => 44, _ => 52 };
                    if (size != want) return false;
                    uint pt = U32(at + 4), ct = U32(at + 8);
                    if (StrIs(pt, "NiMaterialProperty") && StrIs(ct, "NiAlphaController"))
                    {
                        if (!Float(kind, p, false, out var f, out _, out _, out _, out _)) return false;
                        if (f == null) return true;
                        var node = Str(U32(at));
                        if (node == null) return false;
                        anim.MaterialAlpha[node] = f;
                    }
                    else if (StrIs(pt, "NiTexturingProperty") && StrIs(ct, "NiFlipController")
                             && int.TryParse(Str(U32(at + 12)), NumberStyles.None, CultureInfo.InvariantCulture, out int map))
                    {
                        if (!Float(kind, p, true, out var f, out _, out _, out _, out _)) return false;
                        if (f != null) anim.TextureFlip[(Str(U32(at)), map)] = f;
                    }
                    else if (StrIs(pt, "NiTexturingProperty") && StrIs(ct, "NiTextureTransformController"))
                    {
                        var node = Str(U32(at));
                        if (!string.IsNullOrEmpty(node) && ParseTextureTransformId(Str(U32(at + 12)), out bool sm, out int ttMap, out int op))
                        {
                            if (!Float(kind, p, false, out var f, out bool constant, out _, out _, out _)) return false;
                            if (f != null)
                                anim.TextureTransforms.Add(new KfTextureTransform { Node = node, ShaderMap = sm, Map = ttMap, Operation = op, Curve = f, Constant = constant });
                        }
                    }
                    else if (StrIs(ct, "NiPSEmitParticlesCtlr"))
                    {
                        var node = Str(U32(at));
                        var cid = Str(U32(at + 12));
                        var iid = Str(U32(at + 16));
                        if (!string.IsNullOrEmpty(node) && !string.IsNullOrEmpty(cid) && string.Equals(iid, "BirthRate", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!Float(kind, p, false, out var f, out _, out bool posed, out double t0, out double t1)) return false;
                            if (f != null)
                            {
                                var pe = EmitEntry(anim, node, cid);
                                pe.Rate = f;
                                pe.RatePosed = posed;
                                pe.RateBegin = t0; pe.RateEnd = t1;
                            }
                        }
                    }
                    else if (Str(ct) is { Length: > 0 } ctStr && EffectScene.EmitterFloatCtlrs.TryGetValue(ctStr, out var field))
                    {
                        var node = Str(U32(at));
                        var cid = Str(U32(at + 12));
                        if (!string.IsNullOrEmpty(node) && !string.IsNullOrEmpty(cid))
                        {
                            if (!Float(kind, p, false, out var f, out _, out _, out _, out _)) return false;
                            if (f != null) anim.ParticleEmitterFloats.Add(new KfEmitterFloat { System = node, Emitter = cid, Field = field, Curve = f });
                        }
                    }
                    return true;
                }
                case KfKind.BoolEval or KfKind.ConstBoolEval:
                {
                    if (size != 28) return false;
                    uint ct = U32(at + 8);
                    if (StrIs(ct, "NiPSEmitParticlesCtlr"))
                    {
                        var node = Str(U32(at));
                        var cid = Str(U32(at + 12));
                        var iid = Str(U32(at + 16));
                        if (!string.IsNullOrEmpty(node) && !string.IsNullOrEmpty(cid) && string.Equals(iid, "EmitterActive", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!Bool(kind, p, out var bt)) return false;
                            if (bt != null) EmitEntry(anim, node, cid).Active = bt;
                        }
                    }
                    else if (StrIs(ct, "NiPSForceActiveCtlr"))
                    {
                        var node = Str(U32(at));
                        var cid = Str(U32(at + 12));
                        if (!string.IsNullOrEmpty(node) && !string.IsNullOrEmpty(cid))
                        {
                            if (!Bool(kind, p, out var bt)) return false;
                            if (bt != null) anim.ParticleForceActives.Add(new KfForceActive { System = node, Force = cid, Active = bt });
                        }
                    }
                    return true;
                }
                case KfKind.Refuse: return false;
                default: return true;              // no channel, alpha or flip comes from any other block
            }
        }

        static bool Put(KfAnimation anim, string node, KfChannel ch)
        {
            if (ch.T == null && ch.R == null && ch.S == null) return true;
            if (node == null) return false;
            anim.Channels[node] = ch;
            return true;
        }

        bool Put(KfAnimation anim, uint node, KfChannel ch) =>
            ch.T == null && ch.R == null && ch.S == null || Put(anim, Str(node), ch);

        Pose PoseAt(int p) => new(F(p), F(p + 4), F(p + 8), F(p + 12), F(p + 16), F(p + 20), F(p + 24), F(p + 28));

        /// <summary>An NiBSplineBasisData's control point count, -1 when <paramref name="bi"/> is not one.</summary>
        int Basis(int bi)
        {
            int a = At(bi, KfKind.BasisData);
            return a < 0 || Size(bi) != 4 ? -1 : (int)Math.Min(U32(a), int.MaxValue);
        }

        /// <summary>An NiBSplineData's float and compact control point counts (its size checked).</summary>
        bool SplineData(int di, out int nf, out int nc)
        {
            int a = off[di];
            uint f = U32(a);
            nf = nc = 0;
            if (f > (uint)Size(di) / 4) return false;
            uint c = U32(a + 4 + 4 * (int)f);
            if (c > (uint)Size(di) / 2) return false;
            nf = (int)f; nc = (int)c;
            return 8 + 4L * nf + 2L * nc == Size(di);
        }

        /// <summary>A B-spline part's control points, as <see cref="CompCps"/> / <see cref="FloatCps"/> make them from the
        /// data block at <paramref name="d"/>; null when the part is off or its handle invalid; false when they run past the data.</summary>
        bool Cps(bool on, uint handle, int n, bool comp, int d, int nf, int nc, int offHalf, out double[] cps)
        {
            cps = null;
            if (!on || handle == Invalid) return true;
            if (d < 0) return false;
            if (handle + (long)n > (comp ? nc : nf)) return false;
            cps = new double[n];
            if (comp)
            {
                double o = F(offHalf), half = F(offHalf + 4);
                var raw = b.AsSpan(d + 8 + 4 * nf + 2 * (int)handle, 2 * n);
                for (int i = 0; i < n; i++) cps[i] = o + half * BinaryPrimitives.ReadInt16LittleEndian(raw[(2 * i)..]) / 32767.0;
            }
            else
            {
                var raw = b.AsSpan(d + 4 + 4 * (int)handle, 4 * n);
                for (int i = 0; i < n; i++) cps[i] = BinaryPrimitives.ReadSingleLittleEndian(raw[(4 * i)..]);
            }
            return true;
        }

        /// <summary>A float evaluator's curve (FloatOf); false when the generic path must decide.</summary>
        bool Float(KfKind kind, int p, bool step, out Func<double, double> f, out bool constant, out bool posed, out double t0, out double t1)
        {
            f = null; constant = false; posed = false; t0 = 0; t1 = 0;
            switch (kind)
            {
                case KfKind.ConstFloatEval: constant = true; posed = true; f = ConstFloat(F(p)); return true;
                case KfKind.FloatEval:
                {
                    int di = I32(p);
                    if (di < 0) return true;
                    int a = At(di, KfKind.FloatData);
                    if (a < 0) return false;
                    int c = a, end = a + Size(di);
                    if (!KeyGroup(ref c, end, 1, out var keys) || c != end) return false;
                    if (keys != null) { t0 = keys.Time[0]; t1 = keys.Time[^1]; constant = IsConstant(keys); posed = keys.Time.Length == 1; }
                    f = KeyedFloat(keys, step);
                    return true;
                }
                default:
                {
                    // NiBSplineEvaluator: Start Time, End Time, Data, Basis Data; Handle; (comp) Offset, Half Range
                    t0 = F(p); t1 = F(p + 4);
                    int di = I32(p + 8), bi = I32(p + 12);
                    uint h = U32(p + 16);
                    if (h == Invalid || di < 0 || bi < 0) return true;
                    bool comp = kind == KfKind.BSplineCompFloatEval;
                    int nq = Basis(bi), d = At(di, KfKind.BSplineData);
                    if (nq < 0 || d < 0 || !SplineData(di, out int nf, out int nc)) return false;
                    if (!Cps(true, h, nq, comp, d, nf, nc, p + 20, out var cp)) return false;
                    f = BSplineFloat(cp, nq, t0, t1);
                    return true;
                }
            }
        }

        /// <summary>A bool evaluator's track (BoolOf); false when the generic path must decide.</summary>
        bool Bool(KfKind kind, int p, out BoolTrack bt)
        {
            bt = null;
            if (kind == KfKind.ConstBoolEval)
            {
                double v = F(p);
                if (Math.Abs(v) < FltMax) bt = new BoolTrack { Pose = v >= 0.5 };
                return true;
            }
            int di = I32(p);
            if (di < 0) return true;
            int a = At(di, KfKind.BoolData);
            if (a < 0) return false;
            int c = a, end = a + Size(di);
            uint nk = U32(c); c += 4;
            if (nk == 0) return c == end;
            uint it = U32(c); c += 4;
            if (it != 1 && it != 5) return false;
            if (nk > (uint)Math.Max(0, end - c) / 5u) return false;
            int n = (int)nk;
            // NiBoolEvaluator::SetEvalChannelTypes (NiBoolEvaluator.cpp:370-373): a 1-key evaluator sets EVALPOSEDFLAG
            if (n == 1)
            {
                bool v = b[c + 4] != 0;
                if (c + 5 != end) return false;
                bt = new BoolTrack { Pose = v };
                return true;
            }
            var times = new double[n];
            var vals = new bool[n];
            for (int i = 0; i < n; i++)
            {
                times[i] = F(c); c += 4;
                vals[i] = b[c++] != 0;
            }
            if (c != end) return false;
            bt = new BoolTrack { Times = times, Values = vals, KeyType = (int)it };
            return true;
        }

        /// <summary>An NiTransformData (NiKeyframeData): Num Rotation Keys, Rotation Type, the quaternion keys (Time, Value
        /// w x y z, TBC for type 3) or three Euler key groups for type 4, then the translation and scale key groups.</summary>
        bool TransformData(int di, ref TransformKeys d)
        {
            int a = At(di, KfKind.TransformData);
            if (a < 0) return false;
            int end = a + Size(di), c = a;
            uint nrk = U32(c); c += 4;
            if (nrk != 0)
            {
                uint rt = U32(c); c += 4;
                if (rt == 4)
                {
                    d.Euler = new Keys[3];
                    for (int i = 0; i < 3; i++) if (!KeyGroup(ref c, end, 1, out d.Euler[i])) return false;
                }
                else
                {
                    if (rt < 1 || rt > 5) return false;
                    int per = rt == 3 ? 32 : 20;
                    if (nrk > (uint)(end - c) / (uint)per) return false;
                    int n = (int)nrk;
                    var keys = new QuatKeys { Time = new float[n], Q = new float[4 * n] };
                    var tbc = rt == 3 ? new float[3 * n] : null;
                    for (int i = 0; i < n; i++)
                    {
                        keys.Time[i] = F(c);
                        for (int k = 0; k < 4; k++) keys.Q[4 * i + k] = F(c + 4 + 4 * k);
                        if (tbc != null) for (int k = 0; k < 3; k++) tbc[3 * i + k] = F(c + 20 + 4 * k);
                        c += per;
                    }
                    d.R = keys; d.Rt = rt; d.RTbc = tbc;
                }
            }
            if (!KeyGroup(ref c, end, 3, out d.T) || !KeyGroup(ref c, end, 1, out d.S)) return false;
            return c == end;
        }

        /// <summary>A KeyGroup of <paramref name="dim"/>-float values: Num Keys, Interpolation, then per key Time, Value,
        /// Forward and Backward (quadratic, 2) or TBC (3). Null keys when there are none; false for an interpolation the
        /// generic path rejects or keys past <paramref name="end"/>.</summary>
        bool KeyGroup(ref int c, int end, int dim, out Keys keys)
        {
            keys = null;
            uint nk = U32(c); c += 4;
            if (nk == 0) return true;
            uint it = U32(c); c += 4;
            if (it != 1 && it != 2 && it != 3 && it != 5) return false;
            int per = 4 + 4 * dim + (it == 2 ? 8 * dim : 0) + (it == 3 ? 12 : 0);
            if (nk > (uint)Math.Max(0, end - c) / (uint)per) return false;
            int n = (int)nk;
            keys = new Keys { Dim = dim, Time = new float[n], V = new float[n * dim] };
            if (it == 2 || it == 3) { keys.Fwd = new double[n * dim]; keys.Bwd = new double[n * dim]; }
            var tbc = it == 3 ? new float[3 * n] : null;
            for (int i = 0; i < n; i++)
            {
                keys.Time[i] = F(c); c += 4;
                for (int k = 0; k < dim; k++) { keys.V[i * dim + k] = F(c); c += 4; }
                if (it == 2)
                {
                    for (int k = 0; k < dim; k++) { keys.Fwd[i * dim + k] = F(c); c += 4; }
                    for (int k = 0; k < dim; k++) { keys.Bwd[i * dim + k] = F(c); c += 4; }
                }
                else if (it == 3) { for (int k = 0; k < 3; k++) tbc[3 * i + k] = F(c + 4 * k); c += 12; }
            }
            Finish(keys, it, tbc);
            return true;
        }
    }
}
