namespace Ms2.Ui.Hud;

/// <summary>HUD and own-PC hooks driven by <see cref="PlayArcadeHud"/> (CSceneStateGame::OnPlayArcade @0x141734e00, scenestategame.cpp:8208-8304).</summary>
public interface IPlayArcadeHudHost
{
    bool HasLocalPlayer { get; }
    /// <summary>UIMainPlayerInfo::SetHideReason (0x4e5f, @0x1419f1d10).</summary>
    void SetMainPlayerInfoHide(uint mask, bool show);
    /// <summary>CUIService::FUN_141add0b0(0x4e3d) / FUN_141add040(0x4e3d) on UIUpperHpBar.</summary>
    void SetUpperHpBarLoaded(bool loaded);
    /// <summary>CUIService::FUN_141add0b0(0x4e51) / FUN_141add040(0x4e51) on UIKillCount (0x4e51).</summary>
    void SetKillCountLoaded(bool loaded);
    /// <summary>CUIService::SetMovieLayerVisible (@0x141add1b0) on CommonDepth layer 8 (Damage).</summary>
    void SetMovieLayerVisible(int layer, bool visible);
    /// <summary>MyPC::vfunc_82 -> UIHudEntity::Entity::FUN_140f48dc0(0) + vfunc_3() (own name tag hidden).</summary>
    void SetOwnNameTagHidden(bool hidden);
    /// <summary>RefreshHpBar(pPC->GetObjectId()) on UIHpBar (0x4e36).</summary>
    void RefreshOwnHpBar();
    /// <summary>MyPC::vfunc_22(ZERO) (@0x1415213b0, scenestategame.cpp:8301).</summary>
    void ZeroOwnMotion();
    /// <summary>PCBase::AddStateFlags / RemoveStateFlags (@0x14166cce0 / @0x14166cd70, scenestategame.cpp:8298, 8302).</summary>
    void SetOwnStateFlags(uint flags, bool on);
}

/// <summary>
/// CSceneStateGame::OnPlayArcade (@0x141734e00, scenestategame.cpp:8208-8304): mode 0 hides the combat HUD
/// (UIMainPlayerInfo hide reason 2, UIUpperHpBar 0x4e3d, UIKillCount 0x4e51, movie layer 8 Damage, own PC name tag
/// vfunc_82, and own HP bar RefreshHpBar); mode 14 toggles own PC state flag 0x200 (zeroing motion when locking).
/// </summary>
public sealed class PlayArcadeHud
{
    /// <summary>UIMainPlayerInfo::SetHideReason mask (scenestategame.cpp:8229).</summary>
    public const uint MainPlayerInfoHideMask = MainPlayerInfoController.ArcadeHideReason;
    /// <summary>CUIService::SetMovieLayerVisible(8, false) (scenestategame.cpp:8232).</summary>
    public const int HiddenMovieLayer = CommonDepth.Damage;
    /// <summary>PCBase::AddStateFlags / RemoveStateFlags bit for PlayArcade mode 14 (scenestategame.cpp:8298, 8302).</summary>
    public const uint InputLockStateFlag = 0x200;

    /// <summary>True once mode 0 has hidden the HUD until restored on field exit/leave/disconnect.</summary>
    public bool HudHidden { get; private set; }
    /// <summary>True once mode 14 has locked own-PC input with flag 0x200 until unlocked or restored.</summary>
    public bool InputLocked { get; private set; }

    /// <summary>Mode 0 (Start, scenestategame.cpp:8227-8247): hides main player info, upper HP bar, kill count,
    /// damage layer (8), and for the local player hides its name tag and refreshes its HP bar.</summary>
    public void OnStart(IPlayArcadeHudHost host)
    {
        if (host == null) return;
        HudHidden = true;
        host.SetMainPlayerInfoHide(MainPlayerInfoHideMask, false);
        host.SetUpperHpBarLoaded(false);
        host.SetKillCountLoaded(false);
        host.SetMovieLayerVisible(HiddenMovieLayer, false);
        if (host.HasLocalPlayer)
        {
            host.SetOwnNameTagHidden(true);
            host.RefreshOwnHpBar();
        }
    }

    /// <summary>Mode 14 (Input, scenestategame.cpp:8291-8304): unlocks (removes 0x200) when <paramref name="on"/> is true,
    /// or zeroes motion and locks (adds 0x200) when false.</summary>
    public void OnInputMode(bool on, IPlayArcadeHudHost host)
    {
        if (host == null || !host.HasLocalPlayer) return;
        if (on)
        {
            InputLocked = false;
            host.SetOwnStateFlags(InputLockStateFlag, false);
        }
        else
        {
            InputLocked = true;
            host.ZeroOwnMotion();
            host.SetOwnStateFlags(InputLockStateFlag, true);
        }
    }

    /// <summary>Restores any combat HUD elements hidden by mode 0 and clears mode 14 flag 0x200 on field leave,
    /// disconnect, or scene unload (CUIService::FUN_141ada800, uiservice.cpp:805-829).</summary>
    public void Restore(IPlayArcadeHudHost host)
    {
        if (host == null) return;
        if (HudHidden)
        {
            HudHidden = false;
            host.SetMainPlayerInfoHide(MainPlayerInfoHideMask, true);
            host.SetUpperHpBarLoaded(true);
            host.SetKillCountLoaded(true);
            host.SetMovieLayerVisible(HiddenMovieLayer, true);
            host.SetOwnNameTagHidden(false);
        }
        if (InputLocked)
        {
            InputLocked = false;
            if (host.HasLocalPlayer) host.SetOwnStateFlags(InputLockStateFlag, false);
        }
    }
}
