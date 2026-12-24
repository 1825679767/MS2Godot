using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every place in game/ that makes an effect scene instance (<c>new EffectInstance(</c>, or <c>EffectInstance.For(</c>, which
/// makes one or takes a counted part's oldest over, or <c>pool.For(</c>, the same with the finished effects of an EffectPool)
/// is in the reviewed table below. A
/// site that plays an effect xml's nif part sets the part's onGround on the instance (SetOnGround or PlaceOnGround), as
/// CNifEffect::vfunc_3 sets it on every part's root whatever its attach type (nifeffectparam.cpp:715) and
/// EffectNode::UpdateWorldData snaps it each frame (effectservice.cpp:941-988). A site that plays no effect xml part (a
/// field entity's own effect, the sky, a guide mark) has no onGround to read. A new site fails here until it is reviewed
/// and added. The scene checks under game/tests/ are not scanned.
/// </summary>
public class EffectOnGroundSiteTests
{
    /// <summary>A reviewed file: how many instances it makes, and whether they play effect xml parts (then the file sets
    /// their onGround).</summary>
    sealed record Site(string File, int Count, bool XmlPart, string Why);

    static readonly Site[] Reviewed =
    {
        new("net/CombatLayer.cs", 1, true, "an effect xml's nif parts on an actor, a node of it or a place (TryScene)"),
        new("net/EffectInstance.Refer.cs", 1, false, "EffectInstance.For, which makes the instance for its callers: they are the sites"),
        new("net/EffectPool.cs", 1, false, "EffectPool.For, which plays a finished effect again or makes one for its callers: they are the sites (pool.For)"),
        new("scripts/world/RegionSkills.cs", 3, true, "a region skill's or a field effect xml's nif parts, on an actor, its node or a place; "
            + "HangModel's raw instrument nif attached to a PC visual (StatePlayInstrument::vfunc_4, stateplayinstrumentdata.cpp:282-298, no effect xml); "
            + "and SpawnWorldModel's raw fishing chair nif at its world spot (StateFishing::EquipRod, statefishingdata.cpp:502-527, no effect xml)"),
        new("scripts/world/GroundEffects.cs", 1, true, "a ground action's effect xml (a step's, a land's) at the character's feet"),
        new("scripts/world/TaxiStations.cs", 1, true, "the taxi station's reveal and default effect xmls at the station"),
        new("ui/WindowEffects.cs", 2, true, "a window avatar's effect xml nif parts (the skin preview's tail links, glide and mount "
            + "loop effects, a pet window's keep effect) on the avatar, its node or a place in the view's own world; and HangModel's raw instrument/chair nif attached to the avatar (no effect xml)"),
        new("scripts/world/FieldWeather.cs", 1, false, "the field's sky nif, no effect xml"),
        new("scripts/world/CubeGuideMark.cs", 1, false, "the cube guide mark nif, no effect xml"),
        new("scripts/world/FieldEffects.cs", 3, false, "a field entity's own effect nif (its EffectSpace), or an attached object nif "
            + "of a field entity at its world transform (its AttachedObjects), no effect xml"),
        new("scripts/world/QuestGuide.cs", 1, false, "the quest guide beam nif, no effect xml"),
        new("scripts/world/SpawnedPortalDraws.cs", 1, false, "a spawned portal entity's own effect nif (the packet's model or "
            + "its template's NifAsset), no effect xml"),
        new("scripts/world/FieldInstancedParticles.cs", 1, false,
            "the shared particle systems of a switched static field instancing's nif, no effect xml"),
        new("scripts/world/ActorSeqEffects.cs", 1, false, "a KFM actor's own nif particle systems, driven by its sequences and "
            + "bound to its skeleton, no effect xml"),
        new("net/LiveFishingVisuals.cs", 1, false, "the fishing cursor's cube guide nif under the cursor root (Unk_FishLine::CreateGuide, "
            + "fishingmanager.cpp:277-293), no effect xml"),
        new("net/EffectPreload.cs", 1, false, "a field preload's warm-up of an effect xml's nif part: hidden and not processed, "
            + "freed after one camera frame, never played or shown, so it has no place to snap"),
    };

    [Test]
    public void EveryEffectInstanceSiteIsReviewedAndItsXmlPartsSnapToTheGround()
    {
        var game = GameDir();
        var found = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith("tests/", StringComparison.Ordinal) || rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.StartsWith("obj/", StringComparison.Ordinal)) continue;
            var text = Code(File.ReadAllText(path));
            int n = 0;
            foreach (var make in new[] { "new EffectInstance(", "EffectInstance.For(", "pool.For(" })
                for (int i = text.IndexOf(make, StringComparison.Ordinal); i >= 0; i = text.IndexOf(make, i + 1, StringComparison.Ordinal)) n++;
            if (n > 0) found[rel] = n;
        }
        var bad = new List<string>();
        foreach (var (file, n) in found)
            if (Reviewed.FirstOrDefault(s => s.File == file) is not { } site) bad.Add($"{file}: {n} new sites, not reviewed");
            else if (site.Count != n) bad.Add($"{file}: {n} sites, the table has {site.Count}");
        foreach (var site in Reviewed)
        {
            if (!found.ContainsKey(site.File)) { bad.Add($"{site.File}: in the table, no site"); continue; }
            if (!site.XmlPart) continue;
            var text = Code(File.ReadAllText(Path.Combine(game, site.File)));
            if (!text.Contains("part.OnGround", StringComparison.Ordinal)
                || !(text.Contains(".SetOnGround(true", StringComparison.Ordinal) || text.Contains(".PlaceOnGround(", StringComparison.Ordinal)))
                bad.Add($"{site.File}: plays effect xml parts and does not set their onGround on the instance");
        }
        TestContext.WriteLine($"effect instance sites: {found.Values.Sum()} in {found.Count} files, {Reviewed.Count(s => s.XmlPart)} files play xml parts; failing {bad.Count}");
        foreach (var b in bad) TestContext.WriteLine("  BAD " + b);
        Assert.That(bad, Is.Empty);
    }

    /// <summary>The source without its comments and the text of its string and char literals (each replaced by a space), so
    /// a call named in a comment or a log line does not count as the call.</summary>
    internal static string Code(string src)
    {
        var sb = new System.Text.StringBuilder(src.Length);
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i], d = i + 1 < src.Length ? src[i + 1] : '\0';
            if (c == '/' && d == '/') { while (i < src.Length && src[i] != '\n') i++; sb.Append('\n'); continue; }
            if (c == '/' && d == '*') { i = src.IndexOf("*/", i + 2, StringComparison.Ordinal); if (i < 0) break; i++; sb.Append(' '); continue; }
            if (c == '"' || c == '\'')
            {
                // a verbatim string (@"..." or $@"...") ends at a lone quote, "" inside it is a quote; a regular one or a char
                // literal at its unescaped closing quote
                bool verbatim = c == '"' && i > 0 && (src[i - 1] == '@' || i > 1 && src[i - 1] == '$' && src[i - 2] == '@');
                for (i++; i < src.Length; i++)
                {
                    if (verbatim) { if (src[i] == '"') { if (i + 1 < src.Length && src[i + 1] == '"') { i++; continue; } break; } }
                    else if (src[i] == '\\') i++;
                    else if (src[i] == c || src[i] == '\n') break;
                }
                sb.Append(' ');
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    [TestCase("x.SetOnGround(true, p); // part.OnGround", "x.SetOnGround(true, p); \n")]
    [TestCase("a /* part.OnGround */ b \"part.OnGround\" c '\\'' d", "a   b   c   d")]
    [TestCase("GD.Print(@\"x \"\" .PlaceOnGround(\"); y", "GD.Print(@ ); y")]
    public void CodeDropsCommentsAndLiterals(string src, string want) => Assert.That(Code(src), Is.EqualTo(want));

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        throw new DirectoryNotFoundException("game/");
    }
}
