namespace Ms2.Ui.Skills;

/// <summary>
/// The global client's tests for a Mushking Royale field: CFieldData::IsSurvivalField (map type 15, solo, or 16, squad) and its
/// squad half (16 alone). The Korean client has neither, so they go by the session, whatever data the client runs on.
/// </summary>
public static class SurvivalFieldRules
{
    /// <summary>No Mushking Royale field, a solo one, a squad one.</summary>
    public const int None = 0, Solo = 1, Squad = 2;

    /// <summary>The own field of a session (<paramref name="global"/>: a GMS2 one) by its map type, null for an unknown field.</summary>
    public static int Kind(bool global, int? mapType) => !global ? None : mapType switch { 15 => Solo, 16 => Squad, _ => None };

    /// <summary>PC::vfunc_122 (@gms 0x140ba4890) on another player of such a field: hostile, but for the own squad on a squad one.</summary>
    public static bool Hostile(int kind, bool sameParty) => kind != None && !SquadMate(kind, sameParty);

    /// <summary>A player of the own party on a squad field.</summary>
    public static bool SquadMate(int kind, bool sameParty) => kind == Squad && sameParty;

    /// <summary>
    /// The chat kinds a survival field lets through (unit_141274d10_uihelpers.cpp:1102-1128): the squad field's 7 and 0xb always,
    /// from a player out of the game (dead or watching) only the whisper 4, else 0 and 4.
    /// </summary>
    public static bool ChatAllowed(int kind, int talkKind, bool outOfGame) =>
        (kind == Squad && talkKind == 7) || talkKind == 0xb || talkKind == 4 || (talkKind == 0 && !outOfGame);
}
