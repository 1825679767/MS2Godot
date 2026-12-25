using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Nif;

namespace Ms2.Formats.Model;

/// <summary>
/// Non-capAttach cap transform math from CEquipment::FUN_1411ef2e0 (@0x1411ef2e0, equipment.cpp:2450-2482) and
/// CEquipment::FUN_1411e5c10 (@0x1411e5c10, equipment.cpp:2824-2836):
/// for a cap whose customize does not set capAttach, the first model's roots multiply their local transform on the
/// right by kDelta (rotate = FromEulerAnglesXYZ(rotDeg), translate = pos, scale = 1) using CCapExtraData m_kCapPos[0]
/// (Appearance[6..8]) and m_kCapRot[0] (Appearance[9..11]), every cap model applies the hair's capscale (vfunc_22), and
/// each root's "Editable Mesh" morph weight takes m_f58 (Appearance[12]).
/// </summary>
public static class CapPlacementMath
{
    public const string MorphMeshName = "Editable Mesh";

    /// <summary>
    /// How a cap sits on the hair, from its model's customize: 0 its own free place (FUN_1411ef2e0), 1 the hair's cap transform and
    /// then the ray fit to the hair, any other value the hair's cap transform alone. The Korean data has the switch customize@capAttach
    /// (ItemModelHead::IsCapAttach: 0 or 1); the global data the number customize/CP@attach, and the global client's
    /// CEquipment::FUN_1411e5c10 (0x140987960) takes the free place for 0 only and the ray for 1 only.
    /// </summary>
    public static int AttachMode(XElement customize)
    {
        if ((string)customize?.Attribute("capAttach") == "1") return 1;
        return int.TryParse((string)customize?.Element("CP")?.Attribute("attach"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode) ? mode : 0;
    }

    /// <summary>The <see cref="AttachMode"/> whose caps the ray fits to the hair.</summary>
    public const int AttachByRay = 1;

    /// <summary>
    /// Computes the Gamebryo local delta transform kDelta of CEquipment::FUN_1411ef2e0 (equipment.cpp:2466-2478) from a
    /// cap item's Appearance floats (indices 6..8 = position, 9..11 = rotation in degrees) relative to previous
    /// (oldPos, oldRot). Returns identity when appearance has fewer than 12 floats.
    /// </summary>
    public static Xform LocalDelta(float[] appearance, Vec3 oldPos = default, Vec3 oldRotDeg = default)
    {
        if (appearance == null || appearance.Length < 12) return Xform.Identity;
        var pos = new Vec3(appearance[6], appearance[7], appearance[8]);
        var rotDeg = new Vec3(appearance[9], appearance[10], appearance[11]);
        var newMat = DummyWorld.EulerXyz(rotDeg.X, rotDeg.Y, rotDeg.Z);
        var oldMat = DummyWorld.EulerXyz(oldRotDeg.X, oldRotDeg.Y, oldRotDeg.Z);
        // Orthogonal inverse is transpose; kDelta.m_Rotate = kOld.Inverse() * kNew, kDelta.m_Translate = -kOldPos + kPos.
        var oldT = new[] { oldMat[0], oldMat[3], oldMat[6], oldMat[1], oldMat[4], oldMat[7], oldMat[2], oldMat[5], oldMat[8] };
        var deltaRot = new double[9];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                deltaRot[i * 3 + j] = oldT[i * 3] * newMat[j] + oldT[i * 3 + 1] * newMat[3 + j] + oldT[i * 3 + 2] * newMat[6 + j];
        var deltaPos = new Vec3(pos.X - oldPos.X, pos.Y - oldPos.Y, pos.Z - oldPos.Z);
        return new Xform(deltaPos, deltaRot, 1.0);
    }

    /// <summary>CCapExtraData m_f58 (Appearance[12], itemextradata.cpp:794, equipment.cpp:2833): "Editable Mesh" morph weight.</summary>
    public static float MorphWeight(float[] appearance) =>
        appearance != null && appearance.Length >= 13 ? appearance[12] : 0f;

    /// <summary>
    /// The positions of a cap's "Editable Mesh" after SetMorphWeight(spRoot, "Editable Mesh", <paramref name="weight"/>)
    /// (unit_1411673f0_equipmodelpartscenehelpers.cpp:135-156): UpdateValue gives every interpolator index the weight
    /// (NiMorphWeightsController.cpp:192-250, target 0 kept at 1 with relative targets), so the mesh is target 0 plus each
    /// target times the weight, a weight under 0.001 skipped (NiMorphingKernel.cpp:30-40). The write is what is drawn: the
    /// controller's next Update returns early while its scaled time stays the same (NiTimeController::DontDoUpdate,
    /// NiTimeController.inl:152-168), and every such morph in the data is CLAMP on app time, whose first update already
    /// holds the stop time (ComputeScaledTime, NiTimeController.cpp:97-230; CapMorphSweepTests).
    /// </summary>
    public static float[] MorphedPositions(MorphAnim morph, float weight)
    {
        var pos = (float[])morph.Base.Clone();
        if (MathF.Abs(weight) < 0.001f) return pos;
        foreach (var d in morph.Deltas)
            for (int q = 0; q < pos.Length; q++) pos[q] += weight * d[q];
        return pos;
    }

    /// <summary>Applies kDelta on the right (spRoot->GetLocalTransform() * kDelta, equipment.cpp:2478) and multiplies
    /// scale by hairCapScale (vfunc_22, equipment.cpp:2827).</summary>
    public static Xform ApplyToRoot(Xform rootLocal, Xform delta, float hairCapScale)
    {
        var combined = rootLocal.Compose(delta);
        return new Xform(combined.T, combined.R, combined.S * hairCapScale);
    }
}
