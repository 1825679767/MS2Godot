using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_start_delay_check.tscn, game data) of a nif part with a negative startDelay: the priest's
/// GodCross wings (eff_priest_godcross_cast_02.xml, Eff_Priest_GodCross_Cast_02_b.nif, startDelay -1) start 1 s into their nif
/// and draw from the first tick, as the client starts them (CEffect::vfunc_3, effectservice.cpp:365, then CNifEffect::vfunc_4
/// sets the phase, nifeffectparam.cpp:867-884). Played through the scene runtime (a skill effect: EffectInstance, Delay = -1)
/// its clock reads 1 when made and 1 + the frame after the first tick, and it is shown (before, it ran from 0). Made as a plain
/// model (EffectNif.Build: an item's or equip's hung effect) its controllers' player stands at 1 s and its particles' clock
/// at 1 (before, the player started at 0).
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectStartDelayCheck : Node
{
    const string Xml = "ch/skill/priest/eff_priest_godcross_cast_02.xml";   // under effect/ in Xml
    const string NifName = "Eff_Priest_GodCross_Cast_02_b.nif";
    const string Entry = "ch/skill/priest/eff_priest_godcross_cast_02_b.nif";
    const float Skip = 1f, Eps = 1e-4f;
    readonly List<string> fails = new();
    EffectInstance fx, particles;
    AnimationPlayer player;
    int frames;
    double firstDelta;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        if (fails.Count > 0) Finish();
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var part = (EffectTable.For(packs).Get(Xml) ?? throw new InvalidOperationException($"{Xml}: not in this data"))
            .Single(p => p.FilePath != null && p.FilePath.EndsWith(NifName, StringComparison.OrdinalIgnoreCase));
        GD.Print($"effect start delay: {NifName} startDelay {part.StartDelay}, duration {part.Duration}");
        if (part.StartDelay != -Skip) { fails.Add($"{NifName}: startDelay {part.StartDelay}, want {-Skip}"); return; }

        // the skill path (CombatLayer.TryScene): the scene runtime with the part's delay
        var sc = CombatLayer.ParseScene(packs, builder.Spec, Entry, "effect start delay");
        if (sc == null) { fails.Add($"{Entry}: no scene"); return; }
        fx = new EffectInstance(sc, builder, part.Duration, 1, part.UseLighting, true, part.Duration <= 0) { Delay = part.StartDelay };
        if (fx.Delay != 0) fails.Add($"scene: made with delay {part.StartDelay} waits {fx.Delay}, want 0");
        if (MathF.Abs(fx.Clock - Skip) > Eps) fails.Add($"scene: made with delay {part.StartDelay}, clock {fx.Clock}, want {Skip}");
        AddChild(fx);
        fx.FileSpace = Transform3D.Identity;

        // the equip path (EquipApplier.HangPart): the plain model and its particle systems
        var root = Ms2Godot.Ui.EffectNif.Build(builder, packs, part, part.StartDelay);
        AddChild(root);
        player = root.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer");
        if (player == null) fails.Add("model: no controller player (the nif has transform keys)");
        else if (MathF.Abs((float)player.CurrentAnimationPosition - Skip) > Eps) fails.Add($"model: the player starts at {player.CurrentAnimationPosition:0.####}, want {Skip}");
        particles = root.GetNodeOrNull<EffectInstance>(Ms2Godot.Ui.EffectNif.ParticlesNode);
        if (particles == null) fails.Add("model: no particle systems (the nif has the wing feathers)");
        else if (MathF.Abs(particles.Clock - Skip) > Eps) fails.Add($"model: particles made with delay {part.StartDelay}, clock {particles.Clock}, want {Skip}");
    }

    public override void _Process(double delta)
    {
        if (++frames == 1) { firstDelta = delta; return; }
        // read on the second frame: by then every instance has ticked the first frame, whatever the order of the nodes
        float want = Skip + (float)firstDelta;
        if (!fx.Drawn) fails.Add("scene: hidden on the first tick");
        if (fx.Clock < want - 0.05f || fx.Clock > want + delta + 0.05f) fails.Add($"scene: clock {fx.Clock:0.####} after the first tick, want about {want:0.####}");
        if (player != null && player.CurrentAnimationPosition < Skip) fails.Add($"model: the player stands at {player.CurrentAnimationPosition:0.####} after the first tick, want past {Skip}");
        GD.Print($"effect start delay: scene clock {fx.Clock:0.####} drawn {fx.Drawn}, model player {player?.CurrentAnimationPosition:0.####}, particles clock {particles?.Clock:0.####} (frame {firstDelta:0.####} s)");
        Finish();
    }

    void Finish()
    {
        foreach (var f in fails) GD.PrintErr("effect start delay: FAIL " + f);
        GD.Print(fails.Count == 0 ? "effect start delay: PASS" : $"effect start delay: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
