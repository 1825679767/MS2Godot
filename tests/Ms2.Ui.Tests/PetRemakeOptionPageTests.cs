using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pet window's remake option tab (needs MS2_DATA): TabContentsPetRemakeOption (tabcontentspetremakeoption.cpp,
/// label 0xcd1, feature 0x9a) with its card, ingredient and board parts, the open send (ChangeAttributes 6 kind 2), the card pick
/// (FUN_140b97170), the remake (FUN_140b95280 / SendRemakeRequest @0x140b95f90), the answers (vfunc_9 @0x140b94fc0), the apply
/// and keep, and its bind box (UIMessageBox::HandleStudyBindPetButton @0x1419fd830).</summary>
[DataFixture]
public class PetRemakeOptionPageTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const long PetUid = 7, PlainUid = 8, LowUid = 9;

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static PetData BattlePet(GameTables t) =>
        t.Pets.Ids.Select(t.Pets.Find)
            .FirstOrDefault(p => p.Type == 1 && t.Items.Get((int)p.GetItemId()) is { IsPetItem: true, Rank: 0 } d && d.PetId == p.Id);

    sealed class Rig
    {
        public readonly PetSystemDialogController C;
        public readonly UiModel Model;
        public readonly UiHost Host;
        public readonly PetData Row;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Notices = new();
        public readonly List<(string Text, int Kind)> Chats = new();
        public readonly List<long> Evolved = new();
        public readonly List<Item> Stored = new();
        public readonly Dictionary<long, Item> Items = new();
        public bool SendOk = true;
        public long Summon;

        public Rig()
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Model.Features.Add(0x8d);
            Model.Features.Add(PetEvolutionPage.Feature);
            Model.Features.Add(PetRemakeOptionPage.Feature);
            Row = BattlePet(Model.Tables);
            if (Row == null) Assert.Ignore("no battle pet item in this data");
            MakePet(PetUid, 3, true);
            MakePet(PlainUid, 3, false);
            MakePet(LowUid, 2, true);
            C = new PetSystemDialogController
            {
                Pet = () => Items.GetValueOrDefault(PetUid),
                Info = () => new PetIdentity("pet", 40, 0, 10, 1, 1),
                Send = p => { Sent.Add(p); return SendOk; },
                ShowBox = Boxes.Add,
                Checker = BanTextChecker.FromPacks(packs, "en"),
                TabItems = tab => tab == PetRemakeOptionPage.PetTab ? Items.Values.ToList() : new List<Item>(),
                FindItem = uid => Items.GetValueOrDefault(uid),
                TabSlotCount = _ => 48,
                SummonUid = () => Summon,
                FusionCount = () => 0,
                ServerTime = () => 1000,
                Notice = Notices.Add,
                NoticeText = Notices.Add,
                ChatLine = (text, kind) => Chats.Add((text, kind)),
                PetEvolved = Evolved.Add,
                Store = Stored.Add,
                Meso = () => 1_000_000,
            };
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        /// <summary>A battle pet of <paramref name="rarity"/>; <paramref name="options"/> gives it two group 2 specials.</summary>
        public Item MakePet(long uid, int rarity, bool options)
        {
            int id = (int)Row.GetItemId();
            var it = Item.Create(Model.Tables.Items, id, rarity);
            it.Uid = uid;
            it.Record = new EquipItem { Id = id, Uid = uid, PetLevel = 10, PetName = "pet", RemakeCount = 2 };
            if (options)
            {
                it.Record.Options.Special[2][0x18] = 10;
                it.Record.Options.Special[2][0x19] = 20;
            }
            Items[uid] = it;
            return it;
        }

        /// <summary>The remake tab selected on the bar (OnChangeTab(petRemakeOption)).</summary>
        public PetRemakeOptionPage Open()
        {
            var bar = Host.Child("m_buttonBar");
            int index = C.Tabs.ToList().FindIndex(t => t is PetRemakeOptionPage);
            Host.Set(bar, "selectedIndex", index);
            for (int i = 0; i < 5; i++) Host.Player.Tick();
            Assert.That(C.Current, Is.SameAs(C.Remake), "the bar's change called OnChangeTab(petRemakeOption)");
            Assert.That(C.Remake.Root, Is.Not.Null);
            return C.Remake;
        }

        /// <summary>Opened, the empty kind 6 answer read (state 1), the pet picked (state 2).</summary>
        public PetRemakeOptionPage Picked()
        {
            var page = Open();
            page.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null);
            page.OnSelectPetCard(page.Cards.ToList().IndexOf(PetUid));
            Sent.Clear();
            return page;
        }

        public static Func<EquipItem, EquipItem> Body(int remakeCount, int value) => held =>
        {
            var e = new EquipItem { Id = held.Id, Uid = held.Uid, PetLevel = held.PetLevel, PetName = held.PetName, RemakeCount = remakeCount };
            e.Options.Special[2][0x18] = value;
            e.Options.Special[2][0x19] = value;
            return e;
        };
    }

    static ChangeAttributesRequest Req(IOutPacket p) => (ChangeAttributesRequest)p;

    [Test, GameData]
    public void TheTabSitsBeforeCollectAndItsOpenSendsKindTwo()
    {
        var r = new Rig();
        Assert.That(r.C.Tabs.Select(t => t.Name),
            Is.EqualTo(new[] { "petInfo", "petCompose", "petEvolution", "petRemakeOption", "petCollect" }),
            "feature 0x9a: the remake tab before collect (vfunc_65)");
        var page = r.Open();
        var open = Req(r.Sent.Single());
        Assert.That((open.Mode, open.Who), Is.EqualTo(((byte)6, (byte)2)), "ChangeAttributes 6 with kind 2");
        Assert.That(page.State, Is.EqualTo(0));
        Assert.That(r.C.InputEnabled, Is.False, "the wait for the answer");
        Assert.That(page.Cards, Is.EqualTo(new[] { PetUid }), "rarity 3 and group 2 options only (CanRemakeOption(2))");
        Assert.That(r.C.Bags[PetRemakeOptionPage.CardBag].Consume, Is.False);

        page.OnSelectPetCard(0);
        Assert.That(page.UidPet, Is.EqualTo(0L), "state 0 takes no pick");
        page.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null);
        Assert.That(page.State, Is.EqualTo(1), "nothing left from before");
        Assert.That(r.C.InputEnabled, Is.True);
    }

    [Test, GameData]
    public void AnUnsentOpenGoesStraightToStateOne()
    {
        var r = new Rig { };
        r.SendOk = false;
        var page = r.Open();
        Assert.That(page.State, Is.EqualTo(1), "GMS2 drops the kind 2 open: no answer comes");
        Assert.That(r.C.InputEnabled, Is.True);
    }

    [Test, GameData]
    public void TheRemakeSendsThePetAndTheAnswersShowAndApplyTheRoll()
    {
        var r = new Rig();
        var page = r.Picked();
        Assert.That((page.State, page.UidPet), Is.EqualTo((2, PetUid)));
        Assert.That(r.C.Bags.ContainsKey(PetRemakeOptionPage.TargetBag), Is.True, "the board's target slot");

        page.OnPetRemakeOption(false);
        var remake = Req(r.Sent.Single());
        Assert.That((remake.Mode, remake.Uid, remake.Ingredient, remake.Locks?.Length ?? 0), Is.EqualTo(((byte)0, PetUid, 0L, 0)),
            "no lock and no lock item: the remake goes at once");
        Assert.That(page.State, Is.EqualTo(4));
        Assert.That(r.C.InputEnabled, Is.False);

        r.Sent.Clear();
        page.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 30));
        Assert.That(r.C.InputEnabled, Is.True);
        Assert.That(page.PetNext.Record.Options.Special[2][0x18], Is.EqualTo(30), "the new roll over a copy");
        Assert.That(page.Pet.Record.Options.Special[2][0x18], Is.EqualTo(10), "the pet keeps its roll");

        page.OnClickApply(1);
        var apply = Req(r.Sent.Single());
        Assert.That((apply.Mode, apply.Uid), Is.EqualTo(((byte)2, PetUid)), "the new roll: ChangeAttributes 2");
        Assert.That(r.Stored.Single().Record.Options.Special[2][0x18], Is.EqualTo(30));

        r.Sent.Clear();
        page.OnClickRetry();
        Assert.That(page.State, Is.EqualTo(2));
        page.OnPetRemakeOption(false);
        page.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = PetUid, HasBody = true }, Rig.Body(4, 40));
        r.Sent.Clear();
        page.OnClickApply(0);
        var keep = Req(r.Sent.Single());
        Assert.That((keep.Mode, keep.Who), Is.EqualTo(((byte)3, (byte)2)), "the old roll: ChangeAttributes 3 kind 2");
    }

    [Test, GameData]
    public void TheSummonedPetTakesTheAppliedItemAgain()
    {
        var r = new Rig { Summon = PetUid };
        var page = r.Picked();
        page.OnPetRemakeOption(false);
        page.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 30));
        page.OnPacket(new ChangeAttributesPacket(2) { ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 31));
        Assert.That(r.Evolved, Is.EqualTo(new[] { PetUid }), "PC::SetPetItem on the summoned pet");
        Assert.That(page.Pet.Record.Options.Special[2][0x18], Is.EqualTo(31));
    }

    [Test, GameData]
    public void AnAppliedRollRefreshesTheEquipmentAndMarksMyInfo()
    {
        // ApplyRemadeItem (tabcontentspetremakeoption.cpp:1216-1220): CEquipment::FUN_1411e7660 and MyInfo 0x2711's MarkDirty
        // after every applied item, summoned or not; a pick nobody holds stops before them.
        foreach (long summon in new[] { 0L, PetUid })
        {
            var r = new Rig { Summon = summon };
            int applied = 0;
            r.C.RemadeApplied = () => applied++;
            var page = r.Picked();
            page.OnPetRemakeOption(false);
            page.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 30));
            Assert.That(applied, Is.Zero, "a roll shown is not applied");
            page.OnPacket(new ChangeAttributesPacket(2) { ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 31));
            Assert.That(applied, Is.EqualTo(1), $"summoned {summon}");

            r.Items.Remove(PetUid);
            page.OnPacket(new ChangeAttributesPacket(2) { ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 32));
            Assert.That(applied, Is.EqualTo(1), "the pet is no longer held: nothing");
        }
    }

    [Test, GameData]
    public void ARollLeftFromBeforeIsShownInStateFour()
    {
        var r = new Rig();
        var page = r.Open();
        page.OnPacket(new ChangeAttributesPacket(6) { Result = 1, Uid = PetUid, ApplyUid = PetUid, HasBody = true }, Rig.Body(3, 50));
        Assert.That((page.State, page.UidPet), Is.EqualTo((4, PetUid)));
        Assert.That(page.PetNext.Record.Options.Special[2][0x18], Is.EqualTo(50));

        var gone = new Rig().Open();
        gone.OnPacket(new ChangeAttributesPacket(6) { Result = 1, Uid = 999, HasBody = true }, Rig.Body(3, 50));
        Assert.That(gone.State, Is.EqualTo(1), "the item is gone: its notice box, state 1");
    }

    [Test, GameData]
    public void TheNewRollCarriesItsTransferDataOverToThePet()
    {
        // FUN_140b988d0 (tabcontentspetremakeoption.cpp:1595): CopyTransferFrom(m_petNext) beside the remake count, so a
        // pet the roll left unbound no longer asks to bind on the next remake.
        var r = new Rig();
        var page = r.Picked();
        r.Items[PetUid].Record.Transfer.Rule = 2;
        page.OnPetRemakeOption(false);
        Func<EquipItem, EquipItem> body = held =>
        {
            var e = Rig.Body(3, 30)(held);
            e.Transfer.Rule = 0; e.Transfer.Count = 4;
            return e;
        };
        page.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = PetUid, HasBody = true }, body);
        Assert.That((page.Pet.Record.Transfer.Rule, page.Pet.Record.Transfer.Count), Is.EqualTo((0, 4)));
        Assert.That(page.Pet.Record.Transfer, Is.Not.SameAs(page.PetNext.Record.Transfer), "a copy, not the roll's block");
        Assert.That(page.Pet.Record.RemakeCount, Is.EqualTo(3));
    }

    [Test, GameData]
    public void AGonePrevOptionItemGivesItsBoxAndAChatLine()
    {
        // FUN_140b98ad0 (:1609): the box and the same text as a chat line of kind 0x14.
        var r = new Rig();
        var page = r.Open();
        page.OnPacket(new ChangeAttributesPacket(6) { Result = 2, ItemId = (int)r.Row.GetItemId() }, null);
        Assert.That(page.State, Is.EqualTo(1));
        Assert.That(r.Chats, Has.Count.EqualTo(1));
        Assert.That(r.Chats[0].Kind, Is.EqualTo(0x14));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(r.Chats[0].Text));
    }

    [Test, GameData]
    public void AnErrorAnswerGivesItsNoticeAndInputBack()
    {
        var r = new Rig();
        var page = r.Picked();
        page.OnPetRemakeOption(false);
        page.OnPacket(new ChangeAttributesPacket(5) { Flag = 1, Code = 9 }, null);
        Assert.That(r.C.InputEnabled, Is.True);
        Assert.That(r.Notices, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void AnErrorWithFlagZeroTakesTheSentRemakeBackToThePick()
    {
        var r = new Rig();
        var page = r.Picked();
        page.OnPetRemakeOption(false);
        Assert.That(page.State, Is.EqualTo(4));
        page.OnPacket(new ChangeAttributesPacket(5) { Flag = 1, Code = 9 }, null);
        Assert.That(page.State, Is.EqualTo(4), "flag 1 keeps the state (OnRemakeError)");
        page.OnPacket(new ChangeAttributesPacket(5) { Flag = 0, Code = 9 }, null);
        Assert.That(page.State, Is.EqualTo(2), "state 4 and flag 0: back to the pick (OnRemakeError)");
        page.OnPacket(new ChangeAttributesPacket(5) { Flag = 0, Code = 9 }, null);
        Assert.That(page.State, Is.EqualTo(2), "flag 0 outside state 4 changes nothing");
    }

    [Test, GameData]
    public void APetThatBindsAsksFirstAndTheYesSends()
    {
        var r = new Rig();
        r.Items[PetUid].Record.Transfer = new ItemTransfer { Rule = 8 };
        var page = r.Picked();
        page.OnPetRemakeOption(false);
        Assert.That(r.Sent, Is.Empty, "the bind box first");
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid), Is.EqualTo((0x11, PetRemakeOptionPage.BindPetTag, PetUid)));

        Func<long, Item> find = uid => r.Items.GetValueOrDefault(uid);
        var boxes = new MessageBoxController
        {
            RemakeOptionBindPet = (b, u) => PetSystemDialogController.AnswerBindPet<PetRemakeOptionPage>(r.C, find, b, u, p => p.OnPetRemakeOption(true)),
            data = box,
        };
        Assert.That(boxes.HandlePlainTag(1, PetRemakeOptionPage.BindPetTag), Is.True, "no: 1, nothing sent");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(boxes.HandlePlainTag(0, PetRemakeOptionPage.BindPetTag), Is.True);
        Assert.That(Req(r.Sent.Single()).Mode, Is.EqualTo((byte)0), "yes: FUN_140b95280(1)");
        boxes.RemakeOptionBindPet = null;
        Assert.That(boxes.HandlePlainTag(0, PetRemakeOptionPage.BindPetTag), Is.False, "no local player: 0");
        boxes.data = null;
        Assert.That(boxes.HandlePlainTag(0, PetRemakeOptionPage.BindPetTag), Is.True, "no record: 1");
    }

    static int? lockItemId { get => lockItemBySet.Value; set => lockItemBySet.Value = value; }
    static readonly PerDataSet<int?> lockItemBySet = new();

    /// <summary>The first LockItemOptionPet item of the data (string tag 0x68, a lock count above 0); 0 when there is none.</summary>
    static int LockItemId(GameTables t)
    {
        if (lockItemId is { } known) return known;
        var ids = new SortedSet<int>();
        foreach (var name in packs.List("Xml"))
        {
            var m = System.Text.RegularExpressions.Regex.Match(name, @"itemdata/(\d{3})\.xml$");
            if (m.Success) { int f = int.Parse(m.Groups[1].Value); for (int i = 0; i < 100000; i++) ids.Add(f * 100000 + i); continue; }
            m = System.Text.RegularExpressions.Regex.Match(name, @"^item/.*?(\d{8})\.xml$");
            if (m.Success) ids.Add(int.Parse(m.Groups[1].Value));
        }
        int found = 0;
        foreach (int id in ids)
            if (t.Items.Get(id) is { } d && d.FunctionName == PetRemakeOptionPage.LockFunction && ItemTags.ByName(d.StringTag) == 0x68
                && d.FunctionArgInt(0, 0) > 0) { found = id; break; }
        lockItemId = found;
        return found;
    }

    /// <summary>Every display object name under <paramref name="root"/> (for a failure message).</summary>
    static void Names(UiHost host, object root, string path, List<string> into, int depth)
    {
        if (depth > 5 || root == null) return;
        int n = Rt.ToInt32(host.Get(root, "numChildren"));
        for (int i = 0; i < n; i++)
        {
            var child = host.Invoke(root, "getChildAt", i);
            string name = Rt.ToString(host.Get(child, "name"));
            into.Add(path + "." + name);
            Names(host, child, path + "." + name, into, depth + 1);
        }
    }

    static object Find(UiHost host, object root, string name, int depth = 0)
    {
        if (depth > 5 || root == null) return null;
        int n = Rt.ToInt32(host.Get(root, "numChildren"));
        for (int i = 0; i < n; i++)
        {
            var child = host.Invoke(root, "getChildAt", i);
            if (Rt.ToString(host.Get(child, "name")) == name) return child;
            if (Find(host, child, name, depth + 1) is { } hit) return hit;
        }
        return null;
    }

    [Test, GameData]
    public void TheAnsweredBindBoxMovesTheQueueOnBeforeTheLockedAsk()
    {
        // FUN_140b95280(bUsePoint) (tabcontentspetremakeoption.cpp:986-991): with locks, the lock item and the pet's lock id, a
        // call from the answered bind box (1) runs FUN_14151f200 (the box queue's next) before the lock ask is queued; the
        // submit's call (0) does not.
        var r = new Rig();
        int lockId = LockItemId(r.Model.Tables);
        Assert.That(lockId, Is.Not.Zero, "a LockItemOptionPet item in the data");
        var lockItem = Item.Create(r.Model.Tables.Items, lockId, 1);
        lockItem.Uid = 20;
        lockItem.Count = 3;
        r.Items[20] = lockItem;
        var pets = r.Items.Values.Where(i => i.Uid != 20).ToList();
        r.C.TabItems = tab => tab == PetRemakeOptionPage.PetTab ? pets
            : tab == PetRemakeOptionPage.IngredientTab ? new List<Item> { lockItem } : new List<Item>();
        var order = new List<string>();
        r.C.NextBox = () => order.Add("next");
        r.C.ShowBox = b => order.Add("box " + b.Msg);
        var page = r.Picked();
        page.OnSelectPetIngredient(0);
        Assert.That(page.UidIngredient, Is.EqualTo(20L), "the lock item picked");
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        var board = r.Host.Child("m_petRemakeOptionBoard", r.C.Remake.Root);
        var names = new List<string>();
        Names(r.Host, board, "board", names, 0);
        var box = Find(r.Host, board, "m_lock0");
        Assert.That(box, Is.Not.Null, "m_lock0 under the board: " + string.Join(" ", names.Take(120)));
        r.Host.Set(box, "selected", true);
        Assert.That(r.Host.Invoke(board, "getLockOptionIndex") is AsArray { Items.Count: 1 }, Is.True, "row 0 locked");

        order.Clear();
        page.OnPetRemakeOption(true);
        Assert.That(order.Count, Is.EqualTo(2), string.Join(" | ", order));
        Assert.That(order[0], Is.EqualTo("next"), "the queue moves on first");
        Assert.That(order[1], Does.StartWith("box "), "then the lock ask");
        Assert.That(r.Sent, Is.Empty, "the ask waits for its yes");

        order.Clear();
        page.OnPetRemakeOption(false);
        Assert.That(order.Count, Is.EqualTo(1), string.Join(" | ", order));
        Assert.That(order[0], Does.StartWith("box "), "the submit's call: the ask alone");
    }

    [Test, GameData]
    public void LeavingDropsTheBagsAndThePick()
    {
        var r = new Rig();
        var page = r.Picked();
        r.C.Current.Leave();
        Assert.That((page.State, page.UidPet, page.UidIngredient), Is.EqualTo((0, 0L, 0L)));
        Assert.That(r.C.Bags.ContainsKey(PetRemakeOptionPage.CardBag), Is.False);
        Assert.That(r.C.Bags.ContainsKey(PetRemakeOptionPage.TargetBag), Is.False);
        Assert.That(r.C.InputEnabled, Is.True);
    }

    /// <summary>vfunc_6's OnDebug (SendChangeAttributesMode7 @0x140b95c40) and OnClickCompareEnchant (FUN_140b95db0): GM grade
    /// 0x32 and the picked pet; mode 7 kind 0, or kind 2 with the typed count (commas dropped, _wtoi, 0 meaning 100000).</summary>
    [Test, GameData]
    public void TheDebugButtonsSendTheDebugRollForAGm()
    {
        var r = new Rig();
        var page = r.Picked();
        Assert.That(r.C.OnCallback("OnDebug", Array.Empty<object>()), Is.False);
        Assert.That(r.Sent, Is.Empty, "below GM grade 0x32");
        r.C.GmGrade = () => 0x32;
        r.C.OnCallback("OnDebug", Array.Empty<object>());
        var dbg = Req(r.Sent.Single());
        Assert.That((dbg.Mode, dbg.Uid, dbg.DebugKind, dbg.DebugValue), Is.EqualTo(((byte)7, PetUid, (byte)0, 0)));
        Assert.That(page.State, Is.EqualTo(4));
        r.Sent.Clear();
        r.C.OnCallback("onClickCompareEnchant", new object[] { "1,500" });
        r.C.OnCallback("OnClickCompareEnchant", new object[] { "x" });
        Assert.That(r.Sent.Select(p => (Req(p).DebugKind, Req(p).DebugValue)), Is.EqualTo(new[] { ((byte)2, 1500), ((byte)2, 100000) }));
        r.Sent.Clear();
        r.Items.Remove(PetUid);
        r.C.OnCallback("OnDebug", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty, "the pet must be in the inventory");
    }
}
