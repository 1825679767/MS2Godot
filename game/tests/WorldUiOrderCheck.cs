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
/// CommonDepth its movie loads into: DamageEffect 1, NameTag 2, HpBar 3, ChatBalloon 7 (NpcEmoticons hosts both emoticons and
/// chat balloons on one node), Damage 8. Also checks MovieLayerHost.WorldCanvasLayer gives each world depth group its own layer
/// strictly between the full-screen effects' layers (ScreenPassNode, ScreenMaskEffectNode: below 0, in the client's post step
/// order) and the HUD's canvas layer (9 and up). Quits with 0 when all hold, else 1.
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
            // (node, its CommonDepth load layer)
            var all = new (CanvasLayer Node, int Group)[]
            {
                (new DamageEffect(ui, constants, window, 100), CommonDepth.DamageEffect),
                (new LiveNameTags(packs), CommonDepth.NameTag),
                (nameTag, CommonDepth.NameTag),
                (new NpcPresence(constants), CommonDepth.NameTag),
                (new CubeUgcHeadLayer(ui), CommonDepth.NameTag),
                (new PortalTooltipLayer(ui), CommonDepth.NameTag),
                (new LiveHpBars(packs), CommonDepth.HpBar),
                (new PlayerHpBar(ui, constants, nameTag, window), CommonDepth.HpBar),
                (new PlayerEpGauge(ui, new UiModel(tables), nameTag, window), CommonDepth.HpBar),
                (new TombGaugeBar(ui, constants, () => null, window), CommonDepth.HpBar),
                (new LiveBuffBalloons(packs), CommonDepth.HpBar),
                (new LiveShieldBars(packs), CommonDepth.HpBar),
                (new LiveTamingBars(packs), CommonDepth.HpBar),
                (new NurturingPetLayer(packs), CommonDepth.HpBar),
                (new LiveBanners(packs), CommonDepth.ChatBalloon),
                (new NpcEmoticons(ui, constants, null, new List<FieldNpcs.Placed>()), CommonDepth.ChatBalloon),
                (new LiveMasteryMarks(packs), CommonDepth.ChatBalloon),
                (new BootyPopupLayer(ui, constants), CommonDepth.ChatBalloon),
                (new CubeNoticeLayer(ui), CommonDepth.ChatBalloon),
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
                int want = MovieLayerHost.WorldCanvasLayer(g);
                if (n.Layer != want)
                    fails.Add($"{n.GetType().Name} (CommonDepth {g}) has canvas {n.Layer}, expected WorldCanvasLayer({g})={want}");
                if (n.Layer <= ScreenPassNode.PostShimmerLayer)
                    fails.Add($"{n.GetType().Name} (canvas {n.Layer}) is not over the full-screen effects ({ScreenPassNode.PostShimmerLayer} and below): they would change it");
                if (n.Layer >= 9) fails.Add($"{n.GetType().Name} (canvas {n.Layer}) is not under the HUD (9)");
            }
            // the client's post steps 7, 8, 9, 0xb, 0x12
            int[] post = { ScreenPassNode.MonochromeLayer, ScreenMaskEffectNode.Layer, ScreenPassNode.RadialBlurLayer, ScreenPassNode.GaussianBlurLayer, ScreenPassNode.PostShimmerLayer };
            for (int i = 1; i < post.Length; i++)
                if (post[i - 1] >= post[i]) fails.Add($"the full-screen effects' layers {string.Join(", ", post)} are not in the post step order");
            // WorldCanvasLayer gives each distinct world CommonDepth group its own canvas layer under the HUD (9)
            int[] depthGroups = { CommonDepth.DamageEffect, CommonDepth.NameTag, CommonDepth.HpBar, CommonDepth.Emoticon, CommonDepth.DropIcon, CommonDepth.ChatBalloon, CommonDepth.Damage };
            for (int i = 1; i < depthGroups.Length; i++)
            {
                int lo = MovieLayerHost.WorldCanvasLayer(depthGroups[i - 1]);
                int hi = MovieLayerHost.WorldCanvasLayer(depthGroups[i]);
                if (lo >= hi)
                    fails.Add($"WorldCanvasLayer({depthGroups[i - 1]})={lo} is not under WorldCanvasLayer({depthGroups[i]})={hi}");
            }
            if (MovieLayerHost.WorldCanvasLayer(CommonDepth.Damage) >= 9)
                fails.Add($"WorldCanvasLayer(Damage)={MovieLayerHost.WorldCanvasLayer(CommonDepth.Damage)} is not under the HUD (9)");
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var n in made) n.Free();
        foreach (var f in fails) GD.PrintErr("world ui order: FAIL " + f);
        GD.Print($"world ui order: {(fails.Count == 0 ? "ok" : $"FAIL {fails.Count}")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
