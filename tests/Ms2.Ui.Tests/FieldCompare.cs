using System.Runtime.CompilerServices;
using System.Collections;
using System.Reflection;

namespace Ms2.Ui.Tests;

/// <summary>Compares two objects by every public instance field and property, so a cache test cannot go stale when a field
/// is added: the field is in the comparison without anyone listing it. Tuples, arrays, dictionaries and nested classes are
/// followed; <c>skip</c> names members that point back to the parent (compared by the caller).</summary>
public static class FieldCompare
{
    /// <summary>The members of <paramref name="a"/> and <paramref name="b"/> that differ, as "Name: x -> y" lines.</summary>
    public static List<string> Differences(object a, object b, params string[] skip)
    {
        var diffs = new List<string>();
        if (a == null || b == null) { if (a != b) diffs.Add($"null: {Text(a)} -> {Text(b)}"); return diffs; }
        foreach (var (name, get) in Members(a.GetType()))
        {
            if (skip.Contains(name)) continue;
            string x = Text(get(a)), y = Text(get(b));
            if (x != y) diffs.Add($"{name}: {x} -> {y}");
        }
        return diffs;
    }

    /// <summary>The names of the compared members of <paramref name="t"/>.</summary>
    public static IEnumerable<string> Names(Type t, params string[] skip) => Members(t).Select(m => m.Name).Where(n => !skip.Contains(n));

    static IEnumerable<(string Name, Func<object, object> Get)> Members(Type t)
    {
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) yield return (f.Name, f.GetValue);
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0 && p.CanRead) yield return (p.Name, p.GetValue);
    }

    static string Text(object o) => o switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        IDictionary d => "{" + string.Join(",", d.Keys.Cast<object>().Select(k => Text(k) + "=" + Text(d[k]))) + "}",
        IEnumerable e => "[" + string.Join(",", e.Cast<object>().Select(Text)) + "]",
        ITuple t => "(" + string.Join(",", Enumerable.Range(0, t.Length).Select(i => Text(t[i]))) + ")",
        _ when o.GetType().IsPrimitive || o.GetType().IsEnum || o is decimal => o.ToString(),
        _ => "{" + string.Join(",", Members(o.GetType()).Select(m => m.Name + "=" + Text(m.Get(o)))) + "}",
    };
}
