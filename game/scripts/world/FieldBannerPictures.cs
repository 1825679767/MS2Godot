using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.World;

/// <summary>
/// The ugc banners' pictures in the field (CUgcManager::FUN_141888770, ugcmanager_4.cpp:2409-2436): the picture a banner shows
/// (<see cref="UgcBannerPictures"/>: a registered banner's downloaded look, a rolling image, the default blind picture or the
/// object's own decal) set as decal map 0 of the banner's Index00MeshName mesh. On a static banner the mesh is a draw of its
/// own (FieldBuilder.BannerDecals), whose override takes the decal copy of the field mesh's material
/// (<see cref="CubeLookDraw.Apply(MultiMeshInstance3D, Texture2D)"/>); on an animated one (co_fi_funct_board_e01/e02, drawn
/// as a prop, FieldBuilder.DrawnElsewhere) it is that mesh of the prop (<see cref="UseProps"/>), whose surface override takes
/// the copy (its material override is world/FieldFade's). Made once per picture change, never per frame. The object's own
/// decal (CacheBannerObjectTextures, :2594-2634, kept to put back) is the field mesh's own material: no override.
/// A downloaded file not in the texture cache yet is decoded on a worker first (ProfileImageService.Warm), once for all the
/// banners showing it; one that does not decode is reported back (<see cref="UgcBannerPictures.DecodeFailed"/>).
/// </summary>
public sealed class FieldBannerPictures
{
    readonly Dictionary<int, GeometryInstance3D> decals = new();
    readonly HashSet<int> drawn = new();
    /// <summary>The files decoding now, each with the banners waiting for it.</summary>
    readonly Dictionary<(string Dir, string Name), HashSet<int>> waiting = new();
    /// <summary>The banners showing a picked file (<see cref="ShowFile"/>): a picture still decoding does not draw over it.</summary>
    readonly HashSet<int> previewed = new();
    /// <summary>Bumped by <see cref="Detach"/>: a decode asked before it is not drawn.</summary>
    int generation;
    UgcBannerPictures pictures;

    /// <summary>The banners whose picture is drawn now (a material set on their picture mesh).</summary>
    public int Drawn => drawn.Count;

    /// <summary>The banners this field can draw a picture on, by banner id (UccID).</summary>
    public int Count => decals.Count;

    /// <summary>The banner ids this field can draw a picture on.</summary>
    public IEnumerable<int> Ids => decals.Keys;

    public FieldBannerPictures(IReadOnlyDictionary<FieldEntity, MultiMeshInstance3D> banners)
    {
        foreach (var (e, node) in banners)
        {
            int id = (int)e.Number(UgcBannerObject.BannerIdProperty, 0);
            if (id != 0) decals[id] = node;
        }
    }

    /// <summary>The banners drawn as animated props (<paramref name="elsewhere"/>, built by <paramref name="props"/>): the
    /// prop's mesh named by the banner's Index00MeshName takes the picture. Called once the props are built, before
    /// <see cref="Bind"/>; returns how many banners it added.</summary>
    public int UseProps(FieldProps props, IReadOnlyList<FieldEntity> elsewhere)
    {
        int added = 0;
        if (props == null || elsewhere == null) return 0;
        foreach (var e in elsewhere)
        {
            if (!FieldBuilder.IsUgcBanner(e)) continue;
            int id = (int)e.Number(UgcBannerObject.BannerIdProperty, 0);
            string mesh = e.Get(InteractDisplayRanking.DecalMeshProperty);
            if (id == 0 || string.IsNullOrEmpty(mesh) || decals.ContainsKey(id)) continue;
            foreach (var pm in props.MeshesOf(e))
            {
                if (!string.Equals(pm.Mesh.FileName, mesh, StringComparison.Ordinal) || !GodotObject.IsInstanceValid(pm.Node)) continue;
                decals[id] = pm.Node;
                added++;
                break;
            }
        }
        return added;
    }

    /// <summary>Whether the field has a picture mesh for a banner id.</summary>
    public bool Has(int bannerId) => decals.ContainsKey(bannerId);

    /// <summary>Whether a picture is set on the banner's picture mesh now (not the object's own decal).</summary>
    public bool IsDrawn(int bannerId) =>
        drawn.Contains(bannerId) && decals.TryGetValue(bannerId, out var node) && GodotObject.IsInstanceValid(node);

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
        generation++;
        waiting.Clear();
    }

    void Show(int bannerId, UgcBannerPictures.Picture picture)
    {
        if (!decals.ContainsKey(bannerId)) return;
        switch (picture.Source)
        {
            case UgcBannerPictures.Source.Own:
                Put(bannerId, null);
                return;
            case UgcBannerPictures.Source.Default:
                Put(bannerId, DefaultPicture);
                return;
        }
        string dir = Net.ProfileImageService.FieldBannerFolder(picture.Kind);
        if (dir == null) return;
        if (Net.ProfileImageService.TryCached(dir, picture.Name, out var tex)) { Put(bannerId, tex); return; }
        var file = (dir, picture.Name);
        if (waiting.TryGetValue(file, out var ids)) { ids.Add(bannerId); return; }
        waiting[file] = new HashSet<int> { bannerId };
        var source = pictures;
        int gen = generation;
        Net.ProfileImageService.Warm(dir, picture.Name, ok =>
        {
            // the field went (or was bound again) while the file decoded: nothing waits for it here
            if (gen != generation || !waiting.Remove(file, out var waiters)) return;
            bool cached = ok && Net.ProfileImageService.TryCached(dir, picture.Name, out tex);
            foreach (int id in waiters)
            {
                // the banner's picture changed while the file decoded: the newer picture is drawn already
                if (source.Shown(id) != picture) continue;
                if (!ok) source.DecodeFailed(id, picture);
                else if (cached && !previewed.Contains(id)) Put(id, tex);
            }
        });
    }

    /// <summary>CUgcViewerBanner::vfunc_3 (@0x1418a0580, ugcviewerequip.cpp:574-591): the picked file drawn on the banner while its
    /// upload window is open. A file that does not load leaves the banner's picture and gives false; a banner without a picture
    /// mesh gives true all the same (FUN_141888770, ugcmanager_4.cpp:2409).</summary>
    public bool ShowFile(int bannerId, string path)
    {
        if (Net.UgcFileService.TextureOfPath(path) is not { } tex) return false;
        previewed.Add(bannerId);
        Put(bannerId, tex);
        return true;
    }

    /// <summary>CUgcViewerBanner::vfunc_4 (@0x1418a0800, :594-620): the banner's own picture again.</summary>
    public void Restore(int bannerId)
    {
        previewed.Remove(bannerId);
        if (pictures == null) Put(bannerId, null);
        else Show(bannerId, pictures.Shown(bannerId));
    }

    void Put(int bannerId, Texture2D tex)
    {
        if (!decals.TryGetValue(bannerId, out var node) || !GodotObject.IsInstanceValid(node)) return;
        if (tex == null)
        {
            if (!drawn.Remove(bannerId)) return;
            if (node is MultiMeshInstance3D mm) mm.MaterialOverride = null;
            else if (node is MeshInstance3D mi) mi.SetSurfaceOverrideMaterial(0, null);
            return;
        }
        bool set = node switch
        {
            MultiMeshInstance3D mm => CubeLookDraw.Apply(mm, tex),
            MeshInstance3D mi => SetOnProp(mi, tex),
            _ => false,
        };
        if (set) drawn.Add(bannerId);
    }

    /// <summary>The picture on a prop's mesh: the decal copy of its field_lit material as surface override 0.</summary>
    static bool SetOnProp(MeshInstance3D node, Texture2D tex)
    {
        if (node.Mesh == null || node.Mesh.GetSurfaceCount() == 0 || CubeLookDraw.Decal(node.Mesh.SurfaceGetMaterial(0), tex, character: false) is not { } m)
            return false;
        node.SetSurfaceOverrideMaterial(0, m);
        return true;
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
