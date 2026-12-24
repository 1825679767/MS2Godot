using Ms2.Quest;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The own player's PC bang, VIP and wedding states (<see cref="ItemUse"/>) reach every inventory path that reads them in the
/// client: the equip request (GetItemRequirementError through FUN_140a65e30, inventory.cpp:1594-1599, :1646-1647), the use
/// request (RequestUseItem, inventory.cpp:1213) and the bag's bank button (UpdateButtonState, uiinventorydialog.cpp:1146).
/// </summary>
public partial class InventoryTests
{
    static readonly PerDataSet<List<ItemData>> allItemsBySet = new();

    /// <summary>The first item of the data set with a PC bang, a VIP and a wedding limit (each with no other of the three).</summary>
    static (ItemData Bang, ItemData Vip, ItemData Wedding) StateItems(UiModel model)
    {
        var all = allItemsBySet.Value ??= ItemSweep.All(Packs(), model.Tables.Items);
        ItemData First(Func<ItemData, bool> f) => all.FirstOrDefault(f);
        var r = (First(d => d.PCBang && !d.Vip && !d.Wedding), First(d => d.Vip && !d.PCBang && !d.Wedding), First(d => d.Wedding && !d.PCBang && !d.Vip));
        TestContext.WriteLine($"PC bang item {r.Item1?.Id}, VIP item {r.Item2?.Id}, wedding item {r.Item3?.Id}");
        return r;
    }

    static ItemUse StateUse(Func<bool> bang, Func<bool> vip, Func<bool> wedding) => new()
    {
        Player = new PlayerState { Level = 99 }, ServerTime = () => 1000, PcBang = bang, Vip = vip, Wedding = wedding,
    };

    [Test]
    [GameData]
    public void TheEquipRequestRefusesAPcBangVipOrWeddingItemWithoutItsState()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (bang, vip, wedding) = StateItems(model);
        Assert.That(bang, Is.Not.Null, "the data has a PC bang item");
        var items = new List<EquipItem> { new() { Id = bang.Id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 } };
        if (vip != null) items.Add(new() { Id = vip.Id, Uid = 2, InventorySlot = 1, Amount = 1, Rarity = 1 });
        if (wedding != null) items.Add(new() { Id = wedding.Id, Uid = 3, InventorySlot = 2, Amount = 1, Rarity = 1 });
        var book = new ItemBook { TabOf = _ => 1, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, items.ToArray()));
        var view = new InventoryView(book) { ServerTime = () => 1000 };
        var sent = new List<long>(); view.RequestEquip = (u, _, _) => sent.Add(u);
        var boxes = new List<MessageBoxData>();
        bool inBang = false, isVip = false, inWedding = false;
        var use = StateUse(() => inBang, () => isVip, () => inWedding);
        var eq = new InventoryEquip { Model = () => model, View = () => view, PlayerItemUse = () => use, ShowBox = boxes.Add };
        var t = model.Tables;
        Item Bag(long uid) => InventoryController.ToItem(view.FindByUid(uid), t.Items);
        string bangText = t.Common(InventoryController.PcBangBoxId), vipText = t.Common(InventoryController.VipKey);
        Assert.That(bangText, Is.Not.Empty, "box 226 has a text");

        Assert.That((eq.RequestEquipItem(Bag(1), 0, 0), sent.Count, boxes.LastOrDefault()?.Msg), Is.EqualTo((0, 0, bangText)),
            "no PC bang: error 6, box 226, nothing sent");
        inBang = true;
        int before = boxes.Count;
        eq.RequestEquipItem(Bag(1), 0, 0);
        Assert.That(boxes.Skip(before).Select(b => b.Msg), Has.None.EqualTo(bangText), "in a PC bang: no PC bang box");
        if (vip != null)
        {
            Assert.That((eq.RequestEquipItem(Bag(2), 0, 0), sent.Contains(2), boxes.Last().Msg), Is.EqualTo((0, false, vipText)),
                "no VIP: error 7, the VIP box, nothing sent");
            isVip = true;
            before = boxes.Count;
            eq.RequestEquipItem(Bag(2), 0, 0);
            Assert.That(boxes.Skip(before).Select(b => b.Msg), Has.None.EqualTo(vipText), "VIP: no VIP box");
        }
        if (wedding != null)
        {
            Assert.That((eq.RequestEquipItem(Bag(3), 0, 0), sent.Contains(3), boxes.Last().Msg), Is.EqualTo((0, false, vipText)),
                "no wedding in progress: error 7, the VIP box (FUN_140a65e30 has one box for 7), nothing sent");
            inWedding = true;
            before = boxes.Count;
            eq.RequestEquipItem(Bag(3), 0, 0);
            Assert.That(boxes.Skip(before).Select(b => b.Msg), Has.None.EqualTo(vipText), "a wedding in progress: no VIP box");
        }
    }

    [Test]
    [GameData]
    public void TheUseRequestRefusesAPcBangVipOrWeddingItemWithoutItsState()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (bang, vip, wedding) = StateItems(model);
        Assert.That(bang, Is.Not.Null, "the data has a PC bang item");
        var items = new List<EquipItem> { Bag(bang.Id, 1, 0, 1) };
        if (vip != null) items.Add(Bag(vip.Id, 2, 1, 1));
        if (wedding != null) items.Add(Bag(wedding.Id, 3, 2, 1));
        var book = new ItemBook { TabOf = _ => 2, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, items.ToArray()));
        var (_, c, _) = Load(model, book);
        var boxes = new List<string>(); c.ShowBox = b => boxes.Add(b.Msg);
        var used = new List<long>(); c.View.RequestUse = (u, _) => used.Add(u);
        bool inBang = false, isVip = false, inWedding = false;
        var use = StateUse(() => inBang, () => isVip, () => inWedding);
        c.PlayerItemUse = () => use;
        var t = model.Tables;
        string bangText = t.Common(InventoryController.PcBangBoxId), vipText = t.Common(InventoryController.VipKey);

        Assert.That((c.RequestUseItem(c.FindItem(1), ""), used.Count, boxes.LastOrDefault()), Is.EqualTo((false, 0, bangText)),
            "no PC bang: box 226, nothing sent");
        inBang = true;
        Assert.That((c.RequestUseItem(c.FindItem(1), ""), used.Last()), Is.EqualTo((true, 1L)), "in a PC bang: sent");
        if (vip != null)
        {
            Assert.That((c.RequestUseItem(c.FindItem(2), ""), used.Contains(2), boxes.Last()), Is.EqualTo((false, false, vipText)), "no VIP");
            isVip = true;
            Assert.That((c.RequestUseItem(c.FindItem(2), ""), used.Last()), Is.EqualTo((true, 2L)), "VIP: sent");
        }
        if (wedding != null)
        {
            Assert.That((c.RequestUseItem(c.FindItem(3), ""), used.Contains(3), boxes.Last()), Is.EqualTo((false, false, vipText)), "no wedding");
            inWedding = true;
            Assert.That((c.RequestUseItem(c.FindItem(3), ""), used.Last()), Is.EqualTo((true, 3L)), "a wedding in progress: sent");
        }
    }

    [Test]
    [GameData]
    public void TheBankButtonFollowsThePcBangAndVipStates()
    {
        Packs();
        bool Enabled(UiHost h, string n) => Rt.ToBoolean(h.Get(h.Child(n), "enabled"));
        var model = NewModel();
        model.Player.Level = 1;
        var (h, c, _) = Load(model);
        Assert.That(h.Child("m_openBank"), Is.Not.Null, "the bag movie has the bank button");
        bool inBang = false, isVip = false;
        c.PlayerItemUse = () => StateUse(() => inBang, () => isVip, () => false);
        c.UpdateButtonState();
        Assert.That(Enabled(h, "m_openBank"), Is.False, "neither state: bOpenBank 0");
        inBang = true;
        c.UpdateButtonState();
        Assert.That(Enabled(h, "m_openBank"), Is.True, "PC bang: bOpenBank 1 (uiinventorydialog.cpp:1146)");
        inBang = false; isVip = true;
        c.UpdateButtonState();
        Assert.That(Enabled(h, "m_openBank"), Is.True, "VIP: bOpenBank 1");
        c.PlayerItemUse = null;
        c.UpdateButtonState();
        Assert.That(Enabled(h, "m_openBank"), Is.False, "no states (offline): 0");
    }

    [Test]
    [GameData]
    public void RequestUseItemEnforcesGenderJobLevelAndUsableChecksWithoutSending()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var all = allItemsBySet.Value ??= ItemSweep.All(Packs(), model.Tables.Items);
        var genderItem = all.FirstOrDefault(d => !d.PCBang && !d.Vip && !d.Wedding && !d.IsGenderAllowed(0) && d.IsGenderAllowed(1));
        var jobEquipItem = all.FirstOrDefault(d => !d.PCBang && !d.Vip && !d.Wedding && d.Type == 1 && d.IsGenderAllowed(0) && !d.IsJobAllowed(10));
        var jobOtherItem = all.FirstOrDefault(d => !d.PCBang && !d.Vip && !d.Wedding && d.Type != 1 && d.IsGenderAllowed(0) && !d.IsJobAllowed(10));
        var levelItem = all.FirstOrDefault(d => !d.PCBang && !d.Vip && !d.Wedding && d.IsGenderAllowed(0) && d.IsJobAllowed(10) && d.LevelLimit > 10);
        var customScoreItem = all.FirstOrDefault(d => !d.PCBang && !d.Vip && !d.Wedding && d.IsScoreItem && d.CustomNote && d.IsGenderAllowed(0) && d.IsJobAllowed(10) && d.LevelLimit <= 10);
        Assert.That(genderItem, Is.Not.Null, "data has a female-only item");
        Assert.That(jobEquipItem, Is.Not.Null, "data has a job-restricted equip item");
        Assert.That(levelItem, Is.Not.Null, "data has a level-gated item");

        var items = new List<EquipItem>
        {
            Bag(genderItem.Id, 10, 0, 1),
            Bag(jobEquipItem.Id, 11, 1, 1),
            Bag(levelItem.Id, 12, 2, 1),
        };
        if (jobOtherItem != null) items.Add(Bag(jobOtherItem.Id, 13, 3, 1));
        if (customScoreItem != null)
        {
            var zeroUses = Bag(customScoreItem.Id, 14, 4, 1);
            zeroUses.HasMusic = true; zeroUses.MusicWriter = "bard"; zeroUses.MusicState = 0; zeroUses.RemainUses = 0;
            items.Add(zeroUses);
            var badState = Bag(customScoreItem.Id, 15, 5, 1);
            badState.HasMusic = true; badState.MusicWriter = "bard"; badState.MusicState = 2; badState.RemainUses = 5;
            items.Add(badState);
            var okEmpty = Bag(customScoreItem.Id, 16, 6, 1);
            okEmpty.HasMusic = true; okEmpty.MusicWriter = ""; okEmpty.MusicState = 0; okEmpty.RemainUses = 0;
            items.Add(okEmpty);
        }

        var book = new ItemBook { TabOf = _ => 2, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, items.ToArray()));
        var (_, c, _) = Load(model, book);
        var boxes = new List<string>(); c.ShowBox = b => boxes.Add(b.Msg);
        var sounds = new List<string>(); c.WarningSound += sounds.Add;
        var itemSounds = new List<long>(); c.ItemSound += it => itemSounds.Add(it.Uid);
        var sent = new List<(long Uid, string Arg)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var me = new PcInfo { Gender = 0, JobGroup = 10, Level = 5 };
        c.Wearer = () => me;
        var t = model.Tables;

        // Gender mismatch: error 2 -> warningGender + box 45, nothing sent, no material sound
        Assert.That(c.RequestUseItem(c.FindItem(10), ""), Is.False, "wrong gender refused");
        Assert.That((sent.Count, itemSounds.Count, sounds.LastOrDefault(), boxes.LastOrDefault()),
            Is.EqualTo((0, 0, InventoryController.GenderWarningSound, t.Common(InventoryController.GenderKey))));

        // Job mismatch (equip type 1): error 3 -> warningClass + box 232 (EquipJobKey), nothing sent
        Assert.That(c.RequestUseItem(c.FindItem(11), ""), Is.False, "wrong job equip refused");
        Assert.That((sent.Count, itemSounds.Count, sounds.LastOrDefault(), boxes.LastOrDefault()),
            Is.EqualTo((0, 0, InventoryController.ClassWarningSound, t.Common(InventoryController.EquipJobKey))));

        // Job mismatch (non-equip): error 3 -> warningClass + box 233 (DisabledJobKey), nothing sent
        if (jobOtherItem != null)
        {
            Assert.That(c.RequestUseItem(c.FindItem(13), ""), Is.False, "wrong job non-equip refused");
            Assert.That((sent.Count, itemSounds.Count, sounds.LastOrDefault(), boxes.LastOrDefault()),
                Is.EqualTo((0, 0, InventoryController.ClassWarningSound, t.Common(InventoryController.DisabledJobKey))));
        }

        // Level too low: error 1 -> warningLevel + box 224 (LowLevelKey), nothing sent
        Assert.That(c.RequestUseItem(c.FindItem(12), ""), Is.False, "low level refused");
        Assert.That((sent.Count, itemSounds.Count, sounds.LastOrDefault(), boxes.LastOrDefault()),
            Is.EqualTo((0, 0, InventoryController.LevelWarningSound, t.Common(InventoryController.LowLevelKey))));

        // Score item CItem::FUN_140528980 (error 10): silent refusal (no box, no sound, nothing sent)
        if (customScoreItem != null)
        {
            int boxesBefore = boxes.Count, soundsBefore = sounds.Count;
            Assert.That(c.RequestUseItem(c.FindItem(14), ""), Is.False, "non-empty custom score with 0 uses refused");
            Assert.That(c.RequestUseItem(c.FindItem(15), ""), Is.False, "custom score with state 2 refused");
            Assert.That((sent.Count, boxes.Count, sounds.Count), Is.EqualTo((0, boxesBefore, soundsBefore)),
                "error 10 sends nothing and shows no box or warning sound");
            Assert.That(c.RequestUseItem(c.FindItem(16), ""), Is.True, "empty custom score with state 0 allowed");
            Assert.That(sent.Last(), Is.EqualTo((16L, "")));
        }

        // Once player meets level, level item sends exact (uid, arg) and plays material sound
        me.Level = (ushort)Math.Max(levelItem.LevelLimit, 1);
        Assert.That(c.RequestUseItem(c.FindItem(12), "arg1"), Is.True, "eligible level allowed");
        Assert.That((sent.Last(), itemSounds.Last()), Is.EqualTo(((12L, "arg1"), 12L)));

        // Null MusicWriter on a synthetic custom score record must not throw NullReferenceException.
        if (customScoreItem != null)
        {
            var synthetic = Item.Create(t.Items, customScoreItem.Id, 1);
            synthetic.Record = new EquipItem { Id = customScoreItem.Id, HasMusic = true, MusicWriter = null, RemainUses = 0, MusicState = 0 };
            Assert.That(ItemUse.IsUsable(synthetic, false), Is.True, "null MusicWriter counts as empty custom score");
        }
    }

    /// <summary>The Mushking Royale items without a window of their own: the medal items (SurvivalSkin) and the blockade (DefenseGuard)
    /// go out as the plain use with an empty argument, as the global client sends them (@0x140702190).</summary>
    [Test]
    [GameData]
    public void SurvivalMedalAndBlockadeItemsSendThePlainUse()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = new[] { 20900001, 20910001, 20920001, 20000985 }
            .Where(i => model.Tables.Items.Get(i)?.FunctionName is "SurvivalSkin" or "DefenseGuard").ToList();
        if (ids.Count == 0) Assert.Ignore("the data has none of the items");
        var book = new ItemBook { TabOf = _ => 2, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, ids.Select((id, i) => Bag(id, i + 1, (short)i, 1)).ToArray()));
        var (_, c, _) = Load(model, book);
        var used = new List<(long, string)>();
        c.View.RequestUse = (u, arg) => used.Add((u, arg));
        for (int i = 0; i < ids.Count; i++) c.UseItem(c.FindItem(i + 1), true);
        Assert.That(used, Is.EqualTo(ids.Select((_, i) => ((long)(i + 1), ""))));
    }

    /// <summary>UIInventoryDialog::OnClickOpenBank (@0x14199a910, uiinventorydialog.cpp:1262-1288) for the movie's button and the native bag's
    /// (the same callback): an open bank is closed, the cooltime gives a notice, else the call; one of the three each press.</summary>
    [Test]
    [GameData]
    public void TheBankButtonClosesTheBankOrSaysTheTimeLeftOrCalls()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (_, c, _) = Load(model);
        var done = new List<string>();
        bool open = false;
        long now = 1010;
        var cool = new HomeCooldowns();
        cool.SetBank(1000);
        c.NoticeText += t => done.Add("notice " + t);
        c.Button += n => done.Add("button " + n);
        void Press() => Assert.That(c.OnCallback("onClickOpenBank", Array.Empty<object>()), Is.False, "the client returns 0");
        Press();
        Assert.That(done, Is.Empty, "no session: nothing");
        c.Bank = new BagBankCalls
        {
            StoreOpen = () => open, CloseStore = () => done.Add("close"), Call = () => done.Add("call"),
            SecondsLeft = () => cool.InventoryBankRefusalSeconds(now),
        };
        Press();
        string left = ClientFormat.Format(model.Tables.Common("s_inventory_err_open_bank_remain_time"), 20);
        Assert.That(left, Does.Contain("20"));
        Assert.That(done, Is.EqualTo(new[] { "notice " + left }));
        done.Clear(); now = 1030;
        Press();
        Assert.That(done, Is.EqualTo(new[] { "call" }), "the cooltime is over");
        done.Clear(); now = 1010; open = true;
        Press();
        Assert.That(done, Is.EqualTo(new[] { "close" }), "an open bank is closed, also within the cooltime");
        done.Clear(); model.HasLocalPlayer = false;
        Press();
        Assert.That(done, Is.Empty, "no local player");
    }
}
