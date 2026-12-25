using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The enchant npc choice (uienchantselectdialog as UIEnchantSelectDialog, UI 0x4e91): OnLoadComplete's buttons and
/// recommend marker (@0x140e29410) and OnTypeButtonClick (@0x140e29860).</summary>
[DataFixture]
public class EnchantSelectDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    sealed class Rig
    {
        public EnchantSelectDialogController C = new();
        public List<int> Talks = new();
        public List<(string, string)> Opened = new();
        public List<string> Notices = new();
        public bool Battle, HasScript = true;
        public UiModel Model;
        public UiHost Host;
        public Player Player;

        public PhoneEnchantSelectWindow W;
        public double Now;
        public Dictionary<string, string> Words;

        public Rig(bool recommend = false, PhoneScreen? phone = null, double text = 1, string language = "en")
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            if (recommend) Model.Features.Add(EnchantSelectDialogController.RecommendFeature);
            C.TalkRefused = () => Battle;
            C.BeginTalk = npc => { Talks.Add(npc); return HasScript; };
            C.OpenTalkDialog = (d, m) => Opened.Add((d, m));
            C.NoticeText += Notices.Add;
            if (phone is { } screen)
            {
                W = new PhoneEnchantSelectWindow(new PhoneKit(new PhoneMetrics(screen, PhoneEnchantSelectWindow.LayoutWidth, text), new PhonePartsTests.Letters())) { Clock = () => Now };
                var h = new PhoneEnchantSelectHost(C, W);
                Player = h.Player;
                Player.StageW = 1280; Player.StageH = 720;
                Words = GameStrings.FlashTable(packs, language, LobbyFeatures.LocaleOf(packs));
                Player.Translate = k => Words.GetValueOrDefault(k) ?? k;
                Host = new UiHost(Player, C, Model);
                Assert.That(Host.Load(), Is.True);
                W.Settle();
                return;
            }
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Player = p;
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) Player.Tick();
        }

        public void Tap(string part)
        {
            var b = W.Popup.Find(part).Box;
            Tap(b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }

        public void Tap(double x, double y) { W.MouseDown(x, y); W.MouseUp(x, y, false); Now += 0.05; W.Settle(); }

        public bool Closed() { for (int i = 0; i < 120 && !C.IsClosed; i++) Player.Tick(); return C.IsClosed; }

        public bool Listens(string child) => Host.Child(child) is { } b && Rt.ToBoolean(Host.Invoke(b, "hasEventListener", "buttonClick"));
    }

    [GameData]
    [Test]
    public void TheButtonsListenAndTheMarkerFollowsTheFeature()
    {
        var r = new Rig();
        Assert.That(r.Listens("m_type1Button"), Is.True);
        Assert.That(r.Listens("m_type2Button"), Is.True);
        Assert.That(r.Listens("m_close"), Is.True);
        Assert.That(r.Host.Child("m_recommendType2"), Is.Not.Null);
        Assert.That(r.C.RecommendShown, Is.False);
        Assert.That(new Rig(recommend: true).C.RecommendShown, Is.True);
    }

    [GameData]
    [TestCase(1, EnchantSelectDialogController.LotteryNpc, "lottery")]
    [TestCase(2, EnchantSelectDialogController.ExpNpc, "expMode")]
    public void ATypeBeginsItsNpcTalkOpensTheEnchantModeAndCloses(int button, int npc, string mode)
    {
        var r = new Rig();
        r.C.OnTypeButtonClick(button);
        Assert.That(r.Talks, Is.EqualTo(new[] { npc }));
        Assert.That(r.Opened, Is.EqualTo(new[] { ("ItemEnchantDialog", mode) }));
        Assert.That(r.Closed(), Is.True);
    }

    /// <summary>The movie's button reports each click of a double click, and the window goes a frame after the first.</summary>
    [GameData]
    [Test]
    public void ADoubleClickBeginsOneTalk()
    {
        var r = new Rig();
        r.C.OnTypeButtonClick(1);
        r.C.OnTypeButtonClick(1);
        Assert.That(r.Talks, Has.Count.EqualTo(1));
        Assert.That(r.Opened, Has.Count.EqualTo(1));
    }

    [GameData]
    [TestCase(1, EnchantSelectDialogController.LotteryNpc, "lottery")]
    [TestCase(2, EnchantSelectDialogController.ExpNpc, "expMode")]
    public void OnAPhoneATapChoosesOnce(int kind, int npc, string mode)
    {
        var r = new Rig(phone: PhonePartsTests.Phone);
        var at = r.W.Popup.Find("choose " + kind).Box;
        r.Tap(at.X + 5, at.Y + 5);
        r.Tap(at.X + 5, at.Y + 5);
        Assert.That(r.Talks, Is.EqualTo(new[] { npc }));
        Assert.That(r.Opened, Is.EqualTo(new[] { ("ItemEnchantDialog", mode) }));
        Assert.That(r.Closed(), Is.True);
    }

    [GameData]
    [Test]
    public void OnAPhoneTheBattleStateRefusesAndKeepsTheChoice()
    {
        var r = new Rig(phone: PhonePartsTests.Phone) { Battle = true };
        r.Tap("choose 2");
        Assert.That(r.Talks, Is.Empty);
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.Closed(), Is.False);
        r.Battle = false;
        r.Now += 1;
        r.Tap("choose 2");
        Assert.That(r.Talks, Is.EqualTo(new[] { EnchantSelectDialogController.ExpNpc }));
    }

    [GameData]
    [TestCase("x")]
    [TestCase("beside")]
    [TestCase("back")]
    public void OnAPhoneTheChoiceIsLeftWithoutATalk(string how)
    {
        var r = new Rig(phone: PhonePartsTests.Phone);
        if (how == "x") r.Tap("close");
        else if (how == "beside") r.Tap(r.W.Popup.Box.X - 5, 700);
        else Assert.That(r.C.EscapeKey(), Is.True);
        Assert.That(r.Closed(), Is.True);
        Assert.That(r.Talks, Is.Empty);
    }

    static readonly PhoneScreen[] Phones = { new(1280, 720, 267), new(2400, 1080, 440, Left: 90), PhonePartsTests.Phone };

    /// <summary>The client's words fit the panel whole, with every text size, and the buttons are a finger large.</summary>
    [GameData]
    [Test]
    public void OnAPhoneTheChoiceShowsTheClientsWords([ValueSource(nameof(Phones))] PhoneScreen screen, [Values(1, 1.5)] double text,
        [Values] bool recommend, [Values("en", "de", "kr")] string language)
    {
        var r = new Rig(recommend, screen, text, language);
        var (m, all) = (r.W.M, r.W.Popup);
        string Words(int kind) => string.Join(" ", all.Parts.Where(p => p.Name.StartsWith("words " + kind)).SelectMany(p => p.Texts).Select(t => t.Text.Trim()));
        string Of(string key) => PhoneMarkup.Text(r.Words.GetValueOrDefault("$" + key) ?? "");
        static string Letters(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        Assert.Multiple(() =>
        {
            foreach (int kind in new[] { 1, 2 })
            {
                Assert.That(all.Find("name " + kind).Texts[0].Text, Is.EqualTo(Of($"s_enchant_select_type{kind}_title")));
                Assert.That(Of($"s_enchant_select_type{kind}_desc"), Is.Not.Empty);
                Assert.That(Letters(Words(kind)), Is.EqualTo(Letters(Of($"s_enchant_select_type{kind}_desc"))));
                var button = all.Find("choose " + kind).Box;
                foreach (var p in all.Parts.Where(p => p.Name.StartsWith("words " + kind))) Assert.That(p.Box.Bottom, Is.LessThanOrEqualTo(button.Y), p.Name);
                Assert.That(button.H, Is.GreaterThanOrEqualTo(m.Tap));
            }
            Assert.That(all.Find("recommended") != null, Is.EqualTo(recommend));
            Assert.That(r.C.RecommendShown, Is.EqualTo(recommend));
            Assert.That(all.Box.X >= m.SafeLeft && all.Box.Right <= m.SafeRight && all.Box.Y >= m.SafeTop && all.Box.Bottom <= m.SafeBottom, $"{all.Box}");
            foreach (var p in all.Parts) Assert.That(all.Box.Has(p.Box), p.Name);
        });
    }

    [GameData]
    [Test]
    public void TheBattleStateRefusesAndKeepsTheWindow()
    {
        var r = new Rig { };
        r.Battle = true;
        r.C.OnTypeButtonClick(1);
        Assert.That(r.Talks, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_error_talk_battle_state_force_talk") ?? "" }));
        Assert.That(r.Closed(), Is.False);
    }

    [GameData]
    [Test]
    public void NoScriptOrNoNpcOpensNothingButCloses()
    {
        var r = new Rig { };
        r.HasScript = false;
        r.C.OnTypeButtonClick(2);
        Assert.That(r.Talks, Is.EqualTo(new[] { EnchantSelectDialogController.ExpNpc }));
        Assert.That(r.Opened, Is.Empty);
        Assert.That(r.Closed(), Is.True);
        var r2 = new Rig();
        r2.C.OnTypeButtonClick(3);
        Assert.That(r2.Talks, Is.Empty);
        Assert.That(r2.Closed(), Is.True);
    }
}
