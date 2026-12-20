namespace Ms2Godot.Net;

public partial class LiveSession
{
    /// <summary>
    /// Unk_PCMove::FUN_141683ef0 for the own pc (<see cref="Ms2.Ui.MoveGate"/>): living, no held input (a text field, the
    /// loading screen), no state flag, not stunned (the own list's m_motion.m_nStun, FUN_1409709b0 at
    /// unit_141682f80.cpp:510: <see cref="Ms2.Ui.Skills.AdditionalBuffList.IsStunned"/>, which stays until the list's next
    /// sum), not in cube mode 1, and the camera mode lets it (<see cref="Ms2.Ui.InputBlock.OwnCameraAllowsMove"/>: a local
    /// camera whose setup has CharacterMovable off refuses). The action key's taxi, hold and
    /// hold pc polls ask it. False without the own pc in the field. The move, jump and walk keys read through the same terms
    /// (<see cref="Movement.MoveInput.Blocked"/> over <see cref="Ms2.Ui.InputBlock.OwnKeysBlocked"/>), the click move's
    /// direction through <see cref="Ms2.Ui.InputBlock.ClickedKeyBlocked"/> (Player Step); riding, both read the mount's own
    /// terms (<see cref="Ms2.Ui.InputBlock.RideeKeysBlocked"/>, <see cref="Ms2.Ui.InputBlock.ClickedMoveBlocked"/>), and the
    /// construction guide's keys its own (<see cref="OwnGuideMove"/>, <see cref="Ms2.Ui.InputBlock.GuideKeysBlocked"/>).
    /// </summary>
    public bool MoveGatePasses() =>
        player != null && IsInstanceValid(player)
        && Ms2.Ui.MoveGate.Passes(player.DeadFlag || Me.Dead, Movement.MoveInput.Blocked(), player.StateFlags,
                                  OwnBuffList?.IsStunned ?? false, CubeCraft.CubeMode,
                                  Ms2.Ui.InputBlock.OwnCameraAllowsMove());
}
