using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/preview_effect_camera.tscn) that a window's model view and the field each go by their own camera. A
/// model view updates and draws its scene with its own camera (UIModelView), whatever the field's camera sees.
/// - one effect in the field and the same one in a view of its own, in both orders of the tree: each is stepped with the
///   camera of the viewport that draws it;
/// - every actor preset item in the item preview's view (<see cref="Ui.CubeAvatarView"/>), its actor made by the field's own
///   spawner with the field's gate: with the field's camera turned away from the view's place, and with it looking there from
///   beyond the far line, the actor's sequence moves on every frame and its sequence effects are not culled;
/// - a field actor with sequence effects beside a view, in both orders: seen by the field's camera it is not culled by the
///   view's, and turned away from it is culled.
/// Needs a display, MS2_DATA and MS2_NIFXML. PREVIEW_OUT: a folder for the pictures. Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PreviewEffectCameraCheck : Node3D
{
    const string MapName = "62000000_UGC";
    const string EffectArchive = "Resource/Model/Effect";
    const string EffectEntry = "eff_additional_burn_keep_01.nif";
    const int Batch = 16, StepsWatched = 24;
    readonly List<string> fails = new();

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add(ex.ToString()); }
        GD.Print($"preview effect camera: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        Engine.MaxFps = 60;   // the gate's far interval is in seconds: enough frames must fall in one
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs) { TextureArchives = [ModelBuilder.TextureArchive, EffectArchive] };
        var camera = new Camera3D { Name = "FieldCamera", Near = 1f, Far = 20000f, Compositor = Ms2Bloom.GammaOut() };
        AddChild(camera);
        camera.MakeCurrent();
        await Effects(packs, builder, camera);
        await Actors(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), camera);
    }

    async Task Effects(PackSet packs, ModelBuilder builder, Camera3D camera)
    {
        string entry = packs.FindByFileName(EffectArchive, EffectEntry);
        if (entry == null) { fails.Add($"{EffectEntry}: not in {EffectArchive}"); return; }
        var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, EffectArchive, entry));
        camera.LookAtFromPosition(new Vector3(500f, 60f, 0f), new Vector3(0f, 60f, 0f), Vector3.Up);   // from the side
        foreach (bool viewFirst in new[] { false, true })
        {
            string tag = viewFirst ? "view first" : "field first";
            var field = new EffectInstance(scene, builder, 1e7f, 1) { Name = "FieldEffect" };
            var view = new SubViewport { Size = new Vector2I(300, 300), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            var shown = new EffectInstance(scene, builder, 1e7f, 1) { Name = "ViewEffect" };
            view.AddChild(shown);
            var own = new Camera3D { Current = true, Near = 1f, Far = 5000f, Compositor = Ms2Bloom.GammaOut() };
            view.AddChild(own);
            own.LookAtFromPosition(new Vector3(0f, 60f, 500f), new Vector3(0f, 60f, 0f), Vector3.Up);
            if (viewFirst) { AddChild(view); AddChild(field); } else { AddChild(field); AddChild(view); }
            if (!shown.ReadsCamera) fails.Add($"{EffectEntry} reads no camera");
            await Frames(40);
            foreach (var (what, fx, cam) in new[] { ("the field's effect", field, camera), ("the view's effect", shown, own) })
            {
                float off = fx.CameraPlace.DistanceTo(cam.GlobalPosition);
                GD.Print($"preview effect camera: {tag}: {what} was stepped with a camera {off:F1} from its own viewport's");
                if (!(off < 1f)) fails.Add($"{tag}: {what} was stepped with another viewport's camera ({fx.CameraPlace}, not {cam.GlobalPosition})");
            }
            Shot(view, "effect_" + (viewFirst ? "view_first" : "field_first"));
            Shot(GetViewport(), "field_" + (viewFirst ? "view_first" : "field_first"));
            field.Free();
            view.Free();
        }
    }

    sealed class Shown
    {
        public int Item;
        public Ui.CubeAvatarView View;
        public AnimationPlayer Player;
        public ActorSeqEffects Fx;
        public double Last;
        public int Stood, Culled;
    }

    async Task Actors(PackSet packs, ModelBuilder builder, Camera3D camera)
    {
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var assets = AssetIndex.For(packs);
        var fb = new FieldBuilder(packs, assets, builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        fb.World.Visible = false;
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = LiveSession.InstallObjectOf;
        var cubes = new FieldCubes(fb, cells, flats, LiveSession.ItemDataOf);
        AddChild(cubes);
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        // the field's gate, as the field's contents make it, its focus the camera's target
        var gate = new OffscreenAnimation();
        var focus = Vector3.Zero;
        gate.Focus = () => focus;
        AddChild(gate);
        cubes.BindSpawner(new FieldNpcs(packs, assets, builder) { Gate = gate }, people);

        var items = new List<int>();
        for (int id = 50100000; id < 50500000; id++)
            if (LiveSession.ItemDataOf(id) is { InstallPreset: { Length: > 0 } preset } && flats.Get(preset) is { } flat && flat.Mixins.Contains("Actor")) items.Add(id);
        var limit = global::Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(packs);
        var cubeCamera = global::Ms2.Ui.Hud.ItemPreviewCamera.Cube(global::Ms2.Ui.GameTables.Shared(packs, "en"));

        // (where the field's camera stands and looks, and the focus the far line is measured from; a view's model is at the origin)
        var places = new (string what, Vector3 at, Vector3 to)[]
        {
            ("the field's camera turned away", new Vector3(0f, 500f, 9000f), new Vector3(0f, 0f, 12000f)),
            ("the field's camera beyond the far line", new Vector3(0f, 500f, 6000f), Vector3.Zero),
        };
        var starts = new SortedDictionary<string, int>(StringComparer.Ordinal);   // the presets' InitialSequence
        int shown = 0, moving = 0, withFx = 0, none = 0, fxItem = 0;
        var stood = new int[places.Length];
        var culled = new int[places.Length];
        for (int from = 0; from < items.Count; from += Batch)
        {
            var batch = new List<Shown>();
            foreach (int id in items.Skip(from).Take(Batch))
            {
                var view = Ui.CubeAvatarView.Create(packs, Settings.NifXml, LiveSession.ItemDataOf(id), new global::Ms2.Ui.Hud.AvatarControl(limit, 0, 0, 0), new Vector2I(64, 64), cubeCamera, cubes.PresetGuideModel);
                if (view == null) { none++; continue; }
                string start = flats.Get(LiveSession.ItemDataOf(id).InstallPreset).Props.GetValueOrDefault("InitialSequence") ?? "";
                starts[start] = starts.GetValueOrDefault(start) + 1;
                AddChild(view);
                shown++;
                var s = new Shown { Item = id, View = view, Player = view.FindChildren("AnimationPlayer", "AnimationPlayer", true, false).OfType<AnimationPlayer>().FirstOrDefault(), Fx = Find(view) };
                if (s.Fx != null) { withFx++; if (fxItem == 0 && s.Fx.IsProcessing()) fxItem = id; }
                if (Loops(s.Player)) { batch.Add(s); moving++; }
                else if (s.Fx != null) batch.Add(s);
                else view.QueueFree();
            }
            for (int p = 0; p < places.Length; p++)
            {
                camera.LookAtFromPosition(places[p].at, places[p].to, Vector3.Up);
                focus = places[p].at;
                await Frames(4);
                foreach (var s in batch) { s.Last = -1; s.Stood = s.Culled = 0; }
                for (int f = 0; f < StepsWatched; f++)
                {
                    await Frames(1);
                    foreach (var s in batch)
                    {
                        if (Loops(s.Player))
                        {
                            double at = s.Player.CurrentAnimationPosition;
                            if (at == s.Last) s.Stood++;
                            s.Last = at;
                        }
                        if (s.Fx is { WasOffscreen: true }) s.Culled++;
                    }
                }
                foreach (var s in batch)
                {
                    if (s.Stood > 0) { stood[p]++; if (stood[p] <= 3) fails.Add($"{s.Item}: its sequence stood still on {s.Stood} of {StepsWatched} frames with {places[p].what}"); }
                    if (s.Culled > 0) { culled[p]++; if (culled[p] <= 3) fails.Add($"{s.Item}: its sequence effects were culled on {s.Culled} of {StepsWatched} frames with {places[p].what}"); }
                }
            }
            foreach (var s in batch) s.View.QueueFree();
            await Frames(2);
        }
        GD.Print($"preview effect camera: {items.Count} actor presets, {shown} shown ({none} without a model), {moving} with a looping sequence, {withFx} with sequence effects; InitialSequence {string.Join(", ", starts.Select(x => $"'{x.Key}' {x.Value}"))}");
        for (int p = 0; p < places.Length; p++) GD.Print($"preview effect camera:   {places[p].what}: {stood[p]} stood still, {culled[p]} had their effects culled");
        if (moving == 0) fails.Add("no actor preset plays a looping sequence");

        // a field actor beside a view
        if (fxItem == 0) { GD.Print("preview effect camera: no actor preset with running sequence effects in this data set"); return; }
        foreach (bool viewFirst in new[] { false, true })
        {
            string tag = viewFirst ? "view first" : "field first";
            var actor = cubes.PresetGuideModel(fxItem);
            var view = Ui.CubeAvatarView.Create(packs, Settings.NifXml, LiveSession.ItemDataOf(fxItem), new global::Ms2.Ui.Hud.AvatarControl(limit, 0, 0, 0), new Vector2I(300, 300), cubeCamera, cubes.PresetGuideModel);
            // away from the origin, where only the field's camera looks
            actor.Position = new Vector3(0f, 0f, 30000f);
            if (viewFirst) { AddChild(view); AddChild(actor); } else { AddChild(actor); AddChild(view); }
            var fieldFx = Find(actor);
            var viewFx = Find(view);
            foreach (bool sees in new[] { true, false })
            {
                focus = actor.Position;
                camera.LookAtFromPosition(actor.Position + new Vector3(0f, 200f, 800f), actor.Position + (sees ? Vector3.Zero : new Vector3(0f, 200f, 3000f)), Vector3.Up);
                await Frames(4);
                GD.Print($"preview effect camera: {fxItem}, {tag}, the field's camera {(sees ? "on" : "off")} the field's actor: its effects culled {fieldFx.WasOffscreen}, the view's {viewFx.WasOffscreen}");
                if (fieldFx.WasOffscreen == sees) fails.Add($"{fxItem}, {tag}: the field actor's effects {(sees ? "were culled in the field camera's view" : "ran out of the field camera's view")}");
                if (viewFx.WasOffscreen) fails.Add($"{fxItem}, {tag}: the view's effects were culled");
            }
            Shot(view.GetChildren().OfType<SubViewport>().First(), $"actor_{fxItem}_{(viewFirst ? "view_first" : "field_first")}");
            actor.Free();
            view.Free();
        }
    }

    static bool Loops(AnimationPlayer p) =>
        p != null && p.IsPlaying() && p.CurrentAnimationLength > 0.1 && p.GetAnimation(p.CurrentAnimation).LoopMode != Animation.LoopModeEnum.None;

    static ActorSeqEffects Find(Node n)
    {
        if (n is ActorSeqEffects fx) return fx;
        foreach (var c in n.GetChildren())
            if (Find(c) is { } r) return r;
        return null;
    }

    // n frames, each drawn and each with a process step of its own: with the render thread apart, two draws can end inside one step
    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
        {
            ulong step = Engine.GetProcessFrames();
            do await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            while (Engine.GetProcessFrames() == step);
        }
    }

    static void Shot(Viewport v, string name)
    {
        if (OS.GetEnvironment("PREVIEW_OUT") is not { Length: > 0 } dir) return;
        var img = v.GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        img.SavePng($"{dir}/{name}.png");
    }
}
