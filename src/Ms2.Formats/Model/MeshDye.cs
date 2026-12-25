namespace Ms2.Formats.Model;

/// <summary>What the character materials add to a mesh: their light and the dye step (kept out of the model reader, which the npc bake's version is pinned to).</summary>
public static class MeshDye
{
    /// <summary>Whether the client lights the mesh with the character light: the material it draws with is of type 1-3
    /// (character, skin, hair), wherever the mesh stands. An npc, a player and a model placed in a field go through the same
    /// choice (MS2StandardMaterial::Init @0x142754010 sets m_bCharacterLighting by the type, ms2standardmaterial.cpp:1816-1852;
    /// HandleMS2Light picks the light node by the type, :852-875).</summary>
    public static bool TakesCharacterLight(this ModelMesh m) => ModelData.StandardMaterialType(m.ActiveMaterial) is >= 1 and <= 3;

    /// <summary>The dye control map of a mesh whose material recolours its base map with OverrideColor0..2: custom map 0 (or the one
    /// ColorOverrideMapIndex names) under a material of type 1-3 (MS2StandardMaterial::HandleColorOverride, ms2standardmaterial.cpp:85-110,
    /// called for those types alone, :673-674). Null: no dye.</summary>
    public static string DyeMap(this ModelMesh m) => m.TakesCharacterLight()
        ? m.Textures.GetValueOrDefault("shader" + m.ExtraInts.GetValueOrDefault("ColorOverrideMapIndex", 0)) : null;
}
