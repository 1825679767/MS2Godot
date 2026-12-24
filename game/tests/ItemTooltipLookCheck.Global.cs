using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Tests;

/// <summary>Items of the GMS2 data as a server sends them: options in several groups, with values and with rates.</summary>
public partial class ItemTooltipLookCheck
{
    EquipItem GlobalRecord(int id, int rarity, params (int Group, int Stat, int Special, int Value, float Rate)[] options)
    {
        var r = new EquipItem { Id = id, Uid = id, Rarity = rarity, Amount = 1, Options = ItemOptions.ForGms2() };
        foreach (var (group, stat, special, value, rate) in options)
        {
            (stat != -1 ? r.Options.Stat : r.Options.Special)[group][stat != -1 ? stat : special] = value;
            (stat != -1 ? r.Options.StatRate : r.Options.SpecialRate)[group][stat != -1 ? stat : special] = rate;
        }
        return r;
    }

    Dictionary<string, object> OfRecord(EquipItem r, int flags = 0x80) =>
        new ItemTooltip(model, flags) { Localize = k => k } is var t && InventoryController.ToItem(r, model.Tables.Items) is { } item && t.Fill(item) ? new(t.Data) : null;

    void MakeGlobalSamples()
    {
        const int hp = 4, minAttack = 0x1b, maxAttack = 0x1c, piercing = 0x1f, bossDamage = 12, totalDamage = 7, chaosAttack = 147;
        var items = model.Tables.Items;
        if (items.Get(15000001) is not { IsGms2File: true }) return;
        int accessory = First(d => d.EquipSubtype == 12 && d.LevelLimit >= 50 && d.RandomId != 0), badge = First(d => d.Type == 7), title = First(d => d.IconPath.Length != 0 && d.FunctionName == "TitleScroll");
        EquipItem Weapon(int bonus, float boss) => GlobalRecord(15000001, 4, (0, minAttack, 0, 210, 0), (0, maxAttack, 0, 250, 0), (0, hp, 0, 12, 0),
            (1, minAttack, 0, 14, 0), (1, maxAttack, 0, 14, 0), (1, -1, bossDamage, 0, boss), (2, 0, 0, bonus, 0), (2, -1, totalDamage, 0, 0.03f));
        var weapon = Weapon(16, 0.054f);
        weapon.Options.Special[4][chaosAttack] = 0; weapon.Options.SpecialRate[4][chaosAttack] = 0.075f; weapon.Options.MergeId = 37030001;
        Add("global_weapon", OfRecord(weapon));
        Add("global_accessory", OfRecord(GlobalRecord(accessory, 4, (0, hp, 0, 40, 0), (1, piercing, 0, 0, 0.021f), (2, -1, bossDamage, 0, 0.031f), (2, piercing, 0, 0, 0.012f))));
        var pet = GlobalRecord(60000001, 4, (0, hp, 0, 1000, 0), (0, -1, bossDamage, 0, 0.02f), (2, piercing, 0, 0, 0.018f), (2, 0xd, 0, 5, 0), (2, -1, totalDamage, 0, 0.011f));
        pet.PetLevel = 11;
        Add("global_pet", OfRecord(pet));
        Add("global_badge", OfRecord(GlobalRecord(badge != 0 ? badge : title, 4, (1, -1, bossDamage, 0, 0.015f), (3, hp, 0, 100, 0))));
        var pair = new ItemTooltip(model, 0x80) { Localize = k => k };
        var worn = Weapon(8, 0.02f); worn.Uid = 5; worn.Slot = EquipSlot.RH;
        pair.OwnerEquipment = WornEquipment.Of(new PcInfo { Equips = new[] { worn } }, items);
        Add("global_pair", pair.FillCompare(InventoryController.ToItem(weapon, items), InventoryController.ToItem(worn, items)) ? pair.Data : null);
    }
}
