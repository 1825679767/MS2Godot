using System.Diagnostics;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>tools/perfgate/run.sh in a tree reached through a symlink: both builds take the tree's real path. By two paths
/// the second build cleans the PerfGate.runtimeconfig.json an earlier one wrote, and the gate's tool does not start.</summary>
public class PerfGateRunScriptTests
{
    [Test]
    [Platform("Linux")]
    public void BuildsByTheRealPath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "MS2Godot.sln"))) root = root.Parent;
        Assert.That(root, Is.Not.Null, "MS2Godot.sln above the test output");
        string tmp = Directory.CreateTempSubdirectory("perfgate-run").FullName;
        try
        {
            string real = Path.Combine(tmp, "real"), link = Path.Combine(tmp, "link"), bin = Path.Combine(tmp, "bin"), log = Path.Combine(tmp, "dotnet.log");
            foreach (var d in new[] { real + "/tools/perfgate", real + "/game", bin, tmp + "/data" }) Directory.CreateDirectory(d);
            File.Copy(Path.Combine(root.FullName, "tools", "perfgate", "run.sh"), real + "/tools/perfgate/run.sh");
            Directory.CreateSymbolicLink(link, real);
            File.WriteAllText(tmp + "/data/Xml.m2d", "x");
            File.WriteAllText(tmp + "/nif.xml", "x");
            // a dotnet that only notes its folder and arguments; the tool's start ends the script there
            Tool(bin + "/dotnet", $"printf '%s|%s\\n' \"$PWD\" \"$*\" >> '{log}'\n[ \"$1\" = build ]");
            Tool(bin + "/godot", "exit 1");
            var start = new ProcessStartInfo("bash") { RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = tmp };
            start.ArgumentList.Add(link + "/tools/perfgate/run.sh");
            start.ArgumentList.Add(tmp + "/scratch");
            start.Environment["PATH"] = bin + ":" + Environment.GetEnvironmentVariable("PATH");
            start.Environment["GODOT"] = "godot";
            start.Environment["PERFGATE_BASELINE"] = "";
            start.Environment["MS2_DATA"] = tmp + "/data";
            start.Environment["MS2_NIFXML"] = tmp + "/nif.xml";
            using var p = Process.Start(start);
            var error = p.StandardError.ReadToEndAsync();
            string said = p.StandardOutput.ReadToEnd();
            Assert.That(p.WaitForExit(30000), Is.True);
            Assert.That(File.Exists(log), Is.True, said + error.Result);
            var lines = File.ReadAllLines(log);
            Assert.That(lines, Has.Length.EqualTo(3), "the game's build, the tool's build and the tool");
            Assert.That(lines[0], Does.StartWith(real + "/game|build"));
            Assert.That(lines[1], Does.EndWith(" " + real + "/tools/PerfGate"));
            Assert.That(lines, Has.None.Contains(link), "a path through the link");
        }
        finally { Directory.Delete(tmp, true); }
    }

    static void Tool(string path, string body)
    {
        File.WriteAllText(path, "#!/bin/bash\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
