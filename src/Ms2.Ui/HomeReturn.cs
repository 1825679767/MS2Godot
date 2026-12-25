namespace Ms2.Ui;

/// <summary>
/// The game menu's home button and the leave home asks: UIGameMenuDialog's home entry handler (@0x14193b750,
/// uigamemenudialog.cpp:1830-1880) with its own home part (@0x14193e9c0, :2463-2491), and UISystemMenuDialog::LeaveHome
/// (@0x141b13b30, uisystemmenudialog.cpp), which the system menu's leave button runs too, and the home info panel's leave button on the Korean client.
/// The decisions only; the HUD shows the notices and boxes and sends the packets.
/// </summary>
public static class HomeReturn
{
    /// <summary>Common strings the two handlers show (FUN_141275260(id, 1, 0) notices and FUN_140d73e40(1, id) boxes).</summary>
    public const int InvalidState = 0x86e, Forbidden = 0x86f, ForbiddenSamePlace = 0x870, ConfirmGoHome = 0x875,
        WithoutIndoor = 0x878, ConfirmPlace = 0x876, ConfirmLastPlace = 0x877;

    /// <summary>The model house dialog the home entry opens for a character without a home (OpenDialog(0x4f3f) while closed).</summary>
    public const int ModelHouseDialog = 0x4f3f;

    /// <summary>MyPC::FUN_141527160's target state for the home return (0x27).</summary>
    public const int ReturnState = 0x27;

    /// <summary>What the client knows when the home entry is clicked.</summary>
    public readonly record struct Facts(
        bool HasPlayer,
        // PC::FUN_141659690 (pc.cpp:1854): the cube craft holds a lift (mode 2).
        bool CraftHoldsLift,
        bool Dead,
        // MyPC::FUN_141527160(0x27) (mypc.cpp:1873-1882): the own state may enter the return.
        bool StateAllowsReturn,
        // CubeMapInformationService::FUN_1410d2f10: the field is a home map (map type 3).
        bool FieldIsHome,
        // The service's f330 (FUN_1410c3650).
        int PlotMode,
        // The service's owner (FUN_1410c3180) is the local account (DAT_143ab2820).
        bool OwnerIsSelf,
        // The field's homeReturnable (CFieldData m_nHomeReturnable).
        bool FieldHomeReturnable,
        // MyPC::GetUGCMapInfo() != 0.
        bool HasHomeInfo,
        // MyPC::HasNoHome.
        bool HasNoHome,
        // The home info's plot (+0x1c).
        int PlotId,
        // GetHomeInfoDialog(0x4ed8) finds the home info dialog.
        bool HomeInfoUp,
        // GetHomeMenuDialog(0x4f7c) finds the home menu.
        bool HomeMenuUp,
        bool ModelHouseClosed);

    public enum Step
    {
        /// <summary>Nothing happens (no player, no home info, the model house already open).</summary>
        Nothing,
        /// <summary>The system notice of <see cref="Answer.Notice"/>.</summary>
        Notice,
        /// <summary>In the own home: the home info dialog's leave (FUN_1412c7600: <see cref="LeaveFromHomeInfo"/>).</summary>
        LeaveHome,
        /// <summary>In the own home in design mode: UIHomeMenuDialog::ToggleDesignMode.</summary>
        ToggleDesignMode,
        /// <summary>In the own home in blueprint mode: UIHomeMenuDialog::ToggleBlueprintMode.</summary>
        ToggleBlueprintMode,
        /// <summary>No home: OpenDialog(0x4f3f).</summary>
        OpenModelHouse,
        /// <summary>The type 1 box of <see cref="ConfirmGoHome"/>; its button 0 sends MyPC::SendRequestHome(0) (FUN_14193d9e0, :2283-2291).</summary>
        ConfirmGoHome,
    }

    public readonly record struct Answer(Step Step, int Notice = 0);

    /// <summary>The home entry's click (@0x14193b750).</summary>
    public static Answer GoHome(in Facts f)
    {
        if (!f.HasPlayer) return new(Step.Nothing);
        if (f.CraftHoldsLift) return new(Step.Notice, InvalidState);
        if (f.Dead || !f.StateAllowsReturn) return new(Step.Notice, InvalidState);
        bool shown = HomeOptionRows.HomeReturnShown(f.FieldIsHome, f.PlotMode == 1, f.OwnerIsSelf ? 0 : 1, 0, f.FieldHomeReturnable);
        if (!shown)
        {
            var own = OwnHomeStep(f);
            if (own != Step.Nothing) return new(own);
            return new(Step.Notice, f.FieldIsHome && f.PlotMode != 1 && f.OwnerIsSelf ? ForbiddenSamePlace : Forbidden);
        }
        if (!f.HasHomeInfo) return new(Step.Nothing);
        if (f.HasNoHome) return new(f.ModelHouseClosed ? Step.OpenModelHouse : Step.Nothing);
        if (f.PlotId == 0) return new(Step.Notice, WithoutIndoor);
        return new(Step.ConfirmGoHome);
    }

    /// <summary>FUN_14193e9c0 (:2463-2491): in the own home, by f330: 0 and 2 leave home through the home info dialog, 1 toggles the
    /// design mode and 3 the blueprint mode through the home menu; anything else (or the dialog not found) does nothing.</summary>
    public static Step OwnHomeStep(in Facts f)
    {
        bool own = f.FieldIsHome && f.OwnerIsSelf;
        if (!own) return Step.Nothing;
        if (f.PlotMode == 0 && f.HomeInfoUp) return Step.LeaveHome;
        if (f.PlotMode == 1 && f.HomeMenuUp) return Step.ToggleDesignMode;
        if (f.PlotMode == 3 && f.HomeMenuUp) return Step.ToggleBlueprintMode;
        if (f.PlotMode == 2 && f.HomeInfoUp) return Step.LeaveHome;
        return Step.Nothing;
    }

    /// <summary>What LeaveHome shows; every box is type 1 with button preset 1, its button 0 sends <see cref="Send"/>.</summary>
    public readonly record struct Leave(
        // The box's common string id, 0 for <see cref="Key"/>, or none when <see cref="Direct"/>.
        int TextId,
        // The box's common string key when it is asked by key.
        string Key,
        // The map whose name formats <see cref="ConfirmPlace"/>, 0 otherwise.
        int PlaceMap,
        // The RequestMoveField mode the answer sends: 3 (SendRequestMoveFieldMode3) or 1.
        byte Send,
        // No box: SendRequestMoveFieldMode3 right away.
        bool Direct,
        // FUN_141a024a0(0) on the save boxes.
        bool EnterOff);

    /// <summary>
    /// UISystemMenuDialog::LeaveHome (@0x141b13b30): no player, nothing (null). f330 2: box 0x877, mode 3. f330 1 and 3: with design
    /// changes (FUN_1410d5530) the save box by key, mode 3, else mode 3 right away. Otherwise with a place to go back to (MyPC m_n1640,
    /// set by ResponseCube 0x22, scenestategame.cpp:10395-10402) box 0x876 with that map's name, mode 3; else box 0x877, whose
    /// answer sends RequestMoveField u8 1.
    /// The global client (0x140e66b40) has no mode 1 question: f330 2 asks box 0x877 and no mode box 0x876, both formatted with the
    /// return map's name and answered with mode 3 (0x141b14510). The two design modes are the same on both.
    /// </summary>
    public static Leave? LeaveHome(bool global, bool hasPlayer, int plotMode, bool designChanged, int returnMap)
    {
        if (!hasPlayer) return null;
        if (plotMode == 2) return new Leave(ConfirmLastPlace, null, global ? returnMap : 0, 3, false, false);
        if (plotMode is 1 or 3)
        {
            if (!designChanged) return new Leave(0, null, 0, 3, true, false);
            return new Leave(0, plotMode == 1 ? "s_home_info_exit_messagebox_save" : "s_home_info_exit_blueprint_messagebox_save", 0, 3, false, true);
        }
        if (global || returnMap != 0) return new Leave(ConfirmPlace, null, returnMap, 3, false, false);
        return new Leave(ConfirmLastPlace, null, 0, 1, false, false);
    }

    /// <summary>
    /// UIHomeInfoDialog's own leave (@0x1412c7600), which the home info panel's leave button and the home entry in the own home run.
    /// The Korean client hands it to <see cref="LeaveHome"/>. The global client (0x140a07cf0) always asks and always sends mode 3:
    /// box 0x877 with f330 2, else box 0x876, both formatted with the name of the map ResponseCube 0x22 gave the dialog (+0x17c),
    /// button preset 1; its answer (0x1412c7aa0) sends SendRequestMoveFieldMode3 for button 0 when there is a local player. It asks
    /// nothing about design changes. The system menu's leave button runs <see cref="LeaveHome"/> on both.
    /// </summary>
    public static Leave? LeaveFromHomeInfo(bool global, bool hasPlayer, int plotMode, bool designChanged, int returnMap)
        => global ? new Leave(plotMode == 2 ? ConfirmLastPlace : ConfirmPlace, null, returnMap, 3, false, false)
            : LeaveHome(false, hasPlayer, plotMode, designChanged, returnMap);

    /// <summary>The text of a <see cref="Leave"/> box: a place name in the text's mark, empty for no map, as the string table gives for
    /// map 0. The global client formats both texts so; a text without a mark stays as it is.</summary>
    public static string BoxText(in Leave leave, System.Func<int, string> byId, System.Func<string, string> byKey, System.Func<int, string> mapName)
    {
        if (leave.Key != null) return byKey(leave.Key) ?? "";
        return Ms2.Quest.ClientFormat.Format(byId(leave.TextId) ?? "", leave.PlaceMap != 0 ? mapName(leave.PlaceMap) ?? "" : "");
    }

    /// <summary>
    /// ResponseCube 0x1a (scenestategame.cpp:10338-10354): the owner sent the visitors out. A type 0 box of common text 0xb10
    /// (FUN_140d73e40(0, 0xb10, MyPC, "userOutNotice")) whose button reads 0xb12, with FUN_141a02460(1), SetModaless(1) and
    /// FUN_141a024a0(0). Its answer is MyPC::OnMessage's "userOutNotice" branch (mypc.cpp:969-978): FUN_14151f200 closes it, and
    /// button 0 runs <paramref name="leave"/> (RequestMoveField u8 1). The caller shows it only with a local player.
    /// </summary>
    public static Hud.MessageBoxData KickOutBox(string text, System.Action leave)
    {
        var box = Hud.MessageBoxQueue.Create(0, text, null, Ms2.Net.Packets.ResponseCubeKickOut.Tag);
        box.SetButtonLabelIds(Ms2.Net.Packets.ResponseCubeKickOut.Button, 0, 0);
        box.NoInputBlock = true;
        box.Modaless = true;
        box.EnterAllowed = false;
        box.Callback = (result, _) =>
        {
            if (result == 0) leave?.Invoke();
            return true;
        };
        return box;
    }
}
