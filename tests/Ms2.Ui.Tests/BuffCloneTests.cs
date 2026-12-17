using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>ClonePC::vfunc_151 (clonepc.cpp:580-650) through <see cref="AdditionalBuffList.CloneKeepEffects"/>: the window
/// avatar's list holds the own player's continuous keep effects its shown items grant, each cloned onto the avatar
/// (AdditionalCli::CloneFrom, additionalcli_1.cpp:103-115) with its keep effect, then added (its start effect).</summary>
public class BuffCloneTests
{
    sealed class Service : IBuffMotionEffects
    {
        public readonly List<string> Calls = new();
        int next = 1;
        public int Keep(string effect, int ownerId, int casterId) { Calls.Add($"keep {effect} on {ownerId} by {casterId} -> {next}"); return next++; }
        public void Insert(string effect, int ownerId, int casterId) => Calls.Add($"insert {effect} on {ownerId} by {casterId}");
        public void Stop(int id) => Calls.Add($"stop {id}");
        public bool OwnerShown(int ownerId) => true;
    }

    static AdditionalLevelData Continuous(string name) => new() { Level = 1, StartEffect = name + "-start.xml", KeepEffect = name + ".xml" };
    static readonly AdditionalLevelData Aura = Continuous("aura");
    static readonly AdditionalLevelData Wings = Continuous("wings");
    static readonly AdditionalLevelData Timed = new() { Level = 1, KeepEffect = "timed.xml", DurationTick = 5000 };
    static readonly AdditionalLevelData Cooling = new() { Level = 1, KeepEffect = "cooling.xml", CoolDownTime = 3f };

    static AdditionalLevelData Level(uint id, ushort level) => id switch
    {
        100 => Aura, 101 => Wings, 102 => Timed, 103 => Cooling, 104 => Continuous("other"), _ => null,
    };

    const int Me = 5;

    static BuffPacket Add(int key, uint id, int caster = Me, bool fromList = false) =>
        new(BuffPacket.Add, Me, key, caster, 0, new BuffState(0, 0, id, 1, 1, 1), 0) { FromList = fromList };

    static ItemData Item(string[] ids, ushort[] levels)
    {
        var d = new ItemData { Id = 11300001 };
        d.AdditionalEffectIds.AddRange(ids);
        d.AdditionalEffectLevels.AddRange(levels);
        return d;
    }

    static AdditionalBuffList Source(params BuffPacket[] adds)
    {
        var l = new AdditionalBuffList(Level);
        foreach (var a in adds) Assert.That(l.Add(a), Is.True);
        return l;
    }

    [Test]
    public void TheAvatarClonesTheOwnContinuousKeepEffectsItsShownItemsGrant()
    {
        // 100: own, continuous, granted; 101: own, continuous, not granted; 102 / 103: granted, a duration / a cool down time;
        // 104: granted, continuous, another caster's
        var source = Source(Add(1, 100), Add(2, 101), Add(3, 102), Add(4, 103), Add(5, 104, caster: 7));
        var fx = new Service();
        var avatar = new AdditionalBuffList((_, _) => null) { Effects = fx };
        var shown = new[] { Item(new[] { "100", "102", "103", "104" }, new ushort[] { 1, 1, 1, 1 }) };
        avatar.CloneKeepEffects(source, shown, 1);
        Assert.That(avatar.Buffs.Select(b => (b.Key, b.Id, b.OwnerId, b.CasterId)), Is.EqualTo(new[] { (1, 100u, 1, 1) }));
        // CloneFrom restarts the keep effect on the avatar, then Add plays the start effect (not brought by a list)
        Assert.That(fx.Calls, Is.EqualTo(new[] { "keep aura.xml on 1 by 1 -> 1", "insert aura-start.xml on 1 by 1" }));
        // the source's effect is untouched
        var src = source.Find(1);
        Assert.That((src.OwnerId, src.CasterId, src.KeepEffect), Is.EqualTo((Me, Me, 0)));
        // a second mark: ClearAll stops the kept one, the clone plays anew
        fx.Calls.Clear();
        avatar.CloneKeepEffects(source, shown, 1);
        Assert.That(fx.Calls, Is.EqualTo(new[] { "stop 1", "keep aura.xml on 1 by 1 -> 2", "insert aura-start.xml on 1 by 1" }));
        // the item off: nothing granted, the list empties
        fx.Calls.Clear();
        avatar.CloneKeepEffects(source, Array.Empty<ItemData>(), 1);
        Assert.That(avatar.Buffs, Is.Empty);
        Assert.That(fx.Calls, Is.EqualTo(new[] { "stop 2" }));
    }

    [Test]
    public void AGrantNeedsTheLevelAndListsOfOneLength()
    {
        var source = Source(Add(1, 100), Add(2, 101, fromList: true));
        var fx = new Service();
        var avatar = new AdditionalBuffList((_, _) => null) { Effects = fx };
        // another level of 100 grants nothing; lists of two lengths are skipped whole (clonepc.cpp:614)
        avatar.CloneKeepEffects(source, new[] { Item(new[] { "100" }, new ushort[] { 2 }), Item(new[] { "100", "101" }, new ushort[] { 1 }) }, 1);
        Assert.That(avatar.Buffs, Is.Empty);
        // an effect the field's list brought plays no start effect on the clone either (FUN_14096c4c0 checks m_b40)
        avatar.CloneKeepEffects(source, new[] { Item(new[] { "101" }, new ushort[] { 1 }) }, 1);
        Assert.That(avatar.Buffs.Select(b => b.Id), Is.EqualTo(new[] { 101u }));
        Assert.That(fx.Calls, Is.EqualTo(new[] { "keep wings.xml on 1 by 1 -> 1" }));
    }
}
