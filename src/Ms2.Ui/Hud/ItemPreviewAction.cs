using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemPreview::ApplyItemToAvatar's action branches (@0x140d3eb30, itempreview.cpp:604-612) for one item on a PC avatar, in the
/// client's order: a skill item enters the glide state (UIAvatarPC::FUN_1418bced0 with CItemData::GetGlideItemId), an emotion item
/// its emotion skill (FUN_1418bce80), an instrument item its instrument (FUN_1418bcfc0 -> AvatarPC::PlayInstrument), a ride item
/// mounts its ridee (FUN_1418bd050 -> AvatarPC::ShowRidee). Null for every other kind (the equipment branch dresses those).
/// </summary>
public sealed class ItemPreviewAction
{
    /// <summary>The item the action is of.</summary>
    public ItemData Data { get; private init; }
    /// <summary>FUN_1418bced0: the glide state with the Table/glideData.xml row <see cref="GlideItemId"/>.</summary>
    public bool Glide { get; private init; }
    public int GlideItemId { get; private init; }
    /// <summary>FUN_1418bce80: the emotion skill row; null for no emotion (or a skill id with no row).</summary>
    public Skills.SkillData Emotion { get; private init; }
    /// <summary>FUN_1418bcfc0: the instrument row (null for none or no row) and the item id.</summary>
    public InstrumentTable.Instrument? Instrument { get; private init; }
    public int InstrumentItemId { get; private init; }
    /// <summary>FUN_1418bd050: the mount item and its riding row (GetRideeId); 0 for no ride.</summary>
    public int RideItemId { get; private init; }
    public int RideId { get; private init; }

    /// <summary>Whether ApplyItemToAvatar takes one of the action branches for <paramref name="d"/> (the same tests
    /// <see cref="ItemPreviewController"/> applies: IsSkillItem, FUN_14053ce40, FUN_14053cd50 with an instrument id, IsRideItem).</summary>
    public static bool IsAction(ItemData d) =>
        d != null && (d.IsSkillItem || d.IsEmotionItem || (ItemPreviewCamera.IsInstrumentItem(d) && d.InstrumentId > 0) || d.IsRideItem);

    /// <summary>The action of <paramref name="d"/>, or null when the item takes no action branch.</summary>
    public static ItemPreviewAction For(ItemData d, GameTables tables)
    {
        if (!IsAction(d)) return null;
        if (d.IsSkillItem) return new ItemPreviewAction { Data = d, Glide = true, GlideItemId = d.GlideItemId };
        if (d.IsEmotionItem) return new ItemPreviewAction { Data = d, Emotion = tables?.Skills.GetSkillData((uint)d.SkillId) };
        if (ItemPreviewCamera.IsInstrumentItem(d) && d.InstrumentId > 0)
            return new ItemPreviewAction { Data = d, Instrument = tables?.Instruments.FindInstrument(d.InstrumentId), InstrumentItemId = d.Id };
        return new ItemPreviewAction { Data = d, RideItemId = d.Id, RideId = d.RideeId };
    }
}
