using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CSceneStateGame::OnPlayArcade (@0x141734e00, scenestategame.cpp:8208-8304): mode 0 HUD hiding
/// (UIMainPlayerInfo hide reason 2, UIUpperHpBar 0x4e3d, UIKillCount 0x4e51, movie layer 8, own name tag vfunc_82,
/// and own HP bar RefreshHpBar) and mode 14 own-PC state flag 0x200.
/// </summary>
[TestFixture]
public sealed class PlayArcadeHudTests
{
    sealed class FakeHost : IPlayArcadeHudHost
    {
        public bool HasLocalPlayer { get; set; } = true;
        public uint StateFlags { get; private set; }
        public readonly List<string> Calls = new();

        public void SetMainPlayerInfoHide(uint mask, bool show) => Calls.Add($"main:{mask}:{show}");
        public void SetUpperHpBarLoaded(bool loaded) => Calls.Add($"upperHp:{loaded}");
        public void ResetKillCount() => Calls.Add("killCount:reset");
        public void SetMovieLayerVisible(int layer, bool visible) => Calls.Add($"layer:{layer}:{visible}");
        public void SetOwnNameTagHidden(bool hidden) => Calls.Add($"nameTag:{hidden}");
        public void RefreshOwnHpBar() => Calls.Add("hpBar:refresh");
        public void ZeroOwnMotion() => Calls.Add("zeroMotion");
        public void SetOwnStateFlags(uint flags, bool on)
        {
            if (on) StateFlags |= flags;
            else StateFlags &= ~flags;
            Calls.Add($"flag:0x{flags:x}:{on}");
        }
    }

    [Test]
    public void Mode0StartHidesHudInClientOrderAndRestoreRevertsIt()
    {
        var hud = new PlayArcadeHud();
        var host = new FakeHost();

        hud.OnStart(host);

        Assert.That(hud.HudHidden, Is.True);
        Assert.That(host.Calls, Is.EqualTo(new[]
        {
            "main:2:False",
            "upperHp:False",
            "killCount:reset",
            "layer:8:False",
            "nameTag:True",
            "hpBar:refresh",
        }));

        host.Calls.Clear();
        hud.Restore(host);

        Assert.That(hud.HudHidden, Is.False);
        Assert.That(host.Calls, Is.EqualTo(new[]
        {
            "main:2:True",
            "upperHp:True",
            "layer:8:True",
            "nameTag:False",
            "flag:0x200:False",
        }));

        // Restoring again is a no-op.
        host.Calls.Clear();
        hud.Restore(host);
        Assert.That(host.Calls, Is.Empty);
    }

    [Test]
    public void Mode0WithoutLocalPlayerSkipsPcParts()
    {
        var hud = new PlayArcadeHud();
        var host = new FakeHost { HasLocalPlayer = false };

        hud.OnStart(host);

        Assert.That(host.Calls, Is.EqualTo(new[]
        {
            "main:2:False",
            "upperHp:False",
            "killCount:reset",
            "layer:8:False",
        }));
    }

    [Test]
    public void Mode14LocksWithZeroMotionAndFlag0x200ThenUnlocks()
    {
        var host = new FakeHost();

        PlayArcadeHud.OnInputMode(false, host);
        Assert.That(host.Calls, Is.EqualTo(new[] { "zeroMotion", "flag:0x200:True" }));
        Assert.That(host.StateFlags, Is.EqualTo(0x200u));
        Assert.That(MoveGate.CanAct(host.StateFlags), Is.False);

        host.Calls.Clear();
        PlayArcadeHud.OnInputMode(true, host);
        Assert.That(host.Calls, Is.EqualTo(new[] { "flag:0x200:False" }));
        Assert.That(host.StateFlags, Is.EqualTo(0u));
        Assert.That(MoveGate.CanAct(host.StateFlags), Is.True);
    }

    [Test]
    public void Mode14WithoutLocalPlayerDoesNothing()
    {
        var host = new FakeHost { HasLocalPlayer = false };
        PlayArcadeHud.OnInputMode(false, host);
        PlayArcadeHud.OnInputMode(true, host);
        Assert.That(host.Calls, Is.Empty);
    }

    [Test]
    public void HudSceneMinigamesWiresPlayArcadeHud()
    {
        string root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        string cs = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.Minigames.cs"));
        Assert.That(cs, Does.Contain("playArcadeHud.OnStart("));
        Assert.That(cs, Does.Contain("PlayArcadeHud.OnInputMode("));
        Assert.That(cs, Does.Not.Contain("player state flag 0x200 are engine plumbing"));
    }
}
