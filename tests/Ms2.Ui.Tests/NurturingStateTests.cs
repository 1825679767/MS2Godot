using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// StateNurturing (PC state 0x40, statenurturing.cpp:162-420), NurturingCubeAction (actionkeyobject.cpp:2685-2755),
/// and CNurturingCubeObject near notice / 0x0D ShowErrorNotice (functioncubeobject.cpp:1847-2208).
/// </summary>
public class NurturingStateTests
{
    static ObjectData NestObj(string tag = "NurturingQuestTag")
    {
        var obj = new ObjectData
        {
            Cube = new ObjectData.FunctionCube
            {
                Enabled = true,
                ControlType = 0xd,
                Nurture = new ObjectData.Nurturing { QuestTag = tag },
            },
        };
        obj.Cube.Nurture.RequiredGrowth[1] = 300;
        obj.Cube.Nurture.RequiredGrowth[2] = 500;
        obj.Cube.Nurture.RequiredGrowth[3] = 1000;
        obj.Cube.Nurture.PluralNpcIds[1] = 29000101;
        obj.Cube.Nurture.PluralNpcIds[2] = 29000102;
        return obj;
    }

    static FunctionCubes.Cube PlaceNest(FunctionCubes cubes, int cellKey, Vector3 pos, ushort level = 1, ushort maxLevel = 2, long growth = 0)
    {
        var c = cubes.Place(cellKey, 3, NestObj(), 50400341, 100L, pos);
        cubes.Apply(new FunctionCubeState(c.Id, 0, false, new FunctionCubeNurture(0, growth, level, maxLevel, 0, 0)));
        return c;
    }

    [Test]
    public void AnimationsCastLabelsAndActionCaptionsMatchClientTables()
    {
        // statenurturing.cpp:314-340
        Assert.That(NurturingState.ActionAnimation(NurturingState.SubGift), Is.EqualTo("Functobj_Gift_A01"));
        Assert.That(NurturingState.ActionAnimation(NurturingState.SubEat), Is.EqualTo("Functobj_Feed_A01"));
        Assert.That(NurturingState.ActionAnimation(NurturingState.SubPlay), Is.EqualTo("Functobj_Play_A01"));
        Assert.That(NurturingState.ActionAnimation(0), Is.EqualTo("Object_React_C"));

        Assert.That(NurturingState.CastLabelKey(NurturingState.SubGift), Is.EqualTo("s_action_nurturing_gifting"));
        Assert.That(NurturingState.CastLabelKey(NurturingState.SubEat), Is.EqualTo("s_action_nurturing_eating"));
        Assert.That(NurturingState.CastLabelKey(NurturingState.SubPlay), Is.EqualTo("s_action_nurturing_playing"));

        // actionkeyobject.cpp:2731-2744
        Assert.That(NurturingState.ActionCaptionKey(giftReady: true, ownHome: true), Is.EqualTo("s_action_nurturing_gift"));
        Assert.That(NurturingState.ActionCaptionKey(giftReady: false, ownHome: true), Is.EqualTo("s_action_nurturing_eat"));
        Assert.That(NurturingState.ActionCaptionKey(giftReady: false, ownHome: false), Is.EqualTo("s_action_nurturing_play"));
    }

    static (string Key, int NpcId)? KeyNpc(FunctionCubes.NurtureNotice? n) => n is { } v ? (v.Key, v.NpcId) : null;

    [Test]
    public void NearFlagArmsAndShowsErrorNoticeOncePerApproach()
    {
        var cubes = new FunctionCubes();
        var nest = PlaceNest(cubes, 10, new Vector3(100, 100, 0));

        // Out of range: m_bNear = 0, m_bNotice = 0 -> 0x0D error produces no notice
        cubes.TickNests(new Vector3(600, 100, 0), 300f);
        Assert.That((nest.Nurture.Near, nest.Nurture.Notice), Is.EqualTo((false, false)));
        Assert.That(cubes.NurtureError(nest.Id, 1), Is.Null);

        // Approach within range: m_bNear = 1, m_bNotice = 1 -> 0x0D error fires once and disarms
        cubes.TickNests(new Vector3(150, 100, 0), 300f);
        Assert.That((nest.Nurture.Near, nest.Nurture.Notice), Is.EqualTo((true, true)));
        Assert.That(KeyNpc(cubes.NurtureError(nest.Id, 1)), Is.EqualTo(("s_error_nurturing_invalid_item", 0)));
        Assert.That(nest.Nurture.Notice, Is.False);
        Assert.That(cubes.NurtureError(nest.Id, 2), Is.Null, "ShowNoticeOnce suppresses repeat while still near");

        // Leave and re-approach: re-arms m_bNotice for error 2, 3, 4
        cubes.TickNests(new Vector3(600, 100, 0), 300f);
        cubes.TickNests(new Vector3(150, 100, 0), 300f);
        Assert.That(KeyNpc(cubes.NurtureError(nest.Id, 2)), Is.EqualTo(("s_error_nurturing_eat_maxcount", 29000101)));
        cubes.TickNests(new Vector3(600, 100, 0), 300f);
        cubes.TickNests(new Vector3(150, 100, 0), 300f);
        Assert.That(KeyNpc(cubes.NurtureError(nest.Id, 3)), Is.EqualTo(("s_error_nurturing_play_maxcount", 29000101)));
        cubes.TickNests(new Vector3(600, 100, 0), 300f);
        cubes.TickNests(new Vector3(150, 100, 0), 300f);
        Assert.That(KeyNpc(cubes.NurtureError(nest.Id, 4)), Is.EqualTo(("s_error_nurturing_invalid_play", 29000101)));
    }

    [Test]
    public void EnterCollectsUsableCubesOnSameLayerAndCompletesWithMode5()
    {
        var cubes = new FunctionCubes();
        var near = PlaceNest(cubes, 1, new Vector3(120, 0, 0), level: 1, maxLevel: 2, growth: 100);
        var far = PlaceNest(cubes, 2, new Vector3(240, 0, 0), level: 1, maxLevel: 2, growth: 100);
        var wrongLayer = PlaceNest(cubes, 3, new Vector3(110, 0, 160), level: 1, maxLevel: 2, growth: 100);
        var outOfRange = PlaceNest(cubes, 4, new Vector3(500, 0, 0), level: 1, maxLevel: 2, growth: 100);

        var st = new NurturingState();
        st.Enter(NurturingState.SubEat, new Vector3(100, 0, 0), 300f, cubes, _ => true, out var target, out var mode4);
        Assert.That(st.Active, Is.True);
        Assert.That(target, Is.SameAs(near), "nearest usable cube on the same Z layer is the target");
        Assert.That(mode4, Is.EquivalentTo(new[] { near.Id, far.Id }));
        Assert.That(mode4, Does.Not.Contain(wrongLayer.Id));
        Assert.That(mode4, Does.Not.Contain(outOfRange.Id));

        // Before OnCastingFinished, TryComplete returns false
        Assert.That(st.TryComplete(_ => true, out _), Is.False);

        // OnCastingFinished -> TryComplete filters still-usable cubes for mode 5
        st.OnCastingFinished();
        Assert.That(st.TryComplete(c => c == near, out var mode5), Is.True);
        Assert.That(mode5, Is.EqualTo(new[] { near.Id }));

        // Exit returns target and resets cleanly
        var exited = st.Exit();
        Assert.That(exited, Is.SameAs(near));
        Assert.That((st.Active, st.Sub, st.CastFinished, st.TargetCube, st.ActiveCubes.Count),
            Is.EqualTo((false, 0, false, (FunctionCubes.Cube)null, 0)));
    }

    /// <summary>GMS2 StateNurturing::vfunc_3 (@0x14059b490): the nests are collected again when the cast ends, so the ones in
    /// reach then are sent, not those of the start.</summary>
    [Test]
    public void AGms2CastEndCollectsTheNestsAgain()
    {
        var cubes = new FunctionCubes();
        var left = PlaceNest(cubes, 1, new Vector3(0, 0, 0), level: 1, maxLevel: 2, growth: 100);
        var right = PlaceNest(cubes, 2, new Vector3(500, 0, 0), level: 1, maxLevel: 2, growth: 100);
        var used = PlaceNest(cubes, 3, new Vector3(550, 0, 0), level: 1, maxLevel: 2, growth: 100);
        var st = new NurturingState();
        st.Enter(NurturingState.SubEat, new Vector3(0, 0, 0), 300f, cubes, _ => true, out _, out var atStart);
        Assert.That(atStart, Is.EqualTo(new[] { left.Id }));
        Assert.That(st.TryCompleteGms2(new Vector3(500, 0, 0), 300f, cubes, _ => true, out _), Is.False, "the cast still runs");
        st.OnCastingFinished();
        Assert.That(st.TryCompleteGms2(new Vector3(500, 0, 0), 300f, cubes, c => c != used, out var ids), Is.True);
        Assert.That(ids, Is.EqualTo(new[] { right.Id }));
    }

    /// <summary>The GMS2 cast end (@0x14059b490) reads its own constant, not the one of the key and the cast's start.</summary>
    [Test]
    public void AGms2CastEndHasItsOwnReach()
    {
        static ClientConstants Of(params (string Key, string Value)[] rows)
        {
            var d = new Dictionary<string, string>();
            foreach (var (k, v) in rows) d[k] = v;
            return new ClientConstants(d);
        }
        Assert.That(NurturingState.Gms2CastEndDistance(Of(("MasteryObjectInteractionDistance", "200"), ("NurturingInteractionDistance", "120"))), Is.EqualTo(120f));
        Assert.That(NurturingState.Gms2CastEndDistance(Of(("MasteryObjectInteractionDistance", "200"))), Is.EqualTo(150f), "the client's own number without a row");
        Assert.That(NurturingState.Gms2CastEndDistance(null), Is.EqualTo(150f));
    }

    [Test]
    public void ActionSubAndCanUseFollowGiftEatPlayPriority()
    {
        var cubes = new FunctionCubes();
        var giftNest = PlaceNest(cubes, 1, Vector3.Zero, level: 2, maxLevel: 2, growth: 1000);
        var growNest = PlaceNest(cubes, 2, Vector3.Zero, level: 1, maxLevel: 2, growth: 100);

        Assert.That(FunctionCubes.NurturingActionSub(giftNest, ownHome: true), Is.EqualTo(NurturingState.SubGift));
        Assert.That(FunctionCubes.NurturingActionSub(growNest, ownHome: true), Is.EqualTo(NurturingState.SubEat));
        Assert.That(FunctionCubes.NurturingActionSub(growNest, ownHome: false), Is.EqualTo(NurturingState.SubPlay));

        // Visiting home: refused with error 4 if already played this cube
        cubes.TickNests(Vector3.Zero, 300f);
        bool ok = FunctionCubes.CanUseNurturing(growNest, "NurturingQuestTag", true, ownHome: false, hasFeedItem: false,
            eatenToday: 0, eatMax: 6, playedThisCube: true, playedToday: 0, playMax: 2, out var notice);
        Assert.That(ok, Is.False);
        Assert.That(KeyNpc(notice), Is.EqualTo(("s_error_nurturing_invalid_play", 29000101)));

        // ActionKeyPoll places Nurturing (3) ahead of Interact (4)
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: false, talk: false, lift: false, billBoard: false, nurturing: true),
            Is.EqualTo(ActionKeyTarget.Nurturing));
    }

    [Test]
    public void PerFrameUpdateAllocatesZeroBytes()
    {
        var cubes = new FunctionCubes();
        var nest = PlaceNest(cubes, 1, new Vector3(100, 0, 0));
        var st = new NurturingState();
        var p = new Vector3(120, 0, 0);
        st.Enter(NurturingState.SubEat, p, 300f, cubes, null, out _, out _);

        // Warm up
        cubes.TickNests(p, 300f);
        st.TryComplete(null, out _);

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                cubes.TickNests(p, 300f);
                st.TryComplete(null, out _);
            }
        });
        Assert.That(bytes, Is.Zero, "per-frame nurturing near check and state tick must not allocate");
    }
}

[DataFixture]
public class NurturingFeedItemTests
{
    static FunctionCubes.Cube PlaceNest(FunctionCubes cubes, int cellKey, Vector3 pos)
    {
        var obj = new ObjectData
        {
            Cube = new ObjectData.FunctionCube
            {
                Enabled = true,
                ControlType = 0xd,
                Nurture = new ObjectData.Nurturing { QuestTag = "NurturingQuestTag" },
            },
        };
        obj.Cube.Nurture.RequiredGrowth[1] = 300;
        var c = cubes.Place(cellKey, 3, obj, 50400341, 100L, pos);
        cubes.Apply(new FunctionCubeState(c.Id, 0, false, new FunctionCubeNurture(0, 0, 1, 2, 0, 0)));
        return c;
    }

    [Test]
    [GameData]
    public void ExpiredOrOtherBoundFeedItemRefusesWithInvalidItemNoticeAndZeroAllocs()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = new ItemDataTable(packs);
        // 30001433 (Ghost Fish) has stringTag="SlimeFood" (tag 0x79)
        int feedId = 0;
        if (table.Get(30001433) is { } d0 && ItemTags.ByName(d0.StringTag) == NurturingState.FeedItemTag)
            feedId = 30001433;
        else
            feedId = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i => table.Get(i) is { } d && ItemTags.ByName(d.StringTag) == NurturingState.FeedItemTag);
        Assert.That(feedId, Is.Not.Zero, "data set must contain a SlimeFood (tag 0x79) feed item");

        const long now = 2_000_000_000L, selfChar = 101L, otherChar = 202L;
        static ItemBook BagWith(params EquipItem[] items)
        {
            var b = new ItemBook { TabOf = _ => 3, BaseSlots = _ => 48 };
            b.Apply(new ItemMessage.LoadTab(3, items));
            return b;
        }

        // Expired feed item (ExpiryTime < now): GetItemCountByTag(0x79, 0) == 0 -> ShowErrorNotice(1) s_error_nurturing_invalid_item
        var expiredBag = BagWith(new EquipItem { Id = feedId, Uid = 1, InventorySlot = 0, Amount = 10, Rarity = 1, ExpiryTime = now - 10 });
        Assert.That(NurturingState.HasUsableFeedItem(expiredBag, table, selfChar, now), Is.False);
        var cubes = new FunctionCubes();
        var nest = PlaceNest(cubes, 1, new Vector3(100, 0, 0));
        cubes.TickNests(new Vector3(110, 0, 0), 300f);
        bool ok = FunctionCubes.CanUseNurturing(nest, "NurturingQuestTag", true, ownHome: true,
            hasFeedItem: NurturingState.HasUsableFeedItem(expiredBag, table, selfChar, now),
            eatenToday: 0, eatMax: 6, playedThisCube: false, playedToday: 0, playMax: 2, out var notice);
        Assert.That(ok, Is.False);
        Assert.That(notice?.Key, Is.EqualTo("s_error_nurturing_invalid_item"));
        Assert.That(notice?.Named, Is.False);

        // Exact expiry boundary (ExpiryTime == now, CItem::IsExpired m_80 <= nNow, item.cpp:1306)
        var boundaryBag = BagWith(new EquipItem { Id = feedId, Uid = 2, InventorySlot = 0, Amount = 5, Rarity = 1, ExpiryTime = now });
        Assert.That(NurturingState.HasUsableFeedItem(boundaryBag, table, selfChar, now), Is.False, "ExpiryTime == now is expired");

        // Feed item bound to another character (PC::CanUseItem -> FUN_1406343b0)
        var otherBoundBag = BagWith(new EquipItem
        {
            Id = feedId, Uid = 3, InventorySlot = 0, Amount = 5, Rarity = 1, ExpiryTime = now + 3600,
            Transfer = new ItemTransfer { HasBinding = true, BindingId = otherChar },
        });
        Assert.That(NurturingState.HasUsableFeedItem(otherBoundBag, table, selfChar, now), Is.False, "other-bound item is unusable");

        // Unexpired usable feed item passes and allocates zero bytes per frame
        var validBag = BagWith(new EquipItem { Id = feedId, Uid = 4, InventorySlot = 0, Amount = 5, Rarity = 1, ExpiryTime = now + 3600 });
        Assert.That(NurturingState.HasUsableFeedItem(validBag, table, selfChar, now), Is.True);
        cubes.TickNests(new Vector3(600, 0, 0), 300f);
        cubes.TickNests(new Vector3(110, 0, 0), 300f);
        bool okValid = FunctionCubes.CanUseNurturing(nest, "NurturingQuestTag", true, ownHome: true,
            hasFeedItem: NurturingState.HasUsableFeedItem(validBag, table, selfChar, now),
            eatenToday: 0, eatMax: 6, playedThisCube: false, playedToday: 0, playMax: 2, out var validNotice);
        Assert.That((okValid, validNotice), Is.EqualTo((true, (FunctionCubes.NurtureNotice?)null)));

        // Per-frame zero allocation guard
        _ = NurturingState.HasUsableFeedItem(validBag, table, selfChar, now);
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) _ = NurturingState.HasUsableFeedItem(validBag, table, selfChar, now); }), Is.Zero, "HasUsableFeedItem runs from PollNurturing and must not allocate");

        // PcItemUse.Pc forwarding (CNurturingCubeObject::FUN_14122bda0 -> GetItemCountByTag -> PC::CanUseItem) with 0 B alloc guard
        var layer2Bag = BagWith(new EquipItem { Id = feedId, Uid = 5, InventorySlot = 0, Amount = 5, Rarity = 1, ExpiryTime = now + 3600, Variant = 2 });
        var pc = new Ms2.Ui.Hud.PcItemUse.Pc { CharacterId = selfChar, ServerTime = () => now, LayerActive = false };
        Assert.That(NurturingState.HasUsableFeedItem(layer2Bag, table, selfChar, now), Is.False, "layer-2 feed item refused when pc is null");
        Assert.That(NurturingState.HasUsableFeedItem(layer2Bag, table, selfChar, now, pc), Is.False, "layer-2 feed item refused when pc.LayerActive is false");
        pc.LayerActive = true;
        Assert.That(NurturingState.HasUsableFeedItem(layer2Bag, table, selfChar, now, pc), Is.True, "layer-2 feed item allowed when pc.LayerActive is true");
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) _ = NurturingState.HasUsableFeedItem(layer2Bag, table, selfChar, now, pc); }), Is.Zero, "HasUsableFeedItem with Pc must not allocate");
    }

    /// <summary>NurturingCubeAction::vfunc_1 (actionkeyobject.cpp:2697-2713): every nest the key can use is outlined, not only the
    /// nearest, and the outline follows range, usability and layer.</summary>
    [Test]
    public void PollOutlinesEveryUsableNestAndClearSwitchesThemOff()
    {
        var cubes = new FunctionCubes();
        var near = PlaceNest(cubes, 10, new Vector3(80, 0, 0));
        var second = PlaceNest(cubes, 11, new Vector3(140, 0, 0));
        PlaceNest(cubes, 12, new Vector3(350, 0, 0));
        PlaceNest(cubes, 13, new Vector3(0, 0, 160));
        var refused = PlaceNest(cubes, 14, new Vector3(20, 0, 0));
        Assert.That(cubes.Nests, Has.Count.EqualTo(5));

        var log = new List<(int Key, bool On)>();
        System.Action<int, bool> light = (k, on) => log.Add((k, on));
        var open = new HashSet<string> { refused.Id };
        System.Func<FunctionCubes.Cube, bool> canUse = c => !open.Contains(c.Id);
        var action = new NurturingCubeActionState();

        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, ownHome: true, canUse, light), Is.True);
        Assert.That(action.CurrentId, Is.EqualTo(near.Id));
        Assert.That(log, Is.EquivalentTo(new[] { (10, true), (11, true) }));

        // unchanged: no second switch
        log.Clear();
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, true, canUse, light), Is.True);
        Assert.That(log, Is.Empty);

        // the nearest one stops being usable (fed for today): only its outline goes, the next one takes the key
        open.Add(near.Id);
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, true, canUse, light), Is.True);
        Assert.That(action.CurrentId, Is.EqualTo(second.Id));
        Assert.That(log, Is.EqualTo(new[] { (10, false) }));

        // walking away
        log.Clear();
        Assert.That(action.Poll(cubes, new Vector3(5000, 0, 0), 300f, true, canUse, light), Is.False);
        Assert.That(log, Is.EqualTo(new[] { (11, false) }));
        Assert.That(action.CurrentId, Is.Null);

        // another action takes the key
        open.Remove(near.Id);
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, true, canUse, light), Is.True);
        log.Clear();
        action.Clear(light);
        Assert.That(log, Is.EquivalentTo(new[] { (10, false), (11, false) }));
        Assert.That((near.Highlighted, second.Highlighted, action.CurrentId, action.GiftReady), Is.EqualTo((false, false, (string)null, false)));

        action.Poll(cubes, Vector3.Zero, 300f, true, canUse, light);
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100; i++) action.Poll(cubes, Vector3.Zero, 300f, true, canUse, light); }), Is.Zero);
    }

    /// <summary>A nest placed again in its cell (the server's answer to a turn, a new level) is a new cube, and the outline is kept by
    /// the cell: out of reach by the next poll, it goes off all the same, once, and the old cube is forgotten.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void ANestPlacedAgainOrTakenAwayLeavesNoOutline(bool again)
    {
        var cubes = new FunctionCubes();
        PlaceNest(cubes, 10, new Vector3(80, 0, 0));
        var stays = PlaceNest(cubes, 11, new Vector3(140, 0, 0));
        var log = new List<(int Key, bool On)>();
        System.Action<int, bool> light = (k, on) => log.Add((k, on));
        var action = new NurturingCubeActionState();
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, ownHome: true, _ => true, light), Is.True);

        // still in reach: off with the old cube, on with the new one
        PlaceNest(cubes, 10, new Vector3(80, 0, 0));
        log.Clear();
        action.Poll(cubes, Vector3.Zero, 300f, true, _ => true, light);
        Assert.That(log, Is.EqualTo(new[] { (10, false), (10, true) }));

        // out of reach within the same poll step
        if (again) PlaceNest(cubes, 10, new Vector3(80, 0, 0));
        else Assert.That(cubes.Remove(cubes.Nests.First(n => n.CellKey == 10).Id), Is.True);
        log.Clear();
        Assert.That(action.Poll(cubes, new Vector3(5000, 0, 0), 300f, true, _ => true, light), Is.False);
        Assert.That(log, Is.EquivalentTo(new[] { (10, false), (11, false) }));

        // nothing of it is left for the next time the key goes to another action
        Assert.That(stays.Highlighted, Is.False);
        log.Clear();
        action.Clear(light);
        Assert.That(log, Is.Empty);
    }

    /// <summary>actionkeyobject.cpp:2701-2704: the usability test, which shows the refusal's notice, comes before the layer test, and
    /// a nest out of range is never asked.</summary>
    [Test]
    public void PollAsksUsabilityBeforeTheLayer()
    {
        var cubes = new FunctionCubes();
        var upper = PlaceNest(cubes, 10, new Vector3(0, 0, 160));
        PlaceNest(cubes, 11, new Vector3(400, 0, 0));
        var asked = new List<string>();
        var action = new NurturingCubeActionState();
        Assert.That(action.Poll(cubes, Vector3.Zero, 300f, true, c => { asked.Add(c.Id); return true; }, null), Is.False);
        Assert.That(asked, Is.EqualTo(new[] { upper.Id }));
        Assert.That(upper.Highlighted, Is.False);
    }

    /// <summary>CNurturingCubeObject::vfunc_8 (functioncubeobject.cpp:1910-1914) through MyPC::SendRequestRideMode1 (mypc.cpp:3565-3587):
    /// a battle or object mount refuses, the others send the ride-off with the nest's id.</summary>
    [TestCase(RideOff.TypeDefault, true, RideOff.Outcome.Sent)]
    [TestCase(RideOff.TypeDefault, false, RideOff.Outcome.Sent)]
    [TestCase(RideOff.TypeBattle, true, RideOff.Outcome.CantRide)]
    [TestCase(RideOff.TypeObject, true, RideOff.Outcome.CantRide)]
    public void KeyOnANestWhileRidingAsksToGetOff(int rideeType, bool ui, RideOff.Outcome want)
    {
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        Assert.That(NurturingCubeActionState.RequestRideOff("4_1", true, rideeType, ui, sent.Add), Is.EqualTo(want));
        Assert.That(sent, Has.Count.EqualTo(want == RideOff.Outcome.Sent ? 1 : 0));
    }
}
