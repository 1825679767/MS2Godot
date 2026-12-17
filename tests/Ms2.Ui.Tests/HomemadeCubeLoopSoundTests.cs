using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CHomemadeCubeObject::vfunc_4 / vfunc_11 / ~CHomemadeCubeObject / FUN_141229120 / vfunc_17
/// (functioncubeobject.cpp:1183-1218, :1319-1407, :1635-1646, :1729-1740),
/// CFunctionCubeService::FUN_141232260 (:2925-2934), CSceneStateGame::OnMastery (scenestategame.cpp:3987-3988),
/// and CFunctionCubeService::FindNearestCubeOfKind (:2726-2753) for SmartPush auto-breeding/farming (smartpush.cpp:1261-1320).
/// </summary>
[DataFixture]
public sealed class HomemadeCubeLoopSoundTests
{
    sealed class FakeSounds : ICubeSounds
    {
        int nextHandle = 1;
        public readonly Dictionary<int, (string Effect, Vector3 At)> Active = new();
        public readonly List<string> Events = new();

        public int Play(string effect, Vector3 at)
        {
            int h = nextHandle++;
            Active[h] = (effect, at);
            Events.Add($"play:{h}:{effect}");
            return h;
        }

        public void Stop(int handle)
        {
            Active.Remove(handle);
            Events.Add($"stop:{handle}");
        }
    }

    static ObjectData MakeHomemadeObject(int controlType, string reactableEffect = "fx_reactable.nif",
        string state0Effect = "fx_state0.nif", int defaultState = 0, int recipeId = 60000011,
        int stateChangeAction = 1, int stateChangePermission = 0)
    {
        var d = new ObjectData();
        d.Cube.Enabled = true;
        d.Cube.ControlType = controlType;
        d.Cube.StateChangeAction = stateChangeAction;
        d.Cube.DefaultState = defaultState;
        d.Cube.RecipeId = recipeId;
        d.Cube.StateChangePermission = stateChangePermission;
        d.Cube.ReactableEffect = reactableEffect;
        d.Cube.Effects[0] = state0Effect;
        return d;
    }

    [Test]
    public void MasteryEventsFlagsHomemadeCubeSoundsOnlyForBreeding5AndFarming6()
    {
        Assert.That(MasteryEvents.OnExpChanged(5, false).HomemadeCubeSounds, Is.True);
        Assert.That(MasteryEvents.OnExpChanged(6, false).HomemadeCubeSounds, Is.True);
        Assert.That(MasteryEvents.OnExpChanged(5, true).FieldObjects, Is.EqualTo(6));
        Assert.That(MasteryEvents.OnExpChanged(6, true).FieldObjects, Is.EqualTo(6));

        foreach (int other in new[] { 1, 2, 3, 4, 7, 8, 9, 10, 0xb })
            Assert.That(MasteryEvents.OnExpChanged(other, true).HomemadeCubeSounds, Is.False, $"type {other} must not trigger homemade cube sound refresh");
    }

    [Test]
    public void CanPlayHomemadeLoopSoundEnforcesAllFun141229120Gates()
    {
        var cubes = new FunctionCubes();
        var farm = cubes.Place(10, 5, MakeHomemadeObject(8, stateChangePermission: 1), itemId: 50400191, owner: 100L, Vector3.Zero);
        var sw = cubes.Place(11, 5, MakeHomemadeObject(3), itemId: 50400001, owner: 100L, Vector3.Zero);

        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(farm, hasPlayer: true, designMode: false, accountId: 100L, masteryExp: 200, requiredMastery: 100), Is.True);
        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(farm, hasPlayer: false, designMode: false, accountId: 100L, masteryExp: 200, requiredMastery: 100), Is.False, "no player");
        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(farm, hasPlayer: true, designMode: true, accountId: 100L, masteryExp: 200, requiredMastery: 100), Is.False, "design mode");
        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(farm, hasPlayer: true, designMode: false, accountId: 999L, masteryExp: 200, requiredMastery: 100), Is.False, "owner-only permission");
        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(farm, hasPlayer: true, designMode: false, accountId: 100L, masteryExp: 99, requiredMastery: 100), Is.False, "lack mastery");
        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(sw, hasPlayer: true, designMode: false, accountId: 100L, masteryExp: 200, requiredMastery: 0), Is.False, "non-homemade kind 3");

        FunctionCubes.SetState(farm, 1, false);
        Assert.That(FunctionCubes.CanPlayHomemadeLoopSound(farm, hasPlayer: true, designMode: false, accountId: 100L, masteryExp: 200, requiredMastery: 100), Is.False, "state 1 cooldown");
    }

    [Test]
    public void LoopSoundLifecycleMatchesVfunc4Vfunc11RemoveAndSoundsSwap()
    {
        var cubes = new FunctionCubes();
        uint breedingExp = 50, farmingExp = 50;
        const uint required = 100;
        bool hasPlayer = true, designMode = false;
        long accountId = 100L;

        cubes.HomemadeLoopSoundAllowed = c => FunctionCubes.CanPlayHomemadeLoopSound(
            c, hasPlayer, designMode, accountId, c.MasteryType == 5 ? breedingExp : farmingExp, required);

        var s1 = new FakeSounds();
        cubes.Sounds = s1;

        var breed = cubes.Place(1, 5, MakeHomemadeObject(7, "fx_breed_ready.nif", "fx_breed_s0.nif", defaultState: 0), 50400159, 100L, new Vector3(150, 0, 0));
        var farm = cubes.Place(2, 5, MakeHomemadeObject(8, "fx_farm_ready.nif", "fx_farm_s0.nif", defaultState: 2), 50400191, 100L, new Vector3(300, 0, 0));
        var other = cubes.Place(3, 5, MakeHomemadeObject(3, "fx_ignored.nif", "fx_other_s0.nif", defaultState: 0), 50400001, 100L, new Vector3(450, 0, 0));

        // Mastery below required: neither homemade cube plays its loop sound; non-homemade never plays it.
        Assert.That(breed.LoopSoundHandle, Is.EqualTo(0));
        Assert.That(farm.LoopSoundHandle, Is.EqualTo(0));
        Assert.That(other.LoopSoundHandle, Is.EqualTo(0));

        // Mastery 5 (breeding) reaches required -> RefreshHomemadeSounds (FUN_141232260) starts breeding loop sound only.
        breedingExp = 100;
        cubes.RefreshHomemadeSounds();
        Assert.That(breed.LoopSound, Is.EqualTo("fx_breed_ready.nif"));
        Assert.That(breed.LoopSoundHandle, Is.GreaterThan(0));
        Assert.That(s1.Active.ContainsKey(breed.LoopSoundHandle), Is.True);
        Assert.That(farm.LoopSoundHandle, Is.EqualTo(0));
        Assert.That(other.LoopSoundHandle, Is.EqualTo(0));

        // Mastery 6 (farming) reaches required -> RefreshHomemadeSounds starts farming loop sound and restarts breeding cleanly without leaking old handle.
        int oldBreedHandle = breed.LoopSoundHandle;
        farmingExp = 100;
        cubes.RefreshHomemadeSounds();
        Assert.That(s1.Active.ContainsKey(oldBreedHandle), Is.False, "old handle stopped on vfunc_4 refresh");
        Assert.That(breed.LoopSoundHandle, Is.GreaterThan(0));
        Assert.That(farm.LoopSound, Is.EqualTo("fx_farm_ready.nif"));
        Assert.That(farm.LoopSoundHandle, Is.GreaterThan(0));

        // State change to 1 (cooldown) via vfunc_11 stops loop sound; state change to 2 restarts it.
        int farmBeforeState1 = farm.LoopSoundHandle;
        cubes.Apply(new FunctionCubeState(farm.Id, 1, false));
        Assert.That(farm.LoopSoundHandle, Is.EqualTo(0));
        Assert.That(farm.LoopSound, Is.EqualTo(""));
        Assert.That(s1.Active.ContainsKey(farmBeforeState1), Is.False);

        cubes.Apply(new FunctionCubeState(farm.Id, 2, false));
        Assert.That(farm.LoopSoundHandle, Is.GreaterThan(0));
        Assert.That(farm.LoopSound, Is.EqualTo("fx_farm_ready.nif"));

        // Swapping Sounds stops every handle on old service and replays on new service.
        var s2 = new FakeSounds();
        cubes.Sounds = s2;
        Assert.That(s1.Active, Is.Empty, "all old sound + loop sound handles stopped on Sounds swap");
        Assert.That(s2.Active.ContainsKey(breed.LoopSoundHandle), Is.True);
        Assert.That(s2.Active.ContainsKey(farm.LoopSoundHandle), Is.True);

        // Removing cube (~CHomemadeCubeObject) stops its loop sound handle.
        int breedHandleOnS2 = breed.LoopSoundHandle;
        Assert.That(cubes.Remove(breed.Id), Is.True);
        Assert.That(s2.Active.ContainsKey(breedHandleOnS2), Is.False);

        // Clearing Sounds to null stops all remaining loop sounds.
        cubes.Sounds = null;
        Assert.That(s2.Active, Is.Empty);
        Assert.That(farm.LoopSoundHandle, Is.EqualTo(0));
    }

    [Test]
    public void FindNearestCubeOfKindMatchesSmartPushAutoFunctionCubeObject()
    {
        var cubes = new FunctionCubes();
        var breedNearOtherOwner = cubes.Place(1, 5, MakeHomemadeObject(7, recipeId: 50000001, stateChangePermission: 1), 50400159, owner: 999L, new Vector3(40, 0, 0));
        var breedOwnFar = cubes.Place(2, 5, MakeHomemadeObject(7, recipeId: 50000002, stateChangePermission: 1), 50400159, owner: 100L, new Vector3(400, 0, 0));
        var breedOwnNear = cubes.Place(3, 5, MakeHomemadeObject(7, recipeId: 50000003, stateChangePermission: 1), 50400159, owner: 100L, new Vector3(120, 0, 0));
        var farmOwnNear = cubes.Place(4, 5, MakeHomemadeObject(8, recipeId: 60000011, stateChangePermission: 0), 50400191, owner: 100L, new Vector3(80, 0, 0));

        Assert.That(breedNearOtherOwner, Is.Not.Null);
        Assert.That(breedOwnFar, Is.Not.Null);

        // Breeding (kind 7) skips owner-only cube of 999 and out-of-range 400, returns breedOwnNear (120).
        var foundBreed = cubes.FindNearestCubeOfKind(Vector3.Zero, 300f, ownerAccountId: 100L, kind: 7);
        Assert.That(foundBreed, Is.SameAs(breedOwnNear));

        // Farming (kind 8) returns farmOwnNear (80).
        var foundFarm = cubes.FindNearestCubeOfKind(Vector3.Zero, 300f, ownerAccountId: 100L, kind: 8);
        Assert.That(foundFarm, Is.SameAs(farmOwnNear));

        // Out of range returns null.
        Assert.That(cubes.FindNearestCubeOfKind(Vector3.Zero, 50f, ownerAccountId: 100L, kind: 8), Is.Null);
    }

    [Test]
    public void RefreshAndFindNearestCubeOfKindAllocateZeroBytes()
    {
        var cubes = new FunctionCubes();
        cubes.HomemadeLoopSoundAllowed = _ => true;
        cubes.Place(1, 5, MakeHomemadeObject(7, "fx_breed.nif"), 50400159, 100L, new Vector3(100, 0, 0));
        cubes.Place(2, 5, MakeHomemadeObject(8, "fx_farm.nif"), 50400191, 100L, new Vector3(120, 0, 0));

        cubes.RefreshHomemadeSounds();
        cubes.FindNearestCubeOfKind(Vector3.Zero, 300f, 100L, 7);

        long refreshBytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++) cubes.RefreshHomemadeSounds();
        });
        long findBytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                if (cubes.FindNearestCubeOfKind(Vector3.Zero, 300f, 100L, 7) == null) Assert.Fail();
            }
        });
        Assert.That(refreshBytes, Is.Zero, "RefreshHomemadeSounds must allocate 0 bytes");
        Assert.That(findBytes, Is.Zero, "FindNearestCubeOfKind must allocate 0 bytes");
    }

    [Test]
    public void GameWiringHooksMastery5And6AndSmartPushFunctionCubes()
    {
        string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        string masteryCs = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.Mastery.cs"));
        string liveCs = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.cs"));
        string hudCs = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.cs"));

        Assert.That(masteryCs, Does.Contain("if (u.HomemadeCubeSounds) live?.RefreshHomemadeCubeSounds();"));
        Assert.That(liveCs, Does.Contain("BindHomemadeLoopSounds(cubeCells.Functions);"));
        Assert.That(liveCs, Does.Contain("RefreshHomemadeCubeSounds();"));
        Assert.That(hudCs, Does.Contain("FindNearbyFunctionCubeRecipe ="));
    }

    [Test]
    [GameData]
    public void RealDataHomemadeCubesCarryReactableEffectAndToggleLoopSound()
    {
        var packs = TestData.Packs(DataSets.Dir());
        int breedingCount = 0, farmingCount = 0, withFxCount = 0;
        ObjectData sampleWithFx = null, sampleHomemade = null;

        foreach (string entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("object/", StringComparison.Ordinal) || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
            if (!uint.TryParse(Path.GetFileNameWithoutExtension(entry), out uint objId)) continue;
            var obj = ObjectData.Load(packs, objId);
            if (obj == null || !obj.Cube.Enabled || obj.Cube.ControlType is not (7 or 8)) continue;
            if (obj.Cube.ControlType == 7) breedingCount++; else farmingCount++;
            sampleHomemade ??= obj;
            if (!string.IsNullOrEmpty(obj.Cube.ReactableEffect))
            {
                withFxCount++;
                sampleWithFx ??= obj;
            }
        }

        TestContext.Progress.WriteLine($"{DataSets.Name}: breeding={breedingCount}, farming={farmingCount}, withReactableEffect={withFxCount}, sampleFx={sampleWithFx?.Cube.ReactableEffect ?? "(none)"}");
        Assert.That(breedingCount, Is.GreaterThan(0), "expected breeding cubes in data");
        Assert.That(farmingCount, Is.GreaterThan(0), "expected farming cubes in data");

        var cubes = new FunctionCubes();
        var sounds = new FakeSounds();
        bool allowed = false;
        cubes.HomemadeLoopSoundAllowed = _ => allowed;
        cubes.Sounds = sounds;

        var objToTest = sampleWithFx ?? sampleHomemade;
        var c = cubes.Place(1, 5, objToTest, 50400191, 100L, new Vector3(150, 150, 150));
        cubes.Apply(new FunctionCubeState(c.Id, 2, false));
        Assert.That(c.LoopSoundHandle, Is.EqualTo(0));

        allowed = true;
        cubes.RefreshHomemadeSounds();
        if (sampleWithFx != null)
        {
            Assert.That(c.LoopSound, Is.EqualTo(sampleWithFx.Cube.ReactableEffect));
            Assert.That(c.LoopSoundHandle, Is.GreaterThan(0));
            Assert.That(sounds.Active.ContainsKey(c.LoopSoundHandle), Is.True);
        }
        else
        {
            Assert.That(c.LoopSound, Is.EqualTo(""));
            Assert.That(c.LoopSoundHandle, Is.EqualTo(0));
        }
    }
}
