using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// CEffectService::PlayEventVoice (effectservice.cpp:1371) hands the PC's sound pitch (PCBase::GetSoundPitch) to FUN_1411a5110
/// as the sound effect's object code, and the voice event's start pitches the voice by Table/pitchSound.xml
/// (soundeventmgr.cpp:476-480). Every game/ call of the typed PlayEventVoice (type, gender, job, ...) must pass that pitch from
/// the buff list of the PC whose voice it is: the own PC's from <c>OwnBuffList</c>, another PC's from its <c>Buffs</c>. A new
/// voice site fails here until it passes one.
/// </summary>
public class VoicePitchSiteTests
{
    static readonly Regex Call = new(@"\b\w+\??\.PlayEventVoice\(", RegexOptions.Compiled);

    [Test]
    public void EveryPcVoiceSitePassesThePcsSoundPitch()
    {
        var game = GameDir();
        var problems = new List<string>();
        int sites = 0;
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.StartsWith("tests/", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            foreach (Match m in Call.Matches(text))
            {
                int lineStart = text.LastIndexOf('\n', m.Index) + 1;
                if (text[lineStart..m.Index].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                var (code, args) = Arguments(text, m.Index + m.Length - 1);
                // the typed overload (type, gender, job, localPlayer, objectKind, position, viewer[, soundPitch]) has 7 or 8
                // arguments; the string overload (path, position, delay, volume, follow[, rate]) at most 6
                if (args < 7) continue;
                sites++;
                int line = text[..m.Index].Count(c => c == '\n') + 1;
                // own or other PC: the line's text before the call counts too (a lambda's receiver), comments excluded
                bool own = code.Contains("CasterMyPc", StringComparison.Ordinal) || code.Contains(", true,", StringComparison.Ordinal);
                string want = own ? "OwnBuffList?.SoundPitch" : "Buffs?.SoundPitch";
                if (args != 8 || !code.Contains(want, StringComparison.Ordinal)) problems.Add($"game/{rel}:{line}: passes no {want}");
            }
        }
        TestContext.Out.WriteLine($"{sites} pc voice sites");
        Assert.That(sites, Is.GreaterThanOrEqualTo(6), "the sites were not found");
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    /// <summary>
    /// An effect's sound part takes the owner's sound pitch as its object code (NoticeMessage::GetObjectCode,
    /// unit_140a52ef0_noticemessageaccessors.cpp:47-53), so the own PC's effect voices are pitched too: EffectOwners.Of hands the
    /// own PC's pitch on, and FieldAudio.PlayEffectSound plays the part at the owner's row.
    /// </summary>
    [Test]
    public void AnEffectSoundPartIsPlayedAtItsOwnersPitch()
    {
        var game = GameDir();
        var owners = Code(File.ReadAllText(Path.Combine(game, "net", "EffectOwners.cs")));
        Assert.That(owners, Does.Contain("OwnBuffList?.SoundPitch"), "EffectOwners.Of passes no own PC sound pitch");
        var audio = Code(File.ReadAllText(Path.Combine(game, "audio", "FieldAudio.cs")));
        int at = audio.IndexOf("int PlayEffectSound(", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "PlayEffectSound not found");
        int end = audio.IndexOf("\n    }\n", at, StringComparison.Ordinal);
        var body = audio[at..end];
        Assert.That(body, Does.Contain("ForVoice(owner.SoundPitch"), "PlayEffectSound looks up no pitch for the owner");
        Assert.That(body, Does.Match(@"PlayEventVoice\([^;]*, rate\)"), "PlayEffectSound plays at no rate");
    }

    /// <summary>
    /// Another PC's effect voices are pitched by that PC's own buff list: the remote layer registers the list of every PC it
    /// spawns (AddUserBuffs), and EffectOwners.Of reads the registered list of the effect's actor (with its gender and job code).
    /// </summary>
    [Test]
    public void AnotherPcsEffectSoundPartTakesItsPitchFromItsBuffs()
    {
        var game = GameDir();
        var owners = Code(File.ReadAllText(Path.Combine(game, "net", "EffectOwners.cs")));
        Assert.That(owners, Does.Match(@"remoteActors\.TryGetValue\(actor, out var (\w+)\)\)\s*return new EffectOwner\([^;]*SoundPitch: \1\.Buffs\?\.SoundPitch"), "EffectOwners.Of reads no registered PC's pitch");
        var remote = Code(File.ReadAllText(Path.Combine(game, "net", "RemoteLayer.cs")));
        Assert.That(remote, Does.Match(@"EffectOwners\.Register\(r\.Buffs,"), "the remote layer registers no PC's buff list");
    }

    /// <summary>
    /// An attached sound part follows the node its parentNode names (CSoundEventEffect::vfunc_3, soundeventmgr.cpp:514-534),
    /// found by the lookup EffectAttach hangs nif parts by, not the actor's root.
    /// </summary>
    [Test]
    public void AnAttachedSoundPartFollowsItsNamedNode()
    {
        var game = GameDir();
        var audio = Code(File.ReadAllText(Path.Combine(game, "audio", "FieldAudio.cs")));
        int at = audio.IndexOf("int PlayEffectSound(", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "PlayEffectSound not found");
        var body = audio[at..audio.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.That(body, Does.Contain("EffectAttach.SoundParent(actor, part.ParentNode)"), "PlayEffectSound follows no named node");
        var attach = Code(File.ReadAllText(Path.Combine(game, "net", "EffectAttach.cs")));
        Assert.That(Regex.Matches(attach, @"\bNamed\(").Count, Is.GreaterThanOrEqualTo(3), "Hang and SoundParent do not share one lookup (declaration + 2 calls)");
        Assert.That(attach, Does.Contain("EffectAttachRule.WhereSound("), "SoundParent applies no tested rule");
    }

    /// <summary>
    /// A followed effect dummy is held only while its sound plays: a one-shot that played out ends its follow (no node is moved
    /// or kept awake for a finished sound), FollowVoices holds a dummy without placing it again each frame, and a sound part
    /// with applyNodeTransform starts at the node it follows (soundeventmgr.cpp:524-526).
    /// </summary>
    [Test]
    public void AFollowedSoundHoldsItsNodeOnlyWhilePlaying()
    {
        var audio = Code(File.ReadAllText(Path.Combine(GameDir(), "audio", "FieldAudio.cs")));
        Assert.That(audio, Does.Match(@"\.Finished \+= \(\) => Played\(\w+\)"), "a voice's end does not end its follow");
        int at = audio.IndexOf("void Played(int slot)", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "Played not found");
        var played = audio[at..audio.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.That(played, Does.Contain("followed3d[slot] = null; following3d--;"), "a played-out voice keeps following");
        at = audio.IndexOf("void FollowVoices()", StringComparison.Ordinal);
        var follow = audio[at..audio.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.That(follow, Does.Contain(".Hold()").And.Not.Contain(".Wake()"), "FollowVoices places a dummy again each frame");
        at = audio.IndexOf("int PlayEffectSound(", StringComparison.Ordinal);
        var body = audio[at..audio.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.That(body, Does.Match(@"part\.ApplyNodeTransform\) at = follow\.GlobalPosition"), "an applyNodeTransform sound does not start at its node");
    }

    /// <summary>The call's code text from the line start through its closing parenthesis, comments and string contents
    /// dropped, and its top-level argument count.</summary>
    static (string Code, int Args) Arguments(string text, int open)
    {
        int lineStart = text.LastIndexOf('\n', open) + 1;
        var code = Code(text[lineStart..open]);
        var sb = new System.Text.StringBuilder(code);
        int depth = 0, args = 0;
        bool any = false;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { i = text.IndexOf('\n', i); if (i < 0) break; continue; }
            if (c == '"' || c == '\'')
            {
                for (i++; i < text.Length && text[i] != c; i++) if (text[i] == '\\') i++;
                sb.Append(c).Append(c);
                any |= depth == 1;
                continue;
            }
            sb.Append(c);
            if (c == '(' || c == '[' || c == '{') depth++;
            else if (c == ')' || c == ']' || c == '}')
            {
                if (--depth == 0) return (sb.ToString(), any ? args + 1 : 0);
            }
            else if (c == ',' && depth == 1) args++;
            else if (depth == 1 && !char.IsWhiteSpace(c)) any = true;
        }
        return (sb.ToString(), 0);
    }

    /// <summary><paramref name="text"/> with // comments and string or char contents dropped.</summary>
    static string Code(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/') { int n = text.IndexOf('\n', i); if (n < 0) break; i = n - 1; continue; }
            if (c == '"' || c == '\'')
            {
                for (i++; i < text.Length && text[i] != c; i++) if (text[i] == '\\') i++;
                sb.Append(c).Append(c);
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
