using System.Globalization;
using Godot;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The live field's nurturing nests (CNurturingCubeObject, the kind 0xd function cubes of <see cref="FunctionCubes"/>): each
/// nest's pet (CubeSpawnObject, cubespawnobject.cpp) drawn at the nest, and the pets' slime event bars (UISlimeEventBar, the
/// uislimeeventbar movie, ui id 0x4e65) run by <see cref="SlimeEventBarController"/>.
/// <list type="bullet">
/// <item>The pet (vfunc_124 @0x140a4ed00): the npc row's kfm ("urn:gamebryo-animation:" + m_strKfm) at the row's model scale;
/// no row, or no kfm in the packs, draws nothing; a row with its nametag flag gets the npc name tag (vfunc_76, through
/// UINameTag as an npc's). Its place (vfunc_9 @0x140a4f710): at the nest entity's position plus the row's m_model.m_vOffset,
/// facing as the nest entity (the cube's rotation, CreateCube's ptRot.z), in its idle (vfunc_59(1)); then its model's
/// vfunc_59(1, 0, 0xa8) grows it. The states are <see cref="NurturingPetStates"/>: their animation is the actor's sequence
/// (SetAnimState, bForce false), their balloon the npc's monologue of that state (FUN_140a4f3f0, through
/// <see cref="NpcEmoticons.ShowSpawnObjectScript"/>), and the grow ends (EndOfSequence) when its sequence has played.</item>
/// <item>The cube map's rotate (CubeMapInformationService::FUN_1410c2840 → FUN_141232330 → CNurturingCubeObject::vfunc_5
/// @0x14122b9f0, <see cref="FunctionCubes.Turned"/>): the pet faces the cube's new z.</item>
/// <item>The bar (vfunc_9): made only when the pet's owner tag is the NurturingQuestTag constant and that term tag runs then
/// (FUN_140a4f690 @0x140a4f690), started (FUN_1419933e0) and flagged; each frame its flag follows that test (vfunc_53
/// @0x140a4faf0); the nest's records give its values (FUN_140a4f230 @0x140a4f230). The pet's teardown releases it
/// (CubeSpawnObject's dtor → FUN_141993750).</item>
/// <item>Offset (vfunc_9 of the bar, FUN_141670390): OffsetNpcHpbar; distance (m_54): HpBarDistance from the local player.</item>
/// </list>
/// The client's model load is asynchronous, so a record may come before its bar and leave it unset; ours draws the pet and
/// makes the bar at once (as a model that loads before the record), so every record, the pending nest's included
/// (<see cref="FunctionCubes"/> spawns the pet before it takes the pending fields), reaches the bar.
/// The PC's StateNurturing (state 0x40, statenurturing.cpp) puts the nearest nest pet into StateInterActionSpawnObject
/// (0x19, Gift/Eat/Play) via <see cref="SetPetInteraction"/> and back to Idle (0xa2) via <see cref="SetPetIdle"/>.
/// </summary>
public sealed partial class NurturingPetLayer : CanvasLayer, IMovieLayer
{
    sealed class Tracked
    {
        public FunctionCubes.Cube Cube;
        public FunctionCubes.Pet Pet;
        public FieldNpcs.TriggerActor Actor;
        public Node3D Model;
        public NpcRow Row;
        public SlimeEventBarController.Actor BarActor;
        public SlimeEventBarController.Entity Bar;
        public NurturingPetStates States;
        public System.Numerics.Vector3 At;    // the actor's place (client space)
        public double SequenceLeft;           // the seconds to the current sequence's end (EndOfSequence)
        public bool Tagged, Ballooned;        // the name tag and the balloon made (their layers may come after the pet)
    }

    readonly SlimeEventBarController controller;
    readonly MovieDialog movie;
    readonly NpcTable npcs;
    readonly string questTag;
    readonly float offset;
    /// <summary>The active field's nurturing pet layer (null when no field is loaded).</summary>
    public static NurturingPetLayer Live { get; private set; }
    readonly Dictionary<FunctionCubes.Pet, Tracked> pets = new();
    readonly List<Tracked> dropping = new();            // Unbind's copy of the tracked pets, reused
    static readonly NodePath ModelPath = "Body/Model";
    static readonly NodePath BodyPath = "Body";
    readonly Dictionary<SlimeEventBarController.Actor, Tracked> byActor = new();
    readonly Func<SlimeEventBarController.Actor, (float, float, float)?> project;
    FunctionCubes cubes;
    Camera3D camera;
    Field field;
    float u = 1;
    bool layer;

    /// <summary>The local player: its cube grid's function cubes, and the distance is measured from it.</summary>
    public Player Viewer;
    /// <summary>Where the pets' actors are made (the field's actors and their parent).</summary>
    public FieldNpcs Spawner;
    public Node3D ActorParent;
    /// <summary>CGameRule::HasTermTag (gamerule.cpp:1311).</summary>
    public Func<string, bool> TermTagRunning = tag => TermTagStore.Instance.Running(tag) != null;
    /// <summary>The field's npc balloons (the pets' balloons are spawn object balloons there).</summary>
    public Func<NpcEmoticons> Balloons = () => NpcEmoticons.Live;
    /// <summary>The field's name tags.</summary>
    public Func<LiveNameTags> NameTags;

    /// <summary>The controller (null when the movie did not load).</summary>
    public SlimeEventBarController Controller => controller;
    public int PetCount => pets.Count;

    public NurturingPetLayer(Ms2.Formats.Pack.PackSet packs)
    {
        Name = "NurturingPets";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.HpBar);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, CommonDepth.HpBar);
        var constants = FieldContents.Constants(packs);
        npcs = FieldContents.Npcs(packs);
        questTag = constants.String("NurturingQuestTag", "");
        offset = constants.Float("OffsetNpcHpbar", 5);
        project = Project;
        var c = new SlimeEventBarController { VisibleDistance = constants.Float("HpBarDistance", 400), IsUpperTarget = IsOwnObject };
        try
        {
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            movie = new MovieDialog(FieldContents.Ui(packs), c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(movie);
            controller = c;
        }
        catch (Exception e) { GD.PushWarning("slime event bar movie: " + e.Message); movie = null; }
    }

    public NurturingPetLayer() { }

    /// <summary>IsUpperTargetId (@0x140930110): the object is the local player's.</summary>
    static bool IsOwnObject(int id) => id != 0 && id == Net.LiveSession.Instance?.SelfObjectId;

    public override void _EnterTree()
    {
        Live = this;
        AddToGroup(IMovieLayer.Group);
        Resize(GetViewport().GetVisibleRect().Size);
    }

    public override void _ExitTree()
    {
        if (ReferenceEquals(Live, this)) Live = null;
        Unbind();
    }

    /// <summary>StateNurturing::vfunc_4 (@0x140ac09e0, statenurturing.cpp:228-232): spPet->vfunc_59(0x19, 0, sub, 0).</summary>
    public void SetPetInteraction(FunctionCubes.Pet pet, int sub)
    {
        if (pet != null && pets.TryGetValue(pet, out var t))
            t.States.Change(NurturingPetStates.Interaction, sub);
    }

    /// <summary>StateNurturing::vfunc_5 (@0x140ac0f80, statenurturing.cpp:257-262): spPet->vfunc_59(1, 0, 0xa2, 0).</summary>
    public void SetPetIdle(FunctionCubes.Pet pet)
    {
        if (pet != null && pets.TryGetValue(pet, out var t))
            t.States.Change(NurturingPetStates.Idle, NurturingPetStates.SubIdle);
    }

    /// <summary><see cref="IMovieLayer"/>: the movie laid out for the new window.</summary>
    public void Resize(Vector2 window)
    {
        u = UiScale.For(window);
        movie?.Relayout(window);
    }

    void Bind(FunctionCubes c)
    {
        Unbind();
        cubes = c;
        c.PetAdded += OnPetAdded;
        c.PetRemoved += OnPetRemoved;
        c.NurtureChanged += OnNurtureChanged;
        c.Turned += OnTurned;
        foreach (var cube in c.All)
            if (cube.Nurture?.Pet is { } pet)
            {
                // the client's record read sets the bar right after the spawn (vfunc_1, functioncubeobject.cpp:1803); a pet
                // already there when the layer binds gets the nest's current values the same way
                OnPetAdded(cube, pet);
                OnNurtureChanged(cube, pet);
            }
    }

    void Unbind()
    {
        if (cubes == null) return;
        cubes.PetAdded -= OnPetAdded;
        cubes.PetRemoved -= OnPetRemoved;
        cubes.NurtureChanged -= OnNurtureChanged;
        cubes.Turned -= OnTurned;
        dropping.AddRange(pets.Values);
        foreach (var t in dropping) Drop(t);
        dropping.Clear();
        cubes = null;
    }

    /// <summary>OnObjectCreated of a nest's pet: vfunc_124's row, kfm and name tag, then vfunc_9's place, idle and bar, then
    /// the model's grow.</summary>
    void OnPetAdded(FunctionCubes.Cube cube, FunctionCubes.Pet pet)
    {
        if (pets.ContainsKey(pet)) return;
        var row = npcs.Find(pet.NpcId);
        if (row == null || string.IsNullOrEmpty(row.Kfm) || Spawner == null || ActorParent == null || !IsInstanceValid(ActorParent)) return;
        var at = cube.Position + row.ModelOffset;
        var raw = new XEntity { Id = "NurturingPet_" + pet.ObjectId, ModelName = "MS2InteractActor", Name = "NurturingPet_" + pet.ObjectId };
        raw.Props["KfmAsset"] = "urn:gamebryo-animation:" + row.Kfm;
        raw.Props["InitialSequence"] = "Idle_A";
        raw.Props["Position"] = string.Create(CultureInfo.InvariantCulture, $"{at.X:R}, {at.Y:R}, {at.Z:R}");
        raw.Props["Rotation"] = string.Create(CultureInfo.InvariantCulture, $"0, 0, {cube.Rotation:R}");
        raw.Props["Scale"] = row.Scale.ToString("R", CultureInfo.InvariantCulture);
        var actor = Spawner.PlaceSpawned(ActorParent, new FieldEntity { Raw = raw }, row.Kfm);
        if (actor == null) return;
        var t = new Tracked
        {
            Cube = cube, Pet = pet, Actor = actor, Row = row, Model = actor.Root.GetNodeOrNull<Node3D>(ModelPath),
            BarActor = new SlimeEventBarController.Actor { ObjectId = pet.ObjectId, Offset = offset }, At = at,
        };
        pets[pet] = t;
        byActor[t.BarActor] = t;
        Attach(t);
        t.States = new NurturingPetStates
        {
            Gate = () => Gate(pet),
            Anim = a => SetAnimState(t, a),
            Balloon = a => { if (Gate(pet)) Balloons()?.ShowSpawnObjectScript(pet.ObjectId, pet.NpcId, a); },
        };
        if (controller != null && Gate(pet) && controller.GetEntity(t.BarActor) is { } bar)
        {
            t.Bar = bar;
            bar.Start();
            bar.SetFlag(Gate(pet));
        }
        t.States.Change(NurturingPetStates.Idle);                                 // vfunc_9: vfunc_59(1, 0, 0, 0)
        t.States.Change(NurturingPetStates.Idle, NurturingPetStates.SubGrow);     // vfunc_12: vfunc_59(1, 0, 0xa8, 0)
    }

    /// <summary>The pet's name tag (vfunc_124's vfunc_76, for a row with its nametag flag) and balloon actor, once their
    /// layers are there.</summary>
    void Attach(Tracked t)
    {
        if (!t.Tagged && NameTagsLayer() is { } tags)
        {
            tags.AddNpc(t.Actor.Root, t.Actor.Root.GetNodeOrNull<Node3D>(BodyPath), t.Row);
            t.Tagged = true;
        }
        if (!t.Ballooned && Balloons() is { } b)
        {
            b.AddSpawnObject(t.Pet.ObjectId, () => Anchor(t));
            t.Ballooned = true;
        }
    }

    LiveNameTags NameTagsLayer() => NameTags != null ? NameTags() : GetTree()?.GetFirstNodeInGroup(LiveNameTags.Group) as LiveNameTags;

    /// <summary>CubeSpawnObject::SetAnimState (@0x140a4f2b0): PlayAnimation(m_mapAnim's name, 1, false, false); a new sequence
    /// starts its EndOfSequence time, the one already playing goes on.</summary>
    static void SetAnimState(Tracked t, int anim)
    {
        var name = NurturingPetStates.AnimName(anim);
        if (name == null || !IsInstanceValid(t.Actor.Root)) return;
        bool same = t.Actor.Sequence == name;
        if (t.Actor.PlayAnimation(name) && !same) t.SequenceLeft = t.Actor.SequenceLength;
    }

    /// <summary>The pet's vfunc_10 anchor: its model's "Eff_UI" dummy, its position without one.</summary>
    Vector3 Anchor(Tracked t) =>
        !IsInstanceValid(t.Actor.Root) ? Vector3.Zero
        : DummyAnchor.Point(t.Row.EffectDummies, "Eff_UI", t.Model, "Scene Root") ?? t.Actor.Root.GlobalPosition;

    /// <summary>CNurturingCubeObject::vfunc_5 (@0x14122b9f0): the pet's direction z is the cube's new rotation.</summary>
    void OnTurned(FunctionCubes.Cube cube)
    {
        if (cube.Nurture?.Pet is { } pet && pets.TryGetValue(pet, out var t) && IsInstanceValid(t.Actor.Root))
            t.Actor.Pose(new Ms2.Formats.Model.Vec3(t.At.X, t.At.Y, t.At.Z), cube.Rotation);
    }

    void OnPetRemoved(FunctionCubes.Cube cube, FunctionCubes.Pet pet)
    {
        if (pets.TryGetValue(pet, out var t)) Drop(t);
    }

    /// <summary>The nest's record: the pet's FUN_140a4f230(m_nE0, m_nE8) → the bar's FUN_141993420(the marks, growth, max).</summary>
    void OnNurtureChanged(FunctionCubes.Cube cube, FunctionCubes.Pet pet)
    {
        if (!pets.TryGetValue(pet, out var t) || t.Bar == null || cube.Nurture is not { } n) return;
        t.Bar.Set((uint)pet.GaugeA, (uint)pet.GaugeB, (int)n.Growth, (int)n.MaxGrowth);
    }

    void Drop(Tracked t)
    {
        pets.Remove(t.Pet);
        byActor.Remove(t.BarActor);
        if (t.Bar != null) controller?.Release(t.Pet.ObjectId);
        if (t.Ballooned) Balloons()?.RemoveSpawnObject(t.Pet.ObjectId);
        if (t.Tagged && IsInstanceValid(t.Actor.Root)) NameTagsLayer()?.Remove(t.Actor.Root);
        if (IsInstanceValid(t.Actor.Root)) t.Actor.Root.QueueFree();
    }

    /// <summary>FUN_140a4f690 (@0x140a4f690): the owner tag is the NurturingQuestTag constant and that term tag runs.</summary>
    bool Gate(FunctionCubes.Pet pet) =>
        questTag != "" && string.Equals(pet.QuestTag, questTag, StringComparison.Ordinal) && TermTagRunning(questTag);

    public override void _Process(double delta)
    {
        var grid = Viewer != null && IsInstanceValid(Viewer) ? Viewer.Cubes?.Cells.Functions : null;
        if (grid != cubes) { if (grid == null) Unbind(); else Bind(grid); }
        if (pets.Count == 0) return;
        foreach (var t in pets.Values)
        {
            if (!t.Tagged || !t.Ballooned) Attach(t);
            // the sequence's end, then the state's update (StateIdleSpawnObject::vfunc_3)
            if (t.SequenceLeft > 0 && (t.SequenceLeft -= delta) <= 0) t.States.EndOfSequence();
            t.States.Update();
        }
        if (controller == null) return;
        bool any = false;
        foreach (var t in pets.Values)
        {
            if (t.Bar == null) continue;
            // vfunc_53: the flag follows the gate
            bool g = Gate(t.Pet);
            if (t.Bar.GetFlag() != g) t.Bar.SetFlag(g);
            any = true;
        }
        if (!any) return;
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
        field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        var eye = Viewer != null && IsInstanceValid(Viewer) ? Viewer.GlobalPosition : camera.GlobalPosition;
        foreach (var t in pets.Values)
            if (t.Bar != null && IsInstanceValid(t.Actor.Root)) t.BarActor.Distance = eye.DistanceTo(t.Actor.Root.GlobalPosition);
        layer = MovieLayerHost.Layers.IsVisible(CommonDepth.HpBar);
        controller.Process(project);
    }

    /// <summary>UIHudEntity's projection of the pet's vfunc_10 anchor ("Eff_UI", its position without one), in whole twips
    /// at the movie scale, and FUN_1412762d0's camera-pitch shift there.</summary>
    (float, float, float)? Project(SlimeEventBarController.Actor a)
    {
        if (!layer || !byActor.TryGetValue(a, out var t) || !IsInstanceValid(t.Actor.Root)) return null;
        var anchor = DummyAnchor.Point(t.Row.EffectDummies, "Eff_UI", t.Model, "Scene Root") ?? t.Actor.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        float shift = field == null ? 0 : PlayerNameTag.PitchShift(field, anchor);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0), shift);
    }
}
