using System.Linq;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>The scripted live combat run's hooks (MS2_LIVE_COMBAT_STEP, <see cref="Ms2Godot.Net.LiveSession.CombatRun"/>): each does what
/// a key press or a button click does, through the same handler.</summary>
public partial class HudScene
{
    /// <summary>The attack key pressed: the key bound to the attack action (0x49401) goes the way <see cref="CastKeys"/> sends it.
    /// True when the press gave a cast request.</summary>
    public bool AttackScripted()
    {
        if (levelUpGuide is { IsClosed: false }) levelUpGuide.Close();     // the level-up guide window opens over the field and hides the shots
        if (hudModel?.Keys is not { } keys) return false;
        for (int dik = 1; dik < Ms2.Ui.KeyboardKeys.Count; dik++)
            if (keys.IsKeyBoundToAction(dik, 0x49401)) return CastKey(dik) == true;
        return false;
    }

    /// <summary>The Godot physical key of the first keyboard key bound to the attack action (0x49401), for a press sent through
    /// the input path (Input.ParseInputEvent) as a player's; null when none is bound.</summary>
    public Key? AttackKeyScripted()
    {
        if (hudModel?.Keys is not { } keys) return null;
        for (int dik = 1; dik < Ms2.Ui.KeyboardKeys.Count; dik++)
            if (keys.IsKeyBoundToAction(dik, 0x49401) && GodotKeyOfId(dik) is { } k) return k;
        return null;
    }

    /// <summary>Whether the revival dialog or the auto-revive countdown is open (the own death's dialogs).</summary>
    public bool RevivalUiUp() => RevivalOpen || (autoRevive is { IsClosed: false });

    /// <summary>The open revival dialog's paid mode, its meso and merat costs and its two labels; null without the dialog.</summary>
    public string RevivalState() => RevivalOpen
        ? $"mode {revival.PaidMode}, meso cost {revival.MesoCost}, merat cost {revival.MeratCost}, labels \"{revival.Label1}\" / \"{revival.Label2}\""
        : null;

    /// <summary>The open revival dialog's instant revive meso cost; -1 without the dialog.</summary>
    public long RevivalMesoCost() => RevivalOpen ? revival.MesoCost : -1;

    /// <summary>The revival dialog's "onRevival(button)" callback, as its movie raises it. False without the dialog.</summary>
    public bool ReviveScripted(int button) => RevivalOpen && revival.OnCallback("onRevival", new object[] { button });

    /// <summary>The inventory's equip action on the bag item <paramref name="itemId"/> (the right click's put on, <see cref="InventoryController.PutOn"/>:
    /// a skin item goes out with its skin layer).
    /// False without the item or the inventory.</summary>
    public bool EquipScripted(int itemId, bool another = false)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var worn = another ? live?.Me.Equips?.Select(w => w.Uid).ToHashSet() : null;     // a second copy: the one not worn yet
        if (live?.Items.All.FirstOrDefault(e => e.Id == itemId && worn?.Contains(e.Uid) != true) is not { } e) return false;
        return EquipOwnScripted(e.Uid);
    }

    /// <summary>The same for the one bag item with this uid; at <paramref name="layer"/> instead of the right click's when it is given.</summary>
    public bool EquipOwnScripted(long uid, int layer = -1)
    {
        if (inventory == null || inventory.IsClosed) OpenInventory();
        if (inventory?.FindItem(uid) is not { } item) return false;
        if (layer < 0) inventory.PutOn(item); else inventory.RequestEquipItem(item, 0, layer);
        if (inventory is { IsClosed: false }) inventory.Close();     // the window would cover the field in the shots
        return true;
    }

    /// <summary>The abilities summed from the worn items now (the kept sums, taken again first), a copy.</summary>
    public System.Collections.Generic.Dictionary<int, int> OwnWornAbilitiesScripted()
    {
        RefreshOwnWorn();
        return ownWornAbilities != null ? new System.Collections.Generic.Dictionary<int, int>(ownWornAbilities) : new System.Collections.Generic.Dictionary<int, int>();
    }

    /// <summary>The click on the bag cell of item <paramref name="itemId"/> as the movie raises it: notifySlotUse(slot, button), button 0 the
    /// double click, 1 the right click. Opens the inventory (and leaves it open). False without the item or the inventory.</summary>
    public bool SlotClickScripted(int itemId, int button)
    {
        if (inventory == null || inventory.IsClosed) OpenInventory();
        if (inventory?.SlotNameOfItem(itemId) is not { } name) return false;
        return inventory.OnCallback("notifySlotUse", new object[] { name, button });
    }

    /// <summary>The saved tutorial step (save id 110) set as the server's guide record would: the events up to it are cleared, the next start.</summary>
    public bool GuideStepScripted(int step)
    {
        if (Ms2.Ui.Guide.GuideManager.Current is not { } g) return false;
        g.ClearStates();     // the account's own record holds save id 1 (everything cleared)
        g.ReceiveStates(new Ms2.Net.Packets.GuideRecordIn(new[] { (110, step) }, 0));
        g.QueueOccurrence(Ms2.Ui.Guide.GuideOccurrence.GuideClear, 0);     // the open conditions are tried on an occurrence
        return true;
    }

    /// <summary>Opens the inventory (the guide's InventoryDialog occurrence) when it is shut; the character window through the same menu route.</summary>
    public bool OpenInventoryScripted() { if (inventory == null || inventory.IsClosed) OpenInventory(); return inventory is { IsClosed: false }; }
    public void CloseInventoryScripted() { if (inventory is { IsClosed: false }) inventory.Close(); }

    /// <summary>The quest log's give-up button for a quest: the log opened when it is shut, then its movie's onGiveUpQuest
    /// (GiveUpQuest, uiquestdialog.cpp:1792); whether the open log took it.</summary>
    public bool QuestLogGiveUpScripted(int questId)
    {
        if (questLog == null || questLogSide == null || questLogSide.IsClosed) OpenQuestLog();
        if (questLog?.Host == null || questLogSide is not { IsClosed: false }) return false;
        questLog.Player.External?.Invoke(questLog.Host.Id, new object[] { "onGiveUpQuest", questId });
        return true;
    }

    /// <summary>Whether the minimap's mark of a portal shows; null without the minimap or the mark.</summary>
    public bool? MinimapPortalMarkScripted(int portalId) => minimapSide?.PortalMarkShown(portalId);

    /// <summary>The minimap's portal marks (id and whether each shows), the xblock portals with no mark and the marked portals
    /// the xblock lacks; null without the minimap.</summary>
    public string MinimapPortalMarksScripted()
    {
        if (minimapSide == null) return null;
        var marked = minimapSide.Marks.Where(m => m.HasPortal).Select(m => m.PortalId).ToList();
        string shown = string.Join(" ", marked.Select(id => $"{id}:{(minimapSide.PortalMarkShown(id) is { } v ? (v ? "shown" : "hidden") : "no clip")}"));
        return $"marks [{shown}], xblock only [{string.Join(" ", minimapXblockPortals.Except(marked))}], " +
            $"not in the xblock [{string.Join(" ", marked.Except(minimapXblockPortals))}]";
    }

    /// <summary>The minimap's entity of an npc: its icon, frame and layer and whether it shows; null without the minimap or the entity.</summary>
    public string MinimapNpcMarkScripted(int objectId) =>
        minimapSide?.Npcs.FirstOrDefault(n => n.ObjectId == objectId) is { Clip: not null } n
            ? $"icon {n.Icon}, frame {n.State}, layer {n.Layer}, guide {n.ShowGuide}, quest target {n.QuestTarget}, shown {minimapSide.NpcMarkShown(objectId)}"
            : null;

    /// <summary>The minimap's entity of an interact object: its icon and layer and whether it shows; null without it.</summary>
    public string MinimapNamedMarkScripted(string name) =>
        minimapSide?.NamedMark(name) is { } m ? $"icon {m.Icon}, layer {m.Layer}, shown {minimapSide.NamedMarkShown(name)}" : null;

    /// <summary>The minimap's forced minimize: the controller's, the movie's m_forceMinimize and its min/max button; null
    /// without the minimap.</summary>
    public string MinimapForceScripted() => minimapSide is { } c
        ? $"forced {c.ForceMinimize}, movie {c.MovieForceState()?.ToString() ?? "none"}, image {c.ImageName ?? "none"}, minimapInvisible {c.MinimapInvisible}"
        : null;

    /// <summary>The character window's avatar: its angles (m_kAngleBase) and its drawn front's turn from the camera (+x)
    /// toward the screen's right (-z), in degrees; null before the view is made.</summary>
    public (float X, float Y, float Z, float Yaw)? MyInfoAvatarScripted()
    {
        if (myInfo?.Avatar is not { } a) return null;
        for (int i = 0; i < GetChildCount(); i++)
            if (GetChild(i) is AvatarView { CopyBasis: Basis b })
            {
                var f = b * Vector3.Back;
                var (x, y, z) = a.Angle;
                return (x, y, z, Mathf.RadToDeg(Mathf.Atan2(-f.Z, f.X)));
            }
        return null;
    }

    /// <summary>A window point on the character window's m_mouseArea its hit test reaches; null when shut.</summary>
    public Vector2? MyInfoAvatarPointScripted() =>
        myInfoMovie?.Host.Entity is Ms2.Avm2.Flash.AsDisplayObject root && Descendant(myInfoMovie.Host, root, "m_mouseArea") is { } area
            ? WindowPoint(myInfoMovie, area) : null;

    /// <summary>A window point on the slot bound to <paramref name="binding"/> in any hosted movie; null when none shows it.</summary>
    public Vector2? SlotPointScripted(string binding) => SlotPoint(binding);

    /// <summary>The tooltip the movie showing the slot <paramref name="binding"/> gets for it (GameDataModel.getSlotTooltip):
    /// "none" when no movie shows it, "null" when the slot gives no tooltip, else the tooltip's item name and key count.</summary>
    public string SlotTooltipScripted(string binding)
    {
        foreach (var movie in FindMovies(GetTree().Root))
            if (Descendant(movie.Host, movie.Player.Stage, "binding=" + binding) is not null)
                return movie.Host.Controller.GetSlotTooltip(binding) is { } t
                    ? $"item name \"{(t.TryGetValue("itemName", out var n) ? n : "")}\" keys {t.Count}" : "null";
        return "none";
    }

    /// <summary><see cref="SendMouse"/> with the left or right button.</summary>
    public void SendMouseScripted(Vector2 at, bool? press, bool right) => SendMouse(at, press, right ? MouseButton.Right : MouseButton.Left);

    /// <summary>The system menu's leave button the way a click takes it (OnLeaveFieldClick @0x141b13880): the menu opened, its
    /// "leaveInField" box with the RoomExitWaitSecond countdown, whose end sends RequestMoveField 1; whether the field has the
    /// leave (a map type in its field data) so the box came up.</summary>
    public bool LeaveFieldScripted()
    {
        if (systemMenu == null || systemMenu.IsClosed) OpenSystemMenu();
        if (systemMenu is not { IsClosed: false } menu) return false;
        // the leave button OnLoadInit gives the map types with a leave entry (SystemMenuController.HasLeaveEntry; a home, type 3, leaves through LeaveHome)
        if (menu.MapType is not int t || !Ms2.Ui.Hud.SystemMenuController.HasLeaveEntry(t, menu.Global) || t == 3) return false;
        menu.OnLeaveFieldClick();
        return true;
    }

    /// <summary>Shuts every dialog (the HUD's CloseAllDialogs, the Esc path's).</summary>
    public void CloseAllDialogsScripted() => CloseAllDialogs();

    /// <summary>Shuts every dialog, then opens one of the everyday windows the way its menu button does (inventory: the guide's
    /// InventoryDialog occurrence, quest: the quest log toggle, sysmenu: the system menu); whether it is open. A live shot of the
    /// same window in two builds compares how the whole swf UI draws.</summary>
    public bool OpenWindowScripted(string name)
    {
        // the invite opens from inside the mentoring window, the skin window from the open Royale pass window's "+": those stay up;
        // an open pass window is kept as it is (closing it starts its close tween, during which it cannot open again)
        if (name != "mentorinvite" && !(name is "survskin" or "survpass" && MapleSurvivalPass != null)) CloseAllDialogs();
        switch (name)
        {
            case "inventory": return OpenInventoryScripted();
            case "quest": ToggleQuestLog(); return questLogSide is { IsClosed: false };
            case "sysmenu": OpenSystemMenu(); return systemMenu is { IsClosed: false };
            case "options": OpenGameOption(0); return optionHost?.Movie != null;     // the system menu's options entry, on the page it last showed
            case "achieve": OpenAchieve(); return AchieveOpen;
            case "fame": OpenFamePointBoard(); return FamePointBoardOpen;
            case "dailymission": OpenDailyMission(); return DailyMissionOpen;
            case "adventure": OpenAdventureLevel(); return AdventureLevelUp;
            case "adventureold": OpenAdventureLevel(false); return AdventureLevelUp;     // the older 0x4f87 while feature 0xfb is on (a harness override)
            case "levelpackage": OpenLevelUpPackage(); return LevelUpPackageOpen;
            case "wedding": OpenWedding(); return WeddingOpen;
            case "levelupguide": OpenLevelUpGuide(); return LevelUpGuideOpenScripted;
            case "dictionary": OpenGameDictionary(); return gameDictionaryMovie != null && gameDictionary?.IsClosed == false;
            case "keyboardguide": OpenKeyboardGuide(); return KeyboardGuideOpen;
            case "constructhelp": SetConstructHelp(true); return ConstructHelpOpen;
            case "camerahelp": SetCameraModeHelp(true); return cameraModeHelpMovie != null && cameraModeHelp?.IsClosed == false;
            case "ranking": OpenGameRanking(null); return GameRankingDialog != null;        // the game menu entry 29 (ToggleDialog(0x4f24))
            default:
                if (name.StartsWith("ranking:", StringComparison.Ordinal) && int.TryParse(name[8..], out int rankType))
                {
                    OpenGameRanking(rankType);
                    return GameRankingDialog != null;
                }
                break;
#if MS2_TESTHOOKS
            case "survpass": OpenMapleSurvivalPass(); return MapleSurvivalPass != null;     // the Royale pass window (entry 50 with feature 160)
            case "survskin": OpenMapleSurvivalPass(); MapleSurvivalPass?.OnSkinPlus(0); return MapleSurvivalSkin != null && MapleSurvivalPass != null;   // the pass window's "+" on the tail slot, the pass window behind
#endif
            case "worldchampion": WorldChampionMode8(); return Net.LiveSession.Instance != null;   // entry 52: the dialog opens on the answer
            case "mastery": OpenMastery(); return MasteryOpen;
            case "famemenu": FamePointBoardMenu(); return FamePointBoardOpen;    // the game menu entry: s_fame_point_board_warn2 without a tab
            case "meratmarket": return OpenMeratMarket() is { IsClosed: false };     // the market's open asks 0x6b, 0x16 and 0x67 (vfunc_65)
            case "meratregister": return OpenMeratMarketRegister() is { IsClosed: false };
            case "blueprintmarket": return OpenBlueprintMarket() is { IsClosed: false };
            case "cashshop": OpenCashShop(); return CashShopOpen;     // the game menu entry 16 ("cashshop")
            // the game menu entry: it only asks the server (MentoringRequest), the window follows the server's mode 9 (OnShowDialog),
            // so the mentorinvite step (after a wait) checks it
            case "mentoring": MentoringMenu(); GD.Print("live: " + MentoringStateLines()); return true;
            case "mentorinvite":      // the mentoring window's mentor-page invite button: the mentee search
                if (!MentoringOpen) MentoringMenu();
                OpenInviteMentoring(true); GD.Print("live: " + MentoringStateLines()); return MentoringOpen && InviteMentoringOpen;
        }
        return false;
    }

    /// <summary>The open bag shows the tab that holds the item (the live step invtab:), as a click on the tab bar does.</summary>
    public bool ShowBagTabOf(int itemId) => inventory is { IsClosed: false } && BagView is { } v && inventory.ShowTab(v.TabOfItem(itemId));

    /// <summary>Harness: the window point on the named descendant (a dotted path of names) of a shown hosted movie whose id holds
    /// <paramref name="movieId"/>, where the movie's hit test reaches it; null when there is none. With the ids of the shown
    /// movies for the log.</summary>
    public (Vector2? At, string Shown) MoviePointScripted(string movieId, string path)
    {
        var shown = new System.Collections.Generic.List<string>();
        Vector2? at = null;
        foreach (var movie in FindMovies(GetTree().Root))
        {
            if (!MovieDialog.IsViewShown(movie)) continue;
            shown.Add(movie.Host.Id);
            if (at != null || !movie.Host.Id.Contains(movieId) || movie.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject o) continue;
            var names = path.Split('.');
            if (movie == MessageBoxLayer.NativeLayer)      // a box the engine draws has no children to name, only its buttons
            {
                if (names[^1] is ['m', '_', 'b', 'u', 't', 't', 'o', 'n', >= '0' and <= '2' and var button]) at = MessageBoxLayer.Instance?.ButtonPoint(button - '0');
                continue;
            }
            // the message box movie's controls hang under the clip its controller holds, not under the movie's root: a path
            // may name that clip first (msgbox1.m_button0) or go straight to its control (m_button0)
            if (movie == MessageBoxLayer.LayerMovie && MessageBoxLayer.Instance?.BoxClip is { } box)
            {
                o = box;
                if (names.Length > 1 && names[0].StartsWith("msgbox")) names = names[1..];
            }
            foreach (var n in names)
            {
                var next = Descendant(movie.Host, o, n);
                // a clip the movie's script holds in a property (the message box's m_button0 under the box clip) is no child of the
                // display list by that name: the property is the path's next part
                if (next == null && movie.Host.Get(o, n) is Ms2.Avm2.Flash.AsDisplayObject prop) next = prop;
                if (next == null)
                {
                    shown.Add($"[no {n} under {Ms2.Avm2.Rt.ToString(movie.Host.Get(o, "name"))}: {string.Join(" ", NamesBelow(movie.Host, o, 2))}]");
                    o = null; break;
                }
                o = next;
            }
            if (o != null) at = WindowPoint(movie, o);
        }
        return (at, string.Join(" ", shown));
    }

    /// <summary>The names of the display objects below <paramref name="o"/> down to <paramref name="depth"/> levels, as a dotted tree for the log.</summary>
    static System.Collections.Generic.List<string> NamesBelow(Ms2.Ui.UiHost h, Ms2.Avm2.Flash.AsDisplayObject o, int depth)
    {
        var names = new System.Collections.Generic.List<string>();
        void Walk(Ms2.Avm2.Flash.AsDisplayObject d, string prefix, int left)
        {
            if (d is not Ms2.Avm2.Flash.AsContainer c || left == 0 || names.Count > 60) return;
            foreach (var k in c.Children)
            {
                string name = prefix + Ms2.Avm2.Rt.ToString(h.Get(k, "name"));
                names.Add(name);
                Walk(k, name + ".", left - 1);
            }
        }
        Walk(o, "", depth);
        return names;
    }

    /// <summary>Harness: a mouse move (<paramref name="press"/> null), press or release at a window point, through Godot's input.</summary>
    public void MouseScripted(Vector2 at, bool? press) => SendMouse(at, press);

    /// <summary>The open trophy window switched to the category row <paramref name="categoryId"/> as its tree's click does
    /// (onTabChange of the row's index and id); what the page then shows, for the log. Null when the window is shut or has no
    /// such row.</summary>
    public string AchieveTabScripted(int categoryId)
    {
        if (!AchieveOpen || achieve.Host?.Entity == null) return null;
        var rows = achieveCategories.GetRows();
        int index = rows.FindIndex(r => r.Id == categoryId);
        if (index < 0) return null;
        achieve.OnCallback("onTabChange", new object[] { (double)index, (double)categoryId });
        var h = achieve.Host;
        string name = achieveTexts.TableString(0x4a, categoryId);
        if (rows[index].Tab == 1)
            return $"{name}: the summary, score {achieve.Book.Sum} ({string.Join("/", achieve.Book.Tally)})";
        if (h.Child("m_heroTrophy") is not { } hero || h.Child("m_list", hero) is not { } list) return $"{name}: no list";
        var dp = h.Get(list, "dataProvider");
        int n = Ms2.Avm2.Rt.ToInt32(h.Get(dp, "length"));
        var opts = new Ms2.Ui.Hud.AchieveController.FilterOptions
        {
            Survival = rows[index].Tab == 2, CategoryTag = rows[index].CategoryTag, ContentsTag = rows[index].ContentsTag, Filter = 4,
        };
        var shown = achieve.Book.GetListFromTable(0, 0, false, false).Where(a => achieve.RowFilter(a, "", opts)).ToList();
        var started = shown.FirstOrDefault(a => a.State == 2 && a.IsStarted) ?? shown.FirstOrDefault();
        string first = started != null && achieve.Row(started) is { } row
            ? $", first {row["name"]} {(row.TryGetValue("cur", out var cur) ? cur : "-")}/{(row.TryGetValue("max", out var max) ? max : "-")}"
            : "";
        return $"{name}: {n} rows, {shown.Count} by the filter{first}";
    }

    /// <summary>The open fame point board switched to the tab of <paramref name="alliance"/> as the tab bar's click does
    /// (selectedIndex, whose INDEX_CHANGE calls onChangeTab); what the page then shows, for the log. Null when the board is
    /// shut or has no such tab.</summary>
    public string FameTabScripted(int alliance)
    {
        if (!FamePointBoardOpen || famePointBoard.Host?.Entity is null) return null;
        int index = famePointBoard.Tabs.ToList().IndexOf(alliance);
        var h = famePointBoard.Host;
        if (index < 0 || h.Child("m_tab") is not { } bar) return null;
        h.Set(bar, "selectedIndex", index);
        string Text(string name) => h.Child(name) is { } t ? Ms2.Avm2.Rt.ToString(h.Get(t, "text")) : "-";
        var contents = h.Child("m_fameLog") is { } log ? h.Get(log, "m_contents") : null;
        int lines = contents == null ? -1 : Ms2.Avm2.Rt.ToInt32(h.Get(contents, "numChildren"));
        var (cur, max, point) = famePointBoard.Fame.Progress(alliance);
        return $"shown {famePointBoard.Shown}: {Text("m_allianceName")} / {Text("m_allianceGrade")}, fame {cur}/{max} {point}, {lines} log lines";
    }

    /// <summary>The player's trophy <paramref name="id"/> as the book has it, for the log.</summary>
    public string AchieveStateScripted(int id) =>
        Ms2Godot.Net.LiveSession.Instance?.Achieves.Find(id) is { } a
            ? $"state {a.State} grade {a.CurGrade} start {a.StartGrade} count {a.Count} rewards waiting {a.RewardCount}"
            : "none";

    /// <summary>
    /// A left click on the chat link of trophy <paramref name="id"/> grade <paramref name="grade"/>, as the messenger movie's
    /// showTooltipTextLinkEvent runs it (scripted for the log; a real click dispatches the TextEvent.LINK): the link the trophy
    /// notices make (AchieveLink), its text after "event:" split on ",", and getUserData "getAchieve" with fields 1, 3, 4
    /// and 5 on the first chat window. Then the trophy window's getTooltipAchieve(id, grade), the window opened when it is
    /// shut. Id 0 takes the book's first trophy with a recorded grade (complete) and <paramref name="grade"/> -1 its first
    /// grade without one (in progress). For the log.
    /// </summary>
    public string AchieveLinkScripted(int id, int grade)
    {
        if (Ms2Godot.Net.LiveSession.Instance?.Achieves is not { Notices: { } notices } book) return "no trophy notices";
        if (id == 0)
        {
            var pick = book.GetListFromTable(0, 0, false, false).Where(a => a.Data != null)
                .SelectMany(a => a.Data.GradeConditions.Keys.OrderBy(g => g).Select(g => (a, g)))
                .FirstOrDefault(x => grade < 0 ? x.a.State == 2 && x.a.GetValue(x.g) == 0 : x.a.GetValue(x.g) != 0);
            if (pick.a == null) return "no such trophy in the book";
            (id, grade) = (pick.a.Id, pick.g);
        }
        string link = notices.AchieveLink(id, grade);
        int at = link.IndexOf("event:", System.StringComparison.Ordinal), end = at < 0 ? -1 : link.IndexOf('\'', at);
        if (end < 0) return $"trophy {id} grade {grade}: no link ({link})";
        var f = link[(at + 6)..end].Split(',');
        if (messengers.Count == 0 || f.Length < 6) return $"trophy {id} grade {grade}: no chat window or fields ({link})";
        static string Show(System.Collections.Generic.IDictionary<string, object> t) => t == null ? "null" : string.Join(" | ",
            new[] { "title", "grade", "desc", "reward", "state", "closeButton", "comment", "imgPath" }.Where(t.ContainsKey).Select(k => $"{k}={t[k]}"));
        var chat = messengers[0].Side.GetUserData("getAchieve", new object[] { f[1], f[3], f[4], f[5] });
        if (!AchieveOpen) OpenAchieve();
        var window = AchieveOpen ? achieve.GetUserValue("getTooltipAchieve", new object[] { (double)id, (double)grade }) as System.Collections.Generic.IDictionary<string, object> : null;
        return $"trophy {id} grade {grade}: link {link} -> chat tooltip {Show(chat)}; window tooltip {Show(window)}";
    }

    /// <summary>The trophy window's reward button of trophy <paramref name="id"/> (onReward); the window opened when it is shut.
    /// Whether the request went out.</summary>
    public bool AchieveRewardScripted(int id)
    {
        if (!AchieveOpen) OpenAchieve();
        return AchieveOpen && achieve.OnCallback("onReward", new object[] { (double)id });
    }

    /// <summary>The open inventory switched to a tab (<see cref="Ms2.Ui.Hud.InventoryController.ShowTab"/>); whether it shows it.</summary>
    public bool InventoryTabScripted(int tab) => inventory is { IsClosed: false } inv && inv.ShowTab(tab);

    /// <summary>Opens the character window through the menu's route (OpenMyInfo); whether it is up afterwards.</summary>
    public bool OpenCharScripted() { OpenMyInfo(); return myInfoMovie != null; }

    /// <summary>The guide event's state for the run: 0 idle, 1 opening, 2 open (GuideEntity m_nState), 3 cleared; -1 without
    /// the guide or the event.</summary>
    public int GuideEventScripted(int id)
    {
        if (Ms2.Ui.Guide.GuideManager.Current is not { } g || g.FindEntity(id) is not { } e) return -1;
        return g.IsCleared(id) ? 3 : e.State;
    }

    /// <summary>The guide's running events and held limits, for the log.</summary>
    public string GuideStateText() => Ms2.Ui.Guide.GuideManager.Current?.DescribeState() ?? "no guide manager";

    /// <summary>The worn item <paramref name="itemId"/>, gear first and then the outfit, taken off: the inventory view's unequip request, as the character window's
    /// take-off sends it. False when it is not worn.</summary>
    public bool UnequipScripted(int itemId)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if ((live?.Me.Equips?.FirstOrDefault(e => e.Id == itemId) ?? live?.Me.Outfit2?.FirstOrDefault(e => e.Id == itemId)) is not { } worn
            || live.Inventory?.RequestUnequip == null) return false;
        live.Inventory.RequestUnequip(worn.Uid);
        return true;
    }

    /// <summary>The player turned to face <paramref name="target"/> (a world position) on the flat, as a turn before a press.
    /// Returns the distance to it, or -1 without a player.</summary>
    public float FaceScripted(Vector3 target)
    {
        if (player == null) return -1;
        var d = target - player.GlobalPosition; d.Y = 0;
        player.Face(d);
        return d.Length();
    }

    /// <summary>The own cast of skill <paramref name="skillId"/> through the request and route a quick slot click takes
    /// (<see cref="CastOwn"/>), without the slot. True when the request was not refused.</summary>
    public bool CastSkillScripted(uint skillId)
    {
        var w = QuickSlotWorld();
        var held = w.Weapon is { } h ? weaponActions.FindAction(h.Right, h.Left) : null;
        if (w.Tables.GetSkillData(skillId) is { } sd)
            GD.Print($"live: combat skill {skillId} weapons {string.Join(' ', sd.Weapons.Select(x => $"R{x.RightHand}/L{x.LeftHand}"))}, held R{w.Weapon?.Right}/L{w.Weapon?.Left}");
        if (RequestOwn(w, skillId, held, 0) is not { } r) return false;
        RouteOwn(r);
        return true;
    }

    /// <summary>The key id that gives skill <paramref name="skillId"/> (KeyTable GetSkillIdByKey, as <see cref="KeyRequest"/> reads
    /// a press), 0 when no key gives it. The attack key is read as giving no skill: the sought skill sits on a quick slot.</summary>
    public int SkillKeyScripted(uint skillId)
    {
        if (hudModel?.Keys is not { } keys) return 0;
        var w = QuickSlotWorld();
        for (int dik = 1; dik < Ms2.Ui.KeyboardKeys.Count; dik++)
            if (keys.GetSkillIdByKey(dik, w.HasPc, static () => 0, null, hudModel.ServerKeys, null, false) == (int)skillId) return dik;
        return 0;
    }

    /// <summary>A press of the key id <paramref name="dik"/> through the cast key route (<see cref="CastKey"/>, MyPC::vfunc_104):
    /// null when the key gives no skill, false when its quick slot item refused, true when it went to the request.</summary>
    public bool? CastKeyScripted(int dik) => CastKey(dik);

    /// <summary>A press of the key id <paramref name="dik"/> as an input event through the cast keys' read
    /// (<see cref="CastKeys"/>, with its gate <see cref="Ms2.Ui.InputBlock.OwnKeysBlocked"/>): true when the key gave a skill.
    /// False for a key with no Godot key.</summary>
    public bool CastKeyPressScripted(int dik) =>
        GodotKeyOfId(dik) is { } g && CastKeys(new InputEventKey { Pressed = true, PhysicalKeycode = g });

    /// <summary>The Godot key a player presses for key id <paramref name="dik"/>; null for a key with none.</summary>
    public Key? GodotKeyScripted(int dik) => GodotKeyOfId(dik);

    /// <summary>The own skill state's cast as the live log prints it: the skill, its motion, the continue loop's flags and charge
    /// tick, and whether the sequence's chain flag (m_b112) is up; "none" without a cast.</summary>
    public string OwnCastScripted() => ownCast == null ? "none"
        : $"skill {ownCast.Skill.Id} motion {ownCast.Motion} loop {ownLoop.Loop} in loop {ownLoop.InLoop} repeat {ownLoop.Repeat} "
          + $"charge tick {ownLoop.ChargeTick} ended {ownWindow.Ended}";

#if MS2_TESTHOOKS
    /// <summary>A goto button of the quest guide as its movie raises it (onMoveField, onMoveDungeon, onMoveReEntry, ...) with the quest id,
    /// after the guide's button list for the quest. Null without the guide or a record of the quest.</summary>
    public string QuestGuideGotoScripted(string callback, int questId)
    {
        if (questGuideSide?.State?.Get(questId) is not { } r) return null;
        var buttons = questGuideSide.GotoButtons?.Invoke(questGuideSide.Table?.Quest(questId), r);
        questGuideSide.OnCallback(callback, new object[] { (uint)questId });
        return $"buttons [{string.Join(" ", buttons ?? new System.Collections.Generic.List<string>())}], {callback} raised";
    }

    /// <summary>The own skill state's cast id and skill id (0, 0 without a cast), for a step that counts the casts.</summary>
    public (long Cast, uint Skill) OwnCastIdScripted => ownCast == null ? (0, 0) : (ownCast.CastId, ownCast.Skill.Id);
    /// <summary>Harness view of the own chain: the next cast, the combo window, the refused poll and the queued cooling cast.</summary>
    public string OwnChainScripted => ownCast == null ? "idle" :
        $"run {ownCast.Skill.Id} m{ownCast.Motion}{(ownCast.MotionDone ? "d" : "")} next {ownNext?.Skill.Id ?? 0} queued {ownQueued?.Skill.Id ?? 0} " +
        $"win i{(ownWindow.InputCombo ? 1 : 0)} si{(ownWindow.SelfInputCombo ? 1 : 0)} c{(ownWindow.Combo ? 1 : 0)} sc{(ownWindow.SelfCombo ? 1 : 0)} e{(ownWindow.Ended ? 1 : 0)} " +
        $"ended {(ownEnded ? 1 : 0)} refused {ownAsk.Key:x}:{ownAsk.Skill?.Id ?? 0}";
    /// <summary>Harness: whether the own buff strip draws additional effect <paramref name="id"/>.</summary>
    public bool BuffBarShowsScripted(uint id) => playerInfo?.BuffShown(id) == true;
    /// <summary>Harness: the trigger string group's text of "$<paramref name="key"/>$" (a running custom trigger string event's text).</summary>
    public string TriggerStringScripted(string key) => hudModel.Tables.TriggerStrings.GetString("$" + key + "$");
    /// <summary>Harness: the text the last trigger side popup showed.</summary>
    public string LastTriggerSidePopupTextScripted => LastTriggerSidePopupText;
    /// <summary>Harness: a burning event widget opened at the field entry.</summary>
    public bool BurningWidgetOpenScripted => eventWidgets?.Exists(m => m.Host.Controller is Ms2.Ui.Hud.BurningEventWidgetController) == true;
#endif

    /// <summary>The own skill state runs (<see cref="OwnSkillStateRuns"/>).</summary>
    public bool OwnSkillStateRunsScripted => OwnSkillStateRuns();

    /// <summary>The click on quick slot <paramref name="slot"/> (SkillSlot::vfunc_13, MainPlayerInfoController.UseSlot): a key
    /// bound slot presses its key, else the slot's skill goes to the request. False without the bar.</summary>
    public bool QuickSlotClickScripted(int slot)
    {
        if (playerInfo == null || slot < 0) return false;
        playerInfo.UseSlot(slot);
        return true;
    }

    /// <summary>The window point a mouse click on quick slot <paramref name="slot"/> lands on (the slot clip's hit area); null
    /// without the bar or the slot.</summary>
    public Vector2? QuickSlotPointScripted(int slot) =>
        playerInfoMovie != null && playerInfo?.SlotObject(slot) is Ms2.Avm2.Flash.AsDisplayObject d ? WindowPoint(playerInfoMovie, d) : null;

    /// <summary>Quick slot <paramref name="slot"/>'s icon scale (BaseSlot's contentCanvas.scaleX, which startIconTween's shrink
    /// and grow tweens drive: 1 at rest, 0.8 at the shrink's end); NaN without the slot.</summary>
    public double QuickSlotIconScaleScripted(int slot) =>
        playerInfoMovie?.Host is { } h && playerInfo?.SlotObject(slot) is { } o && h.Get(o, "contentCanvas") is { } cc
            ? Ms2.Avm2.Rt.ToNumber(h.Get(cc, "scaleX")) : double.NaN;

    /// <summary>The quick slots' cooldown answer for skill <paramref name="skillId"/>: each slot holding it, whether the slot
    /// shows the skill's running cooldown (<see cref="Ms2.Ui.Skills.SkillSlotState.NotifyCooldownStart"/>, the check that runs
    /// the slot's onCooldownStart) with its time left and total; the same check without a slot when none holds it.</summary>
    public string CooldownScripted(uint skillId)
    {
        var w = QuickSlotWorld();
        if (w.Tables.GetSkillData(skillId) is not { } sd) return "no skill data";
        string One(Ms2.Ui.Skills.SkillSlotState s) =>
            s.NotifyCooldownStart(sd.CooldownKey, out float remain, out float total) ? $"shown {remain:F2}/{total:F2}" : "not shown";
        var parts = new System.Collections.Generic.List<string> { $"useCoolDownShowUI {sd.Condition.UseCoolDownShowUI}" };
        for (int i = 0; playerInfo != null && i < Ms2.Ui.Hud.MainPlayerInfoController.SlotCount; i++)
            if (playerInfo.ShownEntry(i) is var e && e.SkillId == (int)skillId)
                parts.Add($"slot {i}: {One(new Ms2.Ui.Skills.SkillSlotState(w, (uint)e.SkillId, e.ItemId, e.ItemUid))}");
        if (parts.Count == 1) parts.Add($"no slot holds it; without a slot: {One(new Ms2.Ui.Skills.SkillSlotState(w, skillId, 0, 0))}");
        return string.Join(", ", parts);
    }

    /// <summary>Harness: the learning quest dialog no longer opens by itself (as with its game option on), so a shot of the
    /// screen centre is not covered by the next new learning quest. True when the dialog object exists.</summary>
    public bool LearningAutoOpenOffScripted() { learningAutoOpenOff = true; return learningQuest != null; }

    /// <summary>The Escape key pressed as the real key goes: a shown message box takes it first (its layer sees the keys before the
    /// scene, UIMessageBox::vfunc_13 @0x1419f7560), else the dialog key handler. True when a box or a dialog took it.</summary>
    public bool EscScripted() =>
        MessageBoxLayer.Instance?.Controller is { IsIdle: false } boxes ? boxes.ProcessKey("escape") :
        DialogKeys(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true, Echo = false });

    /// <summary>Harness: the player's move input driven by the script (x right, y forward, camera relative); false without a player.</summary>
    public bool DriveScripted(Vector2 input, bool walk)
    {
        if (player == null) return false;
        player.ScriptDriven = true; player.Input2 = input; player.WalkMode = walk;
        return true;
    }

    /// <summary>Harness: the camera-relative move input (the inverse of Player.WorldDir) that runs the player toward
    /// <paramref name="target"/> (a world position) on the flat. Returns the flat distance, or -1 without a player.</summary>
    public float DriveTowardScripted(Vector3 target, bool walk)
    {
        if (player == null) return -1;
        var d = target - player.GlobalPosition; d.Y = 0;
        float len = d.Length();
        if (len < 1f) { DriveScripted(Vector2.Zero, walk); return len; }
        d /= len;
        var fwd = new Vector3(-Mathf.Sin(player.CameraYaw), 0, -Mathf.Cos(player.CameraYaw));
        var right = new Vector3(-fwd.Z, 0, fwd.X);
        DriveScripted(new Vector2(d.Dot(right), d.Dot(fwd)), walk);
        return len;
    }

    /// <summary>Harness: gives the player back to the keyboard.</summary>
    public void DriveEnd() { if (player != null) { player.Input2 = Vector2.Zero; player.ScriptDriven = false; } }

    /// <summary>Harness: whether the fishing float game is open, and its words for the log.</summary>
    public bool FishingFloatOpenScripted => FishingFloatOpen;

    /// <summary>Harness: the fishing action key's press or release as the float dialog reads it (UIFishingFloatDialog::vfunc_13);
    /// false when the dialog is not open.</summary>
    public bool FishingFloatKeyScripted(bool pressed)
    {
        if (!FishingFloatOpen) return false;
        fishingFloat.ActionKeyEvent(pressed);
        return true;
    }

    /// <summary>Harness: whether the dark stream score dialog (0x4ee4) is open, and the result window's words.</summary>
    public bool DarkStreamScoreOpenScripted => ScoreDialogOpen;
    public string DarkStreamResultScripted => DarkStreamResultText();

    /// <summary>Harness: the mastery dialog opened if closed, then the craft button's box for a recipe of the shown tab (the
    /// crafting tabs' OnCraftOk -> OpenCraftBox; the magic scroll tab's -> CraftMagicScroll). False when the dialog is not up.</summary>
    public bool MasteryCraftBoxScripted(int recipeId, bool scroll)
    {
        if (!MasteryOpen) OpenMastery();
        if (mastery == null || masteryMovie?.Loaded != true) return false;
        if (scroll) mastery.CraftMagicScroll(recipeId); else mastery.OpenCraftBox(recipeId);
        return true;
    }

    /// <summary>Harness: the mastery dialog opened if closed, main tab 2's housing slot shown and the furniture page of the
    /// item's category filled (onSelectList); the category and the page's item ids, or why nothing was shown.</summary>
    public string MasteryHousingPageScripted(int itemId, out bool listed)
    {
        listed = false;
        if (!MasteryOpen) OpenMastery();
        if (mastery == null || masteryMovie?.Loaded != true) return "not loaded";
        var table = mastery.HousingItems() ?? hudModel.Tables.Housing;
        var row = table?.Rows.FirstOrDefault(r => r.ItemId == itemId);
        if (row == null) return "no housing row";
        var host = masteryMovie.Host;
        host.Invoke(host.Child("m_mainTab"), "setSelectedButtonByIndex", 2);
        mastery.OnCallback("onSelectCategory", new object[] { 2 });
        host.Set(host.Child("m_subTab"), "selectedIndex", 0);
        mastery.OnCallback("onSelectMastery", new object[] { 0 });
        mastery.OnCallback("onSelectList", new object[] { row.CategoryIndex });
        var ids = mastery.HousingPageRows(row.CategoryIndex)?.Select(r => r.ItemId).ToList() ?? new System.Collections.Generic.List<int>();
        listed = ids.Contains(itemId);
        return $"category {row.CategoryIndex}, priced {row.HasPrice}, page {ids.Count} [{string.Join(" ", ids.Take(40))}]";
    }

    /// <summary>Harness: the mastery dialog's gathering tab (main tab 0) on the sub-tab, and the state texts of the type's first three
    /// recipes as the list shows them.</summary>
    public string MasteryRecipeStatesScripted(int subTab, int type)
    {
        if (!MasteryOpen) OpenMastery();
        if (mastery == null || masteryMovie?.Loaded != true) return "not loaded";
        var host = masteryMovie.Host;
        host.Invoke(host.Child("m_mainTab"), "setSelectedButtonByIndex", 0);
        mastery.OnCallback("onSelectCategory", new object[] { 0 });
        host.Set(host.Child("m_subTab"), "selectedIndex", subTab);
        mastery.OnCallback("onSelectMastery", new object[] { subTab });
        return string.Join(" | ", mastery.RecipeStateTexts(type, 3));
    }

    /// <summary>Harness: the mastery craft's state (type, total, done, pending) and why a recipe's precheck would refuse it.</summary>
    public (int Type, int Total, int Done, bool Pending) MasteryCraftStateScripted() => mastery?.CraftState ?? default;
    public string MasteryCraftBlockedScripted(int recipeId)
    {
        if (!MasteryOpen) OpenMastery();
        return mastery != null && masteryMovie?.Loaded == true ? mastery.CraftBlocked(recipeId).ToString() : "not loaded";
    }
    /// <summary>The recipe's ingredients as "item id or tag x count", for a harness line that says which one is short.</summary>
    public string MasteryRecipeIngredientsScripted(int recipeId) =>
        mastery?.Table.Find(recipeId) is { } r ? string.Join(" ", r.Ingredients.Select(i => $"{(i.Tag != 0 ? "tag" + i.Tag : i.ItemId.ToString())}x{i.Count}")) : "no recipe";
    public bool BoxTypeScripted(Ms2.Ui.Hud.MessageBoxData box, string text) => MessageBoxLayer.Instance?.Controller?.SetInputText(box, text) == true;
}
