using System;
using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The local player's fishing tile preview square (Unk_FishLine, CFishingGuideObject + 0xda8,
/// fishingmanager.cpp:277-448, cubecraft_1.cpp:1001-1016):
/// <list type="bullet">
/// <item>CFishingGuideObject::vfunc_127 (@0x1410a4720, cubecraft_1.cpp:1001-1005) creates the CNifCubeGuide only for
/// MyPC (class 0x6200004) at the float's position, selecting <see cref="EnabledKey"/> when
/// <see cref="HasFishAt"/> is non-zero (CFishingManager::FUN_140cdb110 @0x140cdb110, fishingmanager.cpp:846-854) and
/// <see cref="DisabledKey"/> otherwise (Unk_FishLine::CreateGuide @0x140cd7eb0, :277-293, without the 0.5 alpha
/// ConstructionGuide sets).</item>
/// <item>Unk_FishLine::Update (@0x140cd80d0, fishingmanager.cpp:322-364) snaps the float's position onto its target
/// cell via <see cref="CursorCellPosition"/> (FUN_1410b7ba0(pos, 0, 10, 0) + GetCellPosition). When the snapped cell
/// differs from the cursor's current translation, it plays <see cref="CursorSound"/> and starts a 200 ms ease-out
/// slide (<see cref="CubeGuide.Slide"/>, Unk_EaseOut::Evaluate @0x140cd8c20).</item>
/// <item>When the slide finishes (:336-344), it reports landing so the host can spawn the size-class bound effect
/// (FUN_140cd8740 @0x140cd8740, :392-423, <see cref="BoundEffectKey"/>) at <c>landedPos - (0, 0, 75)</c> and re-checks
/// <see cref="HasFishAt"/> (FUN_140cd89c0 @0x140cd89c0, :427-436) to swap enabled/disabled models when needed.</item>
/// </list>
/// Value type; zero per-frame allocations.
/// </summary>
public struct FishingCursorPose
{
    [Flags]
    public enum Change : byte
    {
        None = 0,
        /// <summary>Shown or hidden (own fishing guide appeared or disappeared).</summary>
        Shown = 1,
        /// <summary>Switched between <see cref="EnabledKey"/> and <see cref="DisabledKey"/>.</summary>
        Model = 2,
        /// <summary>Cursor position (<see cref="At"/>) changed (initial placement or slide frame).</summary>
        Move = 4,
    }

    /// <summary>CommonResource keys of the enabled and disabled fishing cursor NIFs (commonresource.cpp:208-209).</summary>
    public const string EnabledKey = "FISHING_CURSOR_ENABLED", DisabledKey = "FISHING_CURSOR_DISABLED";
    /// <summary>System sound played when the fishing cursor slides to a new cell (fishingmanager.cpp:95, :360).</summary>
    public const string CursorSound = "System_Fishing_Cursor_01";
    /// <summary>CommonResource keys of the 4 fish size-class bound effects (commonresource.cpp:218-221, fishingmanager.cpp:417).</summary>
    public static readonly string[] BoundEffectKeys =
    {
        "FISH_BOUND_EFFECT_SMALL",
        "FISH_BOUND_EFFECT_MEDIUM",
        "FISH_BOUND_EFFECT_LARGE",
        "FISH_BOUND_EFFECT_BIG_FISH",
    };

    /// <summary>CommonResource key for a fish size class 0..3 (Unk_FishLine::FUN_140cd8740, :413-417); null for 4 / invalid.</summary>
    public static string BoundEffectKey(int sizeClass) =>
        (uint)sizeClass < (uint)BoundEffectKeys.Length ? BoundEffectKeys[sizeClass] : null;

    /// <summary>Whether the fishing tile cursor is currently active (own fishing guide exists).</summary>
    public bool Active;
    /// <summary>Whether the cursor shows <see cref="EnabledKey"/> (true) or <see cref="DisabledKey"/> (false).</summary>
    public bool Enabled;
    /// <summary>Current cursor translation in MS2 coordinates (Z-up).</summary>
    public Vector3 At;
    /// <summary>Slide destination cell in MS2 coordinates.</summary>
    public Vector3 Target;
    Vector3 from;
    long flyStartMs;
    /// <summary>Whether the 200 ms ease-out slide to <see cref="Target"/> is currently running.</summary>
    public bool Flying;

    /// <summary>Unk_FishLine::Update (:351-354): CubeMapInformationService::FUN_1410b7ba0(pos, 0, 10, 0) followed by
    /// GetCellPosition (@0x1410b7a20).</summary>
    public static Vector3 CursorCellPosition(Vector3 guidePos) =>
        CubeCell.Position(CubeCell.InFrontOf(guidePos, 0f, 10f, 0));

    /// <summary>CFishingManager::FUN_140cdb110 (@0x140cdb110, fishingmanager.cpp:846-854) on <c>pos - (0, 0, 75)</c>:
    /// true when a fishing cube with non-zero FishId exists at the cell below <paramref name="pos"/>.</summary>
    public static bool HasFishAt(FishingState fishing, Vector3 pos)
    {
        if (fishing == null) return false;
        int key = CubeCell.Key(new Vector3(pos.X, pos.Y, pos.Z - FishingState.FloatDrop));
        return fishing.Cubes.TryGetValue(key, out var cube) && cube.FishId != 0;
    }

    /// <summary>CommonResource key for the current <see cref="Enabled"/> state.</summary>
    public string ResourceKey => Enabled ? EnabledKey : DisabledKey;

    /// <summary>Advances the fishing cursor one frame. Allocates 0 bytes.</summary>
    public Change Step(Vector3? ownGuidePos, FishingState fishing, long nowMs,
        out bool playCursorSound, out bool landed, out Vector3 landedPos)
    {
        playCursorSound = false;
        landed = false;
        landedPos = default;

        if (ownGuidePos is not { } guidePos)
        {
            if (!Active) return Change.None;
            Active = false;
            Flying = false;
            return Change.Shown;
        }

        if (!Active)
        {
            Active = true;
            Flying = false;
            At = guidePos;
            Target = guidePos;
            Enabled = HasFishAt(fishing, guidePos);
            return Change.Shown | Change.Model | Change.Move;
        }

        var change = Change.None;
        if (Flying)
        {
            long elapsed = nowMs - flyStartMs;
            At = CubeGuide.Slide(from, Target, elapsed);
            change |= Change.Move;
            if (elapsed >= CubeGuide.SlideMs)
            {
                Flying = false;
                At = Target;
                landed = true;
                landedPos = Target;
                bool nextEnabled = HasFishAt(fishing, Target);
                if (nextEnabled != Enabled)
                {
                    Enabled = nextEnabled;
                    change |= Change.Model;
                }
            }
            return change;
        }

        var cell = CursorCellPosition(guidePos);
        if (cell != At)
        {
            Flying = true;
            from = At;
            Target = cell;
            flyStartMs = nowMs;
            playCursorSound = true;
            return Change.None;
        }

        // Re-check enabled state when FishingMessage.Cubes arrives or updates while stationary on the cell
        bool nowEnabled = HasFishAt(fishing, At);
        if (nowEnabled != Enabled)
        {
            Enabled = nowEnabled;
            landed = true;
            landedPos = At;
            change |= Change.Model;
        }
        return change;
    }
}
