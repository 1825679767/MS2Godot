using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The scale rate of an npc (PCBase::vfunc_97, the buff multiplier against the model scale) and of a pet (CPet::vfunc_97,
/// petactor.cpp:263-284: its own scale, or the buff multiplier when one is on, against its row's model scale).
/// </summary>
[DataFixture]
public class NpcScaleRateTests
{
    [Test]
    public void APetAtItsRowScaleRunsAtOne()
    {
        Assert.That(NpcScaleRate.Pet(1f, 0.45f, 0.45f), Is.EqualTo(1f));
        Assert.That(NpcScaleRate.Pc(1f, 0.45f), Is.EqualTo(0.5f), "PCBase's rate: 1 against 0.45");
        Assert.That(NpcScaleRate.Pet(1f, 1f, 1f), Is.EqualTo(1f));
    }

    [Test]
    public void APetsOwnScaleAgainstItsRowsSetsTheRate()
    {
        Assert.That(NpcScaleRate.Pet(1f, 0.9f, 0.45f), Is.EqualTo(0.5f), "twice the row's scale");
        Assert.That(NpcScaleRate.Pet(1f, 1.8f, 0.45f), Is.EqualTo(0.5f), "above twice");
        Assert.That(NpcScaleRate.Pet(1f, 0.2f, 0.45f), Is.EqualTo(1.5f), "below half");
        Assert.That(NpcScaleRate.Pet(1f, 0.3f, 0.6f), Is.EqualTo(1.5f).Within(1e-6f), "at half: 2 - 0.5");
        Assert.That(NpcScaleRate.Pet(1f, 0.6f, 0.8f), Is.EqualTo(2f - 0.6f / 0.8f).Within(1e-6f));
        Assert.That(NpcScaleRate.Pet(1f, 1.2f, 0.8f), Is.EqualTo(1f - 0.4f / 1.6f).Within(1e-6f));
    }

    [Test]
    public void AScaleBuffOnAPetTakesThePlaceOfItsScale()
    {
        Assert.That(NpcScaleRate.Pet(1.5f, 0.45f, 0.45f), Is.EqualTo(0.5f), "1.5 against the row's 0.45");
        Assert.That(NpcScaleRate.Pet(0.45f, 0.9f, 0.45f), Is.EqualTo(1f), "the buff, not the pet's 0.9");
        Assert.That(NpcScaleRate.Pet(1f + 5e-7f, 0.45f, 0.45f), Is.EqualTo(1f), "a buff nearly 1 is none (IsNearlyEqual)");
    }

    [Test]
    public void AScaleBuffOnAWalkingPetPlaysItsSequenceAgain()
    {
        var w = NpcWalkRate.Enter();
        float move = MoveSpeedRate.Pc(0);
        w.Tick(move, NpcScaleRate.Pet(1f, 0.45f, 0.45f));
        Assert.That(w.Tick(move, NpcScaleRate.Pet(1f, 0.45f, 0.45f)), Is.False, "kept at 1");
        Assert.That(w.Tick(move, NpcScaleRate.Pet(1.5f, 0.45f, 0.45f)), Is.True, "a scale buff of 1.5 on a 0.45 pet: 1 to 0.5");
    }

    /// <summary>The retail FieldAddPet packets against the data set's npc rows: how many pets have a row scale other than 1 and how
    /// many run at another rate than PCBase's would give them. Ignored without MS2_SNIFFS.</summary>
    [Test, GameData]
    public void RetailPetsRunAtTheirRowsScale()
    {
        string root = Environment.GetEnvironmentVariable("MS2_SNIFFS");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("MS2_SNIFFS needed");
        string set = DataSets.Name == "gms2" ? "gms2" : "kms2";
        string dir = Path.Combine(root, set + "-sniffs");
        if (!Directory.Exists(dir)) Assert.Ignore($"MS2_SNIFFS has no {set}-sniffs folder");
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcTable(packs);
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int pets = 0, noRow = 0, rowScaleNot1 = 0, otherRate = 0, ownScale = 0;
        foreach (var path in Directory.GetFiles(dir, "*.msb", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            MsbFile f;
            try { f = MsbFile.Read(path); } catch (Exception) { continue; }
            if (set == "kms2" && f.Build < 2520) continue;
            var t = new FieldTracker { Profile = profile, NpcLayoutOf = id => { var r = table.Find(id); return r == null ? default : new NpcLayout(r.IsBoss, r.HasDamagedHpBarTag); } };
            foreach (var p in f.Packets)
            {
                if (!p.ServerToClient) continue;
                try { t.Inbound(new RawPacket(p.Opcode, p.Data)); } catch (Exception) { continue; }
                while (t.Events.TryDequeue(out var e))
                {
                    if (e is not NpcAddedEvent { Pet: { } pet }) continue;
                    pets++;
                    var row = table.Find(pet.NpcId);
                    if (row == null) { noRow++; continue; }
                    float ac = pet.ScaleAc(row.Scale);
                    if (row.Scale != 1f) rowScaleNot1++;
                    if (ac != row.Scale) ownScale++;
                    if (NpcScaleRate.Pet(1f, ac, row.Scale) != NpcScaleRate.Pc(1f, ac)) otherRate++;
                }
            }
        }
        TestContext.Out.WriteLine($"{set}: {pets} FieldAddPet, {noRow} without a row, {rowScaleNot1} with a row scale other than 1, " +
            $"{ownScale} at a scale other than the row's, {otherRate} whose CPet rate is not PCBase's");
        Assert.That(pets, Is.GreaterThan(0), "the sniffs hold pets");
        Assert.That(otherRate, Is.GreaterThan(0), "pets whose Run_ speed PCBase's rate gets wrong");
    }
}
