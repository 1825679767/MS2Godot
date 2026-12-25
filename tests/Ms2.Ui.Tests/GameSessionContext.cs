using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Runs a test body on the game's own LiveSession without the engine. The game's built assembly and a second copy of this test
/// assembly load into a load context of their own, so the game's module initializer and statics stay away from the other tests;
/// GodotSharp there gets a table of native functions that do nothing, which is enough for the session's constructor and its
/// reset steps. The body is a static method of this assembly that takes the session.
/// </summary>
static class GameSessionContext
{
    sealed class Context : AssemblyLoadContext
    {
        readonly string game, tests;
        public Context(string game, string tests) : base("game session tests") { this.game = game; this.tests = tests; }

        protected override Assembly Load(AssemblyName name)
        {
            // the asserts of the body count for the running test only through the framework that runs it
            if (name.Name == "nunit.framework") return typeof(Assert).Assembly;
            foreach (var dir in new[] { tests, game })
                if (Path.Combine(dir, name.Name + ".dll") is var file && File.Exists(file)) return LoadFromAssemblyPath(file);
            return null;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate IntPtr Native();

    static readonly IntPtr Block = Marshal.AllocHGlobal(4096);
    // kept in fields: the native table holds only their addresses
    static readonly Native Nothing = () => IntPtr.Zero;
    static readonly Native SomeBlock = () => Block;
    static readonly Native Constructor = () => Marshal.GetFunctionPointerForDelegate(SomeBlock);

    static readonly Lazy<(Assembly Tests, Type Session)> Loaded = new(LoadGame);

    /// <summary>Runs <paramref name="body"/> of <paramref name="owner"/> on a new LiveSession.</summary>
    public static void Run(Type owner, string body)
    {
        BuiltGame();
        var (tests, session) = Loaded.Value;
        var live = Activator.CreateInstance(session, true);
        GC.SuppressFinalize(live);   // the engine object behind it does not exist
        var method = tests.GetType(owner.FullName, true)!.GetMethod(body, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, body);
        method.CreateDelegate<Action<object>>()(live);
    }

    /// <summary>The built game assembly; without one the running test is inconclusive, on the CI a failure.</summary>
    internal static string BuiltGame()
    {
        var dll = GameAssembly(out var problem);
        if (problem == null) return dll;
        // the CI builds the whole solution first: a missing game assembly there is a broken test, not a missing step
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))) Assert.Fail(problem);
        Assert.Inconclusive(problem);
        return null;
    }

    /// <summary>The game assembly the solution build of this test's configuration made, and why it cannot be used.</summary>
    static string GameAssembly(out string problem)
    {
        problem = null;
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "MS2Godot.sln"))) root = root.Parent;
        if (root == null) { problem = "solution root not found"; return null; }
        var game = Path.Combine(root.FullName, "game");
        // the solution maps its Release to the game's ExportDebug
        var sep = Path.DirectorySeparatorChar;
        var config = AppContext.BaseDirectory.Contains($"{sep}Release{sep}", StringComparison.Ordinal) ? "ExportDebug" : "Debug";
        var dll = Path.Combine(game, ".godot", "mono", "temp", "bin", config, "MS2Godot.dll");
        if (!File.Exists(dll)) { problem = $"build game/MS2Godot.csproj ({config}) first"; return null; }
        var built = File.GetLastWriteTimeUtc(dll);
        var newer = Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories)
            .FirstOrDefault(f => !Path.GetRelativePath(game, f).StartsWith(".godot" + sep, StringComparison.Ordinal) && File.GetLastWriteTimeUtc(f) > built);
        if (newer != null) problem = $"{Path.GetRelativePath(root.FullName, newer)} is newer than the built game assembly ({config}): build game/MS2Godot.csproj first";
        return dll;
    }

    static (Assembly, Type) LoadGame()
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var dll = GameAssembly(out _);
        var self = typeof(GameSessionContext).Assembly.Location;
        var context = new Context(Path.GetDirectoryName(dll), Path.GetDirectoryName(self));

        var funcs = context.LoadFromAssemblyName(new AssemblyName("GodotSharp")).GetType("Godot.NativeInterop.NativeFuncs", true)!;
        var table = funcs.GetNestedType("UnmanagedCallbacks", any)!.GetFields(any);
        var native = Marshal.AllocHGlobal(table.Length * IntPtr.Size);
        for (int i = 0; i < table.Length; i++)
        {
            // a class constructor and a method bind are looked up once and must not be null
            var f = table[i].Name.Contains("constructor", StringComparison.Ordinal) ? Constructor
                : table[i].Name.Contains("get_method", StringComparison.Ordinal) ? SomeBlock : Nothing;
            Marshal.WriteIntPtr(native, i * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(f));
        }
        funcs.GetMethod("Initialize", any)!.Invoke(null, new object[] { native, table.Length * IntPtr.Size });

        return (context.LoadFromAssemblyPath(self), context.LoadFromAssemblyPath(dll).GetType("Ms2Godot.Net.LiveSession", true));
    }
}
