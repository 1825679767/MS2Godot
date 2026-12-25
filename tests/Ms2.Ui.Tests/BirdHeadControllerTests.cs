using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIBirdHead (uibirdhead.cpp, UI 0x4e84) on the real movie: the ctor's hidden load, SetData and Show written by vfunc_52
/// (@0x1418ceb10) on the next vfunc_15 (@0x1418ced90), UpdateScreenPosition's place and its hide off screen, and Hide, on the
/// restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class BirdHeadControllerTests
{
    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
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

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheHeadWritesItsNamesOnTheTickAfterShowAndFollowsItsPointUntilHidden(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        (float X, float Y)? screen = (300f, 200f);
        var asked = new List<Vec3>();
        var c = new BirdHeadController { Project = at => { asked.Add(at); return screen; } };
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join(",", rt.Missing));
        p.Tick();
        Assert.That((host.Get(host.Entity, "visible") is true), Is.False, "the ctor's m_58 0: loaded hidden");

        c.SetAt(new Vec3(10f, 20f, 275f));
        c.SetData("Interior", "Wooden Chair");
        c.Show();
        c.Tick();
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(c.Dirty, Is.False);
        Assert.That(host.Get(host.Child("m_mainText"), "text"), Is.EqualTo("Interior"));
        Assert.That(host.Get(host.Child("m_topText"), "text"), Is.EqualTo("Wooden Chair"));
        Assert.That((host.Get(host.Entity, "visible") is true), Is.True);
        Assert.That((Rt.ToNumber(host.Get(host.Entity, "x")), Rt.ToNumber(host.Get(host.Entity, "y"))), Is.EqualTo((300.0, 200.0)));
        Assert.That(asked[^1], Is.EqualTo(new Vec3(10f, 20f, 275f)));

        screen = null;
        c.Tick();
        Assert.That((host.Get(host.Entity, "visible") is true), Is.False, "off screen: hidden");
        screen = (310f, 190f);
        c.Tick();
        Assert.That(((host.Get(host.Entity, "visible") is true), Rt.ToNumber(host.Get(host.Entity, "x"))), Is.EqualTo((true, 310.0)));

        c.Hide();
        int before = asked.Count;
        c.Tick();
        Assert.That((host.Get(host.Entity, "visible") is true), Is.False, "Hide: vfunc_8(0)");
        Assert.That(asked.Count, Is.EqualTo(before), "a hidden head is not placed");
        Assert.That(host.Get(host.Child("m_mainText"), "text"), Is.EqualTo("Interior"), "the texts stay for the next Show");
    }
}
