using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// What combat shows in the replay: skill effects (effect xml -> nif models from the Effect pack, played where the caster or the target stands),
/// floating damage numbers, hp bars over npcs. Effects are drawn from the NiMesh geometry the NIF reader supports, as static
/// meshes for the effect's duration; particle systems (NiPS*), texture/alpha controllers and flip animations are not played, they are counted.
/// </summary>
public sealed class CombatLayer
{
    public const string EffectArchive = "Resource/Model/Effect";

    readonly ModelBuilder mb; readonly PackSet packs; readonly EffectTable effects; readonly Node3D parent;
    readonly Dictionary<string, (ModelData md, bool particles)> models = new(StringComparer.OrdinalIgnoreCase);
    readonly List<(Label3D label, float age)> numbers = new();
    // the mesh stand-ins; an onGround one keeps its unsnapped placement (basePlace) and root point (fileAt) for its snap
    readonly List<(Node3D node, float born, float start, float end, List<StandardMaterial3D> mats, bool onGround, Transform3D basePlace, Godot.Vector3 fileAt)> live = new();
    readonly Shader barShader;
    /// <summary>This layer's scenes by nif entry (null: the file is missing or failed), each taken once from the process's
    /// <see cref="NifCache"/> and held by <see cref="Lease"/>.</summary>
    readonly Dictionary<string, EffectScene> scenes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The field's hold on the effect scenes this layer plays (its NifCache lease); null holds nothing, so an unused
    /// scene goes after its class's lifetime.</summary>
    public NifCache.Lease Lease;
    /// <summary>The cache class the scenes of a play load at: always DependTime, the class CNifEffect's runtime load asks for
    /// (CNifEffect::FUN_14154d0d0 @0x14154d0d0, nifeffectparam.cpp:1268, through Load :2376-2382) whatever the caster is. A scene
    /// a preload listed keeps its lower class (MySkill, OtherSkill, Npc; <see cref="ClassOf"/>), since a use only lowers an
    /// entry's class (FindCachedNif); one no preload listed (an item's, an emotion's, a buff no skill names) goes 120 s after
    /// its last use once no field holds it.</summary>
    const NifCache.CacheClass playClass = NifCache.CacheClass.DependTime;
    bool playOwnLight;   // the effect being played makes its own light part (no glow light: EffectInstance.Glow)
    public bool Particles = true;
    public int SceneEffects, ParticleSystemsRun, SceneFallbacks;
    public readonly HashSet<string> Unsupported = new();
    public int EffectsSpawned, EffectsNoXml, EffectsNoNif, EffectsNotNif, EffectsWithParticles, EffectsFailed, NumbersShown, EffectSounds;
    /// <summary>The nif parts not made because they were out of the camera actor's view (<see cref="Play"/>).</summary>
    public int PartsOutOfView;
    /// <summary>The parts one play makes (<see cref="Ms2.Formats.World.EffectRandom.PlayList"/>), kept between plays.</summary>
    readonly List<Ms2.Formats.World.EffectPart> playParts = new();

    /// <summary>The view distances of the graphic quality (Table/effectOption.xml, read once per data set).</summary>
    Ms2.Formats.World.EffectSkipTable Skip => FieldAudio.EffectSkip(packs);

    /// <summary>The camera actor's place the view tests measure from (EffectView.Viewer); a check gives its own.</summary>
    internal System.Func<System.Numerics.Vector3?> ViewerOf;
    /// <summary>The field's running fog effects (its effect service's); a check sets its own.</summary>
    internal System.Func<Ms2.Formats.World.FogEffects> FogOf = static () => LiveSession.Instance?.FieldEffects?.Fog;
    public readonly HashSet<string> MissingEffects = new();
    public readonly HashSet<string> ParticleEffects = new();
    public bool ShowEffects = true;
    static readonly bool FxTrace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";

    public CombatLayer(PackSet packs, ModelBuilder mb, EffectTable effects, Node3D parent)
    {
        this.packs = packs; this.mb = mb; this.effects = effects; this.parent = parent;
        if (!mb.TextureArchives.Contains(EffectArchive)) mb.TextureArchives = mb.TextureArchives.Append(EffectArchive).ToArray();
        barShader = new Shader { Code = BarCode };
    }

    const string BarCode = @"shader_type spatial;
render_mode unshaded, depth_test_disabled, cull_disabled;
uniform float fill = 1.0;
uniform vec4 full_color = vec4(0.85, 0.15, 0.15, 1.0);   // gamma values: the colour buffer holds gamma values (field_lit.gdshader)
void vertex() {
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
    MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
}
void fragment() {
    bool edge = UV.x < 0.02 || UV.x > 0.98 || UV.y < 0.08 || UV.y > 0.92;
    vec3 c = edge ? vec3(0.0) : (UV.x < fill ? full_color.rgb : vec3(0.537));
    ALBEDO = c;
}";

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms() { yield return ("CombatLayer.bar", BarCode); }

    static Godot.Vector3 G(float x, float y, float z) => new(x, z, -y);

    /// <summary>A bar over the owner; returns the material to update.</summary>
    public ShaderMaterial HpBar(Node3D owner, float height)
    {
        var mat = new ShaderMaterial { Shader = barShader };
        mat.SetShaderParameter(ShaderParam.Fill, 1.0f);
        var mi = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(90, 9) }, MaterialOverride = mat, Position = new Godot.Vector3(0, height + 55, 0), Name = "HpBar" };
        owner.AddChild(mi);
        return mat;
    }

    // ---- damage numbers ----

    public void Number(Godot.Vector3 at, long damage, byte flag)
    {
        // flags: 0 normal; others are drawn in other colors (the kinds are not decoded: crit, miss, ... )
        var color = flag == 0 ? Colors.White : flag == 1 ? new Color(1f, 0.55f, 0.1f) : new Color(1f, 0.9f, 0.2f);
        var l = new Label3D { Text = damage.ToString("N0"), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 64, PixelSize = 0.7f,
            Modulate = color.LinearToSrgb(), OutlineSize = 14, OutlineModulate = new Color(0, 0, 0, 0.95f), Position = at + new Godot.Vector3((float)GD.RandRange(-25, 25), 0, (float)GD.RandRange(-25, 25)) };
        parent.AddChild(l);
        numbers.Add((l, 0));
        NumbersShown++;
    }

    // ---- effects ----

    (ModelData md, bool particles)? Effect(string nifPath)
    {
        string entry = nifPath.Replace('\\', '/').ToLowerInvariant();
        if (models.TryGetValue(entry, out var m)) return m.md == null ? null : m;
        if (!packs.Exists(EffectArchive, entry)) { models[entry] = default; return null; }
        try
        {
            var nif = GlowWeights.Load(mb.Spec, packs, EffectArchive, entry);
            bool particles = nif.Blocks.Any(b => b.Type.StartsWith("NiPS", StringComparison.Ordinal));
            m = (ModelBuilder.Read(nif, EffectArchive + "/" + entry), particles);
        }
        catch (Exception ex) { GD.PushWarning($"effect {entry}: {ex.Message}"); EffectsFailed++; models[entry] = default; return null; }
        models[entry] = m;
        return m;
    }

    /// <summary>Plays an effect xml at a place: the nif parts show for their duration; sound events play at the place; soundMusic parts follow CSoundMusicEffect's caster-kind gate (m_unk_18 &lt;= 1, default rejected for unknown/remote casters).
    /// A nif part out of the camera actor's view for <paramref name="casterKind"/> is not made (CNifEffect::vfunc_3), nor a
    /// sound event (CreateEffect, FieldAudio's test).</summary>
    public void PlayEffect(string xmlPath, Godot.Vector3 at, float yawRadians, int casterKind, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full)
        => PlayEffect(xmlPath, at, new Basis(Godot.Vector3.Up, yawRadians), casterKind, danger, opacityGroup);

    /// <summary>The same turned by a full rotation (godot space), as an effect's NiTransform turns it.</summary>
    public void PlayEffect(string xmlPath, Godot.Vector3 at, Basis rotation, int casterKind, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full, bool ownerHidden = false)
        => Play(xmlPath, at, rotation, casterKind, null, danger, opacityGroup, ownerHidden);

    /// <summary>
    /// An effect on an actor (CEffect SetActor, no transform of its own); nothing when the actor is gone. Each nif part goes
    /// where CNifEffect::vfunc_3's attach switch (nifeffectparam.cpp:717) puts it by its attach type (<see cref="EffectPart.AttachKind"/>):
    /// - type 0 (AttachToOwnerNode, :1044): under the world effect root, at the actor's parent node's world transform taken
    ///   once at the start (<see cref="WorldPlace"/>); it does not follow the actor and plays to its own end after the
    ///   actor is removed;
    /// - the others (type 1 Node :1079, 2 Mesh :1118, 3/4 weapon :1142): on the actor's named bone, worn mesh's parent or
    ///   weapon's Point01 node, through a SeparateNode for partial update bits (<see cref="EffectAttach"/>), so they follow
    ///   that node and go with the actor at once; one the client makes no target for is not made.
    /// Sound parts play at its place now; light parts follow the node they hang under (<see cref="LightFollow"/>).
    /// These are inserts, kept by no id, so no release reaches them: vfunc_11 (:946), which leaves a type 1 part in the world
    /// on a skill state's release, is RegionSkills.ReleaseFromState's.
    /// A type 0 part with onGround starts on the ground below its root (<see cref="EffectGround"/>).
    /// </summary>
    public void PlayEffectOn(string xmlPath, Node3D actor, int casterKind, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full, bool ownerHidden = false)
    {
        if (actor == null || !GodotObject.IsInstanceValid(actor)) return;
        Play(xmlPath, actor.GlobalPosition, Basis.Identity, casterKind, actor, danger, opacityGroup, ownerHidden);
        EffectsOnActors++;
    }

    /// <summary>Effects played on an actor (<see cref="PlayEffectOn"/>).</summary>
    public int EffectsOnActors;
    /// <summary>Attach type 1-4 nif parts the client makes no target for (<see cref="EffectAttach.Hang"/>), so not made.</summary>
    public int PartsNotHung;

    // ownerHidden: the optimizer hides the object the effect's request names (FUN_14161ce60), without the request's ignore flag
    void Play(string xmlPath, Godot.Vector3 at, Basis rotation, int casterKind, Node3D actor, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full, bool ownerHidden = false)
    {
        if (!ShowEffects || string.IsNullOrEmpty(xmlPath)) return;
        bool isDanger = Ms2.Formats.Options.ReadabilityOptions.IsEnemyDanger(casterKind, danger);
        bool skipVisual = EffectOpacityOptions.ShouldSkipVisualSpawn(opacityGroup, Settings.PartyEffectOpacity, Settings.OtherEffectOpacity, Settings.KeepPartySupportZones);
        var parts = effects.Get(xmlPath);
        if (parts == null) { EffectsNoXml++; MissingEffects.Add(xmlPath); return; }
        var owner = EffectOwners.Of(casterKind, actor);
        if (ownerHidden) owner = owner with { OptimalHidden = true };
        var played = Ms2.Formats.World.EffectRandom.PlayList(parts, 0, Ms2.Formats.World.EffectRandom.Tick, playParts, owner);
        // no glow light beside a light part this play makes
        playOwnLight = EffectInstance.Glowing.On && Ms2.Formats.World.EffectGlow.OwnLight(played, owner);
        // the camera's actor for the nif and vibrate parts' view tests; kind 0 is never out of view (IsOutOfView, effectskipmgr.cpp:136)
        var eye = casterKind != 0 && Skip != null ? (ViewerOf != null ? ViewerOf() : EffectView.Viewer) : null;
        // a random part makes one child, picked once for this play (CRandomEffect::vfunc_3, randomeffectparam.cpp:143-178)
        foreach (var part in played)
        {
            if (part.SkippedFor(owner)) continue;   // CEffectParam::vfunc_7 (effectservice.cpp:245-259)
            if (FxTrace && part.RandomParent >= 0)
                GD.Print($"fx: random {xmlPath} part {part.RandomParent} -> {part.FilePath ?? part.SoundEvent ?? part.Type} (tick {Ms2.Formats.World.EffectRandom.Tick}) at {Time.GetTicksMsec()}");
            // a random part's child: the random part's own test at the child's place (effectservice.cpp:337-345)
            if (eye != null && part.RandomParent >= 0 && part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeSoundEvent
                && Skip.RandomOutOfView(parts[part.RandomParent], casterKind, EffectView.Client(at), eye)) { PartsOutOfView++; continue; }
            if (part.Type == "soundEvent" && part.SoundEvent != null)
            {
                FieldAudio.Instance?.PlayEffectSound(part, owner, at, actor);   // its view test is FieldAudio's (SoundEventOutOfView)
                EffectSounds++;
                continue;
            }
            if (part.Type == "light" && part.Light != null) { if (!skipVisual) QueueLight(part, at, rotation, actor); continue; }
            if (string.Equals(part.Type, "soundMusic", StringComparison.OrdinalIgnoreCase))
            {
                FieldAudio.Instance?.PlayEffectSoundMusic(part, casterKind);
                EffectSounds++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeSwoosh)
            {
                if (skipVisual || actor == null || Swoosh(parts, part, actor, casterKind, eye, isDanger, opacityGroup)) EffectsNotNif++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeVibrate)
            {
                // CreateEffect's view test at the target's place, the actor's else the hit point (effectservice.cpp:316-330)
                if (eye != null && Skip.PartOutOfView(part, casterKind, EffectView.Client(actor != null ? actor.GlobalPosition : at), eye))
                { PartsOutOfView++; continue; }
                if (!CameraShakes.Play(parts, part, owner)) EffectsNotNif++;   // the camera shake (CVibrateEffect::vfunc_3)
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeFog)
            {
                // the field's depth fog (CFogEffect::vfunc_3 @0x141220d90), run by the field's effect service
                if (FogOf()?.Start(part, 0) != true) EffectsNotNif++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeChaosLight)
            {
                // the rim light on the actor's character meshes (ChaosLightEffect::vfunc_3: none without an owner)
                if (!skipVisual && ChaosLightEffect.Make(part, actor) is { } cl) actor.AddChild(cl);
                else EffectsNotNif++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeTextureOverride)
            {
                // the texture on the actor's character meshes (TextureOverrideEffect::vfunc_3 @0x14184b840: none without an owner)
                if (!skipVisual && TextureOverrideEffect.Make(part, actor, mb) is { } to) actor.AddChild(to);
                else EffectsNotNif++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeCameraMove)
            {
                // the camera nif path on the field camera (CCameraMoveEffect::vfunc_3 @0x140afec50)
                if (!CameraMoveEffect.Play(part, owner)) EffectsNotNif++;
                continue;
            }
            if (skipVisual) continue;
            if (part.Post != null)
            {
                // a full-screen post effect: the field's one of its kind (CPostEffect::vfunc_3, ApplyEffect); a hit or a cast keeps
                // no handle, so a loop, which nothing could end, is not made (EffectPostParam.Makes)
                if (World.ScreenEffects.Current?.Play(part, owner, kept: false) == null) EffectsNotNif++;
                continue;
            }
            if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) { EffectsNotNif++; continue; }
            // lodSkipLevel above the effect step: the part is not made (CNifEffect::vfunc_3, nifeffectparam.cpp:768-771)
            if (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step)) continue;
            Transform3D place; Node3D host; bool own = true;
            if (actor == null) { place = new Transform3D(rotation, at); host = parent; }
            else if (part.AttachKind == 0) { place = WorldPlace(part, actor); host = parent; }
            else if (EffectAttach.Hang(part, actor, out var hung))
            {
                place = hung.Place; host = hung.Host; own = hung.OwnTransform;
                if (FxTrace) GD.Print($"fx: attach {part.AttachKind} {part.FilePath} on {hung.On} [{hung.Node}]{(host is Ui.SeparateNode3D ? " separate" : "")} at {Time.GetTicksMsec()}");
            }
            else { PartsNotHung++; continue; }
            if (FxTrace && actor != null)
                GD.Print($"fx: part {part.AttachKind} {part.FilePath} [{part.ParentNode}] starts at {actor.GlobalTransform.AffineInverse() * (host.GlobalTransform * place).Origin} on the actor");
            var ownAt = own ? G(part.Translate[0], part.Translate[1], part.Translate[2]) : Godot.Vector3.Zero;
            // onGround (EffectNode::UpdateWorldData, effectservice.cpp:971-983): the root on the ground below it, whatever it
            // hangs on, here for the view test below (the root's Update runs before it, nifeffectparam.cpp:740-746) and again
            // on every step from the unsnapped placement (EffectInstance.SetOnGround)
            var basePlace = place;
            if (part.OnGround) place = EffectGround.OnGround(place, host, ownAt);
            // CNifEffect::vfunc_3 (nifeffectparam.cpp:757-766): the part's root at its world place, row 1 at the part's
            // viewDistance for the effect's kind; out of view, the part is not made. No caller here sets the target's
            // no-cull flag (m_b30: AdditionalCli's keep effects and the kind 0 area effects only).
            if (eye != null)
            {
                var spot = EffectView.Client(host.GlobalTransform * place * ownAt);
                if (Skip.PartOutOfView(part, casterKind, spot, eye)
                    || part.RandomParent >= 0 && Skip.RandomOutOfView(parts[part.RandomParent], casterKind, spot, eye))
                { PartsOutOfView++; continue; }
            }
            if (Particles && TryScene(part, place, basePlace, host, own, isDanger, opacityGroup)) continue;
            var e = Effect(part.FilePath);
            if (e == null) { EffectsNoNif++; MissingEffects.Add(part.FilePath); continue; }
            if (e.Value.particles) { EffectsWithParticles++; ParticleEffects.Add(part.FilePath); }
            if (e.Value.md.Meshes.Count == 0) continue;
            var root = mb.Build(e.Value.md, "Effect");
            float s = !own || part.Scale <= 0 ? 1 : part.Scale;
            root.Scale = new Godot.Vector3(s, s, s);
            var holder = new Node3D { Transform = place, Visible = part.StartDelay <= 0 };
            holder.SetMeta(ModelBuilder.EffectNodeMeta, true);
            root.Position = ownAt;
            holder.AddChild(root);
            host.AddChild(holder);
            float dur = part.Duration > 0 ? part.Duration : 0.6f;
            // Without the nif's alpha and texture controllers the meshes would sit solid; draw them additive and unlit and fade them out
            // over the duration, so dark or hidden parts vanish and light parts glow.
            var mats = new List<StandardMaterial3D>();
            foreach (var mi in root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>())
                if (mi.GetActiveMaterial(0) is StandardMaterial3D sm)
                {
                    var c = (StandardMaterial3D)sm.Duplicate();
                    c.BlendMode = BaseMaterial3D.BlendModeEnum.Add; c.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                    c.Transparency = BaseMaterial3D.TransparencyEnum.Alpha; c.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                    mi.SetSurfaceOverrideMaterial(0, c); mats.Add(c);
                }
            live.Add((holder, 0f, part.StartDelay, part.StartDelay + Mathf.Min(dur, 3f), mats, part.OnGround, basePlace, ownAt));
            EffectsSpawned++;
        }
    }

    /// <summary>The swooshes made on actors (<see cref="SwooshEffect"/>).</summary>
    public int Swooshes;

    /// <summary>
    /// A swoosh part on <paramref name="actor"/> (CSwooshEffect; an effect at a place has no target node and makes none,
    /// swoosheffectparam.cpp:293-295). Once made, CreateEffect tests its place (vfunc_8: the actor's world point) on the
    /// swoosh row for the caster unless offSkip (effectservice.cpp:335-343). False when it was made.
    /// - <paramref name="casterKind"/> is the effect's kind (the target's m_nKind, copied to the effect's m_unk_18), the
    ///   kind both the view test and the frame-rate step drop read (vfunc_3, :303).
    /// - A loop swoosh lives until its actor goes: the hit path plays effects with no handle (magicdata.cpp:2770-2829), in
    ///   the client as here. The data puts none there (EffectStripSweepTests.NoLoopSwooshPlaysOnTheHitPath).
    /// </summary>
    internal bool Swoosh(IReadOnlyList<EffectPart> parts, EffectPart part, Node3D actor, int casterKind, System.Numerics.Vector3? eye, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full)
    {
        if (eye != null && !part.OffSkip && Skip.IsOutOfView(EffectSkipTable.TypeSwoosh, casterKind, EffectView.Client(actor.GlobalPosition), eye))
        { PartsOutOfView++; return true; }
        if (SwooshEffect.Make(parts, part, actor, casterKind, mb, Scene, danger: danger, opacityGroup: opacityGroup) is not { } sw) return true;
        actor.AddChild(sw);
        Swooshes++; EffectsSpawned++;
        return false;
    }

    /// <summary>How long <see cref="PlayEffect(string, Godot.Vector3, Basis, int)"/> keeps an effect xml's nif parts: the
    /// latest start delay plus duration (0.6 s without one, at most 3 s), 0 for no xml, hidden effects or no nif part; a part
    /// above the effect step (lodSkipLevel) is not made and does not count.</summary>
    public float EffectLength(string xmlPath)
    {
        if (!ShowEffects || string.IsNullOrEmpty(xmlPath) || effects.Get(xmlPath) is not { } parts) return 0;
        float end = 0;
        foreach (var part in parts)
            if (part.Type == "nif" && !string.IsNullOrEmpty(part.FilePath) && !Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step))
                end = Mathf.Max(end, part.StartDelay + Mathf.Min(part.Duration > 0 ? part.Duration : 0.6f, 3f));
        return end;
    }

    /// <summary>An effect light waiting for its start delay or running (CLightEffect: it adds its light when it starts and the
    /// effect's end destroys it, FieldLightSet.StartEffect / EndEffect). The light entity is added at Init
    /// (lighteffectparam.cpp:382, AddEntity) and lights at once (the light service creates it on the add; MS2LightService
    /// defers adds only while a world loads, ms2lightservice.cpp:238 / :564), but its light node is attached only after
    /// m_fStartDelay (vfunc_4, :401-411). Each update during the delay (CLightEffect::vfunc_9, :389-397) moves the light to
    /// the unattached node's world place (FUN_14144b0d0, :426-433), which no update has set: from the first update until the
    /// delay it is at the map origin, not at the effect. So the light starts at the delay here; the light at the origin
    /// during the delay is not ported. On an actor it follows the node it hangs under (<see cref="LightFollow"/>).</summary>
    sealed class LiveLight
    {
        public EffectLightParam Param; public Ms2.Formats.Model.Vec3 Pos; public float Born, Start, End; public FieldLight Light;
        public LightFollow Follow;
    }
    readonly List<LiveLight> lights = new();
    public int EffectLightsStarted;

    void QueueLight(EffectPart part, Godot.Vector3 at, Basis rotation, Node3D actor)
    {
        // on an actor: under its named node, else its model root, followed each frame (CLightEffect::vfunc_3 @0x14144a2d0,
        // lighteffectparam.cpp:338-347); else the part's translate is in the effect's own space (Z up, turned by the
        // effect's rotation), the light's place in client space
        var follow = actor != null ? LightFollow.On(actor, part) : null;
        if (follow == null || !follow.Place(out var pos))
        {
            var g = at + rotation * new Godot.Vector3(part.Translate[0], part.Translate[2], -part.Translate[1]);
            pos = new Ms2.Formats.Model.Vec3(g.X, -g.Z, g.Y);
        }
        float dur = part.Duration > 0 ? part.Duration : 0.6f;
        lights.Add(new LiveLight { Param = part.Light, Pos = pos, Start = part.StartDelay, End = part.StartDelay + Mathf.Min(dur, 3f), Follow = follow });
    }

    /// <summary>
    /// The cache class a preload loads an effect's files at, by its caster kind: the own PC's as MySkill, another PC's as
    /// OtherSkill (PC::PreloadComboSkill, pc.cpp:2903), an npc's or boss's as Npc (the npc preload, scenestategame.cpp:3572),
    /// anything else as DependTime. A play loads at DependTime (<see cref="playClass"/>).
    /// </summary>
    internal static NifCache.CacheClass ClassOf(int casterKind) => casterKind switch
    {
        Ms2.Audio.SoundMusicEffectState.CasterMyPc => NifCache.CacheClass.MySkill,
        Ms2.Audio.SoundMusicEffectState.CasterOtherPc => NifCache.CacheClass.OtherSkill,
        Ms2.Audio.SoundMusicEffectState.CasterNpc or Ms2.Audio.SoundMusicEffectState.CasterBoss => NifCache.CacheClass.Npc,
        _ => NifCache.CacheClass.DependTime,
    };

    /// <summary>The <see cref="NifCache"/> key of an effect nif's parsed scene (its own prefix: a field model of the same
    /// file is another kind of data under the plain path).</summary>
    internal static string SceneKey(string entry) => "scene:" + EffectArchive.ToLowerInvariant() + "/" + entry;

    /// <summary>
    /// An effect nif's parsed scene, shared by every field and every play: the process's model cache keeps it (NifCache, the
    /// client's CNifLoadingService), so a field change or a second layer neither reads nor parses it again, and the meshes
    /// built from it (EffectInstance's per-mesh tables) stay built. Each use refreshes its last use and class there, as the
    /// client's Load does; the layer's lease holds it while the field lives.
    /// </summary>
    EffectScene Scene(string nifPath)
    {
        string entry = nifPath.Replace('\\', '/').ToLowerInvariant();
        if (scenes.TryGetValue(entry, out var sc))
        {
            if (sc != null) NifCache.Touch(packs, SceneKey(entry), playClass);
            return sc;
        }
        sc = SharedScene(packs, mb, entry, playClass, Lease, "effect scene");
        if (sc != null) foreach (var u in sc.Unsupported) Unsupported.Add(u);
        else if (packs.Exists(EffectArchive, entry)) SceneFallbacks++;
        return scenes[entry] = sc;
    }

    /// <summary>The scene of an effect nif entry (lower case, in <see cref="EffectArchive"/>) from the process's model cache,
    /// read and parsed on a miss and held by <paramref name="lease"/>; null when the file is missing or fails (a warning
    /// names it with <paramref name="what"/>), which the cache does not keep. <paramref name="parsed"/> stands in for the
    /// read and parse on a miss: a scene a worker parsed (<see cref="ParseScene"/>, EffectPreload).</summary>
    internal static EffectScene SharedScene(PackSet packs, ModelBuilder mb, string entry, NifCache.CacheClass cls, NifCache.Lease lease, string what,
        Func<EffectScene> parsed = null)
        => NifCache.Model(packs, SceneKey(entry), cls, lease, parsed ?? (() => { CallerParses++; return ParseScene(packs, mb.Spec, entry, what); }));

    /// <summary>Scenes <see cref="SharedScene"/> read and parsed itself on a miss (on its caller's thread, the main one: a play's or
    /// a preload step's), not taken from the preload's workers; for the checks.</summary>
    internal static int CallerParses;

    /// <summary>An effect nif entry's scene read and parsed (no engine object: a worker may call it), null when the file is
    /// missing or fails (a warning names it with <paramref name="what"/>).</summary>
    internal static EffectScene ParseScene(PackSet packs, NifSpec spec, string entry, string what)
    {
        if (!packs.Exists(EffectArchive, entry)) return null;
        try { return EffectScene.Load(GlowWeights.Load(spec, packs, EffectArchive, entry)); }
        catch (Exception ex) { EngineCalls.Warn($"{what} {entry}: {ex.Message}"); return null; }
    }

    /// <summary>
    /// Where a type 0 part on <paramref name="actor"/> starts, local to the field node (AttachToOwnerNode, nifeffectparam.cpp:1044):
    /// with applyNodeTransform, the world transform of the node named parentNode under the actor (else the actor's own),
    /// keeping only the translate / rotation / scale its applyNodeTransform bits allow (:1058-1072). Without it the part takes
    /// no transform from the actor at all: the remain's request has no transform (magicdata.cpp:2872), so it plays at the
    /// world origin. That is a client quirk, kept as is.
    /// </summary>
    internal Transform3D WorldPlace(EffectPart part, Node3D actor) => parent.GlobalTransform.AffineInverse() * ActorPlace(part, actor);

    /// <summary>The world transform an attach type 0 part of an effect on <paramref name="actor"/> is put at (<see cref="WorldPlace"/>).</summary>
    internal static Transform3D ActorPlace(EffectPart part, Node3D actor)
    {
        if (!part.ApplyNodeTransform) return Transform3D.Identity;
        var w = NodeWorld(actor, part.ParentNode);
        if (!(part.ApplyTranslate && part.ApplyRotation && part.ApplyScale))
        {
            float s = part.ApplyScale ? w.Basis.Scale.X : 1f;
            var rot = part.ApplyRotation ? new Basis(w.Basis.GetRotationQuaternion()) : Basis.Identity;
            w = new Transform3D(rot.Scaled(new Godot.Vector3(s, s, s)), part.ApplyTranslate ? w.Origin : Godot.Vector3.Zero);
        }
        return w;
    }

    /// <summary>The world transform (Y up) of the node <paramref name="name"/> under <paramref name="actor"/>'s model
    /// (GetObjectByName on m_hNode, :1048-1051: a bone or an effect dummy such as Eff_Body_World), else the model root's
    /// (:1052-1053), read without making a node; the actor's own when it has no model. Those frames are in the nif's Z-up frame, so each takes
    /// <see cref="EffectAttach.YUp"/>, as the holder under them does.</summary>
    static Transform3D NodeWorld(Node3D actor, string name) =>
        EffectAttach.FrameOf(actor, name) is { } w ? w * EffectAttach.YUp : actor.GlobalTransform;

    /// <summary>Plays an effect part through the scene runtime (particles and controllers) at <paramref name="place"/> under
    /// <paramref name="host"/>; false when the nif could not be read as a scene. An onGround part's root snaps on each step from
    /// <paramref name="basePlace"/>, the placement before the snap.</summary>
    bool TryScene(EffectPart part, Transform3D place, Transform3D basePlace, Node3D host, bool own, bool danger, EffectOpacityGroup opacityGroup)
    {
        var sc = Scene(part.FilePath);
        if (sc == null) return false;
        float dur = part.Duration > 0 ? part.Duration : 0.6f;
        var inst = new EffectInstance(sc, mb, dur, (int)(GD.Randi() & 0x7fffffff), part.UseLighting, true, part.Duration <= 0, danger: danger, opacityGroup: opacityGroup) { Transform = place, Delay = part.StartDelay };
        float s = part.Scale <= 0 ? 1 : part.Scale;
        var q = new Godot.Quaternion(Godot.Vector3.Back, Mathf.DegToRad(part.Rotation[2])) * new Godot.Quaternion(Godot.Vector3.Up, Mathf.DegToRad(part.Rotation[1])) * new Godot.Quaternion(Godot.Vector3.Right, Mathf.DegToRad(part.Rotation[0]));
        inst.FileSpace = own ? new Transform3D(new Basis(q).Scaled(new Godot.Vector3(s, s, s)), new Godot.Vector3(part.Translate[0], part.Translate[1], part.Translate[2])) : Transform3D.Identity;
        if (part.OnGround) inst.SetOnGround(true, basePlace);
        inst.Bird = Ms2.Formats.World.BirdMovement.For(part);   // the part's lerp (nifeffectparam.cpp:693-702)
        inst.GlowLights = true; inst.GlowOwnLight = playOwnLight;   // a skill or attack effect: its glow lights under the tracer
        host.AddChild(inst);
        SceneEffects++; EffectsSpawned++;
        if (sc.Systems.Count > 0) { ParticleSystemsRun += sc.Systems.Count; EffectsWithParticles++; ParticleEffects.Add(part.FilePath); }
        return true;
    }

    public void Process(float dt)
    {
        for (int i = lights.Count - 1; i >= 0; i--)   // a start, an end and a following light's move touch the light data
        {
            var l = lights[i];
            l.Born += dt;
            bool due = l.Born >= l.Start && l.Born < l.End;
            if (due && l.Follow != null && l.Follow.Place(out var at))   // FUN_14144b0d0 @0x14144b0d0: the node's world translate
            {
                l.Pos = at;
                if (l.Light != null) FieldLights.Move(l.Light, at);
            }
            if (l.Light == null && due) { l.Light = FieldLights.Start(l.Param, l.Pos); if (l.Light != null) EffectLightsStarted++; }
            if (l.Born >= l.End) { FieldLights.End(l.Light); lights.RemoveAt(i); }
        }
        for (int i = numbers.Count - 1; i >= 0; i--)
        {
            var (l, age) = numbers[i];
            age += dt;
            l.Position += new Godot.Vector3(0, 90 * dt, 0);
            l.Modulate = new Color(l.Modulate, Mathf.Clamp(1.4f - age, 0, 1));
            if (age > 1.4f) { l.QueueFree(); numbers.RemoveAt(i); } else numbers[i] = (l, age);
        }
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var (n, born, start, end, mats, onGround, basePlace, fileAt) = live[i];
            if (!GodotObject.IsInstanceValid(n)) { live.RemoveAt(i); continue; }   // its actor went and took it
            born += dt;
            if (born >= start) n.Visible = true;
            if (onGround && n.GetParent() is Node3D host) n.Transform = EffectGround.OnGround(basePlace, host, fileAt);
            float a = Mathf.Clamp(1f - (born - start) / Mathf.Max(end - start, 0.05f), 0f, 1f) * 0.85f;
            foreach (var m in mats) m.AlbedoColor = new Color(m.AlbedoColor, a);
            if (born >= end) { n.QueueFree(); live.RemoveAt(i); } else live[i] = (n, born, start, end, mats, onGround, basePlace, fileAt);
        }
    }
}
