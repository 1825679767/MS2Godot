using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/preview_kept_effect.tscn) of the effect a mount portrait and a pet window keep on their model: the riding
/// row's loopEffect (AvatarRidee::vfunc_12 @0x1409f98e0, avatarpc.cpp:1362-1371) and the keepEffect of the pet's npc
/// (AvatarPet::FUN_1409f8e10 @0x1409f8e10, avatarpc.cpp:1225-1245). For the first mount of each loopEffect and each pet with a
/// keepEffect: the effect is kept in the view's own world and draws (the picture without it is another one); a row without one
/// gets no effect layer; another pet's row stops the old effect; nothing of it is left once the view is gone.
/// Needs a display, MS2_DATA and MS2_NIFXML. PREVIEW_OUT: a folder for the pictures. Quits with 0 when every check holds, else 1.
/// </summary>
public partial class PreviewKeptEffectCheck : Node3D
{
    static readonly Vector2I Size = new(300, 300);
    readonly List<string> fails = new();
    int shown;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { fails.Add(ex.ToString()); }
        GD.Print($"preview kept effect: {shown} views: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var loops = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int plain = 0;
        foreach (string name in packs.List("Xml").Where(n => n.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal))
        {
            if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(name), out int id) || !RideData.HasAvailableRow(packs, id)) continue;
            var row = RideData.Load(packs, id);
            if (!string.IsNullOrEmpty(row.LoopEffect)) loops.TryAdd(row.LoopEffect, id);
            else if (plain == 0 && !string.IsNullOrEmpty(row.Kfm)) plain = id;
        }
        if (loops.Count == 0) fails.Add("no mount with a loopEffect");
        RideeAvatarView Mount(int id) => RideeAvatarView.Create(packs, Settings.NifXml, RideData.Load(packs, id).UiRow, Size);
        foreach (var (effect, id) in loops)
        {
            var v = Mount(id);
            if (v == null) { fails.Add($"mount {id}: no view"); continue; }
            AddChild(v);
            await Kept($"mount_{id}", v, () => v.Effects, () => v.LoopEffect);
            RimLight($"mount {id}", packs, effect);
            Strips($"mount {id}", packs, effect, v.Effects, v.LoopEffect);
            await Gone(v, v.Effects);
        }
        if (Mount(plain) is { } bare)
        {
            AddChild(bare);
            await Frames(3);
            if (bare.Effects != null || bare.LoopEffect != 0) fails.Add($"mount {plain}: an effect layer without a loopEffect");
            await Gone(bare, null);
        }

        var npcs = FieldContents.Npcs(packs);
        var ids = tables.Pets.Ids.OrderBy(i => i).ToList();
        bool Keeps(uint id) => !string.IsNullOrEmpty(npcs.Find((int)id)?.KeepEffect);
        uint other = ids.First(i => !Keeps(i) && !string.IsNullOrEmpty(npcs.Find((int)i)?.Kfm));
        var avatar = new PetPreviewAvatar(tables.Pets.Find(other));
        var pet = PetAvatarView.Create(packs, Settings.NifXml, tables, avatar, Size);
        AddChild(pet);
        await Frames(3);
        if (pet.Effects != null || pet.KeepEffect != 0) fails.Add($"pet {other}: an effect layer without a keepEffect");
        var kept = ids.Where(Keeps).ToList();
        GD.Print($"preview kept effect: {loops.Count} mount effects, {kept.Count} pets with a keepEffect");
        foreach (uint id in kept)
        {
            int before = pet.KeepEffect;
            avatar.SetPet(tables.Pets.Find(id));
            if (before != 0 && pet.Effects.IsKept(before)) fails.Add($"pet {id}: the last pet's effect is still kept");
            await Kept($"pet_{id}", pet, () => pet.Effects, () => pet.KeepEffect);
            RimLight($"pet {id}", packs, npcs.Find((int)id).KeepEffect);
        }
        int last = pet.KeepEffect;
        avatar.SetPet(tables.Pets.Find(other));
        if (pet.KeepEffect != 0 || (last != 0 && pet.Effects.IsKept(last))) fails.Add($"pet {other}: the last pet's effect stays on a pet without one");
        await Gone(pet, pet.Effects);
    }

    /// <summary>The effect kept and drawn: with the model and the clocks standing still, the picture with its parts differs from the one
    /// without them.</summary>
    async Task Kept(string name, Node view, Func<WindowEffects> effects, Func<int> handle)
    {
        shown++;
        var fx = effects();
        if (fx == null || handle() == 0 || !fx.IsKept(handle())) { fails.Add($"{name}: no effect kept"); return; }
        var port = view.FindChildren("*", "SubViewport", true, false).OfType<SubViewport>().First();
        if (fx.GetViewport() != port) fails.Add($"{name}: the effect is not in the view's own world");
        float best = await Drawn(name, view, port, fx, handle());
        string where = "";
        if (best < Least)
        {
            // a flat ring on the ground seen from ground level (riding row 99910240: cameraPosition z 0) is no pixel of the portrait:
            // it must draw when looked at from above
            var cam = port.GetCamera3D();
            var (at, d) = (cam.GlobalPosition, cam.GlobalPosition.Length());
            cam.LookAtFromPosition(new Vector3(at.X, 0f, at.Z).Normalized() * d + Vector3.Up * d, Vector3.Zero, Vector3.Up);
            best = await Drawn(name + "_above", view, port, fx, handle());
            where = " (outside the portrait's own frame, seen from above)";
        }
        GD.Print($"preview kept effect:   {name}: {fx.Spawned} parts, {best * 100f:F2} % of the picture is the effect's{where}");
        if (best < Least) fails.Add($"{name}: the effect does not draw");
    }

    /// <summary>The share of the picture an effect must change: 20 pixels; nothing else changes between the two pictures.</summary>
    const float Least = 20f / (300 * 300);

    async Task<float> Drawn(string name, Node view, SubViewport port, WindowEffects fx, int handle)
    {
        float best = 0f;
        for (int t = 0; t < 6 && best < Least; t++)
        {
            await Frames(20);
            Engine.TimeScale = 0;
            view.ProcessMode = ProcessModeEnum.Disabled;
            await Frames(2);
            var with = Shot(port, name, "with");
            fx.SetVisible(handle, false);
            await Frames(2);
            var without = Shot(port, name, "without");
            fx.SetVisible(handle, true);
            view.ProcessMode = ProcessModeEnum.Inherit;
            Engine.TimeScale = 1;
            best = Mathf.Max(best, Changed(with, without));
        }
        return best;
    }

    /// <summary>A file with swoosh parts has a strip for each on the model, following its node.</summary>
    void Strips(string name, PackSet packs, string effect, WindowEffects fx, int handle)
    {
        int want = EffectTable.For(packs).Get(effect).Count(p => p.TypeId == EffectSkipTable.TypeSwoosh);
        var made = fx.KeptNodes(handle).OfType<Net.SwooshEffect>().ToList();
        if (made.Count != want || made.Any(s => !s.Tracking)) fails.Add($"{name}: {want} swoosh parts, {made.Count} strips made, {made.Count(s => s.Tracking)} on their node");
        else if (want > 0) GD.Print($"preview kept effect:   {name}: {made.Count} swoosh strips");
    }

    /// <summary>A file with chaoslight parts has its layers on the model's meshes, one without has none (the last model's are off).</summary>
    void RimLight(string name, PackSet packs, string effect)
    {
        bool has = EffectTable.For(packs).Get(effect).Any(p => p.TypeId == EffectSkipTable.TypeChaosLight);
        if (has != Net.ChaosLayers.Meshes > 0) fails.Add($"{name}: chaos light parts {has}, meshes with a layer {Net.ChaosLayers.Meshes}");
    }

    async Task Gone(Node view, WindowEffects effects)
    {
        view.QueueFree();
        await Frames(2);
        if (effects != null && IsInstanceValid(effects)) fails.Add("an effect layer outlives its view");
        if (Net.ChaosLayers.Meshes != 0) fails.Add("a chaos light layer outlives its view");
    }

    /// <summary>Waits for <paramref name="n"/> frames drawn, each of a process frame of its own.</summary>
    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
        {
            ulong f = Engine.GetProcessFrames();
            do await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            while (Engine.GetProcessFrames() == f);
        }
    }

    static Image Shot(SubViewport v, string name, string tag)
    {
        var img = v.GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        if (OS.GetEnvironment("PREVIEW_OUT") is { Length: > 0 } dir) img.SavePng($"{dir}/{name}_{tag}.png");
        return img;
    }

    /// <summary>The share of pixels that differ by more than 4 of 255 in a channel.</summary>
    static float Changed(Image a, Image b)
    {
        var p = a.GetData();
        var q = b.GetData();
        int n = 0;
        for (int i = 0; i < p.Length; i += 4)
            for (int c = 0; c < 4; c++)
                if (Math.Abs(p[i + c] - q[i + c]) > 4) { n++; break; }
        return n * 4f / p.Length;
    }
}
