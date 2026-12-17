using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Tests for the live guide world condition providers (CGuideConditionHasMoney::vfunc_3, CItem::FUN_140528980,
/// CMeratMarketMan::GetEarliestSaleEnd, Unk_GuildSeason::FUN_1404c6160, UIChatEmoticonDialog +0x178,
/// UIPlayInstrumentDialog::GetSelectedTabIndex / HasAnyScore).
/// </summary>
public class GuideWorldLiveTests
{
    [Test]
    public void GuideBalanceReadsAllNineCurrencyTypesAndUpdatesOnTokenPacket()
    {
        var me = new MyCharacter();
        me.Apply(new ServerEnter
        {
            Meso = 100,
            Wallet = new long[] { 10, 20, 30, 40, 50, 300, 200, 400, 500, 600, 700, 800, 900, 1000 },
        });

        Assert.That(me.GuideBalance(0), Is.EqualTo(100));   // meso (DAT_143ab2898)
        Assert.That(me.GuideBalance(1), Is.EqualTo(100));   // merat (10+20+30+40)
        Assert.That(me.GuideBalance(2), Is.EqualTo(200));   // karma (DAT_143ab28b8, Wallet[6])
        Assert.That(me.GuideBalance(3), Is.EqualTo(300));   // honor (DAT_143ab28b0, Wallet[5])
        Assert.That(me.GuideBalance(4), Is.EqualTo(400));   // lu (DAT_143ab28c0, Wallet[7])
        Assert.That(me.GuideBalance(5), Is.EqualTo(500));   // DAT_143ab28c8 (Wallet[8])
        Assert.That(me.GuideBalance(6), Is.EqualTo(600));   // DAT_143ab28d0 (Wallet[9])
        Assert.That(me.GuideBalance(7), Is.EqualTo(700));   // DAT_143ab28d8 (Wallet[10])
        Assert.That(me.GuideBalance(8), Is.EqualTo(800));   // DAT_143ab28e0 (Wallet[11])
        Assert.That(me.GuideBalance(9), Is.EqualTo(0));
        Assert.That(me.GuideBalance(-1), Is.EqualTo(0));

        // OnCurrencyToken (scenestategame.cpp:7101-7112) updates token globals in place
        me.Apply(new CurrencyTokenUpdate(4, 250, 50, 0, 0));   // DAT_143ab28b8 (karma -> moneyType 2)
        me.Apply(new CurrencyTokenUpdate(3, 350, 50, 0, 0));   // DAT_143ab28b0 (honor -> moneyType 3)
        me.Apply(new CurrencyTokenUpdate(5, 450, 50, 0, 0));   // DAT_143ab28c0 (lu -> moneyType 4)
        me.Apply(new CurrencyTokenUpdate(6, 550, 50, 0, 0));   // DAT_143ab28c8 (-> moneyType 5)
        me.Apply(new CurrencyTokenUpdate(9, 650, 50, 0, 0));   // DAT_143ab28d0 (-> moneyType 6)
        me.Apply(new CurrencyTokenUpdate(10, 750, 50, 0, 0));  // DAT_143ab28d8 (-> moneyType 7)
        me.Apply(new CurrencyTokenUpdate(11, 850, 50, 0, 0));  // DAT_143ab28e0 (-> moneyType 8)

        Assert.That(me.GuideBalance(2), Is.EqualTo(250));
        Assert.That(me.GuideBalance(3), Is.EqualTo(350));
        Assert.That(me.GuideBalance(4), Is.EqualTo(450));
        Assert.That(me.GuideBalance(5), Is.EqualTo(550));
        Assert.That(me.GuideBalance(6), Is.EqualTo(650));
        Assert.That(me.GuideBalance(7), Is.EqualTo(750));
        Assert.That(me.GuideBalance(8), Is.EqualTo(850));

        // Reset on new ServerEnter (relog / session change)
        me.Apply(new ServerEnter { Meso = 0, Wallet = new long[14] });
        for (int t = 0; t <= 8; t++)
            Assert.That(me.GuideBalance(t), Is.EqualTo(0), $"moneyType {t} reset on ServerEnter");
    }

    [Test]
    public void IsValidRecordHonorsPetMaidAndScoreRules()
    {
        const long now = 1_700_000_000;
        var expired = new EquipItem { Id = 1, ExpiryTime = now - 10 };

        // Normal expired item is invalid
        Assert.That(InstrumentManager.IsValidRecord(expired, new ItemData(), now), Is.False);
        // Pet item stays valid even when expired (item.cpp:1719)
        Assert.That(InstrumentManager.IsValidRecord(expired, new ItemData { Type = 0xb }, now), Is.True);
        // Maid item stays valid even when expired (item.cpp:1721), both KMS (Type=6/Subtype=7/Param2) and GMS2 (MaidElementId)
        Assert.That(InstrumentManager.IsValidRecord(expired, new ItemData { Type = 6, Subtype = 7, Param2 = 2001 }, now), Is.True);
        Assert.That(InstrumentManager.IsValidRecord(expired, new ItemData { MaidElementId = 2001 }, now), Is.True);

        // Score item requires RemainUses >= 1 unless empty custom score (item.cpp:1724-1736)
        var fixedScore = new ItemData { Type = 0xc, CustomNote = false };
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 0 }, fixedScore, now), Is.False);
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 1 }, fixedScore, now), Is.True);

        var customScore = new ItemData { Type = 0xc, CustomNote = true };
        // Empty custom score (HasMusic && MusicWriter == "") is valid even with RemainUses == 0
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 0, HasMusic = true, MusicWriter = "", MusicState = 0 }, customScore, now), Is.True);
        // Non-empty custom score needs RemainUses >= 1 and MusicState 0 or 1
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 0, HasMusic = true, MusicWriter = "Author", MusicState = 0 }, customScore, now), Is.False);
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 1, HasMusic = true, MusicWriter = "Author", MusicState = 1 }, customScore, now), Is.True);
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 1, HasMusic = true, MusicWriter = "Author", MusicState = 2 }, customScore, now), Is.False);
        Assert.That(InstrumentManager.IsValidRecord(new EquipItem { RemainUses = 1, HasMusic = false }, customScore, now), Is.False);
    }

    [Test]
    public void MeratHeldTracksEarliestSaleEndOfOnSaleProductsAndClears()
    {
        var held = new MeratHeldProducts();
        Assert.That(held.EarliestSaleEnd, Is.EqualTo(0));

        held.Apply(new MeretMarketBrowse
        {
            Mode = 0x0b,
            Products = new List<MeratProduct>
            {
                new() { Kind = 1, Key = new MeratKey(0, 1), Ugc = new MeratUgcProduct { Uid = 1, State = 1, SaleEnd = 500 } }, // not state 2
                new() { Kind = 1, Key = new MeratKey(0, 2), Ugc = new MeratUgcProduct { Uid = 2, State = 2, SaleEnd = 900 } },
                new() { Kind = 1, Key = new MeratKey(0, 3), Ugc = new MeratUgcProduct { Uid = 3, State = 2, SaleEnd = 700 } },
            },
        });
        Assert.That(held.EarliestSaleEnd, Is.EqualTo(700));

        // Mode 0x15 (OnProductSaleStateChanged, meratmarketman.cpp:2379) moving an item into state 2 updates EarliestSaleEnd
        held.Apply(new MeretMarketBrowse
        {
            Mode = 0x15,
            Key = new MeratKey(0, 1),
            State = 2,
            Time = 600,
        });
        Assert.That(held.EarliestSaleEnd, Is.EqualTo(600));

        held.Clear();
        Assert.That(held.EarliestSaleEnd, Is.EqualTo(0));
    }

    [Test]
    public void GuildSeasonActiveCheckUsesStrictBounds()
    {
        var s = new GuildBook.GuildSeason { Begin = 100, End = 200 };
        Assert.That(s.IsActive(100), Is.False);
        Assert.That(s.IsActive(150), Is.True);
        Assert.That(s.IsActive(200), Is.False);
    }

    [Test]
    public void ChatEmoticonAndPlayInstrumentExposeGuideProperties()
    {
        var state = new ChatEmoticonState(new ChatEmoticonTable());
        var emoticon = new ChatEmoticonDialogController(state);
        Assert.That(emoticon.HasNewGroups, Is.False);
        emoticon.AddNewGroup(1);
        Assert.That(emoticon.HasNewGroups, Is.True);
        emoticon.ClearNewGroups();
        Assert.That(emoticon.HasNewGroups, Is.False);

        var inst = new PlayInstrumentDialogController();
        Assert.That(inst.SelectedTabIndex, Is.EqualTo(-1));
        Assert.That(inst.HasAnyScore, Is.False);
    }
}
