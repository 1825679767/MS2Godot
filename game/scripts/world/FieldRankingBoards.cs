using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The ranking boards' pictures in the field (CInteractDisplayImage, FUN_1414017b0 @0x1414017b0): when the board's rank row
/// comes in (<see cref="InteractDisplayRanking"/>), the picture at its path, a guild's mark or a character's profile picture,
/// is loaded (CUgcManager::LoadUgcTexture) only when the file is there (_waccess; here decoded on a worker when it is not
/// cached yet, <see cref="RankingBoardPictures{T}"/>), and CUgcManager::FUN_141888770
/// (ugcmanager_4.cpp:2409-2436) sets it as decal map 0 of the board's Index00MeshName mesh. A default picture is no downloaded
/// file, so the mesh keeps its own decal; a download's end draws it then (<see cref="InteractDisplayRanking.PictureArrived"/>).
/// The board's picture mesh is a draw of its own (FieldBuilder.RankingBoardDecals); its material is the decal copy of the
/// field mesh's (<see cref="CubeLookDraw.Apply(MultiMeshInstance3D, Texture2D)"/>), made once per picture, never per frame.
/// </summary>
public sealed class FieldRankingBoards
{
    readonly IReadOnlyDictionary<FieldEntity, MultiMeshInstance3D> decals;
    InteractDisplayRanking ranking;

    /// <summary>The boards whose picture is drawn now.</summary>
    public int Drawn { get; private set; }

    public FieldRankingBoards(IReadOnlyDictionary<FieldEntity, MultiMeshInstance3D> decals) => this.decals = decals;

    /// <summary>The boards this field draws.</summary>
    public int Count => decals.Count;

    /// <summary>Draws the pictures the boards have already, then each one that comes.</summary>
    public void Bind(InteractDisplayRanking fill, IReadOnlyList<LiveInteractObject> objects)
    {
        if (fill == null || decals.Count == 0) return;
        ranking = fill;
        ranking.PictureChanged += Show;
        pictures.Clear();
        if (objects == null) return;
        for (int i = 0; i < objects.Count; i++)
            if (objects[i].Display is { Picture.Length: > 0 } d) Show(objects[i], d.Picture);
    }

    public void Detach()
    {
        if (ranking != null) ranking.PictureChanged -= Show;
        ranking = null;
        pictures.Clear();
    }

    void Show(LiveInteractObject o, string path)
    {
        if (o?.Entity == null || !decals.TryGetValue(o.Entity, out var node) || !GodotObject.IsInstanceValid(node)) return;
        // _waccess fails, or the file is decoding off the main thread: the mesh keeps its own decal until it is cached
        if (pictures.Picture(path, () => { if (ranking != null && o.Display?.Picture == path) Show(o, path); }) is not { } tex) return;
        if (node.MaterialOverride == null) Drawn++;
        CubeLookDraw.Apply(node, tex);
    }

    /// <summary>The picture at a board's path: a profile picture's or a guild mark's file, from the texture cache; a file only on
    /// disk is decoded on a worker first (ProfileImageService.Warm).</summary>
    readonly RankingBoardPictures<Texture2D> pictures = new()
    {
        Cached = (mark, file) => Net.ProfileImageService.TryCached(Dir(mark), file, out var t) ? t : null,
        Warm = (mark, file, done) => Net.ProfileImageService.Warm(Dir(mark), file, done),
    };

    static string Dir(bool mark) => mark ? Net.ProfileImageService.GuildDir : Net.ProfileImageService.Dir;
}
