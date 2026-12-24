using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>The popup menu in one of its two forms, with everything it does written down.</summary>
    sealed class PlayerMenu
    {
        public readonly PopupMenuController C;
        public readonly UiHost H;
        public readonly PhoneMenuHost Phone;
        public readonly List<string> Did = new();
        public readonly List<string> Called = new();
        readonly UiHost chat;
        readonly UiModel m = Model();
        double now;

        public PlayerMenu(bool phone, PhoneScreen? screen = null)
        {
            m.HasLocalPlayer = true;
            foreach (int f in new[] { 0x39, 0x100, 0xe0 }) m.Features.Add(f);
            void Sent(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); Did.Add($"sent {p.GetType().Name} {Convert.ToHexString(w.Buffer.AsSpan(0, w.Length))}"); }
            void Box(MessageBoxData b) => Did.Add($"box {b.Type} {b.Extra} {b.Msg}");
            var guild = GuildDialogTests.InGuild();
            guild.Send = Sent;
            var groups = new GroupMessengerBrowserController();
            groups.Book.Send = Sent;
            var trade = new TradeBook { Send = Sent, ShowBox = Box, BoxShown = () => false, FindPlayer = _ => null };
            trade.Notice += (t, k, l) => Did.Add($"notice {t} {k} {l}");
            var buddies = new BuddyBook();
            buddies.Add(new BuddyInfo { Id = 1, CharacterId = 3, Name = "FixtureArcher" });
            buddies.Add(new BuddyInfo { Id = 2, CharacterId = 4, Name = "FixturePriest", Blocked = true, Memo = "spam" });
            var messenger = new MessengerController(m.Tables.DefaultMessengers[0], "messengerdialog0.xml", true);
            chat = Load(messenger, m, 5);
            C = new PopupMenuController
            {
                Party = PartyFixture.Book(2000062, m.Player), Guild = guild, Buddies = buddies, HomeBlocks = HomeBlockFixture(), SelfCharacterId = PartyFixture.SelfCharacterId,
                ProfileImagePath = (_, _) => "", PlayerInField = _ => true, WorldToMovie = w => (w.X, w.Y), MenuHeightOffset = () => 0, InOwnHome = () => true,
                Send = Sent, ShowBox = Box, NextBox = () => { }, GroupMessenger = () => groups, TradeBook = trade, Messenger = messenger.Browser, CharacterInfo = new PcInfoRequests { TickMs = () => 1000 },
                VisitState = VisitReady, VisitNotice = t => Did.Add("visit notice " + t), CopyText = t => Did.Add("copy " + t),
                BuddyQuery = (q, k, n, b, id) => Did.Add($"query {q} {k} {n} {b} {id}"), CommunityMessage = (a, b) => Did.Add($"community {a} {b}"),
                PartyButtonsInMenu = () => PartyButtons.Recall | PartyButtons.CreateClub,
            };
            C.OpenMyInfo += () => Did.Add("own window");
            C.CloseCharacterInfo += () => Did.Add("close window");
            C.OpenOwnPet += () => Did.Add("own pet");
            C.UnsummonOwnPet += () => Did.Add("unsummon");
            C.OpenCoupleAction += id => Did.Add("couple " + id);
            C.ProposeTarget += n => Did.Add("propose " + n);
            C.PartyButtonChosen += b => Did.Add("party button " + b);
            C.ItemClicked += (id, t) => Did.Add($"item {id} {t.Name}");
            if (phone)
            {
                var window = new PhoneMenuWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneMenuWindow.LayoutWidth), new PhonePartsTests.Letters())) { Clock = () => now, Click = () => { } };
                Phone = new PhoneMenuHost(C, window, 1920, 1080);
                (Phone.Player.StageW, Phone.Player.StageH) = (1920, 1080);
                H = new UiHost(Phone.Player, C, m);
                Assert.That(H.Load(), Is.True);
                double scale = window.M.Screen.Height / 1080.0;
                Phone.Place((window.M.Screen.Width - 1920 * scale) / 2, 0, scale);
            }
            else H = Load(C, m);
            var answers = H.Player.External;
            H.Player.External = (n, a) =>
            {
                if (a.Length > 0 && Rt.ToString(a[0]) == "MenuItemClick") Called.Add(string.Join(" ", a.Select(x => $"{x.GetType().Name} {Rt.ToString(x)}")));
                return answers?.Invoke(n, a);
            };
        }

        public string Whispered => Rt.ToString(chat.Get(chat.Child("m_textInput") as AsObject, "text"));
        public AsDisplayObject Shown => C.ShownList;

        public void Click(double x, double y)
        {
            now += 1;
            H.Player.MouseMove(x, y); Tick();
            H.Player.MouseButton(true); Tick();
            H.Player.MouseButton(false); Tick();
        }
        public void Tick(int n = 2) { for (int i = 0; i < n; i++) H.Player.Tick(); }

        /// <summary>The middle of a line on the stage.</summary>
        public (double X, double Y) At(int id)
        {
            if (Phone != null)
            {
                Phone.Window.Settle();
                var s = Phone.Window.M.Screen;
                var b = Phone.Window.Popup.Find(PhoneMenuWindow.PartOf(id)).Box;
                double scale = s.Height / 1080.0;
                return ((b.X + b.W / 2.0 - (s.Width - 1920 * scale) / 2) / scale, (b.Y + b.H / 2.0) / scale);
            }
            Tick(20);
            string label = Label(id);
            // two lines can have the same words: they stand in the menu's order
            int before = C.Items.TakeWhile(i => i != id).Count(i => Label(i)?.Trim() == label.Trim());
            var field = FieldsOf(Shown).Where(f => f.text.Trim() == label.Trim() && f.EffectivelyVisible).OrderBy(f => f.GetBounds(null).Y).ElementAt(before);
            var r = field.GetBounds(null);
            return (r.X + r.W / 2, r.Y + r.H / 2);
        }

        public string Label(int id) => id switch
        {
            PopupMenuController.SummonParty => H.Player.Translate?.Invoke("$s_party_recall_button") ?? "$s_party_recall_button",
            PopupMenuController.CreateClub => H.Player.Translate?.Invoke("$s_party_createclub_button") ?? "$s_party_createclub_button",
            PopupMenuController.CopyMessage => null,
            _ => m.Tables.PopupMenuName(id),
        };

        public PlayerState Self => m.Player;
        public bool StreamerMode { set => m.StreamerMode = () => value; }
    }

    static IEnumerable<AsTextField> FieldsOf(AsDisplayObject o)
    {
        if (o is AsTextField t) yield return t;
        if (o is AsContainer c) foreach (var k in c.Children) foreach (var f in FieldsOf(k)) yield return f;
    }

    static readonly long[] lastEntity = { 1000 };   // one counter for every test: an id is never given twice
    static void OpenOn(PlayerMenu m, string name, long id, bool alive = true) =>
        m.C.OpenOnFieldPc(Interlocked.Increment(ref lastEntity[0]), 2, new PopupMenuTarget { Name = name, CharacterId = id, AccountId = id + 100, Alive = alive, World = new(500, 400, 0) });

    static readonly PopupPetInfo OwnPet = new(7, PartyFixture.SelfCharacterId, "Me", 0x1111), OtherPet = new(8, 4002, "Other", 0x2222);
    static void OpenPet(PlayerMenu m, bool own) =>
        m.C.OpenOnFieldPet(Interlocked.Increment(ref lastEntity[0]), own, new PopupMenuTarget { Name = "Pet", Level = 10, World = new(500, 400, 0) }, own ? OwnPet : OtherPet);

    /// <summary>Every line the menu can have, and a menu that has it.</summary>
    static readonly (int Id, Action<PlayerMenu> Open)[] PlayerMenuLines =
    {
        (PopupMenuController.ViewOwnCharacter, m => m.C.OpenForPartySlot(500, 400, PartyFixture.SelfCharacterId, m.Self)),
        (PopupMenuController.LeaveParty, m => m.C.OpenForPartySlot(500, 400, PartyFixture.SelfCharacterId, m.Self)),
        (PopupMenuController.ReadyCheck, m => m.C.OpenForPartySlot(500, 400, PartyFixture.SelfCharacterId, m.Self)),
        (PopupMenuController.SummonParty, m => m.C.OpenForPartySlot(500, 400, 3, m.Self)),
        (PopupMenuController.CreateClub, m => m.C.OpenForPartySlot(500, 400, 3, m.Self)),
        (PopupMenuController.KickFromParty, m => m.C.OpenForPartySlot(500, 400, 3, m.Self)),
        (PopupMenuController.MakePartyLeader, m => m.C.OpenForPartySlot(500, 400, 3, m.Self)),
        (PopupMenuController.VoteToKick, m => m.C.OpenForPartySlot(500, 400, 3, m.Self)),
        (PopupMenuController.Unfriend, m => m.C.OpenForPartySlot(500, 400, 3, m.Self)),
        (PopupMenuController.Unblock, m => m.C.OpenForPartySlot(500, 400, 4, m.Self)),
        (PopupMenuController.EditBlockReason, m => m.C.OpenForPartySlot(500, 400, 4, m.Self)),
        (PopupMenuController.ViewCharacter, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.Whisper, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.Trade, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.InviteToGroupChat, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.VisitHouse, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.InviteToMyHome, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.Propose, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.AddFriend, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.InviteToParty, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.InviteToGuild, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.GrantFurnishingRights, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.Block, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.HomeBlockAdd, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.CoupleAction, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.HomeSmite, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.HomeKick, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.Report, m => OpenOn(m, "Visitor", 4002)),
        (PopupMenuController.HomeRevive, m => OpenOn(m, "Visitor", 4002, alive: false)),
        (PopupMenuController.HomeBlockRemove, m => OpenOn(m, "FixtureMage", 6)),
        (PopupMenuController.HomeBlockMemo, m => OpenOn(m, "FixtureMage", 6)),
        (PopupMenuController.ViewPet, m => OpenPet(m, false)),
        (PopupMenuController.UnsummonPet, m => OpenPet(m, true)),
        (PopupMenuController.CopyMessage, m => m.C.OpenForCopyLine(500, 400, "a line of the chat")),
    };

    [Test, GameData]
    public void EachLineOfThePhonesMenuSendsWhatTheOriginalsLineSends()
    {
        PlayerMenu original = new(false), phone = new(true);
        Assert.Multiple(() =>
        {
            foreach (var (id, open) in PlayerMenuLines)
            {
                open(original); open(phone);
                Assert.That(phone.C.Items, Is.EqualTo(original.C.Items), $"{id:x}: the same lines");
                Assert.That(phone.C.Items, Does.Contain(id), $"{id:x}: the menu has the line");
                if (!phone.C.Items.Contains(id)) continue;
                bool Worded(int line) => line == PopupMenuController.CopyMessage || !string.IsNullOrWhiteSpace(phone.Label(line));
                Assert.That(phone.Phone.Window.Lines.Select(l => l.Id), Is.EqualTo(phone.C.Items.Where(Worded)), $"{id:x}: every line is drawn, in the order of the original");
                if (!Worded(id)) { original.C.ClosePopup(); phone.C.ClosePopup(); continue; }    // the global data has no words for the home's block list
                if (id == PopupMenuController.CopyMessage) original.C.OnCallback("MenuItemClick", new object[] { (uint)id });
                else { var (ox, oy) = original.At(id); original.Click(ox, oy); }
                var (x, y) = phone.At(id);
                phone.Click(x, y);
                Assert.That(phone.Did, Is.EqualTo(original.Did), $"{id:x}: what the line does");
                Assert.That(phone.Did, id == PopupMenuController.Whisper ? Is.Empty : Is.Not.Empty, $"{id:x}: the line does something");
                if (id != PopupMenuController.CopyMessage) Assert.That(phone.Called, Is.EqualTo(original.Called), $"{id:x}: the call of the movie");
                Assert.That(phone.Called, Has.Count.EqualTo(1), $"{id:x}: once");
                Assert.That(phone.Shown, Is.Null, $"{id:x}: the menu is gone");
                // the finger again at the same place, and the frame that closes the menu
                phone.Click(x, y);
                phone.C.Update(); original.C.Update();
                Assert.That((phone.Called.Count, phone.C.IsClosed), Is.EqualTo((1, true)), $"{id:x}: a second tap");
                foreach (var m in new[] { original, phone }) { m.C.ClosePopup(); m.Did.Clear(); m.Called.Clear(); }
            }
            Assert.That(phone.Whispered, Is.EqualTo(original.Whispered).And.Contains("Visitor"));
            Assert.That(phone.H.RT.Errors, Is.Empty);
        });
    }

    [Test, GameData]
    public void ALineOfThePhonesMenuThatNoLongerHoldsDoesNothing()
    {
        void Gone(string why, int id, Action<PlayerMenu> open, Action<PlayerMenu> change)
        {
            var m = new PlayerMenu(true);
            open(m);
            Assert.That(m.C.Items, Does.Contain(id), why);
            change(m);
            var (x, y) = m.At(id);
            m.Click(x, y);
            m.C.Update();
            Assert.That((m.Did.Count, m.Called.Count, m.C.IsClosed), Is.EqualTo((0, 0, true)), why);
        }
        void Member(PlayerMenu m) => m.C.OpenForPartySlot(500, 400, 3, m.Self);
        Assert.Multiple(() =>
        {
            Gone("the lead went to another", PopupMenuController.KickFromParty, Member, m => m.C.Party.Apply(new PartyLeaderChange(3), PartyFixture.SelfCharacterId, false));
            Gone("the member left", PopupMenuController.KickFromParty, Member, m => m.C.Party.Apply(new PartyLeave(3, false), PartyFixture.SelfCharacterId, false));
            Gone("the player left the field", PopupMenuController.Trade, m => OpenOn(m, "Visitor", 4002), m => m.C.PlayerInField = _ => false);
            Gone("blocked meanwhile", PopupMenuController.Block, m => OpenOn(m, "Visitor", 4002),
                m => m.C.Buddies.Add(new BuddyInfo { Id = 9, CharacterId = 4002, Name = "Visitor", Blocked = true }));
            Gone("a friend meanwhile", PopupMenuController.AddFriend, m => OpenOn(m, "Visitor", 4002),
                m => m.C.Buddies.Add(new BuddyInfo { Id = 9, CharacterId = 4002, Name = "Visitor" }));
            Gone("left the own home", PopupMenuController.HomeKick, m => OpenOn(m, "Visitor", 4002), m => m.C.InOwnHome = () => false);
            Gone("the party's buttons went", PopupMenuController.CreateClub, Member, m => m.C.PartyButtonsInMenu = () => PartyButtons.None);
        });
    }

    [Test, GameData]
    public void ThePhonesMenuHasNoLineWithoutWords()
    {
        var m = new PlayerMenu(true);
        foreach (var (id, open) in PlayerMenuLines)
        {
            open(m);
            var lines = m.Phone.Window.Lines;
            Assert.That(lines.Select(l => l.Label), Has.None.Matches<string>(string.IsNullOrWhiteSpace), $"{id:x}");
            m.C.ClosePopup();
        }
        // the global client's data has none for the home's block list
        m.H.Invoke(m.H.Entity, "open", new Dictionary<string, object>
        {
            ["menu"] = new List<object>
            {
                new Dictionary<string, object> { ["id"] = (uint)PopupMenuController.Block, ["label"] = "Block" },
                new Dictionary<string, object> { ["id"] = (uint)PopupMenuController.HomeBlockAdd, ["label"] = "" },
            },
            ["name"] = "Visitor", ["posx"] = 1f, ["posy"] = 1f,
        });
        Assert.That(m.Phone.Window.Lines.Select(l => l.Id), Is.EqualTo(new[] { PopupMenuController.Block }));
    }

    [Test, GameData]
    public void InStreamerModeThePhonesMenuDoesNotShowTheName()
    {
        PlayerMenu original = new(false), phone = new(true);
        string Title(PlayerMenu m)
        {
            OpenOn(m, "Visitor", 4002);
            m.Phone.Window.Settle();
            return string.Concat(m.Phone.Window.Popup.Find("title").Texts.Select(t => t.Text));
        }
        Assert.That(Title(phone), Is.EqualTo("Visitor"));
        phone.C.ClosePopup();
        original.StreamerMode = phone.StreamerMode = true;
        string hidden = Title(phone);
        Assert.That(hidden, Is.Not.Empty.And.Not.Contains("Visitor"));
        OpenOn(original, "Visitor", 4002);
        original.Tick(20);
        Assert.That(FieldsOf(original.Shown).Select(f => f.text.Trim()), Does.Contain(hidden), "the name the original shows");
    }

    [Test, GameData]
    public void EveryLineTheMenuCanHaveIsAmongTheTestedOnes()
    {
        var c = new PopupMenuController();
        Load(c, Model(), 1);
        var handled = (HashSet<int>)typeof(PopupMenuController).GetField("Handled", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
        Assert.That(PlayerMenuLines.Select(l => l.Id), Is.EquivalentTo(handled));
    }

    [Test, GameData]
    public void ATapBesideThePhonesMenuOrTheBackKeyClosesItAndNothingElse()
    {
        var m = new PlayerMenu(true);
        OpenOn(m, "Visitor", 4002);
        Assert.That(m.Shown, Is.Not.Null);
        Assert.That(m.H.Player.MouseTarget(1900, 1070), Is.Not.Null, "beside the menu the finger is still the menu's");
        m.Click(1900, 1070);
        m.C.Update();
        Assert.That((m.C.IsClosed, m.Shown, m.Did.Count, m.Called.Count), Is.EqualTo((true, (AsDisplayObject)null, 0, 0)));
        OpenOn(m, "Visitor", 4002);
        Assert.That(m.C.EscapeKey(), Is.True);
        Assert.That((m.C.IsClosed, m.Phone.Window.Open, m.Did.Count, m.Called.Count), Is.EqualTo((true, false, 0, 0)));
        Assert.That(m.C.EscapeKey(), Is.False, "the next one is the game's");
        // a kept controller goes back to the movie
        OpenOn(m, "Visitor", 4002);
        m.Phone.Release();
        Assert.That((m.C.Opening, m.Phone.Window.Open), Is.EqualTo(((Func<UiHost, AsObject>)null, false)));
    }

    [Test, GameData]
    public void ThePhonesMenuOpensBesideTheFinger()
    {
        foreach (var screen in new[] { PhonePartsTests.Phone, new PhoneScreen(1280, 720, 267) })
        {
            var m = new PlayerMenu(true, screen);
            (double X, double Y) finger = (screen.Width * 0.2, screen.Height * 0.4);
            m.Phone.Finger = () => finger;
            m.C.OpenForPartySlot(1, 1, PartyFixture.SelfCharacterId, m.Self);      // a short menu: there is room beside the finger
            m.Phone.Window.Settle();
            var box = m.Phone.Window.Popup.Box;
            Assert.That(box.X - finger.X, Is.EqualTo(m.Phone.Window.Clear).Within(1), "clear of the finger");
            Assert.That(finger.Y, Is.InRange(box.Y, box.Bottom));
            // without a press: at the place the controller gives
            m.C.ClosePopup();
            m.Phone.Finger = () => null;
            m.C.OpenForPartySlot(300, 300, PartyFixture.SelfCharacterId, m.Self);
            m.Phone.Window.Settle();
            double scale = screen.Height / 1080.0;
            Assert.That(m.Phone.Window.Popup.Box.X, Is.EqualTo((screen.Width - 1920 * scale) / 2 + 300 * scale + m.Phone.Window.Clear).Within(1.5));
        }
    }
}
