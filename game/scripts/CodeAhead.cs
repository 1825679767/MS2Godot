using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ms2Godot;

/// <summary>Compiles code before it first runs, on a worker: the frame that runs it first would otherwise compile it on the main thread.</summary>
public static class CodeAhead
{
    /// <summary>The methods of these types and of the ones nested in them (iterators, closures), compiled on the calling thread. A
    /// method the main thread reaches first is compiled there as before.</summary>
    public static void Compile(params Type[] of)
    {
        const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var types = new List<Type>(of);
        for (int i = 0; i < types.Count; i++) types.AddRange(types[i].GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
        foreach (var t in types)
        {
            if (t.ContainsGenericParameters) continue;
            foreach (var m in t.GetMethods(all))
                if (!m.IsAbstract && !m.ContainsGenericParameters) Prepare(m.MethodHandle);
            foreach (var c in t.GetConstructors(all)) Prepare(c.MethodHandle);
        }
    }

    static void Prepare(RuntimeMethodHandle h)
    {
        try { RuntimeHelpers.PrepareMethod(h); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { }
    }
}
