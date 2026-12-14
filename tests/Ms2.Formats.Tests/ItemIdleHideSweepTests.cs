using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// What a hidden pc's worn item effects do when it is shown again. The client tags the shown items (CEquipment::FUN_1411e8eb0,
/// equipment.cpp:1865-1878, from PC::vfunc_23 and from the optimizer's PC::vfunc_24, pc.cpp:2742/4637); a tagged model's
/// vfunc_17 (equipmodel.cpp:434-441) stops its effects (FUN_1412034e0, :1232-1239) and the untag starts them again
/// (FUN_141202bd0, :1113-1131), so a shown pc's effects begin at their start again (EquipApplier.SetItemEffectsShown). This
/// counts, over every item's four idle effects on both data sets, the parts that end after a duration (none: a part kept
/// running under the hidden model would look the same) and the parts that start late (some: the re-show waits their delay
/// again, which a kept effect would skip).
/// </summary>
[DataFixture]
public class ItemIdleHideSweepTests
{
    [Test, GameData]
    public void EveryItemIdlePartLoopsAndSomeStartLate()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new EffectTable(packs);
        int items = 0, parts = 0, ending = 0, late = 0;
        var found = new List<string>();
        foreach (var (id, names) in ItemIdleStripSweepTests.IdleNames(packs))
        {
            bool any = false;
            foreach (var name in names)
            {
                if (name.Length == 0 || table.Get(name) is not { } list) continue;
                foreach (var p in list)
                {
                    if (p.TypeId != EffectSkipTable.TypeNif) continue;
                    any = true;
                    parts++;
                    bool ends = !p.Loop && p.Duration > 0, starts = p.StartDelay > 0;
                    if (ends) ending++;
                    if (starts) late++;
                    if ((ends || starts) && found.Count < 20) found.Add($"item {id} {name} {p.FilePath}: loop {p.Loop} duration {p.Duration} delay {p.StartDelay}");
                }
            }
            if (any) items++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {items} items with idle nif parts, {parts} parts; {ending} end after a duration, {late} start late");
        foreach (var f in found) TestContext.Progress.WriteLine("  " + f);
        Assert.That(parts, Is.GreaterThan(0));
        Assert.That(ending, Is.Zero);
        Assert.That(late, Is.GreaterThan(0));
    }
}
