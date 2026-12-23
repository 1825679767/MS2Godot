using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GitHub issue #253: the Mapleopoly board's cells, corners, rewards, notices and size.</summary>
[DataFixture]
public class BlueMarbleBoardTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    sealed class Board
    {
        public readonly BlueMarbleGameDialogController C;
        public readonly UiHost Host;
        public readonly UiModel Model;
        public readonly Player Player;
        public readonly List<string> Sent = new();
        readonly Runtime rt;

        public Board(double stageW = 1922, double stageH = 1082, bool gms2 = false, IReadOnlyList<BlueMarbleReward> rewards = null)
        {
            var (packs, src) = Data();
            C = new BlueMarbleGameDialogController { IsGms2 = gms2, Rewards = () => rewards ?? Array.Empty<BlueMarbleReward>() };
            C.Send = m => { Sent.Add(m.ToString()); return true; };
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            (rt, Player) = src.Open(C.Movie, x => x.Budget = 40_000_000);
            Player.StageW = stageW;
            Player.StageH = stageH;
            Player.Translate = k => k;
            Host = new UiHost(Player, C, Model);
            Assert.That(Host.Load(), Is.True, string.Join("; ", rt.Errors));
        }

        public void Tick(int n) { for (int i = 0; i < n; i++) Player.Tick(); }

        public void Load(IReadOnlyList<MapleopolyCell> cells, int position = 0)
        {
            C.OnMessage(new MapleopolyMessage(MapleopolyMessage.Load, position, 0, 30001179, 1, cells, 0, 0, 0, 0, 0, 0));
            Tick(5);
        }

        public object Cell(int i, params string[] path) => path.Aggregate((object)Host.Child("board" + i), (o, name) => Host.Get(o, name));
        public string Text(int i, params string[] path) => Rt.ToString(Host.Get(Cell(i, path), "text"));
        public string Frame(int i) => Rt.ToString(Host.Get(Cell(i, "bg"), "currentLabel"));
        public bool Visible(object part) => Rt.ToBoolean(Host.Get(part, "visible"));
        public void NoErrors() => Assert.That(rt.Errors, Is.Empty);
    }

    static MapleopolyCell[] Cells(params (int At, MapleopolyCell Cell)[] set)
    {
        var cells = Enumerable.Repeat(new MapleopolyCell(0, 0, 0), BlueMarbleGameDialogController.LapCells).ToArray();
        foreach (var (at, cell) in set) cells[at] = cell;
        return cells;
    }

    /// <summary>An item of the data with a picture.</summary>
    static ItemData AnyItem(UiModel model) =>
        new[] { 20000001, 20000028, 20000029, 30000001, 20300078, 40100001, 30001179 }.Select(id => model.Tables.Items.Get(id)).First(d => d?.IconPath is { Length: > 0 });

    /// <summary>The four corner kinds each have their own picture and label: the start, the trap, the round trip and the treasure.</summary>
    [Test]
    [GameData]
    public void EachCornerHasItsOwnPictureAndLabel()
    {
        var b = new Board();
        b.Load(Cells((0, new(6, 0, 0)), (7, new(9, 0, 0)), (14, new(8, 0, 0)), (21, new(7, 3, 0))));
        foreach (var (cell, name) in new[] { (0, "starting"), (7, "paradise"), (14, "worldtour"), (21, "trap") })
        {
            Assert.That(b.Frame(cell), Is.EqualTo(name), $"cell {cell}'s picture");
            Assert.That(b.Visible(b.Cell(cell, "tag")), Is.True, $"cell {cell}'s label");
            Assert.That(b.Text(cell, "tag", "textField"), Is.EqualTo("$s_bluemarble_tag_" + name), $"cell {cell}'s label");
        }
        b.NoErrors();
    }

    /// <summary>The fields with an effect say it: miss, back, forward, to the start, roll again; back and forward with the distance.</summary>
    [Test]
    [GameData]
    public void EachEffectFieldHasItsText()
    {
        var b = new Board();
        b.Load(Cells((1, new(1, 0, 0)), (2, new(2, 5, 0)), (3, new(3, 3, 0)), (4, new(4, 0, 0)), (5, new(5, 0, 0))));
        foreach (var (cell, name, arg) in new[] { (1, "fail", 0), (2, "backward", 5), (3, "forward", 3), (4, "gotostarting", 0), (5, "dicemore", 0) })
        {
            string want = ClientFormat.Format(b.Model.Tables.Common("s_bluemarble_action_" + name), arg);
            Assert.That(want, Is.Not.Empty, name + " has a text in the data");
            Assert.That(b.Text(cell, "action"), Is.EqualTo(want), name);
        }
        Assert.That(b.Text(2, "action"), Does.Contain("5"));
        Assert.That(b.Text(3, "action"), Does.Contain("3"));
        b.NoErrors();
    }

    /// <summary>A landing on an effect field queues the field's own notice.</summary>
    [TestCase(2, "backward")]
    [TestCase(3, "forward")]
    [TestCase(4, "gotostarting")]
    [TestCase(5, "dicemore")]
    [GameData]
    public void AResultSaysTheFieldsText(int action, string name)
    {
        var b = new Board();
        b.Load(Cells(), 10);
        b.C.OnCallback("onDice", Array.Empty<object>());
        b.C.OnMessage(new MapleopolyMessage(MapleopolyMessage.Roll, 15, 0, 0, 0, null, 1, 2, 3, 0, 0, 0));
        b.C.OnMessage(new MapleopolyMessage(MapleopolyMessage.ResultKind, action switch { 2 => 12, 3 => 18, 4 => 28, _ => 15 }, 0, 0, 0, null, action, 0, 0, 3, 0, 0));
        var message = b.Host.Child("m_notifyMsg");
        string got = null;
        for (int i = 0; i < 1500 && got == null; i++)
        {
            b.Tick(1);
            if (Convert.ToInt32(b.Host.Get(message, "currentFrame")) > 1)
                got = Rt.ToString(b.Host.Get(b.Host.Get(b.Host.Get(message, "message"), "textField"), "text"));
        }
        Assert.That(got, Is.EqualTo(ClientFormat.Format(b.Model.Tables.Common("s_bluemarble_action_" + name), 3)));
        b.NoErrors();
    }

    /// <summary>The KMS board: a kind 10 cell is its item.</summary>
    [Test]
    [GameData]
    public void AnItemCellBindsItsItem()
    {
        var b = new Board();
        var item = AnyItem(b.Model);
        b.Load(Cells((3, new(MapleopolyCell.ItemKind, item.Id, 7))));
        var slot = b.Model.ItemSlots[Rt.ToString(b.Host.Get(b.Cell(3, "slot"), "binding"))];
        Assert.That((slot.Item.ItemId, slot.Item.Count, slot.Item.Rarity), Is.EqualTo((item.Id, 7u, item.Rank)));
        b.NoErrors();
    }

    /// <summary>The GMS2 board: a reward stands apart from the cell's kind (0 on a plain reward cell), with its rank.</summary>
    [Test]
    [GameData]
    public void AGms2CellBindsItsOwnReward()
    {
        var b = new Board(gms2: true);
        var item = AnyItem(b.Model);
        b.Load(Cells((3, new(0, 0, 7, item.Id, 3)), (7, new(9, 0, 2, item.Id, 4))));
        foreach (var (cell, count, rank) in new[] { (3, 7u, 3), (7, 2u, 4) })
        {
            var slot = b.Model.ItemSlots[Rt.ToString(b.Host.Get(b.Cell(cell, "slot"), "binding"))];
            Assert.That((slot.Item.ItemId, slot.Item.Count), Is.EqualTo((item.Id, count)), $"cell {cell}");
            Assert.That(slot.Item.Rarity, Is.EqualTo(item.Rank == 0 ? rank : item.Rank), $"cell {cell}");
        }
        Assert.That(b.Frame(7), Does.StartWith("paradise"), "a corner keeps its picture with a reward");
        b.NoErrors();
    }

    /// <summary>A GMS2 result shows its reward whatever the action; the KMS one only on an item or treasure field.</summary>
    [TestCase(true, 0, true)]
    [TestCase(false, 0, false)]
    [TestCase(false, 10, true)]
    [TestCase(false, 9, true)]
    [GameData]
    public void AResultShowsItsReward(bool gms2, int action, bool shown)
    {
        var b = new Board(gms2: gms2);
        b.Load(Cells(), 0);
        int item = AnyItem(b.Model).Id;
        b.C.OnCallback("onDice", Array.Empty<object>());
        b.C.OnMessage(new MapleopolyMessage(MapleopolyMessage.Roll, 5, 0, 0, 0, null, 1, 2, 3, 0, 0, 0));
        b.C.OnMessage(gms2
            ? new MapleopolyMessage(MapleopolyMessage.ResultKind, 5, 0, 0, 0, null, action, 0, 0, 0, 0, 0, item, 3, 1)
            : new MapleopolyMessage(MapleopolyMessage.ResultKind, 5, 0, 0, 0, null, action, 0, 0, item, 1, 0));
        var notice = b.Host.Child("m_notifyReward");
        bool saw = false;
        for (int i = 0; i < 1500 && !saw; i++) { b.Tick(1); saw = b.Visible(notice); }
        Assert.That(saw, Is.EqualTo(shown));
    }

    /// <summary>The ctor's m_58 = 0: nothing of the board shows before its message has filled it.</summary>
    [Test]
    [GameData]
    public void TheBoardIsHiddenUntilItsMessage()
    {
        var b = new Board();
        b.Tick(30);
        Assert.That(b.Visible(b.Host.Entity), Is.False, "before the message");
        b.Load(Cells());
        Assert.That(b.Visible(b.Host.Entity), Is.True, "after it");
    }

    /// <summary>A board whose message never came (a server without the event) holds nothing of the player's and asks again when it is
    /// opened again; a filled one does not.</summary>
    [Test]
    [GameData]
    public void ABoardWithoutItsMessageAsksAgainWhenOpenedAgain()
    {
        var b = new Board();
        string load = new MapleopolyRequest(MapleopolyRequest.LoadCommand).ToString();
        b.Tick(30);
        Assert.That(b.Sent, Is.EqualTo(new[] { load }));
        Assert.That((b.C.KeysHeld, b.C.InMiniGameScene), Is.EqualTo((false, false)), "the player can walk and sees the field's windows");
        b.C.OpenAgain();
        Assert.That(b.Sent, Is.EqualTo(new[] { load, load }));
        b.Load(Cells());
        Assert.That(b.Visible(b.Host.Entity), Is.True);
        b.C.OpenAgain();
        Assert.That(b.Sent, Has.Count.EqualTo(2), "a filled board stays as it is");
    }

    /// <summary>The roll's sum is shown once the dice stop, then the piece walks, one cell after another.</summary>
    [Test]
    [GameData]
    public void ARollShowsItsSumThenWalks()
    {
        var b = new Board();
        b.Load(Cells());
        b.Player.Translate = k => k == "$s_bluemarble_dice_result" ? "sum {0}" : k;
        b.C.OnCallback("onDice", Array.Empty<object>());
        Assert.That(b.C.Idle, Is.False);
        b.C.OnMessage(new MapleopolyMessage(MapleopolyMessage.Roll, 5, 0, 0, 0, null, 1, 2, 3, 0, 0, 0));
        b.C.OnMessage(new MapleopolyMessage(MapleopolyMessage.ResultKind, 5, 0, 0, 0, null, 0, 0, 0, 0, 0, 0));
        var notice = b.Host.Child("m_notifyDice");
        int up = 0;
        for (int i = 0; i < 300; i++)
        {
            b.Tick(1);
            if (!b.Visible(notice)) continue;
            up++;
            Assert.That(Rt.ToString(b.Host.Get(b.Host.Get(b.Host.Get(notice, "result"), "textField"), "text")), Is.EqualTo("sum 5"));
        }
        Assert.That(up, Is.InRange(95, 105), "the notice's 100 frames");
        Assert.That(Rt.ToNumber(b.Host.Get(b.Host.Child("m_cursor"), "idx")), Is.EqualTo(5));
        b.NoErrors();
    }

    /// <summary>
    /// Whole turns against a GMS2 server that answers every "shown" with the cell the dice led to and does not keep a move back or
    /// forward: each roll shows its sum and the dice button comes back, also after such a cell, and the talk ends.
    /// </summary>
    [Test]
    [GameData]
    public void EveryRollShowsItsSumAndGivesTheButtonBack()
    {
        var b = new Board(gms2: true);
        b.Player.Translate = k => k == "$s_bluemarble_dice_result" ? "sum {0}" : k;
        var kinds = new Dictionary<int, (short Kind, int Arg)> { [5] = (3, 4), [10] = (2, 3) };
        int total = 0, answers = 0;
        void Receive(Action<ByteWriter> write)
        {
            var w = new ByteWriter();
            write(w);
            b.C.OnMessage(MapleopolyMessage.Read(new ByteReader(w.ToArray()), ProtocolProfile.Gms2));
        }
        var inbox = new Queue<Action>();
        b.C.Send = m =>
        {
            if (m is not MapleopolyRequest { Command: MapleopolyRequest.ShownCommand }) return true;
            answers++;
            var (kind, arg) = kinds.GetValueOrDefault(total);
            int to = total + (kind == 3 ? arg : kind == 2 ? -arg : 0);
            inbox.Enqueue(() => Receive(w => { w.WriteByte(4); w.WriteShort(kind); w.WriteInt(arg); w.WriteInt(to); w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0); }));
            return true;
        };
        b.Load(Cells());
        var notice = b.Host.Child("m_notifyDice");
        foreach (var (d1, d2) in new[] { (2, 3), (1, 4), (3, 3), (1, 1) })
        {
            answers = 0;
            b.C.OnCallback("onDice", Array.Empty<object>());
            total += d1 + d2;
            Receive(w => { w.WriteByte(2); w.WriteByte(0); w.WriteInt(total); w.WriteInt(d1); w.WriteInt(d2); w.WriteInt(0); });
            string said = null;
            int ticks = 0;
            for (; ticks < 3000 && !Rt.ToBoolean(b.Host.Get(b.Host.Child("m_dice"), "enabled")); ticks++)
            {
                if (ticks % 5 == 4 && inbox.TryDequeue(out var answer)) answer();
                b.Tick(1);
                if (said == null && b.Visible(notice)) said = Rt.ToString(b.Host.Get(b.Host.Get(b.Host.Get(notice, "result"), "textField"), "text"));
            }
            Assert.That(said, Is.EqualTo($"sum {d1 + d2}"), $"the roll to {total}");
            Assert.That(ticks, Is.LessThan(3000), $"the button after the roll to {total}");
            Assert.That(answers, Is.LessThanOrEqualTo(2), $"requests after the roll to {total}");
            Assert.That(inbox, Is.Empty);
            var (kind, arg) = kinds.GetValueOrDefault(total);
            Assert.That(b.C.Position, Is.EqualTo(total + (kind == 3 ? arg : kind == 2 ? -arg : 0)));
            Assert.That(Rt.ToNumber(b.Host.Get(b.Host.Child("m_cursor"), "idx")), Is.EqualTo(b.C.Position % BlueMarbleGameDialogController.LapCells));
        }
        b.NoErrors();
    }

    static readonly (int W, int H)[] Windows = { (1024, 768), (1280, 720), (1366, 768), (1920, 1080), (2560, 1080), (2560, 1440), (3440, 1440), (3840, 2160), (5120, 1440) };

    /// <summary>
    /// The mini game screens are drawn the same at every UI scale (the client takes option 1 outside the field's sub scene), at the
    /// client's own size in a 1920 x 1080 window, and with at least that stage in any other.
    /// </summary>
    [Test]
    public void MiniGameScreensIgnoreThePlayersUiScale()
    {
        foreach (var c in new UiController[] { new BlueMarbleGameDialogController(), new CardReverseGameDialogController() })
            foreach (var (w, h) in Windows)
                foreach (float option in new[] { 0.8f, 1f, 1.1f, 1.2f })
                    foreach (int extra in new[] { 100, 150, 200 })
                    {
                        float player = 1f / GameOption.Interface.ScaledViewportFactor(w, h, option, extra);
                        float scale = c.StageScale(w, h, player);
                        if ((w, h) == (1920, 1080)) Assert.That(scale, Is.EqualTo(1f), $"{c.TypeName} at {option} {extra}");
                        Assert.That(Math.Floor((w + 2) / scale), Is.GreaterThanOrEqualTo(1920), $"{c.TypeName} {w}x{h} at {option} {extra}");
                        Assert.That(Math.Floor((h + 2) / scale), Is.GreaterThanOrEqualTo(1080), $"{c.TypeName} {w}x{h} at {option} {extra}");
                        Assert.That(Math.Min(w / scale, h / scale / 1080 * 1920), Is.LessThan(1921), $"{c.TypeName} {w}x{h}: as large as the window allows");
                        Assert.That(new ArcadeMainDialogController().StageScale(w, h, player), Is.EqualTo(player), "a window keeps the player's");
                    }
    }

    /// <summary>In every window the cover holds the whole stage and the board, the lap rewards and the exit are on it, also after
    /// the window changed with the board open.</summary>
    [Test]
    [GameData]
    public void TheCoverFillsEveryWindowAndTheBoardIsInsideIt()
    {
        var b = new Board();
        b.Load(Cells());
        b.Tick(60);   // the open tween scales the dialog
        RectD Of(params string[] path) => ((AsDisplayObject)path.Aggregate((object)b.Host.Entity, (o, n) => b.Host.Get(o, n))).GetBounds(null);
        double boardX = Of("board0").X - Of("board14").X;
        foreach (var (w, h) in Windows.Append((1920, 1080)))
        {
            float scale = b.C.StageScale(w, h, 1f);
            double sw = Math.Floor((w + 2) / scale), sh = Math.Floor((h + 2) / scale);
            b.Player.StageW = sw;
            b.Player.StageH = sh;
            b.C.Layout(sw, sh);
            b.Tick(1);
            var cover = Of("m_bg");
            Assert.That(cover.X, Is.LessThanOrEqualTo(0), $"{w}x{h} left");
            Assert.That(cover.Y, Is.LessThanOrEqualTo(0), $"{w}x{h} top");
            Assert.That(cover.X + cover.W, Is.GreaterThanOrEqualTo(sw), $"{w}x{h} right");
            Assert.That(cover.Y + cover.H, Is.GreaterThanOrEqualTo(sh), $"{w}x{h} bottom");
            foreach (var part in new[] { b.Host.Get(b.Host.Child("m_rewardSlot"), "m_bg") is AsDisplayObject ? new[] { "m_rewardSlot", "m_bg" } : new[] { "m_rewardSlot" }, new[] { "m_close", "button" }, new[] { "board0", "m_hitArea" }, new[] { "board14", "m_hitArea" } })
            {
                var r = Of(part);
                Assert.That(r.X >= 0 && r.Y >= 0 && r.X + r.W <= sw && r.Y + r.H <= sh, Is.True, $"{w}x{h}: {part[0]} {r.X},{r.Y} {r.W}x{r.H} on {sw}x{sh}");
            }
            // the board stays in the middle: the start and the round trip corners share the middle column
            var hit = Of("board0", "m_hitArea");
            Assert.That(hit.X + hit.W / 2, Is.EqualTo(sw / 2).Within(8), $"{w}x{h}: the board is centred");
            Assert.That(Of("board0").X - Of("board14").X, Is.EqualTo(boardX).Within(0.1));
        }
        b.NoErrors();
    }
}
