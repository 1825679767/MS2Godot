using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// WorldService's UGC banner registry (<see cref="UgcBannerRegistry"/>, <c>m_708</c>, worldservice_1.cpp:5904, 8595-8635,
/// 8760-8790) and <see cref="RegistUgcActionState"/> (action key 0x10, actionkeyobject.cpp:1736-1807).
/// </summary>
public partial class LiveSession
{
    public readonly UgcBannerRegistry BannerRegistry = new();

    /// <summary>The banners' pictures (CUgcManager's banner map, m_mapBanner): set by the HUD's ugc manager; the field draws them.</summary>
    public Ms2.Ui.Hud.UgcBannerPictures BannerPictures { get; set; }
    RegistUgcActionState registUgcAction;

    /// <summary>RegistUgcAction (action key 0x10).</summary>
    public RegistUgcActionState RegistUgcAction => registUgcAction ??= new RegistUgcActionState(BannerRegistry)
    {
        OpenBanner = obj => OpenUgcBannerRequested?.Invoke((int)obj.BannerId, FieldId ?? 0),
    };

    /// <summary>Fired when RegistUgcAction (0x10) is activated on a banner: (bannerId, fieldId).</summary>
    public event Action<int, int> OpenUgcBannerRequested;

    /// <summary>Inbound UGC banner messages (modes 0x12, 0x14, 0x07, 0x08, 0x06, 0x00).</summary>
    public event Action<UgcMessage> UgcBannerMessage;

    /// <summary>WorldService::RebuildUgcBanners (@0x141bda580, worldservice_1.cpp:8760): indexes MS2UccProp entities.</summary>
    void AttachUgcBanners(IReadOnlyList<FieldEntity> entities)
    {
        // the old field's selection goes before its banners do: no highlight is left on a banner that is not in the new map
        RegistUgcAction.Leave();
        UgcBanners.Clear();
        if (entities == null) { BannerRegistry.Clear(); return; }
        var list = new List<UgcBannerObject>();
        foreach (var e in entities)
        {
            if (!e.HasMixin(MouseInteract.UgcBannerMixin)) continue;
            UgcBanners.Add(e.Position);
            int id = (int)e.Number(UgcBannerObject.BannerIdProperty, 0);
            bool vis = e.Bool("IsVisible", true);
            ushort group = (ushort)Math.Clamp((int)e.Number("PropCollisionGroup", 0), 0, ushort.MaxValue);
            var pos = new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
            list.Add(new UgcBannerObject((uint)id, e.Raw?.Id ?? "", pos, vis, group));
        }
        BannerRegistry.Rebuild(list);
    }

    /// <summary>
    /// The field's banners go with it: WorldService's field teardown FUN_141bbc580 empties m_708 (worldservice_1.cpp:10084)
    /// on a field leave and on the game state's leave, so no poll or FieldBanner state reaches the old field's objects. The
    /// banners' object textures go too (FUN_1418894d0, ugcmanager_4.cpp:2639, called from the same teardown at
    /// worldservice_1.cpp:10100): the shown pictures and the decoded banner textures are released; the registrations stay
    /// (m_mapBanner is only emptied by the manager's dtor) and the server resends them on the next field's load.
    /// </summary>
    void ClearUgcBanners()
    {
        RegistUgcAction.Leave();
        UgcBanners.Clear();
        BannerRegistry.Clear();
        BannerPictures?.FieldLeft();
        ProfileImageService.ReleaseFieldBanners();
    }

    /// <summary>Inbound FieldBanner (RecvOp 0x113 KMS / 0x115 GMS2): WorldService::FUN_141bd9c20.</summary>
    void OnFieldBanner(Ms2.Net.Wire.RawPacket p)
    {
        var pkt = FieldBannerPacket.Read(p.Reader());
        int changed = BannerRegistry.Apply(pkt);
        if (LiveCheck) GD.Print($"live: field banner mode {pkt.Mode} entries {pkt.Entries.Count} changed {changed}");
    }

    /// <summary>RegistUgcAction::vfunc_1 (@0x1409598c0, actionkeyobject.cpp:1763): polls nearest visible banner.</summary>
    public bool PollUgcBanner(Vec3 playerMs2)
    {
        if (BannerRegistry.Count == 0) return false;
        float maxDist = CaptionTables().RegistUgcDistance;
        return RegistUgcAction.Poll(new System.Numerics.Vector3((float)playerMs2.X, (float)playerMs2.Y, (float)playerMs2.Z), maxDist);
    }

    /// <summary>RegistUgcAction::vfunc_2 (@0x1409599f0, actionkeyobject.cpp:1748): opens banner upload.</summary>
    public bool UseUgcBanner() => RegistUgcAction.Use();

    /// <summary>RegistUgcAction::vfunc_3 (@0x140959a70, actionkeyobject.cpp:1756): clears banner selection.</summary>
    public void LeaveUgcBanner() => RegistUgcAction.Leave();

    /// <summary>RegistUgcAction::vfunc_6 (@0x140959ae0, actionkeyobject.cpp:1779): action tooltip caption.</summary>
    public string UgcBannerCaption()
    {
        var t = CaptionTables();
        return RegistUgcAction.Caption(t.FieldBanners, FieldId ?? 0, t.Common);
    }
}
