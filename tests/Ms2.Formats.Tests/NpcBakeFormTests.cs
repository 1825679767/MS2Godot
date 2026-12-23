using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The npc bake cache (game/scripts/NpcBakes.cs) is keyed by the Npc archive's stamps and AnimBake.Version, not by the game
/// build: a game update does not rebake the 2200+ models (153-166 s on 31 threads). So the Version is what says "the output
/// of the bake changed", and these tests keep that honest: the code the output comes from is hashed here, and an edit to it
/// fails until the Version is bumped (the output changed) or the new hash is pinned (it did not), either way on purpose.
/// </summary>
public class NpcBakeFormTests
{
    /// <summary>The AnimBake.Version the pinned hash was taken at, and the hash of <see cref="BakeCode"/>.</summary>
    const int PinnedVersion = 6;
    const string PinnedHash = "b1db8761d978f31c";

    /// <summary>The files the bake's output comes from (under the repository root): the marked regions of AnimBake and of
    /// ModelBuilder (its sampling helpers; the rest of that file changes for other reasons), whole files for the rest: the
    /// track codec, the model and animation readers, and the nif and kfm readers they load through.</summary>
    static readonly string[] Whole =
    {
        "game/scripts/BoneTrackCodec.cs",
        "src/Ms2.Formats/Model/KfAnimation.cs",
        "src/Ms2.Formats/Model/KfRead.cs",
        "src/Ms2.Formats/Model/KfmFile.cs",
        "src/Ms2.Formats/Model/KfCycle.cs",
        "src/Ms2.Formats/Model/SkinJointMap.cs",
        "src/Ms2.Formats/Model/MathD.cs",
        "src/Ms2.Formats/Model/NifModel.cs",
        "src/Ms2.Formats/Nif/NifFile.cs",
        "src/Ms2.Formats/Nif/NifReader.cs",
        "src/Ms2.Formats/Nif/NifExpr.cs",
        "src/Ms2.Formats/Nif/NifSpec.cs",
    };
    const string Tag = "bake-form";
    const string AnimBakeFile = "game/scripts/AnimBake.cs";
    const string ModelBuilderFile = "game/scripts/ModelBuilder.cs";

    [Test]
    public void BakeCodeIsHashedAtItsVersion()
    {
        var (hash, version) = Current();
        Assert.That(version, Is.GreaterThanOrEqualTo(PinnedVersion), "AnimBake.Version went down");
        Assert.That(hash == PinnedHash && version == PinnedVersion, Is.True,
            $"The bake's code or AnimBake.Version changed (Version {version}, hash {hash}; pinned: Version {PinnedVersion}, hash {PinnedHash}). " +
            "The npc bake cache is not keyed by the game build, so a change that alters what the bake writes MUST bump AnimBake.Version " +
            "(every player's cache is then rebaked once, about 160 s). If the edit leaves the output as it was (a rename, a comment, " +
            "a speed-up with the same values), pin the new hash here without a bump; if you bumped, pin both.");
    }

    [Test]
    public void BakeRegionsAreMarkedInPairs()
    {
        var text = FormGuard.Read(AnimBakeFile);
        Assert.That(FormGuard.Begins(text, Tag), Is.GreaterThanOrEqualTo(1));
        Assert.That(FormGuard.Regions(text, Tag).Count, Is.EqualTo(FormGuard.Begins(text, Tag)),
            "every 'bake-form: begin' needs its 'bake-form: end'");
        var all = string.Concat(FormGuard.Regions(text, Tag));
        Assert.That(all, Does.Contain("public static AnimBake Compute(").And.Contain("public byte[] Serialize()").And.Contain("public static AnimBake Deserialize("),
            "the marked regions hold the compute and the cache's body code");
        // every AnimBake method Compute runs and the constants its sampling reads
        foreach (var name in new[] { "void Palette()", "void BoneEntries()", "void InverseBinds()", "void Sample(", "void Pack(", "void Encode()",
                     "void EntryBoxes()", "void FreeBones(", "void ComputeBounds()", "const int MaxRate", "const float MaxSimilarityError", "const int MaxWidth" })
            Assert.That(all, Does.Contain(name), $"AnimBake's {name} is outside the bake-form marks");
        var mb = string.Concat(FormGuard.Regions(FormGuard.Read(ModelBuilderFile), Tag));
        foreach (var name in new[] { "public static Transform3D ToGodot(Xform x)", "static Quaternion ToGodot(Quat q)", "public static int SkinBindCount(",
                     "public static int SkinBindBone(", "public static SkinJointMap JointMap(", "public static Transform3D BindOf(",
                     "public static int FrameCount(", "public static ChannelKeys SampleChannel(" })
            Assert.That(mb, Does.Contain(name), $"ModelBuilder's {name} is outside the bake-form marks");
    }

    /// <summary>The cache's key has no assembly ids in it (the shape that rebaked everything on every game update): the build
    /// part is a constant, and CacheStore.Build (module version ids) is not called for the npc bakes.</summary>
    [Test]
    public void NpcBakeKeyHasNoAssemblyIds()
    {
        var text = FormGuard.Read("game/scripts/NpcBakes.cs");
        var code = Regex.Replace(Regex.Replace(text, @"///.*", ""), @"//.*", "");
        Assert.That(code, Does.Not.Contain("CacheStore.Build("), "NpcBakes keys on module version ids again");
        Assert.That(code, Does.Not.Contain("ModuleVersionId").And.Not.Contain("GetName().Version").And.Not.Contain("GetLastWriteTime(typeof"));
        Assert.That(code, Does.Contain("const string BuildPart ="), "the bakes' build part is one constant");
        Assert.That(Regex.Matches(code, @"\bbuild\b\s*=\s*BuildPart\b").Count, Is.EqualTo(1), "the build part comes from BuildPart");
    }

    static (string Hash, int Version) Current()
    {
        var sb = new StringBuilder();
        sb.Append("animbake\n");
        foreach (var r in FormGuard.Regions(FormGuard.Read(AnimBakeFile), Tag)) sb.Append(r).Append("\n--\n");
        sb.Append("modelbuilder\n");
        foreach (var r in FormGuard.Regions(FormGuard.Read(ModelBuilderFile), Tag)) sb.Append(r).Append("\n--\n");
        foreach (var f in Whole) sb.Append(f).Append('\n').Append(FormGuard.Read(f)).Append("\n--\n");
        var hash = FormGuard.Hash(sb.ToString());
        var m = Regex.Match(FormGuard.Read(AnimBakeFile), @"public const int Version = (\d+);");
        Assert.That(m.Success, "AnimBake.Version not found");
        return (hash, int.Parse(m.Groups[1].Value));
    }
}
