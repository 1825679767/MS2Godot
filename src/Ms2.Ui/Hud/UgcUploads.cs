namespace Ms2.Ui.Hud;

/// <summary>A directory entry as FindFirstFileW / FindNextFileW give it: the name, the write and create times (any
/// increasing tick unit), and whether it is a directory.</summary>
public readonly record struct UgcFileEntry(string Name, long WriteTime, long CreateTime, bool IsDirectory);

/// <summary>
/// The file system and shell calls of the UGC uploads, in the client's own path forms (".\Custom\Image\a.png",
/// ".\Custom\Thumbnail/a.png", "./Custom/Thumbnail/a.png"): the host maps the client's Custom folder to its own.
/// </summary>
public interface IUgcFiles
{
    /// <summary>The entries of a folder (FindFirstFileW on folder\*.*), "." and ".." left out; none for a missing folder.</summary>
    IEnumerable<UgcFileEntry> List(string folder);
    /// <summary>_waccess(path, 0).</summary>
    bool Exists(string path);
    /// <summary>FindFirstFileW's last write time; null for a missing file.</summary>
    long? WriteTime(string path);
    /// <summary>GetImageFileInfo (D3DXGetImageInfoFromFile): the image's size, null when it cannot be read.</summary>
    (int Width, int Height)? ImageSize(string path);
    /// <summary>CUgcImageConverter::ConvertThumbnail (ugcmanager_1.cpp:510): <paramref name="src"/> loaded, any old
    /// <paramref name="dst"/> deleted, scaled to size x size A8R8G8B8 and saved as a PNG; 0, or the converter's error.</summary>
    int MakeThumbnail(string src, string dst, int size);
    /// <summary>DeleteThumbnails: every file in the folder deleted.</summary>
    void DeleteFiles(string folder);
    /// <summary>CopyFileW(src, dst, bFailIfExists 1).</summary>
    bool Copy(string src, string dst);
    /// <summary>A new file with the bytes, its folder made when missing; false when one is there or it cannot be written.</summary>
    bool Write(string path, byte[] data) => false;
    /// <summary>_wfopen(path, "rb") and the whole file; null when it cannot be opened.</summary>
    byte[] Read(string path);
    /// <summary>DeleteFileW.</summary>
    void Delete(string path);
    /// <summary>ShellExecute of explorer on the folder.</summary>
    void OpenFolder(string folder);
    /// <summary>ShellExecute of mspaint on the file.</summary>
    void OpenInEditor(string path);
    /// <summary>FUN_141b6e360, the Open File dialog in <paramref name="dir"/> with <paramref name="filter"/>: the picked path,
    /// or "" when cancelled. The client's dialog is modal; the host's answers later.</summary>
    void PickImage(string dir, string filter, Action<string> picked);
    /// <summary>CUgcImageConverter::ConvertTexture (@0x14186a5b0, ugcmanager_1.cpp:447): converts <paramref name="src"/> to a
    /// <paramref name="size"/> x <paramref name="size"/> DXT5 .dds (or RGBA8 .png when <paramref name="png"/>) at <paramref name="dst"/>; 0 or error.</summary>
    int ConvertTexture(string src, string dst, int size, bool png) => 0x3d;
    /// <summary>CUgcImageConverter::ConvertBanner (@0x14186ac50, ugcmanager_1.cpp:575): scales <paramref name="src"/> to fit within
    /// <paramref name="maxWidth"/> x <paramref name="maxHeight"/> and saves RGBA8 .png at <paramref name="dst"/>; 0 or error.</summary>
    int ConvertBanner(string src, string dst, int maxWidth, int maxHeight) => 0x3d;
    /// <summary>CUgcImageConverter::ConvertIcon (@0x14186a7a0, ugcmanager_1.cpp:483) and SaveIconImage (@0x14186cc30, :1013):
    /// converts <paramref name="src"/> to a <paramref name="size"/> x <paramref name="size"/> RGBA8 .png at <paramref name="dst"/>; 0 or error.</summary>
    int ConvertIcon(string src, string dst, int size) => MakeThumbnail(src, dst, size);
    /// <summary>CUgcCompress::Compress (@0x141869620, ugcmanager_1.cpp:141): zlib-deflates <paramref name="src"/> into <paramref name="dst"/> (.m2u); 0 or error.</summary>
    int CompressM2u(string src, string dst) => 0x53;
}

/// <summary>
/// CUploadFile (ugcmanager_*.cpp): one image file of the upload folder. <see cref="Set"/> splits the path into the title
/// (the name without its extension) and the extension.
/// </summary>
public sealed class UgcUploadFile
{
    public string Path { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Ext { get; private set; } = "";
    public long WriteTime { get; private set; }
    public long CreateTime { get; private set; }

    /// <summary>CUploadFile::Set(path, name, write, create, 1): _wsplitpath of the path gives the title and extension.</summary>
    public void Set(string path, string name, long write, long create)
    {
        Path = path; Name = name; WriteTime = write; CreateTime = create;
        string file = path[(Math.Max(path.LastIndexOf('\\'), path.LastIndexOf('/')) + 1)..];
        int dot = file.LastIndexOf('.');
        Title = dot >= 0 ? file[..dot] : file;
        Ext = dot >= 0 ? file[dot..] : "";
    }

    /// <summary>GetThumbnailDir: the thumbnail's file system path.</summary>
    public string ThumbnailDir => UgcManager.ThumbnailFolder + "/" + Title + ".png";

    /// <summary>GetThumbnailFilePath: the thumbnail's url for the movies.</summary>
    public string ThumbnailPath => "./Custom/Thumbnail/" + Title + ".png";

    /// <summary>Refresh: FindFirstFileW on the path; true (the new write time kept) when the file changed since.</summary>
    public bool Refresh(IUgcFiles files)
    {
        if (files.WriteTime(Path) is not long t || t == WriteTime) return false;
        WriteTime = t;
        return true;
    }
}

/// <summary>m_user of CUgcUploadCtrl: the uploading user (DAT_143ab2830 the picked server's id, the account and the
/// character).</summary>
public readonly record struct UgcUser(int Type, long AccountId, long CharacterId);

/// <summary>
/// CUgcViewer (ugcviewerequip.cpp): what an upload kind previews its picked file on and restores when the upload ends.
/// </summary>
public interface IUgcViewer
{
    /// <summary>vfunc_2: whether the viewer has content of its own (HasViewerContent); the base's 0.</summary>
    bool HasContent { get; }
    /// <summary>vfunc_3(file): show the file; false when it could not.</summary>
    bool Preview(UgcUploadFile file);
    /// <summary>vfunc_4: put back what was shown before the preview.</summary>
    void Restore();
    /// <summary>vfunc_5: the per-frame refresh mark.</summary>
    void MarkRefreshed();
    /// <summary>vfunc_10: the value UploadUgcFile posts after the uid (FUN_1418a41a0).</summary>
    long Value { get; }
    /// <summary>vfunc_9 (@0x1418a71a0, ugcviewerequip.cpp:1364): the texture size the upload converts to; the base's 0x200.</summary>
    int TextureSize => UgcUploadFormat.ItemTextureSize;
    /// <summary>vfunc_12(itemUid) (ugcmanager_4.cpp:3664; CUgcViewerEquip/Cube/Ridee::vfunc_12 @0x14189f700/@0x1418a00e0,
    /// ugcviewerequip.cpp:351,483,1144): updates the viewer's item uid when OnItemLookChanged arrives.</summary>
    void SetItemUid(long itemUid) { }
}

/// <summary>
/// CUgcViewerProfile (ugcviewerequip.cpp:705-790): the profile picture shows on the character window.
/// <list type="bullet">
/// <item>vfunc_3 needs the current upload, a local player, the file on disk and a thumbnail path; the upload's file
/// becomes it, and with the character window (0x2711) up ShowProfileImage(thumbnail path).</item>
/// <item>vfunc_4: the window's RefreshProfileImage; vfunc_5: m_bRefreshed; vfunc_9: 0x6b; vfunc_10: the character id.</item>
/// </list>
/// </summary>
public sealed class ProfileUploadViewer : IUgcViewer
{
    readonly UgcManager manager;
    public ProfileUploadViewer(UgcManager manager, UgcUser user) { this.manager = manager; User = user; }

    public UgcUser User { get; }
    /// <summary>m_bRefreshed.</summary>
    public bool Refreshed { get; private set; }
    public bool HasContent => false;
    public long Value => User.CharacterId;
    /// <summary>vfunc_9: 0x6b.</summary>
    public int Id => 0x6b;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (ctrl == null || !manager.HasLocalPlayer() || file == null || !manager.Files.Exists(file.Path)) return false;
        if (file.ThumbnailPath.Length == 0) return false;
        ctrl.File = file;
        if (manager.MyInfo?.Invoke() is not { } info) return false;
        info.ShowProfileImage(file.ThumbnailPath);
        return true;
    }

    public void Restore() => manager.MyInfo?.Invoke()?.RefreshProfileImage();
    public void MarkRefreshed() => Refreshed = true;
}

/// <summary>
/// CUgcViewerGuildMark (ugcviewerequip.cpp:1250-1320): the guild mark shows on the guild window.
/// <list type="bullet">
/// <item>vfunc_3 (@0x1418a1c10) needs the current upload, a local player, a guild, the file on disk and a thumbnail path; the
/// upload's file becomes it, then the guild window (0x4e4f) SetGuildMarkIfOpen(thumbnail path); no window gives false.</item>
/// <item>vfunc_4 (@0x1418a1ee0): the window's SetOwnGuildMark; vfunc_5: m_bRefreshed; vfunc_9: 0x6b; vfunc_10: the guild id;
/// vfunc_6 (@0x1418a2000): CUgcGuildMarkProxy::Write, the guild id alone.</item>
/// </list>
/// </summary>
public sealed class GuildMarkUploadViewer : IUgcViewer
{
    readonly UgcManager manager;
    public GuildMarkUploadViewer(UgcManager manager, long guildId) { this.manager = manager; GuildId = guildId; }

    /// <summary>m_mark.m_nGuildId.</summary>
    public long GuildId { get; }
    public bool Refreshed { get; private set; }
    public bool HasContent => false;
    public long Value => GuildId;
    public int Id => 0x6b;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (file == null || ctrl == null || !manager.HasLocalPlayer() || manager.GuildId() == 0) return false;
        if (!manager.Files.Exists(file.Path) || file.ThumbnailPath.Length == 0) return false;
        ctrl.File = file;
        if (manager.GuildDialog() is not { } guild) return false;
        guild.SetGuildMarkIfOpen(file.ThumbnailPath);
        return true;
    }

    public void Restore() => manager.GuildDialog()?.SetOwnGuildMark();
    public void MarkRefreshed() => Refreshed = true;
}

/// <summary>
/// CUgcViewerGuildPoster (ugcviewerequip.cpp:957-1042): the picked picture previews on the guild house poster clicked.
/// <list type="bullet">
/// <item>vfunc_3 (@0x1418a21e0) needs a file, the current upload, a local player, a guild, the file on disk and a thumbnail
/// path; the upload's file becomes it, then FindProp(the object name) as a poster draws the thumbnail (FUN_141403180).
/// No such poster still gives true.</item>
/// <item>vfunc_4 (@0x1418a2520): that poster's UpdatePoster(1); vfunc_5: m_bRefreshed; vfunc_9: 0x6b; vfunc_6 (@0x1418a26b0):
/// CUgcGuildPosterProxy::Write, the guild id and the poster index. vfunc_10 is the base's 0.</item>
/// </list>
/// </summary>
public sealed class GuildPosterUploadViewer : IUgcViewer
{
    readonly UgcManager manager;
    public GuildPosterUploadViewer(UgcManager manager, long guildId, string name, int index)
    { this.manager = manager; GuildId = guildId; Name = name ?? ""; Index = index; }

    /// <summary>m_poster.m_nGuildId.</summary>
    public long GuildId { get; }
    /// <summary>m_poster.m_strName: the poster object's name.</summary>
    public string Name { get; }
    /// <summary>m_poster's index: the object's house poster id.</summary>
    public int Index { get; }
    public bool Refreshed { get; private set; }
    public bool HasContent => false;
    public long Value => 0;
    public int Id => 0x6b;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (file == null || ctrl == null || !manager.HasLocalPlayer() || manager.GuildId() == 0) return false;
        if (!manager.Files.Exists(file.Path) || file.ThumbnailPath.Length == 0) return false;
        ctrl.File = file;
        manager.GuildPosterPreview?.Invoke(Name, file.ThumbnailPath);
        return true;
    }

    public void Restore() => manager.GuildPosterRestore?.Invoke(Name);
    public void MarkRefreshed() => Refreshed = true;
}

/// <summary>
/// CUgcViewerWeddingProfile (ugcviewerequip.cpp:788-865, 1327): the wedding profile picture previews on the married
/// couple window (0x4f8c).
/// <list type="bullet">
/// <item>vfunc_3 (@0x1418a16b0) needs a file, current upload, local player, wedding proxy state 2 (married), the file
/// on disk and a thumbnail path; stores the file on the upload and calls UIWeddingDialog::SetProfile(thumbnail path).</item>
/// <item>vfunc_4 (@0x1418a1970): UIWeddingDialog::SetOwnProfile; vfunc_5: m_bRefreshed; vfunc_9: 0xaa; vfunc_10: character id.</item>
/// </list>
/// </summary>
public sealed class WeddingProfileUploadViewer : IUgcViewer
{
    readonly UgcManager manager;
    public WeddingProfileUploadViewer(UgcManager manager, UgcUser user) { this.manager = manager; User = user; }

    public UgcUser User { get; }
    public bool Refreshed { get; private set; }
    public bool HasContent => false;
    public long Value => User.CharacterId;
    /// <summary>vfunc_9 (@0x1418a1b30): 0xaa.</summary>
    public int Id => 0xaa;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (file == null || ctrl == null || !manager.HasLocalPlayer()) return false;
        if (manager.WeddingProxyState() != 2) return false;
        if (!manager.Files.Exists(file.Path) || file.ThumbnailPath.Length == 0) return false;
        ctrl.File = file;
        if (manager.WeddingDialog?.Invoke() is not { } dlg) return false;
        dlg.SetProfile(file.ThumbnailPath);
        return true;
    }

    public void Restore() => manager.WeddingDialog?.Invoke()?.SetOwnProfile();
    public void MarkRefreshed() => Refreshed = true;
}

/// <summary>
/// CUgcViewerBanner (ugcviewerequip.cpp:600-705): previews a banner image on its world banner entity and holds
/// the pre-reserved hour slots (<c>m_post.m_reserves</c>) sent in <see cref="Ms2.Net.Packets.UgcBannerUploadRequest"/>.
/// </summary>
public sealed class BannerUploadViewer : IUgcViewer
{
    readonly UgcManager manager;
    public BannerUploadViewer(UgcManager manager, int bannerId) { this.manager = manager; BannerId = bannerId; }

    /// <summary>m_post.m_nBannerId (ugcviewerequip.cpp:690).</summary>
    public int BannerId { get; }
    /// <summary>m_post.m_reserves populated by UIUGCBannerDialog::FUN_141b35540 (uiugcbannerdialog.cpp:518-523).</summary>
    public List<Ms2.Net.Packets.UgcBannerReserveSlot> Reserves { get; } = new();
    public bool Refreshed { get; private set; }
    public bool HasContent => false;
    /// <summary>vfunc_10 (ugcviewerequip.cpp:1287): the banner id as an unsigned value.</summary>
    public long Value => (uint)BannerId;
    /// <summary>CUgcViewerBanner::vfunc_9 (@0x1418a0f20, ugcviewerequip.cpp:680-686): the banner's m_nSize (0x80 unless the
    /// table gives one), 0 for an unknown banner.</summary>
    public int TextureSize => manager.GameTables.FieldBanners.GetBanner(BannerId)?.Size ?? 0;

    public bool Preview(UgcUploadFile file)
    {
        var ctrl = manager.Current;
        if (file == null || ctrl == null || !manager.HasLocalPlayer()) return false;
        if (!manager.Files.Exists(file.Path) || file.ThumbnailPath.Length == 0) return false;
        // CUgcViewerBanner::vfunc_3 (@0x1418a0580, ugcviewerequip.cpp:574-591): no texture gives 0 and leaves the upload's file as it was
        if (manager.BannerPreview?.Invoke(BannerId, file.Path) != true) return false;
        ctrl.File = file;
        return true;
    }

    public void Restore() => manager.BannerRestore?.Invoke(BannerId);

    /// <summary>CUgcViewerBanner::vfunc_1 (@0x1418a02f0, ugcviewerequip.cpp:540-559): the refresh mark, then, with the banner in the
    /// field and a local player, a player farther from it than RegistUgcDistanceClose closes the upload window
    /// (<see cref="UgcManager.SetInitialized"/>).</summary>
    public void MarkRefreshed()
    {
        Refreshed = true;
        if (manager.BannerPosition(BannerId) is not { } banner || manager.OwnPosition() is not { } own) return;
        if (System.Numerics.Vector3.Distance(own, banner) > manager.GameTables.RegistUgcDistanceClose) manager.SetInitialized();
    }
}

/// <summary>
/// CUgcUploadCtrl: one upload, its kind, dialog, picked file and viewer, and m_upload (the type, uid, name, the
/// answer's path) with m_strResult, the file PrepareUpload chose to post.
/// </summary>
public sealed class UgcUploadCtrl
{
    public int Kind { get; set; }
    public int Dialog { get; set; }
    public UgcUploadFile File { get; set; }
    public IUgcViewer Viewer { get; set; }
    public UgcUser User { get; set; }
    /// <summary>m_upload.m_nType: 1 while a prepared upload is out.</summary>
    public int UploadType { get; set; }
    public long Uid { get; set; }
    public string Name { get; set; } = "";
    /// <summary>m_upload.m_strPath: the web host's answer text.</summary>
    public string Path { get; set; } = "";
    /// <summary>m_strResult: the file to post.</summary>
    public string Result { get; set; } = "";
    /// <summary>m_itemUid: the item this upload edits, an item's or a blueprint's (0 for a new one).</summary>
    public long ItemUid { get; set; }
    /// <summary>m_spImage (CUgcUploadCtrl::GetImage @0x1418a4100): chained 48x48 icon upload (kind 0xc9 item, 0xd1 blueprint)
    /// built by FUN_1418a3db0 (ugcviewerequip.cpp:1528) and posted before this upload by UploadPendingUgc (soapclient.cpp:108).</summary>
    public UgcUploadCtrl ChainedImage { get; set; }

    /// <summary>
    /// PrepareUpload(uid) (@0x1418a3b80, ugcviewerequip.cpp:1484) for kinds 5 and 6 (parameterless overload kept for callers
    /// that do not supply <see cref="IUgcFiles"/>).
    /// </summary>
    public int PrepareUpload() => PrepareUpload(null, null, false);

    /// <summary>
    /// PrepareUpload(uid) (@0x1418a3b80, ugcviewerequip.cpp:1484): PrepareUploadByKind (@0x1418a3c20), then FUN_1418a3db0
    /// (@0x1418a3db0, :1528) to attach the chained 48x48 icon upload when the capture file exists on disk.
    /// </summary>
    public int PrepareUpload(IUgcFiles files, string captureFile, bool isCn = false)
    {
        ChainedImage = null;
        int r = PrepareUploadByKind(files, isCn);
        if (r != 0) return r;
        PrepareChainedIcon(files, captureFile);
        return 0;
    }

    /// <summary>
    /// PrepareUploadByKind (@0x1418a3c20, ugcviewerequip.cpp:1501):
    /// <list type="bullet">
    /// <item>Kinds 1, 2, 3, 7 (FUN_1418a4470 @0x1418a4470): ConvertTexture (the viewer's size as a DXT5 .dds, or PNG on CN) then CUgcCompress::Compress (.m2u) and delete temp .dds.</item>
    /// <item>Kind 9 (FUN_1418a4780 @0x1418a4780): ConvertBanner (fit 384x240 RGBA8 .png).</item>
    /// <item>Kinds 0xc9, 0xd1 (FUN_1418a4690 @0x1418a4690): ConvertIcon (48x48 RGBA8 .png).</item>
    /// <item>Kinds 5, 6, 8, 10 (FUN_1418a43d0 @0x1418a43d0): the 107x107 thumbnail path.</item>
    /// </list>
    /// </summary>
    public int PrepareUploadByKind(IUgcFiles files, bool isCn = false)
    {
        switch (Kind)
        {
            case UgcManager.ProfileKind:
            case UgcManager.GuildMarkKind:
            case UgcManager.GuildPosterKind:
            case UgcManager.WeddingProfileKind:
                if (File == null) return 0xb;
                Result = File.ThumbnailDir;
                return 0;
            case 1:
            case 2:
            case UgcManager.BannerKind:
            case 7:
            {
                if (File == null) return 0xb;
                if (files == null) return 0xd;
                // m_spViewer->vfunc_9() (:1592): IUgcViewer::vfunc_9 (@0x1418a71a0, ugcviewerequip.cpp:1364) 0x200, a banner
                // viewer its banner's own size
                int size = Viewer?.TextureSize ?? UgcUploadFormat.ItemTextureSize;
                string ddsPath = UgcManager.UploadDdsPath;
                int r = files.ConvertTexture(File.Path, ddsPath, size, isCn);
                if (r != 0) return r;
                string m2uPath = UgcManager.UploadM2uPath;
                r = files.CompressM2u(ddsPath, m2uPath);
                files.Delete(ddsPath);
                if (r != 0) return r;
                Result = m2uPath;
                return 0;
            }
            case UgcManager.BlueprintKind:
            {
                if (File == null) return 0xb;
                if (files == null) return 0xd;
                string dst = UgcManager.ConvertFolder + "\\" + File.Title + ".png";   // FUN_14102a720 (ugcimagepath.cpp:638)
                int r = files.ConvertBanner(File.Path, dst, UgcUploadFormat.BannerMaxWidth, UgcUploadFormat.BannerMaxHeight);
                if (r != 0) return r;
                Result = dst;
                return 0;
            }
            case UgcManager.ItemIconKind:
            case UgcManager.BlueprintIconKind:
            {
                if (File == null) return 0xb;
                if (files == null) return 0xd;
                string dst = UgcManager.UploadIconPath;   // GetUploadIconPath (ugcimagepath.cpp:615)
                int r = files.ConvertIcon(File.Path, dst, UgcUploadFormat.IconSize);
                if (r != 0) return r;
                Result = dst;
                return 0;
            }
            default:
                return 0xd;
        }
    }

    /// <summary>FUN_1418a3db0 (@0x1418a3db0, ugcviewerequip.cpp:1528): for kinds 1, 2, 7, 9, when the icon capture file exists,
    /// builds the chained icon upload (0xd1 for blueprint, 0xc9 for item) and prepares its 48x48 PNG.</summary>
    void PrepareChainedIcon(IUgcFiles files, string captureFile)
    {
        if (Kind is not (1 or 2 or 7 or UgcManager.BlueprintKind)) return;
        if (files == null || string.IsNullOrEmpty(captureFile) || !files.Exists(captureFile)) return;
        var iconFile = new UgcUploadFile();
        iconFile.Set(captureFile, "upload_i.png", 0, 0);
        var chained = new UgcUploadCtrl
        {
            Kind = Kind == UgcManager.BlueprintKind ? UgcManager.BlueprintIconKind : UgcManager.ItemIconKind,
            User = User,
            Uid = Uid,
            Name = Name,
            UploadType = UploadType,
            File = iconFile,
            Viewer = Viewer,
        };
        if (chained.PrepareUploadByKind(files, false) == 0) ChainedImage = chained;
    }
}

/// <summary>Result of preparing a UGC upload (staged upload path, optional chained 48x48 icon upload, and client result code).</summary>
public readonly record struct UgcPrepareOutcome(int Result, string StagedPath, UgcUploadCtrl ChainedImage);

/// <summary>
/// CUgcManager's uploads (ugcmanager_4.cpp): the current upload, its folder's image files (m_files), the preview, the
/// upload through CSoapClient::UploadPendingUgc (soapclient.cpp:99) and its answer (FUN_141882d80).
/// The client's upload is synchronous; here <see cref="Post"/> answers later and the rest runs then.
/// </summary>
public sealed class UgcManager
{
    public const int ProfileKind = 5;
    /// <summary>The banner upload's kind (OpenBannerUpload's SetKind(3), ugcmanager_4.cpp:716).</summary>
    public const int BannerKind = 3;
    /// <summary>The guild mark upload's kind (OpenGuildMarkUpload's SetKind(6)).</summary>
    public const int GuildMarkKind = 6;
    /// <summary>The guild poster upload's kind (OpenGuildPosterUpload's SetKind(8), ugcmanager_4.cpp:850).</summary>
    public const int GuildPosterKind = 8;
    /// <summary>The wedding profile upload's kind (OpenWeddingProfileUpload's SetKind(10), ugcmanager_4.cpp:792).</summary>
    public const int WeddingProfileKind = 10;
    public const int UploadDialogId = 0x4e56;
    /// <summary>UIUGCBannerDialog's UI id (uiugcbannerdialog.h:49, vfunc_48 = 0x4e70).</summary>
    public const int BannerDialogId = 0x4e70;
    /// <summary>The equip / cube / mount upload's dialog (UIUGCItemEditDialog, eUI_4e69).</summary>
    public const int EquipDialogId = 0x4e69;
    /// <summary>UIItemBlueprintCreateDialog's UI id.</summary>
    public const int BlueprintDialogId = 0x4f7b;
    /// <summary>The blueprint upload kind (the upload dialog's m_188 9; its icon file is kind 0xd1 on the viewer's image).</summary>
    public const int BlueprintKind = 9;
    /// <summary>Chained 48x48 icon upload kinds (FUN_1418a3db0, ugcviewerequip.cpp:1540): 0xc9 item, 0xd1 blueprint.</summary>
    public const int ItemIconKind = 0xc9, BlueprintIconKind = 0xd1;
    /// <summary>The feature table's id 0xe9 (the blueprint create dialog's upload).</summary>
    public const int BlueprintFeature = 0xe9;
    /// <summary>FUN_141026920(3 / 5): the image folder of the banner and profile kinds.</summary>
    public const string ImageFolder = @".\Custom\Image";
    /// <summary>FUN_141026920(10) (stringidinterface.cpp:269): the wedding profile image folder.</summary>
    public const string WeddingProfileFolder = @".\Custom\WeddingProfile";
    public const string ThumbnailFolder = @".\Custom\Thumbnail";
    /// <summary>GetUploadDdsPath / GetUploadM2uPath / GetUploadIconPath (ugcimagepath.cpp:607-649): the conversion staging folder.</summary>
    public const string ConvertFolder = @".\Custom\Convert";
    public const string UploadDdsPath = @".\Custom\Convert\upload.dds";
    public const string UploadM2uPath = @".\Custom\Convert\upload.m2u";
    public const string UploadIconPath = @".\Custom\Convert\upload_i.png";
    /// <summary>ConvertThumbnail's size.</summary>
    public const int ThumbnailSize = 107;
    /// <summary>The extensions the scan takes (m_extensions).</summary>
    static readonly string[] Extensions = { ".dds", ".png", ".jpg" };
    /// <summary>AddImage's open-file filter.</summary>
    public const string ImageFilter = "Image Files (*.dds, *.png, *.jpg)";

    public UgcManager(IUgcFiles files, GameTables tables)
    {
        Files = files;
        Tables = tables;
        BannerPictures = new UgcBannerPictures(tables?.FieldBanners);
        Samples = new UgcSampleDesigns(files, () => Tables?.DataPacks);
    }

    /// <summary>The banner registrations and the pictures on the field's banner objects.</summary>
    public UgcBannerPictures BannerPictures { get; }

    /// <summary>The sample designs in the design folders.</summary>
    public UgcSampleDesigns Samples { get; }

    public IUgcFiles Files { get; }
    GameTables Tables { get; }

    /// <summary>GetMode (Ugc mode 0x16).</summary>
    public Func<int> Mode = () => 0;
    /// <summary>GetCurrentUpload.</summary>
    public UgcUploadCtrl Current { get; private set; }
    /// <summary>CUgcManager::OnItemLookChanged (@0x14188e5b0, ugcmanager_4.cpp:3663-3664): forwards itemUid to the
    /// current upload's viewer (m_spViewer->vfunc_12) when an upload is active.</summary>
    public void OnItemLookChanged(long itemUid) => Current?.Viewer?.SetItemUid(itemUid);
    /// <summary>The upload lock (LockForUpload / UnlockUpload).</summary>
    public bool Locked { get; private set; }

    /// <summary>How long a locked upload whose window is closed waits for the server's next answer (Mode 2 or Mode 4).</summary>
    public const long AnswerWaitMs = 10_000;
    /// <summary>A running clock in ms (never set back).</summary>
    public Func<long> Clock = () => Environment.TickCount64;
    /// <summary><see cref="Clock"/> when the last request that the server answers went out (Mode 1, Mode 3).</summary>
    long askedAt;

    /// <summary>A post is out (<see cref="Post"/> has not answered yet).</summary>
    bool posting;
    /// <summary>Incremented whenever an upload is unlocked, cancelled, or closed so stale async callbacks are dropped.</summary>
    int uploadGen;
    /// <summary>m_bInit: set by SetInitialized (@0x14187f1f0) during a frame's preview refresh, closing the dialog.</summary>
    bool initialized;

    readonly List<UgcUploadFile> files = new();

    // ---- the host ---------------------------------------------------------------------------------------------------

    /// <summary>FUN_141275260(id, 1, 1): a system notice of common string id.</summary>
    public Action<int> CommonNotice;
    /// <summary>ShowSystemNotice(text).</summary>
    public Action<string> Notice;
    /// <summary>CUIService::FUN_141add1f0 = ShowLackMeratAsk (uiservice.cpp:1101).</summary>
    public Action LackMeratAsk;
    /// <summary>A box of common string id (FUN_140d73bc0), with the listener and tag; null listener = none.</summary>
    public Action<int, IMessageBoxListener, string> Box;
    /// <summary>A box of a text (CommonByKey / FormatStringId).</summary>
    public Action<string> TextBox;
    /// <summary>CBlockManager::FindBlockedAction(action) found a live block.</summary>
    public Func<int, bool> ActionBlocked = _ => false;
    /// <summary>FUN_140a30ad0(FindBlockedAction(action), action, 0): the plain box of the block's action message.</summary>
    public Action<int> BlockBox = _ => { };
    /// <summary>The block of an action: GetStringCommon(0x446) + FUN_140a2fcd0(start, expiry), the 0x7a result's chat line
    /// (FUN_1412751b0(text, 0x14)); null when the action is not blocked.</summary>
    public Func<int, string> BlockSpanLine = _ => null;
    /// <summary>A system chat line (FUN_1412751b0(text, 0x14)).</summary>
    public Action<string> ChatLine = _ => { };
    /// <summary>FindBlockedAction(action) then ShowBlockNotice(block, action, listener): true (the notice shown) when blocked.</summary>
    public Func<int, IMessageBoxListener, bool> BlockNotice = (_, _) => false;

    /// <summary>The upload block (FindBlockedAction(3)) without a notice (StartUpload's 0x7a).</summary>
    bool UploadBlocked() => ActionBlocked(UploadAction);
    /// <summary>FindBlockedAction(action), then FUN_140a30ad0's box: true when blocked.</summary>
    bool BlockedWithBox(int action)
    {
        if (!ActionBlocked(action)) return false;
        BlockBox(action);
        return true;
    }
    /// <summary>The upload action (3), the guild mark (8), the banner (5).</summary>
    public const int UploadAction = 3, GuildMarkAction = 8, BannerAction = 5;
    /// <summary>FindDialog(id): open and not closed.</summary>
    public Func<int, bool> DialogOpen = _ => false;
    public Action<int> CloseDialog;
    public Action<int> ToggleDialog;
    /// <summary>The open upload dialog (FindDialog(0x4e56) as UIUGCImageUploadDialog).</summary>
    public Func<UgcImageUploadController> UploadDialog = () => null;
    /// <summary>The open banner dialog (FindDialog(0x4e70) as UIUGCBannerDialog).</summary>
    public Func<UgcBannerDialogController> BannerDialog = () => null;
    /// <summary>The open blueprint create dialog (FindObject(0x4f7b)), null when it is not up.</summary>
    public Func<UgcBlueprintCreateDialogController> BlueprintDialog = () => null;
    /// <summary>The open item design dialog (GetUGCItemEditDialog(0x4e69)), null when it is not up.</summary>
    public Func<UgcItemEditDialogController> ItemEditDialog = () => null;
    /// <summary>The feature table's id <see cref="BlueprintFeature"/> is on for this client's data.</summary>
    public Func<bool> BlueprintFeatureOn = () => true;
    /// <summary>FindMyInfoDialog(0x2711), null when it is not up.</summary>
    public Func<MyInfoController> MyInfo;
    public Func<bool> HasLocalPlayer = () => false;
    /// <summary>The scene is the field (0x620000c).</summary>
    public Func<bool> InField = () => false;
    /// <summary>DAT_143ab2830 / DAT_143ab2820 / DAT_143ab2828.</summary>
    public Func<UgcUser> User = () => default;
    /// <summary>
    /// CSoapClient::UploadUgcFile in SOAP mode 2: the body posted to urq.aspx; the answer's text (the code is not read by
    /// UploadPendingUgc). False when the client is not in SOAP mode 2 (UploadPendingUgc's "NoUploadWithSoap", 1).
    /// </summary>
    public Func<byte[], Action<string>, bool> Post = (_, _) => false;
    /// <summary>SendUGCMode11(key): the profile picture's key to the game server.</summary>
    public Action<string> SendProfileKey;
    /// <summary>SendUGCMode12(key) (@0x141883780, ugcmanager_4.cpp:1525): the wedding profile picture's key to the game server.</summary>
    public Action<string> SendWeddingProfileKey;
    /// <summary>IsWeddingEnabled (weddingproxy.cpp:474): feature 0x104, gates OpenWeddingProfileUpload.</summary>
    public Func<bool> WeddingEnabled = () => true;
    /// <summary>WeddingManager::GetWeddingProxy()->m_nState: must be 2 (married) to preview wedding profile.</summary>
    public Func<int> WeddingProxyState = () => 0;
    /// <summary>UIWeddingDialog (0x4f8c) when open, else null.</summary>
    public Func<WeddingDialogController> WeddingDialog;
    /// <summary>Optional off-thread file reader for <see cref="UploadPending"/> so large files never block the main thread.
    /// When null, reads synchronously via <see cref="IUgcFiles.Read"/>.</summary>
    public Action<string, Action<byte[]>> ReadFileAsync;
    /// <summary>Optional off-thread upload preparer (PrepareUploadByKind + PrepareChainedIcon) so 512x512 DXT5 encoding
    /// never blocks the main thread; delivers the client result code and staged paths on the main thread. When null,
    /// <see cref="UgcUploadCtrl.PrepareUpload(IUgcFiles, string, bool)"/> runs synchronously.</summary>
    public Action<UgcUploadCtrl, string, bool, Action<UgcPrepareOutcome>> PrepareUploadAsync;
    /// <summary>SendUGCMode0: the upload failed.</summary>
    public Action SendUploadFailed;
    /// <summary>UICharacterListDialog(0x4ef1).FUN_1418ed4e0(character id, key): the lobby's upload.</summary>
    public Action<long, string> LobbyProfile;
    /// <summary>CGuildManager::GetGuildId: the own guild, 0 for none.</summary>
    public Func<long> GuildId = () => 0;
    /// <summary>The guild window (0x4e4f) the guild mark viewer shows on, or null.</summary>
    public Func<GuildDialogController> GuildDialog = () => null;
    /// <summary>The guild poster viewer's preview: FindProp(name) as a poster draws the thumbnail path.</summary>
    public Action<string, string> GuildPosterPreview;
    /// <summary>The guild poster viewer's restore: FindProp(name) as a poster, UpdatePoster(1).</summary>
    public Action<string> GuildPosterRestore;
    /// <summary>SendUGCMode1 (@0x141883170): the upload asked of the game server first.</summary>
    public Action<UgcUploadCtrl> SendUpload;
    /// <summary>SendUGCMode3 (@0x1418832a0): the posted upload confirmed to the game server.</summary>
    public Action<UgcUploadCtrl> SendConfirm;
    /// <summary>Cancels any in-flight HTTP upload posts (bound to ProfileImageService.CancelUploads on the host).</summary>
    public Action CancelPosts;
    /// <summary>The picture format of the CN client's uploads for ConvertTexture (FUN_1418a4470, ugcviewerequip.cpp:1595). Never set
    /// by the game, with the Chinese files too: the format is the server's, and every server this client talks to takes the
    /// Korean client's.</summary>
    public Func<bool> IsRegionCn = () => false;
    /// <summary>FindItemByUid (g_143ab2a90): the bag item ResponseCube 0x3f made (FUN_14188ff10, ugcmanager_4.cpp:3931), or null.</summary>
    public Func<long, Ms2.Net.Packets.EquipItem> FindItem = _ => null;
    /// <summary>CommonResource UGC_ICON_CAPTURE_FILE_FULL_PATH (commonresource.cpp:108), defaulting to <see cref="UploadIconPath"/>.</summary>
    public string CaptureFilePath =>
        Tables?.CommonResource("UGC_ICON_CAPTURE_FILE_FULL_PATH") is { Length: > 0 } p ? p : UploadIconPath;
    /// <summary>Ours: the bag's redraw of one item uid (the item book's Changed), so its slot and tooltip pick up a new icon
    /// name; unset, nothing.</summary>
    public Action<long> ItemIconChanged;

    /// <summary>CItem::SetName (@0x140529fd0, item.cpp:969) from the design dialogs' result boxes (uiugcitemeditdialog.cpp:2002,
    /// :2117; uiitemblueprintcreatedialog.cpp:5315, :5447): the made item's icon name, which lives on the bag record so every view
    /// of the item draws it, then the bag's redraw of the item.</summary>
    public void SetItemIconName(Ms2.Ui.Items.Item item, string name)
    {
        if (item == null) return;
        item.IconName = name;
        ItemIconChanged?.Invoke(item.Uid);
    }
    /// <summary>SaveBufferToFileW(path, D3DXIFF_PNG, target, rect, 0): the back buffer's left, top, right, bottom written as a
    /// PNG at the client path; false when it is not written.</summary>
    public Func<string, int, int, int, int, bool> SaveBuffer = (_, _, _, _, _) => false;
    /// <summary>Preview/restore hooks for <see cref="BannerUploadViewer"/> (world banner decal texture). The preview answers
    /// whether the picked file is a picture that loads.</summary>
    public Func<int, string, bool> BannerPreview;
    public Action<int> BannerRestore;
    /// <summary>WorldService::FindUgcBanner's position (client space); null when the field has no such banner.</summary>
    public Func<int, System.Numerics.Vector3?> BannerPosition = _ => null;
    /// <summary>The local player's position (client space, the feet); null without one.</summary>
    public Func<System.Numerics.Vector3?> OwnPosition = () => null;
    /// <summary>Opens a banner web URL (OpenBannerUpload rolling banner or ad == 2 webOpenURL, ugcmanager_4.cpp:693, 712).</summary>
    public Action<string> OpenWebUrl;
    /// <summary>CUgcManager::FUN_141883400 (ugcmanager_4.cpp:1488): sends UgcBannerReserveRequest (mode 0x13).</summary>
    public Action<Ms2.Net.Packets.UgcBannerReserveRequest> SendBannerReserve;
    /// <summary>FUN_1418ff110(payType, amount, true) (uicommon.cpp:1160): whether the player can afford the banner price; a
    /// shortfall shows the lack message itself (merat: ShowLackMeratAsk).</summary>
    public Func<int, long, bool> CanPay = (_, _) => true;
    /// <summary>FUN_1418fec00(payType, amount, false) (uicommon.cpp:926): the banner price as the number with the currency's icon
    /// (FUN_1418fec90's s_common_payment, uicommon.cpp:912-922); pay type 10 shows the red merat icon only with feature 0x43.</summary>
    public string FormatPrice(int payType, long amount) =>
        Ms2.Ui.Shop.ShopController.FormatCurrencyPrice(Tables, FeatureEnabled(Feature.RedMerat), payType, amount);
    /// <summary>Local player's character name (PCBase::vfunc_77, ugcmanager_4.cpp:2584).</summary>
    public Func<string> PlayerName = () => "";
    /// <summary>Feature flag check (CFeatureManager::IsFeatureEnabled; feature 99 = RedMeratUGCBanner).</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>Day-of-week name (FUN_140b8e760, 0 = Sunday .. 6 = Saturday) for Unk_DateParts::GetDateText.</summary>
    public Func<int, string> WeekdayName = dow => dow switch
    {
        0 => "Sun", 1 => "Mon", 2 => "Tue", 3 => "Wed", 4 => "Thu", 5 => "Fri", 6 => "Sat", _ => "",
    };
    /// <summary>Server unix timestamp in seconds (GetServerTime).</summary>
    public Func<long> ServerTime;
    /// <summary>CUgcManager::IsReserveChanged / SetReserveChanged (uiugcbannerdialog.cpp:228-232).</summary>
    public bool ReserveChanged { get; set; }
    /// <summary>The tables backing banner lookups and constants.</summary>
    public GameTables GameTables => Tables;

    readonly Dictionary<int, Dictionary<ulong, (string Name, byte State)>> bannerReserves = new();
    /// <summary>CUgcManager::GetRegistBanner (uipartydialog.cpp:3821): the kept registration for <paramref name="bannerId"/>, or null.</summary>
    public Ms2.Net.Packets.UgcRegistBanner GetRegisteredBanner(int bannerId) => BannerPictures.Registered(bannerId);

    /// <summary>BlindManager::IsBlockedId(2, uid): a wall poster upload the player blinded from a report.</summary>
    public Func<ulong, bool> BannerBlinded
    {
        get => BannerPictures.Blinded;
        set => BannerPictures.Blinded = value;
    }

    /// <summary>Applies inbound banner packets (modes 0x12, 0x07, 0x08, 0x06, 0x14, 0x00; ugcmanager_4.cpp:2720-2785).</summary>
    public void ApplyBannerPacket(Ms2.Net.Packets.UgcMessage message)
    {
        switch (message)
        {
            case Ms2.Net.Packets.UgcBannersLoaded loaded:
                BannerPictures.Loaded(loaded.RollingImages, loaded.Registrations);   // @0x14188eb30, :3720-3751
                foreach (var (id, hours) in loaded.Reservations) SetReserveBannerList((int)id, hours);
                break;
            case Ms2.Net.Packets.UgcBannerRegistration reg:
                BannerPictures.Register((int)reg.BannerId, reg.Banner);              // OnBannerRegistration, :3767
                break;
            case Ms2.Net.Packets.UgcReserveBannerList list:
                SetReserveBannerList((int)list.BannerId, list.Hours);
                break;
            case Ms2.Net.Packets.UgcReserveBannersConfirmed conf:
                ConfirmReserveBanners((int)conf.BannerId, conf.Keys);
                break;
            case Ms2.Net.Packets.UgcBannerPreReserve pre:
                OnBannerPreReserve(pre);
                break;
        }
    }

    /// <summary>FUN_1418885b0 (@0x1418885b0, ugcmanager_4.cpp:2382-2405): removes the banner's registration, so GetRegistBanner
    /// returns 0 and a right click on the banner opens no popup (uipartydialog.cpp:3821), and puts the default blind picture
    /// on the banner. UIReportDialog's OnSelectWallPoster calls it with the reported banner (uireportdialog.cpp:437-438).</summary>
    public void RemoveBanner(int bannerId) => BannerPictures.Remove(bannerId);

    /// <summary>A banner's reservations from the banners-loaded packet (@0x14188eb30, ugcmanager_4.cpp:3737-3749) or
    /// OnReserveBannerList (@0x14188f220, :3773-3787): RemoveReserveBanner (@0x141888d30, :2509) drops the banner's list,
    /// then AddReserveBanner (@0x1418889d0, :2440-2458) adds each hour whose key is not in yet (the first entry of a key
    /// stays).</summary>
    public void SetReserveBannerList(int bannerId, IReadOnlyList<Ms2.Net.Packets.UgcReserveBannerEntry> entries)
    {
        var map = new Dictionary<ulong, (string Name, byte State)>();
        if (entries != null)
            foreach (var e in entries) map.TryAdd(e.Key, (e.Name ?? "", e.State));
        bannerReserves[bannerId] = map;
        ReserveChanged = true;
    }

    /// <summary>OnReserveBannersConfirmed (@0x14188f350, ugcmanager_4.cpp:3790-3803) into SetReserveBannerState
    /// (@0x141888af0, :2462-2481): a banner with a reservation list marks each listed hour it holds as confirmed (state 1);
    /// a key it does not hold is not added. The reserve change flag is set once the banner has a list.</summary>
    public void ConfirmReserveBanners(int bannerId, IReadOnlyList<ulong> keys)
    {
        if (!bannerReserves.TryGetValue(bannerId, out var map) || keys == null) return;
        foreach (ulong k in keys)
            if (map.TryGetValue(k, out var cur)) map[k] = (cur.Name, 1);
        ReserveChanged = true;
    }

    /// <summary>GetReserveBannerHours(bannerId, date): returns hour -> (name, state) for one YYYYMMDD day.</summary>
    public Dictionary<int, (string Name, byte State)> GetReserveBannerHours(int bannerId, int date)
    {
        var result = new Dictionary<int, (string, byte)>();
        if (!bannerReserves.TryGetValue(bannerId, out var map)) return result;
        for (int h = 0; h < 24; h++)
        {
            ulong key = UgcReserveDate.PackKey(date, h);
            if (map.TryGetValue(key, out var info)) result[h] = info;
        }
        return result;
    }

    /// <summary>CUgcManager::FindRollingImageByBanner (ugcmanager_4.cpp:3250): active (Active == 1) rolling banner matching bannerId.</summary>
    public Ms2.Net.Packets.UgcBannerRollingImage FindRollingBanner(int bannerId) => BannerPictures.FindRolling(bannerId);

    /// <summary>
    /// CUgcManager::OpenBannerUpload (@0x14187f590, ugcmanager_4.cpp:670-730):
    /// mode 1 -> notice 0x2e7; checks banner table &amp; field match; rolling banner web URL -> OpenWebUrl;
    /// admin banner &amp; level &lt; 50 -> notice 0x2e6; blocked action 5 -> stop; ad == 2 with webOpenURL -> OpenWebUrl;
    /// else opens exclusive dialog 0x4e70 (ad == 1) or 0x4e56 (ad == 0) with a <see cref="BannerUploadViewer"/>.
    /// </summary>
    public bool OpenBannerUpload(int bannerId, int fieldId, int playerLevel)
    {
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return false; }
        var banner = Tables.FieldBanners.GetBanner(bannerId);
        if (banner == null || banner.Field != fieldId) return false;
        var rolling = FindRollingBanner(bannerId);
        if (rolling != null && !string.IsNullOrEmpty(rolling.WebUrl))
        {
            OpenWebUrl?.Invoke(rolling.WebUrl);
            return true;
        }
        if (banner.Admin && playerLevel < 50) { CommonNotice?.Invoke(0x2e6); return false; }
        if (BlockedWithBox(BannerAction)) return false;   // ugcmanager_4.cpp:701
        if (banner.Ad == 2 && !string.IsNullOrEmpty(banner.WebOpenUrl))
        {
            OpenWebUrl?.Invoke(banner.WebOpenUrl);
            return true;
        }
        int dialog = banner.Ad == 1 ? BannerDialogId : banner.Ad == 0 ? UploadDialogId : 0;
        if (dialog == 0) return false;
        if (Locked || DialogOpen(dialog)) return false;   // SetCurrentUpload
        if (dialog != UploadDialogId) CloseDialog?.Invoke(UploadDialogId);
        if (dialog != EquipDialogId) CloseDialog?.Invoke(EquipDialogId);
        if (dialog != BannerDialogId) CloseDialog?.Invoke(BannerDialogId);
        var ctrl = new UgcUploadCtrl { Kind = BannerKind, User = User(), Dialog = dialog };
        ctrl.Viewer = new BannerUploadViewer(this, bannerId);
        if (!SetCurrentUpload(ctrl)) return false;
        ToggleDialog?.Invoke(dialog);
        return true;
    }

    /// <summary>CUgcManager::FUN_141883400 (@0x141883400, ugcmanager_4.cpp:1488-1522): sends mode 0x13 pre-reserve for ad banners.</summary>
    public bool ReserveBannerHours(IReadOnlyCollection<int> hours, int date)
    {
        var ctrl = Current;
        if (ctrl == null || ctrl.Kind != BannerKind || ctrl.Viewer is not BannerUploadViewer viewer) return false;
        // the dialog refuses no hours (0x2e4, uiugcbannerdialog.cpp:628-632); an upload already out would take the
        // 0x14's StartUpload as 4 after the server held the hours
        if (Locked || hours == null || hours.Count == 0) return false;
        var banner = Tables.FieldBanners.GetBanner(viewer.BannerId);
        if (banner == null || banner.Ad == 0) return false;
        var sorted = new List<int>(hours ?? Array.Empty<int>());
        sorted.Sort();
        SendBannerReserve?.Invoke(new Ms2.Net.Packets.UgcBannerReserveRequest(viewer.BannerId, ctrl.User.Type, date, sorted));
        return true;
    }

    /// <summary>
    /// CUgcManager::FUN_14188da70 (@0x14188da70, ugcmanager_4.cpp:3523-3550): mode 0x14 pre-reserve reply. No upload 0xd,
    /// an upload of another kind 0x5b, no open banner dialog 0x29, else the dialog's FUN_141b35540; a nonzero result goes to
    /// ShowUploadResult (OnUgc, ugcmanager_4.cpp:2732-2737).
    /// </summary>
    public int OnBannerPreReserve(Ms2.Net.Packets.UgcBannerPreReserve pre)
    {
        var ctrl = Current;
        int r;
        if (ctrl == null) return 0xd;
        if (pre == null || ctrl.Kind != BannerKind) r = 0x5b;
        else if (!DialogOpen(BannerDialogId) || BannerDialog() is not { } dlg) r = 0x29;
        else r = dlg.OnPreReserve(pre);
        if (r != 0) ShowUploadResult(r);
        return r;
    }

    /// <summary>
    /// CUgcManager::FUN_141888de0 (@0x141888de0, ugcmanager_4.cpp:2538-2590):
    /// builds the 24 AS rows for <c>buildTimeReserve</c> (state 0 free, 2 confirmed, 3 past, 4 pending; selected 0/1; name).
    /// </summary>
    public List<Dictionary<string, object>> BuildTimeReserveRows(int bannerId, int date, IReadOnlySet<int> selectedHours)
    {
        var arr = new List<Dictionary<string, object>>(24);
        if (!HasLocalPlayer()) return arr;
        long nowUnix = (ServerTime ?? Now)();
        var cutoff = UgcReserveDate.FromUnixSeconds(nowUnix, Tables.UgcBannerCheckTime);
        var reserved = GetReserveBannerHours(bannerId, date);
        string myName = PlayerName() ?? "";
        for (int hour = 0; hour < 24; hour++)
        {
            int state;
            string name;
            int selected = 0;
            if (reserved.TryGetValue(hour, out var info))
            {
                state = info.State == 0 ? 4 : info.State == 1 ? 2 : 0;
                name = info.Name;
            }
            else
            {
                state = 0;
                if (cutoff.Date == date)
                {
                    if (hour < cutoff.Hour) state = 3;
                }
                else if (cutoff.Date > date)
                {
                    state = 3;
                }
                if (state == 0 && selectedHours != null && selectedHours.Contains(hour))
                    selected = 1;
                name = myName;
            }
            arr.Add(new Dictionary<string, object>
            {
                ["state"] = state,
                ["selected"] = selected,
                ["name"] = name,
            });
        }
        return arr;
    }

    /// <summary>time(): the seconds the snapshot's name takes.</summary>
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // ---- opening ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// OpenProfileUpload (@0x14187fb30, ugcmanager_4.cpp:734): mode 1 gives notice 0x2e7; a blocked upload stops;
    /// OpenExclusiveUploadDialog(0x4e56) (@0x14188fdb0) stops when the dialog is up, else closes 0x4e69 and 0x4e70.
    /// Then the upload: a profile viewer for the user, kind 5, the dialog 0x4e56, toggled open.
    /// </summary>
    public void OpenProfileUpload()
    {
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return; }
        if (BlockedWithBox(UploadAction)) return;
        if (Locked || DialogOpen(UploadDialogId)) return;   // SetCurrentUpload
        CloseDialog?.Invoke(0x4e69);
        CloseDialog?.Invoke(0x4e70);
        var user = User();
        var ctrl = new UgcUploadCtrl { Kind = ProfileKind, User = user, Dialog = UploadDialogId };
        ctrl.Viewer = new ProfileUploadViewer(this, user);
        if (SetCurrentUpload(ctrl)) ToggleDialog?.Invoke(UploadDialogId);
    }

    /// <summary>
    /// OpenWeddingProfileUpload (@0x14187fd80, ugcmanager_4.cpp:768-798): mode 1 gives notice 0x2e7; blocked action 3
    /// stops; !IsWeddingEnabled stops; OpenExclusiveUploadDialog(0x4e56) stops when open, else closes 0x4e69 and 0x4e70.
    /// Creates kind 10 upload with <see cref="WeddingProfileUploadViewer"/> and toggles dialog 0x4e56.
    /// </summary>
    public void OpenWeddingProfileUpload()
    {
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return; }
        if (BlockedWithBox(UploadAction)) return;
        if (!WeddingEnabled()) return;
        if (Locked || DialogOpen(UploadDialogId)) return;   // SetCurrentUpload
        CloseDialog?.Invoke(EquipDialogId);
        CloseDialog?.Invoke(0x4e70);
        var user = User();
        var ctrl = new UgcUploadCtrl { Kind = WeddingProfileKind, User = user, Dialog = UploadDialogId };
        ctrl.Viewer = new WeddingProfileUploadViewer(this, user);
        if (SetCurrentUpload(ctrl)) ToggleDialog?.Invoke(UploadDialogId);
    }

    /// <summary>
    /// OpenGuildMarkUpload (@0x14187ffe0, ugcmanager_4.cpp:802; the guild window's "OnChangeMark"): mode 1 gives notice
    /// 0x2e7; a blocked action 8 stops with its notice; OpenExclusiveUploadDialog(0x4e56); no guild stops. Then the upload: a
    /// guild mark viewer for the guild, kind 6, the dialog 0x4e56, toggled open. SetKind(6) (CUgcUploadCtrl::Clear) takes
    /// the user from the logged in globals.
    /// </summary>
    public void OpenGuildMarkUpload()
    {
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return; }
        if (BlockedWithBox(GuildMarkAction)) return;
        if (Locked || DialogOpen(UploadDialogId)) return;   // SetCurrentUpload
        CloseDialog?.Invoke(EquipDialogId);
        CloseDialog?.Invoke(0x4e70);
        long guildId = GuildId();
        if (guildId == 0) return;
        var ctrl = new UgcUploadCtrl { Kind = GuildMarkKind, User = User(), Dialog = UploadDialogId };
        ctrl.Viewer = new GuildMarkUploadViewer(this, guildId);
        if (SetCurrentUpload(ctrl)) ToggleDialog?.Invoke(UploadDialogId);
    }

    /// <summary>
    /// OpenGuildPosterUpload (@0x141880230, ugcmanager_4.cpp:835-857; CInteractGuildPosterObject::vfunc_10): mode 1 gives
    /// notice 0x2e7; OpenExclusiveUploadDialog(0x4e56); no guild stops. No blocked action check, unlike the mark. Then the
    /// upload: a poster viewer for the guild, the object name and its poster index, kind 8, the dialog 0x4e56, toggled open.
    /// </summary>
    public void OpenGuildPosterUpload(string name, int index)
    {
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return; }
        if (Locked || DialogOpen(UploadDialogId)) return;   // SetCurrentUpload
        CloseDialog?.Invoke(EquipDialogId);
        CloseDialog?.Invoke(0x4e70);
        long guildId = GuildId();
        if (guildId == 0) return;
        var ctrl = new UgcUploadCtrl { Kind = GuildPosterKind, User = User(), Dialog = UploadDialogId };
        ctrl.Viewer = new GuildPosterUploadViewer(this, guildId, name, index);
        if (SetCurrentUpload(ctrl)) ToggleDialog?.Invoke(UploadDialogId);
    }

    /// <summary>FUN_14088db30 / FUN_14088db90 (ugccubecategorytable.cpp:477): the kinds the game server takes first (1, 2,
    /// 3, 6, 7, 8, 9).</summary>
    public static bool ServerFirst(int kind) => kind is 1 or 2 or 3 or 6 or 7 or 8 or 9;

    /// <summary>
    /// OpenEquipUpload (@0x14187f3d0, ugcmanager_4.cpp:632): OpenExclusiveUploadDialog(0x4e69) (a dialog that is up refuses;
    /// else 0x4e56 and 0x4e70 close), then <see cref="BeginUpload"/>.
    /// </summary>
    public bool OpenEquipUpload()
    {
        if (Locked || DialogOpen(EquipDialogId)) return false;   // SetCurrentUpload
        CloseDialog?.Invoke(UploadDialogId);
        CloseDialog?.Invoke(0x4e70);
        return BeginUpload();
    }

    /// <summary>
    /// BeginUpload (@0x14187f410, ugcmanager_4.cpp:642): a blocked upload stops with its FUN_140a30ad0 box; mode 1 gives
    /// notice 0x2e7; else a new upload of kind 0 for dialog 0x4e69 becomes the current one.
    /// </summary>
    public bool BeginUpload()
    {
        if (BlockedWithBox(UploadAction)) return false;
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return false; }
        return SetCurrentUpload(new UgcUploadCtrl { Kind = 0, Dialog = EquipDialogId, User = User() });
    }

    /// <summary>
    /// SetCurrentUpload (@0x141882450, ugcmanager_4.cpp:1263-1267): asserts "UgcManager is locked" while m_bLocked, so an
    /// upload that is out (its price may be paid) is never replaced. The opens ask for the lock before they close another
    /// dialog; the client's assert comes after. False: refused.
    /// </summary>
    public bool SetCurrentUpload(UgcUploadCtrl ctrl)
    {
        if (Locked) return false;
        Current = ctrl;
        return true;
    }

    /// <summary>
    /// ShowUploadInDialog (@0x141880490): no upload gives false; mode 1 notice 0x2e7 and false; the feature 0xe9 off false;
    /// RequestCloseDialog(0x4e56); OpenExclusiveUploadDialog(0x4e56) (a dialog that is still up refuses, else 0x4e69 and
    /// 0x4e70 close). Then the upload becomes the current one for dialog 0x4e56, toggled open.
    /// </summary>
    public bool ShowUploadInDialog(UgcUploadCtrl ctrl)
    {
        if (ctrl == null) return false;
        if (Mode() == 1) { CommonNotice?.Invoke(0x2e7); return false; }
        if (!BlueprintFeatureOn()) return false;
        if (Locked) return false;   // SetCurrentUpload
        CloseDialog?.Invoke(UploadDialogId);
        if (DialogOpen(UploadDialogId)) return false;
        CloseDialog?.Invoke(EquipDialogId);
        CloseDialog?.Invoke(0x4e70);
        if (!SetCurrentUpload(ctrl)) return false;
        ctrl.Dialog = UploadDialogId;
        ToggleDialog?.Invoke(UploadDialogId);
        return true;
    }

    // ---- the folder -------------------------------------------------------------------------------------------------

    /// <summary>FUN_141026920(kind) (stringidinterface.cpp:250-272): the kind's image folder.</summary>
    public static string FolderOf(int kind) => kind switch
    {
        1 => @".\Custom\Equip", 2 => @".\Custom\Cube", 6 => @".\Custom\Guild", 8 => @".\Custom\Guild\Poster",
        WeddingProfileKind => WeddingProfileFolder,
        _ => ImageFolder,
    };

    public int FileCount => files.Count;

    /// <summary>GetUploadFile(i): null out of range.</summary>
    public UgcUploadFile GetFile(int i) => i >= 0 && i < files.Count ? files[i] : null;

    /// <summary>
    /// RefreshLocalFiles(kind) @0x141889ce0: the folder scanned; at UGCImgFileCountCheck files or more the box 0x2e3; a
    /// list that is not the cached one (FUN_14188c020: the count, and each index's name and write time) deletes every
    /// thumbnail and replaces it. The sample designs are there from the first scan on (<see cref="UgcSampleDesigns"/>; the
    /// client writes them when its manager is made, @0x14187ed30).
    /// </summary>
    public void RefreshLocalFiles(int kind)
    {
        Samples.Extract(kind);
        var scan = Scan(FolderOf(kind));
        if (scan.Count >= Tables.UGCImgFileCountCheck) Box?.Invoke(0x2e3, null, "");
        if (SameFiles(scan)) return;
        Files.DeleteFiles(ThumbnailFolder);
        files.Clear();
        files.AddRange(scan);
    }

    bool SameFiles(List<UgcUploadFile> scan)
    {
        if (scan.Count != files.Count) return false;
        for (int i = 0; i < scan.Count; i++)
            if (scan[i].Name != files[i].Name || scan[i].WriteTime != files[i].WriteTime) return false;
        return true;
    }

    /// <summary>
    /// FUN_14188d380: the folder's files (no directories) whose lowercased extension is .dds, .png or .jpg and whose image
    /// reads at no more than UGCImgUploadSizeLimit each way, sorted by FUN_141890240: the newest created first, equal
    /// times by name (ordinal).
    /// </summary>
    List<UgcUploadFile> Scan(string folder)
    {
        int limit = Tables.UGCImgUploadSizeLimit;
        var list = new List<UgcUploadFile>();
        foreach (var e in Files.List(folder))
        {
            if (e.IsDirectory || e.Name == "." || e.Name == "..") continue;
            int dot = e.Name.LastIndexOf('.');
            string ext = dot >= 0 ? e.Name[dot..].ToLowerInvariant() : "";
            if (Array.IndexOf(Extensions, ext) < 0) continue;
            string path = folder + "\\" + e.Name;
            if (Files.ImageSize(path) is not { } size || size.Width > limit || size.Height > limit) continue;
            var f = new UgcUploadFile();
            f.Set(path, e.Name, e.WriteTime, e.CreateTime);
            list.Add(f);
        }
        list.Sort((a, b) => a.CreateTime != b.CreateTime ? b.CreateTime.CompareTo(a.CreateTime) : string.CompareOrdinal(a.Name, b.Name));
        return list;
    }

    /// <summary>
    /// FUN_141889e20(count, start): the rows of the files from <paramref name="start"/>, each thumbnail made when it is not
    /// on disk: fileName, tooltip (FormatStringId(0x2ec, name)) and imgPath (the thumbnail's url).
    /// </summary>
    public List<Dictionary<string, object>> Rows(int count, int start)
    {
        var rows = new List<Dictionary<string, object>>();
        for (int i = start; i < start + count && i < files.Count; i++)
        {
            if (i < 0) continue;
            var f = files[i];
            if (!Files.Exists(f.ThumbnailDir)) ConvertIconFile(f.Path);
            rows.Add(new Dictionary<string, object>
            {
                ["fileName"] = f.Name,
                ["tooltip"] = Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x2ec), f.Name),
                ["imgPath"] = f.ThumbnailPath,
            });
        }
        return rows;
    }

    /// <summary>ConvertIconFile (ugcmanager_1.cpp:888): 0x17 for an empty path, 0x18 for a missing file, else
    /// ConvertThumbnail's result, into FUN_14102a5d0's Custom\Thumbnail\&lt;title&gt;.png (107 x 107).</summary>
    public int ConvertIconFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return 0x17;
        if (!Files.Exists(path)) return 0x18;
        var f = new UgcUploadFile();
        f.Set(path, "", 0, 0);
        return Files.MakeThumbnail(path, ThumbnailFolder + "\\" + f.Title + ".png", ThumbnailSize);
    }

    /// <summary>SaveUgcThumbnailImage (ugcmanager_1.cpp:914): 0xc without the local player; else the rect written as
    /// ImageFolder\cmr_&lt;time&gt;.png (0x16 when it is not) and its icon made (ConvertIconFile's code when that fails). The result
    /// and the file name (null on failure).</summary>
    public (int Result, string Name) SaveUgcThumbnailImage(int left, int top, int right, int bottom)
    {
        if (!HasLocalPlayer()) return (0xc, null);
        string name = UgcCameraDialogController.SnapshotName(Now());
        string path = ImageFolder + "\\" + name;
        if (!SaveBuffer(path, left, top, right, bottom)) return (0x16, null);
        int r = ConvertIconFile(path);
        return r != 0 ? (r, null) : (0, name);
    }

    // ---- the dialog's calls -----------------------------------------------------------------------------------------

    /// <summary>DoesFileExistByIndex: _waccess on the file's path.</summary>
    public bool FileExists(int i) => GetFile(i) is { } f && Files.Exists(f.Path);

    /// <summary>IsCurrentUploadFile(i): the file is on disk and is the upload's file.</summary>
    public bool IsCurrentUploadFile(int i) => GetFile(i) is { } f && Files.Exists(f.Path) && Current?.File == f;

    /// <summary>HasViewerContent (:985): the viewer's vfunc_2.</summary>
    public bool HasViewerContent() => Current?.Viewer?.HasContent ?? false;

    /// <summary>FUN_141881800(kind, i) -> FUN_141881650: the file, the upload and its kind must match; the viewer's
    /// preview of the file.</summary>
    public bool Preview(int kind, int i)
    {
        var f = GetFile(i);
        var ctrl = Current;
        if (f == null || ctrl == null || ctrl.Kind != kind || ctrl.Viewer == null) return false;
        return ctrl.Viewer.Preview(f);
    }

    /// <summary>OpenUploadFolder: explorer on the kind's folder.</summary>
    public void OpenUploadFolder(int kind) => Files.OpenFolder(FolderOf(kind));

    /// <summary>OpenFileInPaint(i, notice) (@0x141882a70, ugcmanager_4.cpp:1358): no file gives false; not .png or .jpg gives
    /// notice 0x2de and false (when <paramref name="notice"/>), else mspaint on the file and true.</summary>
    public bool OpenFileInPaint(int i, bool notice = true)
    {
        if (GetFile(i) is not { } f) return false;
        string ext = f.Ext.ToLowerInvariant();
        if (notice && ext != ".png" && ext != ".jpg") { CommonNotice?.Invoke(0x2de); return false; }
        Files.OpenInEditor(f.Path);
        return true;
    }

    /// <summary>
    /// AddImage (FUN_1418810c0, :1002): kind 0 gives the "select a design" box; the open-file dialog's pick, read as an
    /// image, at no more than UGCImgUploadSizeLimit each way (else box 0x2ea with the limit), copied into the kind's
    /// folder unless a file of the name is there (box 0x2e9). <paramref name="done"/> gets true when it was added.
    /// </summary>
    public void AddImage(string dir, string filter, Action<bool> done)
    {
        var ctrl = Current;
        if (ctrl == null) { done(false); return; }
        if (ctrl.Kind == 0) { TextBox?.Invoke(MessageBoxData.CommonByKey?.Invoke("s_msg_ugc_fail_select_design") ?? ""); done(false); return; }
        int kind = ctrl.Kind;
        Files.PickImage(dir, filter, src =>
        {
            if (string.IsNullOrEmpty(src) || !Files.Exists(src)) { done(false); return; }
            if (Files.ImageSize(src) is not { } size) { done(false); return; }
            int limit = Tables.UGCImgUploadSizeLimit;
            if (size.Width > limit || size.Height > limit)
            {
                TextBox?.Invoke(Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x2ea), limit, limit));
                done(false); return;
            }
            var f = new UgcUploadFile();
            f.Set(src, "", 0, 0);
            if (!Files.Copy(src, FolderOf(kind) + "\\" + f.Title + f.Ext)) { Box?.Invoke(0x2e9, null, ""); done(false); return; }
            done(true);
        });
    }

    /// <summary>
    /// SaveIconImage (@0x14186cc30, ugcmanager_1.cpp:1013): requires a local player (else 0xc), deletes any prior capture file,
    /// and saves a 48x48 RGBA8 PNG of <paramref name="srcPath"/> at <see cref="CaptureFilePath"/>. Returns 0 or error code.
    /// </summary>
    public int SaveIconImage(string srcPath)
    {
        if (!HasLocalPlayer()) return 0xc;
        if (string.IsNullOrEmpty(srcPath) || !Files.Exists(srcPath)) return 0x16;
        string dst = CaptureFilePath;
        if (Files.Exists(dst)) Files.Delete(dst);
        int r = Files.ConvertIcon(srcPath, dst, UgcUploadFormat.IconSize);
        return r == 0 ? 0 : 0x16;
    }

    // ---- the upload -------------------------------------------------------------------------------------------------

    /// <summary>
    /// SendItemUpload (@0x141881b90, ugcmanager_4.cpp:1110): fills the item proxy fields on the current item viewer
    /// (kinds 1 equip, 2 cube, 7 mount) and starts the upload via <see cref="StartUpload"/>. Returns 1 when started, 0 else.
    /// </summary>
    public int SendItemUpload(int kind, int count, string name, long price, int flags)
    {
        if (kind is not (1 or 2 or 7)) return 0;
        var ctrl = Current;
        if (ctrl == null || ctrl.Viewer == null || ctrl.Kind != kind) return 0;
        if (ctrl.Viewer is not UgcItemViewer viewer || viewer.Kind != kind) return 0;
        viewer.Count = count;
        viewer.Name = name ?? "";
        viewer.Rarity = 1;
        viewer.Price = price;
        viewer.Flags = flags;
        return StartUpload() == 0 ? 1 : 0;
    }

    /// <summary>
    /// StartUpload (FUN_141882020, ugcmanager_4.cpp:1162): no upload 0xd, no file 0xb, no local player 0xc, locked already 4.
    /// <list type="bullet">
    /// <item>A kind the game server takes first (<see cref="ServerFirst"/>) with a supported viewer (guild mark, item, blueprint,
    /// banner): a blocked upload 0x7a, else SendUGCMode1 and 0, with no result shown; the server's mode 2 answer goes to
    /// <see cref="OnUploadAccepted"/>. The guild mark's and the banner's viewers write their proxy here (vfunc_6,
    /// SendUGCMode1 :1441).</item>
    /// <item>Else: uid 0, name "", type 1; a blocked upload 0x7a; PrepareUpload's error; then UploadPendingUgc. A nonzero
    /// result goes to ShowUploadResult now; the post's own answers go to <see cref="OnUploaded"/>.</item>
    /// </list>
    /// </summary>
    public int StartUpload()
    {
        // Deviation (ugcmanager_4.cpp:1172-1174 LockForUpload's 4, shown by SendItemUpload :1149-1153 and ShowUploadResult
        // :1302-1331): the client unlocks and clears on a second agreed upload while one is locked. Here the first one may
        // already be paid (Mode 1 out, waiting for Mode 2/4) or posting, so a second one is refused with no result shown.
        if (posting || Locked) return 4;
        var ctrl = Current;
        int r;
        if (ctrl == null) r = 0xd;
        else if (ctrl.File == null) r = 0xb;
        else if (!HasLocalPlayer()) r = 0xc;
        else
        {
            Locked = true;
            if (ServerFirst(ctrl.Kind) && ctrl.Viewer is GuildMarkUploadViewer or GuildPosterUploadViewer or UgcItemViewer or UgcBlueprintImageViewer or BannerUploadViewer)
            {
                if (UploadBlocked()) r = 0x7a;
                else { askedAt = Clock(); SendUpload?.Invoke(ctrl); return 0; }
                ShowUploadResult(r);
                return r;
            }
            ctrl.Uid = 0; ctrl.Name = ""; ctrl.UploadType = 1;
            if (UploadBlocked()) r = 0x7a;
            else if (PrepareUploadAsync != null)
            {
                BeginPrepareAsync(ctrl);
                return 0;
            }
            else
            {
                r = ctrl.PrepareUpload(Files, CaptureFilePath, IsRegionCn());
                if (r == 0) UploadPending();
            }
        }
        if (r != 0) ShowUploadResult(r);
        return r;
    }

    /// <summary>Runs PrepareUpload off the main thread via <see cref="PrepareUploadAsync"/>; stale completions after cancel/logout are dropped.</summary>
    void BeginPrepareAsync(UgcUploadCtrl ctrl)
    {
        int gen = uploadGen;
        posting = true;
        PrepareUploadAsync(ctrl, CaptureFilePath, IsRegionCn(), outcome => OnPrepared(ctrl, gen, outcome));
    }

    void OnPrepared(UgcUploadCtrl ctrl, int gen, UgcPrepareOutcome outcome)
    {
        if (gen != uploadGen) return;
        if (ctrl != Current) { posting = false; return; }
        if (outcome.Result != 0)
        {
            posting = false;
            ShowUploadResult(outcome.Result);
            return;
        }
        ctrl.Result = outcome.StagedPath ?? "";
        ctrl.ChainedImage = outcome.ChainedImage;
        UploadPending();
    }

    /// <summary>
    /// UploadPendingUgc (soapclient.cpp:99-195): posts the chained icon upload first (if present: kind 0xc9 or 0xd1), then the
    /// main upload, deleting each staged file once posted; keeps the last answer text. Empty or >= 1 MB gives 0xd2; missing
    /// file gives 0; outside SOAP mode 2 gives 1. Cancels immediately if <see cref="uploadGen"/> advanced (close/logout).
    /// </summary>
    void UploadPending()
    {
        var ctrl = Current;
        if (ctrl == null) { OnUploaded(null, 0xd, ""); return; }
        var queue = new List<UgcUploadCtrl>(2);
        if (ctrl.ChainedImage != null) queue.Add(ctrl.ChainedImage);
        queue.Add(ctrl);
        int gen = uploadGen;
        PostNext(ctrl, queue, 0, gen, "");
    }

    /// <summary>
    /// One step of UploadPendingUgc's loop (soapclient.cpp:108-195): the staged file is read off the main thread
    /// (<see cref="ReadFileAsync"/>; <see cref="IUgcFiles.Read"/> only when no host is wired) and posted. A cancel
    /// (<see cref="uploadGen"/> advanced) or another current upload drops the step before and after the read.
    /// </summary>
    void PostNext(UgcUploadCtrl root, List<UgcUploadCtrl> queue, int index, int gen, string lastText)
    {
        if (gen != uploadGen) return;   // cancelled: Unlock already cleared posting
        if (root != Current) { posting = false; return; }
        if (index >= queue.Count)
        {
            posting = false;
            OnUploaded(root, 0, lastText);
            return;
        }
        var item = queue[index];
        string path = item.Result;
        if (string.IsNullOrEmpty(path)) { posting = false; OnUploaded(root, 0xf, ""); return; }
        posting = true;
        if (ReadFileAsync != null) ReadFileAsync(path, data => PostRead(root, queue, index, gen, path, data));
        else PostRead(root, queue, index, gen, path, Files.Read(path));
    }

    void PostRead(UgcUploadCtrl root, List<UgcUploadCtrl> queue, int index, int gen, string path, byte[] data)
    {
        if (gen != uploadGen) return;
        if (root != Current) { posting = false; return; }
        if (data == null) { posting = false; OnUploaded(root, 0, ""); return; }
        if (data.Length == 0 || data.Length >= UgcUploadFormat.MaxUploadBytes) { posting = false; OnUploaded(root, 0xd2, ""); return; }
        var item = queue[index];
        var u = item.User;
        var body = ProfileImages.UploadBody(u.Type, item.Kind, u.AccountId, u.CharacterId, item.Uid, item.Viewer?.Value ?? 0, data);
        data = null;    // the file buffer is not kept while the post runs
        bool sent = Post(body, text =>
        {
            Files.Delete(path);
            if (gen != uploadGen) return;
            if (root != Current) { posting = false; return; }
            PostNext(root, queue, index + 1, gen, text ?? "");
        });
        body = null;    // the post holds the only reference
        if (!sent) { posting = false; OnUploaded(root, 1, ""); }
    }

    /// <summary>
    /// OnUploadAccepted (@0x14188dd70; OnUgc mode 2): no upload 0xd; another kind 0x5b; else the uid and name, type 1,
    /// PrepareUpload(uid) and UploadPendingUgc. OnUgc shows a nonzero result (ShowUploadResult); the post's own answers go
    /// to <see cref="OnUploaded"/>. Returns the result.
    /// </summary>
    public int OnUploadAccepted(int kind, long uid, string name)
    {
        var ctrl = Current;
        int r;
        if (ctrl == null) r = 0xd;
        else if (ctrl.Kind != kind) r = 0x5b;
        else
        {
            ctrl.Uid = uid; ctrl.Name = name ?? ""; ctrl.UploadType = 1;
            if (PrepareUploadAsync != null)
            {
                BeginPrepareAsync(ctrl);
                return 0;
            }
            r = ctrl.PrepareUpload(Files, CaptureFilePath, IsRegionCn());
            if (r == 0) { UploadPending(); return 0; }
        }
        ShowUploadResult(r);
        return r;
    }

    /// <summary>
    /// CUgcManager::FUN_14188f450 (@0x14188f450, ugcmanager_4.cpp:3805-3870; OnUgc mode 0): shows the error box/notice,
    /// clears the item name on 0x7c, closes upload dialogs on 0x8b or default, and unlocks the upload (UnlockUpload,
    /// :1236-1247: m_bLocked only), so the open dialog keeps its upload for a retry. The unlock comes first here: a dialog
    /// closed below then drops its upload as the client's does (<see cref="OnUploadResult"/> keeps a locked one).
    /// </summary>
    public void OnUploadError(byte kind, byte error)
    {
        UnlockOnly();
        switch (error)
        {
            case 0x13: Box?.Invoke(0x34, null, ""); break;
            case 0x79: Box?.Invoke(0x443, null, ""); break;
            case 0x7a: Box?.Invoke(0x446, null, ""); break;
            case 0x7b: Box?.Invoke(0x8b5, null, ""); break;
            case 0x7c:
                ItemEditDialog()?.ClearItemName();
                Box?.Invoke(0x8ba, null, "");
                break;
            case 0x7d: Box?.Invoke(0x8b7, null, ""); break;
            case 0x81: Box?.Invoke(0x43, null, ""); break;
            case 0x82: TextBox?.Invoke(Tables?.Common("s_err_lack_price") ?? ""); break;
            case 0x83: LackMeratAsk?.Invoke(); break;   // CUIService::FUN_141add1f0 = ShowLackMeratAsk (uiservice.cpp:1101)
            case 0x84: TextBox?.Invoke(Tables?.Common("s_err_warehouse") ?? ""); break;
            case 0x85: TextBox?.Invoke(Tables?.Common("s_ugc_itemedit_error_change_price") ?? ""); break;
            case 0x87:   // ShowSystemNotice(FUN_14028dee0(0x688, PropertyProtectionTime, BlockFormat(0x5a8)), 1, 1)
                if (Tables != null)
                    Notice?.Invoke(Ms2.Quest.ClientFormat.Format(Tables.Common(0x688), Tables.PropertyProtectionTime, Ms2.Quest.ClientFormat.Format(Tables.Common(0x5a8))));
                break;
            case 0x8a: break;
            case 0x8b:
                CloseDialog?.Invoke(EquipDialogId);
                CloseDialog?.Invoke(BannerDialogId);
                CloseDialog?.Invoke(BlueprintDialogId);
                break;
            case 0x8e: TextBox?.Invoke(Tables?.Common("s_ugc_uic_error") ?? ""); break;
            default:
                CloseDialog?.Invoke(EquipDialogId);
                CloseDialog?.Invoke(BannerDialogId);
                CloseDialog?.Invoke(BlueprintDialogId);
                CommonNotice?.Invoke(0x6d7);
                break;
        }
        BannerDialog()?.ReserveAnswered();
    }

    /// <summary>
    /// CUgcManager::FUN_14188ff10 (@0x14188ff10, ugcmanager_4.cpp:3931; ResponseCube mode 0x3f), accepted: the bag item
    /// (FindItemByUid), the current upload, its blueprint viewer and the item's UGC block, in the client's order (its exceptions
    /// 2 to 5); then the blueprint goes on the bag item (SetBlueprint, :3952), so a later edit of that item sends its uid, and
    /// the viewer takes the blueprint uid, the item's uid and id before the upload starts (FUN_141882020). Not accepted or any
    /// of them missing: dialog 0x4f7b closes and "error add blueprint" shows.
    /// </summary>
    public bool OnBlueprintCreated(bool ok, long itemUid, Ms2.Net.Packets.UgcBlueprint blueprint)
    {
        if (ok && blueprint != null && FindItem(itemUid) is { HasUgc: true } item
            && Current is { Viewer: UgcBlueprintImageViewer viewer } ctrl)
        {
            item.Blueprint = blueprint;
            viewer.BlueprintUid = blueprint.Uid;
            viewer.ItemUid = itemUid;
            viewer.ItemId = item.Id;
            ctrl.ItemUid = itemUid;
            StartUpload();
            return true;
        }
        CloseDialog?.Invoke(BlueprintDialogId);
        Notice?.Invoke("error add blueprint");
        return false;
    }

    /// <summary>Cancels any in-flight upload posts and unlocks/clears the current upload (logout, scene teardown).</summary>
    public void CancelAll() => Unlock();

    /// <summary>
    /// The connection to this game server is gone (GameToGame): the upload it took (Mode 1) is that server's, and the next one
    /// knows nothing of it, so neither its confirm nor its answer can come any more. The upload ends, else its lock would
    /// stay on the next server. A direct upload (<see cref="ServerFirst"/> false) goes on.
    /// </summary>
    public void OnServerLeft()
    {
        if (Locked && Current is { } ctrl && ServerFirst(ctrl.Kind)) Unlock();
    }

    /// <summary>
    /// OnUgc mode 4: CheckUploadResponse (@0x14188e0d0): no upload 0xd, another kind 0x5b, another uid 0x5c, shown by
    /// ShowUploadResult; else FUN_141883860(path): with a local player, the viewers' downloads (the guild mark viewer's
    /// vfunc_8 is the base's 0, so none), then unlock and clear. Returns the check's result.
    /// </summary>
    public int OnUploadPath(int kind, long uid, string path)
    {
        var ctrl = Current;
        int r = ctrl == null ? 0xd : ctrl.Kind != kind ? 0x5b : ctrl.Uid != uid ? 0x5c : 0;
        if (r != 0) { ShowUploadResult(r); return r; }
        if (!HasLocalPlayer()) return 0;
        Unlock();
        return 0;
    }

    /// <summary>
    /// FUN_141882d80 (:1387): only for the current upload with a viewer. The answer text is m_upload's path;
    /// ShowUploadResult. A finished profile upload sends the key in the field (SendUGCMode11) or hands it to the lobby's
    /// character list, then unlocks and clears; a finished server-first upload (FUN_14088db90) is confirmed with
    /// SendUGCMode3 and stays locked for the mode 4 answer; a failed one sends SendUGCMode0.
    /// </summary>
    public void OnUploaded(UgcUploadCtrl ctrl, int n, string text)
    {
        if (ctrl == null || ctrl != Current || ctrl.Viewer == null) return;
        ctrl.Path = text;
        ShowUploadResult(n);
        if (n != 0) { SendUploadFailed?.Invoke(); return; }
        if (ServerFirst(ctrl.Kind)) { askedAt = Clock(); SendConfirm?.Invoke(ctrl); return; }
        if (ctrl.Kind == WeddingProfileKind)
        {
            // FUN_141882d80 (ugcmanager_4.cpp:1421-1426): SendUGCMode12(strPath), UnlockUpload, ClearCurrentUpload
            SendWeddingProfileKey?.Invoke(text);
            Unlock();
            return;
        }
        if (ctrl.Kind != ProfileKind) return;
        if (InField() && HasLocalPlayer()) SendProfileKey?.Invoke(text);
        else LobbyProfile?.Invoke(ctrl.User.CharacterId, text);
        Unlock();
    }

    /// <summary>
    /// ShowUploadResult @0x1418826a0 (ugcmanager_4.cpp:1302-1325): by the upload's dialog, the open upload dialog's
    /// OnUploadResult(n) (0x4e56) or the open item design dialog's OnMakeResult(n) (0x4e69); a nonzero result restores the
    /// viewer, unlocks and clears; the banner dialog (0x4e70) takes its OnUploadResult(n); a 0x7a result with the upload still blocked adds the
    /// 0x446 + span chat line (:1332).
    /// </summary>
    public void ShowUploadResult(int n)
    {
        if (Current == null) return;
        if (Current.Dialog == UploadDialogId) { if (DialogOpen(UploadDialogId)) UploadDialog()?.OnUploadResult(n); }
        else if (Current.Dialog == EquipDialogId) { if (DialogOpen(EquipDialogId)) ItemEditDialog()?.OnMakeResult(n); }
        else if (Current.Dialog == BannerDialogId) { if (DialogOpen(BannerDialogId)) BannerDialog()?.OnUploadResult(n); }
        if (n != 0 && Current != null)
        {
            Current.Viewer?.Restore();
            Unlock();
        }
        if (n == 0x7a && BlockSpanLine(UploadAction) is { } line) ChatLine(line);
    }

    /// <summary>UnlockUpload alone (ugcmanager_4.cpp:1236-1247): unlocked, the current upload kept; cancels any in-flight post.</summary>
    void UnlockOnly() { uploadGen++; posting = false; Locked = false; CancelPosts?.Invoke(); }

    /// <summary>UnlockUpload and ClearCurrentUpload; cancels any in-flight HTTP upload posts.</summary>
    void Unlock() { uploadGen++; posting = false; Locked = false; Current = null; CancelPosts?.Invoke(); }

    /// <summary>
    /// OnUploadResult(dialog) @0x141880ec0 (:960), as the upload dialog closes: FUN_1418a3af0 restores the viewer when the
    /// upload is of that dialog and not of type 3; with no prepared upload out (type 0) it unlocks and clears. A running
    /// post goes on without its dialog and sends its confirm (Mode 3): the server took the price at Mode 1.
    /// Deviation: the client drops a type 0 upload also while it is locked, between Mode 1 and the server's Mode 2, and so
    /// loses the item it just paid. Here a locked upload is kept for the answer; <see cref="ReleaseUnanswered"/> ends the wait.
    /// </summary>
    public void OnUploadResult(int dialog)
    {
        var ctrl = Current;
        if (ctrl == null) return;
        if (ctrl.Dialog == dialog && ctrl.Viewer != null && ctrl.UploadType != 3) ctrl.Viewer.Restore();
        if (ctrl.UploadType == 0 && !Locked) Unlock();
    }

    /// <summary>
    /// Ends the wait of a locked upload with its dialog closed and no post running, <see cref="AnswerWaitMs"/> after the last
    /// request. No client counterpart (its close drops the lock, see <see cref="OnUploadResult"/>): some servers refuse Mode 1
    /// with a notice only, and the lock would then keep every upload window shut.
    /// </summary>
    void ReleaseUnanswered(UgcUploadCtrl ctrl)
    {
        if (Locked && !posting && ServerFirst(ctrl.Kind) && Clock() - askedAt >= AnswerWaitMs) Unlock();
    }

    /// <summary>GetUploadResultMessage (:594): "" for 0 and 0x7a, else BlockFormat(0x461, n).</summary>
    public static string ResultMessage(int n) =>
        n == 0 || n == 0x7a ? "" : Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x461), n);

    /// <summary>SetInitialized (@0x14187f1f0).</summary>
    public void SetInitialized() => initialized = true;

    /// <summary>
    /// Update (@0x14187f1c0), each frame: FUN_14188bbb0. m_bInit cleared, the upload's RefreshPreview (@0x1418a38a0): with
    /// its dialog up, the viewer's refresh mark (a banner's also tests the player's distance and sets m_bInit), and a picked file whose write time moved gets a new thumbnail, a new
    /// preview and the dialog's thumbnail update (UIUGCEventDispatcher vfunc_4 -> m_18c). Set m_bInit closes the dialog.
    /// The downloads (FUN_14188bce0) run in <see cref="ProfileImages"/>.
    /// </summary>
    public void Update()
    {
        initialized = false;
        var ctrl = Current;
        if (ctrl == null) return;
        if (!DialogOpen(ctrl.Dialog)) { ReleaseUnanswered(ctrl); return; }
        if (ctrl.Viewer != null)
        {
            ctrl.Viewer.MarkRefreshed();
            if (ctrl.File != null && ctrl.File.Refresh(Files))
            {
                ConvertIconFile(ctrl.File.Path);
                ctrl.Viewer.Preview(ctrl.File);
                UploadDialog()?.ThumbnailChanged(ctrl.Dialog);
                BannerDialog()?.ThumbnailChanged(ctrl.Dialog);
                ItemEditDialog()?.ThumbnailChanged(ctrl.Dialog);
            }
        }
        if (initialized && DialogOpen(ctrl.Dialog)) CloseDialog?.Invoke(ctrl.Dialog);
    }
}
