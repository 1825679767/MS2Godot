using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PC::CanUseItem (pc.cpp:4683) as the chat balloon gem's gate reads it: the item's own state (CItem::FUN_140528980,
/// item.cpp:1717), the PC bang / VIP / wedding requirements and the owner bind, each on the packet's item record.
/// </summary>
public class PcItemUseTests
{
    const long Now = 1_000_000;

    static PcItemUse.Pc Pc(long charId = 7, byte grade = 0, long vipTime = 0, short wedding = 0) => new()
    {
        CharacterId = charId, PcBangGrade = grade, PremiumTime = vipTime, WeddingState = wedding,
        ServerTime = () => Now,
    };

    static ItemData Data(bool pcBang = false, bool vip = false, bool wedding = false,
        int type = 0, int subtype = 0, int param2 = 0) => new()
    {
        PCBang = pcBang, Vip = vip, Wedding = wedding, Type = type, Subtype = subtype, Param2 = param2,
    };

    // ---- the recommended weapon (MyPC::FUN_1415272b0, mypc.cpp:1887) ----

    static ItemData Weapon(int id, int subtype, params int[] jobs)
    {
        var d = new ItemData { Id = id, Type = 1, Subtype = subtype };
        foreach (int j in jobs) d.RecommendJobs.Add(j);
        return d;
    }

    static bool Wears(int job, params (EquipSlot Slot, ItemData Data, long Expiry)[] worn)
    {
        var items = worn.Select(w => new EquipItem { Id = w.Data.Id, Slot = w.Slot, ExpiryTime = w.Expiry }).ToList();
        var byId = worn.ToDictionary(w => w.Data.Id, w => w.Data);
        // every weapon here is type 1, so FUN_14053d460 reads only the subtype and never the model table
        return PcItemUse.WearsRecommendedWeapon(items, id => byId.GetValueOrDefault(id), null, job, Pc());
    }

    [Test]
    public void ATwoHandedWeaponOfTheJobIsEnoughAndAOneHandedOneNeedsItsOffHand()
    {
        var twoHanded = Weapon(1, 0x32, 20);          // subtypes 0x32-0x38 and 0x50-0x53 are two-handed (itemdata.cpp:893)
        var oneHanded = Weapon(2, 0x1e, 20);
        var offHand = Weapon(3, 0x28, 20);
        Assert.That(Wears(20, (EquipSlot.RH, twoHanded, 0)), Is.True);
        Assert.That(Wears(20, (EquipSlot.RH, oneHanded, 0)), Is.False, "a one-handed weapon without the off hand item");
        Assert.That(Wears(20, (EquipSlot.RH, oneHanded, 0), (EquipSlot.LH, offHand, 0)), Is.True);
        Assert.That(Wears(20, (EquipSlot.LH, offHand, 0)), Is.False, "no right hand weapon");
        Assert.That(Wears(20), Is.False);
    }

    [Test]
    public void EachHandMustBeRecommendedForTheJobAndUsable()
    {
        var weapon = Weapon(1, 0x1e, 20);
        Assert.That(Wears(30, (EquipSlot.RH, Weapon(5, 0x32, 20), 0)), Is.False, "another job's weapon");
        Assert.That(Wears(30, (EquipSlot.RH, Weapon(5, 0x32), 0)), Is.True, "an empty recommend set is every job (itemdatastruct.cpp:716)");
        Assert.That(Wears(10, (EquipSlot.RH, Weapon(5, 0x32, 10), 0)), Is.True);
        Assert.That(Wears(1, (EquipSlot.RH, Weapon(5, 0x32, 10), 0)), Is.True, "job 1 counts as 10");
        Assert.That(Wears(20, (EquipSlot.RH, weapon, 0), (EquipSlot.LH, Weapon(3, 0x28, 30), 0)), Is.False, "an off hand item of another job");
        Assert.That(Wears(20, (EquipSlot.RH, Weapon(5, 0x32, 20), Now)), Is.False, "an expired weapon cannot be used (CanUseItem)");
        Assert.That(Wears(20, (EquipSlot.RH, weapon, 0), (EquipSlot.LH, Weapon(3, 0x28, 20), Now)), Is.False, "an expired off hand item");
    }

    [Test]
    public void NoItemOrNoOwnerIsNeverUsable()
    {
        Assert.That(PcItemUse.CanUseItem(null, Data(), Pc()), Is.False);
        Assert.That(PcItemUse.CanUseItem(new EquipItem(), Data(), null), Is.False);
        Assert.That(PcItemUse.CanUseItem(new EquipItem(), null, Pc()), Is.False, "an id the item data does not know is never created (CItem::FUN_140523c40)");
    }

    [Test]
    public void AnExpiredItemIsUsableOnlyAsAPetOrAMaidItem()
    {
        var expired = new EquipItem { ExpiryTime = Now };
        Assert.That(PcItemUse.CanUseItem(expired, Data(), Pc()), Is.False);
        // a pet item (type 0xb, itemdata.cpp:675) expires but stays usable, as does a maid item (type 6 subtype 7 with a param2)
        Assert.That(PcItemUse.CanUseItem(expired, Data(type: 0xb), Pc()), Is.True);
        Assert.That(PcItemUse.CanUseItem(expired, Data(type: 6, subtype: 7, param2: 5), Pc()), Is.True);
        Assert.That(PcItemUse.CanUseItem(expired, Data(type: 6, subtype: 7, param2: 0), Pc()), Is.False);
        // the expiry is inclusive: a time in the future is not expired yet
        Assert.That(PcItemUse.CanUseItem(new EquipItem { ExpiryTime = Now + 1 }, Data(), Pc()), Is.True);
        Assert.That(PcItemUse.CanUseItem(new EquipItem { ExpiryTime = 0 }, Data(), Pc()), Is.True);
    }

    [Test]
    public void AScoreItemNeedsAUseLeft()
    {
        var noUses = new EquipItem { RemainUses = 0 };
        Assert.That(PcItemUse.CanUseItem(noUses, Data(type: 0xc), Pc()), Is.False);
        Assert.That(PcItemUse.CanUseItem(new EquipItem { RemainUses = 1 }, Data(type: 0xc), Pc()), Is.True);
        Assert.That(PcItemUse.CanUseItem(noUses, Data(), Pc()), Is.True, "a gem is never a score item");
    }

    [Test]
    public void ThePcBangRequirementFollowsTheGradeByte()
    {
        var it = new EquipItem();
        Assert.That(PcItemUse.CanUseItem(it, Data(pcBang: true), Pc()), Is.False);
        Assert.That(PcItemUse.CanUseItem(it, Data(pcBang: true), Pc(grade: 1)), Is.True);
        Assert.That(PcItemUse.CanUseItem(it, Data(pcBang: false), Pc()), Is.True);
    }

    [Test]
    public void TheVipRequirementFollowsThePremiumTime()
    {
        var it = new EquipItem();
        Assert.That(PcItemUse.CanUseItem(it, Data(vip: true), Pc()), Is.False, "no premium time left");
        Assert.That(PcItemUse.CanUseItem(it, Data(vip: true), Pc(vipTime: Now)), Is.False, "the time itself is expired");
        Assert.That(PcItemUse.CanUseItem(it, Data(vip: true), Pc(vipTime: Now + 1)), Is.True);
        Assert.That(PcItemUse.CanUseItem(it, Data(vip: false), Pc()), Is.True);
    }

    [Test]
    public void TheWeddingRequirementFollowsTheWeddingState()
    {
        var it = new EquipItem();
        Assert.That(PcItemUse.CanUseItem(it, Data(wedding: true), Pc(wedding: 1)), Is.False);
        Assert.That(PcItemUse.CanUseItem(it, Data(wedding: true), Pc(wedding: 3)), Is.True);
        Assert.That(PcItemUse.CanUseItem(it, Data(wedding: false), Pc()), Is.True);
    }

    /// <summary>The wedding manager after a proxy packet of this state (Wedding mode 0, WeddingProxy::Read).</summary>
    internal static WeddingManagerState Manager(int state, byte mode = 0)
    {
        var m = new WeddingManagerState();
        m.OnPacket(new WeddingPacket(mode) { Proxy = new WeddingProxyState(0, (byte)state, 0, 0, default, default, 0, "", "", "", "", Array.Empty<WeddingLogEntry>()) });
        return m;
    }

    [Test]
    public void TheOwnPlayersWeddingRequirementIsTheManagersNotTheFieldUsersState()
    {
        // MyPC::vfunc_146 (mypc.cpp:1409) is WeddingManager::IsInProgress (m_proxy.m_nState 2, 3, 4); PC::vfunc_146 (pc.cpp:2218) is m_n1220
        var it = new EquipItem();
        foreach (int state in new[] { 0, 1, 2, 3, 4, 5 })
        {
            bool on = state is 2 or 3 or 4;
            var own = Pc(wedding: (short)(on ? 0 : 3)); own.Manager = Manager(state);
            Assert.That(PcItemUse.CanUseItem(it, Data(wedding: true), own), Is.EqualTo(on), $"own player, manager state {state}, field state {own.WeddingState}");
            Assert.That(PcItemUse.CanUseItem(it, Data(wedding: true), Pc(wedding: (short)state)), Is.EqualTo(on), $"another player, field state {state}");
        }
        Assert.That(new WeddingManagerState().IsInProgress, Is.False, "WeddingProxy's constructor sets the state 0 (weddingproxy.cpp:186)");
    }

    /// <summary>
    /// The client has no retag hook for the own wedding state: the wedding manager's packet handler touches no equipment
    /// (weddingmanager.cpp OnPacket), PC::FUN_141662e30 (pc.cpp:2215) only stores m_n1220, and CEquipment::Update's
    /// recheck flags (equipment.cpp:2943-2990) are the PC bang (m_4c), VIP (m_58) and layer (m_5c) changes. The cover test of
    /// FUN_1411e46b0 (equipment.cpp:1311-1320) runs at each retag, and the wedding limit gives no tag. So the rule reads the
    /// manager when the body is drawn: the same worn item covers once the manager's state is 2, 3 or 4, at the next draw,
    /// with no explicit state push.
    /// </summary>
    [Test]
    public void TheOwnWornRuleReadsTheManagersStateAtEachDraw()
    {
        var worn = new EquipItem { Id = 1 };
        var data = Data(wedding: true);
        var own = Pc(wedding: 0);
        var rule = PcItemUse.WornRule.Of(_ => data, () => own);
        foreach (int state in new[] { 0, 3, 1, 4 })
        {
            own.Manager = Manager(state);
            bool on = state is 2 or 3 or 4;
            Assert.That(rule.Covers(worn), Is.EqualTo(on), $"manager state {state}");
            Assert.That(rule.Shown(worn), Is.True, $"manager state {state}: the wedding limit gives no tag, the item draws");
        }
    }

    [Test]
    public void OnlyTheProxyModesSetTheManagersState()
    {
        // WeddingManager::OnProxy (mode 0) and OnProposeAccepted (mode 6) run m_proxy.Read; the other modes leave it
        Assert.That(Manager(3, 0).IsInProgress, Is.True);
        Assert.That(Manager(4, 6).IsInProgress, Is.True);
        var m = Manager(2);
        Assert.That(m.OnPacket(new WeddingPacket(2) { Result = 1 }), Is.True, "the result mode (ShowError) is handled but leaves the proxy state");
        Assert.That(m.OnPacket(new WeddingPacket(0x17)), Is.True, "OnInvitationClear is handled but leaves the proxy state");
        Assert.That(m.OnPacket(new WeddingPacket(0x30)), Is.False, "a mode the manager does not take");
        m.OnPacket(new WeddingPacket(1) { Proxy = null });    // OnTicketList: handled, the proxy state stays
        Assert.That(m.ProxyState, Is.EqualTo(2));
        Assert.That(m.OnPacket(new WeddingPacket(0) { Proxy = new WeddingProxyState(0, 1, 0, 0, default, default, 0, "", "", "", "", Array.Empty<WeddingLogEntry>()) }), Is.True);
        Assert.That(m.IsInProgress, Is.False, "a proxy packet of state 1 ends it");
    }

    [Test]
    public void TheOwnerBindIsTheTransfersAndTheSocketGems()
    {
        var bound = new EquipItem { Transfer = new ItemTransfer { HasBinding = true, BindingId = 99 } };
        Assert.That(PcItemUse.CanUseItem(bound, Data(), Pc(charId: 7)), Is.False);
        Assert.That(PcItemUse.CanUseItem(new EquipItem { Transfer = new ItemTransfer { HasBinding = true, BindingId = 7 } }, Data(), Pc(charId: 7)), Is.True);
        Assert.That(PcItemUse.CanUseItem(new EquipItem(), Data(), Pc(charId: 7)), Is.True, "no binding passes anyone");
        // a socketed gem bound to another character (AllGemsUsableByCharacter, itemsocket.cpp:867)
        var other = new ItemSocket();
        other.Gems.Add(new SocketGem { GemId = 1, HasBind = true, BindCharacterId = 99 });
        Assert.That(PcItemUse.CanUseItem(new EquipItem { Socket = other }, Data(), Pc(charId: 7)), Is.False);
        var gem = new ItemSocket();    // every gem of the socket must pass, as the client's loop does
        gem.Gems.Add(new SocketGem { GemId = 1, HasBind = true, BindCharacterId = 7 });
        gem.Gems.Add(new SocketGem { GemId = 0, HasBind = true, BindCharacterId = 99 });   // an empty slot
        gem.Gems.Add(new SocketGem { GemId = 2, HasBind = true, BindCharacterId = 0 });    // a bind with id 0 is not bound
        gem.Gems.Add(null);
        Assert.That(PcItemUse.CanUseItem(new EquipItem { Socket = gem }, Data(), Pc(charId: 7)), Is.True,
            "an empty slot, an id-0 bind and the owner's bound gem pass");
    }

    [Test]
    public void AGemTheOwnerCannotUseIsNotWornAndNotApplied()
    {
        var owner = new ChatBalloonController.Actor { ObjectId = 3, IsPc = true };
        var g = new GemEquip(new ChatBalloonController(), owner)
        { CanUse = x => PcItemUse.CanUseItem(x.Record, Data(), Pc()) };
        g.Equip(GemEquip.ChatBalloonType, new GemEquip.Gem(1, 42)
        { Record = new EquipItem { Transfer = new ItemTransfer { HasBinding = true, BindingId = 99 } } });
        Assert.That(owner.BalloonGem, Is.False, "a gem bound to another character is neither worn nor applied");
        Assert.That(g.Item(GemEquip.ChatBalloonType)?.GemId, Is.EqualTo(42), "the item is still stored, as EquipByGemType stores it first");
        g.Equip(GemEquip.ChatBalloonType, new GemEquip.Gem(1, 43) { Record = new EquipItem() });
        Assert.That(owner.BalloonGem, Is.True);
    }
}
