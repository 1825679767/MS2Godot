using System;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>
/// The field's hooks of <see cref="FishingModels"/> for a PC body, the own one or another: resolves the fishing rod row
/// (<see cref="FishingRods.FindForGem"/>) and its held item/slot (<see cref="HeldTool.Rod"/>), reads the PC's worn
/// fishing gem (slot 8, <see cref="World.NpcEmoticons.WornGemId"/>), and triggers body redress on held-rod changes
/// (StateFishing::EquipRod @0x140ddb740 / vfunc_5 @0x140dda770, statefishingdata.cpp:464-492).
/// </summary>
static class FieldFishingModels
{
    static readonly PackCache<FishingRods> rodTables = new();

    static FishingRods Rods(PackSet packs) => rodTables.GetValue(packs, FishingRods.Load);

    /// <summary>Resolves <paramref name="rodId"/> (a rod item id or fishing gem data id) to its held item, slot, chair nif
    /// and chair effect; null when <c>table/fishingrod.xml</c> has no matching row.</summary>
    public static FishingModelRow? Row(PackSet packs, int rodId)
    {
        if (packs == null || rodId <= 0) return null;
        var rod = Rods(packs).FindForGem(rodId);
        if (rod == null) return null;
        var (held, slot) = HeldTool.Rod(HeldTool.Tables(packs), rod);
        return new FishingModelRow(held, slot, rod.Chair, rod.ChairEffect);
    }

    /// <summary>Wires <paramref name="m"/> for a field PC.</summary>
    public static void Wire(FishingModels m, Func<int> objectId, Action heldChanged)
    {
        m.Lookup = rodId => Row(PackSet.Shared(Settings.DataDir), rodId);
        m.FishingGemId = () => World.NpcEmoticons.Live?.WornGemId(objectId(), FishingRods.GemType) ?? 0;
        m.HeldChanged = heldChanged;
    }
}
