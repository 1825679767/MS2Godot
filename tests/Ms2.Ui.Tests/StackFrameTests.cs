using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>No method of the client is so large that its stack frame ends the game on an ARM64 phone (docs/stack-frames.md).
/// The frame itself is known only to Mono's compiler; the size of the method's code tells which ones to measure. The packet
/// handler that ended the game, the field load, the live run and the string tables all had more than <see cref="Limit"/> bytes.</summary>
public class StackFrameTests
{
    const int Limit = 10100;

    /// <summary>Larger ones whose frame was measured with Mono's ARM64 compiler (all under 13 KB), and how far they may grow
    /// before that is done again.</summary>
    static readonly Dictionary<string, int> Measured = new()
    {
        ["GameEventMessage:ReadBody"] = 16000,
        ["Field/<LoadField>:MoveNext"] = 15500,
        ["GuildBook:Apply"] = 14200,
        ["FieldBuilder/<BuildSteps>:MoveNext"] = 14200,
        ["MessageBoxLayout:.cctor"] = 11800,
    };

    [Test]
    public void NoMethodIsLargeEnoughForAFrameThePhoneCannotHandle()
    {
        var game = GameSessionContext.GameAssembly(out var problem);
        if (game == null || problem != null) Assert.Ignore(problem);
        var folder = Path.GetDirectoryName(game)!;
        var large = Directory.GetFiles(folder, "Ms2.*.dll").Append(game).SelectMany(LargeMethods).Where(m => m.Bytes > Measured.GetValueOrDefault(m.Name)).ToList();
        Assert.That(large, Is.Empty, "split them, or measure the frame and list them here (docs/stack-frames.md)");
    }

    static readonly Regex StateMachineNumber = new(@">d__\d+$");

    static IEnumerable<(string Name, int Bytes)> LargeMethods(string dll)
    {
        using var file = new PEReader(File.OpenRead(dll));
        var r = file.GetMetadataReader();
        foreach (var handle in r.MethodDefinitions)
        {
            var method = r.GetMethodDefinition(handle);
            if (method.RelativeVirtualAddress == 0) continue;
            int bytes = file.GetMethodBody(method.RelativeVirtualAddress).GetILReader().Length;
            if (bytes <= Limit) continue;
            var type = r.GetTypeDefinition(method.GetDeclaringType());
            var name = r.GetString(type.Name);
            while (!type.GetDeclaringType().IsNil)
            {
                type = r.GetTypeDefinition(type.GetDeclaringType());
                name = r.GetString(type.Name) + "/" + name;
            }
            name = StateMachineNumber.Replace(name, ">") + ":" + r.GetString(method.Name);
            if (r.GetString(type.Namespace).StartsWith("Ms2Godot.Tests", StringComparison.Ordinal) || NotOnPhones(name) || Generated(name)) continue;
            yield return (name, bytes);
        }
    }

    /// <summary>The scripted live runs (MS2_LIVEDRIVE, not in an Android export) and their steps, which only those call.</summary>
    static bool NotOnPhones(string name) => name.Contains("<AutoDrive>") || name.Contains("<CombatRunSteps>") || LiveStep.IsMatch(name);
    static readonly Regex LiveStep = new(@"^LiveSession/<\w+Step>:");

    /// <summary>Godot's generated code: its lists hold no vectors; an export has no Save/RestoreGodotObjectData.</summary>
    static bool Generated(string name) => name.Contains("/GodotInternal:") || name.EndsWith("/MethodName:.cctor") || name.EndsWith("/PropertyName:.cctor")
        || name.EndsWith(":GetGodotMethodList") || name.EndsWith(":GetGodotPropertyList") || name.EndsWith("GodotObjectData");
}
