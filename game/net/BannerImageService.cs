using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using FileAccess = Godot.FileAccess;

namespace Ms2Godot.Net;

/// <summary>
/// Bounded off-thread web banner image downloader and texture cache backing <see cref="BannerImages"/>,
/// <see cref="BannerUrlGetter"/>, <see cref="Ms2.Ui.Hud.BannerAdvertisingDialogController"/>, and
/// <see cref="Ms2.Ui.Hud.AdPushLimitedDialogController"/>.
/// Follows the <see cref="ProfileImageService"/> pattern: capped download size (<see cref="BannerImages.MaxDownloadSize"/>),
/// capped image dimensions (<see cref="BannerImages.MaxBannerSide"/>), bounded LRU texture cache
/// (<see cref="BannerImages.TextureCacheSize"/>), off-thread PNG/JPEG decode under <see cref="EngineCalls.Gate"/>, and
/// full release on logout (<see cref="ReleaseAll"/>) and tree exit.
/// </summary>
public sealed partial class BannerImageService : Node
{
    public const string Dir = "user://ugc/banner/";

    static BannerImages images;
    static BannerImageService instance;
    static readonly LruCache<string, ImageTexture> textures =
        new(BannerImages.TextureCacheSize, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());

    public static BannerImages Images => images ??= NewImages();

    static BannerImages NewImages()
    {
        var bi = new BannerImages { Exists = name => name.Length > 0 && FileAccess.FileExists(Dir + name) };
        bi.DownloadRequested += (kind, url, name) => instance?.Fetch(kind, url, name);
        return bi;
    }

    public static void Attach(Node parent)
    {
        if (instance != null) return;
        parent.AddChild(instance = new BannerImageService { Name = "BannerImages", ProcessMode = ProcessModeEnum.Always });
        _ = Images;
    }

    public override void _Ready() => SetProcess(false);

    /// <summary>Cancels active downloads, disposes queued decodes and GPU texture cache entries (logout / tree exit).</summary>
    public static void ReleaseAll()
    {
        images?.Clear();
        instance?.CancelAndDrop(leavingTree: false);
        textures.Clear();
    }

    public override void _ExitTree()
    {
        if (instance == this) instance = null;
        CancelAndDrop(leavingTree: true);
        textures.Clear();
        images?.Clear();
    }

    void CancelAndDrop(bool leavingTree)
    {
        foreach (var req in activeRequests)
        {
            if (IsInstanceValid(req))
            {
                req.CancelRequest();
                req.QueueFree();
            }
        }
        activeRequests.Clear();
        decodeGate.Cancel(leavingTree, EngineCalls.Gate, () =>
        {
            if (!EngineCalls.Closed)
            {
                foreach (var d in decoding) { d.Into.Image?.Dispose(); d.Into.Image = null; }
            }
        });
        decoding.Clear();
        SetProcess(false);
    }

    readonly BannerDecodeGate decodeGate = new();
    readonly List<HttpRequest> activeRequests = new();
    sealed class Decoded { public Image Image; }
    readonly List<(System.Threading.Tasks.Task Work, Decoded Into, Action<Image> Then)> decoding = new();

    public override void _Process(double delta)
    {
        for (int i = decoding.Count - 1; i >= 0; i--)
        {
            var (work, into, then) = decoding[i];
            if (!work.IsCompleted) continue;
            decoding.RemoveAt(i);
            var img = into.Image;
            into.Image = null;
            then(img);
        }
        if (decoding.Count == 0) SetProcess(false);
    }

    /// <summary>Loads a cached banner texture by safe filename, or null when absent or invalid.</summary>
    public static Texture2D Texture(string name)
    {
        if (!UgcPaths.SafeFileName(name)) return null;
        if (textures.TryGetValue(name, out var cached)) return cached;
        if (!FileAccess.FileExists(Dir + name)) return null;
        string g = UnderUgc(Dir + name);
        if (g == null) return null;
        var bytes = ProfileImages.ReadPicture(g, out bool refused, BannerImages.MaxDownloadSize);
        using var img = bytes == null ? null : Decode(bytes);
        if (img == null)
        {
            // a file that cannot be read now stays; one that is not a banner is asked for again
            if (refused || bytes != null) DirAccess.RemoveAbsolute(Dir + name);
            return null;
        }
        var tex = ImageTexture.CreateFromImage(img);
        textures.Set(name, tex);
        return tex;
    }

    static string UnderUgc(string userPath) =>
        UgcPaths.ResolveUnder(ProjectSettings.GlobalizePath(UgcPaths.Root), ProjectSettings.GlobalizePath(userPath));

    void DecodeOffThread(string path, int gen, Decoded into)
    {
        var bytes = ProfileImages.ReadPicture(path, out _, BannerImages.MaxDownloadSize);
        if (bytes == null) return;
        var kind = PictureKind(bytes);
        if (kind == UgcImageInfo.Kind.None) return;
        decodeGate.TryDecode(gen, EngineCalls.Gate, static () => EngineCalls.Closed,
            () => Decode(bytes, kind), img => into.Image = img);
    }

    static UgcImageInfo.Kind PictureKind(byte[] bytes) =>
        UgcImageInfo.Decodable(bytes, BannerImages.MaxBannerSide) is var kind && kind is UgcImageInfo.Kind.Png or UgcImageInfo.Kind.Jpeg
            ? kind
            : UgcImageInfo.Kind.None;

    static Image Decode(byte[] bytes) =>
        PictureKind(bytes) is var kind && kind != UgcImageInfo.Kind.None ? Decode(bytes, kind) : null;

    static Image Decode(byte[] bytes, UgcImageInfo.Kind kind)
    {
        var img = new Image();
        var err = kind == UgcImageInfo.Kind.Png ? img.LoadPngFromBuffer(bytes) : img.LoadJpgFromBuffer(bytes);
        if (err == Error.Ok && !img.IsEmpty()) return img;
        img.Dispose();
        return null;
    }

    void Fetch(int kind, string url, string name)
    {
        if (!BannerImages.IsAllowedUrl(url) || UgcPaths.FileUnder(Dir, name) == null) { Images.Completed(kind, url, false); return; }
        string part = Dir + name + ".part";
        if (UnderUgc(Dir + name) == null || UnderUgc(part) == null) { Images.Completed(kind, url, false); return; }
        DirAccess.MakeDirRecursiveAbsolute(Dir);
        var http = new HttpRequest
        {
            DownloadFile = part,
            Timeout = 15,
            BodySizeLimit = BannerImages.MaxDownloadSize,
            UseThreads = true,
        };
        int gen = decodeGate.Current(EngineCalls.Gate);
        activeRequests.Add(http);
        AddChild(http);
        http.RequestCompleted += (result, code, _, _) =>
        {
            activeRequests.Remove(http);
            http.QueueFree();
            if (decodeGate.IsStale(gen, EngineCalls.Gate) || !IsInstanceValid(this) || !IsInsideTree())
            {
                if (FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
                return;
            }
            if (result != (long)HttpRequest.Result.Success || code != 200 || !FileAccess.FileExists(part))
            {
                Finish(null);
                return;
            }
            string g = ProjectSettings.GlobalizePath(part);
            var into = new Decoded();
            decoding.Add((System.Threading.Tasks.Task.Run(() => DecodeOffThread(g, gen, into)), into, Finish));
            SetProcess(true);
        };
        if (http.Request(url) != Error.Ok)
        {
            activeRequests.Remove(http);
            http.QueueFree();
            Images.Completed(kind, url, false);
        }

        void Finish(Image img)
        {
            if (decodeGate.IsStale(gen, EngineCalls.Gate) || !IsInstanceValid(this) || !IsInsideTree())
            {
                img?.Dispose();
                if (FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
                return;
            }
            bool ok = img != null && DirAccess.RenameAbsolute(part, Dir + name) == Error.Ok;
            if (ok) textures.Set(name, ImageTexture.CreateFromImage(img));
            img?.Dispose();
            if (!ok && FileAccess.FileExists(part)) DirAccess.RemoveAbsolute(part);
            Images.Completed(kind, url, ok);
        }
    }
}
