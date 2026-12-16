using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The skill tables keep one object per repeated attack part and motion value (<see cref="SkillIntern"/>,
/// <see cref="SkillMotion.SameValue"/>). A value comparer that skipped a field would merge two values a reader can tell apart:
/// each field alone must make two values differ. And on the data, every skill read with the sharing holds the same values,
/// field by field, as the same skill read without it.
/// </summary>
[DataFixture]
public class SkillInternTests
{
    static object Other(Type t, object v) => v switch
    {
        int i => i + 1,
        uint u => u + 1,
        float f => f + 1.5f,
        bool b => !b,
        string s => s + "x",
        Vector3 p => p + new Vector3(1, 2, 3),
        SkillPause p => p with { Amp = p.Amp + 1 },
        PushCylinder c => c with { Height = c.Height + 1 },
        SkillRegionRange r => r with { Distance = r.Distance + 1 },
        Dictionary<string, string> => new Dictionary<string, string> { ["k"] = "v" },
        null when t == typeof(string) => "x",
        null when t == typeof(Dictionary<string, string>) => new Dictionary<string, string> { ["k"] = "v" },
        _ when t == typeof(SkillRange) => new SkillRange(),
        _ when t == typeof(SkillArrow) => new SkillArrow(),
        _ => throw new NotSupportedException($"{t.Name}"),
    };

    /// <summary>Each settable field and property of <typeparamref name="T"/> alone, changed on one of two new values, makes them differ;
    /// list and array fields get one more item. <paramref name="align"/> gives the second value the parts the comparer matches by reference.</summary>
    static List<string> Blind<T>(IEqualityComparer<T> same, Action<T, T> align = null) where T : new()
    {
        var blind = new List<string>();
        T Pair(T x) { T y = new(); align?.Invoke(x, y); return y; }
        var n = new T();
        Assert.That(same.Equals(n, Pair(n)), Is.True, "two new values");
        foreach (var f in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            T x = new(), y = Pair(x);
            if (f.FieldType.IsArray)
            {
                var item = f.FieldType.GetElementType();
                var old = (Array)f.GetValue(y);
                var longer = Array.CreateInstance(item, old.Length + 1);
                old.CopyTo(longer, 0);
                if (item == typeof(string)) longer.SetValue("", old.Length);
                f.SetValue(y, longer);
            }
            else if (typeof(IList).IsAssignableFrom(f.FieldType))
            {
                var item = f.FieldType.GetGenericArguments()[0];
                ((IList)f.GetValue(y)).Add(item == typeof(string) ? "" : Activator.CreateInstance(item));
            }
            else f.SetValue(y, Other(f.FieldType, f.GetValue(y)));
            if (same.Equals(x, y)) blind.Add(f.Name);
        }
        foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetSetMethod(true) is not { } set) continue;
            T x = new(), y = Pair(x);
            _ = p.GetValue(x);
            set.Invoke(y, new[] { Other(p.PropertyType, p.GetValue(y)) });
            if (same.Equals(x, y)) blind.Add(p.Name);
        }
        return blind;
    }

    [Test]
    public void EveryFieldOfARangeAnArrowAnAttackAndAMotionTellsTwoValuesApart()
    {
        Assert.That(Blind(new SkillIntern.RangeValue()), Is.Empty, "range");
        Assert.That(Blind(new SkillIntern.ArrowValue()), Is.Empty, "arrow");
        // an attack's range and arrow are matched by reference (they are shared first)
        Assert.That(Blind(new SkillIntern.AttackValue(), (x, y) => { y.Range = x.Range; y.Arrow = x.Arrow; }), Is.Empty, "attack");
        Assert.That(Blind(new SkillIntern.MotionValue()), Is.Empty, "motion data");
        Assert.That(Blind(SkillMotion.SameValue.Instance), Is.Empty, "cast motion");
    }

    [Test]
    public void ATagMapOrListItemTellsTwoCastMotionsApart()
    {
        var a = new SkillMotion { TagEffects = new() { ["k"] = "a" } };
        var b = new SkillMotion { TagEffects = new() { ["k"] = "b" } };
        Assert.That(SkillMotion.SameValue.Instance.Equals(a, b), Is.False);
        var c = new SkillMotion(); c.AttackPoints.Add("p1");
        var d = new SkillMotion(); d.AttackPoints.Add("p2");
        Assert.That(SkillMotion.SameValue.Instance.Equals(c, d), Is.False);
        Assert.That(SkillMotion.SameValue.Instance.Equals(new SkillMotion { KeyMove = 0f }, new SkillMotion { KeyMove = -0f }), Is.False, "float bits");
    }

    /// <summary>Field by field (floats by their bits), into lists and the attack parts; the back reference to the skill is not followed.</summary>
    static string Diff(object a, object b, string at)
    {
        if (a == null || b == null) return a == b ? null : at;
        var t = a.GetType();
        if (t != b.GetType()) return at + " type";
        if (a is float fa) return BitConverter.SingleToInt32Bits(fa) == BitConverter.SingleToInt32Bits((float)b) ? null : at;
        if (t.IsPrimitive || t.IsEnum || a is string) return a.Equals(b) ? null : at;
        if (a is IList la)
        {
            var lb = (IList)b;
            if (la.Count != lb.Count) return at + " count";
            for (int i = 0; i < la.Count; i++)
                if (Diff(la[i], lb[i], $"{at}[{i}]") is { } d) return d;
            return null;
        }
        if (a is IDictionary da)
        {
            var db = (IDictionary)b;
            if (da.Count != db.Count) return at + " count";
            foreach (DictionaryEntry e in da)
            {
                if (!db.Contains(e.Key)) return $"{at}[{e.Key}] missing";
                if (Diff(e.Value, db[e.Key], $"{at}[{e.Key}]") is { } d) return d;
            }
            return null;
        }
        for (var k = t; k != null && k != typeof(object); k = k.BaseType)
            foreach (var f in k.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (f.FieldType == typeof(SkillData)) continue;
                if (Diff(f.GetValue(a), f.GetValue(b), $"{at}.{f.Name}") is { } d) return d;
            }
        return null;
    }

    [Test, GameData]
    public void EverySkillReadWithSharedValuesHoldsTheValuesOfItsPlainRead()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var files = GameTables.SkillFiles(packs);
        Assert.That(files, Is.Not.Empty);
        bool gms2 = PerSkillFile.Id(files[0]) != null;
        List<XElement> collect(XElement p, string c, string k) => FeatureElements.Collect(packs, p, c, k);
        var intern = new SkillIntern();
        var motions = new SkillTable(collect);
        int skills = 0, levels = 0, motionRows = 0, attacks = 0, castMotions = 0;
        var bad = new List<string>();
        foreach (var entry in files)
        {
            var doc = PerSkillFile.Document(entry, () => Ms2.Formats.Text.PackXml.Reader(packs.OpenRead("Xml", entry)),
                () => Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", entry)));
            if (doc?.Root is not { } root || root.Name != "ms2") continue;
            foreach (var e in root.Elements("skill"))
            {
                var shared = SkillData.Load(e, collect, gms2, intern);
                var plain = SkillData.Load(e, collect, gms2);
                skills++;
                foreach (var lv in plain.Levels)
                {
                    levels++;
                    motionRows += lv.Motions.Count;
                    attacks += lv.Motions.Sum(m => m.Attacks.Count);
                    if (Diff(shared.GetLevelData(lv.Level)?.Motions, lv.Motions, $"{shared.Id}/{lv.Level}") is { } d) bad.Add(d);
                }
                if (!int.TryParse((string)e.Attribute("id"), out int id)) continue;
                var alone = new SkillTable(collect);
                alone.Add(id, e);
                motions.Add(id, e);
                castMotions += alone.Levels(id).Sum(l => l.Motions.Count);
                if (Diff(motions.Levels(id).ToList(), alone.Levels(id).ToList(), $"cast {id}") is { } c) bad.Add(c);
            }
        }
        var n = intern.Counts;
        TestContext.Out.WriteLine($"{skills} skills, {levels} levels: {motionRows} motions -> {n.Motions}, {attacks} attacks -> {n.Attacks} " +
            $"(ranges {n.Ranges}, arrows {n.Arrows}); cast motions {castMotions}");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(skills, Is.GreaterThan(1000));
        Assert.That(n.Attacks, Is.LessThan(attacks));
    }
}
