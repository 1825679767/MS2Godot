using System.Diagnostics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// perf #1: one NpcTable per PackSet and language, as the client's one CNpcDataTable (npcdata.h:385-392, LoadNpcCache
/// @0x1406ce4a0). Each field enter built one (RemoteLayer's npcs), as did each quest guide start and the replay, reading every
/// npc file again (GMS2: the per-file set under npc/). NpcTable.For gives the same instance for the same set and language.
/// Asking for the table reads no npc: a row is read when its npc is asked for (ids of files that are not there read nothing).
/// The set keeps only the table of the language last asked, so a language change never leaves two.
/// NonParallelizable: the GC measures are process-wide.
/// </summary>
[NonParallelizable]
[DataFixture]
public class RcNpcTableCacheTests
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference Ask(PackSet packs, string language) => new(NpcTable.For(packs, language));

    [Test, GameData]
    public void OneNpcTablePerPackSet()
    {
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        var a = NpcTable.For(packs, null);
        var b = NpcTable.For(packs, null);
        // the least of up to 5 lookups (Alloc.Least): the thread's counter can jump once by a few KB on a loaded machine
        long hitBytes = Alloc.Least(() => b = NpcTable.For(packs, null));
        Assert.That(ReferenceEquals(a, b), Is.True, "the same pack set reads one table");
        Assert.That(a.Count, Is.GreaterThan(5000));
        Assert.That(ReferenceEquals(NpcTable.For(packs, "en"), a), Is.True, "no language is en");
        var kr = NpcTable.For(packs, "kr");
        Assert.That(ReferenceEquals(kr, a), Is.False, "another name language is another table");
        Assert.That(ReferenceEquals(NpcTable.For(packs, "kr"), kr), Is.True);
        Assert.That(hitBytes, Is.LessThan(1024), "a lookup builds nothing");
        // the language change let the en table go: asking en again builds a new one
        var en2 = NpcTable.For(packs, null);
        Assert.That(ReferenceEquals(en2, a), Is.False, "the set still held the en table after the language changed");
        Assert.That(en2.Count, Is.EqualTo(a.Count));
        // and a table of another language is let go when en is asked again
        var de = Ask(packs, "de");
        Assert.That(ReferenceEquals(NpcTable.For(packs, null), en2), Is.False, "en was kept beside de");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Assert.That(de.IsAlive, Is.False, "the set still held the de table after the language changed back");
        // another set of the same folder is another table
        using var other = new PackSet(d);
        Assert.That(ReferenceEquals(NpcTable.For(other, null), NpcTable.For(packs, null)), Is.False);
    }

    /// <summary>One npc's row alone is the row of the whole list, an unknown id has none, and a row is made once.</summary>
    [Test, GameData]
    public void ARowIsReadWhenItsNpcIsAskedFor()
    {
        using var packs = new PackSet(DataSets.Dir());
        var all = new NpcTable(packs).Rows.ToDictionary(r => r.Id);
        foreach (int id in all.Keys.Where((_, i) => i % 500 == 0))
        {
            var one = new NpcTable(packs);
            var row = one.Find(id);
            Assert.That(row, Is.Not.Null, $"npc {id}");
            Assert.That((row.Name, row.Level, row.Class, row.Kfm), Is.EqualTo((all[id].Name, all[id].Level, all[id].Class, all[id].Kfm)));
            Assert.That(one.Find(id), Is.SameAs(row));
        }
        Assert.That(new NpcTable(packs).Find(99_999_999), Is.Null);
        Assert.That(new NpcTable(packs).Find(-1), Is.Null);
    }
}
