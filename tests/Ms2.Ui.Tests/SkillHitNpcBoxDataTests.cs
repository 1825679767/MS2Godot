using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every npc row's body box where the client's own hit search has it (CNpc::vfunc_50 / vfunc_51,
/// unit_14108e1e0_npcactorandvibrate.cpp:2162-2236, GameObject::vfunc_50, gameobject.cpp:1030): a small area just inside each
/// side of the scaled, moved box hits it and one just outside does not.
/// </summary>
[DataFixture]
public class SkillHitNpcBoxDataTests
{
    const float Half = 0.5f;   // half the probe area's width

    static SkillAttackData Probe()
    {
        var doc = XDocument.Parse("<ms2><skill id=\"100\"><basic mainType=\"1\"/><level value=\"1\"><motion sequenceName=\"A\">"
            + "<attack point=\"Hit_01\" targetCount=\"5\"><range rangeType=\"box\" distance=\"1\" height=\"1\" width=\"1\"/></attack>"
            + "</motion></level></skill></ms2>");
        var t = new SkillDataTable(() => new[] { doc }, (e, n, _) => e.Elements(n).ToList());
        return t.GetSkillData(100).GetLevelData(1).Motions[0].Attacks[0];
    }

    /// <summary>A 1 unit area centred on <paramref name="at"/> against the npc alone.</summary>
    static bool Hits(SkillAttackData a, Vector3 at, HitCandidate[] npc, List<int> into)
    {
        SkillHit.AreaPose(a, at + new Vector3(0, Half, -Half), Vector3.Zero, out var pos, out var r);
        var shape = SkillHitShape.Pose(a.Range, 0, pos, r);
        SkillHit.Detect(shape, pos, r, 1, false, false, npc, () => 0, into);
        return into.Count == 1;
    }

    [Test, GameData]
    public void EveryRowsBoxIsHitInsideEachSideAndMissedOutside()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcTable(packs);
        var a = Probe();
        var into = new List<int>();
        var one = new HitCandidate[1];
        var problems = new List<string>();
        int rows = 0, scaled = 0, moved = 0, both = 0, wider = 0, far = 0, bosses = 0, bossChanged = 0;
        var at = new Vector3(1000, -2000, 300);
        foreach (var row in table.Rows)
        {
            if (row.CollisionShape != "box" || row.CollisionWidth <= 0 || row.CollisionDepth <= 0 || row.CollisionHeight <= 0) continue;
            rows++;
            bool offset = SkillHit.CollisionOffset(row) != Vector3.Zero, scale = row.Scale != 1f;
            if (scale) scaled++;
            if (offset) moved++;
            if (scale && offset) both++;
            if (row.IsBoss) { bosses++; if (scale || offset) bossChanged++; }
            var half = new Vector3(row.CollisionWidth, row.CollisionDepth, row.CollisionHeight) * (0.5f * row.Scale);
            float grown = MathF.Max(MathF.Abs(half.X - row.CollisionWidth / 2), MathF.Abs(half.Y - row.CollisionDepth / 2));
            if (grown >= 50f) wider++;
            if (new Vector2(row.CollisionWidthOffset, row.CollisionDepthOffset).Length() >= 50f) far++;
            foreach (float yaw in new[] { 0f, 90f, 215f })
            {
                // the sides from the row's own numbers: the npc's right and front, the offsets turned with it, the feet at z
                float t = (yaw - 180f) * MathF.PI / 180f;
                var side = new Vector3(MathF.Cos(t), MathF.Sin(t), 0);
                var front = new Vector3(-MathF.Sin(t), MathF.Cos(t), 0);
                var centre = at + side * row.CollisionWidthOffset + front * row.CollisionDepthOffset
                    + new Vector3(0, 0, row.CollisionHeightOffset + half.Z);
                one[0] = new HitCandidate { Id = row.Id, Position = at, Kind = HitKind.Npc, Body = SkillHit.NpcBody(row, at, yaw, row.Scale, null, 0f) };
                Check(side, half.X, "side");
                Check(-side, half.X, "other side");
                Check(front, half.Y, "front");
                Check(-front, half.Y, "back");
                Check(Vector3.UnitZ, half.Z, "top");
                Check(-Vector3.UnitZ, half.Z, "bottom");

                void Check(Vector3 to, float reach, string what)
                {
                    if (!Hits(a, centre + to * (reach - MathF.Min(reach, 0.25f)), one, into)) problems.Add($"{row.Id} at {yaw}: missed inside its {what}");
                    if (Hits(a, centre + to * (reach + 1.5f), one, into)) problems.Add($"{row.Id} at {yaw}: hit outside its {what}");
                }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {rows} rows with a box; {scaled} scaled, {moved} with an offset, {both} with both; "
            + $"a side moves 50 or more by the scale in {wider}, the box moves 50 or more by the offset in {far}; {bossChanged} of {bosses} bosses change");
        Assert.That(problems.Take(20), Is.Empty, $"{problems.Count} problems");
        Assert.That(scaled, Is.GreaterThan(0), "the data has scaled npcs");
        Assert.That(moved, Is.GreaterThan(0), "the data has npcs with collision offsets");
    }
}
