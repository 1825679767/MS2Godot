using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// CFishingManager's HUD side (fishingmanager.cpp): the Fishing packet's notices (FUN_140cd9840 @0x140cd9840, :546: the mastery, reward,
/// prize fish and simulation lines, the error boxes the session sends), OnFishingResult (@0x140cdc9d0 region, :1382: the float dialog
/// closes, the reward notify shows the fish, the result sound plays) and the float game of Update (:960-1003): UIFishingFloatDialog
/// (0x4ee7, <see cref="FishingFloatDialogController"/>) over the cube's fish, the cast bar 0x4e72 "blue" with a random caption and the
/// chat balloon of the fight. The action key (0x493e2) press and release run onFishUp / onFishUpRelease (vfunc_13 @0x140f44180).
/// </summary>
public partial class HudScene
{
    FishingFloatDialogController fishingFloat;
    MovieDialog fishingFloatMovie;
    bool keyFishingHeld;
    readonly long[] fishingLoopHandles = new long[3];
    long fishingReelHandle;   // m_nReelSound

    /// <summary>The bite's reel sound (FUN_140cdd1f0 :1373, the effect ETC/Fishing/Sound_Fish_Action_Reel.xml on the local pc).</summary>
    const string FishingReelSoundPath = "ETC/Fishing/Sound_Fish_Action_Reel.xml";
    readonly System.Random fishingRandom = new();

    /// <summary>The action key of the float game (UIFishingFloatDialog's key text, vfunc_13).</summary>
    const int FishingAction = FishingFloatDialogController.ActionKey;

    bool FishingFloatOpen => fishingFloat != null && !fishingFloat.IsClosed;

    /// <summary>The scene's hooks of the session's fishing: the float game's result for OnCastingFinished, the rod item function,
    /// and the 1000 ms auto-fishing bait use check (CFishingManager::Update :985-995).</summary>
    void HookFishing(Ms2Godot.Net.LiveSession live)
    {
        live.FishingMessageReceived += OnFishingMessage;
        live.FishingFloatRequested += OpenFishingFloat;
        live.FishingFloatCloseRequested += CloseFishingFloat;
        live.FishingFloatResult = () => FishingFloatOpen ? fishingFloat.GetResult() : null;
        live.FishingReelSound += OnFishingReelSound;
        live.AutoFishingBaitCheck = TryUseAutoFishingBait;
    }

    /// <summary>FUN_1411a6060(m_nReelSound): the reel sound stops (the session raises only the stops).</summary>
    void OnFishingReelSound(bool on)
    {
        if (on) return;
        FieldAudio.Instance?.StopUi(fishingReelHandle);
        fishingReelHandle = 0;
    }

    void UnhookFishing(Ms2Godot.Net.LiveSession live)
    {
        live.FishingMessageReceived -= OnFishingMessage;
        live.FishingFloatRequested -= OpenFishingFloat;
        live.FishingFloatCloseRequested -= CloseFishingFloat;
        live.FishingFloatResult = null;
        live.FishingReelSound -= OnFishingReelSound;
        live.AutoFishingBaitCheck = null;
        OnFishingReelSound(false);
        for (int i = 0; i < fishingLoopHandles.Length; i++) { FieldAudio.Instance?.StopUi(fishingLoopHandles[i]); fishingLoopHandles[i] = 0; }
    }

    /// <summary>The system line of the client's FUN_1412751b0(text, 0x14).</summary>
    void FishingLine(string text)
    {
        if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
    }

    string FishName(int fishId) => hudModel.Tables.StringTableText(0x1d, fishId);

    void OnFishingMessage(FishingMessage m)
    {
        var tables = hudModel.Tables;
        switch (m)
        {
            case FishingMessage.Mastery ms:
            {
                // :672-700: nothing once the grade is the highest one; kinds 1, 2 and 3 are the common strings 0xbe7, 0xbe8 and 0xbe9
                if (ms.Level == (uint)tables.Fishing.MaxGrade) break;
                uint own = Ms2Godot.Net.LiveSession.Instance?.Mastery.Get(1) ?? 0;
                string text = ms.Kind switch
                {
                    1 => Ms2.Quest.ClientFormat.Format(tables.Common(0xbe7), ms.Exp),
                    2 => Ms2.Quest.ClientFormat.Format(tables.Common(0xbe8), FishName(ms.FishId), ms.Exp, own),
                    3 => Ms2.Quest.ClientFormat.Format(tables.Common(0xbe9), FishName(ms.FishId), ms.Exp, own),
                    _ => "",
                };
                FishingLine(text);
                break;
            }
            case FishingMessage.CatchItems ci:
                foreach (var (itemId, amount) in ci.Rewards)
                {
                    if (Ms2.Formats.World.DropPickup.IsMesoId(itemId) || Ms2.Formats.World.DropPickup.IsSpecialId(itemId)) continue;   // :622
                    EnsureRewardNotify().ShowItemReward(itemId, amount);                                                                 // FUN_141abf6e0
                }
                break;
            case FishingMessage.PrizeFish pf:
            {
                string text = Ms2.Quest.ClientFormat.Format(tables.Common("s_fishing_notice_bigfish"), hudModel.ShownName(pf.Name), FishName(pf.FishId));
                // :640-641: the count line only for a game master level of 0x32 and over (DAT_143ab2914)
                if (pf.Count != 0 && (ChatLog?.GmLevel() ?? 0) >= 0x32)
                    text += Ms2.Quest.ClientFormat.Format(tables.Common("s_fishing_notice_bigfish_count"), pf.Count);
                FishingLine(text);
                break;
            }
            case FishingMessage.Simulate sim:
                FishingLine("----------------------------------------------------");
                foreach (var row in sim.Rows)
                    FishingLine(Ms2.Quest.ClientFormat.Format(tables.Common("s_fishing_simulate"), FishName(row.FishId), row.Value1, row.Value2, row.Value4));
                break;
            case FishingMessage.Result r:
                OnFishingResult(r);
                break;
            case FishingMessage.Prepare:
                FieldAudio.Instance?.PlayUi("System_Fishing_Throw");   // FUN_140cdce70 :1311 (the session drops a rod the bag lacks first)
                if (!SystemShopDialogOpen) OpenSystemShopDialog(4);    // FUN_140cdce70 :1312-1319: a shown pane (FUN_141924630) keeps its mode
                break;
            case FishingMessage.Stop:
                if (Ms2Godot.Net.LiveSession.Instance?.Fishing.LastStopCancelledAutoExtend ?? GetFishingAutoCount() > 0)
                    SystemNoticeText(tables.Common("s_msg_autofishing_extend_cancel") ?? "");   // FUN_140cdd030 :1325-1326
                CloseSystemShopDialog();                               // FUN_140cdd030 :1327, :1338-1339
                break;
            case FishingMessage.Bite:
                OnFishingBite();
                break;
        }
    }

    /// <summary>OnFishingResult (:1382): the float dialog closes, the reward notify shows the fish (nothing without its data) and the
    /// result sound plays: the great one for the largest size class of a catch.</summary>
    void OnFishingResult(FishingMessage.Result r)
    {
        var tables = hudModel.Tables;
        if (FishingFloatOpen) fishingFloat.Close();
        var fish = tables.Fish.Get(r.FishId);
        var notify = EnsureRewardNotify();
        if (r.Success)
        {
            if (fish != null)
            {
                notify.ShowFishingSuccess((int)r.FishId, FishName((int)r.FishId), fish.IconPath, r.Size, fish.GetSizeClass(r.Size), fish.GetSizeGrade(r.Size));
                FieldAudio.Instance?.PlayUi(fish.IsLargestSizeClass(r.Size) ? "System_Fishing_Great_Success" : "System_Fishing_Success");
            }
        }
        else
        {
            if (fish != null) notify.ShowFishingFail((int)r.FishId, FishName((int)r.FishId), fish.IconPath, r.Size, fish.GetSizeGrade(r.Size));
            FieldAudio.Instance?.PlayUi("System_Fishing_Fail");
        }
    }

    /// <summary>One of a constants text list's common string keys, picked at random (FUN_140cddc70: GetRandomRange, GetStringCommonByKey).</summary>
    string FishingRandomText(string[] keys) => keys.Length == 0 ? "" : hudModel.Tables.Common(keys[fishingRandom.Next(keys.Length)]) ?? "";

    /// <summary>The bite (Fishing mode 9, FUN_140cdd1f0 @0x140cdd1f0, :1347): PC/guide states 0x76/0x7b are set by the
    /// session; without a cube at the float's cell nothing; else the cast bar 0x4e72 for the cube's bite time (StartCastingText
    /// with the session's listener, a random fishingStartCastingBarText, no time, active bar), a random fishingStartBalloonText
    /// over the local pc, the reel sound started again, then the start sound. m_bCountdown is only ever 0 (:530), so the cube's
    /// time is used.</summary>
    /// <summary>StateFishing::vfunc_5 (statefishingdata.cpp:241-244): the own pc's exit closes the float dialog when it is open.</summary>
    void CloseFishingFloat()
    {
        if (FishingFloatOpen) fishingFloat.Close();
    }

    void OnFishingBite()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (!live.Fishing.Cubes.TryGetValue(live.Fishing.FloatCell, out var cube)) return;
        var tables = hudModel.Tables;
        live.CastingBar?.StartCastingText(live.FishingCaster, FishingRandomText(tables.FishStartCastingBarText), cube.BiteTime, false, true, "");
        var speakers = Ms2Godot.World.NpcEmoticons.Live?.Speakers;
        if (speakers?.LocalPlayer() is { } me)
        {
            if (FishingRandomText(tables.FishStartBalloonText) is { Length: > 0 } balloon) speakers.ShowChatBalloon(me, balloon);
            var audio = FieldAudio.Instance;
            audio?.StopUi(fishingReelHandle);
            fishingReelHandle = audio?.PlayEventHandle(FishingReelSoundPath) ?? 0;
        }
        FieldAudio.Instance?.PlayUi("System_Fishing_Start");
    }

    /// <summary>The float game (Update :960-1003): the dialog over the cube's fish, then the 5 s cast bar and the chat balloon.</summary>
    void OpenFishingFloat(FishingMessage.Cube cube)
    {
        if (!hudModel.HasLocalPlayer || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (FishingFloatOpen) fishingFloat.Close();
        var tables = hudModel.Tables;
        var c = new FishingFloatDialogController
        {
            ActionKeyName = (a, k) => hudModel.Keys.GetKeyName(hudModel.Keys.FindKeyByActionAndPriority(a, k)),
            GamepadInUse = () => Ms2.Ui.KeyTable.GamepadInUse,
            FailMinigame = live.FishingFailMinigame,
            StartRumble = secs => Ms2Godot.Movement.PadPoll.StartRumbleFor(secs),
            StopRumble = Ms2Godot.Movement.PadPoll.StopRumble,
        };
        c.PlaySystemSound += key => FieldAudio.Instance?.PlayUi(key);
        c.LoopSound += (i, on) =>
        {
            var audio = FieldAudio.Instance;
            if (audio == null) return;
            audio.StopUi(fishingLoopHandles[i]);
            fishingLoopHandles[i] = on ? audio.PlayEventHandle(FishingFloatDialogController.LoopSounds[i]) : 0;
        };
        c.SetFishInfo(tables.Fish, cube);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            Ms2Godot.Movement.PadPoll.StopRumble();
            m.Host.Unload();
            m.QueueFree();
            if (fishingFloatMovie == m) { fishingFloatMovie = null; fishingFloat = null; keyFishingHeld = false; }
        };
        fishingFloat = c;
        fishingFloatMovie = m;
        uiRoot.AddChild(m);

        // the cast bar 0x4e72 (RestartCasting, "showBlue" / "blue", 5000 ms) with one of fishFightingCastingBarText, and the balloon
        live.CastingBar?.RestartCasting(live.FishingCaster, new CastingParam { Str18 = "showBlue", Str20 = "blue", Text = FishingRandomText(tables.FishFightingCastingBarText), Duration = 5000 });
        var speakers = Ms2Godot.World.NpcEmoticons.Live?.Speakers;
        if (speakers?.LocalPlayer() is { } me && FishingRandomText(tables.FishFightingBalloonText) is { Length: > 0 } balloon) speakers.ShowChatBalloon(me, balloon);
    }

    /// <summary>UIFishingFloatDialog::vfunc_13: the action key's press and release go to the open float dialog.</summary>
    void TrackFishingKey(InputEvent e)
    {
        if (!FishingFloatOpen || e is not InputEventKey { Echo: false } k) return;
        if (k.Pressed && (!Ms2Godot.Movement.MoveInput.IsAppActive || !ViewShown(fishingFloatMovie))) return;
        foreach (int dik in hudModel.Keys.KeysOfAction(FishingAction))
            if (EventIsKey(k, dik)) { keyFishingHeld = k.Pressed; fishingFloat.ActionKeyEvent(k.Pressed); return; }
    }

    bool FishingFloatShown => fishingFloatMovie != null && FishingFloatOpen && ViewShown(fishingFloatMovie);

    /// <summary>A finger of the touch controls as the float game's action key.</summary>
    void HoldFishing(bool down)
    {
        if (down == keyFishingHeld || !FishingFloatOpen) return;
        keyFishingHeld = down;
        fishingFloat.ActionKeyEvent(down);
    }

    /// <summary>Releases a held fishing float key when the window loses focus (its key-up goes to the other window).</summary>
    void ReleaseFishingKey()
    {
        if (!keyFishingHeld) return;
        keyFishingHeld = false;
        if (FishingFloatOpen) fishingFloat.ActionKeyEvent(false);
    }

    /// <summary>Scripted runs: the state of the float dialog, for the log.</summary>
    public string FishingFloatText() => !FishingFloatOpen ? "closed" : $"open size class {fishingFloat.SizeClass} rank {fishingFloat.Rank} load={fishingFloatMovie?.Loaded}";
}
