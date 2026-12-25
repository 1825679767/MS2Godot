using System.Text;
using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The asset-web catalog resolves every llid as llid.nt and relpath.nt say: the first uuid of an llid, the first relpath of a
/// uuid, nothing for an llid whose uuid has no relpath, the llid without regard to case, with or without "urn:llid:".
/// </summary>
[DataFixture]
public class AssetIndexTests
{
    static byte[] Nt(params (string uuid, string pred, string value)[] lines) =>
        Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => $"<urn:uuid:{l.uuid}> <http://emergent.net/aweb/1.0/{l.pred}> \"{l.value}\".\n")));

    const string U1 = "11111111-aaaa-4bbb-8ccc-000000000001", U2 = "11111111-aaaa-4bbb-8ccc-000000000002",
                 U3 = "11111111-aaaa-4bbb-8ccc-000000000003", U4 = "11111111-aaaa-4bbb-8ccc-000000000004";
    const string L1 = "2bb8afc1-0000-0000-0000-000000000000", L2 = "F69DC6C9-0000-0000-0000-000000000000",
                 L3 = "0a7ec2e6-0000-0000-0000-000000000000";

    static AssetIndex Synthetic()
    {
        var llid = Nt((U1, "llid", L1), (U2, "llid", L2), (U3, "llid", L1),   // L1 again: the first uuid stays
                      (U4, "llid", L3),                                       // U4 has no relpath
                      (U2, "llid", "not-a-guid"), (U1, "llid", " " + L3));    // the other forms
        var relpath = Nt((U1, "relpath", "/Model/Map/Tria/Cube/a.nif"), (U2, "relpath", "/Model/Npc/Ü/b.nif"),
                         (U2, "relpath", "/Model/Npc/later.nif"), (U3, "relpath", "/Model/Map/c.nif"));
        return new AssetIndex(llid, relpath);
    }

    [Test]
    public void ResolvesAsTheParse()
    {
        var ix = Synthetic();
        Assert.That(ix.Count, Is.EqualTo(4));
        Assert.That(ix.RelPath("urn:llid:" + L1), Is.EqualTo("/Model/Map/Tria/Cube/a.nif"));
        Assert.That(ix.RelPath(L1.ToUpperInvariant()), Is.EqualTo("/Model/Map/Tria/Cube/a.nif"));
        Assert.That(ix.RelPath(L2.ToLowerInvariant()), Is.EqualTo("/Model/Npc/Ü/b.nif"));
        Assert.That(ix.RelPath(L3), Is.Null);
        Assert.That(ix.RelPath("NOT-A-GUID"), Is.EqualTo("/Model/Npc/Ü/b.nif"));
        Assert.That(ix.RelPath(" " + L3), Is.EqualTo("/Model/Map/Tria/Cube/a.nif"));
        Assert.That(ix.RelPath(L3 + " "), Is.Null);
        Assert.That(ix.RelPath("2bb8afc100000000000000000000000000"), Is.Null);
        Assert.That(ix.RelPath(""), Is.Null);
        Assert.That(ix.Resolve(L1), Is.EqualTo(("Resource/Model/Map", "tria/cube/a.nif")));
    }

    /// <summary>Lines the files do not have today: other line ends, white space, predicates and cut lines.</summary>
    [Test]
    public void OnlyWholeLinesCount()
    {
        const string p = "<http://emergent.net/aweb/1.0/";
        var llid = Encoding.UTF8.GetBytes($"# comment\r\n<urn:uuid:{U1}>\t {p}llid>  \"{L1}\"@en .\r\n\r\n<urn:uuid:{U2}> {p}name> \"{L2}\" .\n"
            + $"<urn:uuid:{U2}>{p}llid> \"{L2}\" .\n<urn:uuid:> {p}llid> \"{L2}\" .\n<urn:uuid:{U3}> {p}llid> \"{L3}");
        var ix = new AssetIndex(llid, Nt((U1, "relpath", "/Model/Map/a.nif"), (U2, "relpath", "/Model/Map/b.nif"), (U3, "relpath", "/Model/Map/c.nif")));
        Assert.That(ix.Count, Is.EqualTo(1));
        Assert.That(ix.RelPath(L1), Is.EqualTo("/Model/Map/a.nif"));
    }

    /// <summary>Every llid of the client's catalog, against dictionaries of the files' lines taken with a pattern.</summary>
    [Test]
    [GameData]
    public void EveryLlidOfTheClientResolvesAsBefore()
    {
        var data = DataSets.Dir();
        var packs = PackSet.Shared(data);
        var llidNt = packs.Read(AssetIndex.Archive, "llid.nt");
        var relNt = packs.Read(AssetIndex.Archive, "relpath.nt");
        var llidToUuid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var uuidToRelpath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in Pairs(llidNt)) llidToUuid.TryAdd(m.Value, m.Uuid);
        foreach (var m in Pairs(relNt)) uuidToRelpath.TryAdd(m.Uuid, m.Value);
        var ix = new AssetIndex(packs);
        int resolved = 0, none = 0, wrong = 0;
        foreach (var (llid, uuid) in llidToUuid)
        {
            var want = uuidToRelpath.TryGetValue(uuid, out var p) ? p : null;
            if (want != null) resolved++; else none++;
            if (ix.RelPath(llid) != want || ix.RelPath("urn:llid:" + llid.ToUpperInvariant()) != want) wrong++;
        }
        TestContext.Progress.WriteLine($"asset-web {data}: {llidToUuid.Count} llids, {resolved} resolve, {none} resolve to nothing, {wrong} differ");
        Assert.That(wrong, Is.Zero);
        Assert.That(resolved, Is.GreaterThan(0));
    }

    static readonly Regex Line = new("^<urn:uuid:([0-9a-fA-F-]+)>\\s+<[^>]*/(?:llid|relpath)>\\s+\"([^\"]*)\"", RegexOptions.Compiled);

    static IEnumerable<(string Uuid, string Value)> Pairs(byte[] file) =>
        Encoding.UTF8.GetString(file).Split('\n', '\r').Select(l => Line.Match(l)).Where(m => m.Success).Select(m => (m.Groups[1].Value, m.Groups[2].Value));
}
