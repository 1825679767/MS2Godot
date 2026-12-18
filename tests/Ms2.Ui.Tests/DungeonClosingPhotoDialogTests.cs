using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The dungeon closing photo (UIDungeonClosingPhotoDialog, uidungeonclosingphotodialog.cpp) on its movie (needs the game data): the members the
/// packet keeps, the 2000 ms banner before it opens, the layout of the clips, the texts, the add friend button and its request, the timers and the
/// reward window that follows its close. No test asserts a language-specific string.</summary>
[DataFixture]
public class DungeonClosingPhotoDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        return tables ??= GameTables.Shared(packs, "en");
    }

    const long Self = 1;

    /// <summary>Jobs the job movie has a frame for (_10, _100).</summary>
    static int JobOf(long uid) => uid == 1 ? 10 : 100;

    /// <summary>The window with its hooks on a scripted clock, and the calls it made.</summary>
    sealed class Env
    {
        public DungeonClosingPhotoWindow W = new();
        public long Now = 10_000;
        public int Field = 2000001;
        public bool Open;
        public int Opened, RewardOpened;
        public bool MassivePane = true;
        public readonly List<(int Type, string Text, int Ms)> Panels = new();
        public readonly List<string> Sounds = new();
        public readonly List<string> Notices = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly HashSet<long> OnField = new() { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
        public DungeonClosingPhotoDialogController C;
        public UiHost Host;
        public UiModel Model;
        public Player P;
        public int Unloads;

        public Env(bool data = true)
        {
            W.Tables = data ? Tables() : GameTables.Empty;
            W.NowMs = () => Now;
            W.FieldId = () => Field;
            W.LocalCharacterId = () => Self;
            W.FindPlayer = uid => OnField.Contains(uid) ? new ClosingActor(uid, "Member" + uid, JobOf(uid)) : null;
            W.Buddies = new BuddyBook { Send = p => Sent.Add(p) };
            W.Open = () => { Open = true; Opened++; return true; };
            W.IsOpen = () => Open;
            W.CloseWindow = () => { Open = false; C?.Close(); W.AfterClose(); };
            W.CloseWindowAtOnce = () => { Open = false; C?.CloseAtOnce(); W.AfterClose(); };
            W.OpenReward = () => RewardOpened++;
            W.MassivePanel = (t, s, ms) => { if (!MassivePane) return false; Panels.Add((t, s, ms)); return true; };
            W.SystemSound = Sounds.Add;
            W.SystemNotice = Notices.Add;
        }
    }

    static IReadOnlyList<ClosingPhotoEntry> Members(int n, int rank = 0, int type = 0, int value = 5)
    {
        var l = new List<ClosingPhotoEntry>();
        for (int i = 1; i <= n; i++) l.Add(new ClosingPhotoEntry(i, rank, type, value));
        return l;
    }

    /// <summary>The photo's movie opened for the window's members (the host's open: what the window's Open hook does).</summary>
    static Env Opened(int n, Action<Env> before = null, int rank = 0, int type = 0, int value = 5)
    {
        var e = new Env();
        before?.Invoke(e);
        var t = Tables();
        e.Model = new UiModel(t);
        e.Model.Player.Name = "Tester";
        e.W.OnClosingPhotoPacket(0, Members(n, rank, type, value));
        var c = new DungeonClosingPhotoDialogController { Window = e.W };
        e.C = c;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.P = p;
        c.Unloaded += () => e.Unloads++;
        e.Host = new UiHost(p, c, e.Model);
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return e;
    }

    /// <summary>The close tween of the movie runs out (OnEndClose unloads it).</summary>
    static void Settle(Env e) { for (int i = 0; i < 120; i++) e.P.Tick(); }

    static object Clip(Env e, int slot) => e.Host.Child("m_char" + slot);
    static double Num(Env e, object o, string member) => Rt.ToNumber(e.Host.Get(o, member));
    static object Part(Env e, int slot, string name)
    {
        var info = e.Host.Child("m_characterInfo", Clip(e, slot));
        Assert.That(info, Is.Not.Null);
        return name == "m_characterInfo" ? info : e.Host.Child(name, info);
    }

    static string TextOf(Env e, object clip)
    {
        var f = e.Host.Has(clip, "htmlText") ? clip : e.Host.Child("textField", clip);
        return Rt.ToString(e.Host.Get(f, "text"));
    }

    // ---- the identity ----

    [Test]
    public void TheClientsTypeNameAndUiIdAreTheDialogs()
    {
        var c = new DungeonClosingPhotoDialogController();
        Assert.That(c.TypeName, Is.EqualTo("DungeonClosingPhotoDialog"));
        Assert.That(DungeonClosingPhotoDialogController.UiId, Is.EqualTo(0x4f19));
        Assert.That(c.Movie, Is.EqualTo("uidungeonclosingphotodialog"));
    }

    // ---- FUN_140e10010: the places ----

    [TestCase(1, 1, -214, -309, 100)]
    [TestCase(1, 2, -433, -309, 100)]
    [TestCase(2, 2, 5, -309, 100)]
    [TestCase(4, 4, 443, -309, 100)]
    [TestCase(1, 5, -347, -519, 80)]
    [TestCase(2, 5, 5, -519, 80)]
    [TestCase(3, 5, -523, 25, 80)]
    [TestCase(5, 5, 181, 25, 80)]
    [TestCase(10, 10, 533, 25, 80)]
    public void TheSlotsOfTheLayoutSitInOneRowUpToFourAndInTwoAbove(int slot, int total, int x, int y, int scale)
    {
        Assert.That(DungeonClosingPhotoDialogController.SlotLayout(slot, total), Is.EqualTo((x, y, scale)));
    }

    [Test]
    public void ASlotBeyondTheTotalKeepsTheCallersValues()
    {
        Assert.That(DungeonClosingPhotoDialogController.SlotLayout(3, 2), Is.EqualTo((0, 0, 100)));
    }

    /// <summary>vfunc_25 (@0x140e0e510, :284-303): each entry's avatar takes the weapon-stance pose FUN_1418bc790(14, 85) as its image is made;
    /// an entry without an avatar or an actor takes none.</summary>
    [Test]
    public void EachEntryTakesTheWinPoseAsItsAvatarIsReady()
    {
        var e = new Env(data: false);
        var posed = new List<long>();
        e.W.PlayWinPose = m => posed.Add(m.Uid);
        e.W.OnClosingPhotoPacket(0, Members(3));
        foreach (var m in e.W.Entries) e.W.AvatarReady(m);
        Assert.That(posed, Is.EqualTo(new long[] { 1, 2, 3 }));
        e.W.Entries[0].Avatar = null;
        e.W.AvatarReady(e.W.Entries[0]);
        e.W.AvatarReady(null);
        Assert.That(posed, Has.Count.EqualTo(3), "no avatar, no pose");
    }

    // ---- OnClosingPhotoPacket ----

    [Test]
    [GameData]
    public void ThePacketKeepsAtMostTenMembersAndSkipsOnesNotOnTheField()
    {
        var e = new Env();
        e.OnField.Remove(3);
        e.W.OnClosingPhotoPacket(0, Members(12));
        Assert.That(e.W.Entries.Count, Is.EqualTo(10));
        Assert.That(e.W.Entries.Select(x => x.Uid), Does.Not.Contain(3L));
        Assert.That(e.W.Entries.Select(x => x.Uid).First(), Is.EqualTo(1L));
        // a second packet starts the list again
        e.W.OnClosingPhotoPacket(0, Members(2));
        Assert.That(e.W.Entries.Count, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void ARecordTextIsTheTypesKeyFormattedWithItsValueAndEmptyForNoneOrAnUnknownType()
    {
        var e = new Env();
        var list = new List<ClosingPhotoEntry>();
        for (int t = 0; t < 10; t++) list.Add(new ClosingPhotoEntry(1 + t, 0, t, 123));
        list.Add(new ClosingPhotoEntry(11, 0, 3, 0));      // no value
        list.Add(new ClosingPhotoEntry(12, 0, 10, 55));    // no such type
        e.OnField.Remove(10);                              // only ten kept: the first ten of the list that are on the field
        e.W.OnClosingPhotoPacket(0, list.Take(9).Append(list[10]).ToList());
        for (int t = 0; t < 9; t++)
        {
            string pattern = Tables().Common(DungeonClosingPhotoWindow.RecordKeys[t]);
            Assert.That(pattern, Is.Not.Null.And.Not.Empty, DungeonClosingPhotoWindow.RecordKeys[t]);
            Assert.That(e.W.Entries[t].Text, Is.EqualTo(ClientFormat.Format(pattern, 123)), "type " + t);
        }
        Assert.That(e.W.Entries[9].Text, Is.EqualTo(""), "a value of 0");
        var f = new Env();
        f.W.OnClosingPhotoPacket(0, new[] { new ClosingPhotoEntry(1, 0, 10, 55) });
        Assert.That(f.W.Entries[0].Text, Is.EqualTo(""), "an unknown type");
    }

    // ---- the banner and when the photo opens ----

    [Test]
    [GameData]
    public void AClearShowsTheBannerAndOpensThePhotoTwoSecondsLater()
    {
        var e = new Env();
        e.W.OnClosingPhotoPacket(1, Members(3));
        Assert.That(e.Open, Is.False);
        Assert.That(e.Panels.Single().Type, Is.EqualTo(DungeonClosingPhotoWindow.ClearPanel));
        Assert.That(e.Panels.Single().Ms, Is.EqualTo(2000));
        Assert.That(e.Sounds, Is.EqualTo(new[] { "BattleField_Win" }));
        Assert.That(e.W.OpenOrPending, Is.True);
        e.Now += 1999; e.W.Tick();
        Assert.That(e.Open, Is.False);
        e.Now += 2; e.W.Tick();
        Assert.That(e.Open, Is.True);
        Assert.That(e.Opened, Is.EqualTo(1));
        e.Now += 10; e.W.Tick();
        Assert.That(e.Opened, Is.EqualTo(1), "the open wait is spent");
    }

    [Test]
    [GameData]
    public void AFailShowsItsBannerWithoutASoundAndOpensTheSameWay()
    {
        var e = new Env();
        e.W.OnClosingPhotoPacket(2, Members(2));
        Assert.That(e.Panels.Single().Type, Is.EqualTo(DungeonClosingPhotoWindow.FailPanel));
        Assert.That(e.Sounds, Is.Empty);
        e.Now += 2001; e.W.Tick();
        Assert.That(e.Open, Is.True);
    }

    [Test]
    [GameData]
    public void AnotherResultOrNoMassiveEventPaneOpensThePhotoAtOnce()
    {
        var e = new Env();
        e.W.OnClosingPhotoPacket(0, Members(2));
        Assert.That(e.Open, Is.True);
        Assert.That(e.Panels, Is.Empty);
        var f = new Env { MassivePane = false };
        f.W.OnClosingPhotoPacket(1, Members(2));
        Assert.That(f.Open, Is.True, "no pane: no banner and no wait");
        Assert.That(f.Sounds, Is.Empty);
    }

    [Test]
    [GameData]
    public void ThePhotoDoesNotOpenAfterTheBannerWhenTheFieldChanged()
    {
        var e = new Env();
        e.W.OnClosingPhotoPacket(1, Members(2));
        e.Field = 2000002;
        e.Now += 2500; e.W.Tick();
        Assert.That(e.Open, Is.False);
    }

    [Test]
    [GameData]
    public void NothingOpensWithoutALocalPlayer()
    {
        var e = new Env();
        e.W.HasLocalPlayer = () => false;
        e.W.OnClosingPhotoPacket(0, Members(2));
        Assert.That(e.Opened, Is.EqualTo(0));
    }

    // ---- the movie ----

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(7)]
    [TestCase(10)]
    [GameData]
    public void EachMemberHasItsClipShownAtItsPlaceAndTheRestStayHidden(int n)
    {
        var e = Opened(n);
        var bg = e.Host.Child("m_bg");
        int dx = bg == null ? 0 : (int)Math.Ceiling(Num(e, bg, "width")) / 2, dy = bg == null ? 0 : (int)Math.Ceiling(Num(e, bg, "height")) / 2;
        for (int slot = 1; slot <= 10; slot++)
        {
            var clip = Clip(e, slot);
            Assert.That(clip, Is.Not.Null, "m_char" + slot);
            if (slot > n) { Assert.That(Rt.ToBoolean(e.Host.Get(clip, "visible")), Is.False, "slot " + slot + " unused"); continue; }
            var (x, y, scale) = DungeonClosingPhotoDialogController.SlotLayout(slot, n);
            Assert.That(Rt.ToBoolean(e.Host.Get(clip, "visible")), Is.True, "slot " + slot);
            Assert.That(Num(e, clip, "x"), Is.EqualTo(x + dx).Within(0.5), "x of slot " + slot);
            Assert.That(Num(e, clip, "y"), Is.EqualTo(y + dy).Within(0.5), "y of slot " + slot);
            Assert.That(Num(e, clip, "scaleX"), Is.EqualTo(scale / 100.0).Within(0.01), "scale of slot " + slot);
        }
    }

    [Test]
    [GameData]
    public void TheMembersNamesJobsRanksAndRecordTextsAreFilled()
    {
        var e = Opened(2, rank: 3, type: 0, value: 77);
        for (int slot = 1; slot <= 2; slot++)
        {
            var charInfo = e.Host.Child("m_charInfo", Part(e, slot, "m_characterInfo"));
            Assert.That(TextOf(e, e.Host.Child("m_charName", charInfo)), Is.EqualTo("Member" + slot));
            Assert.That(Rt.ToString(e.Host.Get(e.Host.Child("m_jobMovie", charInfo), "currentLabel")), Is.EqualTo("_" + JobOf(slot)));
            var rank = Part(e, slot, "m_rank");
            Assert.That(Rt.ToBoolean(e.Host.Get(rank, "visible")), Is.True);
            Assert.That(Rt.ToString(e.Host.Get(rank, "currentLabel")), Is.EqualTo("rank3"));
            Assert.That(TextOf(e, Part(e, slot, "m_etcInfo")),
                Is.EqualTo(ClientFormat.Format(Tables().Common(DungeonClosingPhotoWindow.RecordKeys[0]), 77)));
        }
    }

    [Test]
    [GameData]
    public void ANegativeRankHidesTheRankClip()
    {
        var e = Opened(2, rank: -1);
        Assert.That(Rt.ToBoolean(e.Host.Get(Part(e, 1, "m_rank"), "visible")), Is.False);
    }

    // ---- the add friend button ----

    [Test]
    [GameData]
    public void TheAddFriendButtonIsShownForOthersOnlyNotForSelfNorFriends()
    {
        var e = Opened(3, env => env.W.Buddies.Add(new BuddyInfo { Id = 9, CharacterId = 3, Name = "Member3" }));
        Assert.That(Rt.ToBoolean(e.Host.Get(Part(e, 1, "m_addFriend"), "visible")), Is.False, "self");
        Assert.That(Rt.ToBoolean(e.Host.Get(Part(e, 2, "m_addFriend"), "visible")), Is.True, "another character");
        Assert.That(Rt.ToBoolean(e.Host.Get(Part(e, 3, "m_addFriend"), "visible")), Is.False, "a friend");
    }

    [Test]
    [GameData]
    public void TheMoviesAddFriendCallSendsTheInviteAndDisablesTheButton()
    {
        var e = Opened(3);
        Assert.That(e.C.OnCallback("onAddFriend", new object[] { 2 }), Is.True);
        var sent = e.Sent.OfType<BuddyRequest>().Single();
        Assert.That(sent.Protocol, Is.EqualTo(2));
        Assert.That(sent.Name, Is.EqualTo("Member2"));
        Assert.That(sent.Memo, Is.EqualTo(Tables().Common(0x60a)));
        Assert.That(Rt.ToBoolean(e.Host.Get(Part(e, 2, "m_addFriend"), "enabled")), Is.False);
    }

    [Test]
    [GameData]
    public void AddFriendDoesNothingForSelfAFriendOrASlotOutOfRange()
    {
        var e = Opened(3, env => env.W.Buddies.Add(new BuddyInfo { Id = 9, CharacterId = 3, Name = "Member3" }));
        e.C.OnCallback("onAddFriend", new object[] { 1 });
        e.C.OnCallback("onAddFriend", new object[] { 3 });
        e.C.OnCallback("onAddFriend", new object[] { 0 });
        e.C.OnCallback("onAddFriend", new object[] { 4 });
        Assert.That(e.Sent, Is.Empty);
    }

    // ---- the timers and what the close opens ----

    [TestCase(4, 5000)]
    [TestCase(5, 8000)]
    [GameData]
    public void ThePhotoClosesByItsTimerFiveSecondsOrEightFromFiveMembers(int n, int ms)
    {
        var e = Opened(n);
        e.Open = true;
        long start = e.Now;
        Assert.That(e.W.CloseAt, Is.EqualTo(start + ms));
        e.Now = start + ms; e.W.Tick();
        Assert.That(e.Open, Is.True, "not before the time");
        e.Now = start + ms + 1; e.W.Tick();
        Assert.That(e.Open, Is.False);
        Settle(e);
        Assert.That(e.C.IsClosed, Is.True);
        Assert.That(e.Unloads, Is.EqualTo(1));
        Assert.That(e.W.CloseAt, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TheCloseOpensTheRewardWindowWhileTheFieldIsThePacketsAndNotAfterAMove()
    {
        var e = Opened(2);
        e.Open = true;
        e.Now += 5001; e.W.Tick();
        Assert.That(e.RewardOpened, Is.EqualTo(1));
        var f = Opened(2);
        f.Open = true;
        f.Field = 2000002;
        f.Now += 5001; f.W.Tick();
        Assert.That(f.RewardOpened, Is.EqualTo(0));
    }

    /// <summary>The field id the window compares is the entry's WorldFieldId: 0 from a GameToGame until the next entry (FUN_141bbc580(0, field),
    /// worldservice_1.cpp:10120), the entry's map again after it (LoadMap, :3316), so a clear after a server move still opens the reward window.</summary>
    [Test]
    [GameData]
    public void TheWorldFieldIdClearsAtAGameToGameAndComesBackWithTheNextEntry()
    {
        var entry = new Ms2.Net.FieldEntry();
        int rewards = 0;
        bool open = false;
        DungeonClosingPhotoWindow w = null;
        w = new DungeonClosingPhotoWindow
        {
            FieldId = () => entry.WorldFieldId,
            FindPlayer = id => new ClosingActor(id, "A", 10),
            Open = () => { open = true; return true; },
            IsOpen = () => open,
            CloseWindow = () => { open = false; w.AfterClose(); },
            CloseWindowAtOnce = () => { open = false; w.AfterClose(); },
            OpenReward = () => rewards++,
        };
        var photo = new[] { new ClosingPhotoEntry(1, 1, 0, 0) };
        // a move to another server while the photo is up opens no reward window
        entry.Enter(new Ms2.Net.Packets.RequestFieldEnter(0, 50000001, 0, 0, 0, 0, default, default, 0));
        w.OnClosingPhotoPacket(0, photo);
        Assert.That(w.PacketField, Is.EqualTo(50000001));
        entry.TornDown();
        Assert.That(entry.WorldFieldId, Is.Zero);
        w.OnSceneLeft();
        Assert.That(rewards, Is.Zero, "the GameToGame sets the field id to 0");
        // the next server's entry sets it again: a normal clear there opens the reward window when the photo closes
        entry.Enter(new Ms2.Net.Packets.RequestFieldEnter(0, 50000002, 0, 0, 0, 0, default, default, 0));
        Assert.That(entry.WorldFieldId, Is.EqualTo(50000002));
        w.OnClosingPhotoPacket(0, photo);
        Assert.That(w.PacketField, Is.EqualTo(50000002));
        w.CloseWindow();
        Assert.That(rewards, Is.EqualTo(1), "a normal close after the GameToGame arrival opens the reward window");
    }

    [Test]
    [GameData]
    public void TheSceneLeaveClosesAnOpenPhoto()
    {
        var e = Opened(2);
        e.Open = true;
        e.W.OnSceneLeft();
        Assert.That(e.Open, Is.False);
        // CloseClosableDialogs' vfunc_68: closed and unloaded now, with no close tween left to run out (GitHub issue #209's sweep)
        Assert.That(e.C.IsClosed, Is.True, "closed at once");
        Assert.That(e.Unloads, Is.EqualTo(1), "unloaded at once");
    }

    /// <summary>The timer's close is vfunc_67 (vfunc_72 :243): the close tween runs, and OnEndClose unloads the movie.</summary>
    [Test]
    [GameData]
    public void TheTimerClosesThePhotoWithItsTween()
    {
        var e = Opened(2);
        e.Open = true;
        e.Now += 60_000;
        e.W.Tick();
        Assert.That(e.Open, Is.False, "the timer closed it");
        Assert.That(e.C.IsClosed, Is.False, "the close tween runs (vfunc_55 0)");
        Assert.That(e.Unloads, Is.Zero);
        Settle(e);
        Assert.That(e.C.IsClosed, Is.True);
        Assert.That(e.Unloads, Is.EqualTo(1), "OnEndClose unloaded the movie");
    }

    // ---- the buddy answer ----

    [Test]
    [GameData]
    public void ABuddyPacketIsAnsweredOnlyWhileThePhotoIsOpen()
    {
        var e = new Env();
        var m = new BuddyMessage(2) { Result = 4, Name = "Someone" };
        e.W.OnBuddyPacket(m);
        Assert.That(e.Notices, Is.Empty, "closed");
        e.Open = true;
        e.W.OnBuddyPacket(m);
        Assert.That(e.Notices.Single(), Is.EqualTo(ClientFormat.Format(Tables().Common(0x617), "Someone")));
        e.W.OnBuddyPacket(new BuddyMessage(2) { Result = 0, Name = "Someone" });
        Assert.That(e.Notices.Count, Is.EqualTo(1), "a result of 0 says nothing");
    }

    [Test]
    [GameData]
    public void ABuddyPacketForAKnownBuddyNamesItsRequestOrBlock()
    {
        var e = new Env();
        e.Open = true;
        e.W.Buddies.Add(new BuddyInfo { Id = 1, CharacterId = 20, Name = "Asker", Received = true });
        e.W.Buddies.Add(new BuddyInfo { Id = 2, CharacterId = 21, Name = "Blocked", Blocked = true });
        e.W.OnBuddyPacket(new BuddyMessage(2) { Result = 3, Name = "Asker" });
        e.W.OnBuddyPacket(new BuddyMessage(2) { Result = 3, Name = "Blocked" });
        Assert.That(e.Notices[0], Is.EqualTo(ClientFormat.Format(Tables().Common(0x61a), "Asker")));
        Assert.That(e.Notices[1], Is.EqualTo(ClientFormat.Format(Tables().Common(0x619), "Blocked")));
    }
}
