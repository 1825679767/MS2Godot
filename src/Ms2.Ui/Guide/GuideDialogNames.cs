using System;
using System.Collections.Generic;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Guide;

/// <summary>
/// The dialogs the guide opens or looks up by id (CGuideActionOpenDialog::vfunc_3 @0x141383070, guideaction.cpp:377-392; the
/// arrows' GuideUIById, uiguideeventarrow.cpp:629-657): the id's type name (GetTypeName) and the name's id. A dialog the
/// guide data names but this table does not hold is not opened.
/// </summary>
public static class GuideDialogNames
{
    public static readonly Dictionary<int, string> ById = new()
    {
        [0x2711] = "MyInfoDialog",
        [0x4e21] = "SystemMenuDialog",
        [0x4e2d] = "InventoryDialog",
        [0x4e3e] = "QuestDialog",
        [0x4e42] = "WorldMapDialog",
        [0x4e49] = "MailListDialog",
        [0x4e4d] = "CommunityDialog",
        [0x4e73] = "AchieveDialog",
        [0x4e7a] = "DynamicAction",
        [0x4e85] = "ConstructHelpDialog",
        [0x4e97] = "BlackMarketDialog",
        [0x4ec1] = "MeratMarketDialog",
        [0x4ed8] = "HomeInfoDialog",
        [0x4ef3] = "GameOptionDialog",
        [0x4ef6] = "SkillCompactControl",
        [0x4efa] = "LevelUpGuideDialog",
        [0x4f0b] = "GameDictionaryDialog",
        [0x4f18] = "LearningQuestDialog",
        [0x4f1c] = "DungeonSearchDialog",
        [0x4f1e] = "MasteryDialog",
        [0x4f24] = "GameRankingDialog",
        [0x4f2d] = "SkillBookTreeDialog",
        [0x4f2f] = "LevelUpPackageDialog",
        [0x4f67] = "AdventureLevelDialog",
        [0x4f80] = "ChatEmoticonDialog",
        [0x4f84] = "DungeonControlCenter",
        [0x4f87] = "AdventureLevelOldDialog",
        [GuildDialogController.UiId] = "GuildDialog",
        [ClubDialogController.UiId] = "ClubDialog",
        [PartySearchDialogController.UiId] = "PartySearchDialog",
        [LapenshardSystemController.UiId] = "LapenshardSystemDialog",
        [GameMenuController.CharacterAbilityUiId] = "CharacterAbilityDialog",
        [BeautyListDialogController.UiId] = "BeautyListDialog",
        [ChangeJobDialogController.UiId] = "ChangeJobDialog",
        [DailyMissionController.UiId] = "DailyMissionDialog",
        [WeddingDialogController.UiId] = "WeddingDialog",
        [QuestPostBoxDialogController.UiId] = "QuestPostBoxDialog",
        [ArcadeMainDialogController.UiId] = "ArcadeMainDialog",
        [PetSystemDialogController.UiId] = "PetSystemDialog",
        [ClosetDialogController.UiId] = "ClosetDialog",
        [0x4ee6] = "FishingBookDialog",
        [KeySettingSelectController.UiId] = "KeySettingSelectDialog",
        [KeyboardGuideDialogController.UiId] = "KeyboardGuideDialog",
        [TimeRunEventDialogController.UiId] = "TimeRunEventDialog",
    };

    public static readonly Dictionary<string, int> IdByName = Build();

    static Dictionary<string, int> Build()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ById) map[kv.Value] = kv.Key;
        map["SkillBookTreeDialog_jobchange01"] = 0x4f2d;
        return map;
    }
}
