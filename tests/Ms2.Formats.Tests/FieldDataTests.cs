using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

[DataFixture]
public class FieldDataTests
{
    /// <summary>The table is parsed once per pack set; every lookup still returns a fresh, equal FieldData.</summary>
    [Test]
    [GameData]
    public void RepeatedLookupsAreEqualAndIndependent()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        string tria = FieldData.XBlockOf(packs, 2000001);   // Tria's block follows the data set (the later GMS2 build names the holiday one)
        var a = FieldData.FindByXBlock(packs, tria.ToLowerInvariant());
        Assert.That(a, Is.Not.Null);
        a.Camera.Distance += 123f; a.CheckClimb = !a.CheckClimb;
        var b = FieldData.FindByXBlock(packs, tria.ToUpperInvariant());
        var c = FieldData.FindByXBlock(packs, tria.ToLowerInvariant());
        Assert.That(b, Is.Not.SameAs(a));
        Assert.That(b.Camera.Distance, Is.EqualTo(c.Camera.Distance));
        Assert.That(b.Camera.Distance, Is.Not.EqualTo(a.Camera.Distance));
        Assert.That(b.CheckClimb, Is.EqualTo(c.CheckClimb));
        Assert.That(b.Id, Is.EqualTo(c.Id));
        Assert.That(FieldData.XBlockOf(packs, b.Id), Is.EqualTo(b.XBlock));
    }
    /// <summary>tutorialType (fielddata.cpp:702) is a plain int, 0 when absent; HasTutorialType is m_nTutorialType != 0 (:790).</summary>
    [Test]
    [GameData]
    public void TutorialTypeFollowsTheProperty()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        var doc = FieldData.Document(packs);
        var tut = doc.Descendants("property").FirstOrDefault(p => (string)p.Attribute("tutorialType") is { } v && v != "0");
        if (tut == null) Assert.Ignore("no field has a tutorialType in this data");
        int type = int.Parse((string)tut.Attribute("tutorialType"));
        var fd = tut.Ancestors().First(e => e.Attribute("id") != null);
        var xb = FieldData.XBlockOf(packs, int.Parse((string)fd.Attribute("id")));
        var got = FieldData.FindByXBlock(packs, xb);
        Assert.That(got.TutorialType, Is.EqualTo(type));
        Assert.That(got.HasTutorialType, Is.True);
        Assert.That(FieldData.FindById(packs, 2000001).HasTutorialType, Is.False);
    }
    /// <summary>capacity (fielddata.cpp:667) is the property's int, 0 when absent (:558).</summary>
    [Test]
    [GameData]
    public void CapacityFollowsTheProperty()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        int withCap = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var prop = env.Element("property") ?? fd.Element("property");
            int want = int.TryParse((string)prop?.Attribute("capacity"), out var w) ? w : 0;
            var got = FieldData.FindByXBlock(packs, (string)env.Element("xblock").Attribute("name"));
            Assert.That(got.Capacity, Is.EqualTo(want), (string)fd.Attribute("id"));
            if (want != 0) withCap++;
        }
        Assert.That(withCap, Is.GreaterThan(0));
    }
    /// <summary>gemSystem (fielddata.cpp:706) follows the property's attribute and is true when absent (:557).</summary>
    [Test]
    [GameData]
    public void GemSystemFollowsTheProperty()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        int checkedOff = 0, checkedOn = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var prop = env.Element("property") ?? fd.Element("property");
            var a = (string)prop?.Attribute("gemSystem");
            bool want = a == null || a is not ("0" or "false" or "FALSE" or "False" or "no");
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            Assert.That(f.GemSystem, Is.EqualTo(want), "field " + f.Id);
            if (want) checkedOn++; else checkedOff++;
        }
        Assert.That(checkedOn, Is.GreaterThan(0));
        TestContext.WriteLine($"gemSystem on {checkedOn}, off {checkedOff}");
    }

    /// <summary>minimapPing (fielddata.cpp:704) follows the property's attribute and is false when absent (:557).</summary>
    [Test]
    [GameData]
    public void MinimapPingFollowsTheProperty()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        int on = 0, off = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var prop = env.Element("property") ?? fd.Element("property");
            bool want = ((string)prop?.Attribute("minimapPing"))?.ToLowerInvariant() is "true" or "yes" or "1";
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            Assert.That(f.MinimapPing, Is.EqualTo(want), "field " + f.Id);
            if (want) on++; else off++;
        }
        Assert.That(on, Is.GreaterThan(0));
        Assert.That(off, Is.GreaterThan(0));
        TestContext.WriteLine($"minimapPing on {on}, off {off}");
    }

    /// <summary>useRidee (fielddatacli.cpp:229, CFieldDataCli m_nUseRidee) follows the default environment's ui attribute and
    /// is on when absent.</summary>
    [Test]
    [GameData]
    public void UseRideeFollowsTheUiAttribute()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        int on = 0, off = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            bool want = (string)env.Element("ui")?.Attribute("useRidee") != "0";
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            Assert.That(f.UseRidee, Is.EqualTo(want), "field " + f.Id);
            if (want) on++; else off++;
        }
        Assert.That(on, Is.GreaterThan(0));
        TestContext.WriteLine($"useRidee on {on}, off {off}");
    }

    /// <summary>The death-state map properties (fielddata.cpp:665-699, :729) follow the property's attributes with the client's defaults.</summary>
    [Test]
    [GameData]
    public void RevivalPropertiesFollowTheProperty()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        int withReturn = 0, withAuto = 0, noPenalty = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var prop = env.Element("property") ?? fd.Element("property");
            int I(string a, int d) => int.TryParse((string)prop?.Attribute(a), out var n) ? n : d;
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            int ret = I("revivalreturnid", 0);
            Assert.That(f.RevivalReturnId, Is.EqualTo(ret == 0 ? f.Id : ret), "return " + f.Id);
            Assert.That(f.DeathPenalty, Is.EqualTo(I("deathPenalty", 1)), "penalty " + f.Id);
            Assert.That((f.AutoRevivalType, f.AutoRevivalTime), Is.EqualTo((I("autoRevivalType", 0), I("autoRevivalTime", 0))), "auto " + f.Id);
            Assert.That(f.DoNotRevivalHere, Is.EqualTo(I("doNotRevivalHere", 0) != 0), "no revive " + f.Id);
            Assert.That(f.InfiniteMeratRevival, Is.EqualTo(prop?.Attribute("infinityMeratRevival") == null || I("infinityMeratRevival", 0) != 0), "infinite " + f.Id);
            if (ret != 0 && ret != f.Id) withReturn++;
            if (f.HasAutoRevivalType1 || f.HasAutoRevivalType2) withAuto++;
            if (f.DeathPenalty == 0) noPenalty++;
        }
        TestContext.WriteLine($"other return field {withReturn}, auto revival {withAuto}, no penalty {noPenalty}");
        Assert.That(withReturn, Is.GreaterThan(0));
    }

    /// <summary>The index gives what a scan of the table gives: by id the last entry of an id that has a default xblock
    /// (CFieldData::LoadFieldData, fielddata.cpp:591 SetAt), by xblock the first entry of a name.</summary>
    [Test]
    [GameData]
    public void IndexAgreesWithTheTable()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        var byId = new Dictionary<int, string>();
        var byXb = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            var xb = (string)env?.Element("xblock")?.Attribute("name");
            if (xb == null || (int?)fd.Attribute("id") is not int id) continue;
            byId[id] = xb;
            byXb.TryAdd(xb, id);
        }
        Assert.That(byId.Count, Is.GreaterThan(100));
        foreach (var (id, xb) in byId)
        {
            Assert.That(FieldData.XBlockOf(packs, id), Is.EqualTo(xb), "id " + id);
            Assert.That(FieldData.FindById(packs, id)?.Id, Is.EqualTo(id), "id " + id);
        }
        foreach (var (xb, id) in byXb)
            Assert.That(FieldData.FindByXBlock(packs, xb.ToUpperInvariant())?.Id, Is.EqualTo(id), xb);
        Assert.That(FieldData.FindById(packs, int.MinValue), Is.Null);
        Assert.That(FieldData.XBlockOf(packs, int.MinValue), Is.Null);
        Assert.That(FieldData.FindByXBlock(packs, "no such xblock"), Is.Null);
    }

    /// <summary>A lookup of the table's last entry costs one entry, not a walk of the whole table (the old scan made an
    /// environment enumerator per entry on the way, ~110 KB per lookup of the last entry).</summary>
    [Test]
    [GameData]
    public void LookupOfTheLastEntryAllocatesLittle()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        string last = null;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
            if ((string)Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd)?.Element("xblock")?.Attribute("name") is { } xb)
                last = xb;
        Assert.That(FieldData.FindByXBlock(packs, last), Is.Not.Null);      // warm: the index is built once
        FieldData f = null;
        long bytes = Alloc.Least(() => { f = FieldData.FindByXBlock(packs, last); });
        TestContext.WriteLine($"FindByXBlock({last}) allocated {bytes} B");
        Assert.That(f, Is.Not.Null);
        Assert.That(bytes, Is.LessThan(16 * 1024));
    }

    /// <summary>m_nIndoorMask (fielddata.cpp:742-748): 1, or 1 &lt;&lt; the &lt;indoor&gt; type; every field of the data.</summary>
    [Test]
    [GameData]
    public void IndoorMaskFollowsTheIndoorElement()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        int indoor = 0, outdoor = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            var el = env.Element("indoor");
            int want = el == null ? 1 : 1 << (int.TryParse((string)el.Attribute("type"), out var t) ? t : 0);
            Assert.That(f.IndoorMask, Is.EqualTo(want), "field " + f.Id);
            Assert.That(f.IsIndoor, Is.EqualTo(want is 2 or 4), "field " + f.Id);
            if (f.IsIndoor) indoor++; else outdoor++;
        }
        Assert.That(indoor, Is.GreaterThan(0));
        TestContext.WriteLine($"indoor {indoor}, other {outdoor}");
    }

    /// <summary>&lt;ui cameraExtraDistance&gt; (fielddatacli.cpp:235, float, default 0) and &lt;camera useFileSetting&gt; (:266,
    /// QueryBoolAttribute, default false) on every field of the data, and the rows that set them.</summary>
    // KMS: the house field only. GMS2 adds its test/event fields 99999841..99999879 (odd ids but 99999845) and 99999899 at 200,
    // 99999900 at 500 and 99999901 at 1000. useFileSetting: Zakum's field 2000207 (camera/map/02000207.xml), and fields without a
    // boss target file.
    [DataCase("MS2_DATA", 1, 1000f, "2000064,2000207")]
    [DataCase("MS2_GMS2_DATA", 23, 1000f + 20 * 200f + 500f + 1000f, "2000207,2000426")]
    [GameData]
    public void CameraExtraDistanceAndUseFileSettingFollowEveryRow(string set, int extraRows, float extraSum, string fileSettings)
    {
        var packs = new PackSet(DataSets.Dir());
        var extra = new SortedDictionary<int, float>();
        var fileSetting = new SortedSet<int>();
        int rows = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            rows++;
            float wantExtra = float.TryParse((string)env.Element("ui")?.Attribute("cameraExtraDistance"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : 0f;
            bool wantFile = ((string)env.Element("camera")?.Attribute("useFileSetting"))?.ToLowerInvariant() is "true" or "yes" or "1";
            Assert.That(f.CameraExtraDistance, Is.EqualTo(wantExtra), "field " + f.Id);
            Assert.That(f.Camera.UseFileSetting, Is.EqualTo(wantFile), "field " + f.Id);
            if (wantExtra != 0) extra[f.Id] = wantExtra;
            if (wantFile) fileSetting.Add(f.Id);
        }
        TestContext.WriteLine($"{DataSets.Var}: {rows} fields; cameraExtraDistance {string.Join(", ", extra.Select(e => $"{e.Key}={e.Value}"))}; "
            + $"useFileSetting {string.Join(", ", fileSetting)}");
        // the later GMS2 build (Steam depot, 1204 fields) has none of the test/event fields; 2000207, 2000426 and 9090001 read the camera file
        if (DataSets.IsLaterGms2Build(packs)) (extraRows, extraSum, fileSettings) = (1, 1000f, "2000207,2000426,9090001");
        Assert.That(extra[62000000], Is.EqualTo(1000f));                       // the house field
        Assert.That(extra.Count, Is.EqualTo(extraRows));
        Assert.That(extra.Values.Sum(), Is.EqualTo(extraSum));
        Assert.That(string.Join(",", fileSetting), Is.EqualTo(fileSettings));
    }

    /// <summary>&lt;ui isNoSkipFrame&gt; (fielddatacli.cpp:72 and :236, a bool, default false: the field's objects update their
    /// pose every frame however far they are, WorldService::FUN_141bbc4e0, worldservice_1.cpp:625-631) on every field of the
    /// data, and the fields that set it.</summary>
    // KMS 200 fields, GMS2 207 (2000386, 2000527-528 KMS only; 2000499, 2000532-533 GMS2 only): among them Zakum's 2000207 and
    // the KMS boss dungeon 2200001 (not set on GMS2); no town (Tria 2000001 updates its far objects at the interval)
    [DataCase("MS2_DATA", 200, 2200001)]
    [DataCase("MS2_GMS2_DATA", 207, 2000055)]
    [GameData]
    public void NoSkipFrameFollowsEveryRow(string set, int count, int alsoSet)
    {
        var packs = new PackSet(DataSets.Dir());
        var set1 = new SortedSet<int>();
        int rows = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            rows++;
            var raw = ((string)env.Element("ui")?.Attribute("isNoSkipFrame"))?.ToLowerInvariant();
            // QueryBoolAttribute's words; any other value would keep the default and must be looked at, not read as false here
            Assert.That(raw, Is.Null.Or.AnyOf("true", "yes", "1", "false", "no", "0"), "field " + f.Id + " isNoSkipFrame");
            bool want = raw is "true" or "yes" or "1";
            Assert.That(f.NoSkipFrame, Is.EqualTo(want), "field " + f.Id);
            if (want) set1.Add(f.Id);
        }
        TestContext.WriteLine($"{DataSets.Var}: {rows} fields; isNoSkipFrame {set1.Count}: {string.Join(",", set1)}");
        if (!DataSets.IsLaterGms2Build(packs)) Assert.That(set1.Count, Is.EqualTo(count));
        Assert.That(set1, Does.Contain(2000207).And.Contain(alsoSet).And.Not.Contain(2000001));
    }

    /// <summary>
    /// CFieldData::LoadFieldData (fielddata.cpp:583) builds each field from FUN_14028f8d0's environment: the KMS frontier
    /// fields list a Season3 environment first and a BattleField51to55 one after, and the later feature's xblock (_BF_02, where
    /// the server places portals and spawns) is the field. Taking the first environment built the _BF layout, whose ground
    /// stands where _BF_02's portals are, so an arrival at one of them landed inside the cubes and fell through the field.
    /// Every row with several available environments reads the same environment as the feature pick.
    /// </summary>
    [Test]
    [GameData]
    public void FieldsAreBuiltFromTheFeaturePickedEnvironment()
    {
        var packs = new PackSet(DataSets.Dir());
        int multi = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            if (fd.Elements("environment").Count(e => Ms2.Ui.FeatureElements.IsAvailable(packs, e)) < 2) continue;
            var want = (string)Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd)?.Element("xblock")?.Attribute("name");
            if (want == null || (int?)fd.Attribute("id") is not int id) continue;
            multi++;
            Assert.That(FieldData.XBlockOf(packs, id), Is.EqualTo(want), "field " + id);
            Assert.That(FieldData.FindById(packs, id)?.XBlock, Is.EqualTo(want), "field " + id);
            Assert.That(FieldData.FindByXBlock(packs, want)?.Id, Is.EqualTo(id), "field " + id);
        }
        TestContext.WriteLine($"{DataSets.Var}: {multi} fields with several available environments");
        // the guard reads the data, not the result under test: a fall back to _BF must fail here, not skip
        var row = FieldData.Document(packs).Root.Elements("fieldData").FirstOrDefault(f => (int?)f.Attribute("id") == 2000261);
        if (row == null || !row.Elements("environment").Any(e => (string)e.Attribute("feature") == "BattleField51to55"))
            Assert.Ignore("the data has no frontier fields with two environments");
        foreach (int id in new[] { 2000176, 2000235, 2000236, 2000259, 2000260, 2000261, 2000262, 2000263, 2000264 })
            Assert.That(FieldData.XBlockOf(packs, id), Is.EqualTo($"0{id}_BF_02"), "frontier field " + id);
    }

    /// <summary>&lt;ui fieldName&gt; (CFieldDataCli m_nFieldName, fielddatacli.cpp:70,224) defaults to 1 when absent and
    /// follows the attribute on every field of the data.</summary>
    [Test]
    [GameData]
    public void FieldNameIdFollowsTheUiAttribute()
    {
        var packs = new PackSet(DataSets.Dir());
        int shown = 0, hidden = 0;
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var env = Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);
            if (env?.Element("xblock")?.Attribute("name") == null) continue;
            var f = FieldData.FindById(packs, (int)fd.Attribute("id"));
            if (f == null || f.Id != (int)fd.Attribute("id")) continue;
            int want = int.TryParse((string)env.Element("ui")?.Attribute("fieldName"), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 1;
            Assert.That(f.FieldNameId, Is.EqualTo(want), "field " + f.Id);
            if (want != 0) shown++; else hidden++;
        }
        TestContext.WriteLine($"{DataSets.Var}: fieldName shown {shown}, hidden {hidden}");
        Assert.That(shown, Is.GreaterThan(0));
        Assert.That(hidden, Is.GreaterThan(0));
        Assert.That(FieldData.FindById(packs, 2000001)?.FieldNameId, Is.Not.EqualTo(0));
    }
}
