using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Tests;

public partial class ItemTooltipLookCheck
{
    /// <summary>Real items whose tooltip has a line only some kinds of item have ("line_" samples): boxes and what is in them,
    /// housing and billboard requirements, trade limits, a merge stone's options, a score, a maid at work, a blueprint.</summary>
    void MakeLineSamples()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var enabled = model.FeatureEnabledByName;
        model.FeatureEnabledByName = f => Ms2.Ui.LobbyFeatures.IsEnabled(packs, f);
        var t = model.Tables;

        Dictionary<string, object> Tip(Item item, int flags = 0x80)
        {
            var tip = new ItemTooltip(model, flags) { Localize = k => k, Owner = (2, "Solo"), OwnerWearsUid = _ => false };
            return item != null && tip.Fill(item) ? new Dictionary<string, object>(tip.Data) : null;
        }
        Item Made(int id) => id == 0 ? null : Item.Create(t.Items, id, Math.Max(1, t.Items.Get(id).Rank));
        Item Held(EquipItem r) => r.Id == 0 ? null : InventoryController.ToItem(r, t.Items);
        EquipItem Record(int id) => new() { Id = id, Uid = 70, Rarity = 3, Amount = 1 };
        bool Guide(ItemData d) => t.ItemDescription(d.Id, "guideDescription").Length != 0;

        // some of these have no name in the language
        int Any(Func<ItemData, bool> pick) => First(pick) is > 0 and int named ? named : t.Items.Ids().Order().FirstOrDefault(i => t.Items.Get(i) is { } d && pick(d));

        model.QuestSource = () => Ms2.Quest.QuestTable.Load(packs, new[] { "en" }, Ms2.Ui.LobbyFeatures.LocaleOf(packs), f => Ms2.Ui.LobbyFeatures.IsEnabled(packs, f));

        Add("line_gacha", Tip(Made(First(d => d.Type == 0x1a && Guide(d)))));
        Add("line_box", Tip(Made(First(d => d.Type == 0x19 && Guide(d) && d.HasPeriod))));
        Add("line_furniture", Tip(Made(First(d => d.IsInstallItem && Guide(d) && t.Housing?.Get(d.Id) is { InteriorLevel: > 1, MoneyType: 1 }))));
        model.SpammerMinLevels = () => (20, 5);
        Add("line_billboard", Tip(Made(First(d => d.FunctionName == "InstallBillBoard"))));

        var outfit = Record(First(d => d.IsEquipItem && d.HasSkinType));
        (outfit.Transfer.Rule, outfit.Transfer.HasBinding, outfit.Transfer.BindingId, outfit.Transfer.BindingName) = (8, true, 8, "Keeper");
        Add("line_bound_outfit", Tip(Held(outfit)));
        var pet = Record(First(d => d.IsPetItem));
        pet.Transfer.Rule = 0;
        Add("line_pet", Tip(Held(pet)));
        var gemmed = Record(First(d => d.IsEquipItem && !d.HasSkinType && d.ShopSell));
        gemmed.Transfer.Rule = 0;
        gemmed.Socket.MaxSlot = 1;
        gemmed.Socket.Gems.Add(new SocketGem { GemId = First(d => d.IsGemstone) });
        Add("line_gemmed", Tip(Held(gemmed)));

        Add("line_merge_stone", Tip(Made(Any(d => d.Subtype == 2 && t.MergeOptions.Find(null, d) != null) is > 0 and int stone ? stone
            : Any(d => ItemMergeOptionTable.IsGms2Stone(d) && t.MergeOptions.Find(null, d) != null))));
        var score = Record(First(d => d.IsScoreItem && d.CustomNote));
        score.HasMusic = true;
        Add("line_score", Tip(Held(score)));

        int maidItem = First(d => d.MaidId > 0 && t.MaidSpecialty(d.MaidId) != null && t.MaidInfo(d.MaidId) != null);
        if (maidItem != 0)
        {
            var book = new MaidBook();
            model.Maids = () => book;
            book.Apply(new UserMaidPacket.Add(new MaidRecord(0, 0, 70, 0, 0, 0, maidItem, t.Items.Get(maidItem).MaidId, 1, 0, 1, 0, 0, Array.Empty<int>(), new MaidProfile(Name: "Rose"))));
            int recipe = t.MaidRecipeIds.FirstOrDefault(i => t.MaidRecipe(i) is { } r && t.ItemName(r.ProductItemId).Length != 0);
            if (recipe != 0) book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, 70, recipe, 0, 3660, 0)));
            Add("line_maid", Tip(Held(Record(maidItem))));
        }
        else Add("line_maid", null);
        model.UgcBlueprintImage = _ => null;       // the picture is still on its way
        var plan = Record(First(d => d.IsUgcType));
        (plan.HasUgc, plan.Ugc) = (true, new UgcLook { Uid = 9, Url = "blueprint/ms2/01/900/900.png" });
        Add("line_blueprint", Tip(Held(plan)));
        if (Made(First(d => d.IsEquipItem && !d.HasPeriod)) is { } sold)
        {
            sold.ShopLife = new ShopItemLife(1, 7 * 1440, 0);
            Add("line_shop_life", Tip(sold, 4));
        }
        Add("line_vip", Tip(Made(First(d => d.Vip || d.Wedding))));
        Add("line_quest_book", Tip(Made(Any(d => d.FunctionName == "QuestStart"))));
        // the trade lines and the main stat, whose rules differ between the two clients: no trade left, a trade counted, the same item as a preview of its id
        Item Rank4(int id) => id == 0 ? null : Item.Create(t.Items, id, 4);
        int One(int id, Func<ItemData, bool> pick) => t.Items.Get(id) is { } d && t.ItemName(id).Length != 0 && pick(d) ? id : First(pick);
        Add("line_trade_none", Tip(Rank4(One(11860113, d => d.IsEquipItem && ItemTradeRules.RuleOf(d, 4) is 8 or 0x18))));
        int counted = One(11800075, d => d.IsEquipItem && ItemTradeRules.IsTradeCounted(d));
        Add("line_trade_count", Tip(Rank4(counted)));
        var wearing = First(d => d.IsEquipItem && d.Gms2 is { TradableCount: > 0, TradableCountDeduction: > 0 });
        foreach (bool preview in new[] { false, true })
        {
            if (Rank4(wearing != 0 ? wearing : counted) is not { } held) continue;
            held.MadeFromId = preview;
            Add(preview ? "line_trade_preview" : "line_trade_held", Tip(held));
        }
        Add("line_main_stat", Tip(Rank4(First(d => d.IsEquipItem && d.EquipSubtype is 0x12 or 0x13 && d.ConstantId != 0 && d.Gms2 is not { RepresentOption: 0x19 or Gms2ItemRules.NoStat }))));
        model.FeatureEnabledByName = enabled;
    }
}
