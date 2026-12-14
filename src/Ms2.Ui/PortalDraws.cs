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
