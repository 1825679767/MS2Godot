namespace Ms2.Ui;

/// <summary>
/// Whose model a cameraMove part's path hangs under: CameraMgr::FUN_140af0e40 (camera.cpp:2199-2313) takes the camera target
/// m_1c0 (FUN_140a38d60, bosstargetcamera.cpp:438-441) and its scene node (FUN_141b6efc0, :2206). With attachToNode and no
/// target it returns (:2204-2205). m_1c0 is whatever SetTarget set last:
/// <list type="bullet">
/// <item>0 for the observe start with no pc (mypc.cpp:2985);</item>
/// <item>the trigger local camera's npc (camera.cpp:1167-1171), until its leave sets the own pc back (:1185);</item>
/// <item>the watched pc (mypc.cpp:2987, :3688), the construction guide doll (:3812, :3818) or a ridee;</item>
/// <item>else the own pc (mypc.cpp:3623, :3708, :3838).</item>
/// </list>
/// The npc target comes first here: it is set by the local mode's start after the mode is made (camera.cpp:1164-1171) and
/// the other targets are kept under it in ours until their own end.
/// </summary>
public static class CameraMoveTarget
{
    public enum Kind { None, OwnPlayer, Other, Npc }

    /// <summary>The target kind from SetTarget(0) (<paramref name="targetNone"/>), the local mode's npc id and an other target.</summary>
    public static Kind Of(bool targetNone, int npcTargetId, bool other) =>
        targetNone ? Kind.None : npcTargetId != 0 ? Kind.Npc : other ? Kind.Other : Kind.OwnPlayer;
}
