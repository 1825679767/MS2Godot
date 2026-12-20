using Ms2.Formats.Model;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The float of a fishing guide (CFishingGuideObject::vfunc_124 @0x1410a4480, cubecraft_1.cpp:966-993): the kfm the owner's
/// fishing grade names, the sequence the guide's sub state plays (StateFishingFloat::vfunc_9, statefishingdata.cpp:610-620), and
/// that every model of the table resolves in the data set with its nif, sequences and kfs.
/// </summary>
[DataFixture]
public class FishingFloatModelTests
{
    [TestCase(1, 0)]
    [TestCase(4, 0)]
    [TestCase(5, 1)]
    [TestCase(8, 1)]
    [TestCase(9, 2)]
    [TestCase(12, 2)]
    [TestCase(13, 3)]
    [TestCase(15, 3)]
    [TestCase(16, 4)]
    [TestCase(18, 4)]
    [TestCase(19, 5)]
    [TestCase(21, 5)]
    public void TheGradePicksTheBand(int grade, int band)
    {
        Assert.That(FishingFloatModel.BandOf(grade), Is.EqualTo(band));
        Assert.That(FishingFloatModel.AssetKeyOf(grade), Is.EqualTo(FishingFloatModel.AssetKeys[band]));
    }

    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(22)]
    [TestCase(99)]
    public void AGradeOutsideTheTableNamesNoModel(int grade)
    {
        Assert.That(FishingFloatModel.BandOf(grade), Is.EqualTo(-1));
        Assert.That(FishingFloatModel.AssetKeyOf(grade), Is.Null);
        Assert.That(FishingFloatModel.NameOf(grade, _ => "urn:gamebryo-animation:Anything"), Is.Null);
    }

    [Test]
    public void TheNameComesFromTheTableValueOfTheBandsKey()
    {
        var table = new Dictionary<string, string>();
        for (int i = 0; i < FishingFloatModel.AssetKeys.Length; i++)
            table[FishingFloatModel.AssetKeys[i]] = "urn:gamebryo-animation:Model" + i;
        string Read(string key) => table.TryGetValue(key, out var v) ? v : "";
        for (int grade = FishingFloatModel.FirstGrade; grade <= FishingFloatModel.LastGrade; grade++)
            Assert.That(FishingFloatModel.NameOf(grade, Read), Is.EqualTo("Model" + FishingFloatModel.BandOf(grade)), $"grade {grade}");
        table[FishingFloatModel.AssetKeys[2]] = "Plain_Name.kfm";
        Assert.That(FishingFloatModel.NameOf(10, Read), Is.EqualTo("Plain_Name"));
        table[FishingFloatModel.AssetKeys[2]] = "";
        Assert.That(FishingFloatModel.NameOf(10, Read), Is.Null, "a table with no value for the key names no model");
        Assert.That(FishingFloatModel.NameOf(10, null), Is.Null);
    }

    [Test]
    public void TheGuideSubStatePicksTheSequence()
    {
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatIdle), Is.EqualTo("float_Idle_A"));
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatFishing), Is.EqualTo("float_Fishing_A"));
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatEnd), Is.EqualTo("float_End_A"));
        Assert.That(FishingFloatModel.SequenceOf(0), Is.Null, "the client plays nothing for another sub state");
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatEnd + 1), Is.Null);
    }

    [Test]
    public void TheFloatShowsOnItsOwnFlagOrOnceTheOwnerLeftTheCast()
    {
        Assert.That(FishingFloatModel.Shown(false, true, FishingState.SubStart), Is.False, "the owner is still casting");
        Assert.That(FishingFloatModel.Shown(true, true, FishingState.SubStart), Is.True);
        Assert.That(FishingFloatModel.Shown(false, true, FishingState.SubIdle), Is.True);
        Assert.That(FishingFloatModel.Shown(false, false, FishingState.SubIdle), Is.False, "no owner in the field");
    }

    [Test]
    public void AnOwnerTheOptimizerHidesTakesItsFloatAlong()
    {
        Assert.That(FishingFloatModel.Shown(true, true, FishingState.SubIdle, ownerHidden: true), Is.False, "vfunc_24 hides the float");
        Assert.That(FishingFloatModel.Shown(false, true, FishingState.SubIdle, ownerHidden: true), Is.False);
        Assert.That(FishingFloatModel.Shown(true, true, FishingState.SubIdle, ownerHidden: false), Is.True, "shown again with the owner");
    }

    [Test]
    public void AFieldUsersGradeComesFromTheFishingEntryOfTheirMasteryBlock()
    {
        var table = new Ms2.Ui.Items.MasteryRecipeTable(null, System.Xml.Linq.XDocument.Parse(
            "<ms2><mastery type='1'><v grade='1' value='0' /><v grade='2' value='100' /><v grade='3' value='300' /></mastery></ms2>"));
        var block = new int[12];
        block[FishingFloatModel.MasteryType] = 150;
        Assert.That(FishingFloatModel.GradeOfBlock(table, block), Is.EqualTo(2), "a real grade");
        block[FishingFloatModel.MasteryType] = 300;
        Assert.That(FishingFloatModel.GradeOfBlock(table, block), Is.EqualTo(3));
        Assert.That(FishingFloatModel.GradeOfBlock(table, null), Is.EqualTo(0), "the user is not in the field");
        Assert.That(FishingFloatModel.GradeOfBlock(table, new int[1]), Is.EqualTo(0), "a block too short for the fishing entry");
        Assert.That(FishingFloatModel.GradeOfBlock(table, System.Array.Empty<int>()), Is.EqualTo(0));
        Assert.That(FishingFloatModel.GradeOfBlock(null, block), Is.EqualTo(0), "no table");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryFloatAssetKeyResolvesToAModelWithItsNifAndSequences(string variable)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        const string archive = "Resource/Model/Effect";
        var bad = new List<string>();
        Assert.That(FishingFloatModel.AssetKeys, Has.Length.EqualTo(6));
        foreach (var key in FishingFloatModel.AssetKeys)
        {
            string name = FishingFloatModel.KfmNameOf(tables.CommonResource(key));
            if (name == null) { bad.Add($"{key}: no value in commonResource"); continue; }
            string entry = packs.FindByFileName(archive, name.ToLowerInvariant() + ".kfm");
            if (entry == null) { bad.Add($"{key} = {name}: no kfm in the Effect archive"); continue; }
            var kfm = KfmFile.Load(packs, archive, entry);
            string nif = KfmFile.Resolve(entry, kfm.Nif);
            if (!nif.EndsWith(".nif")) nif += ".nif";
            if (!packs.Exists(archive, nif)) bad.Add($"{key} = {name}: nif {nif} missing");
            foreach (var seq in new[] { FishingState.FloatIdle, FishingState.FloatFishing, FishingState.FloatEnd })
            {
                string want = FishingFloatModel.SequenceOf(seq);
                var s = kfm.ByName(want);
                if (s == null) { bad.Add($"{key} = {name}: no sequence {want}"); continue; }
                string kf = KfmFile.Resolve(entry, s.KfPath);
                if (!packs.Exists(archive, kf)) bad.Add($"{key} = {name}: kf {kf} missing");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
        // every grade of the table reaches a loadable name through the data set's own table
        for (int grade = FishingFloatModel.FirstGrade; grade <= FishingFloatModel.LastGrade; grade++)
            Assert.That(FishingFloatModel.NameOf(grade, tables.CommonResource), Is.Not.Null, $"grade {grade}");
    }
}
