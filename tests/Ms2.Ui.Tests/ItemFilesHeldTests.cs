using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ms2.Formats.Tests;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The rows of <see cref="ItemFiles"/> as elements: one object for all who hold it, and none kept for the session once nobody
/// does (a town's worn items took 22 KB each, twice what their rows take).</summary>
public class ItemFilesHeldTests
{
    const string Items = "<ms2><item id=\"11300001\"><slots><slot name=\"CP\"/></slots></item></ms2>";
    const string Models = "<ms2><ItemModel id=\"11300001\"><customize colorPalette=\"3\"/></ItemModel></ms2>";

    [Test]
    public void AnElementIsHeldWhileItIsUsed()
    {
        using var small = new SmallPack(("itemdata/113.xml", Items), ("itemmodel/113.xml", Models));
        var files = new ItemFiles(small.Open());
        XElement item = files.Item(11300001), model = files.Model(11300001);
        Assert.That((string)item.Element("slots")!.Element("slot")!.Attribute("name"), Is.EqualTo("CP"));
        Assert.That((string)model.Element("customize")!.Attribute("colorPalette"), Is.EqualTo("3"));
        GC.Collect();
        Assert.That(files.Item(11300001), Is.SameAs(item));
        Assert.That(files.Model(11300001), Is.SameAs(model));
        Assert.That(files.Item(11300002) ?? files.Model(11300002), Is.Null);
    }

    [Test]
    public void AnElementNobodyUsesGoes()
    {
        using var small = new SmallPack(("itemdata/113.xml", Items), ("itemmodel/113.xml", Models));
        var files = new ItemFiles(small.Open());
        var (item, model) = Ask(files);
        for (int i = 0; i < 5 && (item.IsAlive || model.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.That(item.IsAlive || model.IsAlive, Is.False);
        Assert.That(files.Item(11300001), Is.Not.Null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference, WeakReference) Ask(ItemFiles files) => (new(files.Item(11300001)), new(files.Model(11300001)));
}
