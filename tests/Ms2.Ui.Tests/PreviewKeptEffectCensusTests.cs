using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The effects the mount portrait and the pet windows keep on their model: a riding row's loopEffect (AvatarRidee::vfunc_12
/// @0x1409f98e0, avatarpc.cpp:1362-1371) and the keepEffect of a pet row's npc (AvatarPet::FUN_1409f8e10 @0x1409f8e10,
/// avatarpc.cpp:1225-1245). A window's effect layer makes nif and chaoslight parts, so each of these files must have a nif
/// part, and the only other kinds they hold are the two the layer is known to leave out: swoosh and soundEvent.
/// </summary>
[DataFixture]
public class PreviewKeptEffectCensusTests
{
    [Test]
    [GameData]
    public void TheKeptEffectsOfMountsAndPetsHaveNifParts()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var effects = EffectTable.For(packs);
        var files = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in packs.List("Xml").Where(n => n.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)))
            foreach (var basic in PackXml.Parse(packs.Read("Xml", name)).Descendants("basic"))
                if ((string)basic.Attribute("loopEffect") is { Length: > 0 } loop) files.TryAdd(loop, name);
        int mounts = files.Count, pets = 0;
        var npcs = NpcTable.For(packs);
        foreach (uint id in new Items.PetDataTable(packs).Ids)
            if (npcs.Find((int)id)?.KeepEffect is { Length: > 0 } keep) { pets++; files.TryAdd(keep, $"pet {id}"); }

        var lost = new List<string>();
        var other = new List<string>();
        foreach (var (file, use) in files)
        {
            var parts = effects.Get(file);
            if (parts == null || !parts.Any(p => p.Type == "nif" && !string.IsNullOrEmpty(p.FilePath))) { lost.Add($"{file} ({use})"); continue; }
            other.AddRange(parts.Where(p => p.Type != "nif" && p.TypeId != EffectSkipTable.TypeChaosLight).Select(p => $"{file} ({use}): {p.Type}"));
        }
        TestContext.Out.WriteLine($"{files.Count} files: {mounts} of mounts, {pets} pets with one; other parts {other.Count}");
        foreach (string l in other) TestContext.Out.WriteLine(l);
        Assert.That(mounts, Is.GreaterThan(0));
        Assert.That(lost, Is.Empty, "no nif part: " + string.Join("; ", lost));
        Assert.That(other.Where(l => !l.EndsWith(": swoosh") && !l.EndsWith(": soundEvent")), Is.Empty, "a new part kind a window does not make");
    }
}
