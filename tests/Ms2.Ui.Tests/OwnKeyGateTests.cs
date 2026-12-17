using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Unk_PCMove::FUN_141683ef0 (@0x141683ef0, unit_141682f80.cpp:495-518) as the own key reads ask it
/// (<see cref="InputBlock.OwnKeysBlocked"/>), against <see cref="MoveGate.Passes"/>: every term, the dead (:504) and cube
/// mode 1 (:513-514) ones included; the construction guide's and the mount's reads keep the dead term, and the guide's leaves
/// the own pc's cube mode 1 out.
/// </summary>
[NonParallelizable]   // sets process-wide hooks the product reads (InputBlock.Own*)
public class OwnKeyGateTests
{
    Func<bool> savedDead, savedCube, savedStunned, savedCamera;
    Func<uint> savedFlags;
    bool savedTyping;

    [SetUp]
    public void SetUp()
    {
        (savedDead, savedCube, savedStunned, savedCamera, savedFlags, savedTyping) =
            (InputBlock.OwnDead, InputBlock.OwnCubeMode1, InputBlock.OwnStunned, InputBlock.OwnCameraAllowsMove, InputBlock.OwnStateFlags, InputBlock.TypingGame);
    }

    [TearDown]
    public void TearDown()
    {
        (InputBlock.OwnDead, InputBlock.OwnCubeMode1, InputBlock.OwnStunned, InputBlock.OwnCameraAllowsMove, InputBlock.OwnStateFlags, InputBlock.TypingGame) =
            (savedDead, savedCube, savedStunned, savedCamera, savedFlags, savedTyping);
    }

    void Set(bool dead, bool held, uint flags, bool stunned, bool cube1, bool camera)
    {
        InputBlock.OwnDead = () => dead;
        InputBlock.TypingGame = held;
        InputBlock.OwnStateFlags = () => flags;
        InputBlock.OwnStunned = () => stunned;
        InputBlock.OwnCubeMode1 = () => cube1;
        InputBlock.OwnCameraAllowsMove = () => camera;
    }

    [Test]
    public void TheOwnKeyReadsAskEveryTermOfTheMoveGate()
    {
        for (int m = 0; m < 64; m++)
        {
            bool dead = (m & 1) != 0, held = (m & 2) != 0, stunned = (m & 8) != 0, cube1 = (m & 16) != 0, camera = (m & 32) == 0;
            uint flags = (m & 4) != 0 ? KeyInputLayers.MoveStateFlag : 0u;
            Set(dead, held, flags, stunned, cube1, camera);
            bool passes = MoveGate.Passes(dead, held, flags, stunned, cube1 ? 1 : 0, camera);
            Assert.That(InputBlock.OwnKeysBlocked, Is.EqualTo(!passes), $"own keys, terms {m:b6}");
            Assert.That(InputBlock.ClickedKeyBlocked, Is.EqualTo(!passes), $"clicked key and click move, terms {m:b6}");
        }
    }

    [Test]
    public void TheGuideReadsTheKeysInCubeMode1ButNotWhenTheOwnPcIsDead()
    {
        Set(false, false, 0, false, true, true);
        Assert.That((InputBlock.OwnKeysBlocked, InputBlock.GuideKeysBlocked), Is.EqualTo((true, false)), "cube mode 1: the guide takes the keys");
        Set(true, false, 0, false, true, true);
        Assert.That(InputBlock.GuideKeysBlocked, Is.True, "the local pc's death holds the guide's keys (:504)");
        Set(false, false, 0, false, true, false);
        Assert.That(InputBlock.GuideKeysBlocked, Is.True, "the camera term is asked for every owner (:515)");
        Set(false, true, 0, false, true, true);
        Assert.That(InputBlock.GuideKeysBlocked, Is.True, "held input");
    }

    [Test]
    public void TheMountsKeysReadNothingWhileTheOwnPcIsDead()
    {
        Set(false, false, 0, false, false, true);
        Assert.That(InputBlock.RideeKeysBlocked, Is.False);
        Set(true, false, 0, false, false, true);
        Assert.That(InputBlock.RideeKeysBlocked, Is.True);
    }
}
