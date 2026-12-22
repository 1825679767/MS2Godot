using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot;

/// <summary>
/// The game's tables that hold translated text and are kept for the process, each one held per string language
/// (<see cref="LanguageTable"/>). They stand together so all of them exist from the first use of any: the language switch walks
/// <see cref="LanguageTable.All"/> (<see cref="GameOptions.SwitchLanguageNow"/>), and so does the test that fails for one that
/// stays in the old language. A new kept table with text goes here (or keys itself by the language, as <see cref="GameTables.Shared"/>
/// and <see cref="WindowTables"/> do), not into a static field of its reader.
/// The loads run on any thread: they take the language from their argument and call no engine code
/// (<see cref="UiCode.RootPath"/>, the table cache's folder, is read on the main thread first: <see cref="Follow"/>, <see cref="Prefetch"/>).
/// </summary>
public static class TextTables
{
    /// <summary>CQuestDataTable and the words over it (<see cref="DataCache.Quests"/>).</summary>
    public static readonly LanguageTable<QuestTable> Quests = new("quests",
        static (packs, language) => DataCache.Quests(packs, DataCache.QuestConfig.Of(packs, language)));

    /// <summary>The npcs' quest lists over <see cref="Quests"/> (QuestDataTable m_430); it keeps that table.</summary>
    public static readonly LanguageTable<NpcQuestMarks> QuestMarks = new("quest marks",
        static (packs, language) => new NpcQuestMarks(Quests.Get(packs, language)) { Options = static () => GameOptions.Etc });

    /// <summary>The field missions: the quest and description tables (6,780 quest files), with the words of <see cref="Quests"/>.</summary>
    public static readonly LanguageTable<FieldMissions> Missions = new("field missions", static (packs, language) =>
    {
        var c = DataCache.QuestConfig.Of(packs, language);
        return FieldMissions.LoadEnabled(packs, c.Languages, c.Locale, c.FeaturesOn, Quests.Get(packs, language).Words);
    });

    /// <summary>CNpcScriptTable: what the npcs say.</summary>
    public static readonly LanguageTable<NpcScriptTable> NpcScripts = new("npc scripts",
        static (packs, language) => NpcScriptTable.Load(packs, language));

    /// <summary>CAchieveUIData: the trophies' names and texts, their words replaced from <see cref="Quests"/>. The reader points it
    /// at its book (HudScene.AchieveTextsFor).</summary>
    public static readonly LanguageTable<AchieveTexts> Achieves = new("achieve texts", static (packs, language) =>
    {
        var words = Quests.Get(packs, language).Words;
        return AchieveTexts.Load(packs, new GameStrings(packs, language).Languages, words.ReplaceObjectWords, words.ReplaceBoldWords);
    });

    /// <summary>The loading screen's tips; their words are resolved as the table loads them (no tip uses $script, so no script table
    /// is needed).</summary>
    public static readonly LanguageTable<LoadingTipTable> LoadingTips = new("loading tips", static (packs, language) =>
    {
        var text = new GameStrings(packs, language);
        return new LoadingTipTable(packs, text, new Ms2.Formats.World.ReservedWords(text, null), LobbyFeatures.LocaleOf(packs));
    });

    /// <summary>The npc dialogs' key names (the key setting and defaultkey tables); the dialog applies the character's keys to it.</summary>
    public static readonly LanguageTable<KeyTable> PopupKeys = new("popup keys", static (packs, language) =>
    {
        // GetKeyName's game pad icons: feature 0xb5 and GetPadKindName's pad kind
        bool padFeature = LobbyFeatures.IsEnabledByName(packs, FeatureTable.Names[0xb5 - 1]);
        return new KeyTable(packs, language)
        {
            PadFeature = () => padFeature,
            PadKind = () => GameOptionHost.DetectPadKind(padFeature),
            PadStyle = static () => Settings.PadPromptStyle,
            PadModelOf = static () => Ms2Godot.Movement.PadPoll.Model,
        };
    });

    /// <summary>Starts a table's read on a worker (main thread).</summary>
    public static void Prefetch<T>(LanguageTable<T> table, PackSet packs) where T : class
    {
        _ = UiCode.RootPath;
        table.Prefetch(packs, GameOptions.StringLanguage);
    }

    /// <summary>The string language is another one from now on (main thread): the tables in use are read in it on a worker
    /// (<see cref="LanguageTable.FollowAll"/>). Null when none was in use.</summary>
    public static System.Threading.Tasks.Task Follow(PackSet packs)
    {
        _ = UiCode.RootPath;
        return LanguageTable.FollowAll(packs, GameOptions.StringLanguage);
    }
}
