using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The character limit a game event sets (CGameEventValueManager's value 0x408): GameEventCharacterCountRestricted::OnStart
/// (@0x14041c7a0, gameeventlobbymap.cpp:183-187) stores its number when it is not 0, its vfunc_6 (@0x14041c7f0) takes the value away
/// again. The list's Create button (UICharacterListDialog::OnCreatePC, uicharacterlistdialog.cpp:1443) asks it before the account's
/// own limit, and the create answer's kind 6 names it (uicameraeditdialog.cpp:1628).
/// </summary>
public sealed class CharacterCountEvents
{
    readonly HeldEventContexts<CharacterCountEvent> held = new(e => e.Id);

    /// <summary>The value; null while none is set.</summary>
    public int? Limit { get; private set; }

    public CharacterCountEvents()
    {
        held.Started += e => { if (e.Limit != 0) Limit = e.Limit; };
        held.Ended += _ => Limit = null;
    }

    public void Apply(GameEventMessage m) => held.Apply(m);

    /// <summary>A new login: the old connection's events go.</summary>
    public void Clear() { held.Clear(); Limit = null; }
}
