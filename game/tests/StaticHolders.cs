using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ms2Godot.Tests;

/// <summary>
/// Names the static fields of our own assemblies that still reach an object: every static is a root, the graph below them is
/// walked once through the instance fields and array elements, and the way back from the object gives each root with its
/// shortest path. Weak references do not count. Reading a field does not run code; statics of types that were never used are
/// left alone (reading one would run its initialiser).
/// </summary>
static class StaticHolders
{
    const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    static readonly Dictionary<Type, FieldInfo[]> fields = new();
    static readonly Dictionary<Type, bool> plain = new();

    /// <summary>A type whose values can hold no reference to follow: primitives, strings, reflection and runtime objects.</summary>
    static bool Plain(Type t)
    {
        if (plain.TryGetValue(t, out bool p)) return p;
        p = t.IsPrimitive || t.IsEnum || t.IsPointer || t.IsByRef || t.IsByRefLike || t == typeof(string) || t == typeof(decimal)
            || typeof(MemberInfo).IsAssignableFrom(t) || typeof(Assembly).IsAssignableFrom(t) || typeof(Module).IsAssignableFrom(t)
            || t == typeof(System.Threading.Thread) || t == typeof(WeakReference)
            || (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(WeakReference<>));
        if (!p && t.IsValueType) p = Fields(t).Length == 0;
        return plain[t] = p;
    }

    static FieldInfo[] Fields(Type t)
    {
        if (fields.TryGetValue(t, out var known)) return known;
        var all = new List<FieldInfo>();
        for (var b = t; b != null && b != typeof(object); b = b.BaseType)
            foreach (var f in b.GetFields(Own))
                if (!Plain(f.FieldType)) all.Add(f);
        return fields[t] = all.ToArray();
    }

    static IEnumerable<FieldInfo> Statics()
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (a.GetName().Name is not { } name || !name.StartsWith("Ms2", StringComparison.OrdinalIgnoreCase)) continue;
            Type[] types;
            try { types = a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
            foreach (var t in types)
            {
                if (t.ContainsGenericParameters) continue;
                foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!f.IsLiteral && !Plain(f.FieldType) && !f.IsDefined(typeof(ThreadStaticAttribute))) yield return f;
            }
        }
    }

    /// <summary>One line per static field that reaches <paramref name="target"/>: the field, then the types and fields on the way.</summary>
    public static List<string> Of(object target)
    {
        var index = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var objects = new List<object>();
        var holders = new List<List<(int From, string By)>>();   // who points at the object; from < 0: static field ~from
        var statics = new List<FieldInfo>();

        void Edge(int from, object to, string by)
        {
            if (to == null || Plain(to.GetType())) return;
            if (!index.TryGetValue(to, out int i))
            {
                index[to] = i = objects.Count;
                objects.Add(to);
                holders.Add(new());
            }
            holders[i].Add((from, by));
        }

        void Walk(int from, object of, Type type, string prefix)
        {
            foreach (var f in Fields(type))
            {
                object v;
                try { v = f.GetValue(of); }
                catch (Exception e) when (e is NotSupportedException or FieldAccessException) { continue; }
                if (v == null) continue;
                if (v.GetType().IsValueType && f.FieldType.IsValueType) Walk(from, v, v.GetType(), prefix + f.Name + ".");
                else Edge(from, v, prefix + f.Name);
            }
        }

        foreach (var f in Statics())
        {
            object v;
            try { v = f.GetValue(null); }
            catch (Exception e) when (e is TargetInvocationException or TypeInitializationException or NotSupportedException) { continue; }
            if (v == null) continue;
            statics.Add(f);
            Edge(~(statics.Count - 1), v, "");
        }
        for (int i = 0; i < objects.Count; i++)
        {
            object o = objects[i];
            if (ReferenceEquals(o, target)) continue;   // what it holds itself is no way to it
            if (o is not Array a) { Walk(i, o, o.GetType(), ""); continue; }
            var element = a.GetType().GetElementType()!;
            if (Plain(element)) continue;
            foreach (object v in a)
            {
                if (v == null) continue;
                if (element.IsValueType) Walk(i, v, v.GetType(), "[].");
                else Edge(i, v, "[]");
            }
        }

        var lines = new List<string>();
        if (!index.TryGetValue(target, out int start)) return lines;
        var next = new Dictionary<int, (int To, string By)> { [start] = (-1, "") };
        var roots = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            int at = queue.Dequeue();
            foreach (var (from, by) in holders[at])
            {
                if (from >= 0) { if (next.TryAdd(from, (at, by))) queue.Enqueue(from); continue; }
                if (!roots.Add(~from)) continue;
                var f = statics[~from];
                var path = new List<string> { f.DeclaringType!.FullName + "." + f.Name };
                for (int o = at; o >= 0; o = next[o].To)
                    path.Add(Short(objects[o].GetType()) + (next[o].To >= 0 ? "." + next[o].By : ""));
                lines.Add(string.Join(" -> ", path));
            }
        }
        return lines;
    }

    static string Short(Type t) => t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(Short)) + ">"
        : t.DeclaringType != null ? t.DeclaringType.Name + "+" + t.Name : t.Name;
}
