using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Ms2.Formats.Model;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The UGC cube look: a designed furnishing item's own texture (CUgcItemLook) on its cubeTextureName mesh, without the files.
/// <list type="bullet">
/// <item>The look's url is the web server's key of the file, "item/ms2/01/&lt;item id&gt;/&lt;uid&gt;.m2u"; the file is kept in
/// GetDownloadFilePath(2, key), the item download folder (FUN_141027d30(2), ".\Custom\Download\Item") under
/// <see cref="ProfileImages.FileName"/>'s name of the key (CUgcDownloadCube::MakePath @0x141870120 strips the host
/// FUN_1410272e0 put on, so the guide's path and the download's are the same file).</item>
/// <item>A placed cube (CUgcManager::FUN_1418873c0 @0x1418873c0, ugcmanager_4.cpp:2209-2240) and the construction guide's
/// install model (CNifCubeGuide::FUN_1410b0680 @0x1410b0680, cubecraft_3.cpp:247-266) put the texture as decal map 0 of the
/// mesh <see cref="MeshOf"/> finds (FUN_1414232f0, itemugcmesh.cpp:518-536); without the texture they start
/// <see cref="Download"/> (DownloadCubeLook @0x1418845a0, ugcmanager_4.cpp:1682-1711).</item>
/// <item>A finished download (CUgcDownloadCube::ProcessResult @0x141870220, ugcmanager_2.cpp:540-561) re-applies every cube
/// that asked (FUN_1410b8c90(entity id)->FUN_1408b51d0); the guide asked with entity 0 and polls each update instead
/// (cubecraft_3.cpp:142, pendingTexture), which <see cref="Ready"/> stands for here: the guide re-applies when its key is in.</item>
/// <item>The file (CUgcDownloadLoad::vfunc_1, ugcmanager_1.cpp:1119+) is CUgcCompress::Decompress's zlib stream
/// (DoDecompress, ugcmanager_1.cpp:335) of a DDS (<see cref="Inflate"/>), read with NiDDSReader.</item>
/// </list>
/// </summary>
public sealed class CubeLooks
{
    /// <summary>The download type of a cube look (CUgcDownloadParam m_nType 2).</summary>
    public const int DownloadKind = 2;

    /// <summary>The download type of a mount look (CUgcDownloadParam m_nType 7, CUgcManager::DownloadRideeLook @0x141884830,
    /// ugcmanager_4.cpp:1715-1744), which shares FUN_141027d30(2/7)'s folder <see cref="Folder"/>.</summary>
    public const int RideeDownloadKind = 7;

    /// <summary>FUN_141027d30(2): the item download folder.</summary>
    public const string Folder = "./Custom/Download/Item";

    /// <summary>The longest inflated look read: an item texture is <see cref="Hud.UgcUploadFormat.ItemTextureSize"/> square
    /// DXT5 with its mips (under 400 KiB); 4 MiB also takes one of <see cref="ProfileImages.MaxPictureSide"/> pixels a side
    /// in DXT5. A stream that inflates to more is not a look (nothing is decoded).</summary>
    public const int MaxLookSize = 4 << 20;

    /// <summary>The host the downloads come from (DAT_143accfc0, the profile pictures' one); "" before the login server sent it.</summary>
    public string Host { get; set; } = "";

    /// <summary>_access on GetDownloadFilePath(2, key): whether the file of this name is in the download folder.</summary>
    public Func<string, bool> Exists = _ => false;

    /// <summary>A load to start: the key, its url, the file name to keep it under and whether the file is there already
    /// (DownloadCubeLook's bLocal: CUgcDownloadLoad reads it without fetching).</summary>
    public event Action<string, string, string, bool> DownloadRequested;

    /// <summary>CUgcDownloadCube::ProcessResult on success: the key and the entity ids that asked for it (0 for a guide).</summary>
    public event Action<string, IReadOnlyList<long>> Ready;

    readonly Dictionary<string, List<long>> pending = new(StringComparer.Ordinal);

    /// <summary>The look key of a cube item: its look's url when <see cref="CubeItemInfo.HasUploadedLook"/> (FUN_1408b3860) and
    /// the url is not empty (DownloadCubeLook's m_strUrl check), else null.</summary>
    public static string KeyOf(CubeItemInfo item) =>
        item != null && item.HasUploadedLook && !string.IsNullOrEmpty(item.Look.Url) ? item.Look.Url : null;

    /// <summary>The look key of a ride-on action: its look's url when <see cref="RideOnAction.HasUploadedLook"/>
    /// (PCBase::vfunc_120, pcbase.cpp:3296-3301; RideeItemInfo::IsValid, ugcdef.cpp:2358-2364) and the url is not empty
    /// (CUgcManager::DownloadRideeLook, ugcmanager_4.cpp:1715-1744), else null.</summary>
    public static string KeyOf(RideOnAction action) =>
        action != null && action.HasUploadedLook && !string.IsNullOrEmpty(action.Look.Url) ? action.Look.Url : null;

    /// <summary>GetDownloadFilePath(2, key)'s file name (FUN_141027490, <see cref="ProfileImages.FileName"/>), "" for a key
    /// that does not give one.</summary>
    public static string FileName(string key) => ProfileImages.FileName(key);

    /// <summary>GetCacheKey (@0x141027200) outside CN: "{host}/{key}".</summary>
    public string DownloadUrl(string key) => Host + "/" + key;

    /// <summary>Whether a load of the key is under way.</summary>
    public bool Pending(string key) => key != null && pending.ContainsKey(key);

    /// <summary>
    /// DownloadCubeLook then PushDownload: a type 2 load of the key for the entity (0 for a guide). A key already loading
    /// only gets the entity added (CUgcDownloadCube::AddProxy), so it is loaded once. A key with no file name is not loaded.
    /// </summary>
    public void Download(string key, long entityId)
    {
        if (string.IsNullOrEmpty(key)) return;
        string name = FileName(key);
        if (name.Length == 0) return;
        if (pending.TryGetValue(key, out var ids)) { if (!ids.Contains(entityId)) ids.Add(entityId); return; }
        pending[key] = new List<long> { entityId };
        DownloadRequested?.Invoke(key, DownloadUrl(key), name, Exists(name));
    }

    /// <summary>CUgcDownloadCube::ProcessResult: on success every entity that asked gets its look again (<see cref="Ready"/>);
    /// a failed load raises nothing and the key can be asked for again.</summary>
    public void Downloaded(string key, bool ok)
    {
        if (key == null || !pending.Remove(key, out var ids)) return;
        if (ok) Ready?.Invoke(key, ids);
    }

    /// <summary>The loads under way are forgotten (a new server, the quit).</summary>
    public void Clear() => pending.Clear();

    /// <summary>
    /// FindMeshByName (@0x141423480, itemugcmesh.cpp:540-556) on a model: GetObjectByName's object of the file name, and for
    /// one that is not a mesh its node's child 0. A node of the name is taken before a mesh of it (GetObjectByName looks at a
    /// node before its children); a node's child 0 is its first mesh here (the item models hang their meshes "name:0",
    /// "name:1" under it, a vehicle its skinned mesh under a "UGC" node: <see cref="ModelMesh.NodeParent"/>, not the rigid
    /// mesh's bone). Null when there is none, the name is empty or the node has no mesh.
    /// </summary>
    public static ModelMesh MeshOf(ModelData model, string name)
    {
        if (model == null || string.IsNullOrEmpty(name)) return null;
        int node = -1;
        for (int i = 0; i < model.Bones.Count; i++)
            if (model.Bones[i].FileName == name) { node = model.Bones[i].Block; break; }
        foreach (var m in model.Meshes)
            if (node >= 0 ? m.NodeParent == node : m.FileName == name) return m;
        return null;
    }

    /// <summary>
    /// CUgcCompress::Decompress / DoDecompress (ugcmanager_1.cpp:183-215, :335): the file's zlib stream inflated, at most
    /// <paramref name="cap"/> bytes; null when it is not a zlib stream, does not inflate, inflates to more or fails its adler32.
    /// </summary>
    public static byte[] Inflate(byte[] file, int cap = MaxLookSize)
    {
        if (file == null || !Hud.UgcUploadFormat.IsZlib(file)) return null;
        try
        {
            using var zs = new ZLibStream(new MemoryStream(file, writable: false), CompressionMode.Decompress);
            using var outp = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = zs.Read(buf, 0, buf.Length)) > 0)
            {
                if (outp.Length + n > cap) return null;
                outp.Write(buf, 0, n);
            }
            if (outp.Length == 0 || file.Length < 6) return null;
            var raw = outp.ToArray();
            uint want = (uint)(file[^4] << 24 | file[^3] << 16 | file[^2] << 8 | file[^1]);
            return Adler32(raw) == want ? raw : null;
        }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>zlib's adler32, the stream's trailer: uncompress fails a stream whose data does not give it (Z_DATA_ERROR),
    /// which also fails a cut one; ZLibStream does not check it.</summary>
    static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        int i = 0;
        while (i < data.Length)
        {
            int end = Math.Min(data.Length, i + 5552);
            for (; i < end; i++) { a += data[i]; b += a; }
            a %= 65521;
            b %= 65521;
        }
        return b << 16 | a;
    }

    /// <summary>A look file's DDS: <see cref="Inflate"/>d, a DDS of at most <paramref name="maxSide"/> pixels each way
    /// (NiDDSReader's file), else null (nothing is decoded).</summary>
    public static byte[] LookDds(byte[] file, int maxSide = ProfileImages.MaxPictureSide)
    {
        var dds = Inflate(file);
        if (dds == null || dds.Length < 128 || dds[0] != 'D' || dds[1] != 'D' || dds[2] != 'S' || dds[3] != ' ') return null;
        uint h = BitConverter.ToUInt32(dds, 12), w = BitConverter.ToUInt32(dds, 16);
        return w == 0 || h == 0 || w > maxSide || h > maxSide ? null : dds;
    }
}
