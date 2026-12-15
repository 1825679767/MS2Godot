using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.World;

/// <summary>
/// The ugc banners' pictures in the field (CUgcManager::FUN_141888770, ugcmanager_4.cpp:2409-2436): the picture a banner shows
/// (<see cref="UgcBannerPictures"/>: a registered banner's downloaded look, a rolling image, the default blind picture or the
/// object's own decal) set as decal map 0 of the banner's Index00MeshName mesh. The mesh is a draw of its own
/// (FieldBuilder.BannerDecals); a picture's material is the decal copy of the field mesh's
/// (<see cref="CubeLookDraw.Apply(MultiMeshInstance3D, Texture2D)"/>), made once per picture change, never per frame. The
/// object's own decal (CacheBannerObjectTextures, :2594-2634, kept to put back) is the field mesh's own material: no override.
/// A downloaded file not in the texture cache yet is decoded on a worker first (ProfileImageService.Warm); one that does not
/// decode is reported back (<see cref="UgcBannerPictures.DecodeFailed"/>).
/// </summary>
public sealed class FieldBannerPictures
{
    readonly Dictionary<int, MultiMeshInstance3D> decals = new();
    UgcBannerPictures pictures;

    /// <summary>The banners whose picture is drawn now (a material set on their picture mesh).</summary>
    public int Drawn { get; private set; }

    /// <summary>The banners this field can draw a picture on, by banner id (UccID).</summary>
    public int Count => decals.Count;

    public FieldBannerPictures(IReadOnlyDictionary<FieldEntity, MultiMeshInstance3D> banners)
    {
        foreach (var (e, node) in banners)
        {
            int id = (int)e.Number(UgcBannerObject.BannerIdProperty, 0);
            if (id != 0) decals[id] = node;
        }
    }

    /// <summary>Whether the field has a picture mesh for a banner id.</summary>
    public bool Has(int bannerId) => decals.ContainsKey(bannerId);

    /// <summary>Whether a picture is set on the banner's picture mesh now (not the object's own decal).</summary>
    public bool IsDrawn(int bannerId) =>
        decals.TryGetValue(bannerId, out var node) && GodotObject.IsInstanceValid(node) && node.MaterialOverride != null;

    /// <summary>Draws the pictures the banners show already, then each change.</summary>
    public void Bind(UgcBannerPictures source)
    {
        if (ReferenceEquals(source, pictures)) return;
        Detach();
        if (source == null || decals.Count == 0) return;
        pictures = source;
        pictures.PictureChanged += Show;
        foreach (var (id, picture) in pictures.AllShown) Show(id, picture);
    }

    public void Detach()
    {
        if (pictures != null) pictures.PictureChanged -= Show;
        pictures = null;
    }

    void Show(int bannerId, UgcBannerPictures.Picture picture)
    {
        if (!decals.TryGetValue(bannerId, out var node) || !GodotObject.IsInstanceValid(node)) return;
        switch (picture.Source)
        {
            case UgcBannerPictures.Source.Own:
                Put(node, null);
                return;
            case UgcBannerPictures.Source.Default:
                Put(node, DefaultPicture);
                return;
        }
        string dir = Net.ProfileImageService.FieldBannerFolder(picture.Kind);
        if (dir == null) return;
        if (Net.ProfileImageService.TryCached(dir, picture.Name, out var tex)) { Put(node, tex); return; }
        var source = pictures;
        Net.ProfileImageService.Warm(dir, picture.Name, ok =>
        {
            // the field or the banner's picture changed while the file decoded: the newer picture is drawn already
            if (!ReferenceEquals(source, pictures) || source.Shown(bannerId) != picture) return;
            if (!ok) { source.DecodeFailed(bannerId, picture); return; }
            if (Net.ProfileImageService.TryCached(dir, picture.Name, out var t)) Put(node, t);
        });
    }

    void Put(MultiMeshInstance3D node, Texture2D tex)
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        if (tex == null)
        {
            if (node.MaterialOverride != null) { node.MaterialOverride = null; Drawn--; }
            return;
        }
        bool had = node.MaterialOverride != null;
        if (CubeLookDraw.Apply(node, tex)) { if (!had) Drawn++; }
    }

    static Texture2D defaultPicture;
    static bool defaultRead;

    /// <summary>CUgcManager's default texture (m_spDefaultTexture): the commonresource DEFAULT_BLIND_BANNER_PATH picture from
    /// the image pack, read once per run; null when the data has none.</summary>
    public static Texture2D DefaultPicture
    {
        get
        {
            if (defaultRead) return defaultPicture;
            defaultRead = true;
            try
            {
                string path = Net.ProfileImageService.BannerBlindDefaultPath;
                if (path.Length == 0) return null;
                var (archive, entry) = UgcBannerPictures.DefaultPictureEntry(path);
                var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
                if (!packs.Exists(archive, entry)) return null;
                using var img = new Image();
                if (img.LoadPngFromBuffer(packs.Read(archive, entry)) == Error.Ok && !img.IsEmpty())
                    defaultPicture = ImageTexture.CreateFromImage(img);
            }
            catch (Exception e) { GD.PushWarning($"field banners: no default picture ({e.Message})"); }
            return defaultPicture;
        }
    }
}
