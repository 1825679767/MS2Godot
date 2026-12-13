using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The lobby's login notice state: CGameRule m_910, set by GameEventLoginNotice::OnStart (SetLoginNotice(true), gameeventlobbymap.cpp:115)
/// and cleared by its vfunc_6 (:118) when the event is removed. The server sends the event on the login connection after the
/// character list, and the character list dialog reads the flag once, while it loads (<see cref="IsBurningLevelupEventRunning"/>).
/// </summary>
public sealed class LoginNoticeEvents
{
    /// <summary>The ids of the login notice events the manager holds (GameEventManagerCli keeps an event by its id).</summary>
    readonly HashSet<int> ids = new();

    /// <summary>CGameRule::IsLoginNoticeOn (@0x14047bb90, gamerule.cpp:1969).</summary>
    public bool On => ids.Count > 0;

    /// <summary>One GameEvent message (kinds 0, 1 and 3 hold the events named "LoginNotice", 2 removes by id).</summary>
    public void Apply(GameEventMessage m)
    {
        switch (m.Kind)
        {
            case 0:
            case 1:
            case 3:
                foreach (var (id, name) in m.Names)
                    if (name == "LoginNotice") ids.Add(id);
                break;
            case 2:
                foreach (int id in m.RemovedIds) ids.Remove(id);
                break;
        }
    }

    /// <summary>A new login: the events of the old connection go.</summary>
    public void Clear() => ids.Clear();

    /// <summary>UICharacterListDialog::IsBurningLevelupEventRunning (@0x1418ed650, uicharacterlistdialog.cpp:880-888): the login notice
    /// is on and the attend table's value of kind 900 (<c>FUN_140482280(900, false)</c>, GetBoolValue of list 0) does not read true.</summary>
    public bool IsBurningLevelupEventRunning(Func<bool> kind900) => On && !kind900();
}
