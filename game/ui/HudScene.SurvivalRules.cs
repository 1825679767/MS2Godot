using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The global client's own rules on a Mushking Royale field (map types 15 and 16): the closed bag tabs
/// (<see cref="SurvivalItemRule"/>), the skills that cannot be cast, the veiled stat points, the skill book that stays shut and the
/// target bar that stays hidden. The Korean client has none of them, so they go by the session (offline by the data's locale).
/// </summary>
public partial class HudScene
{
    SurvivalItemRule survivalItems;
    string survivalFieldBlock;
    bool survivalField;

    /// <summary>The own field is a Mushking Royale field of a global session; offline, one of the global data, read once per field.</summary>
    bool OnGlobalSurvivalField()
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) return live.GlobalSurvivalKind != Ms2.Ui.Skills.SurvivalFieldRules.None;
        if (xblock != survivalFieldBlock)
        {
            if (CurrentFieldMapType() is not { } mapType) return false;
            survivalFieldBlock = xblock;
            survivalField = Ms2.Ui.Skills.SurvivalFieldRules.Kind(Ms2.Ui.LobbyFeatures.LocaleOf(assets.Packs) == "NA", mapType) != Ms2.Ui.Skills.SurvivalFieldRules.None;
        }
        return survivalField;
    }

    /// <summary>FUN_140a661e0 of an item id: true, its notice shown, when the field closes the item's tab.</summary>
    bool SurvivalItemRefused(int itemId) => (survivalItems ??= new SurvivalItemRule
    {
        OnSurvivalField = OnGlobalSurvivalField,
        Data = id => hudModel.Tables.Items.Get(id),
        TabOf = id => (slotKinds ??= new Ms2Godot.Net.ItemKinds(assets.Packs)).TabOf(id),
        TabName = InventoryTabName,
        Common = key => hudModel.Tables.Common(key),
        Notice = SystemNoticeText,
    }).Refused(itemId);
}
