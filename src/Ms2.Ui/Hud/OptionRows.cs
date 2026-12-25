namespace Ms2.Ui.Hud;

/// <summary>What a part of an options page is.</summary>
public enum OptionKind { Line, Heading, Note, Value, Check, Radio, Slider, Drop, Button, Input, Text, Keys }

/// <summary>One part of a client options page where the original has it, with every optional part above it hidden.</summary>
/// <param name="Text">Its label or heading, a string key; a heading names the setting of the control under it.</param>
/// <param name="Feature">The feature it is there with, 0 for always.</param>
/// <param name="Needs">The control whose absence from the player's movie takes it away; null: its own name.</param>
/// <param name="Adds">How far it moves what is under it when it shows.</param>
public sealed record OptionRowDef(OptionKind Kind, string Name, string Text, double X, double Y, double Width, double Height)
{
    public int Feature { get; init; }
    public string Needs { get; init; }
    public double Adds { get; init; }
    public float Min { get; init; }
    public float Max { get; init; }
    public float Step { get; init; }
    public string Tip { get; init; }
    /// <summary>The row's tooltip has a picture, told by the controller.</summary>
    public bool PictureTip { get; init; }
    /// <summary>The radio buttons of one setting.</summary>
    public string Group { get; init; }
    /// <summary>It shows once the dialog says so (<see cref="Ms2.Formats.Options.IOptionTab.SetClipShown"/> of this clip).</summary>
    public string Clip { get; init; }
}

/// <summary>
/// The client's own options pages: what stands on each, where, and what a slider goes from and to. The places are those of the pages'
/// symbols in the player's movie; labels, ranges and the rows a feature brings were read off the running window on both data sets
/// (a test compares them with the movie's again).
/// </summary>
public static class OptionRows
{
    public const double LineWidth = 487, RowHeight = 31;
    /// <summary>The symbol of a page in the movie, by the page's key; null for a page that is not the client's.</summary>
    public static string SymbolOf(int page) => page switch
    {
        1 => "gameoption_tab_camera", 2 => "gameoption_tab_interface", 3 => "gameoption_tab_status", 4 => "gameoption_tab_battle",
        5 => "gameoption_tab_community", 6 => "gameoption_tab_graphic", 7 => "gameoption_tab_sound", 8 => "gameoption_tab_gamepad",
        >= 9 and <= 13 => "gameoption_tab_input", 14 => "gameoption_tab_language", 15 => "gameoption_tab_personalinfoagreement", _ => null,
    };

    public static IReadOnlyList<OptionRowDef> Of(int page) => page switch
    {
        1 => camera ??= Camera(), 2 => face ??= Interface(), 3 => status ??= Status(), 4 => battle ??= Battle(), 5 => community ??= Community(),
        6 => graphics ??= Graphics(), 7 => sound ??= Sound(), 8 => pad ??= GamePad(), >= 9 and <= 13 => keys ??= Keys(),
        14 => language ??= Language(), 15 => agreement ??= Agreement(), _ => Array.Empty<OptionRowDef>(),
    };

    /// <summary>The entries of the drop lists the dialog never fills.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Lists = new Dictionary<string, string[]>
    {
        ["m_bossMonsterNotify"] = new[] { S + "boss_notify_0", S + "boss_notify_1", S + "boss_notify_2" },
        ["m_shadow"] = new[] { S + "shadow_none", S + "shadow_simple", S + "shadow_realtime" },
        ["m_multisampling"] = new[] { S + "multisampling_0x", S + "multisampling_2x", S + "multisampling_4x" },
        ["m_optimalHide"] = new[] { S + "optimizer_not_use", S + "optimizer_effect", S + "optimizer_character" },
    };

    static OptionRowDef[] camera, face, status, battle, community, graphics, sound, pad, keys, language, agreement;

    const string S = "$s_gameoption_";

    static OptionRowDef Check(string name, string text, double x, double y, double width) => new(OptionKind.Check, name, S + text, x, y, width, RowHeight);
    static OptionRowDef Radio(string group, string name, string text, double y) => new(OptionKind.Radio, name, S + text, 26.2, y, 436.9, 27) { Group = group };
    static OptionRowDef Line(double y, double x = 1) => new(OptionKind.Line, null, null, x, y, LineWidth, 2);
    static OptionRowDef Head(string text, double y, double x = 16, double width = 428, string needs = null) => new(OptionKind.Heading, null, S + text, x, y, width, 24) { Needs = needs };
    static OptionRowDef Slider(string name, double y, float min, float max, float step, double width = 276, double x = 23) =>
        new(OptionKind.Slider, name, null, x, y, width, RowHeight) { Min = min, Max = max, Step = step };
    static OptionRowDef Drop(string name, double x, double y, double width) => new(OptionKind.Drop, name, null, x, y, width, 30);

    static OptionRowDef[] Camera() => new[]
    {
        Check("m_enableBgTransparency", "BgTransparency", 20.4, 14, 453.7),
        Line(49),
        new(OptionKind.Heading, Ms2.Formats.Options.CameraOptionPage.VibrateStrengthValueControl, "", 16, 66, 429.8, 24) { Needs = "m_enableVibrateEffect" },
        Slider(Ms2.Formats.Options.CameraOptionPage.VibrateStrengthControl, 87, Ms2.Formats.Options.CameraOptions.MinVibrateStrength, Ms2.Formats.Options.CameraOptions.MaxVibrateStrength, 10, 274.8) with { Needs = "m_enableVibrateEffect" },
        Line(120),
        Head("cameraLooseStep", 135, width: 429.8),
        Slider("m_cameraLooseStep", 158, 20, 120, 10, 270),
        Line(191),
        Head("cameraFovStep", 206, width: 429.8),
        Slider("m_cameraFovStep", 229, 70, 130, 10, 270),
    };

    static OptionRowDef[] Interface() => new[]
    {
        Check("m_closeDialogAll", "close_all_dlg", 19, 14, 455.2),
        Check("m_autoDesc", "auto_desc", 19, 46, 455.2),
        Check("m_showTipText", "show_tip_text", 19, 78, 455.2),
        Check("m_showDamageMeter", "show_damagemeter", 19, 110, 455.2),
        Check("m_showChaosDamageMeter", "show_chaos_damagemeter", 19, 142, 455.2) with { Feature = 0xbe, Adds = 26 },
        Line(142),
        Head("set_ui", 157, width: 440),
        Slider("m_sliderUI", 180, 80, 120, 5),
        Line(213),
        Head("damageEffectAlphaStep", 228, width: 440),
        Slider("m_damageEffectAlphaStep", 251, 0, 100, 10),
        Line(284),
        Head("damageSize", 299, width: 440),
        Slider("m_damageTextScaleStep", 322, 50, 150, 10, 270),
        Line(355),
        Head("reset_interface", 370, width: 280),
        new(OptionKind.Button, "m_resetUILayout", S + "button_init", 300, 365, 120, 29),
        Line(409),
        Check("m_enableMouseControl", "enable_mousecontrol", 19, 418, 310.3) with { Feature = 0xaf },
    };

    static OptionRowDef[] Status() => new[]
    {
        Check("m_displayMyName", "MyName", 19, 14, 455.2),
        Check("m_displayPlayerSymbol", "PlayerSymbol", 19, 46, 455.2),
        Check("m_displayFriendlyName", "FriendlyName", 19, 78, 455.2),
        Check("m_displayEnemyName", "EnemyName", 19, 110, 455.2),
        Check("m_displayNpcName", "NpcName", 19, 142, 455.2),
        Check("m_displayMonsterName", "MonsterName", 19, 174, 455.2),
        Check("m_displayPcIllust", "PcIllust", 19, 206, 455.2) with { Feature = 0x96, Adds = 35 },
        Line(206),
        Check("m_displayMonsterGaugeValue", "MonsterGaugeValue", 19, 220, 455.2),
        Check("m_displayOnlyMyEffectToMonster", "OnlyMyEffectToMonster", 19, 252, 455.2) with { Feature = 0xf1, Adds = 32 },
        Check("m_displayExpValue", "ExpValue", 19, 252, 455.2),
        Line(287),
        Check("m_displayMyHpGauge", "MyHpGauge", 19, 301, 455.2),
        Check("m_displayMyShieldGauge", "MyShieldGauge", 19, 333, 455.2) with { Feature = 0xe1, Adds = 32 },
        Check("m_displayPartyHpGauge", "PartyHpGauge", 19, 333, 455.2),
        Check("m_displayPartyShieldGauge", "PartyShieldGauge", 19, 365, 455.2) with { Feature = 0xe1, Adds = 32 },
        Check("m_displayMonsterHpGauge", "MonsterHpGauge", 19, 365, 455.2),
        Line(400),
        Head("set_boss_notify", 412, 19, 431.2),
        Drop("m_bossMonsterNotify", 23, 442, 280),
        Line(485),
        Check("m_displayNormalChatBalloon", "NormalChatBalloon", 19, 499, 455.2),
        Check("m_displayPartyChatBalloon", "PartyChatBalloon", 19, 531, 455.2),
        Check("m_displayGuildChatBalloon", "GuildChatBalloon", 19, 563, 455.2),
        Line(598) with { Feature = 0x8c, Adds = 17 },
        Check("m_displayShowOnlyMyPet", "ShowOnlyMyPet", 19, 595, 455.2) with { Feature = 0x8c, Adds = 32 },
        Check("m_displayHideMyPet", "HideMyPet", 19, 595, 455.2) with { Feature = 0x8c, Adds = 32 },
        Check("m_displayHideOtherPet", "HideOtherPet", 19, 595, 455.2) with { Feature = 0x8c, Adds = 32 },
        Line(598),
        Check("m_displayHideSmartPush", "HideSmartPush", 19, 612, 455.2),
        Check("m_displayLearningQuest", "LearningQuest", 19, 644, 455.2),
        Check("m_displayHideHighlightMenu", "HideHighlightMenu", 19, 676, 455.2) with { Feature = 0xdd },
    };

    static OptionRowDef[] Battle() => new[]
    {
        Head("giveDamage", 16, 19),
        Radio("giveDamage", "m_giveDamageAll", "giveDamage_all", 49),
        Radio("giveDamage", "m_giveDamageParty", "giveDamage_party", 81),
        Radio("giveDamage", "m_giveDamageMine", "giveDamage_mine", 113),
        Line(146),
        Head("takeDamage", 162, 19),
        Radio("takeDamage", "m_takeDamageAll", "takeDamage_all", 195),
        Radio("takeDamage", "m_takeDamageParty", "takeDamage_party", 227),
        Radio("takeDamage", "m_takeDamageMine", "takeDamage_mine", 259),
        Line(294),
        Check("m_displayMyGiveRecovery", "MyGiveRecovery", 20.35, 308, 451.9),
        Check("m_displayMyTakeRecovery", "MyTakeRecovery", 20.35, 340, 451.9),
        Check("m_displayPartyRecovery", "PartyRecovery", 20.35, 372, 451.9),
        Line(407),
        Check("m_displayGetMeso", "GetMeso", 20.35, 421, 451.9),
        Check("m_displayGetExp", "GetExp", 20.35, 453, 451.9),
        Check("m_displayEpGauge", "EpGauge", 20.35, 485, 451.9),
        Line(520),
        Head("Mode", 535),
        Check("m_diffSize", "Size", 20.35, 568, 451.9),
        Check("m_diffAlpha", "Alpha", 20.35, 600, 451.9),
    };

    static OptionRowDef[] Community() => new[]
    {
        Check("m_displayMyChatBalloon", "myChatBalloon", 19, 14, 455.2),
        Check("m_displayOtherChatBalloon", "otherChatBalloon", 19, 46, 455.2),
        Check("m_displayChatComfirmWorld", "ChatWorld", 19, 78, 455.2),
        Check("m_displayChatComfirmChannel", "ChatChannel", 19, 110, 455.2),
        Check("m_disablePartyRequest", "partyRequest", 19, 142, 455.2),
        Check("m_disableBuddyRequest", "buddyRequest", 19, 174, 455.2),
        Check("m_disableGuildRequest", "guildRequest", 19, 206, 455.2),
        Check("m_disableTradeRequest", "tradeRequest", 19, 238, 455.2),
        Check("m_disableGroupRequest", "groupRequest", 19, 270, 455.2),
        Check("m_disableWhisperNotify", "whisperNotify", 19, 302, 455.2),
        Check("m_disableHomeRequest", "homeRequest", 19, 334, 455.2),
        Check("m_disableCoupleEmotionRequest", "coupleEmotionRequest", 19, 365.45, 455.2),
        Check("m_disableSingleRiding", "singleriding", 19, 396, 455.2),
    };

    static OptionRowDef[] Graphics() => new[]
    {
        Head("device", 14, width: 80.5),
        new(OptionKind.Text, "m_devicename", "", 100, 14, 351, 24),
        Head("resolution", 49, width: 80.5),
        Drop("m_resolution", 100, 43, 200),
        Line(84, 1.3),
        Head("set_quality", 93),
        Slider("m_quality", 114.05, 0, 3, 1) with { Tip = S + "tooltip_quality" },
        Check("m_hdr", "hdr", 20.35, 143.05, 451.9) with { PictureTip = true },
        Check("m_shimmer", "shimmer", 20.35, 175.05, 451.9) with { PictureTip = true },
        Drop("m_shadow", 23, 206.55, 195),
        Drop("m_multisampling", 23, 243.75, 195),
        Line(284.05, 1.3),
        Head("screenmode", 295.05),
        Radio("screenMode", "m_screenModeWindow", "sm_window", 324),
        Radio("screenMode", "m_screenModeFullWindow", "sm_full_screen", 356),
        Line(389.95, 1.3),
        Check("m_showFrameRate", "showFrameRate", 20.35, 401, 451.9) with { Tip = S + "tooltip_fps" },
        Check("m_vsync", "vsync", 20.35, 429.7, 451.9) with { Tip = S + "tooltip_vsync" },
        Line(460.9, 1.3),
        Head("effectStep", 471),
        Slider("m_effectStep", 494, 1, 3, 1, 277.8) with { Tip = S + "tooltip_effect" },
        Check("m_enchantEffect", "enchant_effect", 20.35, 522, 451.9) with { Tip = S + "tooltip_enchant_effect" },
        Line(554.5, 1.3),
        Drop("m_optimalHide", 19, 566.8, 250),
        Line(608.75, 0),
        Radio("setting1", "m_hideAlways", "optimizer_hide_always", 624.8),
        Radio("setting1", "m_hideBossBattle", "optimizer_hide_bossbattle", 656.8),
        Line(692.8, 1.3),
        Check("m_showParty", "optimizer_show_party", 20, 708, 451.9),
        Check("m_showGuild", "optimizer_show_guild", 20, 740, 451.9),
        Check("m_showCustom", "optimizer_show_custom", 20, 772, 451.9),
        new(OptionKind.Input, "m_customInput", null, 44, 804, 60, 30),
        Line(848, 10.65) with { Needs = "m_showPhysx" },
        Check("m_showPhysx", "optimizer_show_physx", 20, 864, 451.9),
    };

    static OptionRowDef[] Sound()
    {
        const string Instrument = "m_playInstrumentStep";
        var rows = new List<OptionRowDef>
        {
            Check("m_bMuteAll", "muteAll", 20.45, 14, 427.6),
            Check("m_bPlayAll", "playAll", 20.45, 46, 427.6),
        };
        string[] steps = { "main", "bgm", "effect", "ui", "enviroment", "movie", "npc", "boss", "system" };
        for (int i = 0; i < steps.Length; i++)
        {
            double y = 80 + 53 * i;
            rows.Add(Line(y, 1.3));
            rows.Add(Head(steps[i] + "SoundStep", y + 7, width: 434));
            rows.Add(Slider($"m_{steps[i]}SoundStep", y + 30, 0, 10, 1, 278.3));
        }
        rows.Add(Line(557, 1.3));
        rows.Add(Head("instrumentStep", 564, width: 419.7) with { Clip = Instrument });
        rows.Add(Slider(Instrument + ".m_slider", 587, 0, 10, 1, 275.3) with { Clip = Instrument });
        rows.Add(Check(Instrument + ".m_isOffBgm", "instrumentStep_isOffBgm", 20.45, 612, 427.6) with { Clip = Instrument });
        rows.Add(Line(647, 0) with { Clip = Instrument, Adds = 90 });
        rows.Add(Head("charSoundStep", 564, 14.7, 434, "m_charSoundStep"));
        rows.Add(Slider("m_charSoundStep", 587, 0, 10, 1, 278.3, 21.7));
        rows.Add(Line(609.55, 0) with { Needs = "m_charSoundStep" });
        return rows.ToArray();
    }

    static OptionRowDef[] GamePad() => new[]
    {
        Check("m_bGamePadUse", "gamepad_use", 19, 14, 289.7),
        Line(51),
        Head("gamepad_sensitivity_h", 63) with { Name = "m_sensitivityHText" },
        Slider("m_sensitivityH", 86, 1, 50, 1, 278.3),
        Line(123),
        Head("gamepad_sensitivity_v", 135) with { Name = "m_sensitivityVText" },
        Slider("m_sensitivityV", 158, 1, 50, 1, 278.3),
        Line(195),
        Head("gamepad_lstick_sensitivity", 207) with { Name = "m_gamePadLStickMoveSensitivityText", Feature = 0xd6 },
        Slider("m_gamePadLStickMoveSensitivity", 230, 0, 100, 1, 276.3) with { Feature = 0xd6 },
        Line(267) with { Feature = 0xd6, Adds = 72 },
        Check("m_bShowSkillName", "gamepad_skillname", 19, 207, 289.7),
        Line(244),
        Check("m_bVibration", "gamepad_vibration", 19, 256, 289.7) with { Feature = 0xc3 },
    };

    static OptionRowDef[] Keys() => new OptionRowDef[] { new(OptionKind.Keys, "m_keyList", null, 6, 10, 479, 508) };

    static OptionRowDef[] Language() => new[]
    {
        Head("language_select", 14, 20, 80.5), Drop("m_languageSelect", 108, 8, 200),
        Head("region_select", 49, 20, 80.5), Drop("m_regionSelect", 108, 43.45, 200),
        Head("voice_select", 84, 20, 80.5), Drop("m_voiceSelect", 108, 78, 200),
    };

    static OptionRowDef[] Agreement() => new[]
    {
        Head("agreement_personal_info", 15),
        new(OptionKind.Radio, "m_sendLogAgree", S + "agreement_agree", 26.2, 43.95, 100, 27) { Group = "agreement" },
        new(OptionKind.Radio, "m_sendLogDeny", S + "agreement_deny", 147.5, 43.95, 100, 27) { Group = "agreement" },
        new(OptionKind.Button, "m_sendLogDetail", S + "agreement_detail", 274.5, 41.5, 120, 29),
        new(OptionKind.Note, null, S + "agreement_summary", 16, 129.5, 428, 258.5),
    };
}
