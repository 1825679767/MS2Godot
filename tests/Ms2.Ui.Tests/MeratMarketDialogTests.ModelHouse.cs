using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The blueprint products of the merat market: FillProductRow (@0x1412ef330) gives a non-music UGC product with a
/// blueprint funcClickCalculate (OnProductMessage -> FUN_140ec0b50) and funcClickModelhouse (OnProductMessageHouse
/// @0x141302ba0); ShowModelHouse (@0x141302e50) asks to move, OnAskMoveToModelHouse (@0x1413065c0) moves
/// (SendRequestMoveFieldMode6) and keeps the blueprint market's search; OnModelHouse (@0x141302db0) is the preview's button.</summary>
public partial class MeratMarketDialogTests
{
    sealed class ModelHouseRun
    {
        public MeratMarketDialogController C;
        public UiHost Host;
        public UiModel Model;
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new();
        public readonly List<(long, string)> Saved = new();
        public int Moves;
        public int Plot;
        public readonly HashSet<int> Off = new();
    }

    static ModelHouseRun LoadModelHouse(params int[] featuresOff)
    {
        var (_, model) = Tables();
        var r = new ModelHouseRun { Model = model };
        r.Off.UnionWith(featuresOff);
        r.C = new MeratMarketDialogController
        {
            Categories = ShopCategoryTable.Of(packs), Send = r.Sent.Add, ShowData = r.Boxes.Add, Notice = r.Notices.Add,
            Feature = id => !r.Off.Contains(id), PlotMode = () => r.Plot,
            MoveToModelHouse = () => r.Moves++, SaveBlueprintQuery = (id, name) => r.Saved.Add((id, name)),
        };
        var (host, errs, tick) = Load(r.C, model);
        tick();
        Assert.That(errs, Is.Empty);
        r.Host = host;
        r.Sent.Clear();
        return r;
    }

    static object RowCall(Dictionary<string, object> row, string name, MeratProduct p) =>
        ((Func<object[], object>)row[name])(new object[] { MeratMarketRows.Key(p.Key) });

    [Test, GameData]
    public void OnlyANonMusicBlueprintRowGetsTheCalculateAndModelHouseFunctions()
    {
        var r = LoadModelHouse();
        var row = r.C.ProductRow(Blueprint(7));
        Assert.That(row["funcClickCalculate"], Is.InstanceOf<Func<object[], object>>());
        Assert.That(row["funcClickModelhouse"], Is.InstanceOf<Func<object[], object>>());
        var plain = Blueprint(8);
        plain.Ugc.Blueprint = null;
        var music = Blueprint(9);
        music.Ugc.CategoryId = 401;
        music.Ugc.Music = new MeratMusicNote(5, 61000, 3, "writer", "title", "", 0, 0, 0, "");
        var design = Blueprint(10);            // a hat design: the block is on the wire, the item is no blueprint
        design.Ugc.ItemId = 11300001;
        foreach (var p in new[] { plain, music, design })
            Assert.That(r.C.ProductRow(p).Keys, Has.None.StartsWith("funcClick"), p.Ugc.Uid.ToString());
    }

    [Test, GameData]
    public void TheModelHouseFunctionAsksWithTheProductsKeyAndTheFirstButtonMoves()
    {
        var r = LoadModelHouse();
        var p = Blueprint(7);
        r.C.Held.Apply(Answer(0x0d, p));
        RowCall(r.C.ProductRow(p), "funcClickModelhouse", p);
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(1));
        Assert.That(box.Msg, Is.EqualTo(r.Model.Tables.Common("s_meratmarket_ask_move_to_modelhouse") ?? ""));
        Assert.That(box.Msg, Is.Not.Empty);
        Assert.That(box.Args, Is.EqualTo(new[] { MeratMarketRows.Key(p.Key) }));

        Assert.That(box.Callback(1, box), Is.True);
        Assert.That((r.Moves, r.Saved.Count), Is.EqualTo((0, 0)), "the second button only closes");
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(r.Moves, Is.EqualTo(1));
        Assert.That(r.Saved, Is.EqualTo(new[] { (7L, MeratMarketRows.ProductName(p, r.Model)) }));
        Assert.That(r.Notices, Is.Empty);
    }

    [Test, GameData]
    public void WithoutTheModelHouseFeatureTheBoxKeepsTheSearchButDoesNotMove()
    {
        var r = LoadModelHouse(0xe9);
        var p = Blueprint(7);
        r.C.Held.Apply(Answer(0x0d, p));
        RowCall(r.C.ProductRow(p), "funcClickModelhouse", p);
        var box = r.Boxes.Single();
        box.Callback(0, box);
        Assert.That(r.Moves, Is.Zero, "SendRequestMoveFieldMode6 tests feature 0xe9");
        Assert.That(r.Saved, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void InTheModelHouseTheMarketSaysSoInsteadOfAsking()
    {
        var r = LoadModelHouse();
        r.Plot = 2;
        var p = Blueprint(7);
        r.C.Held.Apply(Answer(0x0d, p));
        RowCall(r.C.ProductRow(p), "funcClickModelhouse", p);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_meratmarket_already_in_modelhouse") ?? "" }));
    }

    [Test, GameData]
    public void TheCalculateFunctionAsksForTheBlueprintsBill()
    {
        var r = LoadModelHouse();
        var p = Blueprint(7);
        var calculated = new List<MeratProduct>();
        r.C.Calculate = calculated.Add;
        r.C.Held.Apply(Answer(0x0d, p));
        RowCall(r.C.ProductRow(p), "funcClickCalculate", p);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new BlueprintBillAskRequest(1007) }));
        Assert.That(calculated, Is.EqualTo(new[] { p }));

        var none = Blueprint(8);
        none.Ugc.Blueprint = null;
        r.C.CalculateBlueprint(none);
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.Msg), Is.EqualTo((0, r.Model.Tables.Common("s_meratmarket_error_ugc_calculate_invalid_blueprint_item") ?? "")));
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }

    /// <summary>SendRequestCubeMode66 (@0x140ee86f0): calculate in either market closes the open bill and drops the pending
    /// cost before the ask, so the answer is not taken for the cube bill asked before.</summary>
    [Test]
    public void CalculateDropsTheCubeBillAskedBefore()
    {
        foreach (bool blueprintMarket in new[] { false, true })
        {
            var steps = new List<string>();
            var bill = new CubeBill { CloseBill = () => steps.Add("close"), Send = p => steps.Add(p.GetType().Name) };
            bill.RequestCubeBill(5);
            steps.Clear();
            void Direct(IOutPacket p) => steps.Add("direct " + p.GetType().Name);
            if (blueprintMarket) new BlueprintMarketDialogController { Send = Direct, RequestBlueprintBill = bill.RequestBlueprintBill }.CalculateBlueprint(Blueprint(7));
            else new MeratMarketDialogController { Send = Direct, RequestBlueprintBill = bill.RequestBlueprintBill }.CalculateBlueprint(Blueprint(7));
            Assert.That(steps, Is.EqualTo(new[] { "close", nameof(BlueprintBillAskRequest) }));
            Assert.That((bill.Pending.Kind, bill.Pending.CubeId), Is.EqualTo((0, 0)));
        }
    }

    [Test, GameData]
    public void ThePreviewsModelHouseButtonAsksForThePreviewedBlueprintWithTheBlueprintMarketOn()
    {
        foreach (bool on in new[] { true, false })
        {
            var r = on ? LoadModelHouse() : LoadModelHouse(0xec);
            var button = r.Host.Get(r.Host.Child("m_charView"), "m_modelHouse");
            Assume.That(Ms2.Avm2.Rt.IsNullish(button), Is.False, "the preview's model house button in this movie");
            var p = Blueprint(7);
            r.C.Held.Apply(Answer(0x0d, p));
            r.C.PreviewProduct(p);
            Assert.That(r.C.SelectedProduct, Is.SameAs(p));
            r.Host.Invoke(button, "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
            Assert.That(r.Boxes, Has.Count.EqualTo(on ? 1 : 0), on ? "feature 0xec on" : "feature 0xec off");
            if (on) Assert.That(r.Boxes[0].Args, Is.EqualTo(new[] { MeratMarketRows.Key(p.Key) }));
        }
    }
}
