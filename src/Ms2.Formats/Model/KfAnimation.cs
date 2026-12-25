using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

/// <summary>One node's animated channels. A null channel means the sequence leaves that part of the pose alone.</summary>
public sealed class KfChannel
{
    public Func<double, Vec3> T;
    public Func<double, Quat> R;
    public Func<double, double> S;
    /// <summary>The bytes of the key arrays the channel's curves keep (times, values, tangents, B-spline control points).</summary>
    public long KeyBytes;
}

/// <summary>
/// A KF sequence's paired <c>NiPSEmitParticlesCtlr</c> evaluators for one emitter of one particle system: the
/// <c>BirthRate</c> (interpolator index 0) and <c>EmitterActive</c> (index 1) evaluators that
/// <c>NiMultiTargetPoseHandler::Update</c> (NiMultiTargetPoseHandler.cpp:307-324) passes to
/// <c>NiPSEmitParticlesCtlr::UpdateValue</c> (NiPSEmitParticlesCtlr.cpp:95-137) and
/// <c>UpdateParticleSystemEval</c> (:629-1095).
/// </summary>
public sealed class KfParticleEmit
{
    public string System;
    public string Emitter;
    public Func<double, double> Rate;
    /// <summary>BirthRate evaluator is a constant/posed value (NiConstFloatEvaluator or 0-key NiFloatEvaluator).</summary>
    public bool RatePosed;
    /// <summary>First and last key times of a keyed BirthRate evaluator (NiPSEmitParticlesCtlr.cpp:757-763).</summary>
    public double RateBegin, RateEnd;
    /// <summary>EmitterActive track (step bool keys, or posed bool when <see cref="BoolTrack.Times"/> is empty).</summary>
    public BoolTrack Active;
    /// <summary>True when this sequence's emitter can ever be active (posed true, or at least one true key).</summary>
    public bool CanEmit
    {
        get
        {
            if (Rate == null || Active == null) return false;
            if (Active.Times.Length == 0) return Active.Pose;
            for (int i = 0; i < Active.Values.Length; i++) if (Active.Values[i]) return true;
            return false;
        }
    }
}

/// <summary>
/// A KF sequence's <c>NiPSForceActiveCtlr</c> evaluator (<c>NiPSForceBoolCtlr::UpdateValue</c>,
/// NiPSForceBoolCtlr.cpp:112-120; <c>NiPSForceActiveCtlr::SetTargetBoolValue</c>, NiPSForceActiveCtlr.cpp:41-48).
/// </summary>
public sealed class KfForceActive
{
    public string System;
    public string Force;
    public BoolTrack Active;
}

/// <summary>
/// A KF sequence's <c>NiPSEmitterFloatCtlr</c> evaluator (e.g. <c>NiPSEmitterLifeSpanCtlr</c>,
/// NiPSEmitterFloatCtlr.cpp:87-125).
/// </summary>
public sealed class KfEmitterFloat
{
    public string System;
    public string Emitter;
    public EmitterField Field;
    public Func<double, double> Curve;
}

/// <summary>
/// A KF sequence's <c>NiTextureTransformController</c> evaluator on an <c>NiTexturingProperty</c>
/// (<c>NiMultiTargetPoseHandler::FillInfo</c>, NiMultiTargetPoseHandler.cpp:1142-1199;
/// <c>NiTextureTransformController::GetCtlrID</c>, NiTextureTransformController.cpp:233-263;
/// <c>UpdateValue</c>, :132-184): replaces one component (0 translate U, 1 translate V, 2 rotate, 3 scale U, 4 scale V)
/// of one map's <c>NiTextureTransform</c>.
/// </summary>
public sealed class KfTextureTransform
{
    public string Node;
    public bool ShaderMap;
    public int Map;
    public int Operation;
    public Func<double, double> Curve;
    /// <summary>True when the evaluator has a constant value (NiConstFloatEvaluator, or all keys equal).</summary>
    public bool Constant;
}

/// <summary>A KF sequence (NiSequenceData) with evaluators for keyed and B-spline transform channels.</summary>
public sealed partial class KfAnimation
{
    public string Name;
    public double Duration;
    public Dictionary<string, KfChannel> Channels = new();
    /// <summary>
    /// The NiMaterialProperty alpha that the sequence's NiAlphaController evaluators give, by the name of the object that
    /// holds the property. Playing the sequence binds each one to that object's NiAlphaController
    /// (NiMultiTargetPoseHandler::FillInfo: the object by name, its property by RTTI name, the controller by type), and
    /// NiAlphaController::Update writes the value with NiMaterialProperty::SetAlpha, in place of the nif's stored alpha.
    /// </summary>
    public Dictionary<string, Func<double, double>> MaterialAlpha = new(StringComparer.Ordinal);
    /// <summary>
    /// The texture index the sequence's NiFlipController evaluators give, by the name of the object that holds the
    /// NiTexturingProperty and the map the bound controller sets (the evaluator's Controller ID: GetCtlrID is the affected
    /// map as a number, NiFlipController.cpp:243-251; 0 base, 2 detail, 4 glow). The pose handler binds each to that
    /// object's NiFlipController with that ID (NiMultiTargetPoseHandler::AddInterpControllerInfos,
    /// NiMultiTargetPoseHandler.cpp:1056; FillInfo, :1176-1183), and NiFlipController::UpdateValue sets the map's texture to
    /// the controller's source (int)(value + 0.01), the last one past the end (NiFlipController.cpp:167-210). The sources are
    /// the nif's (<see cref="ModelMesh.FlipMaps"/>). Empty for a sequence without one, as most are.
    /// </summary>
    public Dictionary<(string Node, int Map), Func<double, double>> TextureFlip = new();
    /// <summary>Paired <c>NiPSEmitParticlesCtlr</c> evaluators in this sequence (empty for sequences without particle emission).</summary>
    public List<KfParticleEmit> ParticleEmits = new();
    /// <summary><c>NiPSForceActiveCtlr</c> evaluators in this sequence (empty for sequences without force toggles).</summary>
    public List<KfForceActive> ParticleForceActives = new();
    /// <summary><c>NiPSEmitterFloatCtlr</c> evaluators in this sequence (empty for most sequences).</summary>
    public List<KfEmitterFloat> ParticleEmitterFloats = new();
    /// <summary><c>NiTextureTransformController</c> evaluators in this sequence (empty for sequences without UV transforms).</summary>
    public List<KfTextureTransform> TextureTransforms = new();
    public List<(double time, string text)> TextKeys = new();

    /// <summary>The same sequence with <paramref name="textKeys"/> as its text keys: the channels and curves are this one's, not
    /// copied, so a kf shared read only gets other keys without changing it.</summary>
    public KfAnimation WithTextKeys(List<(double time, string text)> textKeys)
    {
        var c = (KfAnimation)MemberwiseClone();
        c.TextKeys = textKeys;
        return c;
    }

    /// <summary>
    /// The sequence as a kfm plays it on the model: only what lies under the kfm's model root (<see cref="KfmFile.Root"/>) is
    /// driven. The client makes an actor's controller manager on the node of that name
    /// (NiActorManager's CloneOnlyAnimation @0x140d81d00: GetObjectByName(GetModelRoot()); NiActorManager::ChangeNIFRoot,
    /// NiActorManager.cpp:1435), and the manager finds an evaluator's object by name in that node's branch alone
    /// (NiDefaultAVObjectPalette, NiControllerManager.cpp:1052). An evaluator that names a node outside it is bound to nothing,
    /// whatever it drives (NiMultiTargetPoseHandler::AddInterpControllerInfos looks each binding's object up the same way), and
    /// that node stays as the nif has it: the ghost stump's root is Point01, its sequences key the parent Main_Point01 at 0, and
    /// the nif holds it 73.94 up, so the stump stood sunk by that. A root the model does not have gives a manager on no object:
    /// nothing is bound (the tail 11850126_c_mtchristmas02 names Point01, which its nif has not).
    /// This sequence itself when all it drives is under the root; else a copy without the rest.
    /// </summary>
    public KfAnimation On(ModelData md, string root)
    {
        if (md == null || !md.SequenceRootLimits(root)) return this;
        int top = md.SequenceRootBone(root);
        HashSet<string> outside = null;
        void Look(string node) { if (node != null && md.OutsideSequenceRoot(node, top)) (outside ??= new(StringComparer.Ordinal)).Add(node); }
        foreach (var node in Channels.Keys) Look(node);
        foreach (var node in MaterialAlpha.Keys) Look(node);
        foreach (var (node, _) in TextureFlip.Keys) Look(node);
        foreach (var x in TextureTransforms) Look(x.Node);
        foreach (var x in ParticleEmits) Look(x.System);
        foreach (var x in ParticleForceActives) Look(x.System);
        foreach (var x in ParticleEmitterFloats) Look(x.System);
        if (outside == null) return this;
        var c = (KfAnimation)MemberwiseClone();
        c.Channels = new(Channels.Where(x => !outside.Contains(x.Key)), Channels.Comparer);
        c.MaterialAlpha = new(MaterialAlpha.Where(x => !outside.Contains(x.Key)), MaterialAlpha.Comparer);
        c.TextureFlip = new(TextureFlip.Where(x => !outside.Contains(x.Key.Node)), TextureFlip.Comparer);
        c.TextureTransforms = TextureTransforms.FindAll(x => !outside.Contains(x.Node));
        c.ParticleEmits = ParticleEmits.FindAll(x => !outside.Contains(x.System));
        c.ParticleForceActives = ParticleForceActives.FindAll(x => !outside.Contains(x.System));
        c.ParticleEmitterFloats = ParticleEmitterFloats.FindAll(x => !outside.Contains(x.System));
        return c;
    }

    /// <summary>
    /// An estimate of the managed bytes the sequence keeps: its channels' key arrays (<see cref="KfChannel.KeyBytes"/>),
    /// 160 bytes per channel for the channel object, its curve closures and its map entry, 96 per material alpha or texture
    /// flip curve (their keys are not counted, few sequences have them), and its text keys with their strings.
    /// </summary>
    public long EstimatedBytes()
    {
        long b = 0;
        foreach (var ch in Channels.Values) b += ch.KeyBytes + 160;
        b += 96L * (MaterialAlpha.Count + TextureFlip.Count + TextureTransforms.Count + ParticleEmits.Count + ParticleForceActives.Count + ParticleEmitterFloats.Count);
        for (int i = 0; i < TextKeys.Count; i++) b += 48 + 2L * (TextKeys[i].text?.Length ?? 0);
        return b;
    }

    static long Size(Keys k) => k == null ? 0 : 4L * (k.Time.Length + k.V.Length) + 8L * ((k.Fwd?.Length ?? 0) + (k.Bwd?.Length ?? 0));

    const long Invalid = 0xFFFF;
    const double FltMax = 3.0e38;

    /// <summary>
    /// The keys of one key group, flat: the times and the values (Dim per key) as the file stores them, in floats (a key is
    /// a float in the file, so nothing is lost); the quadratic or TBC tangents per key (Dim each), null for linear keys, in
    /// doubles, as TBC ones are computed.
    /// </summary>
    sealed class Keys
    {
        public float[] Time, V;
        public double[] Fwd, Bwd;
        public int Dim;
        public bool Step;   // step keys (interpolation 5): only the flip path reads them as steps, see StepAt
    }

    /// <summary>A step key group's value at t: a span holds its first key's value until the next key's time (NiStepFloatKey
    /// interpolates to key 0 below u = 1).</summary>
    static double StepAt(Keys k, double t)
    {
        var time = k.Time; int last = time.Length - 1, i = 0;
        while (i < last && t >= time[i + 1]) i++;
        return k.V[i * k.Dim];
    }

    /// <summary>The keyed value at t, written to o (key width; no allocation, the per-frame path).</summary>
    static void Lerp(Keys k, double t, Span<double> o)
    {
        var time = k.Time; var v = k.V;
        int n = k.Dim, last = time.Length - 1;
        if (t <= time[0]) { for (int d = 0; d < n; d++) o[d] = v[d]; return; }
        if (t >= time[last]) { for (int d = 0; d < n; d++) o[d] = v[last * n + d]; return; }
        for (int i = 0; i < last; i++)
        {
            double ta = time[i], tb = time[i + 1];
            if (ta <= t && t <= tb)
            {
                double span = tb - ta;
                double u = (t - ta) / (span == 0 ? 1.0 : span);
                int a = i * n, b = a + n;
                if (k.Fwd != null)
                {
                    // quadratic keys: a span uses key0's Backward and key1's Forward (stream order is in, out)
                    double h00 = 2 * u * u * u - 3 * u * u + 1, h10 = u * u * u - 2 * u * u + u;
                    double h01 = -2 * u * u * u + 3 * u * u, h11 = u * u * u - u * u;
                    for (int d = 0; d < n; d++) o[d] = h00 * v[a + d] + h10 * k.Bwd[a + d] + h01 * v[b + d] + h11 * k.Fwd[b + d];
                }
                else
                    for (int d = 0; d < n; d++) o[d] = v[a + d] * (1 - u) + v[b + d] * u;
                return;
            }
        }
        for (int d = 0; d < n; d++) o[d] = v[last * n + d];
    }

    static double Lerp1(Keys keys, double t) { Span<double> o = stackalloc double[4]; Lerp(keys, t, o); return o[0]; }

    // one Euler axis' angle at t (0 without keys); a static helper, as a local function in the curve lambda would allocate a closure per call
    static double Ang(Keys[] euler, int i, double t) => euler[i] != null ? Lerp1(euler[i], t) : 0.0;

    /// <summary>Quaternion keys, flat: the times and the w, x, y, z of each key in floats, as the file stores them (the
    /// sign flips and the w clamp of the derived values are exact in floats).</summary>
    sealed class QuatKeys
    {
        public float[] Time, Q;
        public int Count => Time.Length;
        public Quat this[int i] => new(Q[4 * i], Q[4 * i + 1], Q[4 * i + 2], Q[4 * i + 3]);
        public void Set(int i, Quat q) { Q[4 * i] = (float)q.W; Q[4 * i + 1] = (float)q.X; Q[4 * i + 2] = (float)q.Y; Q[4 * i + 3] = (float)q.Z; }
    }

    static Quat SlerpKeys(QuatKeys keys, double t)
    {
        var time = keys.Time; int last = time.Length - 1;
        if (t <= time[0]) return keys[0];
        if (t >= time[last]) return keys[last];
        for (int i = 0; i < last; i++)
        {
            double ta = time[i], tb = time[i + 1];
            if (ta <= t && t <= tb)
            {
                double span = tb - ta;
                return Quat.Slerp(keys[i], keys[i + 1], (t - ta) / (span == 0 ? 1.0 : span));
            }
        }
        return keys[last];
    }

    /// <summary>
    /// TBC (Kochanek-Bartels) quaternion keys: per key the outgoing (a) and incoming (b) squad control points, from the log
    /// differences to its neighbours weighted by tension, continuity and bias, scaled for uneven key spacing. The end keys use
    /// themselves as the missing neighbour.
    /// </summary>
    static (Quat a, Quat b)[] TbcControls(QuatKeys keys, float[] tbc)
    {
        int n = keys.Count;
        var q = new Quat[n];
        for (int i = 0; i < n; i++) q[i] = keys[i];
        for (int i = 1; i < n; i++) if (q[i - 1].Dot(q[i]) < 0) q[i] = -q[i];
        for (int i = 0; i < n; i++) keys.Set(i, q[i]);
        var o = new (Quat a, Quat b)[n];
        for (int i = 0; i < n; i++)
        {
            var qp = q[Math.Max(0, i - 1)]; var qn = q[Math.Min(n - 1, i + 1)];
            var dIn = (qp.Conjugate() * q[i]).Log();
            var dOut = (q[i].Conjugate() * qn).Log();
            double T = tbc[3 * i], B = tbc[3 * i + 1], C = tbc[3 * i + 2];
            double dtIn = i > 0 ? (double)keys.Time[i] - keys.Time[i - 1] : 0, dtOut = i + 1 < n ? (double)keys.Time[i + 1] - keys.Time[i] : 0;
            double sum = dtIn + dtOut;
            double adjOut = sum > 0 && i > 0 && i + 1 < n ? 2 * dtOut / sum : 1, adjIn = sum > 0 && i > 0 && i + 1 < n ? 2 * dtIn / sum : 1;
            var tOut = (dIn * ((1 - T) * (1 + C) * (1 + B) / 2) + dOut * ((1 - T) * (1 - C) * (1 - B) / 2)) * adjOut;
            var tIn = (dIn * ((1 - T) * (1 - C) * (1 + B) / 2) + dOut * ((1 - T) * (1 + C) * (1 - B) / 2)) * adjIn;
            o[i] = (q[i] * ((tOut + dOut * -1) * 0.5).Exp(), q[i] * ((dIn + tIn * -1) * 0.5).Exp());
        }
        return o;
    }

    /// <summary>
    /// Bezier quaternion keys (NiBezRotKey::FillDerivedVals, NiBezRotKey.cpp:82-108): each key's squad control point, used
    /// both ways, is Quaternion::Intermediate(q[i-1], q[i], q[i+1]) = q[i] * exp(-(log(q[i]^-1 q[i-1]) + log(q[i]^-1
    /// q[i+1])) / 4) (efd Quaternion.cpp), the end keys standing in for their missing neighbour. First, as for every
    /// rotation key (NiRotKey::FillDerivedVals, NiRotKey.cpp:229-253), a key is negated where it makes an obtuse angle
    /// with the one before and w is clamped to [-1, 1]. A pair of keys is then squad-interpolated
    /// (NiBezRotKey::Interpolate, :71-79), as SquadKeys does.
    /// </summary>
    static (Quat a, Quat b)[] BezControls(QuatKeys keys)
    {
        int n = keys.Count;
        var q = new Quat[n];
        for (int i = 0; i < n; i++) q[i] = keys[i];
        for (int i = 1; i < n; i++) if (q[i - 1].Dot(q[i]) < 0) q[i] = -q[i];
        for (int i = 0; i < n; i++) { q[i] = q[i] with { W = Math.Clamp(q[i].W, -1, 1) }; keys.Set(i, q[i]); }
        var o = new (Quat a, Quat b)[n];
        if (n < 2) return o;
        for (int i = 0; i < n; i++)
        {
            Quat p = q[Math.Max(0, i - 1)], c = q[i], nx = q[Math.Min(n - 1, i + 1)], inv = c.Conjugate();
            var m = c * (((inv * p).Log() + (inv * nx).Log()) * -0.25).Exp();
            o[i] = (m, m);
        }
        return o;
    }

    static Quat SquadKeys(QuatKeys keys, (Quat a, Quat b)[] c, double t)
    {
        var time = keys.Time; int last = time.Length - 1;
        if (t <= time[0]) return keys[0];
        if (t >= time[last]) return keys[last];
        for (int i = 0; i < last; i++)
        {
            double ta = time[i], tb = time[i + 1];
            if (ta <= t && t <= tb)
            {
                double span = tb - ta, u = (t - ta) / (span == 0 ? 1.0 : span);
                return Quat.Slerp(Quat.Slerp(keys[i], keys[i + 1], u), Quat.Slerp(c[i].a, c[i + 1].b, u), 2 * u * (1 - u));
            }
        }
        return keys[last];
    }

    static double[] V3(NifStruct v) => new double[] { v.Float("x"), v.Float("y"), v.Float("z") };
    static double[] Scalar(object o) => new double[] { o is float f ? f : Convert.ToDouble(o) };

    /// <summary>Keys of a KeyGroup (float or vector), or null when it has none.</summary>
    static Keys KeyGroup(NifStruct g, Func<object, double[]> conv)
    {
        if (g == null || g.IntOr("Num Keys", 0) == 0) return null;
        long it = g.Int("Interpolation");
        if (it != 1 && it != 2 && it != 3 && it != 5) throw new NotSupportedException("key interpolation " + it);
        if (g["Keys"] is KeyRows rows) return KeyGroup(rows, it);
        var src = g.Structs("Keys");
        int n = src.Length, dim = 0;
        Keys keys = null;
        var tbc = it == 3 ? new float[3 * n] : null;
        for (int i = 0; i < n; i++)
        {
            var k = src[i];
            var v = conv(k["Value"]);
            if (keys == null)
            {
                dim = v.Length;
                keys = new Keys { Dim = dim, Time = new float[n], V = new float[n * dim] };
                if (it == 2 || it == 3) { keys.Fwd = new double[n * dim]; keys.Bwd = new double[n * dim]; }
            }
            keys.Time[i] = k.Float("Time");
            for (int d = 0; d < dim; d++) keys.V[i * dim + d] = (float)v[d];
            if (it == 2) { conv(k["Forward"]).CopyTo(keys.Fwd, i * dim); conv(k["Backward"]).CopyTo(keys.Bwd, i * dim); }
            if (it == 3) { var c = k.Struct("TBC"); tbc[3 * i] = c.Float("t"); tbc[3 * i + 1] = c.Float("b"); tbc[3 * i + 2] = c.Float("c"); }
        }
        if (keys == null) return null;
        return Finish(keys, it, tbc);
    }

    /// <summary><see cref="KeyGroup(NifStruct, Func{object, double[]})"/> of keys left in the file's bytes.</summary>
    static Keys KeyGroup(KeyRows rows, long it)
    {
        int n = rows.Count, dim = (rows.Width - 1 - (it == 3 ? 3 : 0)) / (it == 2 ? 3 : 1);
        var keys = new Keys { Dim = dim, Time = new float[n], V = new float[n * dim] };
        if (it == 2 || it == 3) { keys.Fwd = new double[n * dim]; keys.Bwd = new double[n * dim]; }
        var tbc = it == 3 ? new float[3 * n] : null;
        for (int i = 0; i < n; i++)
        {
            keys.Time[i] = rows.At(i, 0);
            for (int d = 0; d < dim; d++)
            {
                keys.V[i * dim + d] = rows.At(i, 1 + d);
                if (it == 2) { keys.Fwd[i * dim + d] = rows.At(i, 1 + dim + d); keys.Bwd[i * dim + d] = rows.At(i, 1 + 2 * dim + d); }
            }
            if (it == 3) for (int k = 0; k < 3; k++) tbc[3 * i + k] = rows.At(i, 1 + dim + k);
        }
        return Finish(keys, it, tbc);
    }

    /// <summary>A read key group's last step, on either reader: step keys marked, TBC keys turned into tangents.</summary>
    static Keys Finish(Keys keys, long it, float[] tbc)
    {
        keys.Step = it == 5;
        if (it == 3) TbcTangents(keys, tbc);
        return keys;
    }

    /// <summary>TBC (Kochanek-Bartels) keys as Hermite tangents per span, in the quadratic key slots (Bwd out, Fwd in).</summary>
    static void TbcTangents(Keys keys, float[] tbc)
    {
        var time = keys.Time; var v = keys.V;
        int n = time.Length, dim = keys.Dim;
        for (int i = 0; i < n; i++)
        {
            int p = Math.Max(0, i - 1) * dim, c = i * dim, nx = Math.Min(n - 1, i + 1) * dim;
            double T = tbc[3 * i], B = tbc[3 * i + 1], C = tbc[3 * i + 2];
            double dtIn = i > 0 ? (double)time[i] - time[i - 1] : 0, dtOut = i + 1 < n ? (double)time[i + 1] - time[i] : 0;
            bool inner = i > 0 && i + 1 < n && dtIn + dtOut > 0;
            double adjOut = inner ? 2 * dtOut / (dtIn + dtOut) : 1, adjIn = inner ? 2 * dtIn / (dtIn + dtOut) : 1;
            for (int d = 0; d < dim; d++)
            {
                double dIn = (double)v[c + d] - v[p + d], dOut = (double)v[nx + d] - v[c + d];
                keys.Bwd[c + d] = ((1 - T) * (1 + C) * (1 + B) / 2 * dIn + (1 - T) * (1 - C) * (1 - B) / 2 * dOut) * adjOut;
                keys.Fwd[c + d] = ((1 - T) * (1 - C) * (1 + B) / 2 * dIn + (1 - T) * (1 + C) * (1 - B) / 2 * dOut) * adjIn;
            }
        }
    }

    static double[] VecConv(object o) => V3((NifStruct)o);

    /// <summary>Open uniform cubic B-spline with nq control points (rows of cps, dim wide), t in [0,1].</summary>
    static void BSpline(double[] cps, int nq, double t01, int dim, Span<double> o)
    {
        const int deg = 3;
        int qmd = nq - deg;
        t01 = Math.Clamp(t01, 0.0, 1.0);
        double T; int imin;
        if (t01 >= 1.0) { T = qmd; imin = nq - 1 - deg; }
        else { T = qmd * t01; imin = (int)T; }
        int imax = imin + deg;
        Span<double> knot = stackalloc double[2 * deg];
        for (int i1 = imax + 1 - deg, j = 0; i1 < imax + 1 + deg; i1++, j++)
            knot[j] = i1 <= deg ? 0.0 : (i1 >= nq ? qmd : i1 - deg);
        Span<double> val = stackalloc double[deg + 1];
        val[deg] = 1.0;
        for (int row = deg - 1; row >= 0; row--)
        {
            int k0 = deg, k1 = row;
            double inv = 1.0 / (knot[k0] - knot[k1]);
            double c1 = (knot[k0] - T) * inv;
            val[row] = c1 * val[row + 1];
            for (int col = row + 1; col < deg; col++)
            {
                double c0 = (T - knot[k1]) * inv;
                val[col] *= c0;
                k0++; k1++;
                inv = 1.0 / (knot[k0] - knot[k1]);
                c1 = (knot[k0] - T) * inv;
                val[col] += c1 * val[col + 1];
            }
            double c0b = (T - knot[k1]) * inv;
            val[deg] *= c0b;
        }
        o[..dim].Clear();
        for (int k = 0; k <= deg; k++)
            for (int d = 0; d < dim; d++) o[d] += val[k] * cps[(imin + k) * dim + d];
    }

    /// <summary>A compact B-spline channel's control points: <paramref name="n"/> shorts from <paramref name="handle"/>, as
    /// offset + half range * value / SHRT_MAX.</summary>
    static double[] CompCps(long[] raw, long handle, int n, double off, double half)
    {
        var cps = new double[n];
        for (int i = 0; i < cps.Length; i++) cps[i] = off + half * raw[handle + i] / 32767.0;
        return cps;
    }

    static double[] FloatCps(float[] raw, long handle, int n)
    {
        var cps = new double[n];
        for (int i = 0; i < cps.Length; i++) cps[i] = raw[handle + i];
        return cps;
    }

    static Quat QuatOf(NifStruct q) => new(q.Float("w"), q.Float("x"), q.Float("y"), q.Float("z"));

    /// <summary>An NiQuatTransform's floats: the constant pose a channel without keys (or without a B-spline handle) keeps.</summary>
    readonly struct Pose
    {
        public readonly float Tx, Ty, Tz, Rw, Rx, Ry, Rz, S;
        public Pose(float tx, float ty, float tz, float rw, float rx, float ry, float rz, float s) { Tx = tx; Ty = ty; Tz = tz; Rw = rw; Rx = rx; Ry = ry; Rz = rz; S = s; }
        public static Pose Of(NifStruct v)
        {
            NifStruct t = v.Struct("Translation"), r = v.Struct("Rotation");
            return new(t.Float("x"), t.Float("y"), t.Float("z"), r.Float("w"), r.Float("x"), r.Float("y"), r.Float("z"), v.Float("Scale"));
        }
    }

    /// <summary>An NiTransformData's keys as either reader reads them: translation and scale key groups, quaternion keys
    /// (with the rotation type and, for TBC keys, their tension, continuity and bias) or three Euler key groups.</summary>
    struct TransformKeys
    {
        public Keys T, S;
        public QuatKeys R;
        public long Rt;
        public float[] RTbc;
        public Keys[] Euler;
    }

    /// <summary>Quaternion keys, with their tension, bias and continuity when they are TBC keys.</summary>
    static (QuatKeys, float[]) RotationKeys(NifStruct[] qk, long rt)
    {
        var keys = new QuatKeys { Time = new float[qk.Length], Q = new float[4 * qk.Length] };
        var tbc = rt == 3 ? new float[3 * qk.Length] : null;
        for (int i = 0; i < qk.Length; i++)
        {
            keys.Time[i] = qk[i].Float("Time"); keys.Set(i, QuatOf(qk[i].Struct("Value")));
            if (tbc != null) { var c = qk[i].Struct("TBC"); tbc[3 * i] = c.Float("t"); tbc[3 * i + 1] = c.Float("b"); tbc[3 * i + 2] = c.Float("c"); }
        }
        return (keys, tbc);
    }

    /// <summary><see cref="RotationKeys(NifStruct[], long)"/> of keys left in the file's bytes.</summary>
    static (QuatKeys, float[]) RotationKeys(KeyRows rows, long rt)
    {
        int n = rows.Count;
        var keys = new QuatKeys { Time = new float[n], Q = new float[4 * n] };
        var tbc = rt == 3 ? new float[3 * n] : null;
        for (int i = 0; i < n; i++)
        {
            keys.Time[i] = rows.At(i, 0);
            for (int k = 0; k < 4; k++) keys.Q[4 * i + k] = rows.At(i, 1 + k);
            if (tbc != null) for (int k = 0; k < 3; k++) tbc[3 * i + k] = rows.At(i, 5 + k);
        }
        return (keys, tbc);
    }

    /// <summary>A keyed transform channel (NiTransformData keys, or the constant pose value when a channel has no keys).</summary>
    static void KeyedChannel(List<NifStruct> B, NifStruct v, long di, KfChannel ch, bool tOn, bool rOn, bool sOn)
    {
        var data = di >= 0 ? B[(int)di] : null;
        var d = new TransformKeys();
        if (data != null)
        {
            if (data.IntOr("Num Rotation Keys", 0) != 0)
            {
                long rt = data.Int("Rotation Type");
                if (rt == 4)
                    d.Euler = data.Structs("XYZ Rotations").Select(g => KeyGroup(g, Scalar)).ToArray();
                else
                {
                    if (rt < 1 || rt > 5) throw new NotSupportedException("rotation key type " + rt);
                    (d.R, d.RTbc) = data["Quaternion Keys"] is KeyRows rows ? RotationKeys(rows, rt) : RotationKeys(data.Structs("Quaternion Keys"), rt);
                    d.Rt = rt;
                }
            }
            d.T = KeyGroup(data.TryGetValue("Translations", out var tg) ? tg as NifStruct : null, VecConv);
            d.S = KeyGroup(data.TryGetValue("Scales", out var sg) ? sg as NifStruct : null, Scalar);
        }
        KeyedChannel(d, Pose.Of(v), ch, tOn, rOn, sOn);
    }

    /// <summary>The curves of a keyed transform channel, on either reader.</summary>
    static void KeyedChannel(in TransformKeys d, in Pose v, KfChannel ch, bool tOn, bool rOn, bool sOn)
    {
        Keys keysT = d.T, keysS = d.S;
        QuatKeys keysR = d.R;
        Keys[] euler = d.Euler;
        (Quat a, Quat b)[] tbcR = null;
        if (keysR != null)
        {
            if (d.Rt == 3) tbcR = TbcControls(keysR, d.RTbc);
            else if (d.Rt == 2) tbcR = BezControls(keysR);
        }
        ch.KeyBytes += Size(keysT) + Size(keysS) + (keysR != null ? 4L * (keysR.Time.Length + keysR.Q.Length) : 0) + 64L * (tbcR?.Length ?? 0);
        if (euler != null) foreach (var k in euler) ch.KeyBytes += Size(k);
        if (tOn)
        {
            if (keysT != null) ch.T = t => { Span<double> a = stackalloc double[4]; Lerp(keysT, t, a); return new Vec3(a[0], a[1], a[2]); };
            else if (Math.Abs((double)v.Tx) < FltMax) { var cv = new Vec3(v.Tx, v.Ty, v.Tz); ch.T = _ => cv; }
        }
        if (rOn)
        {
            if (euler != null)
                ch.R = t =>
                {
                    // Gamebryo XYZ Euler keys: q = qZ * qY * qX
                    return Quat.FromAxis(2, Ang(euler, 2, t)) * Quat.FromAxis(1, Ang(euler, 1, t)) * Quat.FromAxis(0, Ang(euler, 0, t));
                };
            else if (keysR != null && tbcR != null) ch.R = t => SquadKeys(keysR, tbcR, t);
            else if (keysR != null) ch.R = t => SlerpKeys(keysR, t);
            else
            {
                double w = v.Rw;
                if (w < FltMax && w > -FltMax) { var q = new Quat(v.Rw, v.Rx, v.Ry, v.Rz); ch.R = _ => q; }
            }
        }
        if (sOn)
        {
            if (keysS != null) ch.S = t => Lerp1(keysS, t);
            else
            {
                double s = v.S;
                if (Math.Abs(s) < FltMax) ch.S = _ => s;
            }
        }
    }

    /// <summary>The curves of a B-spline transform channel, on either reader: each part's control points (null for an
    /// invalid handle, which keeps the constant pose value) over [t0, t1].</summary>
    static void BSplineChannel(KfChannel ch, int nq, double t0, double t1, in Pose x, bool tOn, bool rOn, bool sOn, double[] cpT, double[] cpR, double[] cpS)
    {
        double span = t1 - t0 == 0 ? 1.0 : t1 - t0;
        if (tOn)
        {
            if (cpT != null) { var cp = cpT; ch.KeyBytes += 8L * cp.Length; ch.T = t => { Span<double> a = stackalloc double[3]; BSpline(cp, nq, (t - t0) / span, 3, a); return new Vec3(a[0], a[1], a[2]); }; }
            else if (Math.Abs((double)x.Tx) < FltMax) { var cv = new Vec3(x.Tx, x.Ty, x.Tz); ch.T = _ => cv; }
        }
        if (rOn)
        {
            if (cpR != null) { var cp = cpR; ch.KeyBytes += 8L * cp.Length; ch.R = t => { Span<double> a = stackalloc double[4]; BSpline(cp, nq, (t - t0) / span, 4, a); return new Quat(a[0], a[1], a[2], a[3]).Normalized(); }; }
            else if (Math.Abs((double)x.Rw) < FltMax) { var q = new Quat(x.Rw, x.Rx, x.Ry, x.Rz); ch.R = _ => q; }
        }
        if (sOn)
        {
            if (cpS != null) { var cp = cpS; ch.KeyBytes += 8L * cp.Length; ch.S = t => { Span<double> a = stackalloc double[1]; BSpline(cp, nq, (t - t0) / span, 1, a); return a[0]; }; }
            else
            {
                double s = x.S;
                if (Math.Abs(s) < FltMax) ch.S = _ => s;
            }
        }
    }

    /// <summary>The transform channel of an evaluator or interpolator block (NiTransformEvaluator / NiTransformInterpolator / the B-spline ones); null for other types.</summary>
    public static KfChannel ChannelOf(NifFile kf, NifStruct e)
    {
        var B = kf.Blocks;
        var ct = e.TryGetValue("Channel Types", out _) ? e.Ints("Channel Types") : new long[] { 1, 1, 1 };
        var ch = new KfChannel();
        if (e.Type == "NiTransformEvaluator" || e.Type == "NiTransformInterpolator")
        {
            var v = e.TryGetValue("Value", out var vv) ? (NifStruct)vv : e.Struct("Transform");
            KeyedChannel(B, v, e.Int("Data"), ch, ct[0] != 0, ct[1] != 0, ct[2] != 0);
        }
        else if (e.Type is "NiBSplineCompTransformEvaluator" or "NiBSplineTransformEvaluator")
        {
            bool comp = e.Type == "NiBSplineCompTransformEvaluator";
            long di = e.Int("Data"), bi = e.Int("Basis Data");
            var data = di >= 0 ? B[(int)di] : null;
            int nq = bi >= 0 ? (int)B[(int)bi].Int("Num Control Points") : 0;
            double[] Mk(bool on, string handleKey, int dim, string offKey, string halfKey)
            {
                long handle;
                if (!on || (handle = e.Int(handleKey)) == Invalid) return null;
                return comp ? CompCps(data.Ints("Compact Control Points"), handle, nq * dim, e.Float(offKey), e.Float(halfKey))
                    : FloatCps(data.Floats("Float Control Points"), handle, nq * dim);
            }
            var cpT = Mk(ct[0] != 0, "Translation Handle", 3, "Translation Offset", "Translation Half Range");
            var cpR = Mk(ct[1] != 0, "Rotation Handle", 4, "Rotation Offset", "Rotation Half Range");
            var cpS = Mk(ct[2] != 0, "Scale Handle", 1, "Scale Offset", "Scale Half Range");
            BSplineChannel(ch, nq, e.Float("Start Time"), e.Float("End Time"), Pose.Of(e.Struct("Transform")), ct[0] != 0, ct[1] != 0, ct[2] != 0, cpT, cpR, cpS);
        }
        else if (e.Type == "NiPathInterpolator")
        {
            var path = PathCurve.Of(B, e);
            if (path == null) return null;
            ch.T = path.Position;
            if (path.Follow) ch.R = path.Rotation;
            ch.KeyBytes = path.Bytes;
        }
        else return null;
        return ch.T != null || ch.R != null || ch.S != null ? ch : null;
    }

    /// <summary>
    /// An NiPathInterpolator (Gamebryo NiPathInterpolator.cpp): a node moved along a curve through its NiPosData keys, at the
    /// fraction of the curve its NiFloatData percent keys give at the controller's time, and turned to face along it when
    /// FOLLOW is set (field butterflies, he_obj_butterfly_a01_ani.nif). Update (:315-366): percent = the percent keys at t;
    /// GetLoc (:445-523) the span and its parameter (by arc length with CONSTVELOCITY, GetPercentLoc :375-442, else by the path
    /// keys' own times); the position is the span's key interpolation there (GenPathInterp :525-540) and the rotation its
    /// reference frame (CalcRefFrame :542-707). The span lengths are summed once, as LinkObject does (:930-956).
    /// </summary>
    sealed class PathCurve
    {
        // NiPathInterpolator.h:134-142
        const int OpenCurve = 0x2, AllowFlip = 0x4, Bank = 0x8, ConstVelocity = 0x10, FollowFlag = 0x20, Flip = 0x40;
        // PathLength's 5-point Gauss-Legendre roots mapped to [0,1] and half weights (NiPathInterpolator.cpp:728-760)
        static readonly double[] Root = { 0.046910077, 0.230765345, 0.5, 0.769234655, 0.953089922 };
        static readonly double[] Coeff = { 0.118463442, 0.239314335, 0.284444444, 0.239314335, 0.118463442 };

        Keys path, pct;
        int flags, followAxis, bankDir;
        double maxBank, smoothing, maxCurvature, total;
        double[] partial;
        public bool Follow => (flags & FollowFlag) != 0;
        public long Bytes => Size(path) + Size(pct) + 8L * partial.Length;

        public static PathCurve Of(List<NifStruct> B, NifStruct e)
        {
            long pd = e.IntOr("Path Data", -1), cd = e.IntOr("Percent Data", -1);
            if (pd < 0 || cd < 0) return null;
            var path = KeyGroup(B[(int)pd].Struct("Data"), VecConv);
            var pct = KeyGroup(B[(int)cd].Struct("Data"), Scalar);
            // Update returns false without either key array; GetPercentLoc and GetLoc need two path keys (asserts)
            if (path == null || pct == null || path.Time.Length < 2 || path.Step) return null;
            var c = new PathCurve
            {
                path = path, pct = pct, flags = (int)e.IntOr("Flags", 0), followAxis = (int)e.IntOr("Follow Axis", 0),
                bankDir = (int)e.IntOr("Bank Dir", 1), maxBank = e.Float("Max Bank Angle"), smoothing = e.Float("Smoothing"),
            };
            int n = path.Time.Length;
            // GetTotalPathLength (:274-301): the arc length of every span, summed
            c.partial = new double[n];
            for (int i = 0; i + 1 < n; i++) c.partial[i + 1] = c.partial[i] + c.Length(i, 1);
            c.total = c.partial[n - 1];
            // the curve's largest pseudo-curvature, sampled 20 times per span (NiBezPosKey/NiTCBPosKey::ComputeMaxCurvature,
            // ms_iSampleSize NiPosKey.cpp:24); 0 for linear keys (NiLinPosKey.cpp:38-42)
            if (path.Fwd != null)
                for (int i = 0; i + 1 < n; i++)
                    for (int j = 0; j <= 20; j++)
                    {
                        double u = j / 20.0;
                        var d1 = c.D1(i, u); var d2 = c.D2(i, u);
                        double l2 = Dot(d1, d1);
                        if (l2 > 0) c.maxCurvature = Math.Max(c.maxCurvature, Len(Cross(d1, d2)) / l2);
                    }
            return c;
        }

        public Vec3 Position(double t) { var (i, u) = Loc(t); return Pos(i, u); }

        public Quat Rotation(double t) { var (i, u) = Loc(t); return RefFrame(i, u); }

        /// <summary>The span (key i to i + 1) and its parameter at controller time t (Update :346-351, GetLoc).</summary>
        (int i, double u) Loc(double t)
        {
            double p = Lerp1(pct, t);
            int n = path.Time.Length;
            if ((flags & ConstVelocity) == 0)
            {
                // the percent read as a time on the path keys, clamped to them
                var time = path.Time;
                if (p <= time[0]) return (0, 0);
                if (p >= time[n - 1]) return (n - 2, 1);
                int k = 0;
                while (k < n - 2 && p >= time[k + 1]) k++;
                double span = time[k + 1] - time[k];
                return (k, span > 0 ? (p - time[k]) / span : 0);
            }
            // GetPercentLoc: 0 and 1 are the curve's ends, other values outside [0, 1] wrap
            if (p == 0) return (0, 0);
            if (p < 0) p = p % 1.0 + 1.0;
            if (p == 1) return (n - 2, 1);
            if (p > 1) p %= 1.0;
            double length = p * total, dist = 0, u = 0;
            int i0 = n - 2;
            for (int i = 0; i + 1 < n; i++)
                if (length <= partial[i + 1])
                {
                    i0 = i;
                    dist = length - partial[i];
                    double seg = partial[i + 1] - partial[i];
                    u = seg > 0 ? dist / seg : 0;
                    break;
                }
            // Newton's method on the span's arc length (:420-437)
            for (int it = 0; it < 32; it++)
            {
                double diff = Length(i0, u) - dist;
                if (Math.Abs(diff) <= 1e-4) break;
                double speed = Len(D1(i0, u));
                if (speed == 0) break;
                u -= diff / speed;
            }
            return (i0, u);
        }

        /// <summary>The arc length of span i from 0 to u (PathLength :728-760).</summary>
        double Length(int i, double u)
        {
            double r = 0;
            for (int k = 0; k < Root.Length; k++) r += Coeff[k] * Len(D1(i, u * Root[k]));
            return r * u;
        }

        // A span of linear keys is the line between them (NiLinPosKey.cpp:69-97); one of quadratic or TCB keys is the cubic
        // P0 + (T0 + (A + B u) u) u with key0's out and key1's in tangent, A = 3(P1 - P0) - (T1 + 2 T0),
        // B = T0 + T1 - 2(P1 - P0) (NiBezPosKey.cpp Interpolate, InterpolateD1/D2, FillDerivedVals; NiTCBPosKey alike).
        Vec3 P(int i) => new(path.V[3 * i], path.V[3 * i + 1], path.V[3 * i + 2]);
        Vec3 Out(int i) => new(path.Bwd[3 * i], path.Bwd[3 * i + 1], path.Bwd[3 * i + 2]);
        Vec3 In(int i) => new(path.Fwd[3 * i], path.Fwd[3 * i + 1], path.Fwd[3 * i + 2]);

        (Vec3 a, Vec3 b) Coefs(int i)
        {
            Vec3 d = P(i + 1) - P(i), t0 = Out(i), t1 = In(i + 1);
            return (d * 3 - (t1 + t0 * 2), t0 + t1 - d * 2);
        }

        Vec3 Pos(int i, double u)
        {
            if (path.Fwd == null) return P(i) + (P(i + 1) - P(i)) * u;
            var (a, b) = Coefs(i);
            return P(i) + (Out(i) + (a + b * u) * u) * u;
        }

        Vec3 D1(int i, double u)
        {
            if (path.Fwd == null) return P(i + 1) - P(i);
            var (a, b) = Coefs(i);
            return Out(i) + (a * 2 + b * (3 * u)) * u;
        }

        Vec3 D2(int i, double u)
        {
            if (path.Fwd == null) return new Vec3(0, 0, 0);
            var (a, b) = Coefs(i);
            return a * 2 + b * (6 * u);
        }

        /// <summary>The span's unit tangent, normal and binormal at u, and its pseudo-curvature (NiPosKey::CoordinateFrame,
        /// NiPosKey.cpp:216-265).</summary>
        (Vec3 t, Vec3 n, Vec3 b, double k) Frame(int i, double u)
        {
            Vec3 d1 = D1(i, u), d2 = D2(i, u), normal;
            double l2 = Dot(d1, d1), inv = 1 / Math.Sqrt(l2);
            var tangent = d1 * inv;
            double k = Len(Cross(d1, d2)) * inv * inv;
            if (Math.Abs(k) > 1e-6) normal = d2 * l2 - d1 * Dot(d1, d2);
            else
            {
                k = 0;
                normal = Math.Abs(tangent.X) > 1e-6 || Math.Abs(tangent.Y) > 1e-6 ? new Vec3(tangent.Y, -tangent.X, 0) : new Vec3(0, -tangent.Z, tangent.Y);
            }
            normal = Unit(normal);
            return (tangent, normal, Cross(tangent, normal), k);
        }

        /// <summary>CalcRefFrame (:542-707): the node's rotation, its columns the direction, up and right.</summary>
        Quat RefFrame(int i1, double u)
        {
            int n = path.Time.Length, i2 = i1 + 1;
            Vec3 c0, c1, c2, tangent;
            double k;
            if ((flags & AllowFlip) != 0)
            {
                (tangent, var normal, var binormal, k) = Frame(i1, u);
                // near a key the normal blends with the next (or previous) span's, so it does not jump there
                if (smoothing != 0)
                {
                    if (u >= 1 - smoothing)
                    {
                        int i2a = (flags & OpenCurve) == 0 && i2 == n - 1 ? 0 : i2;
                        if (i2a < n - 1)
                        {
                            double a0 = (1 - u + smoothing) / (2 * smoothing), a1 = 1 - a0;
                            var f0 = Frame(i1, 1 - smoothing); var f1 = Frame(i2a, smoothing);
                            normal = Unit(f0.n * a0 + f1.n * a1);
                            k = a0 * f0.k + a1 * f1.k;
                            binormal = Cross(tangent, normal);
                        }
                    }
                    else if (u <= smoothing)
                    {
                        int i1a = (flags & OpenCurve) == 0 && i1 == 0 ? n - 1 : i1;
                        if (i1a >= 1)
                        {
                            double a1 = (smoothing - u) / (2 * smoothing), a0 = 1 - a1;
                            var f0 = Frame(i1, smoothing); var f1 = Frame(i1a - 1, 1 - smoothing);
                            normal = Unit(f0.n * a0 + f1.n * a1);
                            k = a0 * f0.k + a1 * f1.k;
                            binormal = Cross(tangent, normal);
                        }
                    }
                }
                (c0, c1, c2) = (tangent, normal * -1, binormal * -1);
            }
            else
            {
                (tangent, _, _, k) = Frame(i1, u);
                var up = Unit(Cross(new Vec3(0, 0, 1), tangent));   // NiPoint3::UNIT_Z.UnitCross(kTangent)
                (c0, c1, c2) = (tangent, up, Cross(tangent, up));
            }
            if ((flags & Flip) != 0) (c0, c1) = (c0 * -1, c1 * -1);
            if (followAxis == 1) (c0, c1) = (c1 * -1, c0);
            else if (followAxis == 2) (c0, c2) = (c2 * -1, c0);
            // the matrix with those columns, row-major (Quat.FromMatrix is efd::Quaternion::FromRotation, Shoemake)
            Span<double> m = stackalloc double[9];      // per sample, so no array
            (m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]) = (c0.X, c1.X, c2.X, c0.Y, c1.Y, c2.Y, c0.Z, c1.Z, c2.Z);
            var q = Quat.FromMatrix(m);
            if ((flags & Bank) != 0)
            {
                double amt = bankDir * maxBank;
                if (k < maxCurvature) amt *= 4 / Math.PI * Math.Atan(k / maxCurvature);
                // kBankMat.MakeRotation(amt, tangent) (Matrix3_Win32.cpp:127-152) turns by -amt about the tangent; kTm = bank * kTm
                double h = -amt / 2, s = Math.Sin(h);
                q = new Quat(Math.Cos(h), tangent.X * s, tangent.Y * s, tangent.Z * s) * q;
            }
            return q;
        }

        static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        static double Len(Vec3 a) => Math.Sqrt(Dot(a, a));
        static Vec3 Unit(Vec3 a) { double l = Len(a); return l > 0 ? a * (1 / l) : a; }
    }

    /// <summary>
    /// The value of a float evaluator that drives an NiMaterialProperty's NiAlphaController (keyed, constant or B-spline);
    /// null for any other evaluator, or for one without a valid value (no keys and FLT_MAX / -FLT_MAX), which does not update.
    /// </summary>
    public static Func<double, double> MaterialAlphaOf(NifFile kf, NifStruct e)
        => kf.StrField(e, "Property Type") == "NiMaterialProperty" && kf.StrField(e, "Controller Type") == "NiAlphaController" ? FloatOf(kf, e) : null;

    /// <summary>
    /// The map an NiFlipController evaluator on an NiTexturingProperty drives (its Controller ID as a number) and its
    /// value, the texture index (keyed, step keys held to the next key, constant or B-spline); null for any other evaluator,
    /// one whose ID is no number, or one without a valid value.
    /// </summary>
    public static (int Map, Func<double, double> Index)? TextureFlipOf(NifFile kf, NifStruct e)
    {
        if (kf.StrField(e, "Property Type") != "NiTexturingProperty" || kf.StrField(e, "Controller Type") != "NiFlipController") return null;
        if (!int.TryParse(kf.StrField(e, "Controller ID"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int map)) return null;
        return FloatOf(kf, e, step: true) is { } f ? (map, f) : null;
    }

    /// <summary>
    /// Parses an <c>NiTextureTransformController</c> evaluator's Controller ID (<c>NiTextureTransformController::GetCtlrID</c>,
    /// NiTextureTransformController.cpp:233-263): <c>"{shaderMap}-{mapIndex}-{TT_*}"</c>.
    /// </summary>
    public static bool ParseTextureTransformId(string ctlrId, out bool shaderMap, out int mapIndex, out int operation)
    {
        shaderMap = false; mapIndex = 0; operation = 0;
        if (string.IsNullOrEmpty(ctlrId)) return false;
        int d1 = ctlrId.IndexOf('-');
        if (d1 <= 0) return false;
        int d2 = ctlrId.IndexOf('-', d1 + 1);
        if (d2 <= d1 + 1) return false;
        if (!int.TryParse(ctlrId.AsSpan(0, d1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int sm)) return false;
        if (!int.TryParse(ctlrId.AsSpan(d1 + 1, d2 - d1 - 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out mapIndex)) return false;
        var opStr = ctlrId.AsSpan(d2 + 1);
        if (opStr.Equals("TT_TRANSLATE_U", StringComparison.Ordinal)) operation = 0;
        else if (opStr.Equals("TT_TRANSLATE_V", StringComparison.Ordinal)) operation = 1;
        else if (opStr.Equals("TT_ROTATE", StringComparison.Ordinal)) operation = 2;
        else if (opStr.Equals("TT_SCALE_U", StringComparison.Ordinal)) operation = 3;
        else if (opStr.Equals("TT_SCALE_V", StringComparison.Ordinal)) operation = 4;
        else return false;
        shaderMap = sm != 0;
        return true;
    }

    /// <summary>The <see cref="BoolTrack"/> of an <c>NiBoolEvaluator</c>, <c>NiBoolTimelineEvaluator</c> or
    /// <c>NiConstBoolEvaluator</c>; null for any other block or one without a valid value.</summary>
    public static BoolTrack BoolOf(NifFile kf, NifStruct e)
    {
        if (e.Type == "NiConstBoolEvaluator")
        {
            double v = e.Float("Value");
            if (Math.Abs(v) >= FltMax) return null;
            return new BoolTrack { Pose = v >= 0.5 };
        }
        if (e.Type is not ("NiBoolEvaluator" or "NiBoolTimelineEvaluator")) return null;
        long di = e.IntOr("Data", -1);
        if (di < 0 || di >= kf.Blocks.Count) return null;
        if (!kf.Blocks[(int)di].TryGetValue("Data", out var g) || g is not NifStruct grp || grp.IntOr("Num Keys", 0) == 0) return null;
        var src = grp.Structs("Keys");
        // NiBoolEvaluator::SetEvalChannelTypes (NiBoolEvaluator.cpp:370-373): a 1-key evaluator sets EVALPOSEDFLAG
        if (src.Length == 1) return new BoolTrack { Pose = Convert.ToInt64(src[0]["Value"]) != 0 };
        var times = new double[src.Length];
        var vals = new bool[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            times[i] = src[i].Float("Time");
            vals[i] = Convert.ToInt64(src[i]["Value"]) != 0;
        }
        return new BoolTrack { Times = times, Values = vals, KeyType = (int)grp.IntOr("Interpolation", 0) };
    }

    /// <summary>The value of a float evaluator (keyed, constant or B-spline); null for any other, or for one without a valid
    /// value (no keys and FLT_MAX / -FLT_MAX), which does not update. With <paramref name="step"/> step keys hold their value
    /// to the next key (the flip index); without, they are read as linear, as the transform and alpha paths always have.</summary>
    static Func<double, double> FloatOf(NifFile kf, NifStruct e, bool step = false)
        => FloatOf(kf, e, step, out _, out _, out _, out _);

    static Func<double, double> FloatOf(NifFile kf, NifStruct e, bool step, out bool constant, out bool posed, out double beginTime, out double endTime)
    {
        constant = false; posed = false; beginTime = 0; endTime = 0;
        var B = kf.Blocks;
        switch (e.Type)
        {
            case "NiConstFloatEvaluator":
                constant = true; posed = true;
                return ConstFloat(e.Float("Value"));
            case "NiFloatEvaluator":
            {
                long di = e.IntOr("Data", -1);
                var keys = di >= 0 ? KeyGroup(B[(int)di].Struct("Data"), Scalar) : null;
                if (keys == null) return null;
                beginTime = keys.Time[0]; endTime = keys.Time[^1];
                constant = IsConstant(keys);
                // NiFloatEvaluator::SetEvalChannelTypes (NiFloatEvaluator.cpp:378-381): 1 key sets EVALPOSEDFLAG
                posed = keys.Time.Length == 1;
                return KeyedFloat(keys, step);
            }
            case "NiBSplineFloatEvaluator" or "NiBSplineCompFloatEvaluator":
            {
                long h = e.Int("Handle"), di = e.Int("Data"), bi = e.Int("Basis Data");
                if (h == Invalid || di < 0 || bi < 0) return null;
                int nq = (int)B[(int)bi].Int("Num Control Points");
                var cp = e.Type == "NiBSplineCompFloatEvaluator"
                    ? CompCps(B[(int)di].Ints("Compact Control Points"), h, nq, e.Float("Offset"), e.Float("Half Range"))
                    : FloatCps(B[(int)di].Floats("Float Control Points"), h, nq);
                beginTime = e.Float("Start Time"); endTime = e.Float("End Time");
                return BSplineFloat(cp, nq, beginTime, endTime);
            }
            default: return null;
        }
    }

    static bool IsConstant(Keys k)
    {
        if (k == null || k.Time.Length <= 1) return true;
        float v0 = k.V[0];
        for (int i = 1; i < k.V.Length; i++) if (k.V[i] != v0) return false;
        if (k.Fwd != null)
            for (int i = 0; i < k.Fwd.Length; i++) if (k.Fwd[i] != 0 || k.Bwd[i] != 0) return false;
        return true;
    }

    static KfParticleEmit EmitEntry(KfAnimation anim, string sys, string emitter)
    {
        for (int i = 0; i < anim.ParticleEmits.Count; i++)
            if (anim.ParticleEmits[i].System == sys && anim.ParticleEmits[i].Emitter == emitter) return anim.ParticleEmits[i];
        var pe = new KfParticleEmit { System = sys, Emitter = emitter };
        anim.ParticleEmits.Add(pe);
        return pe;
    }

    // the float curves, on either reader
    static Func<double, double> ConstFloat(double v) => Math.Abs(v) < FltMax ? _ => v : null;

    static Func<double, double> KeyedFloat(Keys keys, bool step)
    {
        if (keys == null) return null;
        return step && keys.Step ? t => StepAt(keys, t) : t => Lerp1(keys, t);
    }

    static Func<double, double> BSplineFloat(double[] cp, int nq, double t0, double t1)
    {
        double span = t1 - t0 == 0 ? 1.0 : t1 - t0;
        return t => { Span<double> a = stackalloc double[1]; BSpline(cp, nq, (t - t0) / span, 1, a); return a[0]; };
    }

    /// <summary>
    /// Reads one NiSequenceData from <paramref name="kf"/>. When <paramref name="sequenceName"/> is given (the KFM
    /// sequence's name), picks the sequence of that name as NiActorManager::AddSequenceData (NiActorManager.cpp:293-329) /
    /// NiSequenceData::CreateSequenceDataFromFile (NiSequenceData.cpp:99-112) does (exact match first, then case-insensitive,
    /// falling back to the first sequence when absent or unmatched).
    /// </summary>
    public static KfAnimation Load(NifFile kf, string sequenceName = null)
    {
        var B = kf.Blocks;
        var seq = (!string.IsNullOrEmpty(sequenceName)
            ? B.FirstOrDefault(b => b.Type == "NiSequenceData" && string.Equals(kf.StrField(b, "Name"), sequenceName, StringComparison.Ordinal))
              ?? B.FirstOrDefault(b => b.Type == "NiSequenceData" && string.Equals(kf.StrField(b, "Name"), sequenceName, StringComparison.OrdinalIgnoreCase))
            : null) ?? B.First(b => b.Type == "NiSequenceData");
        var anim = new KfAnimation { Name = kf.StrField(seq, "Name"), Duration = seq.Float("Duration"), Cycle = (int)seq.IntOr("Cycle Type", 0) };
        foreach (var ei in seq.Ints("Evaluators"))
        {
            if (ei < 0) continue;
            var e = B[(int)ei];
            var node = kf.StrField(e, "Node Name");
            var ch = ChannelOf(kf, e);
            if (ch != null) anim.Channels[node] = ch;
            else if (MaterialAlphaOf(kf, e) is { } alpha) anim.MaterialAlpha[node] = alpha;
            else if (TextureFlipOf(kf, e) is { } flip) anim.TextureFlip[(node, flip.Map)] = flip.Index;
            else ReadExtraEvaluator(kf, e, node, anim);
        }
        long tki = seq.Int("Text Keys");
        if (tki >= 0)
            foreach (var k in B[(int)tki].Structs("Text Keys"))
                anim.TextKeys.Add((k.Float("Time"), kf.StrField(k, "Value")));
        return anim;
    }

    static void ReadExtraEvaluator(NifFile kf, NifStruct e, string node, KfAnimation anim)
    {
        if (string.IsNullOrEmpty(node)) return;
        var ct = kf.StrField(e, "Controller Type");
        if (string.IsNullOrEmpty(ct)) return;
        if (ct == "NiTextureTransformController" && kf.StrField(e, "Property Type") == "NiTexturingProperty")
        {
            if (ParseTextureTransformId(kf.StrField(e, "Controller ID"), out bool sm, out int map, out int op)
                && FloatOf(kf, e, false, out bool constant, out _, out _, out _) is { } f)
                anim.TextureTransforms.Add(new KfTextureTransform { Node = node, ShaderMap = sm, Map = map, Operation = op, Curve = f, Constant = constant });
        }
        else if (ct == "NiPSEmitParticlesCtlr")
        {
            var cid = kf.StrField(e, "Controller ID");
            var iid = kf.StrField(e, "Interpolator ID");
            if (string.IsNullOrEmpty(cid) || string.IsNullOrEmpty(iid)) return;
            if (string.Equals(iid, "BirthRate", StringComparison.OrdinalIgnoreCase))
            {
                if (FloatOf(kf, e, false, out _, out bool posed, out double t0, out double t1) is { } f)
                {
                    var pe = EmitEntry(anim, node, cid);
                    pe.Rate = f;
                    pe.RatePosed = posed;
                    pe.RateBegin = t0; pe.RateEnd = t1;
                }
            }
            else if (string.Equals(iid, "EmitterActive", StringComparison.OrdinalIgnoreCase))
            {
                if (BoolOf(kf, e) is { } bt) EmitEntry(anim, node, cid).Active = bt;
            }
        }
        else if (ct == "NiPSForceActiveCtlr")
        {
            var cid = kf.StrField(e, "Controller ID");
            if (!string.IsNullOrEmpty(cid) && BoolOf(kf, e) is { } bt)
                anim.ParticleForceActives.Add(new KfForceActive { System = node, Force = cid, Active = bt });
        }
        else if (EffectScene.EmitterFloatCtlrs.TryGetValue(ct, out var field))
        {
            var cid = kf.StrField(e, "Controller ID");
            if (!string.IsNullOrEmpty(cid) && FloatOf(kf, e) is { } f)
                anim.ParticleEmitterFloats.Add(new KfEmitterFloat { System = node, Emitter = cid, Field = field, Curve = f });
        }
    }

    /// <summary>Cycle type: a KF sequence's own (NiSequenceData "Cycle Type", NiAnimationConstants::CycleType), or for
    /// <see cref="FromControllers"/> that of the first controller. A prop clip (loopWhenAnyLoops) loops instead when its first
    /// controller clamps and another one does not: there is no clip-wide cycle in Gamebryo
    /// (NiTimeController::ComputeScaledTime wraps each controller by its own), so a field prop's looping controller never
    /// stops because a sibling clamps. Effect clips keep the first controller's cycle, so their clamped parts play once.</summary>
    public int Cycle;          // 0 loop, 1 reverse (back and forth), 2 clamp

    /// <summary><see cref="FromControllers"/>: a controller is APP_INIT, so its time starts at its first update instead of
    /// running on the app time (NiTimeController::ComputeScaledTime).</summary>
    public bool AppInit;

    /// <summary>Block names of transform controller targets that are not NiNodes (rigid meshes).</summary>
    public HashSet<string> MeshTargets = new(StringComparer.Ordinal);

    /// <summary>
    /// The transform controllers stored in a model NIF (NiTransformController on its nodes, as on flags, wheels and
    /// effect meshes; keyed or path interpolators) as one sequence: the node name -> channel, timed from the earliest
    /// controller start to the latest stop. Returns null when the NIF has no keyed transform controller. Frequency and phase
    /// are applied per channel.
    /// <para>
    /// Each controller keeps its own time, as the effect runtime's <see cref="TimeCtl.Local"/> does
    /// (NiTimeController::ComputeScaledTime): a looping or reversing controller shorter than the sequence cycles on its own
    /// span (the ks_npc butterflies' and dragonfly's 0.33-0.4 s wing beats under their 10-10.4 s flight paths, the flying
    /// birds' 0.6 s wings under a 28.6 s tail), and a clamped one holds its last key. One clip plays all of them, so when
    /// the sequence loops, its length is the merged span times the smallest <see cref="ClipSpans"/> count (up to
    /// <see cref="MaxClipSpans"/>, <see cref="MaxClipSeconds"/>) that fits whole cycles of every looping controller within
    /// <see cref="ClipFit"/> of its speed (else the closest), and each looping controller runs the whole count of cycles
    /// nearest to its own in that length: at the clip's loop each controller steps from its last key to its first, as its
    /// own loop does, and nothing else jumps.
    /// </para>
    /// </summary>
    /// <param name="loopWhenAnyLoops">A field prop's clip (FieldBuilder): loop it when any controller loops, see <see cref="Cycle"/>.
    /// Effect and camera clips leave it false and take the first controller's cycle.</param>
    /// <param name="loopAll">Every controller loops, whatever cycle its flags give it (<see cref="Looping"/>).</param>
    /// <param name="take">The nodes whose controllers play, by name; null: all of them.</param>
    /// <param name="period">Above 0: a looping clip of that many seconds, in which every controller runs its own time from 0
    /// (<see cref="TimeCtl.Local"/>: a clamped one that ends sooner holds, a looping one cycles) and starts again with the clip,
    /// as CNifEffect::vfunc_9 starts a bipedLoop part's again (nifeffectparam.cpp:831-843).</param>
    /// <param name="started">The client starts every controller of the nif (<see cref="TimeCtl.Runs"/>): an effect, a pet's
    /// drop. Else only the ones the file has active play.</param>
    public static KfAnimation FromControllers(NifFile nif, bool loopWhenAnyLoops = false, bool loopAll = false, Func<string, bool> take = null, double period = 0, bool started = false)
    {
        var B = nif.Blocks;
        var ctrls = new List<(NifStruct c, string target, bool mesh, TimeCtl tc)>();
        foreach (var c in B)
        {
            if (c.Type != "NiTransformController" || !c.Has("Target") || !TimeCtl.Runs(c, started)) continue;
            long ti = c.Int("Target"), ii = c.IntOr("Interpolator", -1);
            if (ti < 0 || ii < 0) continue;
            var it = B[(int)ii].Type;
            if (it == "NiTransformInterpolator") { if (B[(int)ii].IntOr("Data", -1) < 0) continue; }   // a constant pose, nothing moves
            else if (it != "NiPathInterpolator") continue;
            var name = nif.NodeName((int)ti);
            if (string.IsNullOrEmpty(name) || take?.Invoke(name) == false) continue;
            var tc = TimeCtl.Of(c);
            if (tc.Freq <= 0) tc.Freq = 1;
            if (loopAll) tc.Cycle = 0;
            ctrls.Add((c, name, B[(int)ti].Type != "NiNode", tc));
        }
        if (ctrls.Count == 0) return null;
        double start = ctrls.Min(x => x.tc.Start), stop = ctrls.Max(x => x.tc.Stop), span = stop - start;
        var anim = new KfAnimation { Name = "controllers" };
        anim.AppInit = ctrls.Any(x => x.tc.AppInit);
        anim.Cycle = loopWhenAnyLoops && ctrls[0].tc.Cycle == 2 && ctrls.Any(x => x.tc.Cycle != 2) ? 0 : ctrls[0].tc.Cycle;
        bool Short(TimeCtl t) => t.Cycle != 2 && t.Stop - t.Start < span - 1e-4;
        int k = anim.Cycle == 0 ? ClipSpans(span, ctrls.Where(x => Short(x.tc)).Select(x => x.tc)) : 1;
        double len = k * span;
        anim.Duration = Math.Max(len, 1.0 / 30);
        if (period > 0) { anim.Cycle = 0; anim.Duration = period; }
        foreach (var (c, target, mesh, tc) in ctrls)
        {
            var ip = B[(int)c.Int("Interpolator")];
            var ch = new KfChannel();
            if (ip.Type == "NiPathInterpolator") ch = ChannelOf(nif, ip) ?? ch;
            else KeyedChannel(B, ip.Struct("Transform"), ip.Int("Data"), ch, true, true, true);
            double freq = tc.Freq, phase = tc.Phase;
            // the key time for sequence time u (from the earliest start): (u + start) * frequency + phase, which a clamped
            // controller's key sampling holds at its ends; a looping one cycles on its own span (in a clip longer than one
            // merged span every looping one does), at the speed that fits whole cycles in the clip when the clip loops
            bool wrap = Short(tc) || (k > 1 && tc.Cycle != 2);
            double g = wrap && anim.Cycle == 0 ? ClipFitOf(tc, len) : 1;
            if (period > 0 || wrap || freq != 1 || phase != 0 || start != 0)
            {
                var (t0, r0, s0) = (ch.T, ch.R, ch.S);
                // (the clip's last frame is the end of a round, not the start of the next)
                double Map(double u) => period > 0 ? tc.Local(Math.Min(u, period - 1e-4)) : wrap ? tc.Local(start + u * g) : (u + start) * freq + phase;
                if (t0 != null) ch.T = u => t0(Map(u));
                if (r0 != null) ch.R = u => r0(Map(u));
                if (s0 != null) ch.S = u => s0(Map(u));
            }
            if (ch.T == null && ch.R == null && ch.S == null) continue;
            anim.Channels[target] = ch;
            if (mesh) anim.MeshTargets.Add(target);
        }
        return anim.Channels.Count == 0 ? null : anim;
    }

    /// <summary>
    /// A field prop's controllers clip, with <see cref="Looping"/> beside it when it is a clamped one. (A clip that loops
    /// already runs its clamped controllers over again with it; every one in the data on an entity that asks for loops spans the
    /// whole clip, FieldObjectSettingsTests.)
    /// </summary>
    public static KfAnimation PropControllers(NifFile nif)
    {
        var anim = FromControllers(nif, loopWhenAnyLoops: true);
        if (anim is { Cycle: 2 }) anim.Looping = FromControllers(nif, loopWhenAnyLoops: true, loopAll: true);
        return anim;
    }

    /// <summary>A clamped field prop's clip with every controller looping on its own span, for an entity with SupportBipedLoop
    /// (<see cref="World.FieldEntity.LoopsControllers"/>: the client sets LOOP on every controller of its scene,
    /// worldservice_1.cpp:10406-10413); null when the clip loops as it is.</summary>
    public KfAnimation Looping;

    /// <summary>
    /// The transform controllers of a kfm model's nif that go on by themselves while its sequences play: those of the nodes no
    /// sequence of the kfm moves. The pose handler takes the NiTransformController off each node one of the manager's sequences
    /// binds (NiMultiTargetPoseHandler::AddInterpControllerInfos, NiMultiTargetPoseHandler.cpp:1033-1046); every other node keeps
    /// its own, which runs on the scene's update time whatever plays (NiTransformController::Update). The ghost stump's ten bats
    /// circle and beat their wings so. <paramref name="moved"/>: the nodes the kfm's sequences move, as
    /// <see cref="On"/> leaves them. Null when no controller is left.
    /// </summary>
    public static KfAnimation FreeControllers(NifFile nif, ModelData md, ICollection<string> moved) =>
        FromControllers(nif, loopWhenAnyLoops: true, take: name => !moved.Contains(name) && md.Controlled.Contains(name));

    /// <summary>The controllers of the model's nif no sequence in <paramref name="clips"/> (as <see cref="On"/> leaves them) moves,
    /// null for none; the nif is read again only when there is one.</summary>
    public static KfAnimation FreeControllers(Pack.PackSet packs, NifSpec spec, string archive, string nifEntry, ModelData md, IEnumerable<KfAnimation> clips)
    {
        if (md.Controlled.Count == 0) return null;
        var moved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kf in clips) if (kf != null) moved.UnionWith(kf.Channels.Keys);
        foreach (var n in md.Controlled)
            if (!moved.Contains(n)) return FreeControllers(NifFile.Load(spec, packs.Read(archive, nifEntry)), md, moved);
        return null;
    }

    /// <summary>The longest a controllers clip grows to fit its looping controllers' cycles: merged spans and seconds (one
    /// merged span is always allowed).</summary>
    public const int MaxClipSpans = 8;
    public const double MaxClipSeconds = 60;
    /// <summary>The speed change a looping controller may take to run whole cycles in its clip.</summary>
    public const double ClipFit = 0.02;

    /// <summary>A looping controller's speed factor in a clip of <paramref name="len"/> seconds: its whole cycle count nearest
    /// to the one it would run (at least one) over the count it would run.</summary>
    public static double ClipFitOf(TimeCtl tc, double len)
    {
        double period = (tc.Stop - tc.Start) * (tc.Cycle == 1 ? 2 : 1);
        if (period <= 1e-9 || len <= 0) return 1;
        double cycles = tc.Freq * len / period;
        return Math.Max(1, Math.Round(cycles)) / cycles;
    }

    /// <summary>How many merged spans a looping controllers clip runs: the fewest whose length fits every looping controller
    /// shorter than the span within <see cref="ClipFit"/> of its speed, else the count with the smallest largest change.</summary>
    public static int ClipSpans(double span, IEnumerable<TimeCtl> loops)
    {
        var list = loops.ToList();
        if (list.Count == 0 || span <= 0) return 1;
        int best = 1;
        double bestErr = double.MaxValue;
        for (int k = 1; k <= MaxClipSpans && (k == 1 || k * span <= MaxClipSeconds); k++)
        {
            double err = 0;
            foreach (var t in list) err = Math.Max(err, Math.Abs(ClipFitOf(t, k * span) - 1));
            if (err <= ClipFit) return k;
            if (err < bestErr - 1e-9) (best, bestErr) = (k, err);
        }
        return best;
    }
}
