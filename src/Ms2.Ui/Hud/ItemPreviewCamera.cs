using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemPreview::SetupCameraForItem (@0x140d3d600, itempreview.cpp:364-447): the angle the preview turns its avatar to for the
/// shown item and the zoom steps the PC camera starts out from. FUN_141b48480 and GetPreviewFrameWidth (uiugcitemeditdialog.cpp:
/// 2243-2267) are the angle tables, <see cref="Ms2.Ui.RideeAvatar.PreviewAngle"/> and <see cref="GemAngle"/>.
/// </summary>
public static class ItemPreviewCamera
{
    /// <summary>The camera settings ApplyCharCamera leaves for a PC avatar after SetupCameraForItem: m_fMinDistance 1000, 5 steps.</summary>
    /// <summary>The item type FUN_14053d460 / FUN_1418bcfc0 take for an instrument.</summary>
    public const int InstrumentItemType = 0x17;

    /// <summary>The kind ApplyItemToAvatar sends to AvatarPC::PlayInstrument (itempreview.cpp:604-612): type 0x17 on the KMS data. The GMS2
    /// files do not write that type; their instrument items carry the OpenInstrument function (INFERRED, InstrumentItemTests).</summary>
    public static bool IsInstrumentItem(ItemData data) => data.Type == InstrumentItemType || data.FunctionName == "OpenInstrument";
    public const float PcMinDistance = 1000f;
    public const int PcSteps = 5;

    /// <summary>GetPreviewFrameWidth (@0x141b48500): 316 for a gem of type 6, else 300 (the angle a gem's preview turns to).</summary>
    public static float GemAngle(int gemType) => gemType == 6 ? 316f : 300f;

    /// <summary>
    /// The angle SetupCameraForItem's first chain gives <c>m_spAvatar-&gt;vfunc_19(angle, 0)</c>, or null when no branch matches
    /// (the avatar keeps the angle it was made with): an equip item (FUN_14053cbc0) whose model has a first group type takes
    /// FUN_141b48480(1, slot); an install item FUN_141b48480(0xb, 0) when its object is an install npc control (FUN_1408b5f70) else
    /// (6, 0); a pet item (0xb, 0); a gem GetPreviewFrameWidth(its type). <paramref name="data"/> is the package's own data for a
    /// package item (SetupCameraForItem's spData).
    /// </summary>
    public static float? Angle(ItemData data, GameTables tables)
    {
        if (data == null) return null;
        int slot = tables?.ItemModels.Get(data.ItemPreset)?.FirstSlotType ?? 0;
        if (slot != 0 && data.IsEquip) return RideeAvatar.PreviewAngle(1, slot);
        if (data.IsInstallItem)
            return RideeAvatar.PreviewAngle(IsInstallNpcControl(data, tables) ? 11 : 6);
        if (data.IsPetItem) return RideeAvatar.PreviewAngle(11);
        if (data.IsGemItem) return GemAngle(data.GemSubtype);
        return null;
    }

    /// <summary>The cube avatar's camera (itempreview.cpp:422-428): ApplyCubeCamera's preset (the UgcshopCubeCamera constants) with
    /// m_fMinDistance 300, the eye added to the target. The same for every furnishing, whatever its size.</summary>
    public static Shop.MeratPreviewCamera Cube(GameTables tables) =>
        Shop.MeratPreviewCamera.For(2, null, tables, null) is { } preset ? preset with { Farthest = 300f } : null;

    /// <summary>FUN_1408b5f70 (ugcmapoptions.cpp:794): the item's install object is an enabled function cube of control type 0xb
    /// (IsInstallNpcControlType, objectdata.cpp:711).</summary>
    public static bool IsInstallNpcControl(ItemData data, GameTables tables) =>
        data != null && data.InstallObjCode != 0 && tables?.ObjectDataOf(data.InstallObjCode)?.Cube is { Enabled: true, ControlType: 0xb };

    /// <summary>The PC camera's m_nStepsDone (:411-425): 2 for FUN_141b48710's kinds (an emotion, skill, instrument or ride item), a gem of
    /// type 5 or 6 1, type 8 2; else 0.</summary>
    public static int StepsDone(ItemData data)
    {
        if (data == null) return 0;
        if (data.IsEmotionItem || data.IsSkillItem || IsInstrumentItem(data) || data.IsRideItem) return 2;
        return data.GemSubtype switch { 5 or 6 => 1, 8 => 2, _ => 0 };
    }
}
