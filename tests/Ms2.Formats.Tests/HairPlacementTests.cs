using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every pony hair part (item model 102, &lt;asset pony="1"&gt;), both data sets, placed from a packet that carries the
/// Maple2 server's default hair floats: zero positions and rotations, scale 0.5. The client keeps the item's &lt;custom&gt;
/// position and rotation unless the item's customize sets translation, and the slot's scale unless it sets scale
/// (CHairExtraData::vfunc_4 / vfunc_6, itemextradata.cpp:588-687; <see cref="HairPlacement.Of"/>).
/// </summary>
[DataFixture]
public class HairPlacementTests
{
    static readonly float[] ServerDefault = { 0.5f, 0, 0, 0, 0, 0, 0, 0.5f, 0, 0, 0, 0, 0, 0 };

    /// <summary>A pony asset with its item's customize element (customize sits beside slots in both layouts).</summary>
    static IEnumerable<(int Id, XElement Asset, XElement Customize)> PonyParts(PackSet packs)
    {
        foreach (var entry in packs.List("Xml"))
        {
            if (!(entry.StartsWith("itemmodel/102", StringComparison.Ordinal) || entry.StartsWith("item/1/02/", StringComparison.Ordinal))
                || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
            var x = PackXml.Parse(packs.Read("Xml", entry));
            foreach (var asset in x.Descendants("asset"))
            {
                if ((string)asset.Attribute("pony") != "1") continue;
                var model = asset.Parent?.Parent?.Parent;
                int id = int.TryParse((string)model?.Attribute("id"), out int i) ? i
                    : int.TryParse(Path.GetFileNameWithoutExtension(entry), out int f) ? f : 0;
                yield return (id, asset, model?.Element("customize"));
            }
        }
    }

    static Vec3 Vec(string s)
    {
        var p = (s ?? "").Split(',');
        double D(int i) => i < p.Length && double.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : 0;
        return new Vec3(D(0), D(1), D(2));
    }

    static void Near(Vec3 a, Vec3 b, string what) =>
        Assert.That(new[] { a.X, a.Y, a.Z }, Is.EqualTo(new[] { b.X, b.Y, b.Z }).Within(1e-4), what);

    /// <summary>
    /// 10200055 (BigPonyTail) sets scale but not translation: the tail stands at its custom 45,-25,10 turned 180,-90,0
    /// and takes the packet's scale. Before, the packet's zero floats put it inside the head.
    /// </summary>
    [Test, GameData]
    public void BigPonyTailKeepsItsCustomPlaceUnderAZeroPacket()
    {
        using var packs = new PackSet(DataSets.Dir());
        var part = PonyParts(packs).First(p => p.Id == 10200055);
        Assert.That(HairPlacement.UsesScale(part.Customize), Is.True);
        Assert.That(HairPlacement.UsesTranslation(part.Customize), Is.False);
        var pose = HairPlacement.Of(part.Asset, part.Customize, ServerDefault, 0);
        Near(pose.Position, new Vec3(45, -25, 10), "position");
        Near(pose.RotationDeg, new Vec3(180, -90, 0), "rotation");
        Assert.That(pose.Scale, Is.EqualTo(0.5).Within(1e-6), "the packet's scale");
        Assert.That(HairPlacement.Of(part.Asset, part.Customize, null, 0).Scale, Is.EqualTo(0.8).Within(1e-6), "no packet: the slot's scale value");
        var nan = (float[])ServerDefault.Clone();
        nan[9] = float.NaN;
        Assert.That(HairPlacement.Of(part.Asset, part.Customize, nan, 0).Scale, Is.EqualTo(0.8).Within(1e-6), "a NaN packet changes nothing");
    }

    /// <summary>
    /// Every pony part: under the default packet it stands at its &lt;custom&gt; place unless the item sets translation, where
    /// it takes the packet's. At least one part of each kind, and some custom places away from the origin.
    /// </summary>
    [Test, GameData]
    public void EveryPonyPartTakesThePacketPlaceOnlyWithTranslation()
    {
        using var packs = new PackSet(DataSets.Dir());
        int parts = 0, translated = 0, kept = 0;
        var bad = new List<string>();
        var indexOf = new Dictionary<int, int>();
        foreach (var (id, asset, customize) in PonyParts(packs))
        {
            int index = indexOf.TryGetValue(id, out int n) ? n : 0;
            indexOf[id] = index + 1;
            if (index > 1) continue;
            parts++;
            var pose = HairPlacement.Of(asset, customize, ServerDefault, index);
            var custom = asset.Element("custom");
            bool moves = HairPlacement.UsesTranslation(customize);
            var wantPos = moves ? default : Vec((string)custom?.Attribute("position"));
            var wantRot = moves ? default : Vec((string)custom?.Attribute("rotation"));
            if (moves) translated++;
            else if (wantPos != default) kept++;
            if (Math.Abs(pose.Position.X - wantPos.X) + Math.Abs(pose.Position.Y - wantPos.Y) + Math.Abs(pose.Position.Z - wantPos.Z) > 1e-3
                || Math.Abs(pose.RotationDeg.X - wantRot.X) + Math.Abs(pose.RotationDeg.Y - wantRot.Y) + Math.Abs(pose.RotationDeg.Z - wantRot.Z) > 1e-3)
                bad.Add($"{id}#{index}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {parts} pony parts, {translated} take the packet place, {kept} keep a custom place off the origin");
        Assert.That(bad, Is.Empty);
        Assert.That(translated, Is.GreaterThan(0));
        Assert.That(kept, Is.GreaterThan(20));
    }
}
