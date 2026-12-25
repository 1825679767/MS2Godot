using System.Collections;
using System.Reflection;

namespace Ms2.Ui.Tests;

/// <summary>Compares two trees of table rows field by field (private fields too), for tests that read the same rows two ways.</summary>
static class SameData
{
    /// <summary>The path and values of the first difference, null when every field is the same. Functions are not compared.</summary>
    public static string Diff(object a, object b) => Diff(a, b, a?.GetType().Name ?? "value", new(ReferenceEqualityComparer.Instance));

    static string Diff(object a, object b, string path, Dictionary<object, object> seen)
    {
        if (ReferenceEquals(a, b)) return null;
        if (a == null || b == null || a.GetType() != b.GetType()) return $"{path}: {a ?? "null"} != {b ?? "null"}";
        var t = a.GetType();
        if (a is Delegate) return null;
        if (t.IsPrimitive || t.IsEnum || a is string or decimal or Type) return a.Equals(b) ? null : $"{path}: {a} != {b}";
        if (!t.IsValueType && !seen.TryAdd(a, b)) return ReferenceEquals(seen[a], b) ? null : $"{path}: shared by other rows";
        if (a is IDictionary da)
        {
            var db = (IDictionary)b;
            if (da.Count != db.Count) return $"{path}: {da.Count} keys != {db.Count}";
            foreach (DictionaryEntry e in da)
            {
                if (!db.Contains(e.Key)) return $"{path}[{e.Key}]: missing";
                if (Diff(e.Value, db[e.Key], $"{path}[{e.Key}]", seen) is { } d) return d;
            }
            return null;
        }
        if (a is IEnumerable ea && (t.IsArray || a is ICollection))
        {
            var la = ea.Cast<object>().ToList();
            var lb = ((IEnumerable)b).Cast<object>().ToList();
            if (la.Count != lb.Count) return $"{path}: {la.Count} rows != {lb.Count}";
            for (int i = 0; i < la.Count; i++)
                if (Diff(la[i], lb[i], $"{path}[{i}]", seen) is { } d) return d;
            return null;
        }
        for (var at = t; at != null && at != typeof(object); at = at.BaseType)
            foreach (var f in at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (Diff(f.GetValue(a), f.GetValue(b), $"{path}.{f.Name}", seen) is { } d) return d;
        return null;
    }
}
