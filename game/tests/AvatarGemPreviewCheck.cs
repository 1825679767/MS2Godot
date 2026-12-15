using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/avatar_gem_preview.tscn) of the gem branch of ItemPreview::ApplyItemToAvatar
/// (itempreview.cpp:613-620: FUN_1418bc110 -> AvatarPC::EquipItem) on the preview avatar, over every tomb (5), fishing (8)
/// and swim (6) gem of the data. Each gem goes through the shop and item previews' action (<see cref="ItemPreviewAction.For"/>:
/// the kind, the item and the data id CreatePreviewItem's CreateGem(subtype, Param1) gives it, itempreview.cpp:246-251) and
/// <see cref="AvatarView.PlayGem"/>:
/// a tomb hides the avatar behind its tomb (pc.cpp:4058-4064), a fishing gem holds its rod with the chair
/// (StateFishing::EquipRod, statefishingdata.cpp:464-539), a swim gem starts its swim (StateSwim). The gem's data id must name
/// its row (the tomb and swim rows when the feature is on, the rod). A re-dress leaves the state with nothing kept.
/// Needs MS2_DATA and MS2_NIFXML. Quits with 0 when every gem shows what the client puts on, else 1.
/// </summary>
public partial class AvatarGemPreviewCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"avatar gem preview: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        var equip = new EquipApplier(packs, ModelBuilder.Ui(packs, Settings.NifXml));
        var gems = new List<ItemData>();
        for (int id = 70500000; id < 70800000; id++)
            if (tables.Items.Get(id) is { IsGemItem: true, GemSubtype: 5 or 8 or 6 } d) gems.Add(d);
        var control = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        var skin = new SkinColor(new Rgba(0xC8, 0xD2, 0xE6, 0xFF), new Rgba(0xC8, 0xD2, 0xE6, 0xFF));
        var (items, _) = Look.StarterLook.Build(packs, 0, 10, new Dictionary<string, int>(), 0);
        for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
        var look = new CharacterLook(3, "gem", 0, 0, items, skin);
        int wornRh = items.FirstOrDefault(i => i.Slot == EquipSlot.RH)?.Id ?? 0;
        var counts = new SortedDictionary<int, int> { [5] = 0, [6] = 0, [8] = 0 };
        int rows = 0, featureOff = 0, tombs = 0, rodsHeld = 0, rodsNoModel = 0, chairs = 0, chairPaths = 0, swimFx = 0, leftover = 0;
        foreach (var d in gems)
        {
            string at = $"gem {d.Id} (kind {d.GemSubtype}, data {d.GemParam})";
            var a = ItemPreviewAction.For(Item.Create(tables.Items, d.Id, 1), tables);
            if (a == null || a.GemKind != d.GemSubtype) { fails.Add($"{at}: the preview action has gem {a?.GemKind}"); continue; }
            var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
            if (view == null) { fails.Add($"{at}: no avatar view"); continue; }
            AddChild(view);
            for (int k = 0; k < 2; k++) await Frame();
            view.PlayGem(a.GemKind, a.GemItemId, a.GemDataId);
            for (int k = 0; k < 3; k++) await Frame();
            counts[d.GemSubtype]++;
            var (row, feature) = view.GemRow;
            if (!feature) featureOff++;
            else if (row) rows++;
            else fails.Add($"{at}: the data id names no row");
            if (view.GemState.Kind != d.GemSubtype) fails.Add($"{at}: the avatar is in gem state {view.GemState.Kind}");
            switch (d.GemSubtype)
            {
                case TombGems.GemType:
                    if (view.TombShown && !view.CopyDrawn) tombs++;
                    else fails.Add($"{at}: tomb shown {view.TombShown}, avatar drawn {view.CopyDrawn}");
                    break;
                case FishingRods.GemType:
                    var rod = GemRods(packs).FindForGem(a.GemDataId);
                    // a rod item whose model names no slot group (every GMS2 rod: <slot name="">) is put in no slot
                    // (FUN_1411ec190): the worn weapon stays in the right hand
                    bool model = rod != null && equip.WornModel(rod.Code)?.Element("slots")?.Elements("slot")
                        .Any(sl => !string.IsNullOrEmpty((string)sl.Attribute("name"))) == true;
                    if (rod == null || view.HeldRod != rod.Code) fails.Add($"{at}: rod {rod?.Code} held {view.HeldRod}");
                    else if (model ? view.RightHandItem == rod.Code : view.RightHandItem == wornRh) { if (model) rodsHeld++; else rodsNoModel++; }
                    else fails.Add($"{at}: rod {rod.Code} (model {model}) yet the right hand builds {view.RightHandItem}");
                    if (rod != null && FishingRods.ModelPath(rod.Chair) is { } chair && packs.Exists(chair.Archive, chair.Entry))
                    {
                        chairPaths++;
                        if (view.FishingChair.Chair) chairs++;
                        else fails.Add($"{at}: the chair {rod.Chair} does not hang on the avatar");
                    }
                    if (!view.PlayingSequence.StartsWith("Fishing_", StringComparison.OrdinalIgnoreCase)) fails.Add($"{at}: plays {view.PlayingSequence}");
                    break;
                default:
                    if (view.SwimEffectShown) swimFx++;
                    break;
            }
            view.Refresh();                      // a re-dress leaves the gem state: nothing stays
            for (int k = 0; k < 3; k++) await Frame();
            if (view.GemState.Kind != 0 || view.TombShown || !view.CopyDrawn || view.FishingChair.Chair || view.SwimEffectShown || view.HeldRod != 0)
                leftover++;
            view.QueueFree();
            await Frame();
        }
        GD.Print($"avatar gem preview: {gems.Count} gems: tomb(5) {counts[5]}, swim(6) {counts[6]}, fishing(8) {counts[8]}; data id names its row {rows} " +
            $"({featureOff} with the feature off); tomb shown {tombs}/{counts[5]}, rod in the hand {rodsHeld}/{counts[8]} ({rodsNoModel} rods with no model group: the worn weapon stays), chair hung {chairs}/{chairPaths}, " +
            $"swim effect {swimFx}/{counts[6]}; {leftover} left over after the re-dress");
        if (leftover > 0) fails.Add($"{leftover} runs kept the gem state after the re-dress");
        if (rodsHeld == 0 && rodsNoModel < counts[8]) fails.Add("no fishing rod is built in the hand");
        if (counts.Values.Any(c => c == 0)) fails.Add("the data lacks a tomb, fishing or swim gem");
    }

    FishingRods rods;
    FishingRods GemRods(PackSet packs) => rods ??= FishingRods.Load(packs);

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
