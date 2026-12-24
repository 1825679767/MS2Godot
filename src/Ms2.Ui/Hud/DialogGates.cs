namespace Ms2.Ui.Hud;

/// <summary>The CUIService gates the guide's arrows ask (the client's dialog scans, uiservice.cpp:1250).</summary>
public static class DialogGates
{
    /// <summary>
    /// CUIService::FUN_141adcbb0(FUN_141274d10) (uiservice.cpp:1252-1261, unit_141274d10_uihelpers.cpp:140-150): a
    /// registered dialog is shown that is not an always-on one — vfunc_56 is the always-on flag (the port's
    /// <see cref="UiController.AlwaysOn"/>), vfunc_55 the closed state; the list is the registry's (the head-up
    /// strips among the entries answer no dialog and never count). The client then also checks the group messenger
    /// browser (eUI_4e93) and the ad push (eUI_4f34); neither is in this HUD, so the callers' own popup and message
    /// box checks complete the gate. An index loop, no allocation: the gate runs every frame an arrow shows.
    /// </summary>
    public static bool AnyDialogShown(IReadOnlyList<UiController> dialogs)
    {
        for (int i = 0; i < dialogs.Count; i++)
        {
            var d = dialogs[i];
            if (d.IsDialogEntity && !d.AlwaysOn && !d.IsClosed) return true;
        }
        return false;
    }

    /// <summary>
    /// The open-dialog lookup the guide's arrows use (GuideUIById / GuideUIByName, uiguideeventarrow.cpp:629-657; an
    /// arrow gives up on a null GetScript, :874-878, :719-723, :679-683): the registry's loaded controller whose type name
    /// matches (case blind), else null. A dialog must not be closed; the head-up strips (<see cref="UiController.IsDialogEntity"/>
    /// false: the upper HUD the keyboard-controls and fishing-book arrows point into) are UIObjects the client finds by name
    /// all the time, closed state or none. Two registered classes answer "HomeMenuDialog" (UIHomeMenuDialog, uihomemenudialog.cpp:237,
    /// and UIPhotoStudioMenuDialog, uiphotostudiomenudialog.cpp:56); CreateAllDialogs registers the photo studio's after the
    /// home menu's (uiservice.cpp:2655, :2670) and RegisterObject's m_mapC.SetAt (:1769) keeps the later, so the name reaches
    /// the home menu's movie never: the furnish arrow at HomeMenuDialog.m_craftMode finds the photo studio's menu, which has
    /// no script while that studio is not open, and stays hidden. The client's FindObjectByName also answers closed and
    /// never-opened dialogs; <see cref="Ms2.Ui.Guide.GuideDialogLookup.Resolve"/> adds those for the dialog conditions.
    /// A list read with no allocation: the conditions ask it on every guide tick for each event left queued by a dialog
    /// open, and the arrows every frame one shows; the HUD's former walk of its whole node tree with GetChildren there
    /// took the frame rate down after the first inventory open on a live field.
    /// </summary>
    public static UiController FindOpen(IReadOnlyList<UiController> dialogs, string typeName)
    {
        if (typeName == null) return null;
        for (int i = 0; i < dialogs.Count; i++)
        {
            var d = dialogs[i];
            if (d.Host?.Entity != null && Answers(d, typeName)) return d;
        }
        return null;
    }

    /// <summary>Whether a loaded controller is the one the client's FindObjectByName(<paramref name="typeName"/>) reaches
    /// (<see cref="FindOpen"/>'s rules, apart from the movie being loaded).</summary>
    internal static bool Answers(UiController d, string typeName) =>
        (!d.IsDialogEntity || !d.IsClosed) && !d.SwappedClosed && d is not HomeMenuDialogController
        && string.Equals(d.TypeName, typeName, StringComparison.OrdinalIgnoreCase);

    /// <summary>UICutSceneMovie::vfunc_52's AddToLayer(this, 2) (uicutscenemovie.cpp:87).</summary>
    const int CutSceneMovieLayer = 2;

    /// <summary>
    /// The dialogs' part of UISwfEntityManager::FUN_1422d1c20 (uiswfentitymanager.cpp:296-330) for a key: layers 0..4 in
    /// turn, each from its tail to its head (<see cref="UiController.EntityLayer"/>, <see cref="UiController.LayerPlace"/>:
    /// joined at the open, moved to the tail by a click, left at the close); each shown one (vfunc_9) is asked through its key
    /// handler (<see cref="UiController.EscapeKey"/>, UIDialog::vfunc_13), and the first that takes the key ends the walk.
    /// The list is the registry's in any order; a dialog not in its layer is not asked. Each step picks the next place down
    /// with one pass, no allocation: the walk runs only on a key press. True = a dialog took it.
    /// <paramref name="textFocused"/> is IsTextFieldFocused(2): then a dialog without <see cref="UiController.KeysWhileTextFocused"/>
    /// (m_5c) is passed. The IME composition test (UpdateJapaneseImeComposition, every entity passed) has no input here.
    /// </summary>
    public static bool EscapeKey(IReadOnlyList<UiController> dialogs, bool textFocused = false) => Walk(dialogs, textFocused, 5);

    /// <summary>
    /// The same walk's first part while a cut scene movie plays: the dialogs of the layers under <see cref="CutSceneMovieLayer"/> (the boxes),
    /// then the movie's pane, which is no dialog (<paramref name="movie"/>, <see cref="CutSceneMovie.AskExitOnEsc"/>). The windows it covers
    /// are in the layers 3 and 4 and are asked after it (<see cref="EscapeKey"/>), when it does not take the key. The pane has no m_5c, so it is
    /// not asked while text is typed.
    /// </summary>
    public static bool CutSceneMovieKey(IReadOnlyList<UiController> dialogs, bool textFocused, Func<bool> movie) =>
        !textFocused && (Walk(dialogs, false, CutSceneMovieLayer) || movie());

    static bool Walk(IReadOnlyList<UiController> dialogs, bool textFocused, int layers)
    {
        for (int layer = 0; layer < layers; layer++)
        {
            long below = long.MaxValue;
            while (true)
            {
                UiController next = null;
                for (int i = 0; i < dialogs.Count; i++)
                {
                    var d = dialogs[i];
                    long at = d.LayerPlace;
                    if (at != 0 && at < below && d.EntityLayer == layer && (next == null || at > next.LayerPlace)) next = d;
                }
                if (next == null) break;
                below = next.LayerPlace;
                if (textFocused && !next.KeysWhileTextFocused) continue;
                if (next.IsDialogEntity && next.EntityShown && next.EscapeKey()) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// UIGuideEventArrowDialog::FUN_141960510 (@0x141960510, uiguideeventarrow.cpp:947-959): an arrow with no focusDialogName
    /// passes; otherwise the top dialog of layer 4 must exist and its name (vfunc_1) must be one of the arrow's.
    /// <paramref name="topName"/> is read only for an arrow that has a list. No allocation.
    /// </summary>
    public static bool FocusSceneAllows(IReadOnlyList<string> scenes, Func<string> topName)
    {
        if (scenes == null || scenes.Count == 0) return true;
        var top = topName?.Invoke();
        if (top == null) return false;
        for (int i = 0; i < scenes.Count; i++)
            if (string.Equals(scenes[i], top, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// UISwfEntityManager::GetTopEntity (@0x1422d4980, uiswfentitymanager.cpp): the tail of m_listLayers[layer], the dialog of
    /// that layer opened or brought to the front last (<see cref="UiController.LayerPlace"/>), null for an empty layer. The key
    /// handlers that act only for the top dialog compare it with themselves (<see cref="IsTop"/>). One pass, no allocation.
    /// </summary>
    public static UiController TopEntity(IReadOnlyList<UiController> dialogs, int layer)
    {
        UiController top = null;
        for (int i = 0; i < dialogs.Count; i++)
        {
            var d = dialogs[i];
            if (d.LayerPlace != 0 && d.EntityLayer == layer && (top == null || d.LayerPlace > top.LayerPlace)) top = d;
        }
        return top;
    }

    /// <summary><c>GetUISwfEntityManager()->GetTopEntity(m_e0) == this</c>: the dialog is the top one of its own layer.</summary>
    public static bool IsTop(IReadOnlyList<UiController> dialogs, UiController dialog) =>
        dialog != null && TopEntity(dialogs, dialog.EntityLayer) == dialog;

    /// <summary>FUN_141274df0 (unit_141274d10_uihelpers.cpp:153), the field Esc's open-dialog test (FUN_141274ff0): a
    /// registered dialog not always on (vfunc_56), not closed (vfunc_55), not minimized (vfunc_64) and closable (no flag 1).</summary>
    public static bool AnyClosable(IReadOnlyList<UiController> dialogs)
    {
        for (int i = 0; i < dialogs.Count; i++)
        {
            var d = dialogs[i];
            if (d.IsDialogEntity && !d.AlwaysOn && !d.IsClosed && !d.Minimized && !d.NotClosable) return true;
        }
        return false;
    }

    /// <summary>
    /// CUIService::CloseAllDialogs (uiservice.cpp:1018-1036): vfunc_67 on each dialog IsDialogClosable passes (not always
    /// on, not closed, no flag 1, and not the play-instrument dialog 0x4eec: vfunc_48 == 0x4eec returns 0, uiservice.cpp:1011), then the group messenger windows
    /// minimized (UIGroupMessengerBrowser::MinimizeAllWindows, uigroupmessenger.cpp:1862: vfunc_69 on each one not
    /// minimized; the windows are the browser's, not the registry's). A dialog whose close already began is passed by: the
    /// HUD's own close list runs first, and the client's walk visits each dialog once. Walked from the end: a close can unload a movie now.
    /// </summary>
    public static void CloseAll(IReadOnlyList<UiController> dialogs)
    {
        for (int i = dialogs.Count - 1; i >= 0; i--)
        {
            if (i >= dialogs.Count) continue;
            var d = dialogs[i];
            if (!d.IsDialogEntity || d.AlwaysOn || d.IsClosed || d.NotClosable || d.CloseAsked || d is PlayInstrumentDialogController) continue;
            if (d is GroupMessengerController m) { if (!m.Minimized) m.EscapeClose(); }
            else d.Close();
        }
    }

    /// <summary>
    /// The dialogs CUIService::FUN_141adc2c0 (@0x141adc2c0, uiservice.cpp:1545-1563) closes, in its order: job change 0x4e7c,
    /// black market 0x4e97, gamble 0x4e98, roulette 0x4e6d, enchant transform 0x4e6e, enchant 0x4e92, maid 0x4e9d, manufacture
    /// 0x4ec0, remake option 0x4eeb, merge option 0x4e68, treasure map 0x4f5b, lapenshard 0x4f6d, wedding hall reservation
    /// 0x4f8d, wedding guest 0x4f94, wedding invitation 0x4f8e, unlimited enchant 0x4f97.
    /// </summary>
    internal static readonly Type[] TalkDialogs =
    {
        typeof(JobChangeDialogController), typeof(BlackMarketDialogController), typeof(GambleDialogController),
        typeof(RouletteDialogController), typeof(ItemEnchantTransformDialogController), typeof(ItemEnchantDialogController),
        typeof(MaidDialogController), typeof(ManufactureDialogController), typeof(ItemRemakeOptionDialogController),
        typeof(ItemMergeOptionDialogController), typeof(ItemTreasureMapDialogController), typeof(LapenshardSystemController),
        typeof(WeddingHallReservationDialogController), typeof(WeddingGuestDialogController),
        typeof(WeddingInvitationDialogController), typeof(UnlimitedEnchantDialogController),
    };

    /// <summary>
    /// CUIService::FUN_141adc2c0 (@0x141adc2c0, uiservice.cpp:1545-1563), which UITalkManager::ResetTalk (@0x141b20210,
    /// uitalkcinematic.cpp:1530) runs at every talk end: the player's end (SendNpcTalkMode0, :1451), the server's NpcTalk mode 0
    /// (:1033) and the cinematic components' ends (cinematiccomponent.cpp:474, :1130). Each dialog of the list is closed with
    /// CloseDialog (@0x141adc5d0, uiservice.cpp:1604-1612): vfunc_67 when it is open (FUN_141924630: vfunc_55 is 0). A dialog
    /// this HUD has not registered is skipped (the lookup fails).
    /// Only runs at a talk end: two short loops, no allocation. Returns how many it closed.
    /// </summary>
    public static int CloseTalkDialogs(IReadOnlyList<UiController> dialogs) => CloseEach(TalkDialogs, dialogs);

    /// <summary>
    /// The dialogs CUIService::FUN_141adc190 (@0x141adc190, uiservice.cpp:1521-1541) closes, in its order: skill preview 0x4ec3,
    /// character 0x2711, closet 0x4f76, inventory 0x4e2d, skill book 0x4f2d, quests 0x4e3e, trophies 0x4e73, world map 0x4e42, mail
    /// 0x4e49, mail send 0x4e4a, community 0x4e4d, merat market 0x4ec1, options 0x4ef3, fitting doll 0x4e77, furnishing storage
    /// 0x4e78, item exchange scroll 0x4f14, camera mode help 0x4f3e, lapenshard 0x4f6d.
    /// </summary>
    internal static readonly Type[] CubeModeDialogs =
    {
        typeof(SkillPreviewController), typeof(MyInfoController), typeof(ClosetDialogController), typeof(InventoryController),
        typeof(SkillBookTreeController), typeof(QuestDialogController), typeof(AchieveController), typeof(WorldMapController),
        typeof(MailListController), typeof(MailSendDialogController), typeof(CommunityController),
        typeof(Shop.MeratMarketDialogController), typeof(GameOptionController), typeof(FittingDollDialogController),
        typeof(ObjectStoreDialogController), typeof(ItemExchangeScrollDialogController), typeof(CameraModeHelpDialogController),
        typeof(LapenshardSystemController),
    };

    /// <summary>
    /// CUIService::FUN_141adc190 (@0x141adc190, uiservice.cpp:1521-1541), run by MyPC::vfunc_135 when the own pc enters the cube mode
    /// (mypc.cpp:1386, <see cref="CubeCraftState.Entered"/>): every message box closes with result 1 (FUN_14151f460), then each open
    /// dialog of the list. Every other window stays open. Returns how many dialogs it closed.
    /// </summary>
    public static int CloseCubeModeDialogs(IReadOnlyList<UiController> dialogs)
    {
        MessageBoxQueue.Clear(1);
        return CloseEach(CubeModeDialogs, dialogs);
    }

    /// <summary>CloseDialog (@0x141adc5d0, uiservice.cpp:1604-1612) for each type in order.</summary>
    static int CloseEach(Type[] types, IReadOnlyList<UiController> dialogs)
    {
        int n = 0;
        foreach (var type in types)
        {
            for (int i = dialogs.Count - 1; i >= 0; i--)
            {
                if (i >= dialogs.Count) continue;
                var d = dialogs[i];
                if (d.GetType() != type || d.IsClosed) continue;
                d.Close();
                n++;
                break;          // CUIService keeps one dialog per id
            }
        }
        return n;
    }

    /// <summary>
    /// The dialogs' part of CUIService::CloseClosableDialogs (@0x141adc050, uiservice.cpp:1496-1510) at a field unload: each registered
    /// dialog without flag 2 (<see cref="UiController.KeptAtSceneLeave"/>) that is open (vfunc_55 0) is closed at once (vfunc_68,
    /// <see cref="UiController.CloseAtOnce"/>), the always-on and not-closable ones too. The dialogs FUN_141ad9e50 opens again at the
    /// next field's entry (<see cref="UiController.ReopenedAtFieldEnter"/>) are kept instead of closed and reopened. The box queue's
    /// drop (FUN_14151f460(1)) is the caller's. Walked from the end: a close can unload a movie now. Returns how many it closed.
    /// </summary>
    public static int CloseClosable(IReadOnlyList<UiController> dialogs)
    {
        int n = 0;
        for (int i = dialogs.Count - 1; i >= 0; i--)
        {
            if (i >= dialogs.Count) continue;
            var d = dialogs[i];
            if (!d.IsDialogEntity || d.ReopenedAtFieldEnter) continue;
            if (d.CloseAtSceneLeave()) n++;
        }
        return n;
    }

    /// <summary>
    /// Context-aware overload of <see cref="CloseClosable(IReadOnlyList{UiController})"/>: evaluates each dialog's
    /// <see cref="UiController.IsReopenedAtFieldEnter"/> against <paramref name="ctx"/> (CUIService::FUN_141ad9e50,
    /// uiservice.cpp:714-790) so dialogs whose reopen condition does not hold are closed on the field unload and the scene leave.
    /// With <paramref name="failed"/>, a dialog whose close throws is told there and the later dialogs still close; without it the
    /// error is thrown at once.
    /// </summary>
    public static int CloseClosable(IReadOnlyList<UiController> dialogs, in FieldEnterReopenContext ctx,
        Action<UiController, Exception> failed = null)
    {
        int n = 0;
        for (int i = dialogs.Count - 1; i >= 0; i--)
        {
            if (i >= dialogs.Count) continue;
            var d = dialogs[i];
            if (!d.IsDialogEntity || d.IsReopenedAtFieldEnter(in ctx)) continue;
            try { if (d.CloseAtSceneLeave()) n++; }
            catch (Exception e) when (failed != null) { failed(d, e); }
        }
        return n;
    }

    /// <summary>
    /// The first open dialog that may not stay over a channel change that keeps the field, null when all may (LiveSession.Seamless;
    /// not the client's, which closes them all with the field). The windows of the own character and account may, whose contents
    /// come from no object of the old channel's field. A shop, a trade, an npc's talk, a mail, a market or any window not named here is tied to it, and
    /// the change then goes the client's way.
    /// </summary>
    public static UiController LeavesForChannel(IReadOnlyList<UiController> dialogs, in FieldEnterReopenContext ctx)
    {
        for (int i = 0; i < dialogs.Count; i++)
        {
            var d = dialogs[i];
            if (!d.IsDialogEntity || d.IsClosed || d.AlwaysOn || d.KeptAtSceneLeave || d.IsReopenedAtFieldEnter(in ctx)) continue;
            if (!StaysForChannel.Contains(d.GetType())) return d;
        }
        return null;
    }

    /// <summary>The exact types: a class derived from one of these is another window. The party, the menu, the messengers and the
    /// channel list itself are always on or reopened, so a field change does not close them either.</summary>
    static readonly HashSet<Type> StaysForChannel =
    [
        typeof(InventoryController), typeof(MyInfoController), typeof(SkillBookTreeController), typeof(QuestDialogController),
        typeof(WorldMapController), typeof(GameOptionController), typeof(SystemMenuController),
        typeof(CommunityController), typeof(GuildDialogController), typeof(AchieveController), typeof(KeySettingSelectController),
        typeof(MasteryController), typeof(FishingBookController), typeof(GameDictionaryController),
    ];

    /// <summary>
    /// Applies CUIService::FUN_141ad9e50's bTab2 gate (CubeMapInformationService::FUN_1410c3600(2) == 1, uiservice.cpp:728,
    /// :737-740, :778-779) on field entry / OnLoadUgcMap to the three persistent HUD dialogs (0x4e28 GameMenu, 0x4e5f
    /// MainPlayerInfo, 0x4f75 HighlightGameMenu): hides them in PlotMode == 2 and restores them when leaving PlotMode == 2,
    /// avoiding destructive CloseClosable teardown of controllers that are not recreated on WorldLoadComplete.
    /// </summary>
    public static void ApplyTab2(bool tab2, GameMenuController gameMenu, MainPlayerInfoController playerInfo,
        HighlightGameMenuController highlightMenu)
    {
        gameMenu?.SetTab2Hidden(tab2);
        playerInfo?.SetHideReason(MainPlayerInfoController.Tab2HideReason, !tab2);
        highlightMenu?.SetTab2Hidden(tab2);
    }
}
