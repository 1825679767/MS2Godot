using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The build guide lines: CubeMapInformationService::FUN_1410cc160 (@0x1410cc160, cubemapinformationservice_3.cpp:5559-5638)
/// frames every plot the building pc may build on, with FUN_1410cba80's open sides and FUN_1410cbb40 mode 0's columns.
/// </summary>
public class PlotBuildGuidesTests
{
    const long Acct = 1001, Other = 2002, House = 3003;
    const int Block = 7, Plot = 5, Height = 2;

    // a two cube ground plot of group 5 at x 2, 3, y 2 beside a group 0 floor
    static CubeCellMap Field(long owner, int kind = 1)
    {
        var map = new CubeCellMap();
        map.AddMapCube(CubeCell.Key(2, 2, 0), new CubeTraits { Kind = kind, Group = Plot });
        map.AddMapCube(CubeCell.Key(3, 2, 0), new CubeTraits { Kind = kind, Group = Plot });
        for (int x = 0; x <= 6; x++)
            for (int y = 0; y <= 4; y++)
                if (y != 2 || (x != 2 && x != 3)) map.AddMapCube(CubeCell.Key(x, y, 0), new CubeTraits { Kind = 1, Group = 0 });
        if (owner != 0) map.Plots.SetOwner(Plot, Block, "", owner);
        return map;
    }

    static PlotBuildGuides.Context Ctx(List<int> hidden = null, int? sellType = 0, bool indoor = false) => new()
    {
        AccountId = Acct,
        OwnerPass = id => id == House,
        Block = Block,
        SellTypeOf = g => g == Plot ? sellType : null,
        Indoor = indoor,
        HeightOf = g => Height,
        HideMarks = g => hidden?.Add(g),
    };

    static List<PlotBuildGuides.Guide> Walk(CubeCellMap map, PlotBuildGuides.Context ctx)
    {
        var into = new List<PlotBuildGuides.Guide>();
        new PlotBuildGuides().Walk(map, ctx, into);
        return into;
    }

    [Test]
    public void AnOwnPlotGetsAFrameOnEachCubeAndColumnsOnItsOpenPlusSides()
    {
        var hidden = new List<int>();
        var guides = Walk(Field(Acct), Ctx(hidden));
        // base (2, 2): +x is the plot's own cube, +y open: a column of 2 on y, then the top frame
        // base (3, 2): +x open (group 0), +y open: two columns, then the top frame
        Assert.That(guides, Is.EqualTo(new[]
        {
            new PlotBuildGuides.Guide(new Vector3(300, 375, 225), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(300, 375, 375), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(300, 300, 150), 90f, 0f),
            new PlotBuildGuides.Guide(new Vector3(525, 300, 225), 0f, 90f),
            new PlotBuildGuides.Guide(new Vector3(525, 300, 375), 0f, 90f),
            new PlotBuildGuides.Guide(new Vector3(450, 375, 225), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(450, 375, 375), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(450, 300, 150), 90f, 0f),
        }));
        Assert.That(hidden, Is.EqualTo(new[] { Plot }), "the plot's own boundary marks go first");
    }

    [Test]
    public void OnlyThePlotsThePcMayBuildOnWithSellTypeZeroAreFramed()
    {
        Assert.That(Walk(Field(Other), Ctx()), Is.Empty, "another account's plot");
        Assert.That(Walk(Field(House), Ctx()), Has.Count.EqualTo(8), "the house owner pass");
        Assert.That(Walk(Field(0), Ctx()), Is.Empty, "no owner row");
        Assert.That(Walk(Field(Acct), Ctx(sellType: 1)), Is.Empty, "a sellType other than 0");
        Assert.That(Walk(Field(Acct), Ctx(sellType: null)), Is.Empty, "a group the UGC map does not list");
        var hidden = new List<int>();
        Walk(Field(Other), Ctx(hidden));
        Assert.That(hidden, Is.Empty, "a skipped plot keeps its marks");
    }

    [Test]
    public void AFloatingBaseDropsItsSidesACellAndKindTwoKeepsItsFrameLow()
    {
        var map = new CubeCellMap();
        map.AddMapCube(CubeCell.Key(2, 2, 3), new CubeTraits { Kind = 2, Group = Plot });
        map.Plots.SetOwner(Plot, Block, "", Acct);
        var guides = Walk(map, Ctx());
        Assert.That(guides, Is.EqualTo(new[]
        {
            new PlotBuildGuides.Guide(new Vector3(375, 300, 450 - 150 + 150 + 75), 0f, 90f),
            new PlotBuildGuides.Guide(new Vector3(375, 300, 450 - 150 + 150 + 225), 0f, 90f),
            new PlotBuildGuides.Guide(new Vector3(300, 375, 450 - 150 + 150 + 75), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(300, 375, 450 - 150 + 150 + 225), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(300, 300, 450), 90f, 0f),
        }));
    }

    [Test]
    public void IndoorsAKeyBelowTheAreaBoxCornerIsSkipped()
    {
        // the same plot as map entities, so the area rule's box (p300) is made from them: area 4 at the high corner (6, 4)
        // gives the low corner (3, 1); the plot's cell (2, 2) lies below it, (3, 2) inside
        var map = new CubeCellMap();
        for (int x = 0; x <= 6; x++)
            for (int y = 0; y <= 4; y++)
                map.AddMapCube((x, y, 0), new Vector3(x * 150, y * 150, 0),
                    new CubeTraits { Kind = 1, Group = y == 2 && (x == 2 || x == 3) ? Plot : 0 });
        map.Plots.SetOwner(Plot, Block, "", Acct);
        map.SetHome(Acct, 4, 5, hasInfo: true);
        Assert.That(Walk(map, Ctx(indoor: true)), Is.EqualTo(new[]
        {
            new PlotBuildGuides.Guide(new Vector3(525, 300, 225), 0f, 90f),
            new PlotBuildGuides.Guide(new Vector3(525, 300, 375), 0f, 90f),
            new PlotBuildGuides.Guide(new Vector3(450, 375, 225), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(450, 375, 375), 0f, 0f),
            new PlotBuildGuides.Guide(new Vector3(450, 300, 150), 90f, 0f),
        }));
        Assert.That(Walk(map, Ctx(indoor: false)), Has.Count.EqualTo(8), "outdoors the box is not tested");
    }

    [Test]
    public void AStackedRunIsFramedOnceFromItsBase()
    {
        var map = new CubeCellMap();
        map.AddMapCube(CubeCell.Key(2, 2, 0), new CubeTraits { Kind = 1, Group = Plot });
        map.AddMapCube(CubeCell.Key(2, 2, 1), new CubeTraits { Kind = 1, Group = Plot });
        map.Plots.SetOwner(Plot, Block, "", Acct);
        var guides = Walk(map, Ctx());
        Assert.That(guides, Has.Count.EqualTo(2 * Height + 1), "the upper key goes to the same base");
        Assert.That(guides[^1], Is.EqualTo(new PlotBuildGuides.Guide(new Vector3(300, 300, 150), 90f, 0f)));
    }

    [Test]
    public void AnOnTakesTheOldSetDownAndAnOffDestroysIt()
    {
        var made = new List<int>();
        var removed = new List<object>();
        var g = new PlotBuildGuides();
        g.Draw = list => { made.Add(list.Count); return made.Count; };
        g.Remove = h => removed.Add(h);
        var map = Field(Acct);
        g.On(map, Ctx());
        g.On(map, Ctx());
        Assert.That(made, Is.EqualTo(new[] { 8, 8 }));
        Assert.That(removed, Is.EqualTo(new object[] { 1 }), "the second on replaces the first set");
        g.Off();
        g.Off();
        Assert.That(removed, Is.EqualTo(new object[] { 1, 2 }));
        Assert.That(g.Shown, Is.False);
    }
}
