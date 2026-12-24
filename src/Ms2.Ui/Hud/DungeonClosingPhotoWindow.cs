using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>A character on the field the closing photo can show: the PC the client looks up by uid (WorldService::FUN_141bd1530).</summary>
public sealed record ClosingActor(long CharacterId, string Name, int SubJob);

/// <summary>Unk_ClosingEntry (uidungeonclosingphotodialog.h): one member's line of the photo.</summary>
public sealed class ClosingEntry
{
    public long Uid;
    public int Rank;
    /// <summary>The record line (FUN_14028dfa0 of the record type's text key and the value); "" for a value of 0 or an unknown type.</summary>
    public string Text = "";
    public ClosingActor Actor;
    /// <summary>The copy of the PC the render target shows (the entry's UIAvatarPC); the host's view turns and zooms by it.</summary>
    public AvatarControl Avatar;
    /// <summary>m_char{n}, set by OnLoadComplete.</summary>
    public object Clip;
}

/// <summary>
/// The single UIDungeonClosingPhotoDialog object the client keeps for its life (UI id 0x4f19, client/ms2/uidungeonclosingphotodialog.cpp)
/// and what its packet does with it. The RoomDungeon mode 10 packet reaches OnClosingPhotoPacket (@0x140e0eb40, :377): the entries are
/// rebuilt (up to ten members, each looked up on the field; one that is not there is skipped), the field is kept (m_1bc) and the
/// banner of the result shown: a clear or a fail has a 2000 ms notice before the photo opens (FUN_140e0fcf0 sets m_1b0), any other
/// result opens it at once (FUN_141924680: unless there is no local player). vfunc_72 (@0x140e0e090, <see cref="Tick"/>) runs every frame
/// even while the photo is closed (the ctor's flag 3): the open timer opens it when the field is still the one of the packet, the close timer
/// (5 s, 8 s from five members, set by OnLoadComplete) closes it. vfunc_67 (@0x140e0e020, <see cref="AfterClose"/>) opens the reward
/// window (0x4ef9) when the field is still the packet's.
/// The pose of vfunc_25 (FUN_1418bc790(14, 85)) is <see cref="PlayWinPose"/>. Not ported on purpose: the banner's
/// ChromaSDK::GetChromaManager()->SetState(9) (:429), which lights the keyboard of Razer Chroma hardware and has no effect on the screen.
/// </summary>
public sealed class DungeonClosingPhotoWindow
{
    public const int UiId = 0x4f19;
    /// <summary>The entry cap (OnClosingPhotoPacket :402, OnLoadComplete's cap).</summary>
    public const int MaxEntries = 10;
    /// <summary>The banner's length and the wait before the photo opens (FUN_140e0fcf0(2000)).</summary>
    public const int BannerMs = 2000;
    /// <summary>The panel types of the banner (FUN_1419f6a70(5 for a clear, 7 for a fail)).</summary>
    public const int ClearPanel = 5, FailPanel = 7;
    public const string ClearKey = "s_room_dungeon_clear", FailKey = "s_room_dungeon_fail", WinSound = "BattleField_Win";
    /// <summary>The photo's time on screen: 5000 ms, 8000 ms from five members (OnLoadComplete).</summary>
    public const int ShortMs = 5000, LongMs = 8000;
    /// <summary>The notice that has the buddy request's invite text (GetStringCommon(0x60a)).</summary>
    public const int InviteTextId = 0x60a;

    /// <summary>The common string keys of the record types 0 to 9 (OnClosingPhotoPacket's switch; "max_critial" is the client's spelling).</summary>
    public static readonly string[] RecordKeys =
    {
        "s_dungeon_record_accum_damage", "s_dungeon_record_accum_heal", "s_dungeon_record_accum_hit_count", "s_dungeon_record_boss_last_hit",
        "s_dungeon_record_accum_move_distance", "s_dungeon_record_accum_critical_damage", "s_dungeon_record_max_critial_damage",
        "s_dungeon_record_accum_monster_kill", "s_dungeon_record_accum_be_hit_count", "s_dungeon_record_accum_default_skill_damage",
    };

    public GameTables Tables = GameTables.Empty;
    /// <summary>The text to draw for a player's name (streamer mode's label, <see cref="UiModel.ShownName"/>).</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>GetTickCountMs2.</summary>
    public Func<long> NowMs = () => Environment.TickCount64;
    /// <summary>The local player exists (FUN_141924680 opens nothing without it).</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>The PC of the character on the field (WorldService::FUN_141bd1530); null when it is not there.</summary>
    public Func<long, ClosingActor> FindPlayer = _ => null;
    /// <summary>CMyCharacter's character id (FUN_141656a80), 0 without one.</summary>
    public Func<long> LocalCharacterId = () => 0;
    /// <summary>GetFieldId.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>FUN_141924680: shows the photo; false when it did not open (no local player, a tutorial guide).</summary>
    public Func<bool> Open = () => true;
    /// <summary>The photo is open (not closed).</summary>
    public Func<bool> IsOpen = () => false;
    /// <summary>vfunc_67's UIDialog::Close part: closes the open photo (its <see cref="AfterClose"/> follows).</summary>
    public Action CloseWindow = () => { };
    /// <summary>vfunc_68 (UIDialog's close at once, CloseClosableDialogs' turn for a dialog without flag 2, uiservice.cpp:1496-1510):
    /// closes the open photo now, without the close tween (its <see cref="AfterClose"/> follows).</summary>
    public Action CloseWindowAtOnce = () => { };
    /// <summary>OpenDialog(0x4ef9): the reward window, with the state its own packet stored.</summary>
    public Action OpenReward = () => { };
    /// <summary>The photo was to open on its field and did not (no local player, a tutorial guide, no movie): <see cref="AfterClose"/> will not
    /// follow, so a result that waits for the photo is let go (<see cref="DungeonRewardWindow.OnPhotoRefused"/>).</summary>
    public Action Refused = () => { };
    /// <summary>FindMassiveEvent(0x4e4c)'s panel (FUN_1419f6a70(type, text, duration)); false when the massive event pane is not up.</summary>
    public Func<int, string, int, bool> MassivePanel = (_, _, _) => false;
    /// <summary>UIAvatarPC::FUN_1418bc790(14, 85) on an entry's avatar (uiavatarbase.cpp:1354): the weapon-stance pose; the host's avatar view plays it.</summary>
    public Action<ClosingEntry> PlayWinPose = _ => { };

    /// <summary>
    /// vfunc_25 (@0x140e0e510, uidungeonclosingphotodialog.cpp:284-303) for the entry's render image: with an avatar and an actor the camera is
    /// set (the host view's own), then the avatar takes the win pose. Called once per entry, as its view is made.
    /// </summary>
    public void AvatarReady(ClosingEntry e)
    {
        if (e?.Avatar == null || e.Actor == null) return;
        PlayWinPose(e);
    }

    /// <summary>PlaySystemSound(key, "").</summary>
    public Action<string> SystemSound = _ => { };
    /// <summary>The system line (Unk_AkoMessage: the notice with its name).</summary>
    public Action<string> SystemNotice = _ => { };
    public BuddyBook Buddies = new();

    readonly List<ClosingEntry> entries = new();
    long openAt;       // m_1b0: the 2000 ms banner wait (0 = none)
    long closeAt;      // m_1b4: the photo's time on screen (0 = none)
    int fieldAtPacket; // m_1bc

    /// <summary>m_entries: the members of the last packet.</summary>
    public IReadOnlyList<ClosingEntry> Entries => entries;
    /// <summary>m_1bc: the field of the last packet, 0 once the photo closed.</summary>
    public int PacketField => fieldAtPacket;
    /// <summary>FUN_140e0ea40: the photo is waiting for its banner or is open.</summary>
    public bool OpenOrPending => openAt != 0 || IsOpen();
    /// <summary>A result that comes now waits for the photo: it is up or on its way and its close will open the reward window. Not once the close
    /// has begun (<see cref="IsOpen"/> stays true during the tween) and not after a field change, when the photo opens nothing any more.</summary>
    public bool HoldsReward => OpenOrPending && fieldAtPacket != 0 && FieldId() == fieldAtPacket;
    /// <summary>The wait for the photo's close, for the log and the tests (0 = none).</summary>
    public long CloseAt => closeAt;

    string Common(string key) => Tables.Common(key) ?? "";

    /// <summary>
    /// OnClosingPhotoPacket (@0x140e0eb40, :377). <paramref name="result"/> is 1 for a clear and 2 for a fail.
    /// </summary>
    public void OnClosingPhotoPacket(byte result, IReadOnlyList<ClosingPhotoEntry> list)
    {
        entries.Clear();
        foreach (var e in list)
        {
            if (entries.Count >= MaxEntries) continue;
            string text = "";
            if (e.Value > 0 && e.RecordType >= 0 && e.RecordType < RecordKeys.Length)
                text = ClientFormat.Format(Common(RecordKeys[e.RecordType]), e.Value);
            var actor = FindPlayer(e.CharacterId);
            if (actor == null) continue;
            entries.Add(new ClosingEntry
            {
                Uid = e.CharacterId, Rank = e.Rank, Text = text, Actor = actor,
                Avatar = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ),
            });
        }
        fieldAtPacket = FieldId();
        bool banner = false;
        if (result is 1 or 2)
        {
            if (result == 1)
            {
                if (MassivePanel(ClearPanel, Common(ClearKey), BannerMs))
                {
                    SystemSound(WinSound);
                    banner = true;
                }
            }
            else banner = MassivePanel(FailPanel, Common(FailKey), BannerMs);
        }
        if (banner) openAt = NowMs() + BannerMs;       // FUN_140e0fcf0
        else OpenNow();
    }

    /// <summary>FUN_141924680, with the refusal passed on.</summary>
    void OpenNow()
    {
        if (!HasLocalPlayer() || !Open()) Refused();
    }

    /// <summary>vfunc_72 (@0x140e0e090, :228): every frame, whether the photo is open or not.</summary>
    public void Tick()
    {
        long now = NowMs();
        if (openAt != 0 && openAt < now)
        {
            openAt = 0;
            if (FieldId() == fieldAtPacket) OpenNow();
        }
        else if (closeAt != 0 && closeAt < now)
        {
            closeAt = 0;
            if (IsOpen()) CloseWindow();
        }
    }

    /// <summary>OnLoadComplete's end (:266): the photo stays 5 s, 8 s from five members.</summary>
    public void StartCloseTimer(int shown) => closeAt = NowMs() + (shown >= 5 ? LongMs : ShortMs);

    /// <summary>The tail of vfunc_67 (@0x140e0e020): the timer cleared; the reward window opens while the field is the packet's.</summary>
    public void AfterClose()
    {
        closeAt = 0;
        if (fieldAtPacket != 0 && FieldId() == fieldAtPacket) OpenReward();
        fieldAtPacket = 0;
    }

    /// <summary>vfunc_26 (the unload): the entries are cleared (ClearEntries).</summary>
    public void ClearEntries() => entries.Clear();

    /// <summary>The scene leave and the field unload: CloseClosableDialogs closes the open photo at once (vfunc_68; the ctor sets flag 3
    /// only, no flag 2: uidungeonclosingphotodialog.cpp:202-205).</summary>
    public void OnSceneLeft()
    {
        if (IsOpen()) CloseWindowAtOnce();
    }

    // ---- the add friend button ----

    /// <summary>UpdateAddFriendButton (@0x140e102b0): the button is shown and enabled for a member who is neither this character nor a friend.</summary>
    public bool CanAddFriend(ClosingEntry e) => e.Uid != LocalCharacterId() && !Buddies.IsFriend(e.Uid);

    /// <summary>
    /// OnAddFriend (@0x140e104d0): the slot's member (1-based) who is not this character and not a friend, with an avatar, an actor and a clip,
    /// gets the buddy request with the invite text (Buddy protocol 2). Returns the entry whose button the caller disables, null when nothing was sent.
    /// </summary>
    public ClosingEntry AddFriend(int slot)
    {
        int idx = slot - 1;
        if (idx < 0 || idx >= entries.Count) return null;
        var e = entries[idx];
        if (e.Uid == LocalCharacterId() || Buddies.IsFriend(e.Uid)) return null;
        if (e.Avatar == null || e.Actor == null || e.Clip == null) return null;
        Buddies.Request(BuddyRequest.Invite(e.Actor.Name, Tables.Common(InviteTextId)));
        return e;
    }

    // ---- the buddy answer ----

    /// <summary>
    /// vfunc_79 (@0x140e0e880) on a Buddy packet of an open photo, FUN_140e10800 (@0x140e10800): a result of 0 does nothing. For a known name
    /// a received request says 0x61a and a blocked one 0x619; for an unknown name the result's notice.
    /// </summary>
    public void OnBuddyPacket(BuddyMessage m)
    {
        if (!IsOpen()) return;
        int result = m.Result;
        if (result == 0) return;
        var buddy = Buddies.FindByName(m.Name);
        if (buddy != null)
        {
            if (buddy.Received) Notice(0x61a, m.Name);
            else if (buddy.Blocked) Notice(0x619, m.Name);
            return;
        }
        switch (result)
        {
            case 1: Notice(0x614); break;
            case 2: Notice(0x622, m.Name); break;
            case 3: Notice(0x621, m.Name); break;
            case 4: Notice(0x617, m.Name); break;
            case 5: Notice(0x61c, m.Name); break;
            case 6: Notice(0x61b, m.Name); break;
            case 7: Notice(0x61d, m.Name); break;
            case 8: Notice(0x61e, m.Name); break;
            case 9: Notice(0x602, m.Name); break;
            default: Notice(0x613); break;
        }
    }

    void Notice(int id) => SystemNotice(Tables.Common(id));
    void Notice(int id, string who) => SystemNotice(ClientFormat.Format(Tables.Common(id), ShownName(who) ?? ""));
}
