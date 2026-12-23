using System.Linq;
using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class SmartPushPortTests
{
    const string PushXml = "<ms2>" +
        "<push id='1' content='AutoFishing' actionType='additionalEffect' actionValue='70000001' requireMerat='0' imgPath='fish.png'/>" +
        "<push id='4' content='AutoPlayInstrument' actionType='additionalEffect' actionValue='70000004' requireMerat='0' imgPath='inst.png'/>" +
        "<push id='5' content='AutoMining' actionType='autoInteraction' actionValue='2' requireMerat='0' requireItem='30000100:pick,1,1' imgPath='mine.png'/>" +
        "<push id='6' content='AutoFarming' actionType='autoInteraction' actionValue='3' requireMerat='0' requireItem='30000200:,1,1' imgPath='farm.png'/>" +
        "<push id='7' content='AutoMiningBuff' actionType='autoInteraction' actionValue='2' requireMerat='0' imgPath='minebuff.png'/>" +
        "<push id='8' content='AutoGatheringBuff' actionType='autoInteraction' actionValue='1' requireMerat='0' imgPath='gatherbuff.png'/>" +
        "<push id='9' content='AutoBreedingBuff' actionType='autoInteraction' actionValue='3' requireMerat='0' imgPath='breedbuff.png'/>" +
        "<push id='10' content='AutoFarmingBuff' actionType='autoInteraction' actionValue='4' requireMerat='0' imgPath='farmbuff.png'/>" +
        "</ms2>";

    const string PackageXml = "<ms2>" +
        "<package content='AutoFishing' id='0' duration='30' merat='100' meso='0'/>" +
        "<package content='AutoFishing' id='1' duration='60' merat='0' meso='50000'/>" +
        "<package content='AutoPlayInstrument' id='0' duration='90' merat='200' meso='0'/>" +
        "</ms2>";

    sealed class FakeStrip : ISmartPushStrip
    {
        public bool Ready => true;
        public readonly List<int> Added = new();
        public readonly List<int> Removed = new();
        public bool AddPush(SmartPushView v) { Added.Add(v.Id); return true; }
        public bool RemovePush(int id) { Removed.Add(id); return true; }
    }

    static SmartPushTable MakeTable() =>
        new(XDocument.Parse(PushXml), _ => true, XDocument.Parse(PackageXml));

    [Test]
    public void SmartPushTable_ParsesPackagesAndFormatsDuration()
    {
        var t = MakeTable();
        Assert.That(t.GetPackageCount("AutoFishing"), Is.EqualTo(2));
        Assert.That(t.GetPackageMerat("AutoFishing", 0), Is.EqualTo(100));
        Assert.That(t.GetPackageDurationMs("AutoFishing", 0), Is.EqualTo(30 * 60 * 1000));
        Assert.That(t.GetPackage("AutoFishing", 1)?.Meso, Is.EqualTo(50000));

        string Fmt(int id, object[] a) => id switch { 0x97f => $"{a[0]}h{a[1]}m", 0x97d => $"{a[0]}h", 0x97c => $"{a[0]}m", _ => "" };
        Assert.That(t.GetPackageDurationText("AutoFishing", 0, Fmt), Is.EqualTo("30m"));
        Assert.That(t.GetPackageDurationText("AutoFishing", 1, Fmt), Is.EqualTo("1h"));
        Assert.That(t.GetPackageDurationText("AutoPlayInstrument", 0, Fmt), Is.EqualTo("1h30m"));

        Assert.That(SmartPushTable.IsFirstUseRedMerat(1, true), Is.True);
        Assert.That(SmartPushTable.IsFirstUseRedMerat(4, true), Is.True);
        Assert.That(SmartPushTable.IsFirstUseRedMerat(5, true), Is.False);
        Assert.That(SmartPushTable.IsFirstUseRedMerat(1, false), Is.False);
    }

    [Test]
    public void AutoInteraction_DetectsNearbyGatheringAndFunctionCubeAndShowsConfirmBox()
    {
        var t = MakeTable();
        var boxes = new List<MessageBoxData>();
        var systemNotices = new List<string>();
        var started = new List<(int PushId, int Count, int RecipeId)>();
        var notices = new SmartPushNotices(t, k => k, (_, _) => "") { ShowBox = boxes.Add };

        int nearbyGather = 0, nearbyCube = 0, itemCount = 3, maxGather = 5;
        var field = new SmartPushField
        {
            HasPlayer = () => true,
            FindNearbyGatheringRecipe = kind => kind == 2 ? nearbyGather : 0,
            FindNearbyFunctionCubeRecipe = kind => kind == 3 ? nearbyCube : 0,
            RecipeName = r => $"Ore{r}",
            RecipeMaxGatherCount = _ => maxGather,
            CountInventoryItem = (_, _) => itemCount,
            ItemName = id => $"Item{id}",
            ShowSystemNotice = systemNotices.Add,
            StartAutoInteraction = (id, count, recipe) => started.Add((id, count, recipe)),
            CreateRequireItem = (id, count) =>
            {
                var item = Ms2.Ui.Items.Item.Create(new Ms2.Ui.Items.ItemData { Id = (int)id, Rank = 1, SlotMax = 99 }, 1);
                item.Count = (uint)count;
                return (item, $"Item{id}", _ => 0xffffffu);
            },
        };

        var strip = new FakeStrip();
        var mgr = new SmartPushManager(t, notices, k => k switch
        {
            "s_mastery_automining_msgbox_msg" => "Mine {0}",
            "s_mastery_automining_msgbox_buff" => "Use {0} for {1}",
            "s_mastery_autointeraction_lack_item" => "Lack {0}",
            "s_mastery_autointeraction_none_available_count" => "NoCount",
            _ => k,
        }, field) { Strip = strip };

        mgr.Update(100);
        Assert.That(strip.Added, Is.Empty);

        nearbyGather = 401;
        nearbyCube = 502;
        mgr.Update(200);
        Assert.That(strip.Added, Is.EquivalentTo(new[] { 5, 6, 7, 9 }));

        // Click AutoMining -> 0x26 box with SetItemEntry(count=1, max=min(3,5)=3, price=-1, unitCount=1)
        mgr.OnPushClicked(5);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0x26));
        Assert.That(boxes[0].ItemEntry, Is.Not.Null);
        Assert.That(boxes[0].ItemEntry.Item.ItemId, Is.EqualTo(30000100));
        Assert.That(boxes[0].ItemEntry.Count, Is.EqualTo(1));
        Assert.That(boxes[0].ItemEntry.Max, Is.EqualTo(3));
        Assert.That(boxes[0].ItemEntry.Price, Is.EqualTo(-1));
        Assert.That(boxes[0].ItemEntry.UnitCount, Is.EqualTo(1));
        Assert.That(boxes[0].Values.ContainsKey("maxCount"), Is.False);
        Assert.That(boxes[0].Values.ContainsKey("requireItemId"), Is.False);
        Assert.That(boxes[0].Values.ContainsKey("requireItemCount"), Is.False);
        boxes[0].ClickedTag = "2";
        boxes[0].Callback(0, boxes[0]);
        Assert.That(started, Is.EqualTo(new[] { (5, 2, 401) }));

        // Lack item shows notice and no box
        itemCount = 0;
        mgr.OnPushClicked(5);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(systemNotices, Has.Some.EqualTo("Lack Item30000100"));

        // Zero available count shows notice
        itemCount = 3;
        notices.GatherCounts[401] = 5;
        mgr.OnPushClicked(5);
        Assert.That(systemNotices, Has.Some.EqualTo("NoCount"));
    }

    [Test]
    public void AutoFishingAndInstrument_RenewOnBuffDropAndConfirmWith0x24Box()
    {
        var t = MakeTable();
        var boxes = new List<MessageBoxData>();
        var sent = new List<(int Id, int Pkg, bool AutoRenew)>();
        var sysNotices = new List<string>();
        int lackMerat = 0;
        var savedPackages = new List<(string, int)>();
        var notices = new SmartPushNotices(t, k => k, (_, _) => "")
        {
            ShowBox = boxes.Add,
            SendAnswer = (id, pkg, auto) => sent.Add((id, pkg, auto)),
        };

        bool fishBuff = true, canPay = true;
        int fishCount = 2;
        int instState = 2;
        uint instCount = 1;
        bool shopOpen = false;
        int shopOpened = 0, shopClosed = 0;

        var field = new SmartPushField
        {
            HasPlayer = () => true,
            FishingAllowed = () => true,
            EventBuff = type => type == 1 && fishBuff,
            Instrument = () => instState,
            GetAutoFishingCount = () => fishCount,
            SetAutoFishingCount = n => fishCount = n,
            GetAutoInstrumentCount = () => instCount,
            SetAutoInstrumentCount = n => instCount = n,
            IsSystemShopOpen = () => shopOpen,
            OpenSystemShopMode5 = () => { shopOpen = true; shopOpened++; },
            CloseSystemShop = () => { shopOpen = false; shopClosed++; },
            CanPayMerat = (_, _) => canPay,
            CanPayMeso = _ => canPay,
            ShowLackMerat = () => lackMerat++,
            SaveAutoFishingPackage = n => savedPackages.Add(("fishing", n)),
            SaveAutoInstrumentPackage = n => savedPackages.Add(("instrument", n)),
            ShowSystemNotice = sysNotices.Add,
            FormatCommon = (id, a) => id switch { 0x97c => $"{a[0]}m", 0x97d => $"{a[0]}h", 0x97f => $"{a[0]}h{a[1]}m", 0xc66 => $"FishMax:{a[0]}", 0xc68 => "Extend", _ => "" },
            BuffTooltipDesc = (id, lv) => $"Tip:{id}:{lv}",
        };

        var mgr = new SmartPushManager(t, notices, k => k switch
        {
            "s_msg_autofishing_extend_complete" => "fish+{0}",
            "s_msg_auto_play_instrument_extend_complete" => "inst+{0}",
            "s_msg_auto_play_instrument_end" => "inst_end",
            _ => k,
        }, field) { Strip = new FakeStrip() };

        // Click AutoFishing -> 0x24 box with 2 packages and SetBuff populated
        mgr.OnPushClicked(1);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(0x24));
        Assert.That(boxes[0].BuffId, Is.EqualTo(70000001));
        Assert.That(boxes[0].BuffLevel, Is.EqualTo(1));
        Assert.That(boxes[0].BuffDesc, Is.EqualTo("Tip:70000001:1"));
        Assert.That(boxes[0].BuffExtra, Is.EqualTo("FishMax:10"));
        Assert.That(boxes[0].Values["packageCount"], Is.EqualTo(2));

        // Malformed / out-of-range ClickedTag sends nothing
        boxes[0].ClickedTag = "";
        boxes[0].Callback(0, boxes[0]);
        boxes[0].ClickedTag = "2";
        boxes[0].Callback(0, boxes[0]);
        boxes[0].ClickedTag = "true,0";
        boxes[0].Callback(0, boxes[0]);
        boxes[0].ClickedTag = "true,99";
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent, Is.Empty);

        Assert.That(savedPackages, Is.Empty);

        // Flash 0x24 ClickedTag "<bool>,<1-based index>": "true,2" selects package index 1 (meso 50000)
        // and arms auto-renewal even when Check0Selected stays false
        boxes[0].Check0Selected = false;
        boxes[0].ClickedTag = "true,2";
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent, Is.EqualTo(new[] { (1, 1, false) }));
        Assert.That(savedPackages, Is.EqualTo(new[] { ("fishing", 1) }), "the package's index goes to the character's options (smartpush.cpp:595)");
        Assert.That(fishCount, Is.EqualTo(10));

        // "false,1" selects package index 0 (merat 100) and disarms auto-renewal
        boxes[0].Check0Selected = true;
        boxes[0].ClickedTag = "false,1";
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent, Is.EqualTo(new[] { (1, 1, false), (1, 0, false) }));
        Assert.That(fishCount, Is.EqualTo(0));

        // Prime WasActive = true for both fishing and instrument
        fishCount = 2;
        mgr.Update(100);
        Assert.That(mgr.Get(1).WasActive, Is.True);
        Assert.That(mgr.Get(4).WasActive, Is.True);

        // Both buffs drop -> vfunc_2 auto-renews both with autoRenew = true
        fishBuff = false;
        instState = 1;
        mgr.Update(200);
        Assert.That(fishCount, Is.EqualTo(1));
        Assert.That(instCount, Is.EqualTo(0u));
        Assert.That(sent, Has.Member((1, 0, true)));
        Assert.That(sent, Has.Member((4, 0, true)));
        Assert.That(sysNotices, Has.Member("fish+30m"));
        Assert.That(sysNotices, Has.Member("inst+1h30m"));

        // Insufficient merat zeroes count and calls ShowLackMerat
        fishBuff = true;
        mgr.Update(300);
        fishBuff = false;
        canPay = false;
        mgr.Update(400);
        Assert.That(fishCount, Is.EqualTo(0));
        Assert.That(lackMerat, Is.EqualTo(1));

        // Instrument idle with count 0 closes open system shop
        shopOpen = true;
        mgr.Update(500);
        Assert.That(shopClosed, Is.EqualTo(1));
        Assert.That(sysNotices, Has.Member("inst_end"));
    }

    [Test]
    public void BuffItemPush_ShowsLackBoxOrType1ConfirmAndUsesItem()
    {
        var t = MakeTable();
        var boxes = new List<MessageBoxData>();
        var simpleBoxes = new List<string>();
        var used = new List<int>();
        var notices = new SmartPushNotices(t, k => k, (_, _) => "") { ShowBox = boxes.Add };

        int bestItem = 0;
        var queriedAbilities = new List<int>();
        var field = new SmartPushField
        {
            HasPlayer = () => true,
            FindBestBuffItemId = ability => { queriedAbilities.Add(ability); return bestItem; },
            ItemName = id => $"Buff{id}",
            ShowSimpleBox = simpleBoxes.Add,
            UseBuffItem = used.Add,
        };
        var mgr = new SmartPushManager(t, notices, k => k switch
        {
            "s_mastery_autointeraction_lack_buff_item" => "NoBuff:{0}",
            "s_mastery_autointeraction_buff_use" => "Use:{0}",
            "s_mastery_autominingbuff_button" => "MineBuff",
            "s_mastery_autogatheringbuff_button" => "GatherBuff",
            "s_mastery_autobreedingbuff_button" => "BreedBuff",
            "s_mastery_autofarmingbuff_button" => "FarmBuff",
            _ => k,
        }, field);

        // Verify all 4 *Buff classes pass client m_nAbility (0x43, 0x47, 0x44, 0x48), not ActionValue (1..4)
        mgr.OnPushClicked(7);  // AutoMiningBuff -> 0x43
        mgr.OnPushClicked(8);  // AutoGatheringBuff -> 0x47
        mgr.OnPushClicked(9);  // AutoBreedingBuff -> 0x44
        mgr.OnPushClicked(10); // AutoFarmingBuff -> 0x48
        Assert.That(queriedAbilities, Is.EqualTo(new[] { 0x43, 0x47, 0x44, 0x48 }));
        Assert.That(simpleBoxes[0], Is.EqualTo("NoBuff:MineBuff"));

        bestItem = 20000999;
        mgr.OnPushClicked(7);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Type, Is.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo("Use:Buff20000999"));
        boxes[0].Callback(0, boxes[0]);
        Assert.That(used, Is.EqualTo(new[] { 20000999 }));

        // the yes searches the bag again (smartpush.cpp:1407, :1448): the item found then is used, none when it is gone
        bestItem = 20000998;
        boxes[0].Callback(0, boxes[0]);
        Assert.That(used, Is.EqualTo(new[] { 20000999, 20000998 }));
        bestItem = 0;
        boxes[0].Callback(0, boxes[0]);
        Assert.That(used, Has.Count.EqualTo(2));
        Assert.That(queriedAbilities.Skip(4), Is.All.EqualTo(0x43), "always the push's own ability");
    }

    [Test]
    public void MoneyPath_FailsClosedOnNullWalletAndNeverFallsThroughOnEmptyPackagesOrNullProbes()
    {
        // Empty package table + null probes: AutoFishing, AutoPlayInstrument, AutoMining, AutoMiningBuff must send nothing
        var noPkgTable = new SmartPushTable(XDocument.Parse(PushXml), _ => true);
        var boxes = new List<MessageBoxData>();
        var sent = new List<(int Id, int Pkg, bool AutoRenew)>();
        var notices = new SmartPushNotices(noPkgTable, k => k, (_, _) => "")
        {
            ShowBox = boxes.Add,
            SendAnswer = (id, pkg, auto) => sent.Add((id, pkg, auto)),
        };
        var mgrNoPkg = new SmartPushManager(noPkgTable, notices, k => k, new SmartPushField { HasPlayer = () => true });
        mgrNoPkg.OnPushClicked(1); // AutoFishing with 0 packages
        mgrNoPkg.OnPushClicked(4); // AutoPlayInstrument with 0 packages
        mgrNoPkg.OnPushClicked(5); // AutoMining with null nearby probes
        mgrNoPkg.OnPushClicked(7); // AutoMiningBuff with null buff probe
        Assert.That(boxes, Is.Empty);
        Assert.That(sent, Is.Empty);

        // Null CanPayMerat / CanPayMeso fails closed on both click confirm and vfunc_2 auto-renewal
        var pkgTable = MakeTable();
        int lackMerat = 0, lackMeso = 0, fishCount = 2;
        bool fishBuff = true;
        var notices2 = new SmartPushNotices(pkgTable, k => k, (_, _) => "")
        {
            ShowBox = boxes.Add,
            SendAnswer = (id, pkg, auto) => sent.Add((id, pkg, auto)),
        };
        var fieldNullWallet = new SmartPushField
        {
            HasPlayer = () => true,
            FishingAllowed = () => true,
            EventBuff = t => t == 1 && fishBuff,
            GetAutoFishingCount = () => fishCount,
            SetAutoFishingCount = n => fishCount = n,
            ShowLackMerat = () => lackMerat++,
            ShowLackMeso = () => lackMeso++,
            FormatCommon = (_, _) => "",
        };
        var mgrNull = new SmartPushManager(pkgTable, notices2, k => k, fieldNullWallet) { Strip = new FakeStrip() };
        mgrNull.OnPushClicked(1);
        Assert.That(boxes, Has.Count.EqualTo(1));
        boxes[0].ClickedTag = "true,1"; // merat package (index 0)
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent, Is.Empty);
        Assert.That(lackMerat, Is.EqualTo(1));
        Assert.That(fishCount, Is.EqualTo(0));

        boxes[0].ClickedTag = "true,2"; // meso package (index 1)
        boxes[0].Callback(0, boxes[0]);
        Assert.That(sent, Is.Empty);
        Assert.That(lackMeso, Is.EqualTo(1));

        // vfunc_2 auto-renewal with null wallet also refuses and zeroes count
        fishCount = 2;
        mgrNull.SelectPackage("AutoFishing", 0);
        mgrNull.Update(100);
        fishBuff = false;
        mgrNull.Update(200);
        Assert.That(sent, Is.Empty);
        Assert.That(lackMerat, Is.EqualTo(2));
        Assert.That(fishCount, Is.EqualTo(0));

        // CanPayMeratBalance / CanPayMesoBalance check red merat first, then CurrencyWallet.Merat, and fail closed without player
        var player = new PlayerState { Mesos = 50000, RedMerat = 100 };
        player.MeratWallet[0] = 40;
        player.MeratWallet[2] = 20; // total wallet merat = 60
        Assert.That(SmartPushManager.CanPayMeratBalance(player, false, true, 50, true), Is.False);
        Assert.That(SmartPushManager.CanPayMeratBalance(player, true, true, 100, true), Is.True, "red merat covers 100 when firstUseRedMerat + feature on");
        Assert.That(SmartPushManager.CanPayMeratBalance(player, true, false, 100, true), Is.False, "RedMerat feature off ignores red merat");
        Assert.That(SmartPushManager.CanPayMeratBalance(player, true, true, 100, false), Is.False, "firstUseRedMerat false ignores red merat");
        Assert.That(SmartPushManager.CanPayMeratBalance(player, true, false, 60, false), Is.True, "wallet sum covers 60");
        Assert.That(SmartPushManager.CanPayMeratBalance(player, true, false, 61, false), Is.False);
        Assert.That(SmartPushManager.CanPayMesoBalance(player, false, 50000), Is.False);
        Assert.That(SmartPushManager.CanPayMesoBalance(player, true, 50000), Is.True);
        Assert.That(SmartPushManager.CanPayMesoBalance(player, true, 50001), Is.False);
    }

    [Test, GameData]
    public void GameTables_LoadsAutoActionPricePackagesOnGameData()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        Assert.That(tables.SmartPush.GetPackageCount("AutoFishing"), Is.GreaterThan(0));
        Assert.That(tables.SmartPush.GetPackageCount("AutoPlayInstrument"), Is.GreaterThan(0));
    }
}
