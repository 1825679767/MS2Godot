using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The lapenshard shield bar (UILapenshardShieldBar, 0x4f73) under the target bar: the target's shield effect with a uiType
/// loads it (SetBuff's vfunc_2) and its vfunc_3 unloads it. The target bar's hits and removes and the npcs' lists drive it
/// (<see cref="LapenshardShieldBarController"/>).
/// </summary>
public partial class HudScene
{
    LapenshardShieldBarController lapenshardBar;
    MovieDialog lapenshardBarMovie;

    /// <summary>Made with the target bar, which it is placed under and which hands it the hit actor's shield effect.</summary>
    void LapenshardShieldBarPane()
    {
        if (TargetBar == null) return;
        lapenshardBar ??= new LapenshardShieldBarController
        {
            NowMs = () => (uint)Time.GetTicksMsec(),
            ServerTick = () => unchecked((uint)(Net.LiveSession.Instance?.ServerTick ?? 0)),
            HasLocalPlayer = () => hudModel is { HasLocalPlayer: true },
            OpenRequested = OpenLapenshardBar,
            CloseRequested = CloseLapenshardBar,
            SkillMessage = (skill, msg) => EnsureRewardNotify().ShowSkillMessage(skill, msg, 1),
            RewardComplete = () => rewardNotify?.RewardComplete(),
            SlotWorld = RefreshSlotWorld,
        };
        lapenshardBar.UpperHpBar = TargetBar;
        TargetBar.Lapenshard = lapenshardBar;
        TargetBar.ShieldOf = id => Net.LiveSession.Instance?.BuffsOf(id)?.ShieldBuff;
    }

    /// <summary>vfunc_2 on 0x4f73: its movie loaded when it is not.</summary>
    void OpenLapenshardBar()
    {
        if (lapenshardBarMovie != null) return;
        lapenshardBarMovie = new MovieDialog(assets, lapenshardBar, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(lapenshardBarMovie);
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 on 0x4f73: its movie unloaded.</summary>
    void CloseLapenshardBar()
    {
        if (lapenshardBarMovie == null) return;
        lapenshardBarMovie.Host.Unload();
        lapenshardBarMovie.QueueFree();
        lapenshardBarMovie = null;
    }

    /// <summary>UILapenshardShieldBar::vfunc_15 while its movie is loaded.</summary>
    void LapenshardShieldBarTick()
    {
        if (lapenshardBarMovie != null) lapenshardBar?.Process();
    }
}
