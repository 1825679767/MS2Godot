#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's home info steps (MS2_LIVE_COMBAT_STEP), each through the dialog's own callbacks: homeinfo opens UIHomeInfoDialog
/// and shows its state; homeedit:&lt;name&gt;:&lt;notice&gt; confirms the edit dialog (RequestCube 0x15 / 0x1d, the texts change on the
/// replies); homeeditbad:&lt;name&gt; a name the check refuses (nothing sent, nothing changed); homebudget:&lt;meso&gt;:&lt;merat&gt; answers
/// the balance box (0x38 within the wallet, else nothing); homehelper:add|remove:&lt;name&gt; (0x39 / the dialog's OnRemoveUser 0x3a);
/// homebank and homedoctor the cooltime buttons (a second press under the cooltime sends nothing); homevisit:&lt;account id&gt; another
/// home; homevote the vote button and its box; homeidle:&lt;frames&gt; the main thread's bytes per frame with the dialog shut and open;
/// homeclose shuts the dialogs; homepass:&lt;password&gt; confirms the password dialog a password cube's use opened (RequestCube 0x18);
/// homeoptpass:&lt;password&gt; sets the password through the home option dialog's apply (open type 1);
/// homepwvisit:&lt;account id&gt;:&lt;password&gt; visits a home that asks for the password and answers the box; homemaid the maid dialog
/// the maid's talk opened; homeresizeleave the blueprint designer move (plot mode 3 opens the size panel) and the return, whose
/// field unload closes the panel; homefurndestroy destroys the first furnishing storage stack (FurnishingStorage 6); homepoint the housing
/// point window the entry opens; homeconfig:&lt;cube item&gt; a notice or portal cube placed, configured through its dialog and removed;
/// homecamera the UGC camera's shutter and saved snapshot; homemark a sale sign mark's click and the plot window it opens;
/// homebuy a sale mark (no trophy), the plot window's contract and the terms box agreed (RequestCube 2), the bought plot on the
/// own home; homesell the own plot's window from the game menu, its forfeit window and the name confirm (RequestCube 6).
/// </summary>
public partial class LiveSession
{
    /// <summary>Every packet <see cref="Send"/> takes, for the live run's counts; null outside them.</summary>
    internal Action<IOutPacket> SendTap;

    internal async Task<bool> HomeInfoStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("home")) return false;
        var sent = new List<IOutPacket>();
        // the movement syncs go out every few frames whatever the dialog does; the counts leave them out
        void Tap(IOutPacket p) { if (p is UserSyncOut) return; sent.Add(p); GD.Print($"live: home sends {p}"); }
        int Count<T>() => sent.Count(p => p is T);
        SendTap += Tap;
        try
        {
            switch (step.Split(':')[0])
            {
                case "homeinfo":
                    await until(() => hud.HomeInfoIsOpen, 60 * 4);
                    if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
                    await until(() => hud.HomeInfoIsOpen, 60 * 8);
                    await frames(120);
                    GD.Print($"live: home info: {hud.HomeInfoState}");
                    shot("home_info.png");
                    check("home info: the dialog is open in the home field", hud.HomeInfoIsOpen);
                    return true;
                case "homeedit":
                {
                    var a = step.Split(':', 3);
                    string name = a[1], notice = a.Length > 2 ? a[2] : "";
                    if (!await OpenEdit(hud, frames, until, check)) return true;
                    shot("home_edit.png");
                    check("home edit: confirmed", hud.HomeInfoEditConfirmScripted(name, notice));
                    await until(() => CubeMap?.Name == name && CubeMap?.Message == notice, 60 * 8);
                    await frames(60);
                    GD.Print($"live: home edit: sent name {Count<HomeNameRequest>()} notice {Count<HomeMessageRequest>()}; {hud.HomeInfoState}");
                    check("home edit: RequestCube 0x15 and 0x1d sent once each", Count<HomeNameRequest>() == 1 && Count<HomeMessageRequest>() == 1);
                    check("home edit: the name and notice shown are the server's replies", CubeMap?.Name == name && CubeMap?.Message == notice);
                    check("home edit: the edit dialog closed", !hud.HomeInfoEditIsOpen);
                    shot("home_edit_done.png");
                    return true;
                }
                case "homeeditbad":
                {
                    string name = step[12..];
                    string before = CubeMap?.Name, notice = CubeMap?.Message;
                    if (!await OpenEdit(hud, frames, until, check)) return true;
                    hud.HomeInfoEditConfirmScripted(name, notice + "x");
                    await frames(120);
                    GD.Print($"live: home edit refused: box {hud.MessageBoxNow}; sent {sent.Count}; {hud.HomeInfoState}");
                    shot("home_edit_refused.png");
                    check("home edit refused: nothing sent", sent.Count == 0);
                    check("home edit refused: name and notice unchanged", CubeMap?.Name == before && CubeMap?.Message == notice);
                    check("home edit refused: the edit dialog stays open", hud.HomeInfoEditIsOpen);
                    hud.MessageBoxClickScripted(0, null);
                    await frames(30);
                    if (hud.HomeInfoEditIsOpen) hud.HomeInfoCloseScripted();
                    await frames(30);
                    if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
                    await frames(60);
                    return true;
                }
                case "homebudget":
                {
                    var a = step.Split(':');
                    string answer = $"{a[1]}:{a[2]}";
                    long meso = long.Parse(a[1]), merat = long.Parse(a[2]);
                    var wallet = hud.HomeInfoWallet;
                    long bm = CubeMap?.BalanceMeso ?? 0, bt = CubeMap?.BalanceMerat ?? 0;
                    bool within = meso <= wallet.Meso && merat <= wallet.Merat;
                    if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
                    await frames(30);
                    check("home budget: the balance box opened", hud.HomeInfoCallScripted("OnBalance"));
                    await frames(60);
                    GD.Print($"live: home budget box: {hud.MessageBoxNow}");
                    shot("home_budget_box.png");
                    hud.MessageBoxClickScripted(0, answer);
                    if (within) await until(() => CubeMap?.BalanceMeso != bm || CubeMap?.BalanceMerat != bt, 60 * 6);
                    await frames(90);
                    var after = hud.HomeInfoWallet;
                    GD.Print($"live: home budget {answer} (wallet {wallet.Meso}/{wallet.Merat} -> {after.Meso}/{after.Merat}, balance {bm}/{bt} -> " +
                             $"{CubeMap?.BalanceMeso}/{CubeMap?.BalanceMerat}): sent {Count<HomeBudgetRequest>()}; box {hud.MessageBoxNow}");
                    shot("home_budget.png");
                    if (within) check("home budget: RequestCube 0x38 sent once", Count<HomeBudgetRequest>() == 1);
                    else
                    {
                        check("home budget over the wallet: nothing sent", sent.Count == 0);
                        check("home budget over the wallet: balance and wallet unchanged",
                            CubeMap?.BalanceMeso == bm && CubeMap?.BalanceMerat == bt && after == wallet);
                    }
                    return true;
                }
                case "homehelper":
                {
                    var a = step.Split(':', 3);
                    int before = CubeMap?.Helpers.Count ?? 0;
                    if (a[1] == "add") Send(new FurnishingRightsRequest(a[2]));          // the popup menu's helper add (PopupMenuController)
                    else check("home helper remove: the dialog took OnRemoveUser", hud.HomeInfoCallScripted("OnRemoveUser", a[2]));
                    await until(() => (CubeMap?.Helpers.Count ?? 0) != before, 60 * 6);
                    await frames(60);
                    GD.Print($"live: home helper {a[1]} {a[2]}: helpers {before} -> {CubeMap?.Helpers.Count}; {hud.HomeInfoState}");
                    shot($"home_helper_{a[1]}.png");
                    check($"home helper {a[1]}: the list changed on the reply", (CubeMap?.Helpers.Count ?? 0) != before);
                    return true;
                }
                case "homebank":
                {
                    if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
                    await frames(30);
                    long meso = Me.Meso;
                    GD.Print($"live: home bank before: {hud.HomeInfoState}");
                    hud.HomeInfoCallScripted("OnBank");
                    await until(() => hud.StoreIsOpen, 60 * 8);
                    await frames(90);
                    GD.Print($"live: home bank: sent {Count<HomeBankRequest>()}, store open {hud.StoreIsOpen}, meso {meso} -> {Me.Meso}; {hud.HomeInfoState}");
                    shot("home_bank.png");
                    check("home bank: RequestHomeBank sent once and the server's answer opened the bank", Count<HomeBankRequest>() == 1 && hud.StoreIsOpen);
                    check("home bank: no meso taken", Me.Meso == meso);
                    hud.StoreCloseScripted();
                    await frames(120);                                                    // the store's own close packets go first
                    sent.Clear();
                    hud.HomeInfoCallScripted("OnBank");
                    await frames(60 * 2);
                    GD.Print($"live: home bank again under the cooltime: sent {sent.Count} ({string.Join(", ", sent.Select(p => p.GetType().Name))}), calling {HomeCalling}, store {hud.StoreIsOpen}");
                    check("home bank under the cooltime: no bank call, no store open", Count<HomeBankRequest>() == 0 && Count<StorageLoadRequest>() == 0 && !HomeCalling && !hud.StoreIsOpen);
                    return true;
                }
                case "homedoctor":
                {
                    if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
                    await frames(30);
                    long meso = Me.Meso, lastDoctor = HomeCooldowns.LastDoctor;
                    int penalty = Me.RevivalConfirmCount;
                    GD.Print($"live: home doctor before: penalty {penalty}, meso {meso}; {hud.HomeInfoState}");
                    hud.HomeInfoCallScripted("OnDoctor");
                    var tfc = player?.GetTree().GetFirstNodeInGroup(Ms2Godot.World.FieldContents.Group) as Ms2Godot.World.FieldContents;
                    await until(() => tfc?.Talk?.Open == true, 60 * 8);
                    await frames(90);
                    shot("home_doctor_talk.png");
                    GD.Print($"live: home doctor talk open {tfc?.Talk?.Open}");
                    for (int i = 0; i < 6 && Count<HomeDoctorRequest>() == 0 && tfc?.Talk?.Open == true; i++) { tfc.Talk.ActionKey(); await frames(45); }
                    await until(() => HomeCooldowns.LastDoctor != lastDoctor, 60 * 6);
                    await frames(90);
                    GD.Print($"live: home doctor: sent {Count<HomeDoctorRequest>()}, meso {meso} -> {Me.Meso} ({Me.Meso - meso}), penalty {penalty} -> " +
                             $"{Me.RevivalConfirmCount}, last call {lastDoctor} -> {HomeCooldowns.LastDoctor}; {hud.HomeInfoState}");
                    shot("home_doctor.png");
                    check("home doctor: RequestHomeDoctor sent once", Count<HomeDoctorRequest>() == 1);
                    check("home doctor: the cooltime is the server's answer", HomeCooldowns.LastDoctor != lastDoctor);
                    if (tfc?.Talk?.Open == true) { tfc.Talk.ActionKey(); await frames(60); }
                    sent.Clear();
                    long m2 = Me.Meso;
                    hud.HomeInfoCallScripted("OnDoctor");
                    await frames(60 * 3);
                    GD.Print($"live: home doctor again under the cooltime: sent {sent.Count}, calling {HomeCalling}, talk {tfc?.Talk?.Open}, meso {m2} -> {Me.Meso}");
                    check("home doctor under the cooltime: nothing sent, nothing taken", sent.Count == 0 && !HomeCalling && Me.Meso == m2);
                    return true;
                }
                case "homevisit":
                {
                    long account = long.Parse(step[10..]);
                    int entered = 0; void Entered(int map, long ms) => entered++;
                    FieldEntered += Entered;
                    hud.HomeInfoCloseScripted();
                    Send(new RequestMoveFieldHome(0, 0, 0, account));
                    await until(() => entered > 0, 60 * 30);
                    FieldEntered -= Entered;
                    await until(() => hud.HomeInfoIsOpen, 60 * 6);
                    var popups = new HashSet<string>();   // the notice popups drawn since the entry
                    for (int i = 0; i < 60; i++)
                    {
                        if (GetTree().Root.FindChild("CubeNotices", true, false) is World.CubeNoticeLayer layer) popups.UnionWith(layer.ShownScripted());
                        await frames(5);
                    }
                    GD.Print($"live: home visit {account}: notice popups [{string.Join(" | ", popups)}]");
                    GD.Print($"live: home visit {account}: entered {entered} map {FieldId}; {hud.HomeInfoState}");
                    shot("home_visit.png");
                    check($"home visit: entered the home of {account}", entered > 0 && CubeMap?.Owner == account);
                    return true;
                }
                case "homevote":
                {
                    if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
                    await frames(30);
                    int score = CubeMap?.CurrentArchitectScore ?? 0;
                    hud.HomeInfoCallScripted("OnRecommend");
                    await frames(60);
                    GD.Print($"live: home vote box: {hud.MessageBoxNow}");
                    shot("home_vote_box.png");
                    bool box = hud.MessageBoxClickScripted(0, null, Ms2.Ui.Hud.MessageBoxController.ConfirmCommendTag);
                    await until(() => (CubeMap?.CurrentArchitectScore ?? 0) != score, 60 * 6);
                    await frames(90);
                    GD.Print($"live: home vote: box {box}, sent {Count<HomeVoteRequest>()}, score {score} -> {CubeMap?.CurrentArchitectScore}; {hud.HomeInfoState}");
                    shot("home_vote.png");
                    check("home vote: RequestCube 0x19 sent from the box's first button", box && Count<HomeVoteRequest>() == 1);
                    check("home vote: the score changed on the reply", (CubeMap?.CurrentArchitectScore ?? 0) != score);
                    sent.Clear();
                    hud.HomeInfoCallScripted("OnRecommend");
                    await frames(60);
                    GD.Print($"live: home vote again: box {hud.MessageBoxNow}, sent {sent.Count}");
                    check("home vote again the same day: nothing sent", sent.Count == 0);
                    hud.MessageBoxClickScripted(0, null);
                    return true;
                }
                case "homeidle":
                {
                    int n = int.Parse(step[9..]);
                    hud.HomeInfoCloseScripted();
                    await frames(120);
                    long b0 = System.GC.GetAllocatedBytesForCurrentThread();
                    await frames(n);
                    long shut = System.GC.GetAllocatedBytesForCurrentThread() - b0;
                    hud.HomeInfoOpenScripted();
                    await frames(240);
                    long b1 = System.GC.GetAllocatedBytesForCurrentThread();
                    await frames(n);
                    long open = System.GC.GetAllocatedBytesForCurrentThread() - b1;
                    GD.Print($"live: home idle over {n} frames: shut {shut / n} B/frame, open {open / n} B/frame, open - shut {(open - shut) / n} B/frame");
                    return true;
                }
                case "homeselfkill":         // the GM kill of the own character, for a death penalty before the doctor
                {
                    GD.Print($"live: home self kill: {(hud.SubmitChatLine($"/kill player {Me.User?.Name}") ? "sent" : "no chat window")}");
                    await until(() => Me.Dead, 60 * 15);
                    await frames(180);
                    GD.Print($"live: home self kill: dead {Me.Dead}, penalty count {Me.RevivalConfirmCount}, meso {Me.Meso}");
                    check("home self kill: the own character is dead", Me.Dead);
                    return true;
                }
                case "homeclose":
                    hud.HomeInfoCloseScripted();
                    await frames(60);
                    return true;
                case "homepass":             // homepass:<password>: the password dialog a password cube's use opened, confirmed with the text
                {
                    string pwd = step[9..];
                    await until(() => hud.HomePasswordIsOpen, 60 * 6);
                    await frames(90);
                    shot("home_password_open.png");
                    check("home password: the dialog opened from the cube's use", hud.HomePasswordIsOpen);
                    if (!hud.HomePasswordIsOpen) return true;
                    hud.HomePasswordCallScripted("OnConfirm", pwd, false);
                    await frames(120);
                    GD.Print($"live: home password '{pwd}': requests {Count<HomePasswordRequest>()}, box {hud.MessageBoxNow}");
                    shot("home_password_set.png");
                    check($"home password: the set went out ({Count<HomePasswordRequest>()})", Count<HomePasswordRequest>() == (pwd.Trim().Length == 6 ? 1 : 0));
                    hud.HomePasswordCloseScripted();
                    await frames(60);
                    return true;
                }
                case "homeoptpass":          // homeoptpass:<password>: the home option dialog's apply with open type 1 (password) and the text
                {
                    string pwd = step[12..];
                    hud.HomeOptionOpenScripted();
                    await until(() => hud.HomeOptionIsOpen, 60 * 6);
                    await frames(120);
                    shot("home_option_open.png");
                    check("home option: the dialog is open in the own home", hud.HomeOptionIsOpen);
                    int before = Count<HouseSettingRequest>();
                    bool applied = hud.HomeOptionApplyScripted(1, pwd);
                    await frames(120);
                    int houseSent = Count<HouseSettingRequest>() - before;
                    GD.Print($"live: home password '{pwd}' by the home option: applied {applied}, house settings {houseSent}, box {hud.MessageBoxNow}");
                    shot("home_option_password.png");
                    check($"home option: the password went out as a house setting ({houseSent})", applied && houseSent == 1);
                    hud.HomeOptionCloseScripted();
                    await frames(60);
                    return true;
                }
                case "homepwvisit":          // homepwvisit:<account id>:<password>: a visit the home answers with the password box, the box answered
                {
                    var a = step.Split(':', 3);
                    long account = long.Parse(a[1]);
                    int entered = 0; void Entered(int map, long ms) => entered++;
                    FieldEntered += Entered;
                    hud.HomeInfoCloseScripted();
                    PortalAction.PendingMove = null;
                    Send(new RequestMoveFieldHome(0, 0, 0, account));
                    await until(() => PortalAction.PendingMove != null, 60 * 15);
                    await frames(90);
                    bool asked = PortalAction.PendingMove != null;
                    GD.Print($"live: home password visit {account}: asked {asked}, box {hud.MessageBoxNow}");
                    shot("home_password_box.png");
                    check("home password visit: the home asked for the password (EnterUgcMap 3)", asked);
                    if (asked) hud.MessageBoxClickScripted(0, "," + a[2]);
                    await until(() => entered > 0, 60 * 30);
                    FieldEntered -= Entered;
                    await frames(180);
                    GD.Print($"live: home password visit {account}: sends {Count<RequestMoveFieldHome>()}, entered {entered} map {FieldId} owner {CubeMap?.Owner}");
                    shot("home_password_visit.png");
                    check($"home password visit: entered the home of {account} with the password", entered > 0 && CubeMap?.Owner == account);
                    return true;
                }
                case "homeresizeleave":      // the blueprint designer (move mode 5) opens the size panel; the return's field unload closes it
                {
                    int entered = 0; void Entered(int map, long ms) => entered++;
                    FieldEntered += Entered;
                    try
                    {
                        hud.HomeInfoCloseScripted();
                        bool asked = SendRequestMoveFieldMode(5);
                        await until(() => entered > 0, 60 * 30);
                        await until(() => hud.HomeResizeIsOpen, 60 * 8);
                        await frames(120);
                        GD.Print($"live: home resize: designer move sent {asked}, entered {entered} map {FieldId} plot mode {CubeMap?.PlotMode} open {hud.HomeResizeIsOpen}");
                        shot("home_resize_designer.png");
                        check("home resize: the blueprint designer opened the size panel", entered > 0 && CubeMap?.PlotMode == 3 && hud.HomeResizeIsOpen);
                        entered = 0;
                        int moves = hud.FieldMoves;
                        asked = SendRequestMoveFieldMode(3);
                        await until(() => hud.FieldMoves > moves, 60 * 30);
                        bool closedAtUnload = !hud.HomeResizeIsOpen;
                        await until(() => entered > 0, 60 * 30);
                        await frames(180);
                        GD.Print($"live: home resize: return sent {asked}, closed at the unload {closedAtUnload}, entered {entered} map {FieldId} plot mode {CubeMap?.PlotMode} open {hud.HomeResizeIsOpen}");
                        shot("home_resize_return.png");
                        check("home resize: the field change closed the size panel", hud.FieldMoves > moves && closedAtUnload && !hud.HomeResizeIsOpen);
                    }
                    finally { FieldEntered -= Entered; }
                    return true;
                }
                case "homefurndestroy":      // the first furnishing storage stack destroyed (FurnishingStorage 6); the reply's mode 4 drops it
                {
                    if (StoredFurnishing.Count == 0) { check("furnishing destroy: a stored stack to destroy", false); return true; }
                    var (uid, id) = StoredFurnishing.First();
                    int before = StoredFurnishing.Count;
                    check("furnishing destroy: sent", SendFurnishingDestroy(uid));
                    await until(() => !StoredFurnishing.ContainsKey(uid), 60 * 6);
                    await frames(30);
                    GD.Print($"live: furnishing destroy item {id} uid {uid}: stacks {before} -> {StoredFurnishing.Count}; sent {Count<FurnishingDestroyRequest>()}");
                    check("furnishing destroy: FurnishingStorage 6 sent once", Count<FurnishingDestroyRequest>() == 1);
                    check("furnishing destroy: the stack left the storage on the reply", !StoredFurnishing.ContainsKey(uid));
                    return true;
                }
                case "homepoint":            // the housing point window the own home's entry opens
                    await until(() => hud.HousingPointIsOpen, 60 * 10);
                    await frames(120);
                    GD.Print($"live: housing point open {hud.HousingPointIsOpen}");
                    shot("home_point.png");
                    check("housing point: the window opened on the own home's entry", hud.HousingPointIsOpen);
                    return true;
                case "homeconfig":           // homeconfig:<cube item>[:keep]: placed on a free cell, its home action (0xd), the notice or portal dialog the reply opens, its apply, the cube removed (keep leaves it, drop takes the kept one away)
                {
                    int item = int.Parse(step.Split(':')[1]);
                    if (!await EnterBuildModeWithItem(step, item, hud, frames, until, check)) return true;
                    var cells = FieldCubeCells();
                    var guide = CubeCraft.Guide;
                    if (cells == null || guide == null || OwnPlayer == null)
                    {
                        check($"home config {item}: the build mode, a cube map and a guide", false);
                        SendCraftModeOff();
                        await until(() => !CubeCraft.InCubeMode, 60 * 5);
                        return true;
                    }
                    var g = OwnPlayer.GlobalPosition;
                    var f = -OwnPlayer.GlobalTransform.Basis.Z;
                    var (cx, cy, cz) = Ms2.Ui.CubeCell.Of(new System.Numerics.Vector3(g.X, -g.Z, g.Y) + new System.Numerics.Vector3(f.X, -f.Z, 0) * Ms2.Ui.CubeCell.Size * 2 + new System.Numerics.Vector3(0, 0, 10));
                    bool drop = step.EndsWith(":drop", StringComparison.Ordinal);   // takes away the cube an earlier step kept
                    int ItemAt(int x, int y) => cells.TryCubeItemAtKey(Ms2.Ui.CubeCell.Key(x, y, cz), out var c) && c != null ? c.ItemId : 0;
                    var near = Enumerable.Range(-3, 7).SelectMany(dx => Enumerable.Range(-3, 7).Select(dy => (X: cx + dx, Y: cy + dy)))
                        .Where(c => c.X <= 0 && c.Y <= 0 && c.X > -cells.Area && c.Y > -cells.Area).OrderBy(c => Math.Abs(c.X - cx) + Math.Abs(c.Y - cy));
                    // the nearest cell of the level: with the kept cube for drop, else a free one inside the home's area (a cube on another one is over the height limit)
                    foreach (var c in near)
                        if (drop ? ItemAt(c.X, c.Y) == item : !cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(c.X, c.Y, cz))) { (cx, cy) = c; break; }
                    if (drop && ItemAt(cx, cy) != item) { check($"home config {item}: the kept cube is near", false); return true; }
                    int key = Ms2.Ui.CubeCell.Key(cx, cy, cz);
                    guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
                    await frames(10);
                    if (drop) goto remove;
                    if (!await ConfirmBuildItemBeforePlace(step, "place", item, hud, until, check)) return true;
                    int Held() => cells.TryCubeItemAtKey(key, out var it) && it != null ? it.ItemId : 0;
                    // at=<file>: placed when the run script makes the file (another client is loading this home then)
                    if (StepFile(step, "at=") is { } at) await until(() => System.IO.File.Exists(at), 60 * 300);
                    var placed = ConfirmPlacement();
                    await until(() => Held() == item, 60 * 5);
                    await frames(30);
                    check($"home config {item}: placed at 0x{key:x} ({placed})", Held() == item);
                    var stop = CubeHomeAction();
                    await until(() => hud.CubeNoticeIsOpen || hud.UgcPortalIsOpen, 60 * 6);
                    await frames(90);
                    bool notice = hud.CubeNoticeIsOpen, portal = hud.UgcPortalIsOpen;
                    GD.Print($"live: home config {item}: home action {stop}, sent {Count<HomeActionCubeRequest>()}, notice {notice} portal {portal}");
                    shot($"home_config_{item}.png");
                    check($"home config {item}: HomeAction 0xd opened the notice or portal dialog", Count<HomeActionCubeRequest>() == 1 && (notice || portal));
                    if (notice) check($"home config {item}: the notice apply", hud.CubeNoticeApplyScripted("Welcome home"));
                    if (portal) check($"home config {item}: the portal apply", hud.UgcPortalApplyScripted("Garden"));
                    await frames(60);
                    GD.Print($"live: home config {item}: notice sets {Count<HomeActionCubeNoticeSet>()} portal sets {Count<HomeActionPortalSet>()} open {hud.CubeNoticeIsOpen}/{hud.UgcPortalIsOpen}");
                    if (notice) check($"home config {item}: HomeAction 0xc / 1 sent and the dialog closed", Count<HomeActionCubeNoticeSet>() == 1 && !hud.CubeNoticeIsOpen);
                    if (portal) check($"home config {item}: HomeAction 6 / 0 sent and the dialog closed", Count<HomeActionPortalSet>() == 1 && !hud.UgcPortalIsOpen);
                    hud.HomeConfigCloseScripted();
                    // burst=<file>: from the file on, the same notice with a rising number for 6 s, so that some reach a client between its load and its own player
                    if (notice && StepFile(step, "burst=") is { } burst)
                    {
                        await until(() => System.IO.File.Exists(burst), 60 * 300);
                        ulong end = Time.GetTicksMsec() + 6000;
                        int sets = 0;
                        while (Time.GetTicksMsec() < end)
                        {
                            Send(new HomeActionCubeNoticeSet(key, $"Welcome home {++sets}", Ui.HudScene.CubeNoticeScriptedDistance));
                            await frames(3);
                        }
                        GD.Print($"live: home config {item}: notice burst {sets}");
                    }
                    if (step.EndsWith(":keep", StringComparison.Ordinal))      // left in place for a later entry
                    {
                        SendCraftModeOff();
                        await until(() => !CubeCraft.InCubeMode, 60 * 10);
                        await frames(30);
                        return true;
                    }
                remove:
                    var rm = CubeRemoveKey();
                    await frames(30);
                    if (rm == Ms2.Ui.CubeCraftState.EditStop.Confirm) Ms2.Ui.Hud.MessageBoxQueue.Clear(0);
                    await until(() => !cells.HasCubeAtKey(key), 60 * 5);
                    if (cells.HasCubeAtKey(key) && rm == Ms2.Ui.CubeCraftState.EditStop.Confirm) { CubeRemove(); await until(() => !cells.HasCubeAtKey(key), 60 * 5); }
                    check($"home config {item}: removed ({rm})", !cells.HasCubeAtKey(key));
                    SendCraftModeOff();
                    await until(() => !CubeCraft.InCubeMode, 60 * 10);
                    await frames(30);
                    return true;
                }
                case "homecamera":           // the UGC camera's toggle, the shutter, the saved snapshot, the toggle shut
                {
                    hud.HomeConfigCloseScripted();
                    hud.UgcCameraToggleScripted();
                    await until(() => hud.UgcCameraIsOpen, 60 * 6);
                    await frames(90);
                    shot("home_camera.png");
                    check("ugc camera: the toggle opened the dialog", hud.UgcCameraIsOpen);
                    check("ugc camera: the shutter", hud.UgcCameraShutterScripted(480, 200, 320, 320));
                    await until(() => hud.UgcCameraShot.State == 0 && hud.UgcCameraShot.Path != "", 60 * 4);
                    await frames(30);
                    var (state, path) = hud.UgcCameraShot;
                    GD.Print($"live: ugc camera: state {state} saved '{path}'");
                    shot("home_camera_saved.png");
                    check("ugc camera: the snapshot saved", state == 0 && path != "");
                    hud.UgcCameraToggleScripted();
                    await frames(30);
                    check("ugc camera: the second toggle shut it", !hud.UgcCameraIsOpen);
                    return true;
                }
                case "homemark":             // a field with sale posts: the marks, the first mark's click opens the plot window
                {
                    await until(() => hud.HouseMarkCount > 0, 60 * 10);
                    await frames(120);
                    int marks = hud.HouseMarkCount;
                    shot("home_mark.png");
                    check($"house mark: the field's sale posts made marks ({marks})", marks > 0);
                    check("house mark: the click", hud.HouseMarkClickScripted());
                    await until(() => hud.RealEstateIsOpen, 60 * 6);
                    await frames(90);
                    GD.Print($"live: house mark: marks {marks}, plot window open {hud.RealEstateIsOpen}");
                    shot("home_mark_plot.png");
                    check("house mark: the click opened the plot window", hud.RealEstateIsOpen);
                    hud.HomeConfigCloseScripted();
                    await frames(30);
                    return true;
                }
                case "homebuy":              // a field with sale posts: a sale mark with no trophy, the plot window's contract and its terms box agreed
                {
                    await until(() => hud.HouseMarkCount > 0, 60 * 10);
                    await frames(60);
                    int group = hud.HouseMarkBuyClickScripted();
                    check($"home buy: a sale mark with no trophy (group {group})", group != 0);
                    if (group == 0) return true;
                    await until(() => hud.RealEstateIsOpen, 60 * 6);
                    await frames(60);
                    hud.RealEstateCallScripted("OnContract");
                    await until(() => hud.MessageBoxNow != "none", 60 * 3);
                    GD.Print($"live: home buy: group {group} box {hud.MessageBoxNow}");
                    shot("home_buy_terms.png");
                    hud.MessageBoxClickScripted(0, "terms,checkbox0:true", "terms");
                    await until(() => Home?.Info is { } bi && (bi.Field20 != 0 || bi.Field24 != 0), 60 * 10);
                    await frames(90);
                    var hi = Home?.Info;
                    GD.Print($"live: home buy: group {group} field {fieldEntry.Current?.MapId ?? 0} home {hi?.Field20}/{hi?.Field24} box {hud.MessageBoxNow}");
                    shot("home_buy_done.png");
                    check("home buy: the own home has the bought plot (Field20 map, Field24 group)",
                        hi != null && hi.Field20 == (fieldEntry.Current?.MapId ?? 0) && hi.Field24 == group);
                    hud.MessageBoxClickScripted(0, null);
                    hud.HomeConfigCloseScripted();
                    await frames(30);
                    return true;
                }
                case "homesell":             // on the own plot's field: the plot window (game menu OnContract), its sell window, the name confirm
                {
                    var before = Home?.Info;
                    check("home sell: the own home had a plot", before != null && (before.Field20 != 0 || before.Field24 != 0));
                    hud.RealEstateOwnOpenScripted();
                    await until(() => hud.RealEstateIsOpen, 60 * 6);
                    check("home sell: the plot window opened", hud.RealEstateIsOpen);
                    hud.RealEstateCallScripted("onSell");
                    await until(() => hud.RealEstateSellIsOpen, 60 * 6);
                    check("home sell: the sell window opened", hud.RealEstateSellIsOpen);
                    await frames(60);
                    hud.RealEstateSellCallScripted("onConfirm");
                    await until(() => hud.MessageBoxNow != "none", 60 * 3);
                    shot("home_sell_confirm.png");
                    hud.MessageBoxClickScripted(0, $"{Ms2.Ui.Hud.RealEstateSellController.ConfirmTag},{hud.PlayerNameNow}");
                    await until(() => Home?.Info is { Field20: 0, Field24: 0 }, 60 * 10);
                    await frames(60);
                    var si = Home?.Info;
                    GD.Print($"live: home sell: home {si?.Field20}/{si?.Field24} sell window {hud.RealEstateSellIsOpen} plot window {hud.RealEstateIsOpen}");
                    check("home sell: the forfeit took the plot off the own home", si is { Field20: 0, Field24: 0 });
                    hud.MessageBoxClickScripted(0, null);
                    hud.HomeConfigCloseScripted();
                    await frames(30);
                    return true;
                }
                case "homemaid":             // after talk to the maid npc: the maid dialog its talk opened (the talk's end closes it), then shut
                {
                    await until(() => hud.MaidDialogOpens > 0, 60 * 6);
                    await frames(120);
                    GD.Print($"live: home maid dialog opens {hud.MaidDialogOpens}, open now {hud.MaidDialogIsOpen}");
                    shot("home_maid.png");
                    check("home maid: the maid dialog opened from the maid's talk", hud.MaidDialogOpens > 0);
                    hud.MaidDialogCloseScripted();
                    await frames(60);
                    return true;
                }
                case "homesave":             // homesave:design|blueprint: the home menu's save entry; the save slot dialog in save mode, then shut
                {
                    bool blueprint = step.EndsWith(":blueprint");
                    await until(() => hud.HomeMenuIsOpen, 60 * 6);
                    bool called = hud.HomeMenuSaveScripted(blueprint);
                    await until(() => hud.HomeSaveSlotState.StartsWith("open"), 60 * 6);
                    await frames(90);
                    GD.Print($"live: home save {(blueprint ? "blueprint" : "design")}: menu {(called ? "called" : "not open")}, slots {hud.HomeSaveSlotState}");
                    shot($"home_save_{(blueprint ? "blueprint" : "design")}.png");
                    check($"home save {(blueprint ? "blueprint" : "design")}: the save slots opened in save mode", hud.HomeSaveSlotState.StartsWith("open mode 1"));
                    hud.HomeSaveSlotCloseScripted();
                    await frames(30);
                    return true;
                }
                case "homeaddress":          // the home info address line from the house info's plot pair (map name, then home name when the plot is known)
                {
                    var m = CubeMap;
                    bool plot = Ms2.Ui.AddressTable.HasPlot(Home);
                    string address = hud.HomeInfoAddressNow;
                    GD.Print($"live: home address: plot group {m?.PlotGroup} map {m?.PlotMap} own plot {plot} (home {Home?.Info?.Field20}/{Home?.Info?.Field24}) address '{address}'");
                    if (plot) check("home address: the plot's map name comes first", address.Contains(Ms2.Ui.AddressTable.Separator));
                    return true;
                }
                case "hometaxi":             // the house taxi privilege as the field's stations read it
                    GD.Print($"live: home taxi: field {fieldEntry.Current?.MapId ?? 0} home {Home?.Info?.Field20}/{Home?.Info?.Field24} privilege {HasHomeTaxiPrivilege()}");
                    return true;
            }
            return false;
        }
        finally { SendTap -= Tap; }
    }

    static async Task<bool> OpenEdit(Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string, bool> check)
    {
        if (!hud.HomeInfoIsOpen) hud.HomeInfoOpenScripted();
        await until(() => hud.HomeInfoIsOpen, 60 * 6);
        hud.HomeInfoCallScripted("OnNoticeModify");
        await until(() => hud.HomeInfoEditIsOpen, 60 * 6);
        await frames(90);
        check("home edit: the edit dialog opened from OnNoticeModify", hud.HomeInfoEditIsOpen);
        return hud.HomeInfoEditIsOpen;
    }

    /// <summary>The path a step's <paramref name="option"/> ("at=", "burst=") names, or null.</summary>
    static string StepFile(string step, string option)
        => step.Split(':').FirstOrDefault(x => x.StartsWith(option, StringComparison.Ordinal)) is { } x ? x[option.Length..] : null;
}
#endif
