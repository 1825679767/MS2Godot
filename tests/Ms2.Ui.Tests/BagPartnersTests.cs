using System;
using System.Linq;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[TestFixture]
public class BagPartnersTests
{
    // take a drag, but no item of the bag beside them: the bag and the character window themselves, the quick slots, the skills,
    // two with an item list of their own, the cards', the system shop, which only hands out, and another
    // player's pet, which is only shown
    static readonly Type[] Others =
    {
        typeof(InventoryController), typeof(MyInfoController), typeof(MainPlayerInfoController), typeof(SkillBookTreeController),
        typeof(ItemEnchantDialogController), typeof(ItemRemakeOptionDialogController), typeof(LapenshardSystemController),
        typeof(SystemShopController), typeof(OtherPetSystemDialogController),
    };

    /// <summary>A new window that takes a dragged item is put on one list or the other: beside it the phone's bag gives way, or not.</summary>
    [Test]
    public void EveryWindowThatTakesADragIsAPartnerOfTheBagOrNamedAsNone()
    {
        var owners = typeof(UiController).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(UiController)) && typeof(IDragSlotOwner).IsAssignableFrom(t)).ToList();
        Assert.That(owners, Has.Count.GreaterThan(20));
        Assert.That(owners.Where(t => BagPartners.Has(t) == Others.Contains(t)).Select(t => t.Name), Is.Empty);
        Assert.That(Others.Except(owners).Select(t => t.Name), Is.Empty);
    }

    [Test]
    public void TheShopIsAPartnerOfTheBagAndNoWindowIsNone()
    {
        // these take an item by its button or its menu, not by a drag
        foreach (var t in new[] { typeof(ShopController), typeof(BlackMarketDialogController), typeof(PlayInstrumentDialogController) })
            Assert.That(BagPartners.Has(t), Is.True, t.Name);
        Assert.That(BagPartners.Has(null), Is.False);
    }
}
