using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Data-only scene check (res://tests/gathering_add_shot.tscn) for a server that spawns its gathering nodes: Fairy Tree Lake
/// (02000041) names no interact entity, so its two rice paddies (interact row 60156001, a gathering row) only exist through the
/// server's SSG_INTERACT_ADD. The check builds the field from the data, feeds it a built add of that row (no capture of a
/// server: the packet is made here), and draws it through FieldInteractDraws as the game does. It then sends the
/// gathering message (the node goes to state 0 until the row's reset time), ticks it back to state 1, and sends the
/// server's remove. It shoots each step into --dir.
/// The row names no model and the server picks it; the shot uses the homemade rice cube's actor (the row's recipe,
/// 60000011, the preset 60000011_rice_.flat: its KfmAsset, the grow kfm with three stage sequences), an assumption that
/// stands in for the server's choice; so are its first stage as the collected node (state 0) and its last as the full one.
/// The node stands a few metres from the field's SpawnPointPC (the server's spot is not in the data either). A sun and an
/// ambient light are added here, since the check builds the field without the field scene's lights.
/// Quits with 0 when it holds or the data has no such row (it says so), else 1.
/// </summary>
public partial class GatheringAddShotCheck : Node
{
    const int FieldId = 2000041, PaddyRow = 60156001;
    const string RiceKfm = "urn:llid:6b8ce270-0000-0000-0000-000000000000";
    const string Name = "RicePaddy_1";
    readonly List<string> fails = new();
    string dir = "";
    PackSet packs;
    Node3D people;
    FieldInteractDraws draws;
    LiveInteractObjects live;
    readonly Host host = new() { NowMs = 10_000 };
    Camera3D cam;
    Vector3 at;
    int frame, stage;
    bool skipped;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--dir") dir = args[i + 1];
        if (dir.Length > 0) DirAccess.MakeDirRecursiveAbsolute(dir);
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        string xblock = FieldData.XBlockOf(packs, FieldId);
        if (xblock == null) { fails.Add($"no xblock for field {FieldId}"); return; }
        var map = FieldMap.Load(packs, new FlatLibrary(packs), xblock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        people = new Node3D { Name = "Characters" };
        AddChild(people);
        var fnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        fnpcs.PlaceActors(people, map);
        draws = new FieldInteractDraws(fb.InteractMeshDraws, fb.Colliders, fb.InteractReactableDraws, fb.InteractColliders);
        AddChild(draws.Fader);
        host.Draws = draws;
        var table = InteractObjectTable.Shared(packs);
        live = new LiveInteractObjects(host, table);
        live.Attach(map.Entities);
        draws.SpawnWith(fnpcs, people, fb);
        draws.Bind(live, fnpcs.InteractActors);

        int named = live.All.Count(o => o.RowId == PaddyRow);
        GD.Print($"gathering add shot: {xblock}, {map.Entities.Count} entities, {live.All.Count} interact objects, {named} of row {PaddyRow}");
        if (named != 0) fails.Add($"the field names {named} objects of row {PaddyRow}: the add is not the only source");
        var row = table.Rows.FirstOrDefault(r => r.Id == PaddyRow);
        if (row == null)
        {
            // only the newer GMS2 data has the rice paddy rows; the other sets have nothing to add here
            GD.Print($"gathering add shot: SKIPPED, this data has no interact row {PaddyRow}");
            skipped = true;
            return;
        }
        if (row.Type != InteractObjectMessage.KindGathering) { fails.Add($"row {PaddyRow} is no gathering row in this data"); return; }
        var (icon, type) = MinimapIcons.InteractRowOf(packs, PaddyRow);
        GD.Print($"gathering add shot: row {PaddyRow} recipe {row.GatheringRecipeId} reset {row.ResetTimeMs} ms, minimap icon '{icon}' type {type}");
        if (type != InteractObjectMessage.KindGathering || string.IsNullOrEmpty(icon)) fails.Add($"minimap: icon '{icon}' type {type}");

        // the stand-in model: the rice cube actor's kfm stem, as an add names it (Anim), and its first sequence
        var (archive, entry) = AssetIndex.For(packs).Resolve(RiceKfm);
        if (entry == null) { fails.Add($"{RiceKfm} resolves to no kfm"); return; }
        var kfm = KfmFile.Load(packs, archive, entry);
        string stem = System.IO.Path.GetFileNameWithoutExtension(entry);
        // the grow kfm's stages: the first (sprout) as the collected node's state 0, the last (full) as state 1
        string seqA = kfm?.Sequences.FirstOrDefault()?.Name ?? "", seqB = kfm?.Sequences.LastOrDefault()?.Name ?? "";
        GD.Print($"gathering add shot: stand-in model {entry} ({kfm?.Sequences.Count ?? 0} sequences: {string.Join(", ", kfm?.Sequences.Select(s => s.Name) ?? [])})");

        var sp = map.Entities.FirstOrDefault(e => e.ModelName == "SpawnPointPC") ?? map.Entities.FirstOrDefault(e => e.ModelName.StartsWith("SpawnPointPC"));
        var p = sp?.Position ?? new Vec3(0, 0, 0);
        var spot = new System.Numerics.Vector3((float)p.X + 300, (float)p.Y, (float)p.Z);
        at = FieldBuilder.ToGodotPoint(new Vec3(spot.X, spot.Y, spot.Z));
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd, Name = Name, State = 1, Kind = InteractObjectMessage.KindGathering, RowId = PaddyRow,
            Position = spot, Rotation = System.Numerics.Vector3.Zero, Model = "MS2InteractActor", Anim = stem,
            AssetA = seqA, AssetB = seqB, Scale = 1,
        });

        cam = new Camera3D { Current = true, Far = 20000, Compositor = Ms2Bloom.GammaOut() };   // the game's gamma conversion for views without bloom
        AddChild(cam);
        cam.Position = at + new Vector3(0, 260, 420);
        cam.LookAt(at + new Vector3(0, 40, 0), Vector3.Up);
        var sun = new DirectionalLight3D { LightEnergy = 1.2f };
        AddChild(sun);
        sun.RotationDegrees = new Vector3(-50, 30, 0);
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.7f, 0.9f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.6f, 0.6f, 0.6f),
            },
        });
    }

    void Shot(string name)
    {
        if (dir.Length == 0) return;
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name));
        GD.Print($"gathering add shot: {name}");
    }

    public override void _Process(double delta)
    {
        if (live == null || skipped || fails.Count > 0) { Done(); return; }
        if (++frame % 10 != 0) return;
        try { Step(); }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    void Step()
    {
        var o = live.ByName(Name);
        switch (stage++)
        {
            case 0:
                if (o == null) { fails.Add("the add made no object"); Done(); return; }
                var actor = draws.Actor(o);
                if ((o.Kind, o.State, o.HasMasteryMark) != (InteractObjectMessage.KindGathering, (byte)1, true))
                    fails.Add($"added node: kind {o.Kind} state {o.State} mark {o.HasMasteryMark}");
                if (actor == null) { fails.Add("no actor drawn for the added node"); Done(); return; }
                if (actor.Root.GetParent() != people) fails.Add("the node's actor is not under the field's Characters");
                if (actor.Root.GlobalPosition.DistanceTo(at) > 1) fails.Add($"drawn at {actor.Root.GlobalPosition}, the add puts it at {at}");
                if (draws.Drawn(o) != true) fails.Add($"state 1: drawn {draws.Drawn(o)}");
                if (actor.Sequence != o.AssetB) fails.Add($"state 1 plays {actor.Sequence ?? "nothing"}, want {o.AssetB}");
                Shot("gadd_1_added.png");
                live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = Name, Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
                if (o.State != 0 || o.RespawnTickMs != host.NowMs + o.Row.ResetTimeMs) fails.Add($"gathered: state {o.State} respawn at {o.RespawnTickMs}");
                break;
            case 1:
                if (draws.Actor(o)?.Sequence != o.AssetA) fails.Add($"gathered: plays {draws.Actor(o)?.Sequence ?? "nothing"}, want {o.AssetA}");
                Shot("gadd_2_gathered.png");
                host.NowMs = o.RespawnTickMs;
                live.Tick(new Ms2.Formats.Model.Vec3(0, 0, 0), playerMoved: false);
                if (o.State != 1) fails.Add($"respawn: state {o.State}");
                if (draws.Drawn(o) != true) fails.Add($"respawn: drawn {draws.Drawn(o)}");
                break;
            case 2:
                if (draws.Actor(o)?.Sequence != o.AssetB) fails.Add($"respawn: plays {draws.Actor(o)?.Sequence ?? "nothing"}, want {o.AssetB}");
                Shot("gadd_3_respawned.png");
                var before = draws.Actor(o);
                int spawned = draws.SpawnedActors;
                live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = Name, Effect = "" });
                if (live.ByName(Name) != null) fails.Add("the remove left the object");
                if (before != null && !before.Root.IsQueuedForDeletion()) fails.Add("the removed node's actor is not freed");
                if (draws.SpawnedActors != spawned - 1) fails.Add($"{draws.SpawnedActors} spawned actors after the remove, want {spawned - 1}");
                break;
            case 3:
                Shot("gadd_4_removed.png");
                Done();
                break;
        }
    }

    void Done()
    {
        GD.Print($"gathering add shot: {(fails.Count == 0 ? skipped ? "nothing to check" : "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    sealed class Host : IInteractHost
    {
        public bool HasPlayer { get; set; }
        public bool IsRestricted(int kind) => false;
        public int FieldId => GatheringAddShotCheck.FieldId;
        public ushort Channel => 1;
        public long NowMs { get; set; }
        public int PlayerStateId => 1;
        public bool PlayerRiding => false;
        public bool RideOffForInteract(int rowId, string name) => false;
        public int LocalObjectId => -1;
        public bool ItemExists(int itemId) => true;
        public bool IsInteractObjectShutdown(int fieldId, int rowId) => false;
        public void FlushPlayerState() { }
        public float MasteryInteractionDistance => 300;
        public QuestMaskTable.QuestStatus QuestStatusOf(int questId) => QuestMaskTable.QuestStatus.Absent;
        public bool HasRequiredItem(uint code, int rank, uint consume) => false;
        public bool HasAdditionalEffect(uint effectId, ushort level) => false;
        public string AdditionalEffectName(uint effectId, ushort level) => "";
        public bool IsPartyLeader => false;
        public int MasteryGrade(int masteryType) => 0;
        public bool HasHomeInteractPrivilege(int rowId) => false;
        public int OwnPvpPoint => 0;
        public bool CanGatherRecipe(int recipeId) => true;
        public void Send(IOutPacket packet) { }
        public string Common(int id) => "";
        public string CommonByKey(string key) => "";
        public string ItemName(uint itemCode) => "";
        public string InteractActionName(int rowId) => "";
        public string InteractNoticeText(int nameId) => "";
        public string MasteryTypeName(int type) => "";
        public string MasteryGradeName(int type, int value) => "";
        public void SystemNotice(string text, int style = 1) { }
        public void ChatNotice(string text) { }
        public bool StartCasting(ICastingEventListener listener, string text, int durationMs) => false;
        public void CancelCasting() { }
        public void PlayPlayerAnim(string animName, bool loop) { }
        public void StopPlayerInteractAnim() { }
        public void OnObjectStateChanged(LiveInteractObject obj) => Draws?.Apply(obj);
        public void OnObjectRemoved(LiveInteractObject obj) => Draws?.Remove(obj);
        public void OnObjectSuccessEffect(LiveInteractObject obj, string effectAsset) { }
        public int OnOpenUiDialog(string swf, string value) => 0;
        public void OnGuideTrigger(int triggerType, int rowId) { }
        public void StillOpen(string what) { }
        public FieldInteractDraws Draws;
    }
}
