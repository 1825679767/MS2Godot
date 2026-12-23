using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The club dialog's C++ side (UIClubDialog, client/ms2/uiclubdialog.cpp): the category and member lists from the
/// book, the five callbacks (onSelectCategory, onAddMember, onWithdrawal, onSettingBuff, onNameChange), the answers that send
/// Club modes 10 / 14 / the invite, and the member popup. Needs MS2_DATA: the movie loads.</summary>
[DataFixture]
public class ClubDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const string Me = "Lead";

    sealed class Rig
    {
        public ClubDialogController C;
        public ClubBook Book = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<ClubMember> Popups = new();
        public UiHost Host;
        public Player P;
        public string Typed = "";

        public Rig(bool leader = true, int clubs = 1)
        {
            if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
            Book.Common = id => $"#{id:x}";
            Book.Send = Sent.Add;
            Book.LocalName = () => leader ? Me : "Mate";
            for (int i = 0; i < clubs; i++)
            {
                var c = new ClubInfo { Id = 5 + i, Name = "Club" + i, State = 2, LeaderCharacterId = 100, LeaderName = Me };
                c.AddMember(M(100, Me, 0));
                c.AddMember(M(101, "Mate", 0));
                c.AddMember(M(102, "Away", 1));
                c.Leader = c.FindMember(Me);
                Book.AddClub(c);
            }
            C = new ClubDialogController
            {
                Book = Book, Common = id => "t" + id, CommonKey = k => "k:" + k, ShowBox = Boxes.Add,
                MyName = () => leader ? Me : "Mate", InputText = _ => Typed,
                BuffTable = ClubBuffTable.Parse(System.Xml.Linq.XDocument.Parse("<ms2><clubBuff id=\"2\" additionalEffectId=\"9\" additionalEffectLevel=\"3\"/><clubBuff id=\"1\" additionalEffectId=\"7 \" additionalEffectLevel=\"1\"/></ms2>")),
            };
            C.MemberPopupRequested += (x, y, m) => Popups.Add(m);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            P = p;
            Host = new UiHost(p, C, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        static ClubMember M(long id, string name, byte offline) => new()
        {
            Type = 2, Offline = offline, LastOnlineTime = 1,
            Info = new ClubMemberProxy { AccountId = id + 1000, CharacterId = id, Name = name, Level = 50 },
        };

        public int Rows(string list, string parent = null)
        {
            var l = parent == null ? Host.Child(list) : Host.Child(list, Host.Child(parent));
            return Rt.ToInt32(Host.Get(Host.Get(l, "dataProvider"), "length"));
        }

        public string Row(string list, int i, string field, string parent = null)
        {
            var l = parent == null ? Host.Child(list) : Host.Child(list, Host.Child(parent));
            var item = Host.Invoke(Host.Get(l, "dataProvider"), "requestItemAt", i);
            return Rt.ToString(Host.Get(item, field));
        }

        public MessageBoxData Only() { Assert.That(Boxes, Has.Count.EqualTo(1)); return Boxes[0]; }
    }

    [Test, GameData]
    public void TheCategoryListHasOneRowPerEstablishedClub()
    {
        var r = new Rig(clubs: 2);
        Assert.That(r.Rows("m_category"), Is.EqualTo(2));
        Assert.That(r.Row("m_category", 0, "label"), Is.EqualTo("Club0"));
        Assert.That(r.Row("m_category", 1, "clubSN"), Is.EqualTo("6"));
        Assert.That(r.Row("m_category", 0, "memberCount"), Is.EqualTo("t" + 0x367));
    }

    [Test, GameData]
    public void TheMemberCountIsTheCommonTextWithTheCountAndTen()
    {
        // StringFormat<int, int>(GetStringCommon(0x367), GetMemberCount(), 10) (uiclubdialog.cpp:344)
        var r = new Rig();
        r.C.Common = id => id == 0x367 ? "{0}/{1}" : "t" + id;
        r.C.RefreshData();
        Assert.That(r.Row("m_category", 0, "memberCount"), Is.EqualTo("3/10"));
    }

    [Test, GameData]
    public void TheCategoryListIsInClubIdOrder()
    {
        // FUN_140b14e40 (clubcli.cpp:609) copies the established clubs into a CRBMap keyed by the unsigned id (clubcli.h:23)
        var r = new Rig(clubs: 2);
        var late = new ClubInfo { Id = 3, Name = "Early", State = 2, LeaderCharacterId = 100, LeaderName = Me };
        r.Book.AddClub(late);
        r.Book.AddClub(new ClubInfo { Id = 4, Name = "Staged", State = 1 });
        r.C.RefreshData();
        Assert.That(r.Rows("m_category"), Is.EqualTo(3), "a club still being formed is not listed");
        Assert.That(Enumerable.Range(0, 3).Select(i => r.Row("m_category", i, "clubSN")), Is.EqualTo(new[] { "3", "5", "6" }));
        Assert.That(r.Row("m_category", 0, "label"), Is.EqualTo("Early"));
    }

    [Test, GameData]
    public void WithoutAnEstablishedClubTheListStaysEmptyAndRefreshHidesTheData()
    {
        // OnLoadComplete fills the list only with an established club; RefreshData (@0x140e0bc30) without one: showData(false)
        var r = new Rig(clubs: 0);
        Assert.That(r.Rows("m_category"), Is.EqualTo(0));
        r.C.RefreshData();
        Assert.That(r.Rows("m_category"), Is.EqualTo(0));
        r.Book.AddClub(new ClubInfo { Id = 9, Name = "New", State = 2, LeaderCharacterId = 100, LeaderName = Me });
        r.C.RefreshData();
        Assert.That(r.Rows("m_category"), Is.EqualTo(1));
        Assert.That(r.Row("m_category", 0, "label"), Is.EqualTo("New"));
        r.Book.RemoveClub(9);
        r.C.RefreshData();
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void SelectingACategoryFillsTheMembersLeaderFirst()
    {
        var r = new Rig();
        Assert.That(r.C.OnCallback("onSelectCategory", new object[] { 0, "5" }), Is.True);
        Assert.That((r.C.Category, r.C.ClubId), Is.EqualTo((0, 5L)));
        Assert.That(r.Rows("m_items", "m_clubData"), Is.EqualTo(3));
        Assert.That(r.Row("m_items", 0, "name", "m_clubData"), Is.EqualTo(Me));
        Assert.That(r.Row("m_items", 2, "offline", "m_clubData"), Is.EqualTo("1"));
    }

    [Test, GameData]
    public void InviteAsksForANameAndSendsTheInvite()
    {
        var r = new Rig();
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        Assert.That(r.C.OnCallback("onAddMember", Array.Empty<object>()), Is.True);
        var box = r.Only();
        Assert.That(box.InputMaxChars, Is.EqualTo(ClubDialogController.InviteNameMax));
        r.Typed = "";
        Assert.That(box.InvokeCallback(0, null), Is.False, "an empty name keeps the box");
        Assert.That(r.Sent, Is.Empty);
        r.Typed = "Friend,";
        Assert.That(box.InvokeCallback(0, null), Is.True);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ClubInviteRequest(5, "Friend")));
    }

    [Test, GameData]
    public void WithdrawalAsksWithTheClubNameThenLeaves()
    {
        var r = new Rig();
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        Assert.That(r.C.OnCallback("onWithdrawal", Array.Empty<object>()), Is.False);
        var box = r.Only();
        Assert.That(box.InvokeCallback(1, null), Is.True);
        Assert.That(r.Sent, Is.Empty, "no leaves it");
        box.InvokeCallback(0, null);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ClubLeaveRequest(5)));
    }

    [Test, GameData]
    public void RenameSendsTheTypedName()
    {
        var r = new Rig();
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        Assert.That(r.C.OnCallback("onNameChange", Array.Empty<object>()), Is.False);
        var box = r.Only();
        // the box's length is Client::Constants ClubNameLengthMax (Define default 12), not the invite box's 0x18
        Assert.That(box.InputMaxChars, Is.EqualTo(12));
        Assert.That(GameTables.Shared(packs, "en").ClubNameLengthMax, Is.GreaterThan(0));
        r.Typed = "Fresh";
        Assert.That(box.InvokeCallback(0, null), Is.True);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ClubRenameRequest(5, "Fresh")));
    }

    [Test, GameData]
    public void TheBuffChoiceOpensTheBuffBoxAndSendsTheSetting()
    {
        var r = new Rig();
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        Assert.That(r.C.OnCallback("onSettingBuff", Array.Empty<object>()), Is.False);
        var box = r.Only();
        // GetFirstBuff: the lowest table id's effect, not the file's first row
        Assert.That((box.BuffId, box.BuffLevel), Is.EqualTo((7, 1)));
        Assert.That(box.Extra, Is.EqualTo("clubbuff"));
        // the movie answers with its m_extra (the picked row's index + 1) as the clicked tag, the box has no text input:
        // the table id 2 sets the effect 9 level 3
        r.Typed = "";
        box.ClickedTag = "2";
        box.InvokeCallback(0, null);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ClubBuffRequest(5, 9, 3)));
    }

    /// <summary>An answer goes to the club its box was opened for, also when another club was picked behind the open box.</summary>
    [Test, GameData]
    public void AnAnswerGoesToTheClubItsBoxWasOpenedFor()
    {
        foreach (var (callback, tag, expected) in new (string, string, IOutPacket)[]
        {
            ("onAddMember", null, new ClubInviteRequest(5, "Typed")),
            ("onWithdrawal", null, new ClubLeaveRequest(5)),
            ("onSettingBuff", "2", new ClubBuffRequest(5, 9, 3)),
            ("onNameChange", null, new ClubRenameRequest(5, "Typed")),
        })
        {
            var r = new Rig(clubs: 2) { Typed = "Typed" };
            r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
            r.C.OnCallback(callback, Array.Empty<object>());
            var box = r.Only();
            r.C.OnCallback("onSelectCategory", new object[] { 1, "6" });
            box.ClickedTag = tag;
            box.InvokeCallback(0, null);
            Assert.That(r.Sent.Single(), Is.EqualTo(expected), callback);
        }
    }

    /// <summary>A club that joins or leaves the list before the picked one moves its row, not the pick.</summary>
    [Test, GameData]
    public void TheRefreshedListKeepsThePickedClub()
    {
        var r = new Rig(clubs: 3);
        int Picked()
        {
            for (int i = 0; i < 3; i++) r.P.Tick();     // the list takes a set index with its next draw
            return Rt.ToInt32(r.Host.Get(r.Host.Child("m_category"), "selectedIndex"));
        }
        r.C.OnCallback("onSelectCategory", new object[] { 1, "6" });
        r.Book.RemoveClub(5);
        r.C.RefreshData();
        Assert.That((Picked(), r.Row("m_category", Picked(), "clubSN"), r.C.ClubId), Is.EqualTo((0, "6", 6L)));
        r.Book.AddClub(new ClubInfo { Id = 3, Name = "Early", State = 2, LeaderCharacterId = 100, LeaderName = Me });
        r.C.RefreshData();
        Assert.That((Picked(), r.Row("m_category", Picked(), "clubSN"), r.C.ClubId), Is.EqualTo((1, "6", 6L)));
        // the picked club is gone: the row number stays, the first row past the end
        r.C.OnCallback("onSelectCategory", new object[] { 2, "7" });
        r.Book.RemoveClub(7);
        r.C.RefreshData();
        Assert.That(Picked(), Is.EqualTo(0));
    }

    [Test, GameData]
    public void AnUnknownBuffTagSendsNothing()
    {
        var r = new Rig();
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        r.C.OnCallback("onSettingBuff", Array.Empty<object>());
        var box = r.Only();
        box.ClickedTag = "4";
        box.InvokeCallback(0, null);
        box.ClickedTag = "";
        box.InvokeCallback(0, null);
        Assert.That(r.Sent, Is.Empty);
    }

    [Test, GameData]
    public void NoBuffTableMeansNoBox()
    {
        var r = new Rig();
        r.C.BuffTable = ClubBuffTable.Empty;
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        Assert.That(r.C.OnCallback("onSettingBuff", Array.Empty<object>()), Is.True);
        Assert.That(r.Boxes, Is.Empty);
    }

    [Test, GameData]
    public void TheMemberPopupFindsTheMemberByName()
    {
        var r = new Rig();
        r.C.OnCallback("onSelectCategory", new object[] { 0, "5" });
        Assert.That(r.C.OnCallback("OnClubMemberPopupMenu", new object[] { 10f, 20f, "Mate" }), Is.True);
        Assert.That(r.Popups.Single().Info.CharacterId, Is.EqualTo(101));
        Assert.That(r.C.OnCallback("OnClubMemberPopupMenu", Array.Empty<object>()), Is.False);
    }

    /// <summary>UIObject::vfunc_47 (uipartydialog.cpp:2526 and :2576 take, :2341 gives): an open menu holds the own pc's move and
    /// skill channels, closing it gives them back; closing twice gives once.</summary>
    [Test, GameData]
    public void TheMemberPopupMenuHoldsTheOwnPcUntilItIsClosed()
    {
        var m = new ClubMember { Type = 2, Offline = 0, Info = new ClubMemberProxy { CharacterId = 7, Name = "Mate", Level = 9, JobCode = 100, Job = 1 } };
        var c = new PopupMenuController { SelfCharacterId = 12, ProfileImagePath = (id, code) => $"{id}:{code}" };
        PopupHost(c);
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
        c.OpenForClubMember(100, 200, m);
        Assert.That((c.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((true, true, true)));
        c.ClosePopup();
        c.ClosePopup();
        Assert.That((c.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false, false)));
    }

    [Test, GameData]
    public void TheMemberPopupMenuIsTheGuildMemberMenuWithTheTargetsOnlineFlag()
    {
        // PopUpMenuFromClubMember (@0x141a80210): the info (mode 3, 0x63de, type 1, ""), online when the offline flag is 0, the
        // trophy sum, kind 1 for the own character (ViewOwnCharacter only) and 2 for another; Report (0x1f5) only when online
        var m = new ClubMember { Type = 2, Offline = 0, Info = new ClubMemberProxy { CharacterId = 7, Name = "Mate", Level = 9, JobCode = 100, Job = 1 } };
        m.Info.Trophy = (1, 2, 3);
        var c = new PopupMenuController { SelfCharacterId = 12, ProfileImagePath = (id, code) => $"{id}:{code}" };
        var host = PopupHost(c);
        c.OpenForClubMember(100, 200, m);
        Assert.That(c.IsClosed, Is.False);
        Assert.That((c.InfoString, c.Target.Name, c.Target.CharacterId, c.Target.Trophy, c.Target.JobCode, c.Target.Online, c.Target.Level),
            Is.EqualTo(("", "Mate", 7L, 6, 1, true, 9)));
        Assert.That(c.Items, Does.Contain(PopupMenuController.Report));
        c.ClosePopup();
        m.Offline = 1;
        c.OpenForClubMember(100, 200, m);
        Assert.That(c.Target.Online, Is.False);
        Assert.That(c.Items, Does.Not.Contain(PopupMenuController.Report));
        c.ClosePopup();
        m.Info.CharacterId = 12;
        c.OpenForClubMember(100, 200, m);
        Assert.That(c.Items, Is.EqualTo(new[] { PopupMenuController.ViewOwnCharacter }));
        c.ClosePopup();
        c.OpenForClubMember(100, 200, new ClubMember { Info = new ClubMemberProxy { CharacterId = 8, Name = "" } });
        Assert.That(c.IsClosed, Is.True, "an empty name opens nothing");
        Assert.That(host.RT.Errors, Is.Empty);
    }

    static UiHost PopupHost(PopupMenuController c)
    {
        // the data set is loaded by the first Rig; a filter that picks only this popup test has none yet
        if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return h;
    }
}
