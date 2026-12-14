using System;
using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The sight range's war fog (CWarFogEffect, warfogeffect.cpp, 0x38 bytes), in client coordinates: a flat ring of 64 columns
/// round the viewer point, clear inside range - 50, fading to the property's alpha at range + 50 and staying dark out to
/// range + 2000. WorldService::FUN_141bd6810 (worldservice_1.cpp:7814-7816) makes it on the first world update with the
/// property 6 and the own pc, runs <see cref="Update"/> with the viewer point (<see cref="FieldSightBand.Viewer"/>) and shows it
/// only while the own pc is less than 1500 above its ground point; it drops it with the property (:7787-7790). The mesh node
/// that draws it reads <see cref="Positions"/>, <see cref="Alphas"/> and <see cref="Triangles"/>. Allocation free after the
/// constructor: it runs per frame.
/// </summary>
public sealed class WarFogRing
{
    /// <summary>The ring's columns (0x40) and the vertices per column: inner, outer and far (warfogeffect.cpp:146-158).</summary>
    public const int Columns = 0x40, VertexCount = Columns * 3;
    /// <summary>CMesh::SetQuad writes two triangles per quad, two quads per gap between columns (:159-164).</summary>
    public const int TriangleCount = (Columns - 1) * 4;
    /// <summary>The fade's half width, the far edge past the range and the viewer's lift (:87, :105-108, :146-152).</summary>
    public const float Edge = 50f, Far = 2000f, Lift = 75f;
    /// <summary>The refit's minimum gap in ms (GetTickCountMs2() &gt; m_nTick + 10, :90).</summary>
    public const uint RefitGap = 10;
    /// <summary>The ray's collision mask (ray.m_mask = 0x201, :100).</summary>
    public const uint RayMask = 0x201;

    /// <summary>
    /// A ray from <paramref name="origin"/> along <paramref name="dir"/> for <paramref name="distance"/>, client coordinates;
    /// true with the nearest hit point (CPhysXHelper::CastRay, :103).
    /// </summary>
    public delegate bool RayCast(Vector3 origin, Vector3 dir, float distance, out Vector3 hit);

    /// <summary>Each vertex's position relative to the ring's center (CMesh::SetPosition).</summary>
    public readonly Vector3[] Positions = new Vector3[VertexCount];
    /// <summary>Each vertex's alpha; the color is black (CMesh::SetColor, :153-155).</summary>
    public readonly float[] Alphas = new float[VertexCount];

    /// <summary>The triangles, three vertex indices each: SetQuad(i*4, i*3, i*3+1, i*3+4, i*3+3) and
    /// SetQuad(i*4+2, i*3+1, i*3+2, i*3+5, i*3+4) (:159-164), each quad (a, b, c, d) as (a, b, d) and (b, c, d) (CMesh::SetQuad).
    /// Counter-clockwise seen from above (+z).</summary>
    public static readonly ushort[] Triangles = BuildTriangles();

    /// <summary>The constructor's state (:31-40): m_fRadius -1, m_bFlag24 true, m_fAlpha 0.45, m_bFlag2c false, m_fZ 0, m_nTick 0.</summary>
    public float Radius { get; private set; } = -1f;
    /// <summary>The property's flag b28 (m_bFlag24); kept for the rebuild test only.</summary>
    public bool Flag24 { get; private set; } = true;
    public float Alpha { get; private set; } = 0.45f;
    /// <summary>The property's flag b2a (m_bFlag2c): the ring is refit to the walls by rays and keeps the depth test; without
    /// it the ring stays round and draws over everything (a NiZBufferProperty with the test and write off, :169-174).</summary>
    public bool Fitted { get; private set; }
    /// <summary>The smoothed center height (m_fZ).</summary>
    public float Z { get; private set; }
    /// <summary>The last build's or refit's tick (m_nTick).</summary>
    public uint Tick { get; private set; }
    /// <summary>Whether the mesh exists (m_spMesh != NULL).</summary>
    public bool Built { get; private set; }
    /// <summary>The ring's translation after the last <see cref="Update"/> (SetTranslate(center), :116).</summary>
    public Vector3 Center { get; private set; }

    /// <summary>NeedsRebuild @0x141b739e0 (:119-132).</summary>
    public bool NeedsRebuild(float range, bool flag24, float alpha, bool fitted)
    {
        if (!Built) return true;
        if (range != Radius) return true;
        if (Fitted != fitted) return true;
        if (MathF.Abs(Alpha - alpha) > 0.001f) return true;
        if (Flag24 != flag24) return true;
        return false;
    }

    /// <summary>BuildMesh @0x141b73ab0 (:136-192): the round ring at the new range and alpha; it ends with
    /// m_nTick = GetTickCountMs2() (:191), so a fitted ring is first refit more than 10 ms after its build. m_fZ stays.</summary>
    public void Build(float range, bool flag24, float alpha, bool fitted, uint now)
    {
        Radius = range;
        Fitted = fitted;
        Alpha = alpha;
        Flag24 = flag24;
        for (int i = 0; i < Columns; ++i)
        {
            float angle = ((float)i / 63f) * 3.1415927f * 2f;
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            Positions[i * 3] = new Vector3(c * (Radius - Edge), s * (Radius - Edge), 0f);
            Positions[i * 3 + 1] = new Vector3(c * (Radius + Edge), s * (Radius + Edge), 0f);
            Positions[i * 3 + 2] = new Vector3(c * (Radius + Far), s * (Radius + Far), 0f);
            Alphas[i * 3] = 0f;
            Alphas[i * 3 + 1] = Alpha;
            Alphas[i * 3 + 2] = Alpha;
        }
        Built = true;
        Tick = now;
    }

    /// <summary>
    /// FUN_141b73530 @0x141b73530 (:78-117) with the property's range, flags and alpha (AlphaPercent * 0.01). Returns 2 when
    /// the mesh was (re)built, 1 when the inner and outer vertices were refit, 0 when only the translation moved.
    /// </summary>
    public int Update(float range, bool flag24, float alpha, bool fitted, Vector3 viewer, uint now, RayCast ray)
    {
        int changed = 0;
        if (NeedsRebuild(range, flag24, alpha, fitted))
        {
            Build(range, flag24, alpha, fitted, now);
            changed = 2;
        }
        var center = viewer;
        center.Z += Lift;
        center.Z = (center.Z + Z) * 0.5f;
        Z = center.Z;
        if (now > unchecked(Tick + RefitGap) && Fitted)
        {
            for (int i = 0; i < Columns; ++i)
            {
                float angle = ((float)i / 63f) * 3.1415927f * 2f;
                var dir = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0f);
                if (ray != null && ray(center, dir, Radius - Edge, out var hit))
                {
                    var point = hit + dir * Edge;
                    Positions[i * 3] = point - center;
                    Positions[i * 3 + 1] = point - center;
                }
                else
                {
                    Positions[i * 3] = (Radius - Edge) * dir;
                    Positions[i * 3 + 1] = (Radius + Edge) * dir;
                }
            }
            Tick = now;
            if (changed == 0) changed = 1;
        }
        Center = center;
        return changed;
    }

    static ushort[] BuildTriangles()
    {
        var t = new ushort[TriangleCount * 3];
        for (int i = 0; i < Columns - 1; ++i)
        {
            Quad(t, i * 4, i * 3, i * 3 + 1, i * 3 + 4, i * 3 + 3);
            Quad(t, i * 4 + 2, i * 3 + 1, i * 3 + 2, i * 3 + 5, i * 3 + 4);
        }
        return t;
    }

    /// <summary>CMesh::SetQuad: the triangles (a, b, d) and (b, c, d) at the triangle index <paramref name="tri"/>.</summary>
    static void Quad(ushort[] t, int tri, int a, int b, int c, int d)
    {
        int o = tri * 3;
        t[o] = (ushort)a; t[o + 1] = (ushort)b; t[o + 2] = (ushort)d;
        t[o + 3] = (ushort)b; t[o + 4] = (ushort)c; t[o + 5] = (ushort)d;
    }
}
