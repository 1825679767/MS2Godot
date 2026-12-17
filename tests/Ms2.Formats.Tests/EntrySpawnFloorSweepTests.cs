using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Whole-list sweep of every SpawnPointPC and Portal across all xblock maps (KMS and GMS2):
/// checks CSceneStateGame::OnAddUser's spawn ground probe (scenestategame.cpp:11138, 11174-11181) —
/// RayCastFixedDirection down from pos.z + 25 on groups 0x389 (physxhelper.cpp:454), then
/// CPhysXHelper::CheckCapsuleOverlap at hit.z + 25 on groups 0x289 (physxhelper.cpp:529-556, water group 8 excluded) —
/// and classifies every entry that sits above its floor or whose capsule overlap leaves the body in mid-air to fall.
/// </summary>
[DataFixture]
public class EntrySpawnFloorSweepTests
{
    const uint DownRayGroups = 0x389;
    const uint SpawnOverlapGroups = 0x289;
    const double CapsuleRadius = 25.0;
    const double CapsuleTouchEps = 0.05; // matches PhysX/Godot surface touch margin

    readonly record struct MeshWithBounds(CollisionMesh Mesh, Vec3 Min, Vec3 Max);

    static double RayTriDown(Vec3 o, Vec3 a, Vec3 b, Vec3 c)
    {
        double abx = b.X - a.X, aby = b.Y - a.Y, abz = b.Z - a.Z;
        double acx = c.X - a.X, acy = c.Y - a.Y, acz = c.Z - a.Z;
        double nz = abx * acy - aby * acx;
        if (nz <= 1e-9) return double.NegativeInfinity; // front face only (HitBackFaces = false)
        double nx = aby * acz - abz * acy;
        double ny = abz * acx - abx * acz;
        double t = ((o.X - a.X) * nx + (o.Y - a.Y) * ny + (o.Z - a.Z) * nz) / nz;
        if (t < 0) return double.NegativeInfinity;
        double v2x = o.X - a.X, v2y = o.Y - a.Y;
        double inv = 1.0 / (acx * aby - acy * abx);
        double u = (v2x * aby - v2y * abx) * inv;
        double v = (acx * v2y - acy * v2x) * inv;
        return u >= -1e-5 && v >= -1e-5 && u + v <= 1 + 1e-5 ? o.Z - t : double.NegativeInfinity;
    }

    static Vec3 ClosestPointOnTriangle(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
    {
        var ab = b - a; var ac = c - a; var ap = p - a;
        double d1 = ab.X * ap.X + ab.Y * ap.Y + ab.Z * ap.Z;
        double d2 = ac.X * ap.X + ac.Y * ap.Y + ac.Z * ap.Z;
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        double d3 = ab.X * bp.X + ab.Y * bp.Y + ab.Z * bp.Z;
        double d4 = ac.X * bp.X + ac.Y * bp.Y + ac.Z * bp.Z;
        if (d3 >= 0 && d4 <= d3) return b;
        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        double d5 = ab.X * cp.X + ab.Y * cp.Y + ab.Z * cp.Z;
        double d6 = ac.X * cp.X + ac.Y * cp.Y + ac.Z * cp.Z;
        if (d6 >= 0 && d5 <= d6) return c;
        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        double va = d3 * d6 - d5 * d4;
        if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
        double denom = 1.0 / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }

    static bool CapsuleOverlapsTri(Vec3 p0, Vec3 p1, double r, Vec3 a, Vec3 b, Vec3 c)
    {
        double r2 = r * r;
        Span<double> zs = stackalloc double[6];
        zs[0] = p0.Z;
        zs[1] = p1.Z;
        zs[2] = 0.5 * (p0.Z + p1.Z);
        zs[3] = Math.Clamp(a.Z, p0.Z, p1.Z);
        zs[4] = Math.Clamp(b.Z, p0.Z, p1.Z);
        zs[5] = Math.Clamp(c.Z, p0.Z, p1.Z);
        for (int i = 0; i < 6; i++)
        {
            var pt = new Vec3(p0.X, p0.Y, zs[i]);
            var q = ClosestPointOnTriangle(pt, a, b, c);
            var d = pt - q;
            if (d.X * d.X + d.Y * d.Y + d.Z * d.Z <= r2) return true;
        }
        return false;
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AllSpawnPointsAndPortalsFloorAndOverlapSweep(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var meshCache = new Dictionary<string, List<MeshWithBounds>>(StringComparer.OrdinalIgnoreCase);

        List<MeshWithBounds> MeshesOf(string nifRef)
        {
            if (string.IsNullOrEmpty(nifRef)) return null;
            if (meshCache.TryGetValue(nifRef, out var cached)) return cached;
            var (arch, entry) = assets.Resolve(nifRef);
            if (entry == null) return meshCache[nifRef] = null;
            try
            {
                var nif = NifFile.Load(spec, packs.Read(arch, entry));
                var raw = PhysXCollision.Load(nif);
                if (raw.Count == 0) return meshCache[nifRef] = null;
                var list = new List<MeshWithBounds>(raw.Count);
                foreach (var m in raw)
                {
                    double minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9, minZ = 1e9, maxZ = -1e9;
                    for (int i = 0; i < m.Vertices.Length; i += 3)
                    {
                        double x = m.Vertices[i], y = m.Vertices[i + 1], z = m.Vertices[i + 2];
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                    }
                    list.Add(new MeshWithBounds(m, new Vec3(minX, minY, minZ), new Vec3(maxX, maxY, maxZ)));
                }
                return meshCache[nifRef] = list;
            }
            catch (Exception) { return meshCache[nifRef] = null; }
        }

        var xblocks = packs.List(XBlock.Archive)
            .Where(e => e.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int maps = 0, spawnsTotal = 0, portalsTotal = 0;
        int spawnNoHit = 0, portalNoHit = 0;
        int spawnAbove50 = 0, portalAbove50 = 0;
        int spawnOverlap289 = 0, portalOverlap289 = 0;
        int spawnWaterOnlyOverlap = 0, portalWaterOnlyOverlap = 0;
        bool sawHideoutSpawn = false, sawHideoutPortal = false;

        foreach (var xbPath in xblocks)
        {
            var xbName = Path.GetFileNameWithoutExtension(xbPath);
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, xbName); }
            catch (Exception) { continue; }
            maps++;

            var entries = new List<(bool isSpawn, string name, Vec3 pos)>();
            foreach (var e in map.Entities)
            {
                if (e.ModelName == "SpawnPointPC" || e.ModelName.StartsWith("SpawnPointPC", StringComparison.Ordinal))
                    entries.Add((true, e.Name, e.Position));
                else if (e.HasMixin("Portal") || e.HasMixin("MS2Portal"))
                    entries.Add((false, e.Name, e.Position));
            }
            if (entries.Count == 0) continue;

            // Pre-collect colliding entities in this map once
            var colliders = new List<(FieldEntity e, int grp, bool gen, Vec3 dim, List<MeshWithBounds> meshes)>();
            foreach (var e in map.Entities)
            {
                if (e.Bool("DisableCollision")) continue;
                int grp = (int)e.Number("PropCollisionGroup");
                if (((1u << grp) & DownRayGroups) == 0) continue;
                bool gen = e.Bool("GeneratePhysX");
                if (gen)
                {
                    var d = e.Vector("GeneratePhysXDimension");
                    if (d.X <= 0) d = new Vec3(150, 150, 150);
                    colliders.Add((e, 9, true, d, null));
                }
                else
                {
                    var ms = MeshesOf(e.Get("NifAsset"));
                    if (ms != null) colliders.Add((e, grp, false, default, ms));
                }
            }

            foreach (var (isSpawn, name, pos) in entries)
            {
                if (isSpawn) spawnsTotal++; else portalsTotal++;
                double rx = pos.X, ry = pos.Y, rz = pos.Z + 25.0; // OnAddUser kPos.z += 25
                double bestZ = double.NegativeInfinity;
                var near = new List<(FieldEntity e, int grp, bool gen, Vec3 dim, List<MeshWithBounds> meshes)>();

                foreach (var c in colliders)
                {
                    var ep = c.e.Position;
                    if (c.gen)
                    {
                        if (Math.Abs(ep.X - rx) > c.dim.X * 0.5 + 30 || Math.Abs(ep.Y - ry) > c.dim.Y * 0.5 + 30) continue;
                        near.Add(c);
                        if (Math.Abs(rx - ep.X) <= c.dim.X * 0.5 && Math.Abs(ry - ep.Y) <= c.dim.Y * 0.5)
                        {
                            double top = ep.Z + c.dim.Z;
                            if (top <= rz && top > bestZ) bestZ = top;
                        }
                    }
                    else
                    {
                        if (Math.Abs(ep.X - rx) > 350 || Math.Abs(ep.Y - ry) > 350) continue;
                        near.Add(c);
                        var xf = c.e.Transform;
                        foreach (var mb in c.meshes)
                        {
                            var m = mb.Mesh;
                            for (int i = 0; i < m.Triangles.Length; i += 3)
                            {
                                int i0 = m.Triangles[i] * 3, i1 = m.Triangles[i + 1] * 3, i2 = m.Triangles[i + 2] * 3;
                                var a = xf.Apply(new Vec3(m.Vertices[i0], m.Vertices[i0 + 1], m.Vertices[i0 + 2]));
                                var b = xf.Apply(new Vec3(m.Vertices[i1], m.Vertices[i1 + 1], m.Vertices[i1 + 2]));
                                var cv = xf.Apply(new Vec3(m.Vertices[i2], m.Vertices[i2 + 1], m.Vertices[i2 + 2]));
                                double hz = RayTriDown(new Vec3(rx, ry, rz), a, b, cv);
                                if (hz > bestZ) bestZ = hz;
                            }
                        }
                    }
                }

                if (double.IsNegativeInfinity(bestZ))
                {
                    if (isSpawn) spawnNoHit++; else portalNoHit++;
                    continue;
                }

                double above = pos.Z - bestZ;
                if (above > 50.0)
                {
                    if (isSpawn) spawnAbove50++; else portalAbove50++;
                }

                double pz = bestZ + 25.0; // OnAddUser kHit.z += 25
                var p0 = new Vec3(rx, ry, pz + 25.0);
                var p1 = new Vec3(rx, ry, pz + 80.0);
                double r = CapsuleRadius + CapsuleTouchEps;
                bool ov289 = false, ovWater = false;

                foreach (var c in near)
                {
                    bool hit = false;
                    if (c.gen)
                    {
                        var ep = c.e.Position;
                        double minX = ep.X - c.dim.X * 0.5, maxX = ep.X + c.dim.X * 0.5;
                        double minY = ep.Y - c.dim.Y * 0.5, maxY = ep.Y + c.dim.Y * 0.5;
                        double minZ = ep.Z, maxZ = ep.Z + c.dim.Z;
                        double cx = Math.Clamp(rx, minX, maxX);
                        double cy = Math.Clamp(ry, minY, maxY);
                        double segZ = Math.Clamp(minZ > p1.Z ? p1.Z : maxZ < p0.Z ? p0.Z : Math.Max(p0.Z, minZ), p0.Z, p1.Z);
                        double bz = Math.Clamp(segZ, minZ, maxZ);
                        double dx = rx - cx, dy = ry - cy, dz = segZ - bz;
                        if (dx * dx + dy * dy + dz * dz <= r * r) hit = true;
                    }
                    else
                    {
                        var xf = c.e.Transform;
                        foreach (var mb in c.meshes)
                        {
                            var m = mb.Mesh;
                            for (int i = 0; i < m.Triangles.Length && !hit; i += 3)
                            {
                                int i0 = m.Triangles[i] * 3, i1 = m.Triangles[i + 1] * 3, i2 = m.Triangles[i + 2] * 3;
                                var a = xf.Apply(new Vec3(m.Vertices[i0], m.Vertices[i0 + 1], m.Vertices[i0 + 2]));
                                var b = xf.Apply(new Vec3(m.Vertices[i1], m.Vertices[i1 + 1], m.Vertices[i1 + 2]));
                                var cv = xf.Apply(new Vec3(m.Vertices[i2], m.Vertices[i2 + 1], m.Vertices[i2 + 2]));
                                if (CapsuleOverlapsTri(p0, p1, r, a, b, cv)) hit = true;
                            }
                        }
                    }

                    if (hit)
                    {
                        if (((1u << c.grp) & SpawnOverlapGroups) != 0) ov289 = true;
                        else if (c.grp == 8) ovWater = true;
                    }
                }

                if (ov289 && above > 30.0)
                {
                    if (isSpawn) spawnOverlap289++; else portalOverlap289++;
                }
                if (!ov289 && ovWater)
                {
                    if (isSpawn) spawnWaterOnlyOverlap++; else portalWaterOnlyOverlap++;
                }

                if (xbName.Equals("02000208_IN", StringComparison.OrdinalIgnoreCase))
                {
                    if (isSpawn && name == "SpawnPointPC0")
                    {
                        sawHideoutSpawn = true;
                        Assert.That(pos.Z, Is.EqualTo(1950.0).Within(1.0), "02000208_IN SpawnPointPC0 Z");
                        Assert.That(bestZ, Is.EqualTo(1740.0).Within(1.0), "02000208_IN steel stair floor under SpawnPointPC0");
                        Assert.That(ov289, Is.True, "02000208_IN SpawnPointPC0 snapped capsule touches adjacent stair step");
                    }
                    else if (!isSpawn && name == "01_to_02000166")
                    {
                        sawHideoutPortal = true;
                        Assert.That(pos.Z, Is.EqualTo(1800.0).Within(1.0), "02000208_IN portal 1 Z");
                        Assert.That(bestZ, Is.EqualTo(1800.0).Within(1.0), "02000208_IN portal 1 stands on platform");
                    }
                }
            }
        }

        TestContext.Out.WriteLine(
            $"[{env}] maps={maps} | SpawnPointPC: total={spawnsTotal}, noHit={spawnNoHit}, above>50={spawnAbove50}, above>30&overlap0x289={spawnOverlap289}, waterOnly={spawnWaterOnlyOverlap} | " +
            $"Portals: total={portalsTotal}, noHit={portalNoHit}, above>50={portalAbove50}, above>30&overlap0x289={portalOverlap289}, waterOnly={portalWaterOnlyOverlap}");

        Assert.That(maps, Is.GreaterThan(1000), "swept all maps");
        Assert.That(sawHideoutSpawn, Is.True, "02000208_IN SpawnPointPC0 checked");
        Assert.That(sawHideoutPortal, Is.True, "02000208_IN portal 1 checked");
        Assert.That(spawnOverlap289, Is.GreaterThan(20), "multiple SpawnPointPC entries reject the ground snap and fall");
        Assert.That(portalOverlap289, Is.GreaterThan(20), "multiple Portal entries reject the ground snap and fall");
    }
}
