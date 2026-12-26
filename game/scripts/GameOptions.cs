using System.Xml;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2Godot;

/// <summary>
/// The client's option store (CGameOption, gameoption.cpp), loaded once at startup. The client keeps the game options in
/// "../../Config/GameOption.xml" next to its exe (GetOptionFolder unit_141274d10_uihelpers.cpp:401-404, GetOptionFilePath
/// gameoption.cpp:1693-1716); ours is user://Config/GameOption.xml in the same shape. When that file is missing, unreadable or
/// not version 0x15 it is deleted and the shipped default, table/default/defaultgameoption.xml in Xml.m2d
/// (GetDefaultOptionFolder "../../Data/Xml/Table/Default", unit_141274d10_uihelpers.cpp:433-436), is read in its place
/// (LoadGameOption gameoption.cpp:1720-1745; IsOptionFileMissingOrOutdated gameoption.cpp:2039-2065). The loaded document is
/// kept and written back on <see cref="Save"/>, as SaveGameSettings / WriteGameAndAccountFiles do (gameoption.cpp:1852-1875).
/// </summary>
public static class GameOptions
{
    public const string UserFile = "user://Config/GameOption.xml";

    /// <summary>The file in use: <see cref="UserFile"/>, or the one named by the user argument --options-file (test runs
    /// that must not read or write the shared user folder).</summary>
    public static string FilePath
    {
        get
        {
            if (FilePathOverride != null) return FilePathOverride;
            var args = OS.GetCmdlineUserArgs();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") return System.IO.Path.GetFullPath(args[i + 1]);
            return ProjectSettings.GlobalizePath(UserFile);
        }
    }
    /// <summary>A check that writes the options points the file at a copy of its own, before the first read.</summary>
    internal static string FilePathOverride;
    const string DefaultEntry = "table/default/defaultgameoption.xml";

    /// <summary>The client's region index, DAT_143ab0248 (localepath.cpp:293-301, 597; 0 KR, 2 NA). The client takes it from its
    /// "-locale" argument; here it is the data's own locale (<see cref="Ms2.Ui.LobbyFeatures.RegionOf"/>): 0 on the KMS2 data,
    /// 2 on the GMS2 data, and 0 with no data.</summary>
    public static int RegionIndex { get { EnsureLoaded(); return region; } }
    static int region;

    // published last by Load (volatile): a thread that sees it sees the language, the voice and the document it came with
    static volatile GameOption current;
    static readonly object loadGate = new();
    /// <summary>How many times the options were read (a test checks that threads asking at once read them once).</summary>
    internal static int Loads;

    /// <summary>The options of the first use, read once: the field prefetch (a pool thread) and the UI (the main thread) ask
    /// at the same time, and the second waits for the first's load instead of reading the file again over it.</summary>
    static void EnsureLoaded()
    {
        if (current != null) return;
        lock (loadGate) if (current == null) Load();
    }

    static XDocument doc;

    // ---- the account and character files (LoadAccountOption gameoption.cpp:1757, LoadCharacterOption :1785) ----------

    /// <summary>The character file's sound flag (Unk_SoundFlag, "sound"/"disableJobSound", FUN_1412603d0).</summary>
    public static SoundFlag SoundFlag { get { EnsureCharacter(); return soundFlag; } }
    /// <summary>The character file's "interface"/"EnableMouseControl" (GetInterfaceChar).</summary>
    public static GameOption.CharacterFlag MouseControl { get { EnsureCharacter(); return mouseControl; } }
    /// <summary>The character file's "status"/"displayLearningQuestV2" (GetStatusChar).</summary>
    public static GameOption.CharacterFlag LearningQuest { get { EnsureCharacter(); return learningQuest; } }
    /// <summary>BlindManager: the account folder's BlindList.xml, read with the account file (the client loads it after
    /// LoadAccountOption, uiserverlistdialog.cpp:622-623). Without a chosen character it is empty and writes nothing.</summary>
    public static Ms2.Ui.BlindList Blind { get { EnsureCharacter(); return blind; } }
    static Ms2.Ui.BlindList blind = new();
    /// <summary>The account file's community block (m_account).</summary>
    public static GameOption.AccountCommunity AccountCommunity
    {
        get { EnsureCharacter(); return accountCommunity; }
        set { EnsureCharacter(); accountCommunity = value; }
    }

    /// <summary>The character file's "autoLooting" block (CGameOption m_autoLoot, FUN_141533e20).</summary>
    public static GameOption.AutoLoot AutoLoot { get { EnsureCharacter(); return autoLoot; } }
    /// <summary>The character file's "etc" block (CGameOption GetEtc): the tracked quest id.</summary>
    public static GameOption.Etc Etc { get { EnsureCharacter(); return etc; } }
    /// <summary>The character file's "gamepad" block (CGameOption +0x1a0, LoadGameOptionGamepad @0x14125f330).</summary>
    public static GameOption.GamePad GamePad { get { EnsureCharacter(); return gamePad; } }
    /// <summary>CGameOption +0x1b4, the stored personal info agreement. The server's answer is not read yet, so it starts empty.</summary>
    public static PersonalInfoAgreement Agreement { get; } = new();

    /// <summary>The pad switch changed (SetGamepadEnabled @0x14125f670): the main player info's slots and the upper hud follow.</summary>
    public static event Action<bool> GamepadEnabledChanged;

    /// <summary>SetGamePadEnabled with the pad on and <c>notify</c> set (ms2inputservice.cpp:604-614): the HUD shows the "search for a pad" box when no pad was found.</summary>
    public static event Action GamepadSearchNotice;

    /// <summary>SetGamepadEnabled (gameoptionstruct.cpp:2589-2600): the block's switch, the followers, then the character file.
    /// The input service's part (MS2InputService::SetGamePadEnabled @0x140d8b900, ms2inputservice.cpp:594-632) is split between
    /// <see cref="Movement.PadPoll.Enabled"/> (polling stops and state/rumble clear when Use is false) and the HUD (pad key file
    /// load and <see cref="GamepadSearchNotice"/>); the publisher "controller" telemetry log is omitted.</summary>
    public static void SetGamepadEnabled(GameOption.GamePad stored, bool use, bool notify)
    {
        stored.Use = use;
        GamepadEnabledChanged?.Invoke(use);
        if (use && notify) GamepadSearchNotice?.Invoke();
        SaveCharacterSettings();
    }

    /// <summary>CFeatureManager::IsRegionCN: the data's locale is CN.</summary>
    public static bool RegionCn() => LocaleIs("CN");
    /// <summary>CFeatureManager::IsRegionNA: the data's locale is NA.</summary>
    public static bool RegionNa() => LocaleIs("NA");

    static bool LocaleIs(string locale) => Settings.DataDir is { } data && PackSet.ResolveFile(data, "Xml.m2d") != null
        && string.Equals(Ms2.Ui.LobbyFeatures.LocaleOf(PackSet.Shared(data)), locale, StringComparison.OrdinalIgnoreCase);

    /// <summary>CSceneStateMulti::OnEnter (scenestatemulti.cpp:354-361), at each character select: in the NA region the "don't ask again"
    /// ticks go, those of the paid chat lines and the one of the cube buy box, and the file of the character that was played gets it.
    /// LoadAccountOption (gameoption.cpp:1773-1780) does the same after a login, where no character's file is read yet, so only the chat
    /// lines count there (<see cref="EnsureCharacter"/>).</summary>
    public static void AskAgainAtCharacterSelect()
    {
        if (characterDoc == null || !RegionNa()) return;   // no options read yet: their load clears the chat ticks
        AccountCommunity.AskChatsAgain();
        Etc.LastCheckDontAskCubeBuy = 0;
        if (characterPath != null) SaveCharacterSettings();
    }

    /// <summary>CFeatureManager::IsFeatureEnabled(id) on the data's feature list.</summary>
    public static bool FeatureEnabled(int id) => FeatureById(id);

    static bool FeatureById(int id) => id >= 1 && id <= Ms2.Ui.FeatureTable.Names.Length && Settings.DataDir is { } data
        && Ms2.Ui.LobbyFeatures.IsEnabledByName(PackSet.Shared(data), Ms2.Ui.FeatureTable.Names[id - 1]);

    static GameOption.GamePad gamePad = new();
    static GameOption.AutoLoot autoLoot = new();
    static GameOption.Etc etc = new();
    static SoundFlag soundFlag = new();
    static GameOption.CharacterFlag mouseControl = GameOption.CharacterFlag.MouseControl(), learningQuest = GameOption.CharacterFlag.LearningQuest();
    static GameOption.AccountCommunity accountCommunity = new();
    static XDocument accountDoc, characterDoc;
    static string accountPath, characterPath;
    static bool loadedHas;   // the character the files were read for, by id (the folders follow from the ids; the root is fixed per run)
    static ulong loadedAccount, loadedCharacter;

    /// <summary>GetAccountFolder "../../Config/&lt;account id&gt;" and GetCharacterFolder "…/&lt;account id&gt;/&lt;character
    /// id&gt;" (unit_141274d10_uihelpers.cpp:408-420), beside the game file. Null without a chosen character.</summary>
    public static (string Account, string Character)? Folders()
    {
        if (Ms2Godot.Flow.Session.Chosen?.User is not { } u) return null;
        var root = System.IO.Path.GetDirectoryName(FilePath);
        var account = System.IO.Path.Combine(root, ((ulong)u.AccountId).ToString());
        return (account, System.IO.Path.Combine(account, ((ulong)u.CharacterId).ToString()));
    }

    /// <summary>The account and character files of the chosen character, read when it changes. Without one the blocks keep
    /// their reset values over the default documents and nothing is written. The check compares the ids only (no path built,
    /// no Godot call), as the per-frame readers (the pad option) go through it.</summary>
    static void EnsureCharacter()
    {
        var u = Ms2Godot.Flow.Session.Chosen?.User;
        bool has = u != null;
        ulong account = has ? (ulong)u.AccountId : 0, character = has ? (ulong)u.CharacterId : 0;
        if (characterDoc != null && has == loadedHas && account == loadedAccount && character == loadedCharacter) return;
        var f = Folders();
        string newAccountPath = f == null ? null : System.IO.Path.Combine(f.Value.Account, "AccountOption.xml");
        string newCharacterPath = f == null ? null : System.IO.Path.Combine(f.Value.Character, "CharacterOption.xml");
        bool freshCharacter = newCharacterPath == null || !System.IO.File.Exists(newCharacterPath);
        var newAccountDoc = ReadOrDefault(ref newAccountPath, "table/default/defaultaccountoption.xml");
        var newCharacterDoc = ReadOrDefault(ref newCharacterPath, "table/default/defaultcharacteroption.xml");
        // the ids, the paths and the documents change together: never one character's documents under another one's path
        loadedHas = has; loadedAccount = account; loadedCharacter = character;
        accountPath = newAccountPath; accountDoc = newAccountDoc;
        characterPath = newCharacterPath; characterDoc = newCharacterDoc;
        accountCommunity = new GameOption.AccountCommunity();
        accountCommunity.Load(accountDoc);
        if (RegionNa()) accountCommunity.AskChatsAgain();   // LoadAccountOption, gameoption.cpp:1773-1780
        var blindList = new Ms2.Ui.BlindList
        {
            RegionKr = RegionIndex == 0,       // CFeatureManager::IsRegionKR
            ServerNow = () => Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        blindList.Load(f == null ? null : System.IO.Path.Combine(f.Value.Account, Ms2.Ui.BlindList.FileName));
        blind = blindList;
        soundFlag = new SoundFlag();
        soundFlag.Load(characterDoc);
        mouseControl = GameOption.CharacterFlag.MouseControl();
        mouseControl.Load(characterDoc);
        learningQuest = GameOption.CharacterFlag.LearningQuest();
        gamePad = new GameOption.GamePad();
        gamePad.Load(characterDoc, FeatureById(0xc3), FeatureById(0xd6));
        if (freshCharacter && Settings.PadDefault) gamePad.Use = true;   // the quick setup's pad choice (off = the client's default)
        autoLoot = new GameOption.AutoLoot();   // FUN_141260ed0, then LoadGameOptionAutoLooting (gameoption.cpp:1798-1805)
        autoLoot.Load(characterDoc, RegionCn(), FeatureById(0x2e), FeatureById(0x8c));
        etc = new GameOption.Etc();             // FUN_141261780, then LoadGameOptionEtc (gameoption.cpp:1806)
        etc.Load(characterDoc);
        // FUN_14125c970: a file without the switch gets it from the character's creation time (on only before 2017-06-29 in the server's zone),
        // written back at once.
        if (!learningQuest.Load(characterDoc) && f != null)
        {
            learningQuest.Value = GameOption.CharacterFlag.LearningQuestDefault(Ms2Godot.Flow.Session.Chosen?.User?.CreationTime ?? long.MaxValue,
                Ms2.Net.MsTime.CalcZoneOffset);
            learningQuest.Save(characterDoc);
            WriteCharacterFile(quiet: true);
        }
    }

    /// <summary>IsOptionFileMissingOrOutdated then the user file, else the file deleted and the default read
    /// (gameoption.cpp:1760-1768, :1788-1796). A file that is there but cannot be read is kept: the default is used and
    /// <paramref name="path"/> becomes null, so nothing is written over it until the files are read again.</summary>
    static XDocument ReadOrDefault(ref string path, string entry)
    {
        bool unread = false;
        XDocument d = path == null ? null : GameOption.ReadFile(path, out unread);
        if (d != null && GameOption.IsCurrent(d)) return d;
        if (unread)
        {
            GD.PushWarning($"options: {System.IO.Path.GetFileName(path)} could not be read; the defaults are used and the file is left as it is");
            path = null;
        }
        else if (path != null) DeleteOutdated(path);
        return ReadDefault(entry) ?? new XDocument(new XElement("ms2"));
    }

    static void DeleteOutdated(string path)
    {
        if (CheckProfile.Refuses(path, quiet: true)) return;
        try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { GD.PushWarning("options: " + ex.Message); }
    }

    static XDocument ReadDefault(string entry)
    {
        try
        {
            if (Settings.DataDir is not { } data || PackSet.ResolveFile(data, "Xml.m2d") == null) return null;
            var packs = PackSet.Shared(data);     // the session's archives, open once (not an index read per call)
            return packs.Exists("Xml", entry) ? Parse(packs.Read("Xml", entry)) : null;
        }
        catch (Exception ex) { GD.PushWarning("options: " + ex.Message); return null; }
    }

    /// <summary>SaveCharacterSettings (gameoption.cpp:1879-1889): the character blocks, the version, the file. The blocks
    /// not modelled here stay as they were read.</summary>
    public static void SaveCharacterSettings()
    {
        EnsureCharacter();
        soundFlag.Save(characterDoc);
        mouseControl.Save(characterDoc);
        learningQuest.Save(characterDoc);
        gamePad.Save(characterDoc, FeatureById(0xc3), FeatureById(0xd6));
        autoLoot.Save(characterDoc, RegionCn(), FeatureById(0x2e), FeatureById(0x8c));   // gameoption.cpp:1881
        etc.Save(characterDoc);                                                           // :1882
        WriteCharacterFile();
    }

    static void WriteCharacterFile(bool quiet = false)
    {
        GameOption.SetOptionVersion(characterDoc);
        Write(characterPath, characterDoc, quiet);
    }

    static void Write(string path, XDocument d, bool quiet = false)
    {
        if (path == null) { GD.Print("options: no character chosen or its file could not be read, so the file is not written"); return; }
        if (CheckProfile.Refuses(path, quiet)) return;
        try { GameOption.WriteFile(path, d); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { NotWritten(ex.Message); }
    }

    /// <summary>Whether the options were read yet (asking <see cref="Current"/> reads them).</summary>
    public static bool IsLoaded => current != null;

    /// <summary>
    /// Drops cached <c>GameOption.xml</c>, account and character documents after a settings import and reloads them
    /// from disk, notifying live listeners (such as gamepad state) if changed.
    /// </summary>
    public static void ReloadAfterImport()
    {
        bool prevPadUse = gamePad.Use;
        lock (loadGate)
        {
            current = null;
            doc = null;
        }
        characterDoc = null;
        accountDoc = null;
        pendingLanguage = -1;   // the imported file's language is the one read back
        loadedHas = false;
        loadedAccount = 0;
        loadedCharacter = 0;
        EnsureLoaded();
        EnsureCharacter();
        if (prevPadUse != gamePad.Use) GamepadEnabledChanged?.Invoke(gamePad.Use);
    }

    /// <summary>After an import wrote the options file, before <see cref="ReloadAfterImport"/>: the file's language becomes this
    /// data set's pick, as a save of the Language tab does (<see cref="Save"/>). Without it the earlier pick would replace the
    /// imported language and voice. A language this data does not offer leaves the pick alone.</summary>
    public static void PickImportedLanguage()
    {
        EnsureLoaded();
        if (askLanguage || languageFromArgument || GameOption.ReadFile(FilePath, out _) is not { } file || !GameOption.IsCurrent(file)) return;
        var imported = new GameOption.Language(region);
        imported.Load(file);
        if (Array.IndexOf(offered, imported.LanguageIndex) >= 0) RecordPick(region, imported.LanguageIndex);
    }

    /// <summary>After <see cref="ReloadAfterImport"/>: the language and voice the session runs with stay in use, because the
    /// string tables in memory are theirs (the client's language is read once, at its start). True with the reloaded ones when
    /// they differ: the caller switches the language as the options dialog does; a voice waits for a restart.</summary>
    public static bool KeepRunningLanguage(int runningLanguage, int runningVoice, out int savedLanguage, out int savedVoice)
    {
        EnsureLoaded();
        (savedLanguage, savedVoice) = (language, Voice);
        if (languageFromArgument || askLanguage) return false;
        (language, Voice) = (runningLanguage, runningVoice);
        return savedLanguage != runningLanguage || savedVoice != runningVoice;
    }

    /// <summary>The options, loaded on first use.</summary>
    public static GameOption Current
    {
        get
        {
            EnsureLoaded();
            return current;
        }
    }

    /// <summary>SetVoice at load (CGameOption::LoadLanguageOption, gameoption.cpp:1847): the voice in use until a restart.</summary>
    public static int Voice { get; private set; }

    /// <summary>
    /// SetLanguage at load (CGameOption::LoadLanguageOption, gameoption.cpp:1821-1849): the language in use until a restart.
    /// The command line's "-language &lt;code&gt;" (unit_1414b1230.cpp:334-339, SetLanguageByCode and SetVoiceByCode, then
    /// g_bLanguageSet) makes LoadLanguageOption return before the option file is read; ours is the user argument
    /// --language. Otherwise it is GameOption.xml's language/languageIndex, which defaults to the region's language (the
    /// Unk_LgState reset, gameoptionstruct.cpp:2466-2490: region KR gives 0, KR). The NA region's fresh-file pick from the
    /// Windows UI language (gameoption.cpp:1840-1844, GetLanguageFromLangId localepath.cpp:433): the system locale's id picks DE
    /// (German, Germany), PT (Portuguese, Brazil) or EN. The region is NA on GMS2 data and KR on KMS2 data (<see cref="RegionIndex"/>).
    /// IsNexonPlatform (unit_1406c3230_atlbytearrayglue.cpp:88) is taken as 0, so the argument wins over the file.
    /// </summary>
    public static int Language { get { EnsureLoaded(); return language; } }
    static int language;

    // ---- our language switch without a restart (the client applies a language change at the next start) ----------------

    /// <summary>The language the options' Language tab chose in the field, put to use at the next scene change
    /// (<see cref="ApplyPendingLanguage"/>); -1 when none waits.</summary>
    public static int PendingLanguage => pendingLanguage;
    static int pendingLanguage = -1;

    /// <summary>Raised on the main thread after <see cref="Language"/> changed in the session (<see cref="SwitchLanguageNow"/>,
    /// <see cref="ApplyPendingLanguage"/>).</summary>
    public static event Action LanguageSwitched;

    /// <summary>Whether <paramref name="index"/> can be switched to in the session: the pick is made and the data offers it.</summary>
    public static bool CanSwitchLanguage(int index)
    {
        EnsureLoaded();
        return !askLanguage && Array.IndexOf(offered, index) >= 0;
    }

    /// <summary>Uses <paramref name="index"/> from now on (UI made after this reads its strings); false (and nothing changes)
    /// when it cannot be switched to (<see cref="CanSwitchLanguage"/>). The voice stays the one of the start.</summary>
    public static bool SwitchLanguageNow(int index)
    {
        if (!CanSwitchLanguage(index)) return false;
        pendingLanguage = -1;
        if (language == index) return true;
        language = index;
        OptionTooltips.Folder = GameOptionLocale.StringDirectory(index);
        if (Settings.DataDir is { } data && PackSet.ResolveFile(data, "Xml.m2d") != null)
        {
            var packs = PackSet.Shared(data);
            Ui.UiAssets.FollowLanguage(packs);
            TextTables.Follow(packs);
        }
        LanguageSwitched?.Invoke();
        return true;
    }

    /// <summary>Keeps <paramref name="index"/> for the next scene change (the field's UI is built once per session, so a
    /// language change in it waits); choosing the language in use drops a waiting one. False when it cannot be switched to.</summary>
    public static bool SwitchLanguageLater(int index)
    {
        if (!CanSwitchLanguage(index)) return false;
        pendingLanguage = index == language ? -1 : index;
        return true;
    }

    /// <summary>Reads the waiting language's game tables on a worker (<see cref="DataCache.ReadTables"/>): await it before
    /// <see cref="ApplyPendingLanguage"/>, whose readers ask for the tables at once on the main thread. The first call after a choice
    /// starts the read, a later one gives the same task. After the await ask again: the language can be another one. Null when no
    /// language waits (or there is no data).</summary>
    public static System.Threading.Tasks.Task PendingLanguageTables()
    {
        if (pendingLanguage < 0 || Settings.DataDir is not { } data || PackSet.ResolveFile(data, "Xml.m2d") == null) return null;
        return DataCache.ReadTables(PackSet.Shared(data), GameOptionLocale.StringDirectory(pendingLanguage));
    }

    /// <summary>Puts a waiting language (<see cref="SwitchLanguageLater"/>) to use; true when the language changed.</summary>
    public static bool ApplyPendingLanguage()
    {
        if (pendingLanguage < 0) return false;
        int next = pendingLanguage;
        return SwitchLanguageNow(next) && language == next;
    }

    /// <summary>The string folder of <see cref="Language"/> in Xml.m2d (string/&lt;folder&gt;/*.xml, g_strLocaleDir2;
    /// GameOptionLocale.StringDirectory). Every string table reads from it.</summary>
    public static string StringLanguage => GameOptionLocale.StringDirectory(Language);

    // The data picker must not trigger a load with an invalid or missing Data directory.
    internal static bool ChineseUi => IsLoaded ? StringLanguage == "cn" :
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ||
        System.IO.File.Exists(System.IO.Path.Combine(System.AppContext.BaseDirectory, "Localization", "KR", "cn", "ms2godot.xml"));

    internal static string UiText(string source) => OptionText.Localize(source, ChineseUi);

    // the language choice of the data in use (LanguageChoice): what it offers, what the pick starts on, whether it must ask
    static int[] offered = { 0 };
    static int preselected;
    static bool askLanguage, languageFromArgument;

    /// <summary>The languages this data offers (its locale row limited to the languages it has strings for).</summary>
    public static int[] OfferedLanguages { get { EnsureLoaded(); return offered; } }
    /// <summary>The language the pick starts on: the region's own, the system's UI language on NA.</summary>
    public static int PreselectedLanguage { get { EnsureLoaded(); return preselected; } }
    /// <summary>True when the player has not chosen a language on this data set (and gave no --language): show the pick and call
    /// <see cref="ConfirmLanguage"/>; <see cref="Language"/> is the preselection until then.</summary>
    public static bool LanguagePickNeeded { get { EnsureLoaded(); return askLanguage; } }

    /// <summary>The pick of the data set: the language and its voice, kept for this data's region (the pick file) and in memory.
    /// The options file is not written here (it stays absent on a fresh install, so the first-run display setup still happens).</summary>
    public static void ConfirmLanguage(int index)
    {
        EnsureLoaded();
        if (Array.IndexOf(offered, index) < 0) return;
        var o = current;
        o.LanguageOption.LanguageIndex = index;
        var row = Settings.DataDir is { } data && PackSet.ResolveFile(data, "Xml.m2d") != null ? ReadLocaleRow(PackSet.Shared(data), region) : null;
        int voice = GameOptionLocale.VoiceForRegion(index, region, row);
        if (!GameOptionLocale.IsRegionVoice(row, voice)) voice = region;
        o.LanguageOption.VoiceIndex = voice;
        Voice = voice;
        language = index;
        OptionTooltips.Folder = GameOptionLocale.StringDirectory(index);
        askLanguage = false;
        // no Save(): the setup screen runs before the game's first-run display setup, which keys on "no options file yet"
        // (FromDefault); the pick file is what GameOptions.Load reads back, the options file gets the index at its first save
        RecordPick(region, index);
    }

    /// <summary>Where the picks of the data sets are kept: beside the options file (so a run on its own --options-file keeps its own).</summary>
    static string PickFile => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(FilePath) ?? ".", "language-choice.txt");

    static Dictionary<string, int> ReadPicks()
    {
        try { return ReadPickFile(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return new(); }
    }

    static Dictionary<string, int> ReadPickFile() =>
        System.IO.File.Exists(PickFile) ? LanguageChoice.Parse(System.IO.File.ReadAllText(PickFile)) : new();

    /// <summary>Adds a pick to the file. A file that is there but cannot be read is left alone: written over, it would keep
    /// this pick only.</summary>
    static void RecordPick(int regionIndex, int lang, bool quiet = false)
    {
        if (CheckProfile.Refuses(PickFile, quiet)) return;
        try
        {
            var picks = ReadPickFile();
            string code = GameOptionLocale.RegionCode(regionIndex);
            if (picks.TryGetValue(code, out int current) && current == lang) return;
            picks[code] = lang;
            Ms2.Formats.Options.AtomicFile.Write(PickFile, LanguageChoice.Format(picks));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { GD.PushWarning("options: " + ex.Message); }
    }

    /// <summary>The --language user argument (the client's "-language"), or null.</summary>
    static string LanguageArgument()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--language") return args[i + 1];
        return null;
    }

    /// <summary>True when the user file was missing or outdated and the shipped default was read instead.</summary>
    public static bool FromDefault { get; private set; }

    /// <summary>Reads the user file or the default (see the class summary). With no data folder the options stay at their
    /// reset values over an empty document, as the client's do when it cannot read either file. One load at a time; the
    /// options read by another thread meanwhile are the previous load's until this one is complete.</summary>
    public static void Load()
    {
        lock (loadGate) LoadLocked();
    }

    static void LoadLocked()
    {
        System.Threading.Interlocked.Increment(ref Loads);
        XDocument doc = null;
        var path = FilePath;
        var user = GameOption.ReadFile(path, out bool unread);
        if (unread) GD.PushWarning("options: GameOption.xml could not be read; the defaults are used and the file is left as it is");
        fileUnread = unread;
        bool fromDefault = user == null || !GameOption.IsCurrent(user);
        PackSet packs = null;
        try
        {
            if (Settings.DataDir is { } data && PackSet.ResolveFile(data, "Xml.m2d") != null) packs = PackSet.Shared(data);
        }
        catch (Exception ex) { GD.PushWarning("options: " + ex.Message); }
        int regionIndex = packs == null ? 0 : Ms2.Ui.LobbyFeatures.RegionOf(packs);
        var o = new GameOption(regionIndex);
        try
        {
            if (fromDefault)
            {
                if (!unread) DeleteOutdated(path);
                if (packs != null && packs.Exists("Xml", DefaultEntry)) doc = Parse(packs.Read("Xml", DefaultEntry));
            }
            else doc = user;
            if (doc == null)
            {
                GD.PushWarning("options: no GameOption.xml and no default, using reset values");
                doc = new XDocument(new XElement("ms2"));
            }
            o.Load(doc, name => packs != null && Ms2.Ui.LobbyFeatures.IsEnabled(packs, name));
        }
        catch (Exception ex)
        {
            GD.PushWarning("options: " + ex.Message);
            doc ??= new XDocument(new XElement("ms2"));
        }
        int voice = o.LanguageOption.VoiceIndex, lang = o.LanguageOption.LanguageIndex;
        // gameoption.cpp:1840-1844: the NA region's fresh file takes the language of the system's UI language
        if (regionIndex == 2 && fromDefault)
            lang = o.LanguageOption.LanguageIndex = GameOptionLocale.LanguageFromLangId(GameOptionLocale.WindowsLangId(OS.GetLocale()));
        var argument = LanguageArgument();
        if (argument is { } code)
        {
            lang = GameOptionLocale.LanguageByCode(code, 0);    // DAT_143ab0240 starts at 0 (KR)
            voice = GameOptionLocale.LanguageByCode(code, 0);
        }
        // The language follows the data set. Offered: this region's gameoptionlocale.xml row limited to the languages the data
        // has strings for (CLocaleLanguage::GetLocaleData @0x14064f070, localepath.cpp:223-235). The client applies the saved
        // languageIndex unchecked and has no options file shared by the data of two regions; ours has: a data set the player
        // has not chosen a language on (LanguageChoice) does not inherit the index another region's data was run with, it
        // asks, and a data set offering one language takes it (a fresh file's pick, Unk_LgState reset gameoptionstruct.cpp:2466).
        offered = new[] { regionIndex };
        askLanguage = false;
        if (argument == null && packs != null)
        {
            var localeRow = ReadLocaleRow(packs, regionIndex);
            offered = LanguageChoice.Offered(localeRow, regionIndex, HasStrings(packs));
            preselected = LanguageChoice.Preselect(regionIndex, offered, GameOptionLocale.WindowsLangId(OS.GetLocale()));
            var picks = ReadPicks();
            int? chosen = picks.TryGetValue(GameOptionLocale.RegionCode(regionIndex), out int c) ? c : null;
            var d = LanguageChoice.Decide(offered, preselected, chosen, System.IO.File.Exists(PickFile), !fromDefault, lang);
            askLanguage = d.Ask;
            if (d.Ask) preselected = d.Language;
            if (d.Language != lang)
            {
                lang = o.LanguageOption.LanguageIndex = d.Language;
                voice = o.LanguageOption.VoiceIndex = GameOptionLocale.VoiceForRegion(lang, regionIndex, localeRow);
                if (!GameOptionLocale.IsRegionVoice(localeRow, voice)) voice = o.LanguageOption.VoiceIndex = regionIndex;
            }
            else
            {
                int pickedVoice = GameOptionLocale.VoiceForRegion(voice, regionIndex, localeRow);
                if (pickedVoice != voice) voice = o.LanguageOption.VoiceIndex = pickedVoice;
            }
            if (d.Record) RecordPick(regionIndex, lang);
        }
        languageFromArgument = argument != null;
        Voice = voice;
        language = lang;
        OptionTooltips.Folder = GameOptionLocale.StringDirectory(lang);
        region = regionIndex;
        FromDefault = fromDefault;
        GameOptions.doc = doc;
        current = o;
        var g = o.GraphicOption;
        GD.Print($"options: {(fromDefault ? "default" : "GameOption.xml")}, {g.Width}x{g.Height} mode {g.ScreenMode} row {g.ResolutionIndex}, music {o.SoundOption.CategoryVolume(2):F2}");
    }

    /// <summary>The region's row of table/gameoptionlocale.xml (CLocaleLanguage::GetLocaleData @0x14064f070), or null when absent.</summary>
    static GameOptionLocale.Row ReadLocaleRow(PackSet packs, int regionIndex)
    {
        try
        {
            if (TablePath.Resolve(packs, "gameoptionlocale.xml") is { } entry)
                return GameOptionLocale.Parse(Parse(packs.Read("Xml", entry))).GetLocaleData(regionIndex, debugMode: false);
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>Whether the data holds the UI string table (korflash.xml) of a language's folder.</summary>
    static Func<int, bool> HasStrings(PackSet packs) => l =>
    {
        try { return packs.Exists("Xml", "string/" + GameOptionLocale.StringDirectory(l) + "/korflash.xml"); }
        catch (System.IO.IOException) { return true; }
    };

    /// <summary>SaveGameSettings: the blocks into the kept documents (the community request switches into the account
    /// one), the version, then both files (gameoption.cpp:1852-1875). <paramref name="quiet"/>: the game's own save at a start
    /// (<see cref="CheckProfile"/>).</summary>
    public static void Save(bool quiet = false)
    {
        var o = Current;
        EnsureCharacter();
        // a scene started on its own shows its window in the option but keeps the file's (ScreenMode.StoredWindow)
        var g = o.GraphicOption;
        var shown = (g.ScreenMode, g.ResolutionIndex, g.Width, g.Height);
        if (ScreenMode.StoredWindow is { } stored) (g.ScreenMode, g.ResolutionIndex, g.Width, g.Height) = stored;
        try { o.Save(doc); }
        finally { (g.ScreenMode, g.ResolutionIndex, g.Width, g.Height) = shown; }
        accountCommunity.Save(accountDoc);
        GameOption.SetOptionVersion(accountDoc);
        WriteGameFile(quiet);
        // the Language tab's change is this data set's pick from now on (not while the pick is still to be asked or --language rules)
        if (!askLanguage && !languageFromArgument && Array.IndexOf(offered, o.LanguageOption.LanguageIndex) >= 0)
            RecordPick(region, o.LanguageOption.LanguageIndex, quiet);
        Write(accountPath, accountDoc, quiet);
        StartupDisplay.Write(g);
    }

    /// <summary>The login name after the server list came (FUN_141260b60, at UIServerListDialog::ReceiveServerList
    /// uiserverlistdialog.cpp:342): kept in the connect block when the login dialog's save id box is on, else cleared, then both
    /// files. The login dialog's initData reads it back at the next start. Only the account name: the password is never stored.</summary>
    public static void RememberUserName(string userName)
    {
        var o = Current;
        EnsureCharacter();
        o.ConnectOption.SetUserName(doc, userName);
        WriteGameAndAccountFiles();
    }

    /// <summary>The locale name box's state at a login request (SetLoginByLocaleName @0x141260e00, from
    /// UILoginDialog::SendLoginRequest uilogindialog.cpp:212-215): the connect block's LoginByLocaleName, then both files.</summary>
    public static void RememberLoginByLocaleName(bool selected)
    {
        var o = Current;
        EnsureCharacter();
        o.ConnectOption.SetLoginByLocaleName(doc, selected);
        WriteGameAndAccountFiles();
    }

    /// <summary>The entered character (FUN_141260c00, at UIServerListDialog::EnterGame uiserverlistdialog.cpp:646): the connect
    /// block's CharSN, its CharName cleared, then both files.</summary>
    public static void RememberCharacter(ulong charSn)
    {
        var o = Current;
        EnsureCharacter();
        o.ConnectOption.SetCharSN(doc, charSn);
        WriteGameAndAccountFiles();
    }

    /// <summary>The server list's remembered server (FUN_141260a30, at UIServerListDialog::EnterGame uiserverlistdialog.cpp:647):
    /// the connect block's WorldName, then both files.</summary>
    public static void RememberServer(string name)
    {
        var o = Current;
        EnsureCharacter();
        o.ConnectOption.SetWorldName(doc, name);
        WriteGameAndAccountFiles();
    }

    /// <summary>The server list's remembered channel (FUN_141260ab0, from UIServerListDialog::EnterGame :648-649 and SetChannel
    /// :657-661, both only for a channel other than 0): the connect block's Channel, then both files.</summary>
    public static void RememberChannel(int channel)
    {
        if (channel == 0) return;
        var o = Current;
        EnsureCharacter();
        o.ConnectOption.SetChannel(doc, channel);
        WriteGameAndAccountFiles();
    }

    /// <summary>The character list's order as the dialog closes (UICharacterListDialog::vfunc_4, uicharacterlistdialog.cpp:821-838,
    /// then FUN_141260cb0, gameoptionstruct.cpp:2980-2984): the connect block's CharList, then both files.</summary>
    public static void RememberCharacterOrder(IEnumerable<ulong> ids)
    {
        var o = Current;
        EnsureCharacter();
        o.ConnectOption.SetCharList(doc, ids);
        WriteGameAndAccountFiles();
    }

    /// <summary>CGameOption::WriteGameAndAccountFiles (gameoption.cpp:1870-1876): the version on both documents, then both
    /// files, as they are.</summary>
    static void WriteGameAndAccountFiles()
    {
        GameOption.SetOptionVersion(doc);
        GameOption.SetOptionVersion(accountDoc);
        WriteGameFile();
        Write(accountPath, accountDoc);
    }

    static bool fileUnread;   // GameOption.xml is there but could not be read at the last load: it is not written over

    static void WriteGameFile(bool quiet = false)
    {
        if (fileUnread) { NotWritten("GameOption.xml could not be read, so it is not written"); return; }
        if (CheckProfile.Refuses(FilePath, quiet)) return;
        try { GameOption.WriteFile(FilePath, doc); FromDefault = false; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { NotWritten(ex.Message); }
    }

    static void NotWritten(string why)
    {
        GD.PushWarning("options: " + why);
        SettingsFile.FailedWrites++;
    }

    static XDocument Parse(byte[] bytes) => PackXml.Parse(bytes);
}
