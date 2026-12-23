using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.Movement;

/// <summary>
/// A dead player's tombstone model, the own player's or another's: PC::FUN_14165cac0 (pc.cpp:4037), run by StateDead::vfunc_4's normal branch
/// (statedead.cpp:145). The flat model is MS2TombStoneDark while the revival is blocked (PC::IsRevivalBlocked), else
/// MS2TombStone; its KfmAsset names the kfm, placed at the player's position with no rotation and scale 1
/// (EntityWorldManager::FUN_1411ce7c0). The states and the packet's hits are <see cref="Ms2.Ui.Hud.Tombstone"/>; this node
/// plays what they ask for: the entity's InitialSequence first (the random regen entry), then the entity add's SetState
/// (<see cref="Tombstone.Added"/>: regen for a PC seen dying, else idle) and each later SetState's sequence, forced
/// (restarted) or not. The kf's own cycle type sets the loop (0 loop, 1 back and forth, 2 clamp).
/// Each frame is PC::vfunc_142 (pc.cpp:4612): the tomb follows the player's position (<see cref="Place"/>) and runs the state timer; it is freed
/// once finished, or while not breaking and the player left StateDead.
/// A worn tomb gem (feature 0x67, gem type 5; <see cref="Ms2.Ui.TombGems"/>, pc.cpp:4058-4078) with a row puts the row's
/// kfm (the dark one for the dark tomb) and rotation in place of the flat's KfmAsset and the zero rotation, and the tomb
/// takes the gem's sequences and effects (<see cref="Tombstone.ForGem"/>). The effects the states start
/// (<see cref="Tombstone.Effects"/>) are kept on this node (FUN_140ae0a90, breakableobject.cpp:797-809: the entity's root
/// node, object kind 1) and stopped at once when the tomb goes (the destructor, breakableobject.cpp:146-188).
/// The text keys of the xml beside the kfm (<see cref="KfCompanionKeys"/>) reach the tomb as the sequence passes them (vfunc_1
/// registers it, breakableobject.cpp:248): the plain tombs' regen shakes the camera as the stone lands (<see cref="FireKeys"/>).
/// On a window avatar (<see cref="BuildInWindow"/>) the tomb is the item preview's tomb gem: see there.
/// </summary>
public sealed partial class PlayerTombstone : Node3D
{
    public const string Flat = "MS2TombStone", FlatDark = "MS2TombStoneDark";

    public Tombstone State { get; private set; }
    readonly Dictionary<string, Godot.Animation> anims = new(StringComparer.OrdinalIgnoreCase);
    Node3D pc;
    Ms2.Ui.CubeCellMap cubes;
    /// <summary>Where the player was when the tomb was last placed: the ray runs again only once that changed.</summary>
    Vector3 followed;
    readonly RayQuery ray = new();
    Func<bool> inDeath;
    AnimationPlayer player;
    PackSet packs;
    ModelBuilder builder;
    KfmFile kfm;
    ModelData md;
    string archive, folder;
    Dictionary<string, List<(double time, string text)>> companion;   // the kfm's xml keys by kf name, none without the xml
    List<(double time, string text)> keys;   // the playing sequence's xml keys, null once all of them fired
    int keysFired;
    readonly List<int> effectIds = new();
    /// <summary>The gems whose missing model was warned about: once per gem, not per death.</summary>
    static readonly HashSet<int> MissingGemWarned = new();
    object effectScope;
    Ms2Godot.Ui.WindowEffects window;   // the window avatar's effect layer: a preview tomb (BuildInWindow), null on the field

    /// <summary>
    /// The tomb gem's preview on a window avatar: AvatarPC::FUN_1409f68e0 (avatarpc.cpp:1027-1034, from AvatarPC::EquipItem of a
    /// type 5 gem, avatarpc.cpp:611-623) hides the avatar, clears m_n10f0 (FUN_141661ba0(0), pc.cpp:2058) and runs the same
    /// PC::FUN_14165cac0 (pc.cpp:4036-4085): the flat MS2TombStone (IsRevivalBlocked, pc.cpp:2009-2016, false with m_n10f0
    /// cleared on a copy that never died), the gem's row kfm and rotation, made at ZERO for an AvatarPC (class 0x06200044,
    /// pc.cpp:4053-4054), here the origin of the window's world (<paramref name="parent"/>), which the avatar's drag does
    /// not turn. The entity add reads the copy's m_nFF4, 0 as it never saw a death: idle. The states' effects play in the
    /// window's layer (<paramref name="fx"/>). AvatarPC::vfunc_142 (@0x1409f52e0, avatarpc.cpp:707-712)
    /// only runs CBreakableObject::Update: no drop, no follow, and no tomb bar. <paramref name="gem"/> null (the GemTombStone
    /// feature off, pc.cpp:4059) gives the plain flat tomb, as the field's.
    /// </summary>
    public static PlayerTombstone BuildInWindow(Node3D parent, PackSet packs, ModelBuilder builder, Ms2.Ui.TombGems.Worn gem,
        Ms2Godot.Ui.WindowEffects fx) =>
        Build(parent, packs, builder, null, static () => false, false, false, gem, fx);

    /// <summary>The tomb for the PC body <paramref name="pc"/> (its feet position) under <paramref name="parent"/>, or null when the
    /// flat or its model is missing. <paramref name="inDeath"/> tells whether the PC is in StateDead (GetCurStateId() == 0xc);
    /// <paramref name="seenDying"/> is the PC's m_nFF4, read by the entity add (PC::FUN_14165c970, pc.cpp:2666).
    /// <paramref name="gem"/> is the PC's worn tomb gem (null: none, or the feature off).
    /// <paramref name="cubes"/> is the field's cube map (null: the tomb stands where the player is).
    /// STILL-OPEN: the client reads m_nFF4 when the world service adds the entity, a later tick; it is read here at the build.</summary>
    public static PlayerTombstone Build(Node3D parent, PackSet packs, ModelBuilder builder, Node3D pc, Func<bool> inDeath, bool revivalBlocked,
        bool seenDying, Ms2.Ui.TombGems.Worn gem = null, Ms2Godot.Ui.WindowEffects window = null,
        Ms2.Ui.CubeCellMap cubes = null)
    {
        try
        {
            var flat = new FlatLibrary(packs).Get(revivalBlocked ? FlatDark : Flat);
            if (flat == null || !flat.Props.TryGetValue("KfmAsset", out var llid)) return null;
            var attr = gem?.Data?.For(revivalBlocked);
            string archive = null, entry = null, folder = null, nif = null;
            KfmFile kfm = null;
            if (attr != null)
            {
                (archive, entry) = GemKfm(packs, attr.Kfm);
                if (archive != null) (kfm, folder, nif) = Model(packs, archive, entry);
                if (nif == null)
                {
                    // the urn names no asset, or a kfm whose nif is not next to it (both only in the GMS2 data:
                    // TombGemSweepTests); the plain tomb is the port's stand-in
                    if (MissingGemWarned.Add(gem.Id)) GD.PushWarning($"tombstone: gem {gem.Id} model '{attr.Kfm}' not in the data, plain tomb");
                    gem = null;
                    attr = null;
                }
            }
            if (attr == null)
            {
                (archive, entry) = AssetIndex.For(packs).Resolve(llid);
                if (archive == null || entry == null || !packs.Exists(archive, entry)) return null;
                (kfm, folder, nif) = Model(packs, archive, entry);
                if (nif == null) return null;
            }
            if (!builder.TextureArchives.Contains(archive)) builder.TextureArchives = builder.TextureArchives.Append(archive).ToArray();
            var md = builder.LoadModel(archive, nif);
            string P(string k) => flat.Props.TryGetValue(k, out var v) ? v : null;
            var t = new PlayerTombstone
            {
                Name = "Tombstone", pc = pc, cubes = cubes, window = window, inDeath = inDeath, packs = packs, builder = builder, kfm = kfm, md = md, archive = archive, folder = folder,
                companion = Companion(packs, archive, entry),
                State = gem != null
                    ? Tombstone.ForGem(P("InitialSequence"), P("reactionSequenceName"), attr)
                    : new Tombstone(P("SpawnAnimation"), P("HitAnimation"), P("InitialSequence"), P("reactionSequenceName"), reactionEffect: P("reactionEffectXml")),
            };
            // FUN_140adf9d0 (breakableobject.cpp:584): the box and the flags a tag area reads (TombTagPass)
            t.State.Breakable(P("Enabled") == "True", Tombstone.ParseVector(P("ShapeDimensions")), P("reactionArrow") == "True",
                int.TryParse(P("SoundMaterial"), out int sound) ? sound : 0);
            var body = builder.Build(md, "Body");
            t.AddChild(body);
            t.player = body.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer");
            if (t.player != null) t.player.AnimationFinished += t.SequenceEnded;
            FreeControllers.PlayOn(body, packs, builder.Spec, archive, folder, nif, kfm, md);   // the mushroom tomb's ghosts
            // EntityWorldManager::FUN_1411ce7c0's rotation: the gem row's (pc.cpp:4069), else zero
            if (gem?.Data is { } row && row.Rotation != System.Numerics.Vector3.Zero)
                t.Basis = Ms2Godot.Net.ReactorLayer.Placement(System.Numerics.Vector3.Zero, row.Rotation).Basis;
            parent.AddChild(t);
            if (window != null) t.Position = Vector3.Zero;
            else { t.Follow(true); t.AddPickBody(); }
            t.Play(t.State.Initial, true);
            // the entity add (worldservice_1.cpp:10474 -> PC::FUN_14165c970 -> vfunc_1, breakableobject.cpp:244-266)
            t.State.Added(seenDying, (long)Time.GetTicksMsec());
            t.Play(t.State.Play, t.State.PlayForce);
            t.State.Played();
            t.StartEffects();
            return t;
        }
        catch (Exception ex) { GD.PushWarning($"tombstone: {ex.Message}"); return null; }
    }

    /// <summary>The physics layer of the pick body (only the field popup's ray asks for it).</summary>
    public const uint PickLayer = 1u << 30;
    const string OwnerMeta = "tomb_owner";

    /// <summary>
    /// The tomb's mesh as the field popup's pick finds it (OnRightMouseDown, uipartydialog.cpp:3676-3686): a scene entity whose
    /// property 0x85b708e6 holds the PC's object id (pc.cpp:4084) opens that PC's menu. MS2-FUNCTIONAL: the client picks the
    /// mesh (NiPick), here the ray meets a box of the model's bounds; the body is on no movement mask.
    /// </summary>
    void AddPickBody()
    {
        Aabb box = default;
        bool any = false;
        var toLocal = GlobalTransform.AffineInverse();
        foreach (var n in FindChildren("*", "MeshInstance3D", true, false))
        {
            if (n is not MeshInstance3D m || m.Mesh == null) continue;
            var a = toLocal * m.GlobalTransform * m.GetAabb();
            box = any ? box.Merge(a) : a;
            any = true;
        }
        if (!any) return;
        var pick = new StaticBody3D { Name = "TombPick", CollisionLayer = PickLayer, CollisionMask = 0 };
        pick.SetMeta(OwnerMeta, (long)pc.GetInstanceId());
        pick.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
        AddChild(pick);
    }

    /// <summary>The PC body (its instance id, the id the popup's PC lookups take) whose tomb the collider is the pick body of; null for any other collider.</summary>
    public static ulong? OwnerOf(ulong colliderId) =>
        GodotObject.InstanceFromId(colliderId) is StaticBody3D b && b.HasMeta(OwnerMeta) ? (ulong)(long)b.GetMeta(OwnerMeta) : null;

    /// <summary>The kfm, its folder and its nif (null when the nif is not next to the kfm).</summary>
    static (KfmFile Kfm, string Folder, string Nif) Model(PackSet packs, string archive, string entry)
    {
        var kfm = KfmFile.Load(packs, archive, entry);
        string folder = entry[..entry.LastIndexOf('/')];
        string nif = $"{folder}/{Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant()}";
        return (kfm, folder, packs.Exists(archive, nif) ? nif : null);
    }

    /// <summary>The text keys of the xml beside the kfm by kf name; null when there is none.</summary>
    static Dictionary<string, List<(double time, string text)>> Companion(PackSet packs, string archive, string kfmEntry)
    {
        string xml = KfCompanionKeys.XmlEntry(kfmEntry);
        return packs.Exists(archive, xml) ? KfCompanionKeys.Parse(Ms2.Formats.Text.PackXml.Parse(packs.Read(archive, xml))) : null;
    }

    /// <summary>
    /// The gem row's kfm (pc.cpp:4070-4075): "urn:gamebryo-animation:" and its file name without folder and extension
    /// (<see cref="Ms2.Ui.TombGems.KfmName"/>), an asset found by name, as the mounts' urns (<see cref="Mount.FindModel"/>).
    /// </summary>
    internal static (string Archive, string Entry) GemKfm(PackSet packs, string kfm)
    {
        string name = Ms2.Ui.TombGems.KfmName(kfm);
        return name.Length == 0 ? (null, null) : Mount.FindModel(packs, name.ToLowerInvariant() + ".kfm");
    }

    /// <summary>FUN_140ae0a90 (breakableobject.cpp:797-809) for each effect the states started: kept on this node with
    /// object kind 1 (the fixed m_nKind), the ids kept (m_aEffects).</summary>
    void StartEffects()
    {
        var fx = State.Effects;
        if (fx.Count == 0) return;
        if (window != null)
        {
            for (int i = 0; i < fx.Count; i++)
            {
                int h = IsInstanceValid(window) ? window.SpawnOn(fx[i], this, Ms2.Audio.SoundMusicEffectState.CasterMyPc) : 0;
                if (h != 0) effectIds.Add(h);
            }
            State.EffectsTaken();
            return;
        }
        var session = Ms2Godot.Net.LiveSession.Instance;
        for (int i = 0; i < fx.Count; i++)
        {
            int id = session?.SpawnKeptEffect(fx[i], this, Ms2.Audio.SoundMusicEffectState.CasterMyPc) ?? 0;
            if (id != 0) { effectIds.Add(id); effectScope = session.KeptEffectScope; }
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"tomb: effect {fx[i]} id {id}");
        }
        State.EffectsTaken();
    }

    /// <summary>The destructor (breakableobject.cpp:146-188): every kept effect stopped at once (FUN_1411a6060), while the
    /// field that holds them is still the session's.</summary>
    public override void _ExitTree()
    {
        if (effectIds.Count == 0) return;
        if (window != null)
        {
            if (IsInstanceValid(window)) foreach (int h in effectIds) window.FadeOut(h, 0);
            effectIds.Clear();
            return;
        }
        var session = Ms2Godot.Net.LiveSession.Instance;
        if (session != null && ReferenceEquals(effectScope, session.KeptEffectScope))
            foreach (int id in effectIds) session.StopKeptEffect(id);
        effectIds.Clear();
    }

    /// <summary>The kfm sequence as an animation, its loop from the kf's cycle type; null when the kfm has no such name.</summary>
    Godot.Animation Anim(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (anims.TryGetValue(name, out var a)) return a;
        a = null;
        var seq = kfm.ByName(name);
        if (seq != null)
        {
            string entry = $"{folder}/{Path.GetFileName(seq.KfPath.Replace('\\', '/')).ToLowerInvariant()}";
            try
            {
                if (packs.Exists(archive, entry))
                {
                    var kf = KfAnimation.Read(builder.Spec, packs.Read(archive, entry), seq.Name).On(md, kfm.Root);
                    a = ClipCache.Build(kf, md);
                    player?.GetAnimationLibrary("").AddAnimation(seq.Name, a);
                }
            }
            catch (Exception ex) { GD.PushWarning($"tombstone kf {entry}: {ex.Message}"); }
        }
        return anims[name] = a;
    }

    /// <summary>PlayAnimation(name, force): a name the kfm lacks plays nothing; without force the playing sequence is kept.</summary>
    void Play(string name, bool force)
    {
        if (player == null || Anim(name) == null) return;
        string key = kfm.ByName(name).Name;
        if (!force && player.CurrentAnimation == key && player.IsPlaying()) return;
        if (force) player.Stop();
        player.Play(key);
        keys = null;
        keysFired = 0;
        companion?.TryGetValue(Path.GetFileNameWithoutExtension(kfm.ByName(name).KfPath.Replace('\\', '/')), out keys);
    }

    static readonly List<EffectPart> shakes = new();

    /// <summary>
    /// The xml's text keys the playing sequence passed since the last frame (NiActorManager's text key events, on its update:
    /// a sequence replaced before that fires none, as the initial one at the entity add). A "bgEffect_" key plays its effect
    /// (<see cref="BackgroundEffectKey"/>), here the camera shakes only: what the effect draws has no node and lands at the
    /// map's origin, not at the tomb. The shake reaches the players near the tomb (our own choice, see
    /// <see cref="BackgroundEffectKey.Shakes"/>). No tomb has such a key in a looping sequence, so each fires once per play.
    /// </summary>
    void FireKeys()
    {
        if (keys == null) return;
        double at = player.IsPlaying() ? player.CurrentAnimationPosition : double.MaxValue;
        for (; keysFired < keys.Count; keysFired++)
        {
            var (time, text) = keys[keysFired];
            if (time > at) return;
            if (BackgroundEffectKey.File(text) is not { } file) continue;
            var parts = EffectTable.For(packs).Get(file);
            if (parts == null) continue;
            foreach (var part in BackgroundEffectKey.Shakes(parts, FieldAudio.EffectSkip(packs), Ms2Godot.Net.EffectView.Client(GlobalPosition), Ms2Godot.Net.EffectView.Viewer, EffectRandom.Tick, shakes))
                Ms2Godot.Net.CameraShakes.Play(parts, part, EffectOwner.OfKind(BackgroundEffectKey.Kind));
        }
        keys = null;
    }

    /// <summary>
    /// EndOfSequence (breakableobject.cpp:570): a clamped (cycle 2) sequence ended. Godot reports only non-looping ends, as the
    /// actor manager does for clamped sequences. A state change not yet played made the ended sequence stale: the client's
    /// SetState replaced it at once, so it never ends there.
    /// </summary>
    void SequenceEnded(StringName name)
    {
        if (State.Play == null) State.EndOfSequence((long)Time.GetTicksMsec());
    }

    /// <summary>Whether the model still plays its sequence; false once a clamped one ended (held on its last frame).</summary>
    public bool Playing => player != null && player.IsPlaying();

    /// <summary>The Tombstone packet's tomb part (<see cref="Tombstone.Apply"/>); returns the bar's stage for a hit.</summary>
    public int? Hit(int kind, int value) => PendingStage = State.Apply(kind, value, (long)Time.GetTicksMsec());

    /// <summary>
    /// The Tombstone packet's sounds (<see cref="Tombstone.PacketSounds"/>, pc.cpp:3464), before <see cref="Hit"/> as in
    /// FUN_14165d300: FUN_140ade030's PlayHitSound (breakableobject.cpp:233) of the hitter as the attack material and the
    /// tomb's SoundMaterial at the tomb, and for the local player's break with a hitter PlayEventVoice(4) at the PC
    /// (<paramref name="voice"/>, which the host plays: it holds the gender and job group). Returns whether the voice is due.
    /// </summary>
    public bool PlayPacketSounds(int kind, int hitter, bool localPlayer, Ms2.Formats.World.ClientConstants constants, Vector3? viewer, Func<uint> rand)
    {
        var (hitSound, relation, voice) = Tombstone.PacketSounds(kind, hitter, localPlayer);
        if (hitSound)
        {
            float volume = Tombstone.HitVolume(relation, constants);
            bool played = FieldAudio.Instance?.PlayHitSound(hitter, State.HitSound, relation, GlobalPosition, volume, viewer, rand) ?? false;
            GD.Print($"tomb: hit sound attack {hitter} defence {State.HitSound} relation {relation} volume {volume:F2} played {played}");
        }
        return voice;
    }

    /// <summary>The bar's stage of the last hit, until the bar (TombGaugeBar) took it.</summary>
    public int? PendingStage;

    /// <summary>The sequence the model shows, for the checks: the playing one, or a clamped one that ended and holds its last
    /// frame until the next SetState plays another.</summary>
    public string Current => player?.AssignedAnimation;

    /// <summary>The tomb bars look at the new tomb (TombGaugeBar.TombBuilt).</summary>
    public override void _Ready()
    {
        if (window == null) GetTree().CallGroup(Ms2Godot.Ui.TombGaugeBar.Group, Ms2Godot.Ui.TombGaugeBar.MethodName.TombBuilt);
    }

    void Follow(bool first)
    {
        var at = pc.GlobalPosition;
        if (!first && at == followed) return;
        followed = at;
        GlobalPosition = Place(ray, GetWorld3D().DirectSpaceState, pc is CollisionObject3D body ? body.GetRid() : default, cubes, at);
    }

    /// <summary>
    /// CubeMapInformationService::FUN_1410b9150 (@0x1410b9150, cubemapinformationservice_3.cpp:713-731) on the player's position: a
    /// ray from 20 above it, 750 down, on the ground groups; where it meets a cube (<see cref="ShapeTag.Cube"/>) the tomb stands at
    /// that cube's x and y, at the player's height, else where the player is.
    /// </summary>
    internal static Vector3 Place(RayQuery ray, PhysicsDirectSpaceState3D space, Rid self, Ms2.Ui.CubeCellMap cubes, Vector3 at)
    {
        if (cubes == null || space == null || ray.NearestDown(space, at + new Vector3(0, 20, 0), 750f, self, ClimbProbe.GroundGroups) is not { } hit) return at;
        var tag = ColliderTags.Of(GodotObject.InstanceFromId(hit.ColliderId), hit.Shape);
        if (!tag.Cube) return at;
        var p = CubeGrid.Ms2(hit.Position);
        return cubes.PositionOf(tag.Cell, new System.Numerics.Vector3(p.X, p.Y, p.Z)) is { } c ? new Vector3(c.X, at.Y, -c.Y) : at;
    }

    public override void _Process(double delta)
    {
        // PC::vfunc_142 (pc.cpp:4612): the drop test, then the position, then CBreakableObject::Update; a window's tomb
        // only updates (AvatarPC::vfunc_142)
        if (window == null)
        {
            bool pcDead = pc != null && IsInstanceValid(pc) && inDeath();
            if (!State.KeepFor(pcDead) || pc == null || !IsInstanceValid(pc)) { QueueFree(); return; }
            Follow(false);
        }
        FireKeys();
        State.Update((long)Time.GetTicksMsec());
        if (State.Play != null) { Play(State.Play, State.PlayForce); State.Played(); }
        if (State.Effects.Count > 0) StartEffects();
        if (Visible != State.Visible) Visible = State.Visible;
    }
}
