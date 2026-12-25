using System;
using System.Collections.Generic;
using System.Numerics;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>With the Chinese client's files the cube the build mode points at is drawn 0.05 smaller (Unk_PCCubeCraft::FUN_1410aa6f0,
/// cubecraft_2.cpp:865-925, and FUN_1410a8af0, :340-418, through CCubeMotionManager::AddScale), and the hide-UI key takes the
/// guides along (CUIService::FUN_141adbbb0, uiservice.cpp:1067-1086). With other files neither happens.</summary>
public class CubeScalesTests
{
    sealed class Cells : ICubeCells
    {
        public readonly HashSet<int> Keys = new();
        public bool HasCubeAtKey(int key) => Keys.Contains(key);
    }

    sealed class Owner : ICubeCraftOwner
    {
        public bool IsLocal { get; set; } = true;
        public Vector3 Point { get; set; } = new(10f, 10f, 160f);
        public float RotZ { get; set; } = 90f;
        public float TargetYaw { get; set; }
        public int StateId { get; set; } = 1;
        public Cells Cells = new();
        public ICubeCells Cubes => Cells;
    }

    static readonly int Near = CubeCell.Key(new Vector3(150f, 0f, 150f)), Far = CubeCell.Key(new Vector3(300f, 0f, 150f));

    static (CubeCraftState Craft, Owner Owner, CubeScales Scales) Build(bool cn)
    {
        var o = new Owner();
        o.Cells.Keys.UnionWith(new[] { Near, Far });
        var scales = new CubeScales();
        var c = new CubeCraftState { Owner = o, RegionCn = () => cn, Scales = () => scales };
        c.NewPc();
        c.ModelAttached();
        c.Set(2, 0, new CubeItemInfo { ItemId = 50100001 }, dead: false);
        Assert.That(CubeCell.Key(c.Current.Cell), Is.EqualTo(Near), "the premise: the craft starts on the near cube");
        return (c, o, scales);
    }

    static void Run(CubeScales scales, float ms, Dictionary<int, float> seen = null) => scales.Update(ms, (key, size) => { if (seen != null) seen[key] = size; });

    [Test]
    public void ThePointedCubeShrinksAndTheLastOneGrowsBack()
    {
        var (c, o, scales) = Build(cn: true);
        var seen = new Dictionary<int, float>();
        Run(scales, 100f, seen);
        Assert.That(seen[Near], Is.EqualTo(1f - 0.05f * MathF.Sqrt(0.75f)).Within(1e-5f), "Unk_EaseOut half way");
        Run(scales, 100f, seen);
        Assert.That(seen[Near], Is.EqualTo(0.95f).Within(1e-5f));
        Assert.That(scales.Count, Is.Zero);
        Assert.That(scales.FactorOf(Near), Is.EqualTo(0.95f).Within(1e-5f), "it stays small while it is pointed at");

        o.Point = new Vector3(160f, 10f, 160f);
        c.Update();
        Run(scales, 200f, seen);
        Assert.That(seen[Near], Is.EqualTo(1f));
        Assert.That(seen[Far], Is.EqualTo(0.95f).Within(1e-5f));

        c.Set(0, 0, null, dead: false);
        Run(scales, 200f, seen);
        Assert.That(seen[Far], Is.EqualTo(1f), "the end of the build mode gives the last one its size back");
        Assert.That(scales.Count, Is.Zero);
    }

    /// <summary>Back and forth faster than the 200 ms: the kept scale is the end of the blend in flight (:901-902), so the
    /// cubes never creep smaller.</summary>
    [Test]
    public void FastStepsDoNotShrinkACubeForGood()
    {
        var (c, o, scales) = Build(cn: true);
        for (int i = 0; i < 9; i++)
        {
            o.Point = new Vector3(i % 2 == 0 ? 160f : 10f, 10f, 160f);
            c.Update();
            if (i % 3 != 0) Run(scales, 30f);
        }
        c.Set(0, 0, null, dead: false);
        Run(scales, 200f);
        Run(scales, 200f);
        Assert.That(scales.FactorOf(Near), Is.EqualTo(1f));
        Assert.That(scales.FactorOf(Far), Is.EqualTo(1f));
    }

    [Test]
    public void OtherFilesScaleNothing()
    {
        var (c, o, scales) = Build(cn: false);
        o.Point = new Vector3(160f, 10f, 160f);
        c.Update();
        c.Set(0, 0, null, dead: false);
        Assert.That(scales.Count, Is.Zero);
    }

    [Test]
    public void AHiddenGuideMarksNoCube()
    {
        var (c, o, scales) = Build(cn: true);
        Run(scales, 200f);
        c.UiHidden = () => true;
        c.OnUiHideKey(hidden: true, dead: false);
        o.Point = new Vector3(160f, 10f, 160f);
        c.Update();
        Run(scales, 200f);
        Assert.That(scales.FactorOf(Near), Is.EqualTo(1f));
        Assert.That(scales.FactorOf(Far), Is.EqualTo(1f));
    }

    [Test]
    public void ACubeWithAScaleOfItsOwnIsSizedAgainstIt()
    {
        var scales = new CubeScales { BaseOf = _ => 2f };
        scales.Add(5, 1.95f);
        Run(scales, 200f);
        Assert.That(scales.FactorOf(5), Is.EqualTo(0.975f).Within(1e-5f));
        scales.Remove(5);
        Assert.That(scales.Of(5), Is.EqualTo(2f));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TheHideUiKeyTakesTheGuidesAlongWithChineseFilesOnly(bool cn)
    {
        var (c, _, _) = Build(cn);
        c.OnUiHideKey(hidden: true, dead: false);
        Assert.That(c.Current.GuideVisible, Is.EqualTo(!cn));
        c.OnUiHideKey(hidden: false, dead: false);
        Assert.That(c.Current.GuideVisible, Is.True);
    }
}
