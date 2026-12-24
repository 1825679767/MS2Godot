using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>For our idle frame cap: whether the player waits in a queue (an arena, a rank duel, the party's dungeon search or
/// survival squad), so what it brings is not missed at a low frame rate.</summary>
public static class WaitingQueues
{
    public static bool Any(PvpManager pvp, PartyBook party) =>
        pvp != null && (pvp.State != 0 || pvp.RankDuel.State != 0)
        || party != null && (party.IsAnySearching || party.SurvivalSquadRegistered);
}
