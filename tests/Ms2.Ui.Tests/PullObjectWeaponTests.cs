using System.Collections.Generic;
using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PullObjectWeaponAction (action key 0xd, actionkeyobject.cpp:1810-1880) and CMouseInteractWeaponObject::FindTarget
/// (mouseinteract.cpp:674-700): which weapon cubes the key and the mouse pick, the range, the visible flag and the refused states.
/// </summary>
[DataFixture]
public class PullObjectWeaponTests
{
    static readonly Vector3 Pc = new(1010f, 1010f, 0f);

    static CubeTraits Weapon(float range = CubeCell.WeaponDefaultDistance, bool pullable = true, int group = 0) =>
        new() { Weapon = true, Pullable = pullable, ActiveDistance = range, Group = group };

    /// <summary>A map cube in the cell of <paramref name="cell"/> (a cell corner), its entity at <paramref name="at"/>.</summary>
    static CubeCellMap Map(Vector3 cell, Vector3 at, CubeTraits t)
    {
        var m = new CubeCellMap();
        Assert.That(m.AddMapCube(CubeCell.Of(cell), at, t), Is.True);
        return m;
    }

    static Vector3 Near(Vector3 from) => CubeCell.Position(CubeCell.InFrontOf(from, 0f, 0f, 0));
    static Vector3 Ahead(Vector3 from) => CubeCell.Position(CubeCell.InFrontOf(from, 0f, 0f, 1));
    static Vector3 Centre(Vector3 cell) => cell + new Vector3(75f, 75f, 0f);
    /// <summary>An entity position 40 away from the actor; the range is measured from the cube's cell (Cube::GetWorldPosition,
    /// the cell times 150), not from here.</summary>
    static readonly Vector3 Close = Pc + new Vector3(40f, 0f, 0f);

    [Test]
    public void AWeaponCubeInTheCellNearTheActorWithinTheDefaultRangeIsPicked()
    {
        var cell = Near(Pc);
        var m = Map(cell, Close, Weapon());
        Assert.That(Vector3.Distance(Close, Pc), Is.LessThan(CubeCell.WeaponDefaultDistance));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(CubeCell.Key(cell)));
    }

    [Test]
    public void AWeaponCubeInTheCellAheadIsPickedBeforeTheNearOne()
    {
        var near = Near(Pc);
        var ahead = Ahead(Pc);
        Assert.That(ahead, Is.Not.EqualTo(near));
        var m = new CubeCellMap();
        m.AddMapCube(CubeCell.Of(near), Centre(near), Weapon());
        m.AddMapCube(CubeCell.Of(ahead), Centre(ahead), Weapon(300f));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(CubeCell.Key(ahead)));
    }

    [Test]
    public void TheCellBelowTheNearOneIsSearchedLast()
    {
        var from = new Vector3(1010f, 1010f, 50f);
        var near = Near(from);
        var below = new Vector3(near.X, near.Y, near.Z - CubeCell.Size);
        var m = Map(below, Centre(below), Weapon(300f));
        Assert.That(PullObjectWeapon.Find(false, 1, from, 0f, m), Is.EqualTo(CubeCell.Key(below)));
    }

    [Test]
    public void ACubeBeyondItsActiveDistanceIsRefusedAndOneWithinItIsAccepted()
    {
        // the distance runs from the cell's corner (Cube::GetWorldPosition, ugcmapoptions.cpp:530-534; actionkeyobject.cpp:1876)
        var cell = Near(Pc);
        float away = Vector3.Distance(cell, Pc);
        Assert.That(away, Is.Not.EqualTo(Vector3.Distance(Close, Pc)).Within(1f));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, Map(cell, Close, Weapon(away - 1f))), Is.EqualTo(-1));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, Map(cell, Close, Weapon(away + 1f))), Is.EqualTo(CubeCell.Key(cell)));
    }

    [Test]
    public void TheRangeIsMeasuredFromTheCubesCellNotItsEntityPosition()
    {
        // the entity stands 400 above its cell's corner (off its cell's grid point); the cell is near the actor, so it is picked
        var cell = Near(Pc);
        var high = cell + new Vector3(10f, 10f, 140f);
        Assert.That(CubeCell.Of(high), Is.EqualTo(CubeCell.Of(cell)));
        Assert.That(Vector3.Distance(high, Pc), Is.GreaterThan(CubeCell.WeaponDefaultDistance));
        Assert.That(Vector3.Distance(cell, Pc), Is.LessThan(CubeCell.WeaponDefaultDistance));
        var m = Map(cell, high, Weapon());
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(CubeCell.Key(cell)));
        Assert.That(m.TryPullableWeapon(CubeCell.Key(cell), out var at, out _), Is.True);
        Assert.That(at, Is.EqualTo(cell));
    }

    [Test]
    public void ACubeFarFromTheActorIsRefusedByTheDefaultRange()
    {
        // the actor 149 up in its cell: the near cell's corner is 40, 40, -149 away (159 > 150)
        var from = new Vector3(1010f, 1010f, 149f);
        var cell = Near(from);
        Assert.That(Vector3.Distance(cell, from), Is.GreaterThan(CubeCell.WeaponDefaultDistance));
        Assert.That(PullObjectWeapon.Find(false, 1, from, 0f, Map(cell, Centre(cell), Weapon())), Is.EqualTo(-1));
        Assert.That(PullObjectWeapon.Find(false, 1, from, 0f, Map(cell, Centre(cell), Weapon(160f))), Is.EqualTo(CubeCell.Key(cell)));
    }

    [Test]
    public void ThePullIsSentOnlyForACubeWithTheItemCodeProperty()
    {
        // vfunc_2 (actionkeyobject.cpp:1936-1949): ObjectWeaponItemCode (0xe52a2848) found, whatever its value
        string Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : null;
        var with = new Dictionary<string, string> { ["IsObjectWeapon"] = "True", ["IsVisible"] = "True", ["ObjectWeaponItemCode"] = "0" };
        var without = new Dictionary<string, string> { ["IsObjectWeapon"] = "True", ["IsVisible"] = "True" };
        var empty = new Dictionary<string, string>(with) { ["ObjectWeaponItemCode"] = "" };
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        Assert.That(Map(cell, cell, CubeCellMap.MapTraits(k => Get(with, k))).PullSends(key), Is.True);
        Assert.That(Map(cell, cell, CubeCellMap.MapTraits(k => Get(empty, k))).PullSends(key), Is.True);
        Assert.That(Map(cell, cell, CubeCellMap.MapTraits(k => Get(without, k))).PullSends(key), Is.False);
        Assert.That(new CubeCellMap().PullSends(key), Is.False);
    }

    [Test]
    public void AHiddenCubeANonWeaponAndAGroupedCubeAreRefused()
    {
        var cell = Near(Pc);
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, Map(cell, Close, Weapon(pullable: false))), Is.EqualTo(-1));
        var plain = Weapon();
        plain.Weapon = false;
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, Map(cell, Close, plain)), Is.EqualTo(-1));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, Map(cell, Close, Weapon(group: 3))), Is.EqualTo(-1));
    }

    [Test]
    public void AWeaponCubeATriggerHidesIsNotPickedUntilTheTriggerShowsIt()
    {
        // TriggerObjectCube::vfunc_2 sets the cube entity's IsVisible (FUN_140b60e10, triggeractioncli.cpp:818-822), the flag
        // the pull reads; a hidden bomb offers no pick, and the server would refuse it as a cube with nothing to lift
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var m = Map(cell, Close, Weapon());
        m.SetVisible(key, false);
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(-1));
        Assert.That(m.TryPullableWeapon(key, out _, out _), Is.False);
        Assert.That(m.IsWeaponCube(key), Is.True);
        m.SetVisible(key, true);
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(key));

        // a cube hidden by its own data that a trigger shows becomes a target; a key without a map cube takes no flag
        var shown = Map(cell, Close, Weapon(pullable: false));
        shown.SetVisible(key, true);
        Assert.That(shown.TryPullableWeapon(key, out _, out _), Is.True);
        var empty = new CubeCellMap();
        empty.SetVisible(key, true);
        Assert.That(empty.TryPullableWeapon(key, out _, out _), Is.False);
        // a removed map cube's key keeps no flag: the trigger's entity left with the cube
        var removed = Map(cell, Close, Weapon(pullable: false));
        var traits = Weapon(pullable: false);
        Assert.That(removed.RemoveCube(key), Is.True);
        removed.SetVisible(key, true);
        Assert.That(removed.IsVisible(key, traits), Is.False);
    }

    [Test]
    public void ACubeAPlayerPlacedIsNotAWeaponTarget()
    {
        var cell = Near(Pc);
        var m = new CubeCellMap();
        var t = Weapon();
        t.Placed = true;
        m.AddMapCube(CubeCell.Key(cell), t);   // a cube with no map entity of its own
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(-1));
    }

    [Test]
    public void AHeldItemRefusesThePull()
    {
        var cell = Near(Pc);
        var m = Map(cell, Close, Weapon());
        Assert.That(PullObjectWeapon.Find(true, 1, Pc, 0f, m), Is.EqualTo(-1));
    }

    [TestCase(0x10), TestCase(0x1d), TestCase(0x1e), TestCase(0x20), TestCase(0x2f)]
    public void TheRefusedStatesRefuseThePull(int state)
    {
        var cell = Near(Pc);
        var m = Map(cell, Close, Weapon());
        Assert.That(PullObjectWeapon.Find(false, state, Pc, 0f, m), Is.EqualTo(-1));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(CubeCell.Key(cell)));
    }

    [Test]
    public void NoCubesRefuse()
    {
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, null), Is.EqualTo(-1));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, new CubeCellMap()), Is.EqualTo(-1));
    }

    [Test]
    public void TheTraitsReadTheWeaponPropertiesAndTheRangeDefaultsTo150()
    {
        string Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : null;
        var empty = new Dictionary<string, string>();
        var plain = CubeCellMap.MapTraits(k => Get(empty, k));
        Assert.That((plain.Weapon, plain.Pullable, plain.ActiveDistance), Is.EqualTo((false, false, 150f)));

        var d = new Dictionary<string, string> { ["IsObjectWeapon"] = "True", ["IsVisible"] = "True", ["ObjectWeaponActiveDistance"] = "225.5" };
        var t = CubeCellMap.MapTraits(k => Get(d, k));
        Assert.That((t.Weapon, t.Pullable, t.ActiveDistance), Is.EqualTo((true, true, 225.5f)));

        d["IsVisible"] = "False";
        Assert.That(CubeCellMap.MapTraits(k => Get(d, k)).Pullable, Is.False);
    }

    [Test]
    public void TheWeaponKeysListTheWeaponCubesInTheMapsOrder()
    {
        var m = new CubeCellMap();
        m.AddMapCube((1, 1, 0), new Vector3(225, 225, 0), Weapon());
        m.AddMapCube((2, 1, 0), new Vector3(375, 225, 0), new CubeTraits { Kind = 4 });
        m.AddMapCube((3, 1, 0), new Vector3(525, 225, 0), Weapon());
        Assert.That(m.WeaponKeys, Is.EqualTo(new[] { CubeCell.Key(1, 1, 0), CubeCell.Key(3, 1, 0) }));
    }

    // ---- the lift's answer (OnResponseCube 0x11, scenestategame.cpp:10145-10167)

    [Test]
    public void TheMapsWeaponCubeIsTheOneAHoldAnswerNames()
    {
        var cell = Near(Pc);
        var m = Map(cell, Close, Weapon());
        var plain = new CubeCellMap();
        plain.AddMapCube(CubeCell.Of(cell), Close, new CubeTraits { Kind = 4 });
        Assert.That(m.IsWeaponCube(CubeCell.Key(cell)), Is.True);
        Assert.That(m.IsWeaponCube(CubeCell.Key(cell) + 1), Is.False);
        Assert.That(plain.IsWeaponCube(CubeCell.Key(cell)), Is.False);

        // a hidden weapon cube (IsVisible unset) is still a weapon for the answer
        Assert.That(Map(cell, Close, Weapon(pullable: false)).IsWeaponCube(CubeCell.Key(cell)), Is.True);

        var held = new HeldItem();
        var hold = new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 7, CubeCell.Key(cell), 15000001, 3);
        Assert.That(held.ResponseCube(hold, 7, m.IsWeaponCube, true), Is.True);
        Assert.That((held.Held, held.ItemId), Is.EqualTo((true, 15000001)));
        var other = new HeldItem();
        Assert.That(other.ResponseCube(hold, 7, plain.IsWeaponCube, true), Is.False);
        Assert.That(other.Held, Is.False);
    }

    [Test]
    public void ARefusedLiftHoldsNothingAndTheErrorIsTheBuildNotice()
    {
        // error 0x1a-style answers: no hold, and the notice is the error when the id is the local pc's
        var refused = new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 9, 7);
        var held = new HeldItem();
        Assert.That(held.ResponseCube(refused, 7, _ => true, true), Is.False);
        Assert.That(held.Held, Is.False);
        Assert.That(BuildNotice.OfHeldItemResponse(refused, 7), Is.EqualTo(9));
        Assert.That(BuildNotice.OfHeldItemResponse(refused, 8), Is.EqualTo(0));
    }

    // ---- the lifted cube's away and return (FUN_1410caf20 / FUN_1410c9db0, cubemapinformationservice_3.cpp:3135-3160, :3639-3676)

    [Test]
    public void AHoldAnswerSendsTheWeaponCubeAwayUntilItsTickAndItComesBack()
    {
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var m = Map(cell, cell, Weapon());
        var changes = new List<CubeChange>();
        m.Changed += changes.Add;
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(key));

        // server tick 1000, the answer's value (respawn tick) 6000: any pc's hold
        var hold = new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 99, key, 15000001, 6000);
        Assert.That(m.AwayOnHold(hold, 1000), Is.True);
        Assert.That(changes, Is.EqualTo(new[] { new CubeChange(CubeChangeKind.Away, key, changes[0].Item, 0f) }));
        // away: the key and the mouse refuse it, GetCubeByKey and HasCubeAtKey miss it, a second answer changes nothing
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(-1));
        Assert.That(MouseInteract.FindWeapon(m, new Vec3(cell.X, cell.Y - 5000, cell.Z + 75), new Vec3(0, 1, 0), out _), Is.EqualTo(-1));
        Assert.That((m.IsAway(key), m.HasCubeAtKey(key), m.TryCubeItemAtKey(key, out _), m.IsWeaponCube(key)), Is.EqualTo((true, false, false, false)));
        Assert.That(m.AwayOnHold(hold, 1500), Is.False);
        Assert.That(m.SendAway(key, 9000, 1500), Is.False);

        // the Timer: elapsed >= period (timer.cpp:167-172)
        Assert.That(m.TickAway(5999), Is.EqualTo(0));
        Assert.That(m.IsAway(key), Is.True);
        Assert.That(m.TickAway(6000), Is.EqualTo(1));
        Assert.That(changes[^1].Kind, Is.EqualTo(CubeChangeKind.Back));
        Assert.That((m.IsAway(key), m.HasCubeAtKey(key), m.IsWeaponCube(key)), Is.EqualTo((false, true, true)));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, m), Is.EqualTo(key));
        Assert.That(MouseInteract.FindWeapon(m, new Vec3(cell.X, cell.Y - 5000, cell.Z + 75), new Vec3(0, 1, 0), out _), Is.EqualTo(key));
        Assert.That(m.TickAway(7000), Is.EqualTo(0));
    }

    [Test]
    public void AnErrorOrARefusedOrAPlainCubeAnswerSendsNothingAway()
    {
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var m = Map(cell, cell, Weapon());
        Assert.That(m.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 9, 7), 0), Is.False);
        Assert.That(m.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeRelease, 0, 7), 0), Is.False);
        Assert.That(m.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 7, key + 1, 1, 100), 0), Is.False);
        var plain = new CubeCellMap();
        plain.AddMapCube(CubeCell.Of(cell), cell, new CubeTraits { Kind = 4 });
        Assert.That(plain.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 7, key, 1, 100), 0), Is.False);
        Assert.That(m.IsAway(key) || plain.IsAway(key), Is.False);
        // 0x1b sends any cube away (GetCubeByKey only, :10201-10203)
        Assert.That(plain.SendAway(key, 100, 0), Is.True);
        Assert.That(plain.SendAway(key + 1, 100, 0), Is.False);
    }

    [Test]
    public void APeriodOfZeroNeverEndsAndATickAlreadyPastIsALongPeriod()
    {
        // Timer::Start(unsigned) and IsExpired's m_nPeriod == 0 (timer.cpp:39-46, :167-172)
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var m = Map(cell, cell, Weapon());
        Assert.That(m.SendAway(key, 500, 500), Is.True);
        Assert.That(m.TickAway(500 + 1_000_000), Is.EqualTo(0));
        var n = Map(cell, cell, Weapon());
        Assert.That(n.SendAway(key, 400, 500), Is.True);
        Assert.That(n.TickAway(600), Is.EqualTo(0));
        Assert.That(n.TickAway(500 + 3_600_000), Is.EqualTo(0));
        Assert.That(n.TickAway(unchecked(500 - 100)), Is.EqualTo(1));   // the unsigned period ran out after the tick wrapped
    }

    [Test]
    public void AGroundCubeKeepsItsCollisionWhileAway()
    {
        // FUN_1410caf20 :3154 and FUN_1410c9db0 :3666: field44 1 (ground) keeps its collision group
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var ground = Weapon();
        ground.Kind = 1;
        Assert.That(Map(cell, cell, ground).AwayCollides(key), Is.True);
        var obj = Weapon();
        obj.Kind = 4;
        Assert.That(Map(cell, cell, obj).AwayCollides(key), Is.False);
    }

    [Test]
    public void TheAwayTickAllocatesNothing()
    {
        // every window builds the map again outside its count: a window run over the same map would tick an empty one
        CubeCellMap m = null;
        long Window()
        {
            m = new CubeCellMap();
            for (int i = 0; i < 20; i++) m.AddMapCube((i, 1, 0), new Vector3(i * 150f, 150f, 0f), Weapon());
            for (int i = 0; i < 20; i++) m.SendAway(CubeCell.Key(i, 1, 0), 1000 + i * 10, 0);
            m.TickAway(1);
            m.TickAway(1005);   // the first back, warms the list
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int t = 1006; t < 1300; t++) m.TickAway(t);
            return System.GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.Zero);
        Assert.That(m.AwayCount, Is.Zero);
        Assert.That(m.TickAway(5000), Is.Zero);
    }

    [Test]
    public void AGroundCubesReturnPlaysTheRegenerateEffectBeforeItsBack()
    {
        // FUN_1410c9db0 :3652-3658: field44 1 plays m_strCubeEffect, then the instance and IsVisible go on
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        foreach (var (kind, want) in new[] { (1, new[] { CubeChangeKind.Away, CubeChangeKind.Regenerate, CubeChangeKind.Back }),
                                             (4, new[] { CubeChangeKind.Away, CubeChangeKind.Back }) })
        {
            var t = Weapon();
            t.Kind = kind;
            var m = Map(cell, cell, t);
            var kinds = new List<CubeChangeKind>();
            m.Changed += c => { kinds.Add(c.Kind); Assert.That(c.Key, Is.EqualTo(key)); };
            m.SendAway(key, 100, 0);
            m.TickAway(100);
            Assert.That(kinds, Is.EqualTo(want), $"field44 {kind}");
        }
    }

    /// <summary>The effect m_strCubeEffect names (commonResource regenerate_Cube) is an effect the data has, on both sets.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheRegenerateEffectIsInTheData(string variable)
    {
        var packs = TestData.Packs(RcGap.Data(variable));
        string path = GameTables.Shared(packs, "en").CommonResource(CubeCellMap.RegenerateEffectKey);
        Assert.That(path, Is.Not.Null.And.Not.Empty);
        Assert.That(new Ms2.Formats.World.EffectTable(packs).Get(path), Is.Not.Null, path);
        TestContext.Out.WriteLine($"{variable} {CubeCellMap.RegenerateEffectKey}: {path}");
    }

    /// <summary>The effect m_strRemoveEffect names (commonResource remove_Cube), which a placed cube plays as it leaves
    /// (FUN_1410c1910), is an effect the data has, on both sets.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheRemoveEffectIsInTheData(string variable)
    {
        var packs = TestData.Packs(RcGap.Data(variable));
        string path = GameTables.Shared(packs, "en").CommonResource(CubeCellMap.RemoveEffectKey);
        Assert.That(path, Is.Not.Null.And.Not.Empty);
        Assert.That(new Ms2.Formats.World.EffectTable(packs).Get(path), Is.Not.Null, path);
        TestContext.Out.WriteLine($"{variable} {CubeCellMap.RemoveEffectKey}: {path}");
    }

    [Test]
    public void TheReturnPutsBackTheIsStaticAndTransparencyTheHideRead()
    {
        // FUN_1410caf20 :3151-3152 reads them into the timer; FUN_1410c9db0 :3648-3649 sets them back
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var m = Map(cell, cell, Weapon());
        m.SetStatic(key, true);
        m.SetTransparency(key, false);
        m.SendAway(key, 100, 0);
        m.SetStatic(key, false);
        m.SetTransparency(key, true);
        m.TickAway(100);
        Assert.That((m.StaticSet(key), m.TransparencySet(key)), Is.EqualTo(((bool?)true, (bool?)false)));
        // the entity's own values at the hide: a change while away is undone back to them
        var n = Map(cell, cell, Weapon());
        n.SendAway(key, 100, 0);
        n.SetStatic(key, true);
        n.SetTransparency(key, false);
        n.TickAway(100);
        Assert.That((n.StaticSet(key), n.TransparencySet(key)), Is.EqualTo(((bool?)null, (bool?)null)));
        // nothing without a cube
        n.SetStatic(key + 1, true);
        Assert.That(n.StaticSet(key + 1), Is.Null);
    }

    [Test]
    public void ARemovedCubeTakesItsAwayWithIt()
    {
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var t = Weapon();
        t.Kind = 1;
        // a kept remove: the cube and its timer go; the end of the timer brings nothing back
        var m = Map(cell, cell, t);
        m.SendAway(key, 100, 0);
        m.SetStatic(key, true);
        Assert.That(m.AwayKeys, Is.EquivalentTo(new[] { key }));
        Assert.That(m.RemoveCube(key, keep: true), Is.True);
        var kinds = new List<CubeChangeKind>();
        m.Changed += c => kinds.Add(c.Kind);
        Assert.That((m.IsAway(key), m.AwayCount, m.StaticSet(key)), Is.EqualTo((false, 0, (bool?)null)));
        Assert.That(m.TickAway(100), Is.Zero);
        Assert.That(kinds, Is.Empty);
        // a remove without keep rebuilds the map cube (FUN_1410c2610): a new entity, seen and pullable at once, not away
        var n = Map(cell, cell, t);
        n.SendAway(key, 100, 0);
        Assert.That(n.RemoveCube(key, keep: false), Is.True);
        Assert.That((n.IsAway(key), n.HasCubeAtKey(key), n.IsWeaponCube(key)), Is.EqualTo((false, true, true)));
        Assert.That(PullObjectWeapon.Find(false, 1, Pc, 0f, n), Is.EqualTo(key));
        n.Changed += c => kinds.Add(c.Kind);
        Assert.That(n.TickAway(100), Is.Zero);
        Assert.That(kinds, Is.Empty);
        // and it can go away again
        Assert.That(n.SendAway(key, 300, 200), Is.True);
    }

    [Test]
    public void AnAwayCubeIsNotReplaced()
    {
        // FUN_1410c4e20 finds the cube with GetCubeAtPoint, GetCubeByKey, which misses an away cube (:2756, :621-622)
        var cell = Near(Pc);
        int key = CubeCell.Key(cell);
        var m = Map(cell, cell, Weapon());
        var item = new CubeItemInfo { ItemId = 50200001 };
        m.SendAway(key, 100, 0);
        Assert.That(m.Replace(key, item, _ => true), Is.False);
        Assert.That(m.IsAway(key), Is.True);
        m.TickAway(100);
        Assert.That(m.Replace(key, item, _ => true), Is.True);
    }

    [TestCase(0x10, true), TestCase(0x1d, true), TestCase(0x1e, true), TestCase(0x20, true), TestCase(0x2f, true), TestCase(1, false), TestCase(0, false)]
    public void TheRefusedStatesAreTheSetThePickAndTheSendShare(int state, bool refused) =>
        Assert.That(PullObjectWeapon.RefusedState(state), Is.EqualTo(refused));

    // ---- the mouse pick (CMouseInteractWeaponObject::FindTarget, mouseinteract.cpp:674-700)

    [Test]
    public void TheMousePickHitsAVisibleWeaponCubeSphereAndHasNoRange()
    {
        var m = new CubeCellMap();
        m.AddMapCube((6, 6, 0), new Vector3(975f, 975f, 0f), Weapon());
        // a ray along +y through the sphere centre (the cell's corner 900, 900, 0 plus 75 up, mouseinteract.cpp:690-694) from far
        // away: no range test; the pick point is the cell's corner (GetWorldPosition), not the entity's position
        int key = MouseInteract.FindWeapon(m, new Vec3(900, -5000, 75), new Vec3(0, 1, 0), out var at);
        Assert.That(key, Is.EqualTo(CubeCell.Key(6, 6, 0)));
        Assert.That(at, Is.EqualTo(new Vec3(900, 900, 0)));
        // through the entity's position but 74 above the sphere's top: the sphere is the cell's, so it misses
        Assert.That(MouseInteract.FindWeapon(m, new Vec3(975, -5000, 224), new Vec3(0, 1, 0), out _), Is.EqualTo(-1));
        // beside the sphere: misses
        Assert.That(MouseInteract.FindWeapon(m, new Vec3(1500, -5000, 75), new Vec3(0, 1, 0), out _), Is.EqualTo(-1));
    }

    [Test]
    public void TheMousePickSkipsAHiddenOrGroupedWeaponCube()
    {
        var m = new CubeCellMap();
        m.AddMapCube((6, 6, 0), new Vector3(975f, 975f, 0f), Weapon(pullable: false));
        m.AddMapCube((6, 7, 0), new Vector3(975f, 1125f, 0f), Weapon(group: 2));
        Assert.That(MouseInteract.FindWeapon(m, new Vec3(900, -5000, 75), new Vec3(0, 1, 0), out _), Is.EqualTo(-1));
        Assert.That(MouseInteract.FindWeapon(null, new Vec3(900, -5000, 75), new Vec3(0, 1, 0), out _), Is.EqualTo(-1));
    }

    [Test, GameData]
    public void TheHintAndCaptionReadCommonString0x63c()
    {
        var t = GameTables.Shared(new PackSet(DataSets.Dir()), "en");
        Assert.That(t.Common(0x63c), Is.Not.Null.And.Not.Empty);
        Assert.That(MouseInteract.FixedHint(t, MousePick.WeaponObject), Is.EqualTo(t.Common(0x63c)));
    }

    // ---- the action key's order (normal map: gather 4, hold 6, taxi 8, pull 0xd, npc 0x11, interact 0x12)

    [Test]
    public void ThePullPollRunsAfterTheTaxiAndBeforeTheNpc()
    {
        bool polled = InteractKey.Poll(null, null, default, default, () => false, () => false, () => true,
            out bool npc, out bool onHold, out bool onTaxi, out bool onPull);
        Assert.That((polled, npc, onHold, onTaxi, onPull), Is.EqualTo((true, false, false, false, true)));

        InteractKey.Poll(null, null, default, default, () => false, () => true, () => true, out _, out onHold, out onTaxi, out onPull);
        Assert.That((onHold, onTaxi, onPull), Is.EqualTo((false, true, false)));

        InteractKey.Poll(null, null, default, default, () => true, () => true, () => true, out _, out onHold, out onTaxi, out onPull);
        Assert.That((onHold, onTaxi, onPull), Is.EqualTo((true, false, false)));

        Assert.That(InteractKey.Poll(null, null, default, default, () => false, () => false, () => false, out _, out _, out _, out onPull), Is.False);
        Assert.That(onPull, Is.False);
    }
}
