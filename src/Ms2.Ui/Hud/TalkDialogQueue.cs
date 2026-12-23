namespace Ms2.Ui.Hud;

/// <summary>How the client's talk action reaches its dialog (UITalkManager::FUN_141b1eb90, uitalkcinematic.cpp:1121-1260).</summary>
public enum TalkActionRoute
{
    /// <summary>OpenOrQueueDialog: opened at once with the talk window loaded, queued until its load completes otherwise.</summary>
    Queued,
    /// <summary>Opened by the action itself, not through the queue (AttendGiftDialog: FUN_141924680).</summary>
    Direct,
    /// <summary>A packet send, no dialog.</summary>
    Sent,
    /// <summary>CUIService::CloseDialog.</summary>
    Closed,
    /// <summary>The talk window's own "openDialog" scene message (OpenBeautyShopDialog, OpenBeautyStyleDialog).</summary>
    SubScene,
}

/// <summary>One action name of the client's dispatch table and where it lands here.</summary>
/// <param name="Name">The action name, compared without case (CString::CompareNoCase).</param>
/// <param name="Route">How the client reaches the dialog.</param>
/// <param name="Dialog">The dialog name OpenOrQueueDialog is given (Queued) or the class closed (Closed).</param>
/// <param name="Cite">The client's branch.</param>
/// <param name="Ported">True when this port runs the action; false is named and left out.</param>
public sealed record TalkAction(string Name, TalkActionRoute Route, string Dialog, string Cite, bool Ported);

/// <summary>
/// UITalkManager's queue of dialogs the talk actions open (m_openedDialogs, +0xb8). OpenOrQueueDialog (@0x141b21ae0,
/// uitalkcinematic.cpp:1931) finds the dialog by name (none: nothing), then opens it through CUIService::OpenDialog when the talk
/// window (0x4e40) exists and is loaded (m_nLoaded) and adds it to the list otherwise. OpenPendingDialogs (@0x141b21a30, :1920)
/// opens every listed dialog in the order added and empties the list; the talk window's OnLoadComplete calls it
/// (:276-279, after m_nLoaded is set and the first page shown). A dialog named twice is listed twice and opened twice, and
/// nothing else empties the list: the manager is a singleton, so a talk that ends or a field that changes leaves it as it is.
/// </summary>
public sealed class TalkDialogQueue
{
    /// <summary>
    /// Every action the client's dispatch table (FUN_141b1eb90) knows, in its order, with the way it reaches the dialog and
    /// whether this port runs it. A name the table does not list takes the last branch (OpenOrQueueDialog of the name itself).
    /// </summary>
    public static readonly IReadOnlyList<TalkAction> Actions = new[]
    {
        new TalkAction("JobChangeDialog", TalkActionRoute.Queued, "JobChangeDialog", "uitalkcinematic.cpp:1123 (the job set first, no job row: nothing)", true),
        new TalkAction("RouletteDialog", TalkActionRoute.Sent, "", "uitalkcinematic.cpp:1133 (BonusGame 0, not queued; the client's other opener, uirewardnotify.cpp:1082, queues it)", true),
        new TalkAction("OpenGambleDialog", TalkActionRoute.Queued, "GambleDialog", "uitalkcinematic.cpp:1142", true),
        new TalkAction("StartGambleDialog", TalkActionRoute.Sent, "", "uitalkcinematic.cpp:1146", true),
        new TalkAction("CloseGambleDialog", TalkActionRoute.Closed, "GambleDialog", "uitalkcinematic.cpp:1152 (0x4e98)", true),
        new TalkAction("OpenMaidDialog", TalkActionRoute.Queued, "MaidDialog", "uitalkcinematic.cpp:1156 (a maid npc only; SetMaid after)", true),
        new TalkAction("CloseMaidDialog", TalkActionRoute.Closed, "MaidDialog", "uitalkcinematic.cpp:1167 (0x4e9d)", true),
        new TalkAction("OpenManufactureDialog", TalkActionRoute.Queued, "ManufactureDialog", "uitalkcinematic.cpp:1171 (a maid npc only; SetNpcAndManufactureId after)", true),
        new TalkAction("CloseManufactureDialog", TalkActionRoute.Closed, "ManufactureDialog", "uitalkcinematic.cpp:1182 (0x4ec0)", true),
        new TalkAction("BeautyShopDialog", TalkActionRoute.SubScene, "", "uitalkcinematic.cpp:1186 (OpenBeautyShopDialog; BeautyTalkCommand)", true),
        new TalkAction("BeautyStyleDialog", TalkActionRoute.SubScene, "", "uitalkcinematic.cpp:1190 (OpenBeautyStyleDialog; BeautyTalkCommand)", true),
        new TalkAction("ItemEnchantDialog", TalkActionRoute.Queued, "ItemEnchantDialog", "uitalkcinematic.cpp:1194 (the mode set first)", true),
        new TalkAction("AttendGiftDialog", TalkActionRoute.Direct, "", "uitalkcinematic.cpp:1201 (FUN_141924680, no queue; AttendGiftState.OpenFromTalk)", true),
        new TalkAction("ItemTreasureMapDialog", TalkActionRoute.Queued, "ItemTreasureMapDialog", "uitalkcinematic.cpp:1222 (the map argument first)", true),
        new TalkAction("WeddingHallReservationDialog", TalkActionRoute.Queued, "WeddingHallReservationDialog", "uitalkcinematic.cpp:1229 (a planner's package only)", true),
    };

    /// <summary>The last branch of the table (:1250): a name the table does not list is opened or queued as it is.</summary>
    public static bool IsListed(string action) => Actions.Any(a => string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase));

    static TalkAction Find(string action) => Actions.FirstOrDefault(a => string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase));

    readonly List<string> queued = new();                                           // m_openedDialogs
    readonly Dictionary<string, string> arguments = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>FindTalkCinematic(0x4e40) exists and GetLoaded (m_nLoaded): the talk window finished loading.</summary>
    public Func<bool> TalkLoaded;

    /// <summary>Unk_GaGetUIByName: the dialog is one this port has (a name it has not leaves OpenOrQueueDialog at once).</summary>
    public Func<string, bool> Resolves;

    /// <summary>
    /// What the action does to the dialog before it is opened (the job, the enchant mode, the treasure map argument); false is
    /// the client's early return (a job without a row). Not set: nothing to do.
    /// </summary>
    public Func<string, string, bool> Prepare;

    /// <summary>CUIService::OpenDialog of the dialog, with the argument the action gave it; null while no HUD is there to open it.</summary>
    public Action<string, string> Open;

    /// <summary>The dialogs waiting for the talk window, in the order added (GetOpenedDialogs).</summary>
    public IReadOnlyList<string> Pending => queued;

    /// <summary>
    /// FUN_141b1eb90 for the actions this port runs through the queue: false for any other (the HUD's own handlers take
    /// those). The queued ones run <see cref="Prepare"/> and then <see cref="OpenOrQueue"/>, as the client does.
    /// </summary>
    public bool Dispatch(string action, string argument)
    {
        var entry = Find(action);
        if (entry != null && (entry.Route != TalkActionRoute.Queued || !entry.Ported)) return false;
        string dialog = entry?.Dialog ?? action;
        if (Prepare != null && !Prepare(dialog, argument ?? "")) return true;
        OpenOrQueue(dialog, argument ?? "");
        return true;
    }

    /// <summary>OpenOrQueueDialog (@0x141b21ae0).</summary>
    public void OpenOrQueue(string dialog, string argument)
    {
        if (Resolves != null && !Resolves(dialog)) return;
        arguments[dialog] = argument ?? "";
        if (TalkLoaded?.Invoke() == true) Open?.Invoke(dialog, arguments[dialog]);
        else queued.Add(dialog);
    }

    /// <summary>
    /// OpenPendingDialogs (@0x141b21a30): each listed dialog is opened in the order added, then the list is emptied. Without a
    /// HUD to open them (<see cref="Open"/> not set) they stay listed.
    /// </summary>
    public void OpenPending()
    {
        if (queued.Count == 0 || Open == null) return;
        for (int i = 0; i < queued.Count; i++) Open(queued[i], arguments.GetValueOrDefault(queued[i], ""));
        queued.Clear();
    }
}
