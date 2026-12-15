using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/world_ui_order.tscn, needs the game data): the world movies' canvas layers draw in the client's
/// CommonDepth order whatever parent made them. The client loads each movie into its CommonDepth layer sprite and the sprites
/// stack by index (CommonDepth.addLayer), so a chat balloon (7) draws over a name tag (2) (GitHub issue #169: the npcs'
/// speech balloons drew under the live name tags). Godot breaks a tie on the canvas layer number by each node's index in its
/// own parent, and these nodes come from different parents (the field, its contents, the HUD), so two movies of different
/// CommonDepth groups must not share a number. Every world movie node is made with its real constructor and its group is the
/// CommonDepth its movie loads into: DamageEffect 1, NameTag 2, HpBar 3, Emoticon to ChatBalloon 4-7 (the emoticon and chat
/// balloon movies share one node), Damage 8. Also checks they stay under the HUD's canvas layer (9 and up) and over the
/// effects' screen mask. Quits with 0 when all hold, else 1.
/// </summary>
public partial class WorldUiOrderCheck : Node
{
    public override void _Ready()
    {
        var fails = new List<string>();
        var made = new List<Node>();
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var ui = FieldContents.Ui(packs);
            var constants = FieldContents.Constants(packs);
            var window = new Vector2(1280, 720);
            var nameTag = new PlayerNameTag(ui, constants, "Me", window);
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            // (node, its CommonDepth group): 4 stands for the 4-7 group
            var all = new (CanvasLayer Node, int Group)[]
            {
                (new DamageEffect(ui, constants, window, 100), CommonDepth.DamageEffect),
                (new LiveNameTags(packs), CommonDepth.NameTag),
                (nameTag, CommonDepth.NameTag),
                (new NpcPresence(constants), CommonDepth.NameTag),
                (new LiveHpBars(packs), CommonDepth.HpBar),
                (new PlayerHpBar(ui, constants, nameTag, window), CommonDepth.HpBar),
                (new PlayerEpGauge(ui, new UiModel(tables), nameTag, window), CommonDepth.HpBar),
                (new TombGaugeBar(ui, constants, () => null, window), CommonDepth.HpBar),
                (new LiveBanners(packs), CommonDepth.HpBar),
                (new LiveBuffBalloons(packs), CommonDepth.HpBar),
                (new LiveShieldBars(packs), CommonDepth.HpBar),
                (new LiveTamingBars(packs), CommonDepth.HpBar),
                (new NurturingPetLayer(packs), CommonDepth.HpBar),
                (new NpcEmoticons(ui, constants, null, new List<FieldNpcs.Placed>()), CommonDepth.Emoticon),
                (new LiveMasteryMarks(packs), CommonDepth.Emoticon),
                (new DamageText(ui, constants, window), CommonDepth.Damage),
            };
            foreach (var (n, _) in all) made.Add(n);
            foreach (var (a, ga) in all)
                foreach (var (b, gb) in all)
                    if (ga < gb && a.Layer >= b.Layer)
                        fails.Add($"{a.GetType().Name} (CommonDepth {ga}, canvas {a.Layer}) does not draw under {b.GetType().Name} (CommonDepth {gb}, canvas {b.Layer}): a tie leaves it to the tree order");
            foreach (var (n, g) in all)
            {
                GD.Print($"world ui order: {n.GetType().Name} CommonDepth {g} canvas {n.Layer}");
                if (n.Layer <= ScreenMaskEffectNode.Layer && g != CommonDepth.DamageEffect)
                    fails.Add($"{n.GetType().Name} (canvas {n.Layer}) is not over the effects' screen mask ({ScreenMaskEffectNode.Layer})");
                if (n.Layer >= 9) fails.Add($"{n.GetType().Name} (canvas {n.Layer}) is not under the HUD (9)");
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var n in made) n.Free();
        foreach (var f in fails) GD.PrintErr("world ui order: FAIL " + f);
        GD.Print($"world ui order: {(fails.Count == 0 ? "ok" : $"FAIL {fails.Count}")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
