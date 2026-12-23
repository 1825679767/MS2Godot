using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The ugc banners' pictures on the meshes the field draws (CUgcManager::FUN_141888770, ugcmanager_4.cpp:2409-2436: decal
/// map 0 of the banner's Index00MeshName mesh), over the whole banner table (MS2_CHECK_FIELD picks one field):
/// <list type="number">
/// <item>Every placed banner (an MS2UccProp entity whose UccID is a row of the field) has a picture mesh, the static ones
/// on their own draw (FieldBuilder.BannerDecals) and the animated ones (co_fi_funct_board_e01/e02, drawn as props,
/// FieldBuilder.DrawnElsewhere) on the prop's mesh of that name (the field's wiring, Field.cs: FieldBannerPictures.UseProps
/// once the props are built).</item>
/// <item>The default blind picture shown on each (UgcBannerPictures.Remove with a default) is the decal texture of the
/// material that mesh draws with; the object's own decal back (no default) takes that material off again.</item>
/// <item>One rolling image on two banners of a field (2000076, or the check field) is decoded once for both and drawn on
/// both; a decode still running when the field's pictures are released (ProfileImageService.ReleaseFieldBanners) is not
/// cached.</item>
/// <item>A picked file of the upload window (FieldBannerPictures.ShowFile, CUgcViewerBanner::vfunc_3 @0x1418a0580): a picture
/// is drawn and answered with true; a cut-off picture, a text and a missing file answer false and leave the banner as it was;
/// a rolling image that ends decoding meanwhile does not draw over it; Restore brings the banner's own picture back.</item>
/// </list>
/// </summary>
public partial class BannerPictureDrawCheck : Node
{
    static readonly int OnlyField = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD"), out int f) ? f : 0;
    const int DecodeField = 2000076;
    const string RollingName = "banner_draw_check.png";

    readonly List<string> fails = new();
    FieldBannerTable table;
    // the decode part's field, kept while its decodes run
    FieldBannerPictures decodePics;
    UgcBannerPictures decodeSource;
    int decodeFieldId;
    readonly List<int> decodeIds = new();
    int step, frames;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (decodePics == null) Done();
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        table = new FieldBannerTable(packs);
        ProfileImageService.Attach(this);
        if (FieldBannerPictures.DefaultPicture == null) fails.Add("no default blind picture in the data");
        var fields = OnlyField != 0 ? new List<int> { OnlyField } : table.All.Select(b => b.Field).Distinct().OrderBy(x => x).ToList();
        int placed = 0, animated = 0, hiddenAnimated = 0, drawn = 0, own = 0;
        foreach (int field in fields)
        {
            var fd = FieldData.FindById(packs, field);
            if (fd?.XBlock == null) continue;
            var rows = table.GetBannersOfField(field).Select(b => b.Id).ToHashSet();
            var map = FieldMap.Load(packs, flats, fd.XBlock);
            var props = new FieldProps(builder) { Clock = () => 0 };
            var fb = new FieldBuilder(packs, assets, builder) { DrawsInstance = props.TakesModel };
            foreach (var _ in fb.BuildSteps(map)) { }
            // the field's wiring (Field.cs): the static banners' draws, the props built, then the animated banners' meshes
            var pics = new FieldBannerPictures(fb.BannerDecals);
            props.Entities.AddRange(fb.DrawnElsewhere);
            var propRoot = props.Build();
            var use = typeof(FieldBannerPictures).GetMethod("UseProps");
            if (use != null) use.Invoke(pics, new object[] { props, fb.DrawnElsewhere });
            else if (fails.Count < 60) fails.Add($"{fd.XBlock}: FieldBannerPictures has no UseProps: an animated banner gets no picture");
            var elsewhere = fb.DrawnElsewhere.ToHashSet();
            var banners = new List<(int Id, FieldEntity E, bool Animated)>();
            foreach (var e in map.Entities)
            {
                if (!FieldBuilder.IsUgcBanner(e)) continue;
                int id = (int)e.Number(UgcBannerObject.BannerIdProperty, 0);
                if (!rows.Contains(id)) continue;
                placed++;
                bool anim = elsewhere.Contains(e);
                if (anim) animated++;
                else if (!fb.BannerDecals.ContainsKey(e) && !e.Bool("IsVisible", true))
                {
                    // FieldBuilder builds a banner whatever its load IsVisible (an animated one too, hidden by FieldBannerDraws.UseProps)
                    hiddenAnimated++;
                    if (fails.Count < 60) fails.Add($"{fd.XBlock} banner {id} ({e.ModelName}) loaded hidden, not built");
                    continue;
                }
                banners.Add((id, e, anim));
                if (!pics.Has(id) && fails.Count < 60) fails.Add($"{fd.XBlock} banner {id} ({e.ModelName}, {(anim ? "animated" : "static")}): no picture mesh");
            }
            var src = new UgcBannerPictures(table) { HasEntity = pics.Has, HasDefault = () => true, FieldId = () => field };
            pics.Bind(src);
            foreach (var (id, _, _) in banners) src.Remove(id);
            foreach (var (id, e, anim) in banners)
            {
                var tex = DecalOf(fb, props, e, anim);
                if (pics.IsDrawn(id) && tex == FieldBannerPictures.DefaultPicture && tex != null) drawn++;
                else if (fails.Count < 60) fails.Add($"{fd.XBlock} banner {id} ({e.ModelName}, {(anim ? "animated" : "static")}): default picture not drawn (IsDrawn {pics.IsDrawn(id)}, decal {(tex == null ? "none" : tex == FieldBannerPictures.DefaultPicture ? "default" : "other")})");
            }
            src.HasDefault = () => false;
            foreach (var (id, _, _) in banners) src.Remove(id);
            foreach (var (id, e, anim) in banners)
            {
                if (!pics.IsDrawn(id) && DecalOf(fb, props, e, anim) == null) own++;
                else if (fails.Count < 60) fails.Add($"{fd.XBlock} banner {id}: the own decal did not come back");
            }
            pics.Detach();
            GD.Print($"banner picture draw check: {field} {fd.XBlock}: {banners.Count} banners ({banners.Count(b => b.Animated)} animated), picture meshes {pics.Count}");
            if (decodePics == null && (field == DecodeField || OnlyField != 0) && banners.Count >= 2)
            {
                decodePics = pics;
                decodeFieldId = field;
                decodeIds.AddRange(banners.Take(2).Select(b => b.Id));
                var (_, first, firstAnimated) = banners[0];
                firstDecal = () => DecalOf(fb, props, first, firstAnimated);
                AddChild(fb.World);
                AddChild(propRoot);
                continue;
            }
            fb.World.Free();
            propRoot.Free();
        }
        GD.Print($"banner picture draw check: {fields.Count} fields, {placed} placed banners ({animated} animated, {hiddenAnimated} animated loaded hidden), default drawn on {drawn}, own decal back on {own}");
        if (placed < (OnlyField != 0 ? 1 : 190)) fails.Add($"only {placed} placed banners");
        if (OnlyField == 0 && animated < 40) fails.Add($"only {animated} animated banners");
        if (decodePics == null) fails.Add($"no field with two banners for the decode part ({DecodeField})");
        else StartDecode();
    }

    /// <summary>The decal texture the banner's picture mesh draws with now: the static draw's override, or the prop
    /// mesh's surface override 0; null when that mesh draws its own material.</summary>
    static Texture2D DecalOf(FieldBuilder fb, FieldProps props, FieldEntity e, bool animated)
    {
        Material m = null;
        if (!animated) m = fb.BannerDecals.TryGetValue(e, out var mm) ? mm.MaterialOverride : null;
        else
        {
            string mesh = e.Get(InteractDisplayRanking.DecalMeshProperty);
            foreach (var pm in props.MeshesOf(e))
                if (pm.Mesh.FileName == mesh) { m = pm.Node.GetSurfaceOverrideMaterial(0); break; }
        }
        return m is ShaderMaterial sm && sm.GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() is Texture2D t ? t : null;
    }

    UgcBannerRollingImage Rolling() =>
        new(1, string.Join(",", decodeIds), 1, 0, 0, 0, "ad/check/" + RollingName, "", "");

    void StartDecode()
    {
        DirAccess.MakeDirRecursiveAbsolute(ProfileImageService.RollingBannerDir);
        using (var img = Image.CreateEmpty(8, 8, false, Image.Format.Rgba8))
        {
            img.Fill(new Color(0.2f, 0.6f, 0.9f));
            img.SavePng(ProfileImageService.RollingBannerDir + RollingName);
        }
        ProfileImageService.ReleaseFieldBanners();
        decodeSource = NewSource();
        decodePics.Bind(decodeSource);
        decodeSource.Loaded(new[] { Rolling() }, null);
        int decodes = Decoding();
        GD.Print($"banner picture draw check: one rolling image on banners {string.Join(",", decodeIds)} of {decodeFieldId}: {decodes} decodes");
        if (decodes != 1) fails.Add($"one rolling image on two banners: {decodes} decodes, not one");
        PreviewFiles();
        step = 1;
    }

    /// <summary>The picture the first of the two banners draws with now.</summary>
    Func<Texture2D> firstDecal;
    readonly List<string> previewFiles = new();
    Texture2D previewed;

    /// <summary>The upload window's picked files on the first banner while its rolling image decodes.</summary>
    void PreviewFiles()
    {
        const string dir = "user://ugc/image/";
        DirAccess.MakeDirRecursiveAbsolute(dir);
        string File(string name) => dir + "banner_draw_check_" + name + ".png";
        string good = File("good"), cut = File("cut"), text = File("text");
        previewFiles.AddRange(new[] { good, cut, text });
        using (var img = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8)) { img.Fill(new Color(0.9f, 0.3f, 0.2f)); img.SavePng(good); }
        var bytes = System.IO.File.ReadAllBytes(ProjectSettings.GlobalizePath(good));
        System.IO.File.WriteAllBytes(ProjectSettings.GlobalizePath(cut), bytes[..(bytes.Length / 2)]);
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath(text), "no picture");
        int id = decodeIds[0];
        if (!decodePics.ShowFile(id, good)) fails.Add("a picked picture was refused");
        previewed = firstDecal();
        if (previewed == null) fails.Add("a picked picture is not drawn");
        foreach (var bad in new[] { cut, text, File("missing") })
        {
            if (decodePics.ShowFile(id, bad)) fails.Add($"{System.IO.Path.GetFileName(bad)} was taken as a picture");
            if (firstDecal() != previewed) fails.Add($"{System.IO.Path.GetFileName(bad)} changed the banner's picture");
        }
    }

    /// <summary>The decode has ended: the picked file is still drawn, then the window closes.</summary>
    void PreviewOver()
    {
        int id = decodeIds[0];
        if (firstDecal() != previewed) fails.Add("a decode that ended drew over the picked file");
        decodePics.Restore(id);
        if (firstDecal() is not { } own || own == previewed) fails.Add("Restore did not bring the rolling image back");
        foreach (var f in previewFiles) DirAccess.RemoveAbsolute(f);
        GD.Print("banner picture draw check: picked files checked");
    }

    UgcBannerPictures NewSource() => new(table)
    {
        HasEntity = decodePics.Has,
        HasDefault = () => true,
        FieldId = () => decodeFieldId,
        Exists = (kind, name) => kind == UgcBannerPictures.RollingFileKind && Godot.FileAccess.FileExists(ProfileImageService.RollingBannerDir + name),
    };

    /// <summary>The decodes the image service runs now (its private list).</summary>
    static int Decoding()
    {
        var s = typeof(ProfileImageService).GetField("instance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null);
        var list = typeof(ProfileImageService).GetField("decoding", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(s);
        return list is System.Collections.ICollection c ? c.Count : -1;
    }

    public override void _Process(double delta)
    {
        if (step == 0) return;
        frames++;
        if (step == 1)
        {
            if (Decoding() > 0 && frames < 600) return;
            PreviewOver();
            int both = decodeIds.Count(decodePics.IsDrawn);
            GD.Print($"banner picture draw check: rolling image drawn on {both} of {decodeIds.Count} banners");
            if (both != decodeIds.Count) fails.Add($"rolling image drawn on {both} of {decodeIds.Count} banners");
            // the field's pictures go (FieldLeft + ReleaseFieldBanners) while a new decode of the file runs
            decodePics.Detach();
            decodeSource.FieldLeft();
            ProfileImageService.ReleaseFieldBanners();
            decodeSource = NewSource();
            decodePics.Bind(decodeSource);
            decodeSource.Loaded(new[] { Rolling() }, null);
            if (Decoding() != 1) fails.Add($"the second field's rolling image: {Decoding()} decodes, not one");
            ProfileImageService.ReleaseFieldBanners();
            step = 2;
            frames = 0;
            return;
        }
        if (Decoding() > 0 && frames < 600) return;
        bool cached = ProfileImageService.TryCached(ProfileImageService.RollingBannerDir, RollingName, out _);
        GD.Print($"banner picture draw check: a decode finishing after the release: cached {cached}");
        if (cached) fails.Add("a decode that finished after ReleaseFieldBanners was cached");
        decodePics.Detach();
        DirAccess.RemoveAbsolute(ProfileImageService.RollingBannerDir + RollingName);
        step = 0;
        Done();
    }

    void Done()
    {
        GD.Print($"banner picture draw check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
