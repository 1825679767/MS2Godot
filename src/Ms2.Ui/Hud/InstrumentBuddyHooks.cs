namespace Ms2.Ui.Hud;

/// <summary>
/// CInstrumentManager::vfunc_buddy_4 (@0x140d06030) and vfunc_buddy_7 (@0x140d06130), instrumentmanager.cpp:294-320: the
/// buddy manager's block and unblock calls. Both reapply the volumes (UpdateVolume(false)); the PC with that character id, when it
/// is playing an instrument, runs the state's effect function again so the effects use the PLAY_ or MUTE_ names of the new block list.
/// </summary>
public static class InstrumentBuddyHooks
{
    /// <summary>Listens to <paramref name="book"/>; the returned action stops it.</summary>
    /// <param name="updateVolume">CInstrumentManager::UpdateVolume(false).</param>
    /// <param name="refreshByCharacter">FUN_140ddfc00 again for the PC with this character id, when it plays an instrument.</param>
    public static Action Attach(BuddyBook book, Action updateVolume, Action<long> refreshByCharacter)
    {
        void On(BuddyEventKind kind, long id, int arg)
        {
            switch (kind)
            {
                case BuddyEventKind.Blocked:      // vfunc_buddy_4(id): the entry is still in the list, its character id is read from it
                    updateVolume();
                    if (book.FindById(id) is { } b) refreshByCharacter(b.CharacterId);
                    break;
                case BuddyEventKind.UnblockedRemoved:   // vfunc_buddy_7(character id): the entry is gone already
                    updateVolume();
                    refreshByCharacter(id);
                    break;
            }
        }
        book.BuddyEvent += On;
        return () => book.BuddyEvent -= On;
    }
}
