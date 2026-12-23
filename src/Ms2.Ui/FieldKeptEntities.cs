using System;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// The map entities the field keeps once it is built (FieldContents.Map): the build has placed props, cubes, actors, npc
/// spawns and portals, and a town's full entity list is tens of MB held for the field's life, so only the entities a later
/// reader takes stay. Every such reader's models are listed here; a reader whose models are missing finds none.
/// </summary>
public static class FieldKeptEntities
{
    /// <summary>
    /// The readers: the minimap's taxi station and map objects (HudScene IsModel: the model or a mixin of that name), its
    /// trigger marks (<see cref="MinimapIcons.TriggerMarkModels"/>), its telescopes, the interact objects of the minimap and the quest
    /// navigation list (MS2InteractObject), the sale posts the house marks are made for (HudScene.HouseMarksOnEntry, the
    /// MS2SalePost model, cubemapinformationservice_3.cpp:4027-4032) and the models a billboard or reactor install refuses
    /// near (<see cref="BillboardInstallEnv.RestrictedEntityModels"/>).
    /// </summary>
    public static bool Kept(FieldEntity e) =>
        IsModel(e, "MS2TaxiStation") || IsModel(e, "MS2Minimap") || IsModel(e, MinimapIcons.TelescopeModel)
        || e.HasMixin("MS2InteractObject") || e.HasMixin("MS2SalePost")
        || Array.Exists(MinimapIcons.TriggerMarkModels, e.HasMixin)
        || Array.Exists(BillboardInstallEnv.RestrictedEntityModels, r => IsModel(e, r.Model));

    static bool IsModel(FieldEntity e, string model) =>
        string.Equals(e.ModelName, model, StringComparison.OrdinalIgnoreCase) || e.HasMixin(model);
}
