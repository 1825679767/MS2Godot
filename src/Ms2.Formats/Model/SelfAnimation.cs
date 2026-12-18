namespace Ms2.Formats.Model;

/// <summary>Whether a model animates itself: the test a field prop's model passes to be drawn as its own node.</summary>
public static class SelfAnimation
{
    /// <summary>
    /// Whether a transform channel of <paramref name="anim"/> moves a bone or a rigid mesh of <paramref name="md"/>: a field
    /// prop whose model animates itself this way is drawn as its own node (FieldProps), not as a static instance.
    /// </summary>
    public static bool MovesModel(KfAnimation anim, ModelData md) =>
        anim != null && md != null && anim.Channels.Keys.Any(n => md.BoneIndex(n) >= 0 || md.Meshes.Any(m => !m.Skinned && m.Name == n));
}
