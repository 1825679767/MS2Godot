using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The talk's open-dialog actions on the HUD (UITalkManager::FUN_141b1eb90, uitalkcinematic.cpp:1121-1260). The session's
/// <see cref="TalkDialogQueue"/> runs the client's order: the action's own state first (the job, the enchant mode, the treasure
/// map argument), then OpenOrQueueDialog, which opens the dialog with the talk window loaded and lists it until the window's
/// load completes otherwise. This file is the HUD's end of it: which dialogs it has, what each action sets, and the open.
/// </summary>
public partial class HudScene
{
    /// <summary>The talk's open-dialog action: the beauty actions go to the talk window's own scene, every other one through the queue.</summary>
    void OnTalkDialogOpen(string dialog, string argument)
    {
        if (string.Equals(dialog, "StartGambleDialog", StringComparison.OrdinalIgnoreCase)) { StartGamble(); return; }   // uitalkcinematic.cpp:1146: sent, not queued
        if (string.Equals(dialog, "RouletteDialog", StringComparison.OrdinalIgnoreCase)) { StartRoulette(argument); return; }   // :1133: sent, not queued
        if (string.Equals(dialog, "CloseGambleDialog", StringComparison.OrdinalIgnoreCase)) { CloseGambleDialog(); return; }   // :1152
        if (beautyTalk != null && beautyTalk.Run(dialog, argument)) return;   // BeautyShopDialog / BeautyStyleDialog (uitalkcinematic.cpp:1186-1193): not queued
        if (string.Equals(dialog, "CloseMaidDialog", StringComparison.OrdinalIgnoreCase)) { CloseMaidDialog(); return; }   // CloseDialog(0x4e9d) (:1167)
        if (string.Equals(dialog, "CloseManufactureDialog", StringComparison.OrdinalIgnoreCase)) { CloseManufactureDialog(); return; }   // CloseDialog(0x4ec0) (:1182)
        if (string.Equals(dialog, "AttendGiftDialog", StringComparison.OrdinalIgnoreCase)) { OpenAttendGiftFromTalk(argument); return; }   // :1201: opened at once, not queued
        Ms2Godot.Net.LiveSession.Instance?.TalkDialogs.Dispatch(dialog, argument);
    }

    void BindTalkDialogs(Ms2Godot.Net.LiveSession live)
    {
        var queue = live.TalkDialogs;
        queue.Resolves = TalkDialogIsHere;
        queue.Prepare = PrepareTalkDialog;
        queue.Open = OpenTalkDialog;
        live.Roulette.DialogOpen = () => RouletteOpen;
        live.RouletteReceived -= OnRoulettePacket;
        live.RouletteReceived += OnRoulettePacket;
        live.TalkDialogOpen -= OnTalkDialogOpen;
        live.TalkDialogOpen += OnTalkDialogOpen;
        live.TalkOver -= CloseTalkDialogs;
        live.TalkOver += CloseTalkDialogs;
        live.CubeCraft.Entered -= CloseCubeModeDialogs;
        live.CubeCraft.Entered += CloseCubeModeDialogs;
    }

    /// <summary>The own pc enters the cube mode: CUIService::FUN_141adc190 (<see cref="DialogGates.CloseCubeModeDialogs"/>).</summary>
    void CloseCubeModeDialogs()
    {
        int n = DialogGates.CloseCubeModeDialogs(MovieDialog.Live);
        if (n > 0) GD.Print($"cube mode: closed {n} window(s)");
    }

    /// <summary>UITalkManager::ResetTalk's CUIService::FUN_141adc2c0 (uitalkcinematic.cpp:1530, uiservice.cpp:1545): every talk
    /// end closes the dialogs a talk opens (<see cref="DialogGates.CloseTalkDialogs"/>). LiveSession.TalkOver is raised by every
    /// way our talk ends: the player's Esc or end button, the server's NpcTalk 0, the npc gone or out of reach, the field left.</summary>
    void CloseTalkDialogs()
    {
        itemToChange = 0;
        int n = DialogGates.CloseTalkDialogs(MovieDialog.Live);
        if (n > 0) GD.Print($"talk over: closed {n} talk dialog(s)");
    }

    void UnbindTalkDialogs(Ms2Godot.Net.LiveSession live)
    {
        var queue = live.TalkDialogs;
        live.TalkDialogOpen -= OnTalkDialogOpen;
        live.TalkOver -= CloseTalkDialogs;
        live.CubeCraft.Entered -= CloseCubeModeDialogs;
        live.RouletteReceived -= OnRoulettePacket;
        live.Roulette.Unbind(this);     // the board reads "closed" until the next HUD binds its own hook
        if (roulette != null && rouletteMovie != null) roulette.CloseAtOnce();     // the binders and the spin sound go with the scene
        if (queue.Open?.Target != this) return;     // a later HUD has bound its own hooks already
        queue.Resolves = null;
        queue.Prepare = null;
        queue.Open = null;          // the queued dialogs stay listed for the next HUD's first talk load
    }

    /// <summary>Unk_GaGetUIByName: the dialogs this HUD has that a talk action opens.</summary>
    static bool TalkDialogIsHere(string dialog) =>
        string.Equals(dialog, JobChangeDialogController.TypeNameOf, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, GambleDialogController.Name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, RouletteDialogController.Name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, ItemEnchantDialogController.Bag, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, ItemTreasureMapDialogController.Name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, ItemRemakeOptionDialogController.Bag, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, MaidDialogTypeName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, ManufactureDialogTypeName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, UnlimitedEnchantDialogController.Name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, ItemEnchantTransformDialogController.Name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, ItemMergeOptionDialogController.Name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, "WeddingInvitationDialog", StringComparison.OrdinalIgnoreCase)
        || string.Equals(dialog, "WeddingHallReservationDialog", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What the action does to its dialog before OpenOrQueueDialog: JobChangeDialog sets the job (a job the job table has no row
    /// for ends the action, :1123-1127) on the dialog whether it is open, closing or closed; ItemEnchantDialog gives its mode by
    /// name, open or not (:1194-1198); ItemTreasureMapDialog gives the open one its argument (:1222).
    /// </summary>
    bool PrepareTalkDialog(string dialog, string argument)
    {
        if (string.Equals(dialog, JobChangeDialogController.TypeNameOf, StringComparison.OrdinalIgnoreCase))
        {
            if (!JobChangeDialogController.TryOpen(hudModel.Tables.Skills.Jobs, argument, out int job)) return false;
            if (jobChange != null) jobChange.Job = job;
        }
        else if (string.Equals(dialog, ItemEnchantDialogController.Bag, StringComparison.OrdinalIgnoreCase))
        {
            // GetItemEnchantDialog(0x4e92)->SetModeByName (:1196-1198): the dialog's mode is set whether it is open or not
            Ms2Godot.Net.LiveSession.Instance?.EnchantBook.SetModeByName(argument);
        }
        else if (string.Equals(dialog, ItemTreasureMapDialogController.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (TreasureMapOpen) treasureMap.SetFree(argument);
        }
        else if (string.Equals(dialog, MaidDialogTypeName, StringComparison.OrdinalIgnoreCase))
        {
            // OpenMaidDialog (:1156-1165): only for a talking npc that is a maid (vfunc_128); its object id and maid uid go to the
            // dialog (SetMaid), here kept for the open as well
            if (World.NpcTalk.Current?.TalkingNpc is not { MaidUid: not 0 } npc) return false;
            SetMaidDialogNpc(npc.ObjectId, npc.MaidUid);
        }
        else if (string.Equals(dialog, ManufactureDialogTypeName, StringComparison.OrdinalIgnoreCase))
        {
            // OpenManufactureDialog (:1171-1180): only for a talking maid npc; SetNpcAndManufactureId(object id, maid uid)
            if (World.NpcTalk.Current?.TalkingNpc is not { MaidUid: not 0 } npc) return false;
            SetManufactureNpc(npc.ObjectId, npc.MaidUid);
        }
        else if (string.Equals(dialog, "WeddingHallReservationDialog", StringComparison.OrdinalIgnoreCase))
        {
            if (!PrepareWeddingReservation(argument)) return false;   // no package for the talk npc: the action ends (:1229-1244)
        }
        return true;
    }

    /// <summary>
    /// CUIService::OpenDialog of a dialog a talk action named (FUN_141924680 -> UIDialog::vfunc_65): it opens only a dialog that
    /// is closed, so one that is open, or still closing (m_c0 1 until OnEndClose), is left as it is.
    /// </summary>
    void OpenTalkDialog(string dialog, string argument)
    {
        if (string.Equals(dialog, JobChangeDialogController.TypeNameOf, StringComparison.OrdinalIgnoreCase))
        {
            if (!JobChangeOpen && JobChangeDialogController.TryOpen(hudModel.Tables.Skills.Jobs, argument, out int job)) OpenJobChangeDialog(job);
        }
        else if (string.Equals(dialog, GambleDialogController.Name, StringComparison.OrdinalIgnoreCase)) OpenGambleDialog();
        else if (string.Equals(dialog, RouletteDialogController.Name, StringComparison.OrdinalIgnoreCase)) OpenRoulette();
        else if (string.Equals(dialog, ItemEnchantDialogController.Bag, StringComparison.OrdinalIgnoreCase)) OpenItemEnchant();
        else if (string.Equals(dialog, ItemTreasureMapDialogController.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (!TreasureMapOpen) OpenTreasureMapDialog(argument);
        }
        else if (string.Equals(dialog, ItemRemakeOptionDialogController.Bag, StringComparison.OrdinalIgnoreCase)) OpenItemRemake();
        else if (string.Equals(dialog, MaidDialogTypeName, StringComparison.OrdinalIgnoreCase))
        {
            if (!MaidDialogOpen) OpenMaidDialog();
        }
        else if (string.Equals(dialog, ManufactureDialogTypeName, StringComparison.OrdinalIgnoreCase))
        {
            if (!ManufactureDialogOpen) OpenManufactureDialog();
        }
        else if (string.Equals(dialog, UnlimitedEnchantDialogController.Name, StringComparison.OrdinalIgnoreCase)) OpenUnlimitedEnchant();
        else if (string.Equals(dialog, ItemEnchantTransformDialogController.Name, StringComparison.OrdinalIgnoreCase)) OpenEnchantTransform();
        // the npc talk's and the inventory's merge: OpenOrQueueDialog's last branch, CUIService::OpenDialog (uitalkcinematic.cpp:1250)
        else if (string.Equals(dialog, ItemMergeOptionDialogController.Name, StringComparison.OrdinalIgnoreCase)) { if (!ItemMergeOpen) ToggleItemMerge(); }
        else if (string.Equals(dialog, "WeddingInvitationDialog", StringComparison.OrdinalIgnoreCase)) OpenWeddingInvitation();   // OpenOrQueueDialog's last branch (uitalkcinematic.cpp:1250)
        else if (string.Equals(dialog, "WeddingHallReservationDialog", StringComparison.OrdinalIgnoreCase)) OpenWeddingReservation();
    }
}
