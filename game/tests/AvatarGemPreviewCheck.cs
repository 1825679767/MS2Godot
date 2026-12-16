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
/// (StateFishing::EquipRod, statefishingdata.cpp:464-539; the row's itemCode where the rod items name no preset,
/// <see cref="HeldTool"/>), a swim gem starts its swim (StateSwim). The gem's data id must name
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
                    // the rod item, or the row's itemCode where the rod items name no preset (the GMS2 rods, HeldTool.Rod)
                    var (rodItem, rodSlot) = HeldTool.Rod(tables, rod);
                    // a held item whose model names no slot group is put in no slot (FUN_1411ec190): the worn item stays
                    bool model = rodItem != 0 && equip.WornModel(rodItem)?.Element("slots")?.Elements("slot")
                        .Any(sl => !string.IsNullOrEmpty((string)sl.Attribute("name"))) == true;
                    if (rod == null || rodItem == 0 || view.HeldRod != rodItem) fails.Add($"{at}: rod {rod?.Code} item {rodItem} held {view.HeldRod}");
                    else if (model ? view.BuiltItemIn(rodSlot) == rodItem : view.RightHandItem == wornRh) { if (model) rodsHeld++; else rodsNoModel++; }
                    else fails.Add($"{at}: rod {rod.Code} item {rodItem} (model {model}) yet {rodSlot} builds {view.BuiltItemIn(rodSlot)}");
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
        if (rodsHeld == 0) fails.Add($"no fishing rod is built in the hand ({rodsNoModel} of {counts[8]} rods without a model group)");
        if (counts.Values.Any(c => c == 0)) fails.Add("the data lacks a tomb, fishing or swim gem");
        var fishing = gems.FirstOrDefault(g => g.GemSubtype == FishingRods.GemType);
        if (fishing != null) await FishingIdleStays(fails, packs, tables, control, look, fishing);
        await Transitions(fails, packs, tables, control, look, gems);
    }

    /// <summary>StateFishing::EndOfSequence (statefishingdata.cpp:345-353) moves on only from the start (sub 0x75): once
    /// Fishing_Idle_A plays it loops on, never started again at its loop's end.</summary>
    async System.Threading.Tasks.Task FishingIdleStays(List<string> fails, PackSet packs, GameTables tables, AvatarControl control,
        CharacterLook look, ItemData gem)
    {
        var a = ItemPreviewAction.For(Item.Create(tables.Items, gem.Id, 1), tables);
        var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
        AddChild(view);
        for (int k = 0; k < 2; k++) await Frame();
        view.PlayGem(a.GemKind, a.GemItemId, a.GemDataId);
        bool Idle() => view.PlayingSequence.StartsWith("Fishing_Idle", StringComparison.OrdinalIgnoreCase);
        ulong until = Time.GetTicksMsec() + 15000;
        while (!Idle() && Time.GetTicksMsec() < until) await Frame();
        if (!Idle()) fails.Add($"gem {gem.Id}: the fishing start never gave the idle (plays {view.PlayingSequence})");
        else
        {
            var (plays, length) = view.Sequences;
            await ToSignal(GetTree().CreateTimer(length + 0.5), SceneTreeTimer.SignalName.Timeout);
            int again = view.Sequences.Plays - plays;
            GD.Print($"avatar gem preview: fishing idle ({length:0.00} s) over one loop and a half second: started again {again} times");
            if (again != 0 || !Idle()) fails.Add($"gem {gem.Id}: the fishing idle started {again} more sequences over its loop (plays {view.PlayingSequence})");
        }
        view.QueueFree();
        await Frame();
    }

    /// <summary>Each state the preview avatar enters ends the one before (the client's state change runs the old state's exit):
    /// an emotion, a ride or a glide after an instrument or a gem leaves none of their models, a gem after a ride no mount.</summary>
    async System.Threading.Tasks.Task Transitions(List<string> fails, PackSet packs, GameTables tables, AvatarControl control,
        CharacterLook look, List<ItemData> gems)
    {
        ItemPreviewAction emotion = null, ride = null, glide = null, held = null;
        foreach (int id in AvatarInstrumentModelCheck.ItemIds(packs))
        {
            if (emotion != null && ride != null && glide != null && held != null) break;
            if (tables.Items.Get(id) is not { } d || !ItemPreviewAction.IsAction(d)) continue;
            var a = ItemPreviewAction.For(d, tables);
            if (a == null) continue;
            if (a.Emotion != null) emotion ??= a;
            else if (a.RideItemId != 0) ride ??= a;
            else if (a.Glide) glide ??= a;
            else if (a.Instrument is { } r && HeldTool.Instrument(tables, a.InstrumentItemId, r.EquipItemId).Id != 0
                     && !string.IsNullOrEmpty(r.Asset) && !r.Asset.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) held ??= a;
        }
        var rodGem = gems.FirstOrDefault(g => g.GemSubtype == FishingRods.GemType);
        var tombGem = gems.FirstOrDefault(g => g.GemSubtype == TombGems.GemType);
        if (emotion == null || ride == null || glide == null || held == null || rodGem == null || tombGem == null)
        {
            fails.Add($"transitions: the data lacks an emotion {emotion != null}, ride {ride != null}, glide {glide != null}, held instrument {held != null}, rod {rodGem != null} or tomb {tombGem != null}");
            return;
        }
        var glides = Ms2.Ui.Skills.GlideDataTable.Shared(packs);
        var rodAction = ItemPreviewAction.For(Item.Create(tables.Items, rodGem.Id, 1), tables);
        var tombAction = ItemPreviewAction.For(Item.Create(tables.Items, tombGem.Id, 1), tables);
        var steps = new (string Name, Action<AvatarView> First, Action<AvatarView> Then, Func<AvatarView, string> Left)[]
        {
            ("instrument -> emotion", v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), v => v.PlayEmotion(emotion.Emotion), InstrumentLeft),
            ("instrument -> ride", v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), v => v.PreviewSkinRide(ride.RideItemId, true, ride.RideId), InstrumentLeft),
            ("instrument -> glide", v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), v => v.PreviewSkinGlide(glides.Find(glide.GlideItemId)), InstrumentLeft),
            ("rod -> ride", v => v.PlayGem(rodAction.GemKind, rodAction.GemItemId, rodAction.GemDataId), v => v.PreviewSkinRide(ride.RideItemId, true, ride.RideId), GemLeft),
            ("rod -> glide", v => v.PlayGem(rodAction.GemKind, rodAction.GemItemId, rodAction.GemDataId), v => v.PreviewSkinGlide(glides.Find(glide.GlideItemId)), GemLeft),
            ("tomb -> emotion", v => v.PlayGem(tombAction.GemKind, tombAction.GemItemId, tombAction.GemDataId), v => v.PlayEmotion(emotion.Emotion), GemLeft),
            ("ride -> rod", v => v.PreviewSkinRide(ride.RideItemId, true, ride.RideId), v => v.PlayGem(rodAction.GemKind, rodAction.GemItemId, rodAction.GemDataId), RideLeft),
            ("instrument -> rod", v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), v => v.PlayGem(rodAction.GemKind, rodAction.GemItemId, rodAction.GemDataId), InstrumentLeft),
            ("instrument -> pose", v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), v => v.SetPose(1), InstrumentLeft),
            ("emotion -> pose", v => v.PlayEmotion(emotion.Emotion), v => v.SetPose(1), EmotionLeft),
            ("glide -> pose", v => v.PreviewSkinGlide(glides.Find(glide.GlideItemId)), v => v.SetPose(1), GlideLeft),
            ("ride -> emotion", v => v.PreviewSkinRide(ride.RideItemId, true, ride.RideId), v => v.PlayEmotion(emotion.Emotion), RideLeft),
            ("ride -> instrument", v => v.PreviewSkinRide(ride.RideItemId, true, ride.RideId), v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), RideLeft),
            ("glide -> emotion", v => v.PreviewSkinGlide(glides.Find(glide.GlideItemId)), v => v.PlayEmotion(emotion.Emotion), GlideLeft),
            ("glide -> instrument", v => v.PreviewSkinGlide(glides.Find(glide.GlideItemId)), v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), GlideLeft),
            ("instrument -> tail", v => v.PlayInstrument(held.InstrumentItemId, held.Instrument, tables.CommonResource), v => v.PreviewSkinTail(AvatarSkinPreview.DefaultTail), InstrumentLeft),
            ("emotion -> tail", v => v.PlayEmotion(emotion.Emotion), v => v.PreviewSkinTail(AvatarSkinPreview.DefaultTail), EmotionLeft),
        };
        int ok = 0;
        foreach (var (name, first, then, left) in steps)
        {
            var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(64, 64), control, other: look);
            AddChild(view);
            for (int k = 0; k < 2; k++) await Frame();
            restTransform = view.CopyTransform;
            first(view);
            for (int k = 0; k < 3; k++) await Frame();
            then(view);
            for (int k = 0; k < 3; k++) await Frame();
            if (left(view) is { } kept) fails.Add($"transition {name}: {kept} stays");
            else ok++;
            view.QueueFree();
            await Frame();
        }
        GD.Print($"avatar gem preview: state transitions leaving nothing of the state before {ok}/{steps.Length}");
    }

    static string InstrumentLeft(AvatarView v) =>
        v.HeldInstrument != 0 ? $"the held instrument {v.HeldInstrument}" : v.InstrumentModelShown ? "the instrument model" : null;

    Transform3D restTransform;   // the avatar's own transform before the step's first state

    /// <summary>The mount, the rider's hide or the rider's seat transform left after a ride.</summary>
    string RideLeft(AvatarView v) =>
        v.MountModel != null ? "the mount" : !v.CopyDrawn ? "the hidden rider" :
        !v.CopyTransform.IsEqualApprox(restTransform) ? "the rider's seat transform" : null;

    static string EmotionLeft(AvatarView v) => v.EmotionActive ? "the emotion" : null;

    static string GlideLeft(AvatarView v) => v.GlideActive ? "the glide" : null;

    static string GemLeft(AvatarView v) =>
        v.HeldRod != 0 ? $"the rod {v.HeldRod}" : v.FishingChair.Chair ? "the fishing chair" : v.TombShown || !v.CopyDrawn ? "the tomb" :
        v.GemState.Kind != 0 ? $"gem state {v.GemState.Kind}" : null;

    FishingRods rods;
    FishingRods GemRods(PackSet packs) => rods ??= FishingRods.Load(packs);

    async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
