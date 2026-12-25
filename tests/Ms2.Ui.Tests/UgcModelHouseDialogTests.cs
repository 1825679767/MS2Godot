using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIUGCModelHouseDialog (uiugcmodelhousedialog.cpp, UI 0x4f3f): the concept pick of a character with no home, sent as
/// RequestCube 2 for the plot the contract set or RequestHome 3 without one, the movie run by its own ActionScript on the
/// restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class UgcModelHouseDialogTests
{
    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }

    [Test]
    public void TheConceptGoesWithThePlotOrAsTheHomeRequestAndThePlotResets()
    {
        var sent = new List<IOutPacket>();
        var c = new UgcModelHouseDialogController { Send = p => { sent.Add(p); return true; } };
        c.SetPlot(5);
        c.Choose(2);
        Assert.That(sent[0], Is.EqualTo(new HomeContractRequest(5, 2)));
        Assert.That(c.Plot, Is.EqualTo(0), "the close sets the plot back to 0");
        c.Choose(-1);
        Assert.That(sent[1], Is.EqualTo(new HomeConceptRequest(-1)));
    }

    [Test]
    public void NoLocalPlayerOrNoArgumentAnswersZero()
    {
        var sent = new List<IOutPacket>();
        var c = new UgcModelHouseDialogController { Send = p => { sent.Add(p); return true; }, HasPlayer = () => false };
        Assert.That(c.OnCallback("OnHomeConcept", new object[] { 1.0 }), Is.False);
        c.HasPlayer = () => true;
        Assert.That(c.OnCallback("OnHomeConcept", Array.Empty<object>()), Is.False);
        Assert.That(c.OnCallback("OnOther", new object[] { 1.0 }), Is.False);
        Assert.That(sent, Is.Empty);
    }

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

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieLoadsAndItsConceptCallSendsAndCloses(string set)
    {
        var (packs, src) = Data();
        var sent = new List<byte[]>();
        var c = new UgcModelHouseDialogController { Send = p => { sent.Add(Bytes(p)); return true; } };
        c.SetPlot(3);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(host.Entity, Is.Not.Null);
        Assert.That(c.OnCallback("onHomeConcept", new object[] { "1" }), Is.True);
        Assert.That(sent.Single(), Is.EqualTo(new byte[] { 2, 3, 0, 0, 0, 1, 0, 0, 0 }));
        for (int i = 0; i < 60; i++) p.Tick();   // the close tween
        Assert.That((c.IsClosed, c.Plot), Is.EqualTo((true, 0)));
    }
}
