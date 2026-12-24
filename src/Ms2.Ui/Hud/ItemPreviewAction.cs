using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemPreview::ApplyItemToAvatar's action branches (@0x140d3eb30, itempreview.cpp:604-612) for one item on a PC avatar, in the
/// client's order: a skill item enters the glide state (UIAvatarPC::FUN_1418bced0 with CItemData::GetGlideItemId), an emotion item
/// its emotion skill (FUN_1418bce80), an instrument item its instrument (FUN_1418bcfc0 -> AvatarPC::PlayInstrument), a ride item
/// mounts its ridee (FUN_1418bd050 -> AvatarPC::ShowRidee); after them the gem branch (itempreview.cpp:613-620): a gem of subtype 5,
/// 8 or 6 is put on the avatar (FUN_1418bc110 -> AvatarPC::EquipItem, avatarpc.cpp:611: the tomb stone, fishing and swim states).
/// Null for every other kind (the package and equipment branches dress those).
/// The global client plays the item's skill instead of the first branch (@0x140a23900 -> AvatarPC::PlaySkill @0x140554340): the
/// skill's own state. Every skill item of its data names a glide skill, whose state is the same glide with the skill's own row, and
/// that row is what <see cref="GlideItemId"/> finds there, so the branch shows the same in both.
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
    /// <summary>FUN_1418bc110: the gem's subtype (5, 8 or 6; 0 for no gem), its item and the gem's data id (CreateGem(subtype,
    /// Param1) of ItemPreview::CreatePreviewItem, itempreview.cpp:246-251, unless the item has its gem).</summary>
    public int GemKind { get; private init; }
    public int GemItemId { get; private init; }
    public int GemDataId { get; private init; }

    /// <summary>The gem kinds ApplyItemToAvatar puts on the avatar (itempreview.cpp:615-616).</summary>
    public static bool IsGem(ItemData d) => d != null && d.GemSubtype is 5 or 8 or 6;

    /// <summary>Whether ApplyItemToAvatar takes one of the action branches or the gem branch for <paramref name="d"/> (the same
    /// tests <see cref="ItemPreviewController"/> applies: IsSkillItem, FUN_14053ce40, FUN_14053cd50 with an instrument id,
    /// IsRideItem, IsGemItem of subtype 5, 8 or 6).</summary>
    public static bool IsAction(ItemData d) =>
        d != null && (d.IsSkillItem || d.IsEmotionItem || (ItemPreviewCamera.IsInstrumentItem(d) && d.InstrumentId > 0) || d.IsRideItem || IsGem(d));

    /// <summary>The action of <paramref name="d"/>, or null when the item takes no action branch.</summary>
    public static ItemPreviewAction For(ItemData d, GameTables tables) => For(d, 0, tables);

    /// <summary>The action of <paramref name="item"/> (its gem's data id from the item's gem block when it has one).</summary>
    public static ItemPreviewAction For(Item item, GameTables tables) =>
        item == null ? null : For(item.Data, item.Record?.GemId ?? 0, tables);

    static ItemPreviewAction For(ItemData d, int gemId, GameTables tables)
    {
        if (!IsAction(d)) return null;
        if (d.IsSkillItem) return new ItemPreviewAction { Data = d, Glide = true, GlideItemId = d.GlideItemId };
        if (d.IsEmotionItem) return new ItemPreviewAction { Data = d, Emotion = tables?.Skills.GetSkillData((uint)d.SkillId) };
        if (ItemPreviewCamera.IsInstrumentItem(d) && d.InstrumentId > 0)
            return new ItemPreviewAction { Data = d, Instrument = tables?.Instruments.FindInstrument(d.InstrumentId), InstrumentItemId = d.Id };
        if (d.IsRideItem) return new ItemPreviewAction { Data = d, RideItemId = d.Id, RideId = d.RideeId };
        return new ItemPreviewAction { Data = d, GemKind = d.GemSubtype, GemItemId = d.Id, GemDataId = gemId != 0 ? gemId : d.GemParam };
    }
}
