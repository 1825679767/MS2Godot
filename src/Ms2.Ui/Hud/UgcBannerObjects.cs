using System.Globalization;
using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UgcBannerObject (ugcbannerobject.cpp:18-68, <c>Init @0x140b9c840</c>, <c>SetVisible @0x140b9c770</c>):
/// one world banner entity (<c>MS2UccProp</c>, model id 0xc7f9dd65) with its <c>UccID</c> (property 0x819a96c0),
/// <c>IsVisible</c> (0xa0b6b179), and <c>PropCollisionGroup</c> (0xada5c5d2). Hiding switches the entity's
/// collision group to 5; showing restores its default group (unit_140b602f0_gamerankingitemtail.cpp:109).
/// </summary>
public sealed class UgcBannerObject
{
    /// <summary>Flat property name for 0x819a96c0 (FUN_140b60d90, ugcbannerobject.cpp:64).</summary>
    public const string BannerIdProperty = "UccID";
    /// <summary>Hidden collision group (FUN_140b60e40, unit_140b602f0_gamerankingitemtail.cpp:118).</summary>
    public const ushort HiddenCollisionGroup = 5;

    public uint BannerId { get; }
    public string EntityId { get; }
    public Vector3 Position { get; }
    public ushort DefaultCollisionGroup { get; }
    public bool Visible { get; private set; }
    public ushort CollisionGroup { get; private set; }

    /// <summary>UgcBannerObject::UgcBannerObject + Init (@0x140b9c680, @0x140b9c840, ugcbannerobject.cpp:18-24, 60-68).</summary>
    public UgcBannerObject(uint bannerId, string entityId, Vector3 position, bool initialVisible, ushort defaultCollisionGroup)
    {
        BannerId = bannerId;
        EntityId = entityId ?? "";
        Position = position;
        DefaultCollisionGroup = defaultCollisionGroup;
        Visible = initialVisible;
        CollisionGroup = initialVisible ? defaultCollisionGroup : HiddenCollisionGroup;
    }

    /// <summary>UgcBannerObject::SetVisible (@0x140b9c770, ugcbannerobject.cpp:38-45): returns true when visibility changed.</summary>
    public bool SetVisible(bool visible)
    {
        if (Visible == visible) return false;
        Visible = visible;
        CollisionGroup = visible ? DefaultCollisionGroup : HiddenCollisionGroup;
        return true;
    }
}

/// <summary>
/// WorldService's banner map <c>m_708</c> (worldservice_1.cpp:5904, 8595-8635, 8760-8790):
/// rebuilt from field entities carrying mixin <see cref="MouseInteract.UgcBannerMixin"/> (<c>MS2UccProp</c>),
/// updated by <see cref="FieldBannerPacket"/> (RecvOp 0x113), and queried for the nearest visible banner.
/// </summary>
public sealed class UgcBannerRegistry
{
    readonly Dictionary<uint, UgcBannerObject> banners = new();

    /// <summary>Fired when a banner's visibility changes (entityId, visible, collisionGroup).</summary>
    public event Action<UgcBannerObject> VisibilityChanged;

    public int Count => banners.Count;
    public IEnumerable<UgcBannerObject> All => banners.Values;

    /// <summary>WorldService::RebuildUgcBanners (@0x141bda580, worldservice_1.cpp:8760-8774).</summary>
    public void Rebuild(IEnumerable<UgcBannerObject> objects)
    {
        banners.Clear();
        if (objects == null) return;
        foreach (var o in objects)
        {
            if (o == null) continue;
            banners[o.BannerId] = o;
        }
    }

    public void Clear() => banners.Clear();

    /// <summary>WorldService::FindUgcBanner (@0x141bda6d0, worldservice_1.cpp:8777).</summary>
    public UgcBannerObject Find(uint bannerId) => banners.TryGetValue(bannerId, out var o) ? o : null;

    /// <summary>WorldService::FUN_141bd9c20 (@0x141bd9c20, worldservice_1.cpp:8595-8635): applies mode 0 or 1 visibility updates.</summary>
    public int Apply(FieldBannerPacket packet)
    {
        if (packet == null) return 0;
        int changed = 0;
        foreach (var (id, visible) in packet.Entries)
        {
            if (!banners.TryGetValue(id, out var obj)) continue;
            if (!obj.SetVisible(visible)) continue;
            changed++;
            VisibilityChanged?.Invoke(obj);
        }
        return changed;
    }

    /// <summary>WorldService::FUN_141bd0220 (@0x141bd0220, worldservice_1.cpp:5904-5924): nearest visible banner strictly within maxDist.</summary>
    public UgcBannerObject FindNearestVisible(Vector3 pos, float maxDist)
    {
        UgcBannerObject best = null;
        float bestDistSq = maxDist * maxDist;
        foreach (var obj in banners.Values)
        {
            if (!obj.Visible) continue;
            float dSq = Vector3.DistanceSquared(pos, obj.Position);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = obj;
            }
        }
        return best;
    }

    /// <summary>Picks the nearest visible MS2UccProp banner hit by a ray in MS2 space (uipartydialog.cpp:3866-3890,
    /// FUN_141a8b460 fallback when mesh geometry is absent). Uses the standing pick sphere (<see cref="MouseInteract.UgcBannerPickSize"/>).
    /// Banners whose entity <paramref name="skip"/> takes (the ones whose meshes the caller tested already) are left out: the
    /// client picks only meshes, so a near miss beside a drawn banner is no hit.</summary>
    public bool TryPickBanner(Vector3 rayOrigin, Vector3 rayDir, out int bannerId, Func<string, bool> skip = null)
    {
        bannerId = 0;
        float bestDistSq = float.PositiveInfinity;
        var o = new Ms2.Formats.Model.Vec3(rayOrigin.X, rayOrigin.Y, rayOrigin.Z);
        var d = new Ms2.Formats.Model.Vec3(rayDir.X, rayDir.Y, rayDir.Z);
        foreach (var obj in banners.Values)
        {
            if (!obj.Visible || skip?.Invoke(obj.EntityId) == true) continue;
            var p = new Ms2.Formats.Model.Vec3(obj.Position.X, obj.Position.Y, obj.Position.Z);
            if (!MouseInteract.HitsStanding(o, d, p, MouseInteract.UgcBannerPickSize)) continue;
            float distSq = Vector3.DistanceSquared(rayOrigin, obj.Position);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bannerId = (int)obj.BannerId;
            }
        }
        return bestDistSq < float.PositiveInfinity;
    }
}

/// <summary>
/// RegistUgcAction (actionkeyobject.cpp:1736-1807, action key 0x10):
/// polls <see cref="UgcBannerRegistry.FindNearestVisible"/> within <c>RegistUgcDistance</c>, highlights the
/// selected banner entity, produces its action tooltip caption from <see cref="FieldBannerTable"/>, and opens
/// the banner upload flow on activation.
/// </summary>
public sealed class RegistUgcActionState
{
    /// <summary>RegistUgcAction::vfunc_5 (@0x140959ac0, actionkeyobject.cpp:1745).</summary>
    public const int ActionKey = MouseInteract.UgcBannerActionKey;   // 0x10

    readonly UgcBannerRegistry registry;

    public RegistUgcActionState(UgcBannerRegistry registry) => this.registry = registry;

    /// <summary>Currently polled banner object (<c>m_spEntity</c>).</summary>
    public UgcBannerObject Current { get; private set; }

    /// <summary>RegistUgcAction::HighlightUgcEntity (@0x140959d70, actionkeyobject.cpp:1801): (entityId, selected).</summary>
    public Action<string, bool> Highlight;

    /// <summary>RegistUgcAction::vfunc_2 (@0x1409599f0, actionkeyobject.cpp:1748): opens banner upload for the current banner.</summary>
    public Action<UgcBannerObject> OpenBanner;

    /// <summary>RegistUgcAction::vfunc_1 (@0x1409598c0, actionkeyobject.cpp:1763-1776): updates Current and highlight.</summary>
    public bool Poll(Vector3 playerPos, float maxDist)
    {
        var next = registry.FindNearestVisible(playerPos, maxDist);
        if (!ReferenceEquals(Current, next))
        {
            if (Current != null) Highlight?.Invoke(Current.EntityId, false);
            if (next != null) Highlight?.Invoke(next.EntityId, true);
            Current = next;
        }
        return Current != null;
    }

    /// <summary>RegistUgcAction::vfunc_3 (@0x140959a70, actionkeyobject.cpp:1756): clears highlight and selection.</summary>
    public void Leave()
    {
        if (Current != null) Highlight?.Invoke(Current.EntityId, false);
        Current = null;
    }

    /// <summary>RegistUgcAction::vfunc_2 (@0x1409599f0, actionkeyobject.cpp:1748): triggers OpenBannerUpload when Current is set.</summary>
    public bool Use()
    {
        if (Current == null) return false;
        OpenBanner?.Invoke(Current);
        return true;
    }

    /// <summary>
    /// RegistUgcAction::vfunc_6 (@0x140959ae0, actionkeyobject.cpp:1779-1798):
    /// common string 0x64d (ad 0), 0x637 (ad 1), or 0x65b (ad 2) when the banner belongs to the current field.
    /// </summary>
    public string Caption(FieldBannerTable table, int fieldId, Func<int, string> common)
    {
        if (Current == null || table == null || common == null) return "";
        var banner = table.GetBanner((int)Current.BannerId);
        if (banner == null || banner.Field != fieldId) return "";
        return banner.Ad switch
        {
            0 => common(0x64d) ?? "",
            1 => common(0x637) ?? "",
            2 => common(0x65b) ?? "",
            _ => "",
        };
    }
}

/// <summary>
/// Unk_DateParts and packed date+hour key helpers (unit_14088dbf0_ugcreservationdatehelpers.cpp:44-165):
/// <c>FUN_14088dbf0</c> packs <c>(YYYYMMDD, hour)</c> as decimal <c>"%08d%05d"</c> = <c>date * 100000L + hour</c>.
/// </summary>
public readonly record struct UgcReserveDate(long UnixSeconds, int Date, int Hour, int Year, int Month, int Day, int DayOfWeek, int Minute)
{
    /// <summary>FUN_14088dbf0 (@0x14088dbf0): "%08d%05d" packed key.</summary>
    public static ulong PackKey(int date, int hour) => (ulong)(date * 100000L + hour);

    public ulong PackedKey => PackKey(Date, Hour);

    /// <summary>FUN_14088dfa0 / FUN_14088e170 (@0x14088dfa0, @0x14088e170): builds parts from unix seconds + hour offset.
    /// The parts come from CMsTime (GetYear .. GetMinute, all through CMsTime::GetLocalTm, mstime.cpp:238): the zone
    /// the server gave the client, not the PC's own zone. The server reads the date and hour of a reservation in that
    /// zone, so a PC in another zone picked hours the server took as already over and left out of its reply
    /// (FUN_141b35540 then fails with 0x2b, GitHub issue #137).</summary>
    public static UgcReserveDate FromUnixSeconds(long unixSeconds, int hourOffset = 0)
    {
        long t = unixSeconds + (long)hourOffset * 3600L;
        if (t <= 0) return new UgcReserveDate(0, 0, 0, 0, 0, 0, 0, 0);
        var dt = Ms2.Net.MsTime.LocalTm(t);
        int date = dt.Year * 10000 + dt.Month * 100 + dt.Day;
        return new UgcReserveDate(t, date, dt.Hour, dt.Year, dt.Month, dt.Day, (int)dt.DayOfWeek, dt.Minute);
    }

    /// <summary>FUN_14088dff0 / FUN_14088e0f0: shifts an existing date record by <paramref name="hourOffset"/> hours.</summary>
    public UgcReserveDate AddHours(int hourOffset) => FromUnixSeconds(UnixSeconds, hourOffset);

    /// <summary>Unk_DateParts::GetDateText (@0x14088e040): FormatStringId(0x56a, month, day, weekdayName).</summary>
    public string FormatDateText(Func<int, string> common, Func<int, string> weekday)
    {
        string pattern = common?.Invoke(0x56a) ?? "{0}/{1} ({2})";
        string dayName = weekday?.Invoke(DayOfWeek) ?? DayOfWeek.ToString(CultureInfo.InvariantCulture);
        return Ms2.Quest.ClientFormat.Format(pattern, Month, Day, dayName);
    }
}
