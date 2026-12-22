using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class ShopTests
{
    /// <summary>A product whose requirement the player does not meet says so over its cell (PopulateProduct, uishopdialog.cpp:2916-2955): guild
    /// trophies, trophy, guild championship, guild npc level and fame. The same product without the requirement shows nothing.</summary>
    [Test]
    [GameData]
    public void AProductShowsTheRequirementThePlayerDoesNotMeet()
    {
        Packs();
        ShopProduct Product(int serial) => new() { Serial = serial, ItemId = 11300001, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CP" };
        List<string> Texts(Action<ShopProduct> change, Func<int, int, string> npcName = null)
        {
            var p = Product(1);
            change(p);
            var (h, c) = Load(NewModel(), products: new[] { p, Product(2), Product(3) }, beforeLoad: h =>
            {
                var shop = (Ms2.Ui.Shop.ShopController)h.Controller;
                shop.GuildNpcName = npcName ?? ((_, _) => null);
                shop.TaggedAchieveTitle = (id, grade, _) => $"Trophy {id}-{grade}";
            });
            return ShownTexts((AsDisplayObject)h.Get(c.Dialog, "m_list"));
        }
        var tables = new GameTables(Packs(), "en");
        var plain = Texts(_ => { });
        void Shows(string what, List<string> texts, string expected)
        {
            var added = texts.Except(plain).ToList();
            Assert.That(added, Has.Some.Contains(expected), $"{what}: added {string.Join(" / ", added)}");
        }
        Shows("guild trophies", Texts(p => p.GuildTrophy = 123), "123");
        Shows("championship", Texts(p => { p.ChampionshipRank = 3; p.ChampionshipScore = 777; }), "777");
        Shows("guild npc", Texts(p => { p.GuildNpc = 6; p.GuildNpcLevel = 4; }, (kind, level) => $"Npc {kind}-{level}"), "Npc 6-4");
        Shows("fame", Texts(p => { p.Alliance = 1; p.FameGrade = 2; }), System.Text.RegularExpressions.Regex.Replace(tables.Common("s_fame_grade_2"), "<[^>]*>", ""));
        Shows("trophy", Texts(p => { p.Achieve = 23000001; p.AchieveGrade = 1; }), "Trophy 23000001-1");

        int Cells(List<string> texts) => texts.Count(t => t.Contains("100"));
        Assert.That(Cells(plain), Is.EqualTo(3), "every product has a price");
        Assert.That(Cells(Texts(p => { p.GuildNpc = 6; p.GuildNpcLevel = 4; })), Is.EqualTo(2), "a guild npc without data gives no row");
    }
}
