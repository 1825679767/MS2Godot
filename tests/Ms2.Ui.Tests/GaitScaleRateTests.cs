using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// PC::vfunc_115 (pc.cpp:4347-4400) multiplies every branch's gait rate by vfunc_97, the scale rate, for nFlag 0, and every
/// gait writer passes nFlag 0: StateWalk (statewalk.cpp:367), StateSwim (stateswim.cpp:238, :257), StateSwimDash
/// (stateswimdash.cpp:184) and the enter's State::vfunc_4 (state.cpp:607). The game's port, ActionAnims.GaitRate, takes the
/// scale rate as an argument; every call in the game (own walk, swim and swim dash, the remote PC's gait) passes one.
/// </summary>
public class GaitScaleRateTests
{
    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "game");
            if (File.Exists(Path.Combine(p, "scripts", "movement", "ActionAnims.cs"))) return p;
        }
        return null;
    }

    /// <summary>The top-level argument count of the call whose '(' is at <paramref name="open"/>.</summary>
    static int ArgCount(string s, int open)
    {
        int depth = 0, args = 1;
        for (int i = open; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '(') depth++;
            else if (c == ')') { if (--depth == 0) return args; }
            else if (c == ',' && depth == 1) args++;
        }
        return -1;
    }

    [Test]
    public void EveryGaitRateCallPassesTheScaleRate()
    {
        string game = GameDir();
        Assert.That(game, Is.Not.Null, "game/ above the test directory");
        var sites = new List<string>();
        var bad = new List<string>();
        foreach (var f in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            string s = File.ReadAllText(f);
            for (int i = s.IndexOf("GaitRate(", StringComparison.Ordinal); i >= 0; i = s.IndexOf("GaitRate(", i + 1, StringComparison.Ordinal))
            {
                if (s.LastIndexOf("static float ", i, Math.Min(i, 40), StringComparison.Ordinal) >= 0) continue;   // the definition
                string at = $"{Path.GetFileName(f)}:{s.AsSpan(0, i).Count('\n') + 1}";
                sites.Add(at);
                int n = ArgCount(s, i + "GaitRate".Length);
                if (n != 5) bad.Add($"{at}: {n} arguments, want speed, run, walk, the scale rate and isRun");
            }
        }
        Assert.That(bad, Is.Empty);
        // the own walk, swim and swim dash, and the remote PC's gait
        Assert.That(sites.Count, Is.GreaterThanOrEqualTo(4), string.Join(", ", sites));
        Assert.That(sites.Exists(x => x.StartsWith("PlayerSwimDash.cs", StringComparison.Ordinal)), string.Join(", ", sites));
        Assert.That(sites.Exists(x => x.StartsWith("RemotePc.cs", StringComparison.Ordinal)), string.Join(", ", sites));
        Assert.That(sites.FindAll(x => x.StartsWith("Player.cs", StringComparison.Ordinal)).Count, Is.EqualTo(2), string.Join(", ", sites));
    }
}
