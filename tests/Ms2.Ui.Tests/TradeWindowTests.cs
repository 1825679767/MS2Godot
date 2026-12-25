using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The trade window drawn by the engine, over its real controller: every press sends what it stands for once, what the partner
/// changes takes the locks away and is marked, and nothing of an open trade is lost when the window becomes another one.</summary>
[DataFixture]
public partial class TradeWindowTests
{
    static Item Offered(long uid, uint count = 1)
    {
        var o = Item.Create(new ItemData { Id = 20000001, SlotMax = 99 }, 1);
        (o.Uid, o.Count) = (uid, count);
        return o;
    }

    sealed class Table
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<int> Boxes = new();
        public readonly List<Action<bool>> Answers = new();
        public readonly TradeDialogController C;
        public UiHost Host;
        public bool Summary, Hidden;
        public long Owned = 500_000;
        public TradeState W => (TradeState)C.Native;
        public TradeWindow Pc => (TradeWindow)C.Native;
        readonly UiModel model;
        readonly PackSet packs = TestData.Packs(DataSets.Dir());

        public Table(bool movie = false)
        {
            model = new UiModel(new GameTables(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true, StreamerMode = () => Hidden };
            (model.Tables.TradeMinMeso, model.Tables.TradeMaxMeso) = (100, 1_000_000);
            C = new TradeDialogController
            {
                Book = new TradeBook { Send = Sent.Add, Common = id => $"#{id:x}" }, OwnedMeso = () => Owned, SummaryEnabled = () => Summary,
                ShowBox = (_, type) => Boxes.Add(type), AskSummary = (_, answer) => { Answers.Add(answer); return Answers.Count; }, DropSummaryBox = _ => { },
            };
            Open(movie);
            Sent.Clear();
        }

        public void Open(bool movie)
        {
            C.Native = null;
            Player p;
            if (movie) (_, p) = TestData.Movies(packs).Open(C.Movie, r => r.Budget = 40_000_000);
            else p = (stage = new TradeWindowHost(C)).Player;
            (p.StageW, p.StageH) = (1280, 900);
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, model);
            Assert.That(Host.Load(), Is.True);
        }

        /// <summary>The open window becomes another one, as the hud replaces it.</summary>
        public void Swap(bool movie)
        {
            var (was, old) = (C.TakeShown(), Host);
            old.Unload();
            stage?.Release();
            stage = null;
            Open(movie);
            C.ShowAgain(was);
            for (int i = 0; i < 5; i++) Host.Player.Tick();
        }
        /// <summary>The server's answer to mesos: what is owned, and what lies in the trade.</summary>
        public void Answer(long owned, long laid) { Owned = owned; C.OnStatus(StatusEvent.Meso); C.SetSideMeso(1, laid); }

        public NativeWindowHost Stage => stage;
        NativeWindowHost stage;
        /// <summary>A frame of a window that moves.</summary>
        public void Pass(double seconds) { if (stage is { Running: true }) stage.Advance(seconds); }
        public IOutPacket[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
        static (double, double) Middle(TradeSpot spot) => TradeWindow.Box(spot) is var b ? (b.X + b.Width / 2, b.Y + b.Height / 2) : default;
        static (double, double) Row(int slot) => TradeWindow.RowPlace(slot) is var p ? (p.X + 30, p.Y + 30) : default;
        public void Click(TradeSpot spot) { var (x, y) = Middle(spot); Pc.MouseDown(x, y); Pc.MouseUp(x, y, false); }
        public void RightClick(int slot) { var (x, y) = Row(slot); Pc.RightDown(x, y); Pc.RightUp(x, y); }
        public void Type(string text) { W.TypeMeso(); Host.Player.TypeInto(W.Meso.Field, text); }
        public void BothLock() { C.SetLatch(true, true); C.SetLatch(false, true); }
    }

    [Test, GameData]
    public void InStreamerModeThePartnerIsNotNamed()
    {
        var t = new Table();
        t.C.Book.Begin(9, "Partner", "");
        t.Swap(false);
        Assert.That(t.W.NameOf(false), Is.EqualTo("Partner"));
        t.Hidden = true;
        t.C.OnStreamerModeChanged();
        Assert.That(t.W.NameOf(false), Is.Not.Empty.And.Not.Contain("Partner"));
        t.Swap(false);
        Assert.That(t.W.NameOf(false), Is.Not.Empty.And.Not.Contain("Partner"), "nor in the window it becomes");
        t.Hidden = false;
        t.C.OnStreamerModeChanged();
        Assert.That(t.W.NameOf(false), Is.EqualTo("Partner"));
    }

    static readonly IOutPacket[] Nothing = Array.Empty<IOutPacket>();

    [Test, GameData]
    public void TheLockGoesOutOnceUntilItIsAnswered()
    {
        var t = new Table();
        t.Click(TradeSpot.Lock); t.Click(TradeSpot.Lock);
        Assert.That(t.Take().Where(p => p.Equals(TradeRequest.Lock())).Count(), Is.EqualTo(1));
        Assert.That((t.W.CanLock, t.W.Editable), Is.EqualTo((false, false)));
        t.C.SetLatch(true, true);
        t.Click(TradeSpot.Lock);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "a locked side has no lock button");
        t.C.SetLatch(true, false);
        t.Click(TradeSpot.Lock);
        Assert.That(t.Take(), Does.Contain(TradeRequest.Lock()));
    }

    [Test, GameData]
    public void ALockThatIsRefusedOrNeverAnsweredCanBePressedAgain()
    {
        var t = new Table();
        t.Click(TradeSpot.Lock);
        t.C.RequestFailed(1);
        Assert.That(t.W.CanLock, Is.True);
        t.Click(TradeSpot.Lock);
        t.Pc.Advance(TradeState.LongestWait - .1);
        Assert.That(t.W.CanLock, Is.False);
        t.Pc.Advance(.2);
        Assert.That((t.W.CanLock, t.Pc.Counting), Is.EqualTo((true, false)));
    }

    [Test, GameData]
    public void TheConfirmNeedsBothLocksAndGoesOutOnce()
    {
        var t = new Table();
        t.Click(TradeSpot.Confirm);
        t.C.SetLatch(true, true);
        t.Click(TradeSpot.Confirm);
        Assert.That(t.Take(), Is.EqualTo(Nothing));
        t.C.SetLatch(false, true);
        t.Click(TradeSpot.Confirm); t.Click(TradeSpot.Confirm); t.Click(TradeSpot.Cancel);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() }));
        Assert.That(t.C.IsClosed, Is.False, "Cancel waits as Confirm does");
        t.C.SetLatch(false, false);
        Assert.That((t.W.CanConfirm, t.W.CanCancel), Is.EqualTo((false, true)), "the partner unlocked: nothing to confirm, and the trade can be left");
        t.C.SetLatch(false, true);
        Assert.That(t.W.CanConfirm, Is.True);
    }

    [Test, GameData]
    public void TheQuestionBeforeTheConfirmGivesTheButtonsBackOnNo()
    {
        var t = new Table { Summary = true };
        t.BothLock();
        t.Click(TradeSpot.Confirm); t.Click(TradeSpot.Confirm);
        Assert.That((t.Answers.Count, t.Sent.Count, t.W.CanConfirm), Is.EqualTo((1, 0, false)));
        t.Answers[0](false);
        Assert.That((t.Sent.Count, t.W.CanConfirm, t.W.CanCancel), Is.EqualTo((0, true, true)));
        t.Click(TradeSpot.Confirm);
        t.Answers[1](true);
        t.Answers[1](true);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() }));
        Assert.That(t.W.CanConfirm, Is.False);
    }

    /// <summary>With the question switched off the confirm goes out at once, except where items would find no room.</summary>
    [Test, GameData]
    public void AFullBagIsAskedAboutAlsoWithTheQuestionOff()
    {
        var t = new Table();
        t.C.BagTakes = offered => offered.All(i => i == null);
        t.BothLock();
        t.Click(TradeSpot.Confirm);
        Assert.That((t.Answers.Count, t.Take().Length), Is.EqualTo((0, 1)));

        t = new Table();
        t.C.BagTakes = offered => offered.All(i => i == null);
        t.C.SetTradeSlotItem(false, 0, Offered(12));
        t.BothLock();
        t.Click(TradeSpot.Confirm);
        Assert.That((t.Answers.Count, t.Take().Length), Is.EqualTo((1, 0)));
        Assert.That(t.C.SummaryText(), Does.Contain(TradeSummary.NoRoomWarning));
        t.Answers[0](true);
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() }));
    }

    [Test, GameData]
    public void CancelAndTheCrossLeaveTheTradeOnce([Values(TradeSpot.Cancel, TradeSpot.Close)] TradeSpot by)
    {
        var t = new Table();
        t.Click(by); t.Click(by);
        for (int i = 0; i < 60 && !t.C.IsClosed; i++) { t.Host.Player.Tick(); t.Pass(1.0 / 60); }     // the window shrinks first
        Assert.That((t.C.IsClosed, t.Take().Length), Is.EqualTo((true, 1)));
    }

    [Test, GameData]
    public void MyItemIsAskedBackOnceAndNeverWhileLocked()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(true, 2, Offered(11, 5));
        t.C.SetTradeSlotItem(false, 2, Offered(12));
        int mine = TradeState.Numbered(true, 2);
        t.RightClick(mine); t.RightClick(mine);
        t.RightClick(TradeState.Numbered(true, 3));
        t.RightClick(TradeState.Numbered(false, 2));
        Assert.That(t.Take(), Has.Length.EqualTo(1));
        t.C.RequestFailed(1);
        t.RightClick(mine);
        Assert.That(t.Take(), Has.Length.EqualTo(1), "refused: it can be asked again");
        t.C.ClearTradeSlot(true, 2);
        t.C.SetTradeSlotItem(true, 2, Offered(13));
        t.C.SetLatch(true, true);
        t.RightClick(mine);
        Assert.That(t.Take(), Is.EqualTo(Nothing), "locked");
    }

    [Test, GameData]
    public void WhatThePartnerChangesAfterMyLockIsMarkedUntilILockAgain()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(false, 0, Offered(12));
        t.C.SetSideMeso(0, 300);
        Assert.That(t.W.AnyChanged, Is.False, "before a lock an offer is only made");
        t.BothLock();
        t.C.SetLatch(true, false); t.C.SetLatch(false, false);
        t.C.ClearTradeSlot(false, 0);
        t.C.SetSideMeso(0, 200);
        Assert.That((t.W.ChangedSlot(0), t.W.ChangedSlot(1), t.W.ChangedMeso), Is.EqualTo((true, false, true)));
        Assert.That((t.W.CanConfirm, t.W.CanLock, t.W.PartnerMeso), Is.EqualTo((false, true, "200")));
        t.C.SetLatch(true, true);
        Assert.That(t.W.AnyChanged, Is.False);
    }

    [Test, GameData]
    public void TypedMesosAreGroupedLimitedAndSentWhenDone()
    {
        var t = new Table();
        t.Type("0012345");
        Assert.That(t.W.MesoText, Is.EqualTo("12,345"));
        Assert.That(t.Take(), Is.EqualTo(Nothing), "nothing while typing");
        t.W.EndMeso();
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(12345) }));
        Assert.That(t.C.EnterKey(), Is.False, "Enter with nothing typed is not the window's");
        t.Type("200");
        Assert.That((t.C.EnterKey(), t.C.EnterKey()), Is.EqualTo((true, false)));
        Assert.That(t.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(200) }), "Enter ends the typing once");
        t.Type("900000");
        Assert.That(t.W.MesoText, Is.EqualTo("500,000"), "no more than is owned");
        t.W.Meso.SetText("");
        t.W.EndMeso();
        Assert.That(t.W.MesoText, Is.EqualTo("0"));
    }

    /// <summary>The press on Lock ends the typing; when the number is refused by that, the same press must not lock what the player
    /// did not type.</summary>
    [Test, GameData]
    public void APressOnLockThatEndsARefusedNumberDoesNotLock()
    {
        var t = new Table();
        t.Type("50");                       // under the least
        t.Host.Player.SetFocus(null, null); // as a press beside the field does
        t.Click(TradeSpot.Lock);
        Assert.That(t.Boxes, Has.Count.EqualTo(1));
        Assert.That(t.Take(), Does.Not.Contain(TradeRequest.Lock()));
        t.Click(TradeSpot.Lock);
        Assert.That(t.Take(), Does.Contain(TradeRequest.Lock()));
    }

    /// <summary>The window becomes another one in the middle of a trade ("Original windows", or a screen turned): nothing is sent, and
    /// both offers, my mesos and the locks are there again.</summary>
    [Test, GameData]
    public void AnOpenTradeGoesOnInTheOtherWindow()
    {
        var t = new Table();
        t.C.SetTradeSlotItem(true, 1, Offered(11, 5));
        t.C.SetTradeSlotItem(false, 4, Offered(12));
        t.C.SetSideMeso(0, 2000); t.C.SetSideMeso(1, 1500);
        t.BothLock();
        foreach (bool movie in new[] { true, false })
        {
            var was = t.C.TakeShown();
            t.Open(movie);
            t.C.ShowAgain(was);
            for (int i = 0; i < 5; i++) t.Host.Player.Tick();
            Assert.That((t.C.MineLatched, t.C.PartnerLatched, t.C.IsClosed), Is.EqualTo((true, true, false)));
            Assert.That((t.C.TradeSlotItem(TradeDialogController.SlotName(true, 1))?.Uid, t.C.TradeSlotItem(TradeDialogController.SlotName(false, 4))?.Uid), Is.EqualTo((11, 12)));
        }
        Assert.That(t.Take(), Is.EqualTo(Nothing));
        Assert.That((t.W.CanConfirm, t.W.CanLock, t.W.MesoText, t.W.PartnerMeso), Is.EqualTo((true, false, "1,500", "2,000")));
        Assert.That((t.W.ItemIn(TradeState.Numbered(true, 1)), t.W.ItemIn(TradeState.Numbered(false, 4))), Is.EqualTo((11, 12)));
    }

    /// <summary>The words and numbers are those of the movie's window over the same trade.</summary>
    [Test, GameData]
    public void TheTextsAreTheMoviesOwn()
    {
        Table native = new(), movie = new(movie: true);
        foreach (var t in new[] { native, movie })
        {
            t.C.SetTradeSlotItem(true, 0, Offered(11, 5));
            t.C.SetSideMeso(0, 2000); t.C.SetSideMeso(1, 1500);
            for (int i = 0; i < 5; i++) t.Host.Player.Tick();
        }
        string Of(string name) => Rt.ToString(movie.Host.Get(movie.Host.Child(name), "text"));
        static string Bare(string html) => System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", "");
        foreach (bool mine in new[] { true, false })
        {
            string side = mine ? "my" : "target";
            Assert.That(Bare(native.W.FeeOf(mine)), Is.EqualTo(Of($"m_{side}TradeFee")));
            Assert.That(Bare(native.W.MesoLineOf(mine)), Is.EqualTo(Of($"m_{side}MesoNumberString")));
            Assert.That(native.W.NameOf(mine), Is.EqualTo(Of($"m_{side}Name")));
        }
        Assert.That(Bare(native.W.FeeNotice), Is.EqualTo(Of("m_feeNotice")));
        Assert.That(native.W.PartnerMeso, Is.EqualTo(Rt.ToString(movie.Host.Get(movie.Host.Child("m_targetInputMeso"), "text"))));
    }
}
