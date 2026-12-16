using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Whole-list sweep over both game data sets (KMS and GMS2) of every camera setting whose yaw can differ from the default
/// follow camera (hangle 45):
/// - every <see cref="FieldData"/> follow camera with non-default hangle;
/// - every <see cref="BossTargetCameraData"/> field camera;
/// - every <c>MS2TriggerCamera</c> entity (Lock / Action / FlyBy modes) across all xblocks, including map 2000393;
/// - every <see cref="LocalCameraSetup"/> across all xblocks.
/// For each non-rolled, non-overhead camera, projects the four cardinal movement vectors produced by
/// <see cref="CameraMath.TryMoveYawFromEuler"/> + <see cref="CameraMath.MoveWorldDir"/> (MyPC::vfunc_67 @0x141522CE0 ->
/// PCBase::vfunc_67 @0x14166cf40 -> PCBase::CalcMoveDirection @0x141674a10) through the rendered camera basis and asserts
/// each key matches its screen direction.
/// </summary>
[NonParallelizable]
[DataFixture]
public class CameraMoveRelativeSweepTests
{
    static float MaxKeyErrDeg(float moveYaw, Vector3 camRight, Vector3 camUp, Vector3 camFwd)
    {
        bool downward = camFwd.Y < -0.01f;
        var verticalOrDepth = downward ? camUp : camFwd;
        float maxErr = 0f;
        (float inX, float inY, float wantX, float wantY)[] keys =
        {
            (0f, 1f, 0f, 1f),
            (0f, -1f, 0f, -1f),
            (-1f, 0f, -1f, 0f),
            (1f, 0f, 1f, 0f),
        };
        foreach (var (inX, inY, wantX, wantY) in keys)
        {
            var (wx, wz) = CameraMath.MoveWorldDir(moveYaw, inX, inY);
            float sx = wx * camRight.X + wz * camRight.Z;
            float sy = wx * verticalOrDepth.X + wz * verticalOrDepth.Z;
            float len = MathF.Sqrt(sx * sx + sy * sy);
            if (len < 1e-5f) { maxErr = 180f; continue; }
            float dot = Math.Clamp((sx * wantX + sy * wantY) / len, -1f, 1f);
            maxErr = MathF.Max(maxErr, MathF.Acos(dot) * (180f / MathF.PI));
        }
        return maxErr;
    }

    static (Vector3 Right, Vector3 Up, Vector3 Fwd) BasisFromEuler(Vector3 rot)
    {
        Span<double> m = stackalloc double[9];
        CameraMath.FromEuler(rot.X, rot.Y, rot.Z, m);
        Vector3 Col(Span<double> k, int c) => new((float)k[c], (float)k[6 + c], (float)-k[3 + c]);
        return (Col(m, 2), Col(m, 1), Col(m, 0));
    }

    [Test, GameData]
    public void EveryNonDefaultFollowAndBossCameraMapsKeysToScreenDirections()
    {
        using var packs = new PackSet(DataSets.Dir());
        var doc = FieldData.Document(packs);
        int total = 0, nonDefault = 0, bossCount = 0;
        foreach (var el in doc.Descendants("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, el);
            if (fd == null) continue;
            total++;
            var zoom = new TargetCameraZoom { Setting = fd.Camera };
            zoom.Reset();
            float ms2Yaw = (fd.Camera.HAngleDeg + 180f) * (MathF.PI / 180f);
            zoom.Place(Vector3.Zero, zoom.Distance, ms2Yaw, out var eye, out var look, out var offset);
            float playerYaw = MathF.Atan2(offset.X, offset.Z);
            var camFwd = Vector3.Normalize(look - eye);
            var camRight = Vector3.Normalize(Vector3.Cross(camFwd, Vector3.UnitY));
            var camUp = Vector3.Normalize(Vector3.Cross(camRight, camFwd));
            float err = MaxKeyErrDeg(playerYaw, camRight, camUp, camFwd);
            Assert.That(err, Is.LessThan(0.5f), $"map {fd.Id} ({fd.XBlock}) hangle={fd.Camera.HAngleDeg} vangle={fd.Camera.VAngleDeg}");
            if (MathF.Abs(fd.Camera.HAngleDeg - 45f) > 0.01f) nonDefault++;

            if (BossTargetCameraData.Load(packs, fd) is { } boss)
            {
                bossCount++;
                float byaw = boss.HAngleDeg * (MathF.PI / 180f);
                float bpitch = boss.VAngleDeg * (MathF.PI / 180f);
                var boff = new Vector3(MathF.Sin(byaw), MathF.Cos(bpitch), -MathF.Cos(byaw));
                var bfwd = Vector3.Normalize(-boff);
                var bright = Vector3.Normalize(Vector3.Cross(bfwd, Vector3.UnitY));
                var bup = Vector3.Normalize(Vector3.Cross(bright, bfwd));
                Assert.That(CameraMath.TryMoveYaw(bfwd.X, bfwd.Z, out float bMoveYaw), Is.True, $"boss map {fd.Id}");
                Assert.That(MaxKeyErrDeg(bMoveYaw, bright, bup, bfwd), Is.LessThan(0.5f), $"boss map {fd.Id}");
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: follow total={total}, non-45 hangle={nonDefault} (0 fail), boss={bossCount} (0 fail)");
        Assert.That(nonDefault, Is.GreaterThan(0));
    }

    [Test, GameData]
    public void EveryTriggerAndLocalCameraMapsKeysToScreenDirections()
    {
        Assert.That(CameraMath.UsesTriggerCameraYaw(2), Is.False, "follow mode 2 uses follow camera");
        foreach (int m in new[] { 3, 4, 5, 0x10, 0x12, 0x13 })
            Assert.That(CameraMath.UsesTriggerCameraYaw(m), Is.True, $"trigger mode {m} must drive movement yaw");
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var doc = FieldData.Document(packs);
        var byXBlock = new Dictionary<string, List<FieldData>>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in doc.Descendants("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, el);
            if (fd == null) continue;
            if (!byXBlock.TryGetValue(fd.XBlock, out var list)) byXBlock[fd.XBlock] = list = new();
            list.Add(fd);
        }

        int tcMaps = 0, tcOffYawMaps = 0, tcEntities = 0, tcOffYawEntities = 0, tcStraightDown = 0, tcRolled = 0, tcOverhead = 0;
        int lcMaps = 0, lcSetups = 0, lcOffYaw = 0;
        bool checked2000393 = false;

        foreach (var (xb, flist) in byXBlock)
        {
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, xb); } catch { continue; }
            if (map == null) continue;

            var f0 = flist[0];
            var z0 = new TargetCameraZoom { Setting = f0.Camera };
            z0.Reset();
            z0.Place(Vector3.Zero, z0.Distance, (f0.Camera.HAngleDeg + 180f) * (MathF.PI / 180f), out _, out _, out var off0);
            float followYaw = MathF.Atan2(off0.X, off0.Z);

            bool mapHasTc = false, mapOffYaw = false;
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2TriggerCamera")) continue;
                mapHasTc = true;
                tcEntities++;
                var r = e.RotationDeg;
                var rot = new Vector3((float)r.X, (float)r.Y, (float)r.Z);
                var (sr, su, cf) = BasisFromEuler(rot);
                if (!CameraMath.TryMoveYawFromEuler(rot.X, rot.Y, rot.Z, out float moveYaw))
                {
                    tcStraightDown++;
                    continue;
                }
                float errVsFollow = MaxKeyErrDeg(followYaw, sr, su, cf);
                if (errVsFollow > 5f) { tcOffYawEntities++; mapOffYaw = true; }

                // Skip intentionally rolled cameras (|sr.Y| > 0.01) and near-vertical overhead cameras (|cf.Y| > 0.995)
                if (MathF.Abs(sr.Y) > 0.01f) { tcRolled++; continue; }
                if (MathF.Abs(cf.Y) > 0.995f) { tcOverhead++; continue; }

                float err = MaxKeyErrDeg(moveYaw, sr, su, cf);
                Assert.That(err, Is.LessThan(1.0f),
                    $"map {f0.Id} ({xb}) MS2TriggerCamera {(int)e.Number("TriggerObjectID")} rot={rot}");

                if (f0.Id == 2000393 && (int)e.Number("TriggerObjectID") == 302)
                {
                    checked2000393 = true;
                    float yawDiffDeg = MathF.Abs(moveYaw - followYaw) * (180f / MathF.PI);
                    Assert.That(yawDiffDeg, Is.EqualTo(45f).Within(1f), "map 2000393 cam 302 is 45 deg off default follow yaw");
                    Assert.That(errVsFollow, Is.GreaterThan(45f), "using follow yaw on cam 302 produces foreshortened >45 deg screen error");
                    Assert.That(err, Is.LessThan(0.1f), "map 2000393 cam 302 must map keys to exact screen directions");
                }
            }
            if (mapHasTc) tcMaps += flist.Count;
            if (mapOffYaw) tcOffYawMaps += flist.Count;

            var locals = LocalCameraSetup.All(map.Entities);
            if (locals.Count > 0)
            {
                lcMaps += flist.Count;
                foreach (var s in locals)
                {
                    lcSetups++;
                    var (sr, su, cf) = BasisFromEuler(s.Setting.Rotation);
                    if (!CameraMath.TryMoveYawFromEuler(s.Setting.Rotation.X, s.Setting.Rotation.Y, s.Setting.Rotation.Z, out float moveYaw))
                        continue;
                    if (MaxKeyErrDeg(followYaw, sr, su, cf) > 5f) lcOffYaw++;
                    if (MathF.Abs(sr.Y) > 0.01f || MathF.Abs(cf.Y) > 0.995f) continue;
                    Assert.That(MaxKeyErrDeg(moveYaw, sr, su, cf), Is.LessThan(1.0f),
                        $"map {f0.Id} ({xb}) LocalCameraSetup {s.LocalCameraId} rot={s.Setting.Rotation}");
                }
            }
        }

        TestContext.Progress.WriteLine(
            $"{DataSets.Var}: TriggerCamera maps={tcMaps} (offYaw={tcOffYawMaps}), entities={tcEntities} (offYaw={tcOffYawEntities}, straightDown={tcStraightDown}, rolled={tcRolled}, overhead={tcOverhead}); " +
            $"LocalCamera maps={lcMaps}, setups={lcSetups} (offYaw={lcOffYaw})");
        Assert.That(checked2000393, Is.True, "map 2000393 MS2TriggerCamera 302 was swept");
        Assert.That(tcOffYawMaps, Is.GreaterThan(0));
    }
}
