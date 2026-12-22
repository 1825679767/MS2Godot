// Layouts from the restored client's CUgcManager (ugcmanager_4.cpp), checked against the server fork's UgcPacket.
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound Ugc (CUgcManager::OnUgc @0x1418897f0): u8 mode, then the mode's fields. The modes read here:
/// <list type="bullet">
/// <item>0x11 (<see cref="UgcEndpoint"/>): the web server's addresses, sent by the login server after the login result.</item>
/// <item>0x0b (<see cref="UgcProfileImage"/>): a character's profile picture changed (OnCharacterProfileImage @0x14188e200).</item>
/// <item>0x16 (<see cref="UgcSetMode"/>): SetMode(i32).</item>
/// <item>0x0d / 0x0e / 0x0f (<see cref="UgcItemLookChanged"/>): an item's look changed (OnItemLookChanged @0x14188e5b0).</item>
/// <item>0x10 (<see cref="UgcBlueprintLookChanged"/>): a blueprint item's look changed (OnBlueprintLookChanged @0x14188e930).</item>
/// <item>0x02 (<see cref="UgcUploadAccepted"/>): the game server took an upload (OnUploadAccepted @0x14188dd70).</item>
/// <item>0x04 (<see cref="UgcUploadPath"/>): the game server stored a confirmed upload (CheckUploadResponse @0x14188e0d0).</item>
/// <item>0x15 (<see cref="UgcGetCostTable"/>): CUgcGetCostTable::Read (ugcmanager_4.cpp:2777, ugcdef.cpp:2642): charge steps.</item>
/// </list>
/// Other modes are kept as their mode alone. The banner records (0x12, 0x07) carry the upload proxy's path on KMS only: the GMS2
/// server's active banner slot has no path (its UgcPacket.WriteActiveBannerSlot), so <paramref name="profile"/> picks the layout.
/// </summary>
public abstract record UgcMessage(byte Mode) {
    public static UgcMessage Read(ByteReader r, ProtocolProfile profile = null) {
        byte mode = r.ReadByte();
        switch (mode) {
            case 0x00: return new UgcUploadError(r.ReadByte(), r.ReadByte());
            case 0x11: return new UgcEndpoint(r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadByte());
            case 0x0b: return new UgcProfileImage(r.ReadInt(), r.ReadLong(), r.ReadUnicodeString());
            case 0x16: return new UgcSetMode(r.ReadInt());
            case 0x0d or 0x0e or 0x0f:
                return new UgcItemLookChanged(mode, r.ReadInt(), r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadUnicodeString(), r.ReadByte(),
                    r.ReadLong(), r.ReadBool(), ItemReader.ReadUgcLook(r));
            case 0x10:
                return new UgcBlueprintLookChanged(r.ReadInt(), r.ReadLong(), r.ReadLong(), r.ReadInt(), r.ReadUnicodeString(), ItemReader.ReadUgcLook(r));
            case 0x02: return new UgcUploadAccepted(r.ReadByte(), r.ReadLong(), r.ReadUnicodeString());
            case 0x04: return new UgcUploadPath(r.ReadByte(), r.ReadLong(), r.ReadUnicodeString());
            case 0x15: {
                int n = r.ReadInt();
                var map = new SortedDictionary<long, int>();
                var entries = new List<UgcCostEntry>(Math.Max(0, n));
                for (int i = 0; i < n; i++) {
                    long k = r.ReadLong(); int pct = r.ReadInt();
                    map[k] = pct;
                    entries.Add(new UgcCostEntry(k, pct));
                }
                return new UgcGetCostTable(map, entries);
            }
            case 0x14: return UgcBannerPreReserve.Read(r);
            case 0x12: return UgcBannersLoaded.Read(r, profile);
            case 0x07: return UgcBannerRegistration.Read(r, profile);
            case 0x08: return UgcReserveBannerList.Read(r);
            case 0x06: return UgcReserveBannersConfirmed.Read(r);
            default: r.ReadBytes(r.Available); return new UgcOther(mode);
        }
    }
}

/// <summary>
/// Mode 0x11: the SOAP url ("&lt;base&gt;ws.asmx?wsdl"), the web host the downloads come from, the region and the SOAP
/// mode. CSoapClient::FUN_14176fcf0 keeps the url less its last 12 characters as the upload base in mode 2 (no base in
/// any other mode); FUN_1410268a0 keeps the host, and a region of "cn" turns on the CN download layout.
/// </summary>
public sealed record UgcEndpoint(string SoapUrl, string Host, string Region, byte SoapMode) : UgcMessage(0x11) {
    /// <summary>m_strPath: the base "urq.aspx" is posted to, or "" outside mode 2.</summary>
    public string UploadBase => SoapMode == 2 && SoapUrl != null && SoapUrl.Length >= 12 ? SoapUrl[..^12] : "";
}

/// <summary>Mode 0x0b: i32 object id (0 from the login server), i64 character id, unicode the picture's key.</summary>
public sealed record UgcProfileImage(int ObjectId, long CharacterId, string Key) : UgcMessage(0x0b);

/// <summary>
/// Modes 0x0d (a bag item), 0x0e (a cube inventory item) and 0x0f (a mount): i32 the wearer's object id, the CUgcItemProxy
/// (CUgcItemProxy::Read, ugcdef.cpp: i64 item uid, i32 item id, i32 count, unicode name, u8 rarity, i64 uid, bool), then the
/// CUgcItemLook (<see cref="ItemReader.ReadUgcLook"/>). The client applies the look only for the local player's own item.
/// </summary>
public sealed record UgcItemLookChanged(byte LookMode, int ObjectId, long ItemUid, int ItemId, int Count, string Name, byte Rarity,
    long ProxyUid, bool ProxyFlag, UgcLook Look) : UgcMessage(LookMode);

/// <summary>
/// Mode 0x10: i32 the wearer's object id, the CUgcBlueprintImageProxy (CUgcBlueprintImageProxy::Read @0x140892a50: i64 m_n18 the
/// blueprint uid, i64 m_n20 the item uid, i32 m_n28 the item id, unicode name), then the CUgcItemLook.
/// </summary>
public sealed record UgcBlueprintLookChanged(int ObjectId, long BlueprintUid, long ItemUid, int ItemId, string Name, UgcLook Look)
    : UgcMessage(0x10);

/// <summary>Mode 0x16: CUgcManager::SetMode. In mode 1 the client takes every profile picture key as "".</summary>
public sealed record UgcSetMode(int Value) : UgcMessage(0x16);

/// <summary>Mode 0: CUgcManager::FUN_14188f450 (@0x14188f450, ugcmanager_4.cpp:3805): u8 upload kind, u8 error code.</summary>
public sealed record UgcUploadError(byte Kind, byte Error) : UgcMessage(0x00);

/// <summary>Mode 2: u8 the upload kind, i64 the uid the game server gave it, unicode its name (OnUploadAccepted @0x14188dd70
/// reads the name with ReadUnicodeStringA).</summary>
public sealed record UgcUploadAccepted(byte Kind, long Uid, string Name) : UgcMessage(0x02);

/// <summary>Mode 4: u8 the upload kind, i64 the uid (CheckUploadResponse @0x14188e0d0), then unicode the stored path
/// OnUgc hands to FUN_141883860.</summary>
public sealed record UgcUploadPath(byte Kind, long Uid, string Path) : UgcMessage(0x04);

/// <summary>One step of CUgcGetCostTable (ugcdef.cpp:2642): threshold key and fee percent.</summary>
public readonly record struct UgcCostEntry(long Key, int Percent);

/// <summary>Mode 0x15: CUgcGetCostTable::Read (ugcmanager_4.cpp:2777, ugcdef.cpp:2642): i32 count, then (i64 threshold, i32 percent) steps.</summary>
public sealed record UgcGetCostTable(IReadOnlyDictionary<long, int> Steps, IReadOnlyList<UgcCostEntry> Entries) : UgcMessage(0x15) {
    public int Count => Entries.Count;
}

/// <summary>A mode not read here.</summary>
public sealed record UgcOther(byte OtherMode) : UgcMessage(OtherMode);

/// <summary>One CUgcBannerReserve record (ugcdef.cpp:747-770, @0x1408901e0 / @0x1408902a0).</summary>
public readonly record struct UgcBannerReserveSlot(long BannerUid, int ServerId, long BannerId, int Date, int Hour, long Reserved)
{
    /// <summary>A record's bytes in a packet.</summary>
    public const int Bytes = 36;

    public ulong Key => (ulong)(Date * 100000L + Hour);

    public static UgcBannerReserveSlot Read(ByteReader r) =>
        new(r.ReadLong(), r.ReadInt(), r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadLong());

    public void Write(ByteWriter w)
    {
        w.WriteLong(BannerUid);
        w.WriteInt(ServerId);
        w.WriteLong(BannerId);
        w.WriteInt(Date);
        w.WriteInt(Hour);
        w.WriteLong(Reserved);
    }
}

/// <summary>Mode 0x14 (CUgcManager::FUN_14188da70 @0x14188da70, ugcmanager_4.cpp:3523): CUgcPreReserve::Read (@0x1408905b0).</summary>
public sealed record UgcBannerPreReserve(long BannerId, IReadOnlyList<UgcBannerReserveSlot> Reserves) : UgcMessage(0x14)
{
    public new static UgcBannerPreReserve Read(ByteReader r)
    {
        long bannerId = r.ReadLong();
        int count = r.ReadInt();
        var list = new List<UgcBannerReserveSlot>(Math.Clamp(count, 0, r.Available / UgcBannerReserveSlot.Bytes));
        for (int i = 0; i < count; i++) list.Add(UgcBannerReserveSlot.Read(r));
        return new UgcBannerPreReserve(bannerId, list);
    }
}

/// <summary>ReserveBannerInfo::Read (@0x140897540, ugcdef.cpp:2416): packed key, owner name, state (0 pending, 1 confirmed).</summary>
public readonly record struct UgcReserveBannerEntry(ulong Key, string Name, byte State);

/// <summary>CUgcBannerRollingImage::Read (@0x140897a70, ugcdef.cpp:2485).</summary>
public sealed record UgcBannerRollingImage(long Id, string BannerIds, byte Active, int Interval, long BeginTime, long EndTime,
    string ImageUrl, string WebUrl, string Title)
{
    public static UgcBannerRollingImage Read(ByteReader r) =>
        new(r.ReadLong(), r.ReadUnicodeString(), r.ReadByte(), r.ReadInt(), r.ReadLong(), r.ReadLong(),
            r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString());
}

/// <summary>CUgcRegistBanner::Read (@0x140891020, ugcdef.cpp:950): type, user proxy, upload proxy, banner post, url. The upload
/// proxy's path (CUgcUploadProxy::Read, ugcdef.cpp:278-296) is absent on GMS2.</summary>
public sealed record UgcRegistBanner(byte Type, long AccountId, long CharacterId, string CharacterName,
    long UploadUid, string UploadName, string UploadPath, long BannerId, IReadOnlyList<UgcBannerReserveSlot> Reserves, string Url)
{
    public static UgcRegistBanner Read(ByteReader r, ProtocolProfile profile = null)
    {
        byte type = r.ReadByte();
        // CUgcUserProxy::Read (@0x14088e640)
        _ = r.ReadInt();
        long accountId = r.ReadLong();
        long charId = r.ReadLong();
        _ = r.ReadUnicodeString();
        string charName = r.ReadUnicodeString();
        // CUgcUploadProxy::Read (@0x14088ea40)
        long uploadUid = r.ReadLong();
        string uploadName = r.ReadUnicodeString();
        _ = r.ReadByte();
        _ = r.ReadByte();
        string uploadPath = profile?.IsGms2 == true ? "" : r.ReadUnicodeString();
        // CUgcBannerPost::Read (@0x1408909f0)
        long bannerId = r.ReadLong();
        int count = r.ReadByte();
        var reserves = new List<UgcBannerReserveSlot>(count);
        for (int i = 0; i < count; i++) reserves.Add(UgcBannerReserveSlot.Read(r));
        string url = r.ReadUnicodeString();
        return new UgcRegistBanner(type, accountId, charId, charName, uploadUid, uploadName, uploadPath, bannerId, reserves, url);
    }
}

/// <summary>Mode 0x12 (CUgcManager::FUN_14188eb30 @0x14188eb30, ugcmanager_4.cpp:3697): rolling images, active banners, and reservations.</summary>
public sealed record UgcBannersLoaded(
    IReadOnlyList<UgcBannerRollingImage> RollingImages,
    IReadOnlyList<(long BannerId, UgcRegistBanner Banner)> Registrations,
    IReadOnlyList<(long BannerId, IReadOnlyList<UgcReserveBannerEntry> Hours)> Reservations) : UgcMessage(0x12)
{
    public new static UgcBannersLoaded Read(ByteReader r, ProtocolProfile profile = null)
    {
        int nImages = r.ReadInt();
        var images = new List<UgcBannerRollingImage>(Math.Max(0, nImages));
        for (int i = 0; i < nImages; i++)
            if (r.ReadByte() != 0) images.Add(UgcBannerRollingImage.Read(r));
        int nBanners = r.ReadInt();
        var regs = new List<(long, UgcRegistBanner)>(Math.Max(0, nBanners));
        for (int i = 0; i < nBanners; i++)
        {
            long id = r.ReadLong();
            byte has = r.ReadByte();
            regs.Add((id, has != 0 ? UgcRegistBanner.Read(r, profile) : null));
        }
        int nReserves = r.ReadInt();
        var res = new List<(long, IReadOnlyList<UgcReserveBannerEntry>)>(Math.Max(0, nReserves));
        for (int i = 0; i < nReserves; i++)
        {
            long id = r.ReadLong();
            int nHours = r.ReadInt();
            var hours = new List<UgcReserveBannerEntry>(Math.Max(0, nHours));
            for (int j = 0; j < nHours; j++)
            {
                ulong key = (ulong)r.ReadLong();
                string name = r.ReadUnicodeString();
                byte state = r.ReadByte();
                hours.Add(new UgcReserveBannerEntry(key, name, state));
            }
            res.Add((id, hours));
        }
        return new UgcBannersLoaded(images, regs, res);
    }
}

/// <summary>Mode 7 (CUgcManager::OnBannerRegistration @0x14188f0e0, ugcmanager_4.cpp:3755).</summary>
public sealed record UgcBannerRegistration(long BannerId, UgcRegistBanner Banner) : UgcMessage(0x07)
{
    public new static UgcBannerRegistration Read(ByteReader r, ProtocolProfile profile = null)
    {
        long id = r.ReadLong();
        byte reg = r.ReadByte();
        return new UgcBannerRegistration(id, reg == 1 ? UgcRegistBanner.Read(r, profile) : null);
    }
}

/// <summary>Mode 8 (CUgcManager::OnReserveBannerList @0x14188f220, ugcmanager_4.cpp:3773).</summary>
public sealed record UgcReserveBannerList(long BannerId, IReadOnlyList<UgcReserveBannerEntry> Hours) : UgcMessage(0x08)
{
    public new static UgcReserveBannerList Read(ByteReader r)
    {
        long id = r.ReadLong();
        int count = r.ReadInt();
        var list = new List<UgcReserveBannerEntry>(Math.Max(0, count));
        for (int i = 0; i < count; i++)
        {
            ulong key = (ulong)r.ReadLong();
            string name = r.ReadUnicodeString();
            byte state = r.ReadByte();
            list.Add(new UgcReserveBannerEntry(key, name, state));
        }
        return new UgcReserveBannerList(id, list);
    }
}

/// <summary>Mode 6 (CUgcManager::OnReserveBannersConfirmed @0x14188f350, ugcmanager_4.cpp:3790).</summary>
public sealed record UgcReserveBannersConfirmed(long BannerId, IReadOnlyList<ulong> Keys) : UgcMessage(0x06)
{
    public new static UgcReserveBannersConfirmed Read(ByteReader r)
    {
        long id = r.ReadLong();
        int count = r.ReadInt();
        var list = new List<ulong>(Math.Max(0, count));
        for (int i = 0; i < count; i++) list.Add((ulong)r.ReadLong());
        return new UgcReserveBannersConfirmed(id, list);
    }
}

/// <summary>
/// SendUGCMode1 (@0x141883170) for a banner upload (kind 3): u8 1, i64 itemUid (0), <see cref="UgcUploadHead"/>,
/// then CUgcViewerBanner::vfunc_6 (@0x1418a0e20) -> CUgcBannerPost::Write (@0x1408908e0, ugcdef.cpp:851):
/// i64 bannerId, u8 reserve count, and each CUgcBannerReserve in ascending key order.
/// </summary>
public sealed record UgcBannerUploadRequest(UgcUploadHead Head, int BannerId, IReadOnlyList<UgcBannerReserveSlot> Reserves) : IProfileOutPacket
{
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile)
    {
        w.WriteByte(1);
        w.WriteLong(0);
        Head.Write(w, profile);
        w.WriteLong((uint)BannerId);
        var sorted = new SortedDictionary<ulong, UgcBannerReserveSlot>();
        if (Reserves != null)
            foreach (var r in Reserves) sorted[r.Key] = r;
        w.WriteByte((byte)Math.Min(255, sorted.Count));
        foreach (var r in sorted.Values) r.Write(w);
    }
}

/// <summary>CUgcManager::SendUGCMode11 (@0x141883380): the uploaded profile picture's key (u8 0x0b, unicode key).</summary>
public sealed record UgcProfileImageRequest(string Key) : IOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) { w.WriteByte(0x0b); w.WriteUnicodeString(Key ?? ""); }
}

/// <summary>CUgcManager::SendUGCMode12 (@0x141883780, ugcmanager_4.cpp:1525): the uploaded wedding profile picture's key (u8 0x0c, unicode key).</summary>
public sealed record UgcWeddingProfileImageRequest(string Key) : IOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) { w.WriteByte(0x0c); w.WriteUnicodeString(Key ?? ""); }
}

/// <summary>CUgcManager::SendUGCMode0 (@0x141883800): the upload failed (u8 0, nothing else); sent by FUN_141882d80 for a
/// nonzero upload answer.</summary>
public sealed record UgcUploadFailedRequest : IOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) { w.WriteByte(0); }
}

/// <summary>
/// CUgcManager::FUN_141883400 (ugcmanager_4.cpp:1486-1520): the hours the banner dialog (UIUGCBannerDialog 0x4e70, its "Y"
/// answer, uiugcbannerdialog.cpp:301-330) reserves on one day of an ad banner. u8 0x13, then CUgcPreReserve::Write
/// (ugcdef.cpp @0x1408904b0): i64 the banner id, i32 the count, then one CUgcBannerReserve::Write (@0x1408901e0) per hour in the
/// map's key order (date, hour ascending): i64 the reserve uid (0), i32 the server id (DAT_143ab2830, set from the server list,
/// scenestatemulti.cpp:552), i64 the banner id, i32 the date, i32 the hour, i64 0.
/// </summary>
public sealed record UgcBannerReserveRequest(int BannerId, int ServerId, int Date, IReadOnlyList<int> Hours) : IOutPacket {
    public const byte Mode = 0x13;
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteLong((uint)BannerId);
        var hours = new SortedSet<int>(Hours ?? []);   // CRBMap<int, int> keyed by the hour
        w.WriteInt(hours.Count);
        foreach (int h in hours)
        {
            w.WriteLong(0);
            w.WriteInt(ServerId);
            w.WriteLong((uint)BannerId);
            w.WriteInt(Date);
            w.WriteInt(h);
            w.WriteLong(0);
        }
    }
}

/// <summary>CSceneStateGame::vfunc_1 @0x14170d9f0 (scenestategame.cpp:1999-2001): the field's banners (u8 0x12, i32 the map
/// id the field-entered callback gets, WorldService m_284).</summary>
public sealed record UgcLoadBannersRequest(int MapId) : IOutPacket {
    public const byte Mode = 0x12;
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(MapId); }
}

/// <summary>
/// CUgcUpload::Write (@0x140893780, ugcdef.cpp:1631), the head of SendUGCMode1 and SendUGCMode3: u8 the kind, i16 m_n1c
/// (CUgcUpload::Clear sets 2), the CUgcUserProxy (i32 type, i64 account id, i64 character id, unicode object name and
/// name, both "" here) and the CUgcUploadProxy (i64 uid, unicode name, u8 type, u8 state (Clear's 0xff), unicode path).
/// The GMS2 client's upload proxy has no path: its server reads the head up to the state byte (UgcHandler.HandleUpload /
/// HandleConfirmation), so the path is left out on GMS2.
/// </summary>
public readonly record struct UgcUploadHead(byte Kind, int UserType, long AccountId, long CharacterId, long Uid, string Name,
    byte UploadType, string Path) {
    public void Write(ByteWriter w) => Write(w, null);
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte(Kind);
        w.WriteShort(2);
        w.WriteInt(UserType); w.WriteLong(AccountId); w.WriteLong(CharacterId);
        w.WriteUnicodeString(""); w.WriteUnicodeString("");
        w.WriteLong(Uid); w.WriteUnicodeString(Name ?? ""); w.WriteByte(UploadType); w.WriteByte(0xff);
        if (profile?.IsGms2 != true) w.WriteUnicodeString(Path ?? "");
    }
}

/// <summary>
/// SendUGCMode1 (@0x141883170): the upload asked of the game server first (u8 1, i64 m_itemUid, the
/// <see cref="UgcUploadHead"/>, then the viewer's vfunc_6). The guild mark's vfunc_6 is CUgcGuildMarkProxy::Write
/// (@0x140891b00): i64 the guild id.
/// </summary>
public sealed record UgcUploadRequest(long ItemUid, UgcUploadHead Head, long GuildId) : IProfileOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(1); w.WriteLong(ItemUid); Head.Write(w, profile); w.WriteLong(GuildId); }
}

/// <summary>
/// SendUGCMode1 (@0x141883170) for the guild poster (kind 8): u8 1, i64 m_itemUid, the <see cref="UgcUploadHead"/>, then
/// CUgcGuildPosterProxy::Write (@0x140891d20, ugcdef.cpp:1193): i64 the guild id, i32 the poster index.
/// </summary>
public sealed record UgcGuildPosterUploadRequest(long ItemUid, UgcUploadHead Head, long GuildId, int Index) : IProfileOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte(1); w.WriteLong(ItemUid); Head.Write(w, profile); w.WriteLong(GuildId); w.WriteInt(Index);
    }
}

/// <summary>
/// SendUGCMode1 (@0x141883170, ugcmanager_4.cpp:1441) for item kinds 1 (equip), 2 (cube) and 7 (mount): u8 1, i64 m_itemUid,
/// <see cref="UgcUploadHead"/>, then CUgcItemProxy::Write (@0x14088ee00, ugcdef.cpp:345): i64 itemUid, i32 itemId, i32 count,
/// unicode name, u8 rarity, i64 price, bool useVoucher (m_nFlags == 1).
/// </summary>
public sealed record UgcItemUploadRequest(long ItemUid, UgcUploadHead Head, long ProxyItemUid, int ItemId, int Count,
    string Name, byte Rarity, long Price, bool UseVoucher) : IProfileOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte(1);
        w.WriteLong(ItemUid);
        Head.Write(w, profile);
        w.WriteLong(ProxyItemUid);
        w.WriteInt(ItemId);
        w.WriteInt(Count);
        w.WriteUnicodeString(Name ?? "");
        w.WriteByte(Rarity);
        w.WriteLong(Price);
        w.WriteBool(UseVoucher);
    }
}

/// <summary>
/// SendUGCMode1 (@0x141883170, ugcmanager_4.cpp:1441) for blueprint image kind 9: u8 1, i64 m_itemUid,
/// <see cref="UgcUploadHead"/>, then CUgcBlueprintImageProxy::Write (@0x140892980, ugcdef.cpp:1435): i64 blueprintUid,
/// i64 itemUid, i32 itemId, unicode name.
/// </summary>
public sealed record UgcBlueprintUploadRequest(long ItemUid, UgcUploadHead Head, long BlueprintUid, long ProxyItemUid,
    int ItemId, string Name) : IProfileOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte(1);
        w.WriteLong(ItemUid);
        Head.Write(w, profile);
        w.WriteLong(BlueprintUid);
        w.WriteLong(ProxyItemUid);
        w.WriteInt(ItemId);
        w.WriteUnicodeString(Name ?? "");
    }
}

/// <summary>SendUGCMode3 (@0x1418832a0): the posted upload confirmed to the game server (u8 3, the <see cref="UgcUploadHead"/>
/// with the uid and the web host's answer path).</summary>
public sealed record UgcConfirmRequest(UgcUploadHead Head) : IProfileOutPacket {
    public Outbound Op => Outbound.Ugc;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(3); Head.Write(w, profile); }
}
