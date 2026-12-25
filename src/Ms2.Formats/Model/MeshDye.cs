namespace Ms2.Formats.Model;

/// <summary>The dye step of a mesh's material (kept out of the model reader, which the npc bake's version is pinned to).</summary>
public static class MeshDye
{
    /// <summary>The dye control map of a mesh whose material recolours its base map with OverrideColor0..2: custom map 0 (or the one
    /// ColorOverrideMapIndex names) under a material of type 1-3 (MS2StandardMaterial::HandleColorOverride, ms2standardmaterial.cpp:85-110,
    /// called for those types alone, :673-674). Null: no dye.</summary>
    public static string DyeMap(this ModelMesh m) => ModelData.StandardMaterialType(m.ActiveMaterial) is >= 1 and <= 3
        ? m.Textures.GetValueOrDefault("shader" + m.ExtraInts.GetValueOrDefault("ColorOverrideMapIndex", 0)) : null;
}
