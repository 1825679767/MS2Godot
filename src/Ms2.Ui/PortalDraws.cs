using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// The field's draws of the portal entities, following CPortal's shown flag. The client draws an entity by its IsVisible
/// (0xa0b6b179, the Renderable mixin's), and CPortal sets that flag on the portal's entity, with IsStatic = !shown and
/// PortalEnable = glow (CPortal::SetShownAndGlow @0x14169cd50, FUN_14169ce50 @0x14169ce50, SetShown @0x14169cf90;
/// portal.cpp:420-464). It does so on the register (WorldService::RegisterPortal: SetGlow, SetShown, then the quest mask
/// FUN_14169d0e0), on every quest mask run (WorldService FUN_141bd3880 on the quest manager's dirty flag), on FieldPortal
/// mode 2 (SetFieldObjectFlags, worldservice_1.cpp:4131-4138) and on the start tick (portal.cpp:281-295). A portal the server
/// never registers keeps its xblock IsVisible, and mode 1 (RemoveFieldObject, worldservice_1.cpp:4054-4079) leaves a bound
/// xblock entity's flags as they were. A portal's model is built whatever its load IsVisible, and drawn from here.
/// </summary>
public sealed class PortalDraws
{
    readonly Action<FieldEntity, bool> show;
    LivePortals bound;

    /// <param name="show">Shows or hides the draws of an entity; an entity with no draw is ignored.</param>
    public PortalDraws(Action<FieldEntity, bool> show) => this.show = show;

    /// <summary>The field's registered portals: each bound entity is drawn by its shown flag now, then on every change.</summary>
    public void Bind(LivePortals portals)
    {
        Detach();
        if (portals == null) return;
        bound = portals;
        foreach (var p in portals.All) Apply(p);
        portals.ShownChanged += Apply;
    }

    public void Detach()
    {
        if (bound != null) bound.ShownChanged -= Apply;
        bound = null;
    }

    void Apply(LivePortal p)
    {
        if (p.Entity != null) show(p.Entity, p.Shown);
    }
}

/// <summary>
/// The model of a spawned portal. WorldService::RegisterPortal makes a spawned type's entity from its template
/// (Portal_Type_A for type 4, MS2RoomEnterPortal for the others; worldservice_1.cpp:9035-9046) and, when the packet's model
/// name is not empty, sets it as the entity's NifAsset (0x770e5fc6, FUN_140de0cb0 of the name; :9056-9061); without one the
/// template's own NifAsset stays (Portal_Type_A's is a model, MS2RoomEnterPortal's is empty: nothing is drawn). The asset web
/// finds an asset by its name, and every NIF's name is its file's base name (asset-web-metadata name.nt and relpath.nt:
/// 29686 NIFs, no other name), so the name is looked up as "name.nif" in the model archives, effects first.
/// </summary>
public static class SpawnedPortalModel
{
    /// <summary>The model archives searched for a model name, in order.</summary>
    public static readonly string[] Archives =
    {
        "Resource/Model/Effect", "Resource/Model/Map", "Resource/Model/Npc", "Resource/Model/Item", "Resource/Model/Character",
        "Resource/Model/Tool",
    };

    /// <summary>A registered portal with an entity made from a template (a spawned type), not a bound xblock entity.</summary>
    public static bool Draws(LivePortal p) => p != null && p.HasEntity && p.Entity == null;

    /// <summary>The flat model RegisterPortal makes a spawned type's entity from.</summary>
    public static string Template(byte type) => type == 4 ? "Portal_Type_A" : "MS2RoomEnterPortal";

    /// <summary>The archive entry the portal's entity draws: its sent model name, else its template's NifAsset; nulls for none.</summary>
    public static (string Archive, string Entry) Resolve(PackSet packs, FlatLibrary flats, AssetIndex assets, LivePortal p)
    {
        if (packs == null || p == null) return (null, null);
        if (!string.IsNullOrEmpty(p.Model)) return ByName(packs, p.Model);
        string nif = null;
        flats?.Get(Template(p.Type))?.Props.TryGetValue("NifAsset", out nif);
        return string.IsNullOrEmpty(nif) || assets == null ? (null, null) : assets.Resolve(nif);
    }

    /// <summary>The mesh name whose base map CPortal::ApplyMinimapTexture (@0x14169ba90, portal.cpp:210-231; GMS2 @0x140bc5b60)
    /// replaces with the target field's minimap texture.</summary>
    public const string ThemeImagePlaneName = "Theme_Image_Plane";

    /// <summary>The pack archive holding the minimap images named in &lt;minimap&gt;&lt;image name="..."/&gt;.</summary>
    public const string ImageArchive = "Resource/Image";

    /// <summary>
    /// Whether the client applies the target field's minimap texture to <see cref="ThemeImagePlaneName"/> on load
    /// (CPortal::FUN_14169c280 @0x14169c280, portal.cpp:301-319; GMS2 @0x140bc6140): type 6 (quest) always, and types 3
    /// (event / massive) and 0x10 (home OX) when the portal carries a non-empty tooltip owner name (m_strTip).
    /// </summary>
    public static bool AppliesMinimapTexture(LivePortal p) =>
        p != null && AppliesMinimapTexture(p.Type, p.OwnerName);

    /// <summary>CPortal::FUN_14169c280 (@0x14169c280, portal.cpp:301-319; GMS2 @0x140bc6140) minimap-swap gate.</summary>
    public static bool AppliesMinimapTexture(byte type, string ownerName) =>
        type == 6 || (type is 3 or 0x10 && !string.IsNullOrEmpty(ownerName));

    /// <summary>
    /// The entity's Scale property (0x2d7cad2d): 1.5 for type 0x10 (home OX) portals, 1 for all other types
    /// (CPortal::FUN_14169d3a0 @0x14169d3a0, portal.cpp:535-545; GMS2 @0x140bc61a6 in @0x140bc6140).
    /// </summary>
    public static float Scale(LivePortal p) => p != null ? Scale(p.Type) : 1f;

    /// <summary>CPortal::FUN_14169d3a0 (@0x14169d3a0, portal.cpp:535-545; GMS2 @0x140bc61a6) portal scale rule.</summary>
    public static float Scale(byte type) => type == 0x10 ? 1.5f : 1f;

    /// <summary>
    /// The <see cref="ImageArchive"/> entry for <paramref name="p"/>'s target field minimap texture, or null when the portal
    /// does not apply one (<see cref="AppliesMinimapTexture(LivePortal)"/>), has no target field, or the target field has no
    /// minimap image in the packs (CPortal::ApplyMinimapTexture @0x14169ba90, portal.cpp:198-240; GMS2 @0x140bc5b60).
    /// </summary>
    public static string ResolveMinimapImage(PackSet packs, LivePortal p) =>
        AppliesMinimapTexture(p) ? ResolveMinimapImage(packs, p.TargetMap) : null;

    /// <summary>
    /// The <see cref="ImageArchive"/> entry for <paramref name="targetMap"/>'s minimap image
    /// (CFieldDataCli::Find -> m_spMinimap->m_strImageName, fielddatacli.cpp:357, portal.cpp:221-229), or null when absent.
    /// </summary>
    public static string ResolveMinimapImage(PackSet packs, int targetMap)
    {
        if (packs == null || targetMap == 0) return null;
        var fd = FieldData.FindById(packs, targetMap);
        if (string.IsNullOrEmpty(fd?.XBlock)) return null;
        string xblockEntry = MapXBlock.Entry(fd.XBlock);
        if (!packs.Exists(MapXBlock.Archive, xblockEntry)) return null;
        var imagePath = (string)MapXBlock.Load(packs, fd.XBlock).Root?.Element("minimap")?.Element("image")?.Attribute("name");
        if (string.IsNullOrEmpty(imagePath)) return null;
        var norm = imagePath.Replace('\\', '/');
        int at = norm.IndexOf("/Image/", StringComparison.OrdinalIgnoreCase);
        string entry = (at >= 0 ? norm[(at + 7)..] : norm).ToLowerInvariant();
        return packs.Exists(ImageArchive, entry) ? entry : null;
    }

    /// <summary>The archive entry of a model name, or nulls when no model archive has it.</summary>
    public static (string Archive, string Entry) ByName(PackSet packs, string model)
    {
        string file = model + ".nif";
        foreach (var a in Archives)
        {
            string entry;
            try { entry = packs.FindByFileName(a, file); }
            catch (FileNotFoundException) { continue; }
            if (entry != null) return (a, entry);
        }
        return (null, null);
    }
}
