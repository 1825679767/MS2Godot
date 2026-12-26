using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// No method of the client gets a stack frame so large that Mono's ARM64 compiler ends the game on a phone
/// (docs/stack-frames.md). Only that compiler knows a frame. What fills one can be read from the built method, though:
/// <see cref="Score"/> adds up the structs it holds or copies, its code and its string literals. In the frames measured on
/// ARM64, every method of 14,000 bytes or more scores 15,643 or more, whatever the length of its code. The score does not
/// depend on the .NET version that runs the test.
/// </summary>
public class StackFrameTests
{
    const int Limit = 15500;

    /// <summary>Methods over <see cref="Limit"/> whose frame was measured with Mono's ARM64 compiler (all under 16 KB): that
    /// frame in bytes (for the string id tables the largest of the eight), and the score then. Measure again when one grows by more than a tenth.</summary>
    static readonly Dictionary<string, (int Frame, int Score)> Measured = new()
    {
        ["FieldBuilder/<BuildSteps>:MoveNext"] = (7760, 19866),
        ["UICharacterCreateDialogContract:.cctor"] = (14496, 17477),
        ["GameEventMessage:ReadBody"] = (8944, 17156),
        ["Gms2CommonStringIds:Keys1"] = (6976, 16798),
        ["Gms2CommonStringIds:Keys2"] = (6976, 16764),
        ["Gms2CommonStringIds:Keys3"] = (6976, 16998),
        ["Gms2CommonStringIds:Keys4"] = (6976, 16658),
        ["CommonStringIds:Keys1"] = (6976, 16798),
        ["CommonStringIds:Keys2"] = (6976, 16564),
        ["CommonStringIds:Keys3"] = (6976, 16798),
        ["CommonStringIds:Keys4"] = (6976, 16653),
        ["UICharacterListDialogContract:.cctor"] = (13472, 16213),
    };

    [Test]
    public void NoMethodIsLikelyToGetAFrameThePhoneCannotHandle()
    {
        var large = Large(GameSessionContext.BuiltGame(), Limit * 3 / 4);
        foreach (var (name, score) in large) TestContext.Out.WriteLine($"{score,7} {name}");
        Assert.That(large.Where(m => m.Score > Limit && m.Score > Measured.GetValueOrDefault(m.Name).Score * 1.1).Select(m => $"{m.Name} ({m.Score})"), Is.Empty,
            "split them, or measure the frame and list them here (docs/stack-frames.md)");
        Assert.That(Measured.Where(m => m.Value.Frame > 16380).Select(m => m.Key), Is.Empty, "too large: split them");
        Assert.That(Measured.Keys.Except(large.Select(m => m.Name)), Is.Empty, "much smaller now, or gone: take them off the list");
    }

    /// <summary>The game's assemblies beside the running test's own copies of the shared ones; nothing of them runs.</summary>
    sealed class GameFolder(string folder) : AssemblyLoadContext("stack frames", isCollectible: true)
    {
        protected override Assembly Load(AssemblyName name) => Path.Combine(folder, name.Name + ".dll") is var file && File.Exists(file) ? LoadFromAssemblyPath(file) : null;
    }

    static List<(string Name, int Score)> Large(string game, int over)
    {
        var folder = Path.GetDirectoryName(game)!;
        var context = new GameFolder(folder);
        try
        {
            return Directory.GetFiles(folder, "Ms2.*.dll").Append(game).SelectMany(dll => context.LoadFromAssemblyPath(dll).GetTypes())
                .Where(t => t.Namespace?.StartsWith("Ms2Godot.Tests", StringComparison.Ordinal) != true)
                .SelectMany(Methods).Select(m => (Name: NameOf(m), Method: m)).Where(m => !NotOnPhones(m.Name) && !Generated(m.Name))
                .Select(m => (m.Name, Score: Score(m.Method))).Where(m => m.Score > over).OrderByDescending(m => m.Score).ToList();
        }
        finally { context.Unload(); }
    }

    static IEnumerable<MethodBase> Methods(Type t)
    {
        const BindingFlags own = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        return t.GetMethods(own).Concat<MethodBase>(t.GetConstructors(own));
    }

    static readonly Regex StateMachineNumber = new(@">d__\d+(`\d+)?$");

    static string NameOf(MethodBase m)
    {
        var name = m.DeclaringType!.Name;
        for (var t = m.DeclaringType.DeclaringType; t != null; t = t.DeclaringType) name = t.Name + "/" + name;
        return StateMachineNumber.Replace(name, ">") + ":" + m.Name;
    }

    /// <summary>The scripted live runs (MS2_LIVEDRIVE, not in an Android export) and their steps, which only those call.</summary>
    static bool NotOnPhones(string name) => name.Contains("<AutoDrive>") || name.Contains("<CombatRunSteps>") || LiveStep.IsMatch(name);
    static readonly Regex LiveStep = new(@"^LiveSession/<\w+Step>:");

    /// <summary>Godot's generated code: its lists only store words and references; an export has no Save/RestoreGodotObjectData.</summary>
    static bool Generated(string name) => name.Contains("/GodotInternal:") || name.EndsWith("/MethodName:.cctor") || name.EndsWith("/PropertyName:.cctor")
        || name.EndsWith(":GetGodotMethodList") || name.EndsWith(":GetGodotPropertyList") || name.EndsWith("GodotObjectData");

    static readonly OpCode[] One = new OpCode[256], Two = new OpCode[256];
    static StackFrameTests()
    {
        foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var o = (OpCode)f.GetValue(null)!;
            (o.Size == 1 ? One : Two)[(byte)o.Value] = o;
        }
    }

    static readonly ConditionalWeakTable<Type, object> sizes = new();

    /// <summary>The bytes of a struct of the type in a frame; 0 for what fits a register.</summary>
    static int StructSize(Type t)
    {
        if (t.IsByRef || t.IsPointer || !t.IsValueType || t.IsPrimitive || t.IsEnum || t == typeof(void)) return 0;
        if (sizes.TryGetValue(t, out var known)) return (int)known;
        int n = 0;
        // a generic struct of an open type has no size: its fields then, a type parameter as a word
        if (t.ContainsGenericParameters)
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) n += Math.Max(8, StructSize(f.FieldType));
        else
        {
            var size = new DynamicMethod("size", typeof(int), null, typeof(StackFrameTests).Module, true);
            var il = size.GetILGenerator();
            il.Emit(OpCodes.Sizeof, t);
            il.Emit(OpCodes.Ret);
            n = (int)size.Invoke(null, null)!;
        }
        n = Math.Max(8, (n + 7) & ~7);
        sizes.AddOrUpdate(t, n);
        return n;
    }

    static int Score(MethodBase m) => Score(m, 0);

    /// <summary>Struct locals, struct arguments, results and field reads (each copy has its own place), the same of the small
    /// methods of ours the compiler takes in, one byte per byte of code and 8 more per string literal.</summary>
    static int Score(MethodBase m, int depth)
    {
        if (m.GetMethodBody() is not { } body) return 0;
        var il = body.GetILAsByteArray()!;
        int score = depth == 0 ? il.Length : m.GetParameters().Sum(p => StructSize(p.ParameterType));
        foreach (var l in body.LocalVariables) score += StructSize(l.LocalType);
        Type[] ofType = m.DeclaringType is { IsGenericType: true } d ? d.GetGenericArguments() : null, ofMethod = m.IsGenericMethod ? m.GetGenericArguments() : null;
        for (int i = 0; i < il.Length;)
        {
            var op = il[i] == 0xFE ? Two[il[i + 1]] : One[il[i]];
            int at = i += op.Size;
            i += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
            if (op == OpCodes.Ldstr && depth == 0) score += 8;
            else if (op == OpCodes.Ldfld || op == OpCodes.Ldsfld) score += StructSize(m.Module.ResolveField(BitConverter.ToInt32(il, at), ofType, ofMethod)!.FieldType);
            else if (op == OpCodes.Ldobj || op == OpCodes.Ldelem || op == OpCodes.Unbox_Any) score += StructSize(m.Module.ResolveType(BitConverter.ToInt32(il, at), ofType, ofMethod));
            else if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj)
            {
                var called = m.Module.ResolveMethod(BitConverter.ToInt32(il, at), ofType, ofMethod)!;
                score += called.GetParameters().Sum(p => StructSize(p.ParameterType)) + StructSize(called is MethodInfo result ? result.ReturnType : called.DeclaringType!);
                if (depth < 3 && TakenIn(called, op)) score += Score(called, depth + 1);
            }
        }
        return score;
    }

    static bool TakenIn(MethodBase m, OpCode call)
    {
        if (call == OpCodes.Newobj && !m.DeclaringType!.IsValueType || call == OpCodes.Callvirt && m.IsVirtual && !m.IsFinal) return false;
        // .NET's own methods look different inside from one version to the next, and the newest one installed runs this test
        if (m.Module.Assembly.Location.StartsWith(RuntimeEnvironment.GetRuntimeDirectory(), StringComparison.Ordinal)) return false;
        var how = m.MethodImplementationFlags;
        if ((how & MethodImplAttributes.NoInlining) != 0 || m.GetMethodBody() is not { } body || body.ExceptionHandlingClauses.Count > 0) return false;
        int code = body.GetILAsByteArray()!.Length;
        return code < 20 || (how & MethodImplAttributes.AggressiveInlining) != 0 && code < 300;
    }

    [StructLayout(LayoutKind.Sequential, Size = 3000)]
    struct Wide { public int A; }

    static Wide Make(int a) => new() { A = a };
    static void Take(Wide a) => GC.KeepAlive(a.A);

    /// <summary>Little code that copies large structs: the length of the code says nothing here.</summary>
    static void Copies()
    {
        Take(Make(1)); Take(Make(2)); Take(Make(3)); Take(Make(4));
    }

    static void CopiesGeneric<T>(T[] all) where T : struct
    {
        Take(Make(all.Length)); Take(Make(2)); Take(Make(3)); Take(Make(4));
    }

    static async Task CopiesAsync()
    {
        Take(Make(1)); Take(Make(2));
        await Task.Yield();
        Take(Make(3)); Take(Make(4));
    }

    static readonly Action CopiesLambda = () => { Take(Make(1)); Take(Make(2)); Take(Make(3)); Take(Make(4)); };

    /// <summary>The score sees the structs of a plain method, a generic one, a state machine and a lambda, all of little code,
    /// and none in a method without them.</summary>
    [Test]
    public void TheScoreCountsWhatFillsAFrame()
    {
        const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var machine = typeof(StackFrameTests).GetMethod(nameof(CopiesAsync), any)!.GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType;
        foreach (var m in new MethodBase[] { typeof(StackFrameTests).GetMethod(nameof(Copies), any), typeof(StackFrameTests).GetMethod(nameof(CopiesGeneric), any), machine.GetMethod("MoveNext", any), CopiesLambda.Method })
        {
            Assert.That(m!.GetMethodBody()!.GetILAsByteArray()!.Length, Is.LessThan(400), m.Name);
            Assert.That(Score(m), Is.GreaterThan(Limit), m.Name);
        }
        Assert.That(Score(typeof(StackFrameTests).GetMethod(nameof(NameOf), any)!), Is.LessThan(1000));
    }
}
