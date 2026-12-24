using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2Godot.Tests;

public partial class ItemTooltipLookCheck
{
    /// <summary>The tooltips of the market's products ("product_" samples): a purchase limit, a missing trophy, the worn item beside
    /// it, a player's design, blueprint and score, a limited set.</summary>
    void MakeMarketSamples()
    {
        var t = model.Tables;
        const long Day = 86400, Now = 1700000000;
        bool Worn(ItemData d) => d.Id >= 11300000 && d.IsEquipItem && !d.HasSkinType && d.DoNotPreview == 0;
        int hat = First(Worn), other = First(d => Worn(d)
            && t.ItemModels.Get(d.ItemPreset)?.FirstSlotType == t.ItemModels.Get(t.Items.Get(hat).ItemPreset)?.FirstSlotType, 1);
        int plain = First(d => d.Type == 2 && d.IconPath.Length != 0), design = First(d => d.HasCubeTextureMesh), plan = First(d => d.IsUgcType);
        var slot = (EquipSlot)(t.ItemModels.Get(t.Items.Get(hat).ItemPreset)?.FirstSlotType ?? 0);
        var (player, require, reached) = (model.LocalPlayer, model.RequireAchieveText, model.AchieveTime);
        model.RequireAchieveText = (_, _) => "Trophy";
        model.AchieveTime = (_, _) => (Now, Now);

        MeratProduct Premium(int item, Action<MeratPremiumProduct> set = null)
        {
            var m = new MeratPremiumProduct { Id = 1, Type = 1, ItemId = item, Grade = (byte)Math.Max(1, t.Items.Get(item)?.Rank ?? 1), JobFlags = 0xfff, Price = 100, SalePrice = 100 };
            set?.Invoke(m);
            return new MeratProduct { Kind = 0, Key = new MeratKey(1, 0), Premium = m };
        }
        MeratProduct Design(int item, string text, string tags, Action<MeratUgcProduct> set = null)
        {
            var u = new MeratUgcProduct { Uid = 7, ItemId = item, User = new MeratUgcUser(0, 1, 2, "", "Maker"), SellerName = "Maker", Description = text, Title = tags, SalesCount = 12, Price = 1200, SaleEnd = Now + 7 * Day };
            set?.Invoke(u);
            return new MeratProduct { Kind = 1, Key = new MeratKey(0, 7), Ugc = u };
        }
        void Show(string name, MeratProduct p, bool alone = false)
        {
            var tip = p == null ? null : MeratProductTooltip.Of(model, p, k => k, alone);
            Add("product_" + name, tip == null ? null : new Dictionary<string, object>(tip));
        }
        static void Limit(MeratPremiumProduct m, byte scope, byte reset) => (m.BuyLimit, m.BuyLimitReset, m.BuyLimitMax) = (scope, reset, 3);

        Show("plain", Premium(plain));
        Show("limit_account", Premium(plain, m => Limit(m, 1, 0)));
        Show("limit_day", Premium(plain, m => Limit(m, 2, 1)));
        model.AchieveTime = null;
        Show("trophy", Premium(hat, m => (m.AchievementId, m.AchievementRank) = (1, 1)));
        model.AchieveTime = (_, _) => (Now, Now);
        model.LocalPlayer = () => new PcInfo { Name = "Solo", Equips = new List<EquipItem> { new() { Id = other, Uid = 70, Rarity = 1, Slot = slot } } };
        Show("beside_worn", Premium(hat, m => Limit(m, 1, 2)));
        Show("own_shop", Premium(hat), alone: true);
        model.LocalPlayer = player;
        Show("design", design == 0 ? null : Design(design, "A text about the design", "one,two,three"));
        Show("design_long", design == 0 ? null : Design(design, string.Join(" ", Enumerable.Repeat("A text about the design", 8)), string.Join(",", Enumerable.Repeat("tag", 12))));
        Show("design_bare", design == 0 ? null : Design(design, "", "", u => u.SaleEnd = 0));
        Show("blueprint", plan == 0 ? null : Design(plan, "A house", "house", u =>
        {
            u.Look = new UgcLook { Uid = 9, Author = "Maker", CreationTime = Now, ItemName = "House", Url = "blueprint/ms2/01/900/900.png" };
            u.Blueprint = new MeratBlueprint(9, 6, 6, 4, Now, 0, 1, 2, "Maker");
        }));
        Show("score", t.Items.Get(model.MusicScoreItemId) == null ? null : Design(0, "A song", "song", u =>
        {
            u.CategoryId = 401;
            u.Music = new MeratMusicNote(5, 61000, 3, "Writer", "Song", "", 0, 77, 0, "");
        }));
        var set = Premium(plain, m => (m.Type, m.Name) = (3, "Set"));
        foreach (int id in new[] { plain, hat, other })
            set.Premium.LimitProducts.Add(new MeratPremiumProduct { Id = id, ItemId = id, Grade = 1, Quantity = 2 });
        Show("limited_set", set);
        (model.RequireAchieveText, model.AchieveTime) = (require, reached);
    }
}
