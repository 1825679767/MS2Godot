using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// The files behind <see cref="UgcManager"/>: the client's Custom folders next to the exe are user://ugc/ here
/// (".\Custom\Image" is user://ugc/image/, ".\Custom\Thumbnail" user://ugc/thumbnail/; Custom\Download\Profile stays
/// <see cref="ProfileImageService.Dir"/>). Any other path (the Open File dialog's pick) is the file system's.
/// </summary>
public sealed class UgcFileService : IUgcFiles
{
    readonly Node host;

    /// <param name="host">The node the Open File dialog is added under.</param>
    public UgcFileService(Node host) { this.host = host; }

    /// <summary>The user:// path of a client path under ".\Custom", else the path as it is; a <paramref name="folder"/>
    /// path is all folder names. A Custom path that would leave the folder is "" (<see cref="Ms2.Ui.UgcPaths.Local"/>).</summary>
    public static string Local(string path, bool folder = false) => Ms2.Ui.UgcPaths.Local(path, folder);

    /// <summary>The file system path of a client path; "" for a refused one, which every file call here treats as no file. A
    /// path under ".\Custom" is "" too when a link inside the folder would lead it elsewhere (<see cref="GlobalUnderRoot"/>).</summary>
    public static string Global(string path, bool folder = false)
    {
        var l = Local(path, folder);
        if (l.Length == 0) return "";
        if (l.StartsWith(Ms2.Ui.UgcPaths.Root, StringComparison.Ordinal)) return InRoot(l);
        return l.StartsWith("user://", StringComparison.Ordinal) || l.StartsWith("res://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(l) : l;
    }

    /// <summary>The file system path of a client path under ".\Custom" (the files this service writes, deletes or hands to
    /// the shell); "" for any other path, a refused one, or one that a symbolic link or junction inside the folder would
    /// lead elsewhere (<see cref="Ms2.Ui.UgcPaths.ResolveUnder"/>).</summary>
    public static string GlobalUnderRoot(string path, bool folder = false)
    {
        var l = Local(path, folder);
        return l.StartsWith(Ms2.Ui.UgcPaths.Root, StringComparison.Ordinal) ? InRoot(l) : "";
    }

    static string InRoot(string local) =>
        Ms2.Ui.UgcPaths.ResolveUnder(ProjectSettings.GlobalizePath(Ms2.Ui.UgcPaths.Root), ProjectSettings.GlobalizePath(local)) ?? "";

    public IEnumerable<UgcFileEntry> List(string folder)
    {
        string g = Global(folder, true);
        if (g.Length == 0) yield break;
        var dir = new System.IO.DirectoryInfo(g);
        if (!dir.Exists) yield break;
        foreach (var e in dir.EnumerateFileSystemInfos())
            yield return new UgcFileEntry(e.Name, e.LastWriteTimeUtc.ToFileTimeUtc(), e.CreationTimeUtc.ToFileTimeUtc(),
                (e.Attributes & System.IO.FileAttributes.Directory) != 0);
    }

    public bool Exists(string path) => Global(path) is { Length: > 0 } g && (System.IO.File.Exists(g) || System.IO.Directory.Exists(g));

    public long? WriteTime(string path)
    {
        string g = Global(path);
        if (g.Length == 0) return null;
        var f = new System.IO.FileInfo(g);
        return f.Exists ? f.LastWriteTimeUtc.ToFileTimeUtc() : null;
    }

    public (int Width, int Height)? ImageSize(string path)
    {
        try
        {
            string g = Global(path);
            if (g.Length == 0) return null;
            using var s = System.IO.File.OpenRead(g);
            return UgcImageInfo.Size(s);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// ConvertThumbnail: LoadFile's 0x3d when the image does not read, the old thumbnail deleted, scaled to size x size
    /// (CopySurfaces' D3DX_DEFAULT filter, a triangle filter: here the trilinear resize, which averages through the
    /// mipmaps), Save's 0x49 when the PNG is not written.
    /// </summary>
    public int MakeThumbnail(string src, string dst, int size)
    {
        string from = Global(src), to = GlobalUnderRoot(dst);
        if (from.Length == 0) return 0x3d;
        if (to.Length == 0) return 0x49;
        if (!Decodable(from)) return 0x3d;
        using var img = Image.LoadFromFile(from);
        if (img == null || img.IsEmpty()) return 0x3d;
        if (System.IO.File.Exists(to)) System.IO.File.Delete(to);
        if (img.IsCompressed() && img.Decompress() != Error.Ok) return 0x3f;
        img.Convert(Image.Format.Rgba8);
        img.Resize(size, size, Image.Interpolation.Trilinear);
        return SavePng(img, to);
    }

    /// <summary>The image as a PNG at <paramref name="to"/>, whole or not at all: 0, or Save's 0x49.</summary>
    static int SavePng(Image img, string to)
    {
        var png = img.SavePngToBuffer();
        if (png == null || png.Length == 0) return 0x49;
        try { Ms2.Formats.Options.AtomicFile.Write(to, png, flush: false); return 0; }
        catch (Exception) { return 0x49; }
    }

    /// <summary>
    /// CUgcImageConverter::ConvertTexture (@0x14186a5b0, ugcmanager_1.cpp:447): resizes to <paramref name="size"/> x
    /// <paramref name="size"/> and saves a DXT5 .dds with full mipmaps (or RGBA8 .png when <paramref name="png"/>).
    /// </summary>
    public int ConvertTexture(string src, string dst, int size, bool png)
    {
        string from = Global(src), to = GlobalUnderRoot(dst);
        if (from.Length == 0) return 0x3d;
        if (to.Length == 0) return 0x4a;
        if (!Decodable(from)) return 0x3d;
        using var img = Image.LoadFromFile(from);
        if (img == null || img.IsEmpty()) return 0x3d;
        if (System.IO.File.Exists(to)) System.IO.File.Delete(to);
        if (img.IsCompressed() && img.Decompress() != Error.Ok) return 0x3f;
        img.Convert(Image.Format.Rgba8);
        if (size > 0 && (img.GetWidth() != size || img.GetHeight() != size))
            img.Resize(size, size, Image.Interpolation.Trilinear);
        if (png) return SavePng(img, to);
        int w = img.GetWidth(), h = img.GetHeight();
        int topBytes = w * h * 4;
        var raw = img.GetData();
        if (w <= 0 || h <= 0 || raw == null || raw.Length < topBytes) return 0x49;
        // D3DFMT_DXT5 always (ugcmanager_1.cpp:462), encoded in managed C# because Godot's BC/S3TC compressor (CVTT,
        // _image_compress_bc_func) is editor-only and absent from export templates.
        // Non-multiple-of-4 dimensions return 0x40 (CUgcImageConverter::Convert, ugcmanager_1.cpp:716-718).
        int err = UgcUploadFormat.EncodeDxt5Dds(raw.AsSpan(0, topBytes), w, h, out var dds);
        if (err != 0) return err;
        try { Ms2.Formats.Options.AtomicFile.Write(to, dds, flush: false); return 0; }
        catch (Exception) { return 0x49; }
    }

    /// <summary>
    /// CUgcImageConverter::ConvertBanner (@0x14186ac50, ugcmanager_1.cpp:575): proportionally scales inside
    /// <paramref name="maxWidth"/> x <paramref name="maxHeight"/> and saves RGBA8 .png.
    /// </summary>
    public int ConvertBanner(string src, string dst, int maxWidth, int maxHeight)
    {
        string from = Global(src), to = GlobalUnderRoot(dst);
        if (from.Length == 0) return 0x3d;
        if (to.Length == 0) return 0x4a;
        if (!Decodable(from)) return 0x3d;
        using var img = Image.LoadFromFile(from);
        if (img == null || img.IsEmpty()) return 0x3d;
        if (System.IO.File.Exists(to)) System.IO.File.Delete(to);
        if (img.IsCompressed() && img.Decompress() != Error.Ok) return 0x3f;
        img.Convert(Image.Format.Rgba8);
        var (w, h) = UgcUploadFormat.FitBanner(img.GetWidth(), img.GetHeight(), maxWidth, maxHeight);
        if (w <= 0 || h <= 0) return 0x3d;
        if (img.GetWidth() != w || img.GetHeight() != h)
            img.Resize(w, h, Image.Interpolation.Trilinear);
        return SavePng(img, to);
    }

    /// <summary>CUgcImageConverter::ConvertIcon (@0x14186a7a0, ugcmanager_1.cpp:483) and SaveIconImage (@0x14186cc30, :1013):
    /// 48x48 RGBA8 .png.</summary>
    public int ConvertIcon(string src, string dst, int size) => MakeThumbnail(src, dst, size);

    /// <summary>CUgcCompress::Compress (@0x141869620, ugcmanager_1.cpp:141): RFC 1950 zlib stream saved as .m2u.</summary>
    public int CompressM2u(string src, string dst)
    {
        string from = Global(src), to = GlobalUnderRoot(dst);
        if (from.Length == 0 || !System.IO.File.Exists(from)) return 0x53;
        if (to.Length == 0) return 0x51;
        try
        {
            if (System.IO.File.Exists(to)) System.IO.File.Delete(to);
            var raw = System.IO.File.ReadAllBytes(from);
            var m2u = UgcUploadFormat.CompressZlib(raw);
            Ms2.Formats.Options.AtomicFile.Write(to, m2u, flush: false);
            return 0;
        }
        catch (Exception) { return 0x55; }
    }

    public void DeleteFiles(string folder)
    {
        string g = GlobalUnderRoot(folder, true);
        if (g.Length == 0) return;
        var dir = new System.IO.DirectoryInfo(g);
        if (!dir.Exists) return;
        foreach (var f in dir.EnumerateFiles()) f.Delete();
    }

    /// <summary>CopyFile without overwriting: the copy is there whole or not at all (a cut-off one would block every later copy).</summary>
    public bool Copy(string src, string dst)
    {
        string from = Global(src), to = GlobalUnderRoot(dst);
        if (from.Length == 0 || to.Length == 0 || System.IO.File.Exists(to)) return false;
        try
        {
            using var source = System.IO.File.OpenRead(from);
            Ms2.Formats.Options.AtomicFile.Write(to, source.CopyTo);
            return true;
        }
        catch (Exception) { return false; }
    }

    public bool Write(string path, byte[] data)
    {
        string to = GlobalUnderRoot(path);
        if (to.Length == 0 || data == null || System.IO.File.Exists(to)) return false;
        try { Ms2.Formats.Options.AtomicFile.Write(to, data, flush: false); return true; }
        catch (Exception) { return false; }
    }

    public byte[] Read(string path)
    {
        try { return Global(path) is { Length: > 0 } g ? System.IO.File.ReadAllBytes(g) : null; }
        catch (Exception) { return null; }
    }

    public void Delete(string path)
    {
        try { if (GlobalUnderRoot(path) is { Length: > 0 } g) System.IO.File.Delete(g); }
        catch (Exception) { }
    }

    /// <summary>explorer on the folder: the system's file manager (the folder made first, as explorer opens a missing one
    /// at its default). Only a folder under ".\Custom" (<see cref="GlobalUnderRoot"/>): nothing else is handed to the shell.</summary>
    public void OpenFolder(string folder)
    {
        string g = GlobalUnderRoot(folder, true);
        if (g.Length == 0) return;
        System.IO.Directory.CreateDirectory(g);
        Ms2.Ui.RuntimeStderr.ForChild(() => OS.ShellOpen(g));
    }

    /// <summary>mspaint on the file: the system's default program for it. Only an image file under ".\Custom" (the upload
    /// list's, <see cref="GlobalUnderRoot"/>): the client starts mspaint, which only opens pictures, where the system's
    /// default program for another kind of file could run it. Nothing else is handed to the shell.</summary>
    public void OpenInEditor(string path)
    {
        string g = GlobalUnderRoot(path);
        if (g.Length == 0 || !EditorImage(g) || !System.IO.File.Exists(g)) return;
        Ms2.Ui.RuntimeStderr.ForChild(() => OS.ShellOpen(g));
    }

    /// <summary>The image kinds <see cref="OpenInEditor"/> hands to the shell (the ones mspaint opens that the upload list holds).</summary>
    public static bool EditorImage(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".dds" or ".bmp";

    /// <summary>
    /// FUN_141b6e360: an Open File dialog in the client's folder (".\" is user://) for the filter's extensions; the pick's
    /// file system path, or "" when it is cancelled.
    /// </summary>
    public void PickImage(string dir, string filter, Action<string> picked) =>
        PickFile(host, dir, "*.dds, *.png, *.jpg ; " + filter, false, picked);

    /// <summary>
    /// FUN_141b6e360 (open) or FUN_141b6e6f0 (save, the overwrite asked) (util.cpp): a file dialog under <paramref name="host"/> in
    /// the client folder <paramref name="dir"/> with one Godot filter; the pick's file system path, or "" when it is cancelled.
    /// The client's box is the OS's own (CFileDialog::DoModal): the platform's native dialog where it has one, else Godot's.
    /// </summary>
    public static void PickFile(Node host, string dir, string filter, bool save, Action<string> picked)
    {
        var d = new FileDialog
        {
            FileMode = save ? FileDialog.FileModeEnum.SaveFile : FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true,
            CurrentDir = ProjectSettings.GlobalizePath(dir == "./" || dir == ".\\" ? "user://" : Local(dir, true)),
            Filters = new[] { filter },
        };
        bool done = false;
        void Answer(string path)
        {
            if (done) return;
            done = true;
            d.QueueFree();
            picked(path);
        }
        d.FileSelected += p => Answer(p);
        d.Canceled += () => Answer("");
        host.AddChild(d);
        d.PopupCentered(new Vector2I(720, 480));
    }

    // ---- the movies' images ------------------------------------------------------------------------------------------

    /// <summary>The largest Custom image decoded, each way (the upload list keeps UGCImgUploadSizeLimit, 1024 by default;
    /// the thumbnails are 107): a header that claims more is not decoded.</summary>
    public const int MaxImageSide = 4096;

    /// <summary>The movies' Custom textures kept: the ones used longest ago go first, and one pushed out, read again or
    /// gone from disk has its wrapper disposed (a movie still showing it holds the engine texture itself).</summary>
    static readonly Ms2.Ui.LruCache<string, (long Write, ImageTexture Texture)> textures = new(64, StringComparer.Ordinal, c => c.Texture?.Dispose());

    /// <summary>An image file whose header reads (PNG, DDS, JPEG) at no more than <see cref="MaxImageSide"/> each way.</summary>
    static bool Decodable(string global)
    {
        try
        {
            using var s = System.IO.File.OpenRead(global);
            return UgcImageInfo.Decodable(s, MaxImageSide) != UgcImageInfo.Kind.None;
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// The texture of a movie url's path under Custom (the thumbnails "./Custom/Thumbnail/&lt;title&gt;.png"), null for any
    /// other path or a missing file. A file rewritten since (a thumbnail made again for a changed image) is read again.
    /// </summary>
    public static Texture2D TextureOfPath(string path)
    {
        string l = Local(path);
        string g = GlobalUnderRoot(path);
        if (g.Length == 0) return null;
        var f = new System.IO.FileInfo(g);
        if (!f.Exists) { textures.Remove(l); return null; }
        long write = f.LastWriteTimeUtc.Ticks;
        if (textures.TryGetValue(l, out var c) && c.Write == write) return c.Texture;
        if (!Decodable(g)) return null;
        using var img = Image.LoadFromFile(g);
        if (img == null || img.IsEmpty()) return null;
        var t = ImageTexture.CreateFromImage(img);
        textures.Set(l, (write, t));
        return t;
    }
}
