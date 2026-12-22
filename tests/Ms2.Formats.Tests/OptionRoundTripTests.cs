using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Every saved option survives a restart: each block of the option files has every public field moved off its reset
/// value, saved into a document, the document written out and read back, and a block loaded from it holds the same values.
/// A field the save forgets, the load forgets or a block the save leaves out of <see cref="GameOption.Save"/> fails here by name.</summary>
public class OptionRoundTripTests
{
    /// <summary>The values to try for a field: values that are not its reset one, the nearest first (a block clamps a value
    /// to its range, so the next candidate is a step the other way or a different size).</summary>
    static IEnumerable<object> Candidates(FieldInfo f, object current)
    {
        var t = f.FieldType;
        if (t == typeof(bool)) yield return !(bool)current;
        else if (t == typeof(int)) { foreach (var d in new[] { 1, -1, 2, -2, 3 }) yield return (int)current + d; foreach (var v in new[] { 1, 3, 7 }) if (v != (int)current) yield return v; }   // 1, 3, 7: the damage forms
        else if (t == typeof(uint)) { foreach (var d in new uint[] { 1, 2, 3 }) yield return (uint)current + d; }
        else if (t == typeof(long)) yield return (long)current + 7;
        else if (t == typeof(ulong)) yield return (ulong)current + 9;
        else if (t == typeof(float)) { foreach (var v in new[] { 0.25f, 0.5f, 0.75f, 1f, 1.1f, 0.9f, 10f }) if (v != (float)current) yield return v; }
        else if (t == typeof(string)) yield return "moved-" + f.Name;
        else if (t == typeof(List<ulong>)) yield return new List<ulong> { 11, 22, 33 };
        else throw new NotSupportedException(f.DeclaringType!.Name + "." + f.Name + " " + t);
    }

    static bool Same(object x, object y) =>
        x is IEnumerable ex and not string ? ex.Cast<object>().SequenceEqual(((IEnumerable)y!).Cast<object>()) : Equals(x, y);

    /// <summary>The document through a file's text, as a restart reads it.</summary>
    static XDocument Restarted(XDocument d)
    {
        var path = Path.Combine(Path.GetTempPath(), "optrt-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            GameOption.WriteFile(path, d);
            return XDocument.Parse(File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>Each public field alone: moved to the first value the block keeps, saved into a bare document, the document
    /// written to a file and read back into a new block. A field no candidate of survives is lost on a restart.</summary>
    static void RoundTrip<T>(Func<T> make, Action<T, XDocument> save, Action<T, XDocument> load, params string[] byDesign) where T : class
    {
        var lost = new List<string>();
        foreach (var f in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (f.IsInitOnly || f.FieldType.IsArray || byDesign.Contains(f.Name)) continue;
            bool kept = false;
            foreach (var value in Candidates(f, f.GetValue(make())!))
            {
                var block = make();
                f.SetValue(block, value);
                var doc = XDocument.Parse("<ms2/>");
                save(block, doc);
                var back = make();
                load(back, Restarted(doc));
                if (Same(value, f.GetValue(back))) { kept = true; break; }
            }
            if (!kept) lost.Add(f.Name);
        }
        Assert.That(lost, Is.Empty, typeof(T).Name + " fields lost on a restart: " + string.Join(", ", lost));
    }

    [Test] public void Camera() => RoundTrip(() => new GameOption.Camera(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void Interface() => RoundTrip(() => new GameOption.Interface(), (b, d) => b.Save(d), (b, d) => b.Load(d, true),
        "IndividualDamageMeterAllowed", "ChaosDamageMeterAllowed");   // not in the file (:1268-1280)
    [Test] public void Status() => RoundTrip(() => new GameOption.Status(true), (b, d) => b.Save(d), (b, d) => b.Load(d),
        "DisplayHideOtherPet");   // the KMS exe neither reads nor writes it
    [Test] public void Battle() => RoundTrip(() => new GameOption.Battle(), (b, d) => b.Save(d), (b, d) => b.Load(d, true));
    [Test] public void Community() => RoundTrip(() => new GameOption.Community(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void AccountCommunity() => RoundTrip(() => new GameOption.AccountCommunity(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void Graphic() => RoundTrip(() => new GameOption.Graphic(), (b, d) => b.Save(d), (b, d) => b.Load(d),
        "AdvancedEffect", "OuterGlow");   // read, never written (:1983); not in the file
    [Test] public void Sound() => RoundTrip(() => new GameOption.Sound(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void Connect() => RoundTrip(() => new GameOption.Connect(), (b, d) => b.Save(d), (b, d) => b.Load(d),
        "SaveUserName", "CharName");   // never written (the login dialog sets it from the stored id); cleared once written (:2903)
    [Test] public void Optimizer() => RoundTrip(() => new GameOption.Optimizer(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void Chroma() => RoundTrip(() => new GameOption.Chroma(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void Etc() => RoundTrip(() => new GameOption.Etc(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void Language() => RoundTrip(() => new GameOption.Language(0), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void GamePad() => RoundTrip(() => new GameOption.GamePad(), (b, d) => b.Save(d, true, true), (b, d) => b.Load(d, true, true));
    [Test] public void AutoLoot() => RoundTrip(() => new GameOption.AutoLoot(), (b, d) => b.Save(d, false, true, true), (b, d) => b.Load(d, false, true, true));
    [Test] public void SoundFlag() => RoundTrip(() => new SoundFlag(), (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void MouseControl() => RoundTrip(GameOption.CharacterFlag.MouseControl, (b, d) => b.Save(d), (b, d) => b.Load(d));
    [Test] public void LearningQuest() => RoundTrip(GameOption.CharacterFlag.LearningQuest, (b, d) => b.Save(d), (b, d) => b.Load(d));
    /// <summary>The game file as a whole: every block of <see cref="GameOption"/> moved at once, the container saved, the file
    /// written and read into a new container. A block the container's Save leaves out, or reads from another section, fails here.</summary>
    [Test]
    public void TheGameFileKeepsEveryBlock()
    {
        var byDesign = new HashSet<string> { "IndividualDamageMeterAllowed", "ChaosDamageMeterAllowed", "DisplayHideOtherPet",
            "AdvancedEffect", "OuterGlow", "SaveUserName", "CharName" };
        var attempt = new Dictionary<string, int>();   // a field a block clamps is tried again with its next candidate
        var lost = new List<string>();
        for (int round = 0; round < 12; round++)
        {
            var written = new GameOption(0);
            var blocks = typeof(GameOption).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name.EndsWith("Option")).ToList();
            Assert.That(blocks, Has.Count.GreaterThanOrEqualTo(11));
            foreach (var b in blocks)
            {
                var block = b.GetValue(written)!;
                foreach (var f in block.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.IsInitOnly || f.FieldType.IsArray || byDesign.Contains(f.Name)) continue;
                    var all = Candidates(f, f.GetValue(block)!).ToList();
                    attempt.TryGetValue(b.Name + "." + f.Name, out var k);
                    f.SetValue(block, all[Math.Min(k, all.Count - 1)]);
                }
            }
            var doc = XDocument.Parse("<ms2/>");
            written.Save(doc);
            var read = new GameOption(0);
            read.Load(Restarted(doc), _ => true);
            lost.Clear();
            foreach (var b in blocks)
            {
                var was = b.GetValue(written)!;
                var now = b.GetValue(read)!;
                foreach (var f in was.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    if (!f.IsInitOnly && !f.FieldType.IsArray && !byDesign.Contains(f.Name) && !Same(f.GetValue(was), f.GetValue(now)))
                    {
                        var key = b.Name + "." + f.Name;
                        lost.Add(key);
                        attempt[key] = attempt.GetValueOrDefault(key) + 1;
                    }
            }
            if (lost.Count == 0) break;
        }
        Assert.That(lost, Is.Empty, "fields of the game file lost on a restart: " + string.Join(", ", lost));
    }
}
