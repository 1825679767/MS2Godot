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
    /// <summary>A packet whose two parts differ in every float: part 0 scale 1.15, place 1,2,3 turned 4,5,6; part 1 scale 0.7,
    /// place 7,8,9 turned 10,11,12.</summary>
    static readonly float[] Distinct = { 1.15f, 1, 2, 3, 4, 5, 6, 0.7f, 7, 8, 9, 10, 11, 12 };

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

    static double FirstScale(XElement asset)
    {
        string first = ((string)asset.Parent?.Element("scale")?.Attribute("value") ?? "").Split(',')[0].Trim();
        return double.TryParse(first, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? Math.Max(v, 0) : 1;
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

    /// <summary>
    /// Every pony part under a packet whose parts differ in every float: a part of an item with translation takes its own
    /// index's place and turn (part 1 does not read part 0's), any other keeps its &lt;custom&gt;; an item with scale takes
    /// part 0's scale for both parts (m_fScale[0], kfmmodel.cpp:947), any other keeps the slot's first &lt;scale&gt; value.
    /// A part index past the packet's two keeps the item's place.
    /// </summary>
    [Test, GameData]
    public void EveryPonyPartReadsItsOwnPacketSlot()
    {
        using var packs = new PackSet(DataSets.Dir());
        int parts = 0, second = 0, scaled = 0, unscaled = 0;
        var bad = new List<string>();
        var indexOf = new Dictionary<int, int>();
        foreach (var (id, asset, customize) in PonyParts(packs))
        {
            int index = indexOf.TryGetValue(id, out int n) ? n : 0;
            indexOf[id] = index + 1;
            if (index > 1) continue;
            parts++;
            if (index == 1) second++;
            var pose = HairPlacement.Of(asset, customize, Distinct, index);
            var custom = asset.Element("custom");
            bool moves = HairPlacement.UsesTranslation(customize);
            var wantPos = moves ? (index == 0 ? new Vec3(1, 2, 3) : new Vec3(7, 8, 9)) : Vec((string)custom?.Attribute("position"));
            var wantRot = moves ? (index == 0 ? new Vec3(4, 5, 6) : new Vec3(10, 11, 12)) : Vec((string)custom?.Attribute("rotation"));
            bool scales = HairPlacement.UsesScale(customize);
            if (scales) scaled++; else unscaled++;
            double wantScale = scales ? 1.15f : FirstScale(asset);
            if (Math.Abs(pose.Position.X - wantPos.X) + Math.Abs(pose.Position.Y - wantPos.Y) + Math.Abs(pose.Position.Z - wantPos.Z) > 1e-3)
                bad.Add($"{id}#{index} position {pose.Position}");
            if (Math.Abs(pose.RotationDeg.X - wantRot.X) + Math.Abs(pose.RotationDeg.Y - wantRot.Y) + Math.Abs(pose.RotationDeg.Z - wantRot.Z) > 1e-3)
                bad.Add($"{id}#{index} rotation {pose.RotationDeg}");
            if (Math.Abs(pose.Scale - wantScale) > 1e-5) bad.Add($"{id}#{index} scale {pose.Scale} want {wantScale}");
            if (moves)
            {
                var past = HairPlacement.Of(asset, customize, Distinct, 2);
                if (past.Position != Vec((string)custom?.Attribute("position"))) bad.Add($"{id}#2 takes a packet place");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {parts} pony parts ({second} second parts), {scaled} take the packet scale, {unscaled} keep the slot's");
        Assert.That(bad, Is.Empty);
        Assert.That(second, Is.GreaterThan(0));
        Assert.That(scaled, Is.GreaterThan(0));
        Assert.That(unscaled, Is.GreaterThan(0));
    }

    static string[] ScaleValues(XElement asset) =>
        ((string)asset.Parent?.Element("scale")?.Attribute("value") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Every pony part with no packet: pick n takes &lt;custom&gt; entry n (modulo the count) and value n of the slot's first
    /// &lt;scale&gt; list, as the client's rand() picks (CHairExtraData::vfunc_4, itemextradata.cpp:589-621). Under the default
    /// packet a hair whose customize does not set scale keeps its picked value. Both data sets hold hairs with several
    /// custom places and a hair with two scale values and no scale flag (the base always took the first).
    /// </summary>
    [Test, GameData]
    public void EveryPonyPartTakesItsPickedCustomAndScale()
    {
        using var packs = new PackSet(DataSets.Dir());
        int multiCustom = 0, multiScale = 0;
        var bad = new List<string>();
        foreach (var (id, asset, customize) in PonyParts(packs))
        {
            var customs = asset.Elements("custom").ToList();
            var values = ScaleValues(asset);
            if (customs.Count > 1) multiCustom++;
            if (values.Length > 1 && !HairPlacement.UsesScale(customize)) multiScale++;
            for (int n = 0; n < 4; n++)
            {
                var pick = new HairPlacement.Pick(n, n);
                var pose = HairPlacement.Of(asset, customize, null, 0, pick);
                var custom = customs.Count == 0 ? null : customs[n % customs.Count];
                double wantScale = values.Length == 0 ? 1 : Math.Max(0, double.Parse(values[n % values.Length], System.Globalization.CultureInfo.InvariantCulture));
                if (pose.Position != Vec((string)custom?.Attribute("position")) || pose.RotationDeg != Vec((string)custom?.Attribute("rotation")))
                    bad.Add($"{id} pick {n} place {pose.Position} {pose.RotationDeg}");
                if (Math.Abs(pose.Scale - wantScale) > 1e-6) bad.Add($"{id} pick {n} scale {pose.Scale} want {wantScale}");
                var sent = HairPlacement.Of(asset, customize, ServerDefault, 0, pick);
                if (!HairPlacement.UsesScale(customize) && Math.Abs(sent.Scale - wantScale) > 1e-6) bad.Add($"{id} pick {n} packet scale {sent.Scale}");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {multiCustom} pony parts with several custom places, {multiScale} with several unflagged scale values");
        Assert.That(bad, Is.Empty);
        Assert.That(multiCustom, Is.GreaterThan(0));
        Assert.That(multiScale, Is.GreaterThan(0));
    }

    /// <summary>
    /// One item keeps its pick every time it is drawn; over many items the hair with two unflagged scale values shows both
    /// (the base drew every one at the first value).
    /// </summary>
    [Test, GameData]
    public void AnItemKeepsItsPickAndItemsDiffer()
    {
        using var packs = new PackSet(DataSets.Dir());
        var (id, asset, customize) = PonyParts(packs).First(p => ScaleValues(p.Asset).Length > 1 && !HairPlacement.UsesScale(p.Customize));
        var seen = new HashSet<double>();
        for (long uid = 1; uid <= 64; uid++)
        {
            var pick = HairPlacement.Pick.ForItem(uid, id);
            Assert.That(HairPlacement.Pick.ForItem(uid, id), Is.EqualTo(pick), "the same item, the same pick");
            seen.Add(HairPlacement.Of(asset, customize, ServerDefault, 0, pick).Scale);
        }
        Assert.That(seen.Count, Is.EqualTo(ScaleValues(asset).Distinct().Count()), $"{id}: every scale value shows over 64 items");
    }
}
