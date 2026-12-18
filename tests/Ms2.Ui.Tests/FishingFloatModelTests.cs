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
    [TestCase(1, "Eff_fishing_float_A01")]
    [TestCase(4, "Eff_fishing_float_A01")]
    [TestCase(5, "Eff_fishing_float_B01")]
    [TestCase(8, "Eff_fishing_float_B01")]
    [TestCase(9, "Eff_fishing_float_C01")]
    [TestCase(12, "Eff_fishing_float_C01")]
    [TestCase(13, "Eff_fishing_float_D01")]
    [TestCase(15, "Eff_fishing_float_D01")]
    [TestCase(16, "Eff_fishing_float_E01")]
    [TestCase(18, "Eff_fishing_float_E01")]
    [TestCase(19, "Eff_fishing_float_F01")]
    [TestCase(21, "Eff_fishing_float_F01")]
    public void TheGradePicksTheModel(int grade, string name) => Assert.That(FishingFloatModel.NameOf(grade), Is.EqualTo(name));

    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(22)]
    [TestCase(99)]
    public void AGradeOutsideTheTableNamesNoModel(int grade) => Assert.That(FishingFloatModel.NameOf(grade), Is.Null);

    [Test]
    public void TheGuideSubStatePicksTheSequence()
    {
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatIdle), Is.EqualTo("float_Idle_A"));
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatFishing), Is.EqualTo("float_Fishing_A"));
        Assert.That(FishingFloatModel.SequenceOf(FishingState.FloatEnd), Is.EqualTo("float_End_A"));
        Assert.That(FishingFloatModel.SequenceOf(0), Is.EqualTo("float_Idle_A"), "a guide with no sub state yet idles");
    }

    [Test]
    public void TheFloatShowsOnItsOwnFlagOrOnceTheOwnerLeftTheCast()
    {
        Assert.That(FishingFloatModel.Shown(false, true, FishingState.SubStart), Is.False, "the owner is still casting");
        Assert.That(FishingFloatModel.Shown(true, true, FishingState.SubStart), Is.True);
        Assert.That(FishingFloatModel.Shown(false, true, FishingState.SubIdle), Is.True);
        Assert.That(FishingFloatModel.Shown(false, false, FishingState.SubIdle), Is.False, "no owner in the field");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryFloatModelLoadsWithItsNifAndSequences(string variable)
    {
        var packs = TestData.Packs(DataSets.Dir());
        const string archive = "Resource/Model/Effect";
        var bad = new List<string>();
        foreach (var name in FishingFloatModel.AllNames)
        {
            string entry = packs.FindByFileName(archive, name.ToLowerInvariant() + ".kfm");
            if (entry == null) { bad.Add($"{name}: no kfm in the Effect archive"); continue; }
            var kfm = KfmFile.Load(packs, archive, entry);
            string nif = KfmFile.Resolve(entry, kfm.Nif);
            if (!nif.EndsWith(".nif")) nif += ".nif";
            if (!packs.Exists(archive, nif)) bad.Add($"{name}: nif {nif} missing");
            foreach (var seq in new[] { FishingState.FloatIdle, FishingState.FloatFishing, FishingState.FloatEnd })
            {
                string want = FishingFloatModel.SequenceOf(seq);
                var s = kfm.ByName(want);
                if (s == null) { bad.Add($"{name}: no sequence {want}"); continue; }
                string kf = KfmFile.Resolve(entry, s.KfPath);
                if (!packs.Exists(archive, kf)) bad.Add($"{name}: kf {kf} missing");
            }
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }
}
