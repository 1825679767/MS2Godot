using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The field's region skill objects (WorldService m_3a0) and their effects, from OnRegionSkill 0x4C (@0x141720e50,
/// scenestategame.cpp:7718-7749):
/// <list type="bullet">
/// <item>mode 0: CRegionSkillObject::Init (@0x1416f5a20, regionskillobject.cpp:83-207) on the skill's level, motion 0
/// (GetLevelData @0x1407e90a0 is an exact level lookup), then AddRegionSkillObject (@0x141bc32d0);</item>
/// <item>mode 1: RemoveRegionSkillObject (@0x141bc33d0, worldservice_1.cpp:4180-4189): Reset, then the effects fade out over
/// RegionSkillFadeOutDuration;</item>
/// <item>mode 2: StopLoopEffects (@0x1416f6e40, regionskillobject.cpp:294-298): the loop effect hidden by the last hit shows
/// again (see <see cref="RegionSkillObject"/>).</item>
/// </list>
/// The world tick (@0x141bcb830, worldservice_1.cpp:9661-9665) runs UpdateEffects with the server tick. The node goes with the
/// field (the field leave drops every object). Messages that came before the node (the session's log of the field) are
/// replayed on enter.
/// CNifEffect's fade (vfunc_6 @0x14154af40, nifeffectparam.cpp:899-918; vfunc_9 :808-830) ramps material alpha to 0 over
/// <see cref="fadeSeconds"/> (<see cref="EffectInstance.StartFadeOut"/>), except parts with <c>offFadeOut</c>.
/// The view distances (EffectSkipMgr, Table/effectOption.xml of the graphic quality) are from the own player, the camera's
/// actor: a region's spawn or insert does not make a nif or soundEvent part out of view of the owner's kind, and a spawn
/// that made no part fails, so its point waits (<see cref="RegionSkillObject.UpdateEffects"/>).
/// </summary>
public partial class RegionSkills : Node3D, IRegionSkillEffects, ITailEffects
{
    const string EffectArchive = "Resource/Model/Effect";
    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly EffectTable table;
    readonly float fadeSeconds;
    readonly Dictionary<string, EffectScene> scenes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The field's hold on the effect scenes played here (NifCache); null holds nothing.</summary>
    public NifCache.Lease Lease;
    readonly Dictionary<int, List<Node3D>> kept = new();
    // kept handles belonging to another PC or pet (kind 3 or 4), so mid-fight party join/leave updates fx_opacity_group in place
    readonly Dictionary<int, (int OwnerId, int Kind, bool Support)> keptOpacityOwners = new();
    // the sounds of each kept effect: stopped with it (CSoundEventEffect::vfunc_5), left to play on when it is released
    readonly Dictionary<int, List<(int Voice, bool DoNotStop)>> keptSounds = new();
    readonly HashSet<int> looping = new();   // kept effects with a part whose param loops (CEffect m_b2c, the "loop" attribute)
    readonly HashSet<int> loopingScreen = new();   // those with a looping full-screen post effect
    readonly ScreenEffects screen;           // the full-screen post effects, one of each kind (ApplyEffect)
    // each kept effect's attach type 1 nif parts hung on its actor: the parts CNifEffect::vfunc_11 moves to the world on a
    // skill state's release (ReleaseFromState)
    readonly Dictionary<int, List<EffectInstance>> onNode = new();
    // the actor of each effect kept on one (EndEffectsOn)
    readonly Dictionary<int, Node3D> keptOn = new();

    /// <summary>An effect xml's light part (CLightEffect, lighteffectparam.cpp:363-377): it adds its light at its start delay
    /// and the effect's end destroys it (FieldLights.Start / End), as CombatLayer's lights. The light entity is added at Init
    /// (lighteffectparam.cpp:382, AddEntity) and attached only after m_fStartDelay (:384, :401-411); whether the added but
    /// unattached entity already lights is STILL-OPEN, so here the light starts at the delay. On an actor it follows the
    /// node it hangs under (<see cref="LightFollow"/>): it starts at that node's place and moves with it each frame.</summary>
    sealed class LiveLight
    {
        public EffectLightParam Param; public Vec3 Pos; public float Born, Start, End; public FieldLight Light; public int Handle;
        public bool Hidden;   // CLightEffect::vfunc_10(false): the dimmer 0 (lighteffectparam.cpp:451-456)
        public LightFollow Follow;
    }
    readonly List<LiveLight> lights = new();
    public readonly RegionSkillObjects Objects = new();
    /// <summary>Lazily created only when <see cref="Settings.AoeTelegraphProjection"/> is ON; null when OFF (zero nodes, materials, or per-frame work).</summary>
    AoeTelegraphProjector projector;
    internal AoeTelegraphProjector Projector => projector;
    int nextHandle = 1, seed;
    public int Spawned;
    /// <summary>The effect objects made (<see cref="EffectObjectNode"/>), counted in <see cref="Spawned"/> too.</summary>
    public int ObjectsSpawned;
    /// <summary>The field's running fog effects; null where the effects are not a field's (their fog parts then do nothing).</summary>
    public Ms2.Formats.World.FogEffects Fog;

    public RegionSkills(PackSet packs, ModelBuilder builder)
    {
        this.packs = packs; this.builder = builder;
        // the models it hangs are Effect pack nifs, whose textures the client finds under the Effect pack's textures
        // (CFileSystem::FindTexturePath, filesystem.cpp:708-747, over FUN_14039ee50's list, :1354-1363) on any builder
        if (Array.IndexOf(builder.TextureArchives, EffectArchive) < 0) builder.TextureArchives = [.. builder.TextureArchives, EffectArchive];
        table = EffectTable.For(packs);
        fadeSeconds = RegionSkillObjects.FadeOutDuration(packs);
        Name = "RegionSkills";
        screen = new ScreenEffects(this, packs);
    }

    SkillTable Skills => SkillTable.For(packs);

    public override void _EnterTree()
    {
        Settings.CombatOptionsChanged += OnCombatOptionsChanged;
        screen.Enter();
        if (LiveSession.Instance is not { } ls) { PlayOfflineRegionSkill(); return; }
        ls.FieldEffects = this;
        foreach (var m in ls.RegionSkillLog) Apply(m);
        ls.RegionSkillReceived += Apply;
        foreach (var m in ls.OneTimeEffectLog) ApplyOneTime(m);
        ls.OneTimeEffectReceived += ApplyOneTime;
        ls.InvincibleChanged += OnInvincible;
        ls.OwnPlayerBound += OnOwnPlayerBound;
        if (ls.Invincible.Active) OnInvincible(true);   // an invincible time that began before the field was built
    }

    public override void _ExitTree()
    {
        Settings.CombatOptionsChanged -= OnCombatOptionsChanged;
        screen.Leave();
        if (projector != null) TearDownProjector();
        EffectInstance.ForgetCounted();   // the field's effects go with it
        if (LiveSession.Instance is { } ls)
        {
            if (ls.FieldEffects == this) ls.FieldEffects = null;
            ls.RegionSkillReceived -= Apply;
            ls.OneTimeEffectReceived -= ApplyOneTime;
            ls.InvincibleChanged -= OnInvincible;
            ls.OwnPlayerBound -= OnOwnPlayerBound;
        }
        OneTime.Clear();
        invincibleHandle = 0;
        foreach (var l in lights) FieldLights.End(l.Light);
        lights.Clear();
    }

    /// <summary>The field stays for another channel of its map (<see cref="Field.ResetForChannel"/>): the old channel's region
    /// skills and one-time effects stop at once. The own player's effects and the field's own ones play on.</summary>
    internal void ResetForChannel()
    {
        foreach (int id in Objects.Objects.Keys.ToArray())
        {
            projector?.RemoveRegion(id, 0);
            Objects.Remove(id, 0, this);
        }
        OneTime.Stop(this);
    }

    public override void _Process(double delta)
    {
        uint tick = CurrentServerTick;
        if (Objects.Objects.Count > 0) Objects.Update(tick, this);
        if (projector != null) projector.Tick(delta, tick);
        if (Fog is { Count: > 0 }) Fog.Step((float)delta);
        for (int i = lights.Count - 1; i >= 0; i--)   // a start, an end and a following light's move touch the light data
        {
            var l = lights[i];
            l.Born += (float)delta;
            bool due = l.Born >= l.Start && l.Born < l.End;
            if (due && l.Follow != null && l.Follow.Place(out var at))   // FUN_14144b0d0 @0x14144b0d0: the node's world translate
            {
                l.Pos = at;
                if (l.Light != null) FieldLights.Move(l.Light, at);
            }
            if (l.Light == null && due)
            {
                l.Light = FieldLights.Start(l.Param, l.Pos);
                if (l.Hidden) FieldLights.SetDimmer(l.Light, 0);
            }
            if (l.Born >= l.End) { FieldLights.End(l.Light); lights.RemoveAt(i); }
        }
    }

    /// <summary>`MS2_PROBE_REGIONSKILL=SKILL,LEVEL,X,Y,Z` (offline only): the field plays that region skill at the point (MS2
    /// coordinates) from its first frame, as a server's RegionSkill Add would, so effect proofs (the move script's shots)
    /// need no server. The offline clock is then the engine's millisecond tick, so the region skill's objects age.</summary>
    static readonly string OfflineRegionSkill = TestHooks.Env(Hook.PROBE_REGIONSKILL);

    internal Func<uint> ServerTickOf;
    uint CurrentServerTick => ServerTickOf != null ? ServerTickOf() : ServerTick;

    static uint ServerTick => (uint)(LiveSession.Instance?.ServerTick
        ?? (string.IsNullOrEmpty(OfflineRegionSkill) ? 0 : (long)Time.GetTicksMsec()));

    void PlayOfflineRegionSkill()
    {
        if (string.IsNullOrEmpty(OfflineRegionSkill)) return;
        var f = OfflineRegionSkill.Split(',');
        if (f.Length != 5 || !int.TryParse(f[0], out var skill) || !short.TryParse(f[1], out var level)
            || !float.TryParse(f[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            || !float.TryParse(f[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
            || !float.TryParse(f[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
        {
            GD.PushWarning($"{Hook.PROBE_REGIONSKILL}: expected SKILL,LEVEL,X,Y,Z, got {OfflineRegionSkill}");
            return;
        }
        GD.Print($"[region skill] offline: skill {skill} level {level} at ({x}, {y}, {z})");
        Apply(new RegionSkillMessage.Add(int.MaxValue, 0, (int)ServerTick, new[] { new System.Numerics.Vector3(x, y, z) }, skill, level, 0, 0));
    }

    /// <summary>CTriggerService's one-time effects of the field (OnOneTimeEffect 0xF1).</summary>
    public readonly OneTimeEffects OneTime = new();
    int invincibleHandle;

    void ApplyOneTime(OneTimeEffect m) => OneTime.Apply(m.Id, m.Add, m.Name, this);

    /// <summary>PC::FUN_141661370 of the own player (pc.cpp:3409-3428): a start spawns the common resource's
    /// Revival_Invincible on the player and keeps the handle in m_n1060 (a restart overwrites it, the old effect left to run);
    /// the end removes the kept one (FUN_1411a6060).</summary>
    void OnInvincible(bool start)
    {
        if (start)
        {
            string fx = GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource("Revival_Invincible");
            // a restart overwrites the handle and leaves the old effect in kept, running (its loop too), as the client's
            // m_n1060 store does (pc.cpp:3420); with no player node yet the handle stays 0 and the bind spawns it
            invincibleHandle = SpawnOn(fx, LiveSession.Instance?.OwnPlayer, Ms2.Audio.SoundMusicEffectState.CasterSystem);   // kind 0 (pc.cpp:3419)
            return;
        }
        if (invincibleHandle != 0) FadeOut(invincibleHandle, 0);
        invincibleHandle = 0;
    }

    /// <summary>The own player's node came (the MyPC exists in the client whenever FUN_141661370 runs; here the start can come
    /// before the node, between the own FieldAddUser and the bind): a running invincible time without a live effect spawns it.</summary>
    void OnOwnPlayerBound()
    {
        if (LiveSession.Instance is not { Invincible.Active: true }) return;
        if (invincibleHandle != 0 && kept.TryGetValue(invincibleHandle, out var nodes) && nodes.Exists(n => IsInstanceValid(n))) return;
        OnInvincible(true);
    }

    /// <summary>One OnRegionSkill message.</summary>
    public void Apply(RegionSkillMessage m)
    {
        switch (m)
        {
            case RegionSkillMessage.Add a:
            {
                var pts = a.Points.Select(p => new Vec3(p.X, p.Y, p.Z)).ToArray();
                uint tick = CurrentServerTick;
                var o = RegionSkillObject.Init(a.Id, a.OwnerId, pts, Skills.RegionMotion(a.SkillId, a.Level), a.RotX, a.RotY,
                    (uint)a.StartTick, !OptimalHidden(a.OwnerId), tick, this, support: Skills.IsSupportRegion(a.SkillId, a.Level));   // CRegionSkillObject::Init (:104): COptimizer::FUN_14161ce60(owner) == 0
                if (o != null && Objects.Add(o))
                {
                    if (Settings.AoeTelegraphProjection) TryProjectRegion(o, tick);
                    if (LiveSession.LiveCheck)
                        GD.Print($"live: region {a.Id} owner kind {o.OwnerKind}: {o.Effects.Count} kept, {o.Pending.Count} pending, " +
                            $"{o.Waiting.Count} waiting, {PartsOutOfView} part(s) out of view so far, viewer {ViewerDistance(pts):F0} away");
                }
                break;
            }
            case RegionSkillMessage.Remove r:
                projector?.RemoveRegion(r.Id, fadeSeconds);
                Objects.Remove(r.Id, fadeSeconds, this);
                break;
            case RegionSkillMessage.StopLoop l:   // OnRegionSkill mode 2 (scenestategame.cpp:7743-7748): StopLoopEffects
                if (Objects.Objects.TryGetValue(l.Id, out var o2))
                {
                    o2.StopLoopEffects(this);
                    if (projector != null && projector.HasRegion(l.Id) && string.IsNullOrEmpty(o2.Attr.MotionEffect))
                        projector.SetRegionVisible(l.Id, true);
                }
                break;
        }
    }

    /// <summary>The region hits whose hit effect played (<see cref="PlayHit"/>).</summary>
    public int HitEffectsPlayed;

    /// <summary>
    /// OnRegionSkillDamage (0x3D mode 5, scenestategame.cpp:7766-7776): the region skill object of the id, when there is one,
    /// plays its hit effect (<see cref="RegionSkillObject.PlayHitEffect"/>) before the targets are read, so with no target
    /// too. It runs as the packet is read, in order with the region's add and remove (<see cref="Apply"/>): a server can
    /// send the add, the damage and the remove together.
    /// </summary>
    /// <returns>What it played, for the log: the effect, or why nothing.</returns>
    public string PlayHit(int regionId)
    {
        if (!Objects.Objects.TryGetValue(regionId, out var o)) return "none (no region of the id)";
        if (projector != null && projector.HasRegion(regionId))
        {
            projector.OnDetonate(regionId);
            if (string.IsNullOrEmpty(o.Attr.MotionEffect)) projector.SetRegionVisible(regionId, false);
        }
        int refused = PartsOutOfView;
        o.PlayHitEffect(this);
        HitEffectsPlayed++;
        refused = PartsOutOfView - refused;
        var e = o.Attr.SplashInvokeEffect;
        if (string.IsNullOrEmpty(e)) return "none (no splashInvokeEffect)";
        if (!o.Local && !o.Attr.IgnoreOptimalHideCastEffect) return "none (not the own region)";
        if (!LiveSession.LiveCheck) return e;   // the line below is only printed in a live check
        return $"{e} at {o.Points.Length} point(s), owner kind {o.OwnerKind}, {refused} part(s) out of view, viewer {ViewerDistance(o.Points):F0} away"
            + (Has(e) ? "" : " (no such effect xml)");
    }

    public bool Has(string effect) => table.Get(effect) != null;

    public int Spawn(string effect, Xform at, bool always, int randomIndex)
    {
        int h = nextHandle;
        var nodes = Play(effect, at, true, h, randomIndex: (uint)randomIndex);
        if (nodes == null) return 0;
        nextHandle++;
        kept[h] = nodes;
        return h;
    }

    public void Insert(string effect, Xform at, bool always, int randomIndex) => Play(effect, at, false, 0, randomIndex: (uint)randomIndex);

    int areaEffect;   // CEffectService::m_nAreaEffect

    /// <summary>
    /// The field's area effect (its map effect, a field effect event's or a weather property's): CEffectService::OnTick
    /// (effectservice.cpp:2353-2380) inserts it like any effect, for the world's effect root with kind 0 and the no-cull flag,
    /// after the one before is stopped (FUN_1411a7e80 :1934-1966 calls FUN_1411a6060). So every part plays: the monochrome of
    /// the rain, snow and desaturated maps, the shimmer of the underwater maps, the screen mask of maps 80000014 and 80000015. Its
    /// weather part is the sky object, <see cref="FieldWeather"/>'s. Null or an unknown effect only stops the one before.
    /// </summary>
    public void PlayAreaEffect(string effect)
    {
        if (areaEffect != 0) FadeOut(areaEffect, 0);
        areaEffect = string.IsNullOrEmpty(effect) ? 0 : Spawn(effect, Identity, false, 0);
    }

    /// <summary>The view distance table of the graphic quality (FieldAudio's, read once per data).</summary>
    Ms2.Formats.World.EffectSkipTable Skip => FieldAudio.EffectSkip(packs);

    /// <summary>The camera actor's place the view tests measure from (EffectView.Viewer); a check gives its own.</summary>
    internal Func<System.Numerics.Vector3?> ViewerOf;

    System.Numerics.Vector3? Viewer => ViewerOf != null ? ViewerOf() : Ms2Godot.Net.EffectView.Viewer;

    static System.Numerics.Vector3 N(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    /// <summary>A part's root in the world: the effect's transform applied to the part's translate (CNifEffect::vfunc_8, the
    /// root's world translate, nifeffectparam.cpp:936-939).</summary>
    static Vec3 PartPlace(Xform world, Ms2.Formats.World.EffectPart part) => world.Apply(new Vec3(part.Translate[0], part.Translate[1], part.Translate[2]));

    /// <summary>Where a part's view test is taken: a vibrate part at the target's place (CreateEffect, effectservice.cpp:316-319:
    /// the object's translate, else the transform's), the others at their own world place.</summary>
    static Vec3 TestPlace(Xform world, Ms2.Formats.World.EffectPart part) =>
        part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeVibrate ? world.T : PartPlace(world, part);

    /// <summary>The viewer's distance to the first point, for the log; -1 without a viewer.</summary>
    float ViewerDistance(Vec3[] pts) =>
        pts.Length > 0 && Viewer is { } eye ? System.Numerics.Vector3.Distance(eye, N(pts[0])) : -1;

    public bool ShouldSkipByView(string effect, int kind, Vec3 at) =>
        kind != 0 && Skip is { } t && t.ShouldSkipByView(table.Get(effect), kind, N(at), Viewer);

    /// <summary>The spawns, the inserts and the parts the view distances refused (for the checks).</summary>
    public int PartsOutOfView;
    /// <summary>The parts one play makes (<see cref="Ms2.Formats.World.EffectRandom.PlayList"/>), kept between plays.</summary>
    readonly List<Ms2.Formats.World.EffectPart> playParts = new();

    /// <summary>A region skill's kept effect with its owner's object kind (regionskillobject.cpp:118-124).</summary>
    public int Spawn(string effect, Xform at, bool always, int randomIndex, int casterKind) =>
        Spawn(effect, at, always, randomIndex, casterKind, danger: false);

    /// <summary>A region skill's kept effect with its owner's object kind and hostility flag.</summary>
    public int Spawn(string effect, Xform at, bool always, int randomIndex, int casterKind, bool danger) =>
        Spawn(effect, at, always, randomIndex, casterKind, danger, EffectOpacityGroup.Full);

    /// <summary>A region skill's kept effect with its owner's object kind, hostility flag and opacity group.</summary>
    public int Spawn(string effect, Xform at, bool always, int randomIndex, int casterKind, bool danger, EffectOpacityGroup opacityGroup)
    {
        int h = nextHandle;
        var nodes = Play(effect, at, true, h, null, casterKind, (uint)randomIndex, danger: danger, opacityGroup: opacityGroup,
            suppressOnGround: projector != null && projector.HasRegion(randomIndex));
        if (nodes == null) return 0;
        nextHandle++;
        kept[h] = nodes;
        return h;
    }

    /// <summary>A region skill's one-shot effect with its owner's object kind (regionskillobject.cpp:238-249).</summary>
    public void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind) =>
        Play(effect, at, false, 0, null, casterKind, (uint)randomIndex);

    /// <summary>A region skill's one-shot effect with its owner's object kind and hostility flag.</summary>
    public void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind, bool danger) =>
        Play(effect, at, false, 0, null, casterKind, (uint)randomIndex, danger: danger);

    /// <summary>A region skill's one-shot effect with its owner's object kind, hostility flag and opacity group.</summary>
    public void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind, bool danger, EffectOpacityGroup opacityGroup) =>
        Play(effect, at, false, 0, null, casterKind, (uint)randomIndex, danger: danger, opacityGroup: opacityGroup);

    /// <summary>The object kind of an object id in the live field (<see cref="LiveSession.ObjectKind"/>), 0 offline; a check gives its own.</summary>
    internal Func<int, int> ObjectKindOf;
    public int ObjectKind(int objectId) => ObjectKindOf != null ? ObjectKindOf(objectId) : LiveSession.Instance?.ObjectKind(objectId) ?? 0;

    /// <summary>Whether the object id is a hostile NPC in the live field (<see cref="LiveSession.IsHostileOwner"/>), false offline; a check gives its own.</summary>
    internal Func<int, bool> IsHostileOwnerOf;
    public bool IsHostileOwner(int objectId) => IsHostileOwnerOf != null ? IsHostileOwnerOf(objectId) : LiveSession.Instance?.IsHostileOwner(objectId) ?? false;

    /// <summary>COptimizer::FUN_14161ce60(owner) != 0 (<see cref="LiveSession.OptimalHidden"/>); a check gives its own.</summary>
    internal Func<int, bool> OptimalHiddenOf;

    /// <summary>Whether the optimizer hides <paramref name="objectId"/> (COptimizer::FUN_14161ce60, optimizer.cpp:559-573).</summary>
    public bool OptimalHidden(int objectId) => OptimalHiddenOf != null ? OptimalHiddenOf(objectId) : LiveSession.Instance?.OptimalHidden(objectId) == true;

    /// <summary>Party / other-player opacity group for <paramref name="ownerId"/> in the live field (<see cref="LiveSession.EffectOpacityGroup"/>), Full offline.</summary>
    public EffectOpacityGroup OpacityGroup(int ownerId, bool support) => LiveSession.Instance?.EffectOpacityGroup(ownerId, support) ?? EffectOpacityGroup.Full;

    /// <summary>FUN_1411a49c0 with an actor target (m_nKind 0, SetActor): a kept effect on the actor; its handle, or 0 when it
    /// did not spawn. Its nif parts follow the actor except attach type 0 ones, which start at its node in the world
    /// (CombatLayer.ActorPlace); soundMusic parts play for <paramref name="casterKind"/> (SoundMusicEffectState).
    /// With <paramref name="noCull"/> the target's m_b30 is set: its nif parts are never out of view (CNifEffect::vfunc_3,
    /// nifeffectparam.cpp:762, and IsOutOfView's row 1, effectskipmgr.cpp:138); its sound, swoosh and random parts still are.
    /// The client sets it on the buffs' keep and overlap keep effects (AdditionalCli::PlayKeepEffect and FUN_14096ca80,
    /// additionalcli_1.cpp:347, :403); its other setters are kind 0 targets, never out of view anyway (the camera actor's
    /// effect FUN_1411a8cb0 and the area effects, effectservice.cpp:2173, :2363, :2377), and the job sound emotion
    /// (stateidle.cpp:720), which is not ported.
    /// <paramref name="points"/> is the request's point list (m_pIds): only with one are lightning parts made
    /// (<see cref="LightningEffect"/>).
    /// Its light parts follow the node they hang under (<see cref="LightFollow"/>).</summary>
    public int SpawnOn(string effect, Node3D actor, int casterKind, bool noCull = false, LightningPoints points = null, bool ownerHidden = false, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full, RibbonPoints ribbon = null)
    {
        if (actor == null || !IsInstanceValid(actor)) return 0;
        int h = nextHandle;
        var nodes = Play(effect, Identity, true, h, actor, casterKind, noCull: noCull, points: points, ownerHidden: ownerHidden, danger: danger, opacityGroup: opacityGroup, ribbon: ribbon);
        if (nodes == null) return 0;
        nextHandle++;
        kept[h] = nodes;
        keptOn[h] = actor;
        return h;
    }

    /// <summary>A model nif of the Effect archive (<paramref name="asset"/>, a row asset path) hung on <paramref name="actor"/>'s
    /// own root and kept (its handle, 0 when the file is missing) until <see cref="FadeOut"/>: the instrument row's asset of
    /// StatePlayInstrument (CNifLoadingService::Load of FUN_140cc2ba0("Effect", asset), AttachChild under the owner entity's
    /// scene root and Update(0), stateplayinstrumentdata.cpp:282-298). It is no effect part: no effect xml, no lod tags; its
    /// active controllers loop while it hangs (nothing starts the others: <see cref="TimeCtl.Runs"/>). The scene is the field's
    /// (one load per file); the instance is made once per hang.</summary>
    public int HangModel(string asset, Node3D actor)
    {
        if (string.IsNullOrEmpty(asset) || actor == null || !IsInstanceValid(actor) || !IsInsideTree()) return 0;
        var sc = ModelScene(EffectArchive, asset);
        if (sc == null) return 0;
        var fx = new EffectInstance(sc, builder, 1e7f, seed++);
        using (var fxName = new StringName("InstrumentModel_" + seed)) fx.Name = fxName;
        actor.AddChild(fx);
        int h = nextHandle++;
        kept[h] = new List<Node3D> { fx };
        keptOn[h] = actor;
        Spawned++;
        return h;
    }

    /// <summary>A model nif of any archive (<paramref name="archive"/>, its lower case <paramref name="entry"/>) placed
    /// under the field's world effect root (CEffectService::GetLeastLoadedRoot) at <paramref name="worldPos"/> (Godot
    /// world space) turned by <paramref name="yawDeg"/> (MS2 z-yaw in degrees), kept until <see cref="FadeOut"/>:
    /// StateFishing::EquipRod's chair nif (statefishingdata.cpp:502-527). It ends with its <paramref name="owner"/>'s other
    /// effects (<see cref="EndEffectsOn"/>).</summary>
    public int SpawnWorldModel(string archive, string entry, Vector3 worldPos, float yawDeg, Node3D owner = null)
    {
        if (string.IsNullOrEmpty(archive) || string.IsNullOrEmpty(entry) || !IsInsideTree()) return 0;
        var sc = ModelScene(archive, entry);
        if (sc == null) return 0;
        var fx = new EffectInstance(sc, builder, 1e7f, seed++)
        {
            FileSpace = Transform3D.Identity,
            Transform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(yawDeg)), GlobalTransform.AffineInverse() * worldPos),
        };
        using (var fxName = new StringName("WorldModel_" + seed)) fx.Name = fxName;
        AddChild(fx);
        int h = nextHandle++;
        kept[h] = new List<Node3D> { fx };
        if (owner != null) keptOn[h] = owner;
        Spawned++;
        return h;
    }

    /// <summary>Updates the yaw of a kept world model in place (StateFishing::vfunc_3 chair turn when facing the guide,
    /// statefishingdata.cpp:290-295). Zero allocations.</summary>
    public void SetKeptYaw(int handle, float yawDeg)
    {
        if (!kept.TryGetValue(handle, out var nodes)) return;
        var basis = new Basis(Vector3.Up, Mathf.DegToRad(yawDeg));
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (IsInstanceValid(n)) n.Transform = new Transform3D(basis, n.Transform.Origin);
        }
    }

    Node3D ITailEffects.LinkRoot => this;
    /// <summary><see cref="ITailEffects.SpawnOn"/>: the kept effect with no other request field.</summary>
    public int SpawnOn(string effect, Node3D actor, int casterKind) => SpawnOn(effect, actor, casterKind, noCull: false);

    static readonly Xform Identity = new(new Vec3(0, 0, 0), new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, 1);

    /// <summary>Whether a kept effect's handle still names live parts (for the live checks).</summary>
    public bool IsKept(int handle) => kept.ContainsKey(handle);

    /// <summary>Whether a kept effect's handle still has a part that draws: a part that ended by itself (its life ran out, or it was
    /// freed with the effect layer) leaves its handle in the table, so <see cref="IsKept"/> stays true after it. No allocation.</summary>
    public bool IsKeptLive(int handle)
    {
        if (!kept.TryGetValue(handle, out var nodes)) return false;
        for (int i = 0; i < nodes.Count; i++)
            if (IsInstanceValid(nodes[i]) && !nodes[i].IsQueuedForDeletion()) return true;
        return false;
    }

    /// <summary>Whether a kept effect's handle has a looping part (CEffect m_b2c), including 0%-skipped visual loops.</summary>
    internal bool IsLooping(int handle) => looping.Contains(handle) || loopingScreen.Contains(handle);

    /// <summary>Tags a kept handle with its remote owner (kind 3 or 4) so mid-fight party join/leave updates its
    /// <c>fx_opacity_group</c> in place with zero per-frame work and zero material duplication.</summary>
    public void TagOpacityOwner(int handle, int ownerId, int kind, bool support)
    {
        if (handle != 0 && ownerId != 0 && kind is 3 or 4 && kept.ContainsKey(handle))
            keptOpacityOwners[handle] = (ownerId, kind, support);
    }

    /// <summary>Updates the opacity group of every active visual node under <paramref name="handle"/> in place (zero
    /// material duplication, zero allocations).</summary>
    public void SetOpacityGroup(int handle, EffectOpacityGroup opacityGroup)
    {
        if (!kept.TryGetValue(handle, out var nodes)) return;
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (!IsInstanceValid(n)) continue;
            if (n is EffectInstance fx) fx.SetOpacityGroup(opacityGroup);
            else if (n is SwooshEffect sw) sw.SetOpacityGroup(opacityGroup);
            else if (n is BeamEffect be) be.SetOpacityGroup(opacityGroup);
            else if (n is LightningEffect le) le.SetOpacityGroup(opacityGroup);
            else if (n is RibbonEffect rb) rb.SetOpacityGroup(opacityGroup);
        }
    }

    /// <summary>Re-evaluates opacity groups on all active region skills and remote-owned kept effects when party membership
    /// changes mid-fight. Event-driven only (0 per-frame work, 0 material duplication).</summary>
    public int RefreshPartyOpacity(Func<int, int, bool, EffectOpacityGroup> classify)
    {
        int changed = Objects.RefreshOpacityGroups(this);
        if (classify != null && keptOpacityOwners.Count > 0)
            foreach (var (h, info) in keptOpacityOwners)
                SetOpacityGroup(h, classify(info.OwnerId, info.Kind, info.Support));
        return changed;
    }

    /// <summary>
    /// A kept effect let go of with no release, as the client's InsertEffect keeps no id (the spawn-then-release inserts):
    /// its parts play to their own ends where they are, those on the actor on it. A looping part stops the whole effect at
    /// once, as a release would (<see cref="ReleaseFromState"/>). A looping full-screen post effect is taken back: the client
    /// makes none for such an insert (<see cref="Ms2.Formats.World.EffectPostParam.Makes"/>), and the one it replaced runs on.
    /// </summary>
    public void Release(int handle)
    {
        if (loopingScreen.Remove(handle) && kept.TryGetValue(handle, out var made))
            foreach (var n in made) screen.TakeBack(n);
        if (looping.Contains(handle)) { FadeOut(handle, 0); return; }
        kept.Remove(handle);
        keptOn.Remove(handle);
        keptOpacityOwners.Remove(handle);
        keptSounds.Remove(handle);
        onNode.Remove(handle);
    }

    /// <summary>
    /// CEffectService::FUN_1411a69e0 (@0x1411a69e0, effectservice.cpp:1510-1528), called only by StateSkill::vfunc_5
    /// (stateskill.cpp:521-524) for the skill state's motion and tag effects: each part's vfunc_11 runs in order. A part whose
    /// param loops returns 0 (CEffect::vfunc_11 and CNifEffect::vfunc_11 for m_b2c, effectservice.cpp:427-431,
    /// nifeffectparam.cpp:948-949), which stops the whole effect at once (FUN_1411a6060). Otherwise CNifEffect::vfunc_11
    /// (@0x14154b1b0, nifeffectparam.cpp:946-967) takes an attach type 1 part (attachToNode or attachType Node) still before
    /// its start + duration (m_dStartTime is the spawn plus startDelay, effectservice.cpp:365) off its node: a new node at the
    /// node's world transform now holds it under the world effect root (GetLeastLoadedRoot), so it plays on in place and no
    /// longer follows the actor. Types 0 and 2-4 stay as they are. The parts play to their own ends and the handle goes.
    /// </summary>
    public void ReleaseFromState(int handle)
    {
        if (IsLooping(handle)) { FadeOut(handle, 0); return; }
        if (onNode.Remove(handle, out var parts))
            foreach (var fx in parts)
                if (IsInstanceValid(fx) && !fx.Finished && fx.IsInsideTree() && fx.GetParent() is { } host && host != this)
                    fx.MoveUnder(this);   // its world place kept; an onGround root's snap goes on from there
        kept.Remove(handle);
        keptOn.Remove(handle);
        keptOpacityOwners.Remove(handle);
        keptSounds.Remove(handle);
    }

    /// <summary>FUN_1411a68f0 on a kept effect: its nif parts shown or hidden (CNifEffect SetAppCulled(!visible)), its lights at
    /// their dimmer or 0 (CLightEffect); sound parts have no vfunc_10 and play on.</summary>
    public void SetVisible(int handle, bool visible)
    {
        bool suppressOnGround = projector != null && IsProjectedHandle(handle);
        if (kept.TryGetValue(handle, out var nodes))
            foreach (var n in nodes)
                if (IsInstanceValid(n)) n.Visible = visible && !(suppressOnGround && n is EffectInstance { IsOnGround: true });
        foreach (var l in lights)
        {
            if (l.Handle != handle || l.Hidden == !visible) continue;
            l.Hidden = !visible;
            if (l.Light != null) FieldLights.SetDimmer(l.Light, visible ? l.Param.Dimmer : 0);
        }
    }

    /// <summary>
    /// CEffectService::FUN_1411a6060 (stop, <paramref name="seconds"/> &lt;= 0, effectservice.cpp:1445-1461) / FUN_1411a67f0
    /// (fade, <paramref name="seconds"/> &gt; 0, :1480-1492):
    /// <list type="bullet">
    /// <item>Stop (<c>vfunc_5</c>): non-looping nif parts with <c>notForceStop="1"</c> run <c>CNifEffect::vfunc_11</c>
    /// (@0x14154aef0, nifeffectparam.cpp:888-893, :946-966) and play to their natural end (attach type 1 parts split onto this
    /// world root keeping their world transform); looping or force-stoppable parts stop at once.</item>
    /// <item>Fade (<c>vfunc_6</c>): nif parts ramp material alpha to 0 over <paramref name="seconds"/> via
    /// <see cref="EffectInstance.StartFadeOut"/> (ignored when <c>offFadeOut</c> is set, nifeffectparam.cpp:899-918); other
    /// part types inherit <c>CEffect::vfunc_6</c> -&gt; <c>vfunc_5</c> (effectservice.cpp:385-389) and stop at once.</item>
    /// <item>Sounds stop via <c>FieldAudio.StopEffectSound</c> (10 s delay for <c>doNotStop</c>); the full-screen post effects end by their
    /// own fade out.</item>
    /// </list>
    /// </summary>
    public void FadeOut(int handle, float seconds)
    {
        looping.Remove(handle);
        loopingScreen.Remove(handle);
        onNode.Remove(handle);
        keptOn.Remove(handle);
        keptOpacityOwners.Remove(handle);
        if (keptSounds.Remove(handle, out var sounds))
            foreach (var (voice, doNotStop) in sounds) FieldAudio.Instance?.StopEffectSound(voice, doNotStop);
        // CLightEffect does not override vfunc_6: both stop and fade end it at once (CEffect::vfunc_6 -> vfunc_5)
        foreach (var l in lights)
            if (l.Handle == handle) l.End = Math.Min(l.End, l.Born);
        Fog?.Stop(handle);
        if (!kept.Remove(handle, out var nodes)) return;
        foreach (var n in nodes)
        {
            if (!IsInstanceValid(n)) continue;
            if (ScreenEffects.RequestEnd(n)) continue;   // a post effect ends by its own fade out
            if (seconds <= 0)
            {
                if (n is EffectInstance fx && NifEffectFade.SurvivesStop(fx.NotForceStop, fx.LoopPart))
                {
                    if (fx.AttachNode && !fx.Finished && fx.IsInsideTree() && fx.GetParent() is { } host && host != this)
                        fx.MoveUnder(this);
                    continue;
                }
                if (n is EffectObjectNode eo && NifEffectFade.SurvivesStop(eo.NotForceStop, eo.LoopPart))
                {
                    if (eo.AttachNode && !eo.Finished && eo.IsInsideTree() && eo.GetParent() is { } host && host != this)
                        eo.MoveUnder(this);
                    continue;
                }
                n.QueueFree();
                continue;
            }
            if (n is EffectInstance fxi) { fxi.StartFadeOut(seconds); continue; }
            if (n is EffectObjectNode eoi) { eoi.StartFadeOut(seconds); continue; }
            n.QueueFree();
        }
    }

    /// <summary>Ends every effect kept on <paramref name="layer"/> or a node under it, as the field's end does: its sounds, lights and
    /// all its parts, those it has in the world too (attach type 0, <c>notForceStop</c>). For a layer that leaves a field that stays.</summary>
    public void EndEffectsOn(Node layer)
    {
        var ending = new List<int>();
        foreach (var (h, actor) in keptOn)
            if (!IsInstanceValid(actor) || actor == layer || layer.IsAncestorOf(actor)) ending.Add(h);
        foreach (int h in ending)
        {
            var nodes = kept.GetValueOrDefault(h);
            FadeOut(h, 0);
            if (nodes == null) continue;
            foreach (var n in nodes)
                if (IsInstanceValid(n) && n is EffectInstance or EffectObjectNode && !n.IsQueuedForDeletion()) n.QueueFree();
        }
    }

    static readonly bool FxTrace = TestHooks.Env(Hook.LIVE_FX_TRACE) == "1";

    /// <summary>The effect xml's parts at a Gamebryo world transform: nif parts through the effect scene runtime (startDelay,
    /// duration; a looping part stays until it is faded), light parts through FieldLights, sound events at the point, soundMusic parts for <paramref name="casterKind"/>. Null
    /// when the xml is missing.
    /// A nif, soundEvent or vibrate part out of view of the camera's actor for <paramref name="casterKind"/>
    /// (<see cref="Ms2.Formats.World.EffectSkipTable.PartOutOfView"/>, at the part's world place; a vibrate part at the
    /// target's, the actor's place else the request's) is not made, and null comes
    /// back when no part is made (InsertEffect's nCount 0, effectservice.cpp:1288-1289): each top level part refused by
    /// CEffectParam::vfunc_7's filters (<see cref="Ms2.Formats.World.EffectPart.SkippedFor"/>) or by the view. Kind 0 (the
    /// triggers, reactors, lift markers, the invincible effect) is never out of view. A nif part whose lodSkipLevel is above the
    /// effect step (<see cref="Ms2.Formats.World.EffectLod.PartSkipped"/>) is not made and does not count. The per-name count
    /// limit (EffectSkipMgr::CanPlay / AddCount, effectskipmgr.cpp:304-337, from Table/effectLimitCount.xml) limits nothing:
    /// both data sets have &lt;default maxcount="0"/&gt;, &lt;adaptive baseframe="0"/&gt; and no &lt;effects&gt; unit, and CanPlay
    /// lets every name play when neither is above 0. A random part makes one child (<see cref="Ms2.Formats.World.EffectRandom.PlayList"/>: the
    /// target's m_nRandomIndex <paramref name="randomIndex"/>, a region skill's object id, else the weighted pick on
    /// EffectRandom.Tick), and counts as made when that child is made and passes the random part's own view test.
    /// <paramref name="noCull"/>: the target's m_b30 (<see cref="SpawnOn"/>), no nif part is out of view.
    /// <paramref name="ownerHidden"/>: the owner is hidden by the optimizer (NoticeMessage::CanShow with the target's m_b31 unset):
    /// a part without ignoreOptimize is refused (<see cref="Ms2.Formats.World.EffectOwner.OptimalHidden"/>).
    /// A lightning part is made only with the request's point list <paramref name="points"/> (LightningEffect::vfunc_3 is
    /// false without one, so CreateEffect makes nothing and the part does not count); it has no view test.</summary>
    List<Node3D> Play(string xml, Xform at, bool keep, int handle, Node3D actor = null,
        int casterKind = Ms2.Audio.SoundMusicEffectState.CasterSystem, uint randomIndex = 0, bool noCull = false,
        LightningPoints points = null, bool ownerHidden = false, bool danger = false, EffectOpacityGroup opacityGroup = EffectOpacityGroup.Full,
        bool suppressOnGround = false, RibbonPoints ribbon = null)
    {
        var all = table.Get(xml);
        if (all == null) return null;
        bool skipVisual = EffectOpacityOptions.ShouldSkipVisualSpawn(opacityGroup, Settings.PartyEffectOpacity, Settings.OtherEffectOpacity, Settings.KeepPartySupportZones);
        var owner = EffectOwners.Of(casterKind, actor);
        if (ownerHidden) owner = owner with { OptimalHidden = true };
        var parts = Ms2.Formats.World.EffectRandom.PlayList(all, randomIndex, Ms2.Formats.World.EffectRandom.Tick, playParts, owner);
        bool ownLight = EffectInstance.Glowing.On && Ms2.Formats.World.EffectGlow.OwnLight(parts, owner);   // no glow light beside a light part it plays
        var skipTable = casterKind != 0 ? Skip : null;   // kind 0 is never out of view (IsOutOfView, effectskipmgr.cpp:136)
        System.Numerics.Vector3? eye = skipTable != null ? Viewer : null;
        // an effect on an actor: the nif parts but attach type 0 ones are its children (they follow it), at in the actor's
        // own space; sounds take its place at the spawn, lights follow their node (LightFollow)
        Xform world = at;
        if (actor != null)
        {
            var g = actor.GlobalPosition;
            world = new Xform(new Vec3(g.X, -g.Z, g.Y), at.R, at.S);
        }
        // the refusals first, so an effect that makes no part changes nothing (InsertEffect's nCount 0, effectservice.cpp:1288-1289)
        int made = 0;
        foreach (var part in parts)
        {
            if (part.SkippedFor(owner)) continue;
            if (eye != null && (skipTable.PartOutOfView(part, casterKind, N(TestPlace(world, part)), eye, noCull)
                    || part.RandomParent >= 0 && skipTable.RandomOutOfView(all[part.RandomParent], casterKind, N(PartPlace(world, part)), eye)))
            { PartsOutOfView++; continue; }
            // lodSkipLevel above the effect step: CNifEffect::vfunc_3 is false (nifeffectparam.cpp:768-771), the part does not count
            if (part.Type == "nif" && (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step) || part.ReferCount(casterKind) == -1)) continue;   // and a count of -1 (:675-678)
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeSwoosh && (actor == null || SwooshOutOfView(part, actor, casterKind, eye))) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeLightning && (actor == null || !LightningEffect.Makes(all, part, points))) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeBeam && (actor == null || !BeamEffect.Makes(all, part, points))) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeRibbon && (actor == null || !RibbonEffect.Makes(all, part, ribbon))) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeVibrate && !CameraShakes.Makes(all, part, owner)) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeFog && !Ms2.Formats.World.FogEffects.Makes(part, keep)) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeChaosLight && (actor == null || part.ChaosLight == null)) continue;
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeTextureOverride && !Ms2.Formats.World.EffectTextureOverride.Makes(part, actor != null)) continue;
            // a cameraMove part is refused for another PC's effect (CCameraMoveEffectParam::vfunc_7 @0x140afeb90)
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeCameraMove && !Ms2.Formats.World.EffectCameraMoveParam.Makes(part, owner)) continue;
            // a full-screen post effect too (CPostEffectParam::vfunc_7 @0x140dbcf00)
            if (part.Post != null && !Ms2.Formats.World.EffectPostParam.Makes(part, owner, keep)) continue;
            made++;
        }
        if (made == 0 && all.Count > 0) return null;
        var nodes = new List<Node3D>();
        foreach (var part in parts)
        {
            if (part.SkippedFor(owner)) continue;   // CEffectParam::vfunc_7 (effectservice.cpp:245-259)
            if (FxTrace && part.RandomParent >= 0)
                GD.Print($"fx: random {xml} part {part.RandomParent} -> {part.FilePath ?? part.SoundEvent ?? part.Type} (index {randomIndex}, tick {Ms2.Formats.World.EffectRandom.Tick}) at {Time.GetTicksMsec()}");
            // a nif part out of view is not made (CNifEffect::vfunc_3, nifeffectparam.cpp:757-766), a random part's chosen child
            // too (CreateEffect, randomeffectparam.cpp:174), nor a child out of its random part's view; a sound event's own test
            // is FieldAudio's (SoundEventOutOfView). The pre-pass above counted these.
            if (eye != null && (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeNif && skipTable.PartOutOfView(part, casterKind, N(PartPlace(world, part)), eye, noCull)
                    || part.RandomParent >= 0 && skipTable.RandomOutOfView(all[part.RandomParent], casterKind, N(PartPlace(world, part)), eye)))
                continue;
            if (part.Type == "soundEvent" && part.SoundEvent != null)
            {
                int voice = FieldAudio.Instance?.PlayEffectSound(part, owner, FieldBuilder.ToGodotPoint(world.T), actor) ?? 0;
                if (keep && voice != 0)
                {
                    if (!keptSounds.TryGetValue(handle, out var sounds)) keptSounds[handle] = sounds = new();
                    sounds.Add((voice, part.DoNotStop));
                }
                continue;
            }
            if (part.Type == "light" && part.Light != null)
            {
                if (skipVisual) { if (keep && part.Loop) looping.Add(handle); continue; }
                // on an actor: under its named node, else its model root, followed each frame (CLightEffect::vfunc_3 @0x14144a2d0,
                // lighteffectparam.cpp:338-347); else at EffectLightParam.PlaceAt
                var follow = actor != null ? LightFollow.On(actor, part) : null;
                if (follow == null || !follow.Place(out var pos)) pos = part.Light.PlaceAt(world.T, part.Translate);
                float dur = part.Loop ? 1e7f : part.Duration > 0 ? part.Duration : 0.6f;
                lights.Add(new LiveLight { Param = part.Light, Pos = pos, Start = part.StartDelay, End = part.StartDelay + dur, Handle = keep ? handle : 0, Follow = follow });
                if (keep && part.Loop) looping.Add(handle);
                continue;
            }
            if (string.Equals(part.Type, "soundMusic", StringComparison.OrdinalIgnoreCase))
            {
                FieldAudio.Instance?.PlayEffectSoundMusic(part, casterKind);
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeVibrate)
            {
                // CreateEffect's view test at the target's place (effectservice.cpp:316-330), counted by the pre-pass above
                if (eye != null && skipTable.PartOutOfView(part, casterKind, N(world.T), eye)) continue;
                CameraShakes.Play(all, part, owner);   // the camera shake (CVibrateEffect::vfunc_3)
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeFog)
            {
                Fog?.Start(part, keep ? handle : 0);   // the field's depth fog (CFogEffect::vfunc_3 @0x141220d90); no view test, no node
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeCameraMove)
            {
                // the camera nif path on the field camera (CCameraMoveEffect::vfunc_3 @0x140afec50); no node of its own
                CameraMoveEffect.Play(part, owner);
                continue;
            }
            if (skipVisual) { if (keep && part.Loop) looping.Add(handle); continue; }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeChaosLight)
            {
                // the rim light on the actor's character meshes (ChaosLightEffect::vfunc_3: none without an owner)
                if (ChaosLightEffect.Make(part, actor) is not { } cl) continue;
                actor.AddChild(cl);
                if (keep) nodes.Add(cl);
                if (keep && part.Loop) looping.Add(handle);
                Spawned++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeTextureOverride)
            {
                // the texture on the actor's character meshes (TextureOverrideEffect::vfunc_3 @0x14184b840: none without an owner)
                if (TextureOverrideEffect.Make(part, actor, builder) is not { } to) continue;
                actor.AddChild(to);
                if (keep) nodes.Add(to);
                if (keep && part.Loop) looping.Add(handle);
                Spawned++;
                continue;
            }
            bool isDanger = Ms2.Formats.Options.ReadabilityOptions.IsEnemyDanger(casterKind, danger);
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeSwoosh)
            {
                // CSwooshEffect on the actor (none on a place, swoosheffectparam.cpp:293-295), tested once made on the swoosh
                // row (effectservice.cpp:335-343); a loop keeps it until the effect is stopped
                if (actor == null || SwooshOutOfView(part, actor, casterKind, eye)) continue;
                if (SwooshEffect.Make(all, part, actor, casterKind, builder, Scene, danger: isDanger, opacityGroup: opacityGroup) is not { } sw) continue;
                actor.AddChild(sw);
                if (keep) nodes.Add(sw);
                if (keep && part.Loop) looping.Add(handle);
                Spawned++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeLightning)
            {
                // the strip in the world on the request's points; the scene node (the actor here) must be there (:183)
                if (actor == null || LightningEffect.Make(all, part, points, builder, danger: isDanger, opacityGroup: opacityGroup) is not { } le) continue;
                actor.AddChild(le);
                if (keep) nodes.Add(le);
                if (keep && part.Loop) looping.Add(handle);
                Spawned++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeBeam)
            {
                // the strip in the world on the request's points, bent by the scene node's rotation (the actor here: a
                // path segment's holder posed at the magic's scene); without the node the client makes none (vfunc_3)
                if (actor == null || BeamEffect.Make(all, part, points, actor, builder, danger: isDanger, opacityGroup: opacityGroup) is not { } be) continue;
                actor.AddChild(be);
                if (keep) nodes.Add(be);
                if (keep && part.Loop) looping.Add(handle);
                Spawned++;
                continue;
            }
            if (part.TypeId == Ms2.Formats.World.EffectSkipTable.TypeRibbon)
            {
                // the strip in the world on the request's point list (m_p28), hung under the actor; none without them
                if (actor == null || RibbonEffect.Make(all, part, ribbon, builder, Scene, danger: isDanger, opacityGroup: opacityGroup) is not { } rb) continue;
                actor.AddChild(rb);
                if (keep) nodes.Add(rb);
                if (keep && part.Loop) looping.Add(handle);
                Spawned++;
                continue;
            }
            if (part.Post != null)
            {
                // a full-screen post effect (CPostEffect::vfunc_3): the mask, monochrome, radial blur, gaussian blur or
                // shimmer; a loop holds it until the effect is stopped, a new one of its kind takes its place
                if (screen.Play(part, owner, keep) is not { } post) continue;
                if (keep) nodes.Add(post);
                if (keep && part.Loop) loopingScreen.Add(handle);
                Spawned++;
                continue;
            }
            // a kfm actor on the part's root (CNifEffect::vfunc_3, nifeffectparam.cpp:685-691), made beside the part's own nif:
            // with no nif file the part loads none (:703), with one it loads that too (no part in the data has both)
            bool effectObject = part.Type == "nif" && !string.IsNullOrEmpty(part.EffectObjectKfm);
            if (part.Type != "nif") continue;
            EffectScene sc = string.IsNullOrEmpty(part.FilePath) ? null : Scene(part.FilePath);
            if (!effectObject && sc == null) continue;
            // lodSkipLevel above the effect step: the part is not made (CNifEffect::vfunc_3, nifeffectparam.cpp:768-771)
            if (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step)) continue;
            var local = new Xform(new Vec3(part.Translate[0], part.Translate[1], part.Translate[2]),
                DummyWorld.EulerXyz(part.Rotation[0], part.Rotation[1], part.Rotation[2]), part.Scale <= 0 ? 1 : part.Scale);
            float duration = part.Loop ? 1e7f : part.Duration;
            // types 1-4 on an actor: its named bone, worn mesh's parent or weapon's Point01 node (EffectAttach); none: the
            // client makes no part
            EffectAttach.Hung hung = default;
            if (actor != null && part.AttachKind != 0 && !EffectAttach.Hang(part, actor, out hung)) continue;
            var model = effectObject ? EffectObjectModel.Get(packs, builder, part.EffectObjectKfm) : null;
            if (model == null && sc == null) continue;
            if (model != null)
            {
                // Init's owner: the target actor's PC (FindPCById), none for an npc or a place
                var eo = new EffectObjectNode(packs, builder, model, part, actor != null ? EffectObjectOwners.Of(actor) : null, part.Loop ? -1f : part.Duration)
                    { Name = "RegionSkillObject_" + seed++ };
                if (actor != null && part.AttachKind == 0)
                {
                    eo.FileSpace = ModelBuilder.ToGodot(at.Compose(local));
                    eo.Transform = GlobalTransform.AffineInverse() * CombatLayer.ActorPlace(part, actor);
                    AddChild(eo);
                }
                else if (actor != null)
                {
                    eo.FileSpace = hung.OwnTransform ? ModelBuilder.ToGodot(at.Compose(local)) : Transform3D.Identity;
                    eo.Transform = hung.Place;
                    hung.Host.AddChild(eo);
                }
                else
                {
                    eo.FileSpace = ModelBuilder.ToGodot(at.Compose(local));
                    AddChild(eo);
                }
                if (keep) nodes.Add(eo);
                if (keep && part.Loop) looping.Add(handle);
                ObjectsSpawned++;
                if (sc == null) { Spawned++; continue; }
            }
            if (part.ReferCount(casterKind) == -1) continue;   // counted by the pre-pass above
            var fx = EffectInstance.For(part, casterKind, sc, builder, duration, seed++, isDanger, opacityGroup);
            fx.Delay = part.StartDelay;
            fx.NotForceStop = part.NotForceStop;
            fx.OffFadeOut = part.OffFadeOut;
            fx.LoopPart = part.Loop;
            fx.LoopPeriod = part.LoopPeriod;
            fx.AttachNode = part.AttachKind == 1;
            using (var fxName = new StringName("RegionSkill_" + seed)) fx.Name = fxName;
            fx.Bird = Ms2.Formats.World.BirdMovement.For(part);   // the part's lerp (nifeffectparam.cpp:693-702)
            fx.GlowLights = true; fx.GlowOwnLight = ownLight;   // a skill effect: its glow lights under the tracer
            if (actor != null && part.AttachKind == 0)
            {
                // AttachToOwnerNode (nifeffectparam.cpp:1044): in the world at the actor's node, not following it
                fx.FileSpace = ModelBuilder.ToGodot(at.Compose(local));
                var place = GlobalTransform.AffineInverse() * CombatLayer.ActorPlace(part, actor);
                fx.Transform = place;
                if (part.OnGround) { fx.Transform = EffectGround.OnGround(place, this, FieldBuilder.ToGodotPoint(at.Compose(local).T)); fx.SetOnGround(true, place); }
                AddChild(fx);
            }
            else if (actor != null)
            {
                fx.FileSpace = hung.OwnTransform ? ModelBuilder.ToGodot(at.Compose(local)) : Transform3D.Identity;
                fx.Transform = hung.Place;
                // onGround on a root on the actor's node: snapped on each step as the node moves (EffectInstance.SetOnGround)
                if (part.OnGround)
                {
                    fx.Transform = EffectGround.OnGround(hung.Place, hung.Host, hung.OwnTransform ? FieldBuilder.ToGodotPoint(at.Compose(local).T) : Vector3.Zero);
                    fx.SetOnGround(true, hung.Place);
                }
                hung.Host.AddChild(fx);
                if (keep && part.AttachKind == 1 && !part.Loop)
                {
                    if (!onNode.TryGetValue(handle, out var on)) onNode[handle] = on = new();
                    on.Add(fx);
                    fx.OnNodeIn = on;
                }
            }
            else
            {
                fx.FileSpace = ModelBuilder.ToGodot(at.Compose(local));
                // onGround (EffectNode::UpdateWorldData, effectservice.cpp:971-983): on the ground below it (EffectGround), at the
                // start and on each step, whatever its attach type (CNifEffect sets it on every root, nifeffectparam.cpp:715)
                if (part.OnGround)
                {
                    fx.Transform = EffectGround.OnGround(Transform3D.Identity, this, FieldBuilder.ToGodotPoint(at.Compose(local).T));
                    fx.SetOnGround(true, Transform3D.Identity);
                    if (suppressOnGround) fx.Visible = false;
                }
                AddChild(fx);
            }
            if (keep) { nodes.Add(fx); fx.KeptIn = nodes; }
            if (keep && part.Loop) looping.Add(handle);
            Spawned++;
        }
        return nodes;
    }

    bool SwooshOutOfView(Ms2.Formats.World.EffectPart part, Node3D actor, int casterKind, System.Numerics.Vector3? eye) =>
        eye != null && !part.OffSkip && Skip.IsOutOfView(Ms2.Formats.World.EffectSkipTable.TypeSwoosh, casterKind, Ms2Godot.Net.EffectView.Client(actor.GlobalPosition), eye);

    // a nif attached as it is, not as an effect: its own cache key, as the effect of the same file starts every controller
    EffectScene ModelScene(string archive, string entry)
    {
        entry = entry.Replace('\\', '/').ToLowerInvariant();
        string key = archive.ToLowerInvariant() + "/" + entry;
        if (scenes.TryGetValue(key, out var sc)) return sc;
        if (Array.IndexOf(builder.TextureArchives, archive) < 0)
            builder.TextureArchives = [.. builder.TextureArchives, archive];
        return scenes[key] = NifCache.Model(packs, "plainscene:" + key, NifCache.CacheClass.DependTime, Lease, () =>
        {
            if (!packs.Exists(archive, entry)) return null;
            try { return EffectScene.Load(GlowWeights.Load(builder.Spec, packs, archive, entry), started: false); }
            catch (Exception ex) { GD.PushWarning($"world model {archive}/{entry}: {ex.Message}"); return null; }
        });
    }

    EffectScene Scene(string nifPath)
    {
        string entry = nifPath.Replace('\\', '/').ToLowerInvariant();
        if (scenes.TryGetValue(entry, out var sc)) return sc;
        // the process's scene of the file (CombatLayer.SharedScene), held by the field
        return scenes[entry] = Ms2Godot.Net.CombatLayer.SharedScene(packs, builder, entry, NifCache.CacheClass.DependTime, Lease, "region skill effect");
    }

    // ---- Optional terrain-conforming enemy AoE telegraph projection (off by default) --------------------------------

    void OnCombatOptionsChanged()
    {
        if (Settings.AoeTelegraphProjection)
        {
            uint tick = CurrentServerTick;
            foreach (var o in Objects.Values)
                if (projector == null || !projector.HasRegion(o.Id))
                    TryProjectRegion(o, tick);
            projector?.FlushNow();
        }
        else if (projector != null)
        {
            foreach (var o in Objects.Values)
                if (projector.HasRegion(o.Id))
                    SuppressRegionOnGroundEffects(o, false);
            TearDownProjector();
        }
    }

    void TearDownProjector()
    {
        if (projector == null) return;
        if (IsInstanceValid(projector))
        {
            if (projector.GetParent() == this) RemoveChild(projector);
            projector.QueueFree();
        }
        projector = null;
    }

    bool IsProjectedHandle(int handle)
    {
        if (projector == null) return false;
        foreach (var o in Objects.Values)
        {
            if (!projector.HasRegion(o.Id)) continue;
            for (int i = 0; i < o.Effects.Count; i++)
                if (o.Effects[i] == handle) return true;
        }
        return false;
    }

    void SuppressRegionOnGroundEffects(RegionSkillObject o, bool suppress)
    {
        for (int i = 0; i < o.Effects.Count; i++)
        {
            if (!kept.TryGetValue(o.Effects[i], out var nodes)) continue;
            for (int j = 0; j < nodes.Count; j++)
                if (nodes[j] is EffectInstance fx && IsInstanceValid(fx) && fx.IsOnGround)
                    fx.Visible = !suppress;
        }
    }

    void TryProjectRegion(RegionSkillObject o, uint nowTick)
    {
        if (o == null || !o.IsEnemyDanger || o.Points == null || o.Points.Length == 0) return;
        var ogPart = FindOnGroundNifPart(o.Attr.MotionEffect) ?? FindOnGroundNifPart(o.Attr.LoopEffect);
        if (!RegionTelegraphRules.ShouldProject(Settings.AoeTelegraphProjection, o.IsEnemyDanger, ogPart != null)) return;
        EffectScene sc = string.IsNullOrEmpty(ogPart.FilePath) ? null : Scene(ogPart.FilePath);
        if (!RegionTelegraphFootprint.Resolve(o.Attr.AttackRange, sc, ogPart.Scale, ogPart.Translate[0], ogPart.Translate[1], out var footprint))
            return;
        var baseRgb = RegionTelegraphRules.ExtractBaseRgb(sc);
        if (projector == null)
        {
            projector = new AoeTelegraphProjector();
            AddChild(projector);
        }
        projector.AddRegion(this, o, in footprint, baseRgb, ogPart.OffFadeOut, nowTick);
        SuppressRegionOnGroundEffects(o, true);
    }

    EffectPart FindOnGroundNifPart(string effectXml)
    {
        if (string.IsNullOrEmpty(effectXml)) return null;
        var parts = table.Get(effectXml);
        if (parts == null) return null;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (p.Type == "nif" && p.OnGround && !string.IsNullOrEmpty(p.FilePath))
                return p;
        }
        return null;
    }
}
