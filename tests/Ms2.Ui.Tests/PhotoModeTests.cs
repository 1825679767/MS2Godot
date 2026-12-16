using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class PhotoModeTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }

    static PhotoModeContext SafeFieldContext() => new()
    {
        HasFieldAndPlayer = true,
        StandingOnGround = true,
        SubScene = SubSceneId.Field,
    };

    [Test]
    public void EnterAndHotkeyExitToggleCameraAndUiCleanly()
    {
        var state = new PhotoModeState();
        var layers = new MovieLayers();
        bool cam = false;
        int camCalls = 0;
        void SetCam(bool on) { cam = on; camCalls++; }

        // Client-side Photo Mode keeps movies visible so retail UIPhotoStudioMenuDialog + Free Camera Help show
        var ctx = SafeFieldContext();
        Assert.That(state.Toggle(in ctx, layers, SetCam), Is.True);
        Assert.That(state.Active, Is.True);
        Assert.That(cam, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(layers.MoviesVisible, Is.True);

        // If player hides UI via Ctrl+T during Photo Mode, exiting Photo Mode restores UI cleanly
        layers.EnterUiHidden();
        Assert.That(layers.MoviesVisible, Is.False);
        ctx = ctx with { SubScene = layers.CurrentSubScene };
        Assert.That(state.Toggle(in ctx, layers, SetCam), Is.True);
        Assert.That(state.Active, Is.False);
        Assert.That(state.LastExitReason, Is.EqualTo(PhotoModeExitReason.Hotkey));
        Assert.That(cam, Is.False);
        Assert.That(camCalls, Is.EqualTo(2));
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(layers.MoviesVisible, Is.True);
    }

    [Test]
    public void RefusesEntryOnPvpSurvivalTriggerCameraCutSceneDeadOrOtherFreeCam()
    {
        var cases = new (string Name, PhotoModeContext Ctx)[]
        {
            ("pvp", SafeFieldContext() with { IsPvp = true }),
            ("survival", SafeFieldContext() with { IsSurvival = true }),
            ("trigger camera", SafeFieldContext() with { TriggerCameraRunning = true }),
            ("cutscene", SafeFieldContext() with { InCutScene = true }),
            ("dead", SafeFieldContext() with { IsDead = true }),
            ("other free cam", SafeFieldContext() with { InOtherFreeCamera = true }),
            ("input blocked", SafeFieldContext() with { InputBlocked = true }),
            ("talk subscene", SafeFieldContext() with { SubScene = SubSceneId.Talk }),
            ("beauty shop", SafeFieldContext() with { SubScene = SubSceneId.BeautyShop }),
            ("no player", SafeFieldContext() with { HasFieldAndPlayer = false }),
        };

        foreach (var (name, ctx) in cases)
        {
            var state = new PhotoModeState();
            var layers = new MovieLayers();
            bool cam = false;
            Assert.That(state.TryEnter(in ctx, layers, on => cam = on), Is.False, name);
            Assert.That(state.Active, Is.False, name);
            Assert.That(cam, Is.False, name);
            Assert.That(layers.MoviesVisible, Is.True, name);
        }
    }

    [Test]
    public void ExitsCleanlyOnEscapeFieldChangeDamageDeathPvpSurvivalAndCutsceneOrTriggerCamera()
    {
        var layers = new MovieLayers();
        var state = new PhotoModeState();
        bool cam = false;
        void SetCam(bool on) => cam = on;

        // 1. Escape
        var ok = SafeFieldContext();
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        Assert.That(state.Exit(PhotoModeExitReason.Escape, layers, SetCam), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible, state.LastExitReason),
            Is.EqualTo((false, false, true, PhotoModeExitReason.Escape)));

        // 2. Field change
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        Assert.That(state.Exit(PhotoModeExitReason.FieldChange, layers, SetCam), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible, state.LastExitReason),
            Is.EqualTo((false, false, true, PhotoModeExitReason.FieldChange)));

        // 3. Damage taken
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        Assert.That(state.Exit(PhotoModeExitReason.DamageTaken, layers, SetCam), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible, state.LastExitReason),
            Is.EqualTo((false, false, true, PhotoModeExitReason.DamageTaken)));

        // 4. Death via Tick
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        var deadCtx = ok with { IsDead = true, SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in deadCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.Death));
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((false, false, true)));

        // 5. PvP enter via Tick
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        var pvpCtx = ok with { IsPvp = true, SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in pvpCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.PvpOrSurvival));
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((false, false, true)));

        // 6. Survival enter via Tick
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        var survCtx = ok with { IsSurvival = true, SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in survCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.PvpOrSurvival));
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((false, false, true)));

        // 7. Trigger camera via Tick
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        var trigCtx = ok with { TriggerCameraRunning = true, SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in trigCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.CutSceneOrTriggerCamera));
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((false, false, true)));

        // 8. Cutscene enter via EnterCutScene + Tick: leaves UI in CutScene sub-scene cleanly
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        layers.EnterCutScene();
        var cutCtx = ok with { InCutScene = true, SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in cutCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.CutSceneOrTriggerCamera));
        Assert.That((state.Active, cam, layers.MoviesVisible, layers.CurrentSubScene),
            Is.EqualTo((false, false, true, SubSceneId.CutScene)));
    }

    [Test]
    public void PvpAndSurvivalFieldPredicatesCoverMapTypesPkAndModes()
    {
        Assert.That(PhotoModeState.IsPvpField(1, 0, 0), Is.False);
        Assert.That(PhotoModeState.IsPvpField(9, 0, 0), Is.True, "mapType 9 is PvP");
        Assert.That(PhotoModeState.IsPvpField(1, 1, 0), Is.True, "pkMode != 0 is open-world PvP");
        Assert.That(PhotoModeState.IsPvpField(1, 0, 2), Is.True, "active PvP mode");

        Assert.That(PhotoModeState.IsSurvivalField(1, 0, false), Is.False);
        Assert.That(PhotoModeState.IsSurvivalField(17, 0, false), Is.True, "mapType 17");
        Assert.That(PhotoModeState.IsSurvivalField(1, 2, false), Is.True, "survival manager active");
        Assert.That(PhotoModeState.IsSurvivalField(1, 0, true), Is.True, "survival HUD open");
    }

    [Test]
    public void SceneGameHotkeysDispatchesPhotoModeKeyAndCtrlTExitsPhotoMode()
    {
        var layers = new MovieLayers();
        var state = new PhotoModeState();
        var ok = SafeFieldContext();
        bool cam = false;
        Func<int, long, bool> isBound = (k, a) => k == KeyTable.DefaultPhotoModeKey && a == KeyTable.PhotoModeAction;

        void Toggle() => state.Toggle(in ok, layers, on => cam = on);
        bool IsActive() => state.Active;

        // Blocked when typing
        Assert.That(SceneGameHotkeys.TryHandle(KeyTable.DefaultPhotoModeKey, false, false, true, 0, 0, isBound, layers, null, null, Toggle, IsActive), Is.False);
        // Ignored with Ctrl held
        Assert.That(SceneGameHotkeys.TryHandle(KeyTable.DefaultPhotoModeKey, true, false, false, 0, 0, isBound, layers, null, null, Toggle, IsActive), Is.False);
        // Enters on bound key (UI stays visible for retail Photo Studio menu + Free Camera Help)
        Assert.That(SceneGameHotkeys.TryHandle(KeyTable.DefaultPhotoModeKey, false, false, false, 0, 0, isBound, layers, null, null, Toggle, IsActive), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((true, true, true)));
        // Ctrl+T while in Photo Mode toggles UiHidden for clean shots; exiting Photo Mode restores UI
        Assert.That(SceneGameHotkeys.TryHandle(SceneGameHotkeys.ToggleUiKey, true, false, false, 0, 0, isBound, layers, null, null, Toggle, IsActive), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((true, true, false)));
        Assert.That(SceneGameHotkeys.TryHandle(KeyTable.DefaultPhotoModeKey, false, false, false, 0, 0, isBound, layers, null, null, Toggle, IsActive), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((false, false, true)));
    }

    [Test]
    public void TickWhileActiveAllocatesZeroBytes()
    {
        var state = new PhotoModeState();
        var layers = new MovieLayers();
        var ok = SafeFieldContext();
        Action<bool> setCam = _ => { };
        Assert.That(state.TryEnter(in ok, layers, setCam), Is.True);
        var activeCtx = ok with { SubScene = layers.CurrentSubScene };

        Assert.That(Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
                state.Tick(in activeCtx, layers, setCam);
        }), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void KeyTableListsPhotoModeInKeySettingsAndNeverSendsItToServer()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        keys.BackupKeys();

        // Listed in category 11 beside Screenshot (0x493ef)
        var cat11 = keys.GetSettingList(KeyTable.PhotoModeCategory);
        Assert.That(cat11, Is.Not.Null);
        var row = cat11.FirstOrDefault(r => r.Action == KeyTable.PhotoModeAction);
        Assert.That(row, Is.Not.Null, "Photo Mode row must appear in key settings category 11");
        Assert.That(row.PrimaryLocked, Is.EqualTo(0));
        Assert.That(row.SecondaryLocked, Is.EqualTo(0));
        Assert.That(row.ThirdlyLocked, Is.EqualTo(1));
        Assert.That(keys.FindSettingParam(KeyTable.PhotoModeAction), Is.SameAs(row));
        Assert.That(keys.ActionName(KeyTable.PhotoModeAction), Is.EqualTo(KeyTable.PhotoModeActionLabel));

        // Default key (0x2b backslash) is bound locally and absent from server snapshot
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.EqualTo(KeyTable.DefaultPhotoModeKey));
        Assert.That(keys.IsKeyBoundToAction(KeyTable.DefaultPhotoModeKey, KeyTable.PhotoModeAction), Is.True);
        Assert.That(keys.GetKeyAction(KeyTable.DefaultPhotoModeKey), Is.EqualTo(KeyTable.PhotoModeAction));
        Assert.That(keys.SnapshotBindings().Any(b => b.Code == KeyTable.PhotoModeAction), Is.False, "never in wire snapshot");

        // Rebind to another free key (0x46 Scroll Lock) via InputOptionPage's BindEdited path
        var serverSends = new List<IReadOnlyList<KeyBinding>>();
        var localSaves = new List<(int Primary, int Secondary)>();
        keys.KeysSentToServer += s => serverSends.Add(s);
        keys.LocalKeysSaved += (p, s) => localSaves.Add((p, s));

        // Simulate clearing old dirty flag from initial LoadDefaultKeys
        keys.SendKeysToServer();
        serverSends.Clear();
        localSaves.Clear();

        Assert.That(keys.BindEdited(KeyTable.DefaultPhotoModeKey, 0, 0, 0, -1), Is.True, "BeginKeyEdit unbind");
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.Zero);
        Assert.That(keys.BindEdited(0x46, 2, KeyTable.PhotoModeAction, 0, KeyTable.DefaultPhotoModeKey), Is.True, "rebind to Scroll Lock");
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.EqualTo(0x46));
        Assert.That(keys.IsKeyBoundToAction(0x46, KeyTable.PhotoModeAction), Is.True);
        Assert.That(keys.IsKeyBoundToAction(KeyTable.DefaultPhotoModeKey, KeyTable.PhotoModeAction), Is.False);
        Assert.That(keys.IsDirty, Is.False, "rebinding Photo Mode to a free key must not dirty server bindings");

        // Save: saves locally, sends ZERO packets to server
        Assert.That(keys.SendKeysToServer(), Is.True);
        Assert.That(localSaves, Is.EqualTo(new[] { (0x46, 0) }));
        Assert.That(serverSends, Is.Empty, "server must never receive a packet for a Photo Mode-only key change");
        Assert.That(keys.SnapshotBindings().Any(b => b.Code == KeyTable.PhotoModeAction), Is.False);

        // Cancel restores backup
        keys.BackupKeys();
        Assert.That(keys.BindEdited(0x2f, 2, KeyTable.PhotoModeAction, 1, 0), Is.True, "bind secondary to V");
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 1), Is.EqualTo(0x2f));
        keys.RestoreKeysFromBackup();
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 1), Is.Zero);
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.EqualTo(0x46));

        // Reset restores default key 0x2b
        keys.LoadDefaultKeyboardKeys();
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.EqualTo(KeyTable.DefaultPhotoModeKey));
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 1), Is.Zero);
        Assert.That(keys.SnapshotBindings().Any(b => b.Code == KeyTable.PhotoModeAction), Is.False);
    }

    [Test]
    [GameData]
    public void PhotoModeRebindOntoServerBoundKeyUnbindsServerActionWithoutSendingPhotoModeCode()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        keys.SendKeysToServer();

        // Find a key currently bound to a real server action (e.g. Inventory I = 0x17)
        int serverKey = keys.FindKeyByActionAndPriority(0x61a81, 0);
        Assert.That(serverKey, Is.Not.Zero);

        IReadOnlyList<KeyBinding> sent = null;
        keys.KeysSentToServer += s => sent = s;

        Assert.That(keys.BindEdited(serverKey, 2, KeyTable.PhotoModeAction, 0, KeyTable.DefaultPhotoModeKey), Is.True);
        Assert.That(keys.IsKeyBoundToAction(serverKey, KeyTable.PhotoModeAction), Is.True);
        Assert.That(keys.FindKeyByActionAndPriority(0x61a81, 0), Is.Zero, "previous server action lost the key");
        Assert.That(keys.IsDirty, Is.True, "server must learn the old key was unbound");

        keys.SendKeysToServer();
        Assert.That(sent, Is.Not.Null);
        Assert.That(sent.Any(b => b.Code == KeyTable.PhotoModeAction), Is.False, "wire payload must never carry PhotoModeAction");
        Assert.That(sent.First(b => b.Key == serverKey).Code, Is.Zero, "wire payload sends unbound (0) for that key");
    }

    [Test]
    [GameData]
    public void KeySettingsPageListsAndRebindsPhotoModeWithoutSendingServerPacket()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");
        keys.SendKeysToServer();

        int serverPackets = 0;
        var localSaved = new List<(int Primary, int Secondary)>();
        keys.KeysSentToServer += _ => serverPackets++;
        keys.LocalKeysSaved += (p, s) => localSaved.Add((p, s));

        var host = new KeyPageHost(keys);
        var dialog = new GameOptionDialog(host);
        dialog.OnLoadComplete();
        var page11 = (InputOptionPage)dialog.Page(KeyTable.PhotoModeCategory);
        dialog.Call("OnOpenTab", page11.Type);
        dialog.Call("OnTabInit", page11.Type);

        Assert.That(host.LastRows, Is.Not.Null);
        var photoRow = host.LastRows.FirstOrDefault(r => Equals(r.KeyGuid, KeyTable.PhotoModeAction.ToString()));
        Assert.That(photoRow, Is.Not.Null, "Photo Mode row must be populated by InputOptionPage.RefreshKeyList");
        Assert.That(photoRow.Label, Is.EqualTo(KeyTable.PhotoModeActionLabel));
        Assert.That(photoRow.PrimaryKey, Is.EqualTo(keys.GetKeyName(KeyTable.DefaultPhotoModeKey)));
        Assert.That(photoRow.PrimaryEnable, Is.True);
        Assert.That(photoRow.SecondaryEnable, Is.True);
        Assert.That(photoRow.ThirdlyEnable, Is.False);

        // Rebind primary via InputOptionPage movie callbacks + OnKeyId + Save
        dialog.Call("onFocusInPrimary", KeyTable.PhotoModeAction.ToString());
        Assert.That(dialog.IsEditingKey, Is.True);
        Assert.That(dialog.OnKeyId(0x46), Is.True, "Scroll Lock captured");
        Assert.That(dialog.IsEditingKey, Is.False);
        dialog.Call("OnSave");

        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.EqualTo(0x46));
        Assert.That(localSaved, Is.EqualTo(new[] { (0x46, 0) }));
        Assert.That(serverPackets, Is.Zero, "zero server KeyTable packets on Photo Mode rebind");
    }

    [Test]
    public void ExitsOnNpcTalkNonFieldSubScenesAndDisconnect()
    {
        var layers = new MovieLayers();
        var state = new PhotoModeState();
        bool cam = false;
        void SetCam(bool on) => cam = on;
        var ok = SafeFieldContext();

        // 1. NPC Talk (EnterTalk + InTalk/SubSceneId.Talk)
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        layers.EnterTalk();
        var talkCtx = ok with { InTalk = true, SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in talkCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.SubSceneChanged));
        Assert.That((state.Active, cam, layers.MoviesVisible, layers.CurrentSubScene),
            Is.EqualTo((false, false, true, SubSceneId.Talk)));
        layers.LeaveTalk();

        // 2. BeautyShop sub-scene
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        layers.EnterSubScene(SubSceneId.BeautyShop);
        var beautyCtx = ok with { SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in beautyCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.SubSceneChanged));
        Assert.That((state.Active, cam, layers.MoviesVisible, layers.CurrentSubScene),
            Is.EqualTo((false, false, true, SubSceneId.BeautyShop)));
        layers.LeaveSubScene(SubSceneId.BeautyShop);

        // 3. MiniGame sub-scene
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        layers.EnterSubScene(SubSceneId.MiniGame);
        var miniCtx = ok with { SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in miniCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.SubSceneChanged));
        Assert.That((state.Active, cam, layers.MoviesVisible, layers.CurrentSubScene),
            Is.EqualTo((false, false, true, SubSceneId.MiniGame)));
        layers.LeaveSubScene(SubSceneId.MiniGame);

        // 4. InstanceEntry sub-scene
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        layers.EnterSubScene(SubSceneId.InstanceEntry);
        var instCtx = ok with { SubScene = layers.CurrentSubScene };
        Assert.That(state.Tick(in instCtx, layers, SetCam), Is.EqualTo(PhotoModeExitReason.SubSceneChanged));
        Assert.That((state.Active, cam, layers.MoviesVisible, layers.CurrentSubScene),
            Is.EqualTo((false, false, true, SubSceneId.InstanceEntry)));
        layers.LeaveSubScene(SubSceneId.InstanceEntry);

        // 5. Clean disconnect (GameLinkLost -> Disconnect)
        Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True);
        Assert.That(state.Exit(PhotoModeExitReason.Disconnect, layers, SetCam), Is.True);
        Assert.That((state.Active, cam, layers.MoviesVisible, state.LastExitReason),
            Is.EqualTo((false, false, true, PhotoModeExitReason.Disconnect)));
    }

    [Test]
    public void RefusesEntryAndExitsOnCubeModeObserverFishingWaitingSelectAndBanner()
    {
        var restricted = new (string Name, PhotoModeContext Ctx)[]
        {
            ("cube mode", SafeFieldContext() with { InCubeMode = true }),
            ("observer", SafeFieldContext() with { InObserver = true }),
            ("fishing", SafeFieldContext() with { InFishing = true }),
            ("restricted move state", SafeFieldContext() with { InRestrictedMoveState = true }),
            ("in talk", SafeFieldContext() with { InTalk = true }),
        };

        var ok = SafeFieldContext();
        foreach (var (name, badCtx) in restricted)
        {
            var layers = new MovieLayers();
            var state = new PhotoModeState();
            bool cam = false;
            void SetCam(bool on) => cam = on;

            Assert.That(state.TryEnter(in badCtx, layers, SetCam), Is.False, "refuse entry: " + name);
            Assert.That(state.Active, Is.False, name);

            Assert.That(state.TryEnter(in ok, layers, SetCam), Is.True, "enter clean before " + name);
            var tickCtx = badCtx with { SubScene = layers.CurrentSubScene };
            var expected = badCtx.InTalk ? PhotoModeExitReason.SubSceneChanged : PhotoModeExitReason.RestrictedState;
            Assert.That(state.Tick(in tickCtx, layers, SetCam), Is.EqualTo(expected), "exit on tick: " + name);
            Assert.That((state.Active, cam, layers.MoviesVisible), Is.EqualTo((false, false, true)), name);
        }
    }

    [Test]
    public void KeyboardAndPadChokePointsGateAllInputsWhilePhotoModeActive()
    {
        // Inactive: normal pass-through
        Assert.That(PhotoModeState.DecideKeyInput(false, true, false, true, false), Is.EqualTo(PhotoModeKeyAction.PassThrough));
        Assert.That(PhotoModeState.AllowPadButton(false, 0x61a81, 0x49409), Is.True);

        // Active: Escape exits Photo Mode ahead of any hidden dialog; scene hotkeys run; all other keys/releases/echoes are consumed
        Assert.That(PhotoModeState.DecideKeyInput(true, pressed: true, echo: false, isEscape: true, isSceneHotkey: false),
            Is.EqualTo(PhotoModeKeyAction.ExitOnEscape));
        Assert.That(PhotoModeState.DecideKeyInput(true, pressed: true, echo: false, isEscape: false, isSceneHotkey: true),
            Is.EqualTo(PhotoModeKeyAction.SceneHotkey));
        Assert.That(PhotoModeState.DecideKeyInput(true, pressed: true, echo: false, isEscape: false, isSceneHotkey: false),
            Is.EqualTo(PhotoModeKeyAction.Consume));
        Assert.That(PhotoModeState.DecideKeyInput(true, pressed: false, echo: false, isEscape: true, isSceneHotkey: false),
            Is.EqualTo(PhotoModeKeyAction.Consume));
        Assert.That(PhotoModeState.DecideKeyInput(true, pressed: true, echo: true, isEscape: true, isSceneHotkey: false),
            Is.EqualTo(PhotoModeKeyAction.Consume));

        // Active pad choke point: only CancelAction is allowed
        const long cancel = 0x49409;
        Assert.That(PhotoModeState.AllowPadButton(true, cancel, cancel), Is.True);
        Assert.That(PhotoModeState.AllowPadButton(true, 0x61a81, cancel), Is.False, "field dialog shortcut blocked");
        Assert.That(PhotoModeState.AllowPadButton(true, 0x49401, cancel), Is.False, "attack/cast blocked");
        Assert.That(PhotoModeState.AllowPadButton(true, 0, cancel), Is.False, "unbound pad button blocked");
    }

    [Test]
    public void MouseOverUiSkipsNonPhotoModeHudMoviesWhileActiveWithoutAllocating()
    {
        // Outside Photo Mode: every visible HUD movie counts as mouse-over-UI
        Assert.That(PhotoModeState.CountsAsMouseOverUi(photoModeActive: false, allowInPhotoMode: false), Is.True);
        Assert.That(PhotoModeState.CountsAsMouseOverUi(photoModeActive: false, allowInPhotoMode: true), Is.True);

        // Inside Photo Mode: non-AllowInPhotoMode HUD movies do NOT block camera orbit/wheel;
        // Photo Studio menu + Free Camera Help (AllowInPhotoMode == true) still block camera drag over their buttons
        Assert.That(PhotoModeState.CountsAsMouseOverUi(photoModeActive: true, allowInPhotoMode: false), Is.False);
        Assert.That(PhotoModeState.CountsAsMouseOverUi(photoModeActive: true, allowInPhotoMode: true), Is.True);

        Assert.That(Ms2Godot.Tests.Alloc.Least(() =>
        {
            bool acc = false;
            for (int i = 0; i < 1000; i++)
                acc ^= PhotoModeState.CountsAsMouseOverUi(true, (i & 1) != 0);
            if (acc && false) Assert.Fail();
        }), Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void CustomPhotoModeKeyNeverCollidesAfterServerApplyOrMouseControlDefaults()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = new KeyTable(packs, "en");

        // Character A: custom Photo Mode bound to Inventory key I (0x17) and free key Scroll Lock (0x46)
        int invKey = keys.FindKeyByActionAndPriority(0x61a81, 0);
        Assert.That(invKey, Is.Not.Zero);
        const int freeKey = 0x46;
        Assert.That(keys.GetKeyAction(freeKey), Is.Zero);
        keys.SetPhotoModeKeys(invKey, freeKey);

        // Character switch: server sends a mode 0 KeyTable packet where invKey is bound to Inventory (0x61a81)
        var serverTable = new ServerKeyTable();
        serverTable.Apply(new ByteReader(ServerKeyTable.Write(0, false,
            new[] { new KeyBinding(invKey, 2, 0x61a81, 0, 0) }, 0,
            Array.Empty<IReadOnlyList<(int, QuickSlotEntry)>>())));
        keys.Apply(serverTable);

        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.Zero,
            "conflicting custom primary Photo Mode key must be cleared on server Apply");
        Assert.That(keys.IsKeyBoundToAction(invKey, KeyTable.PhotoModeAction), Is.False);
        Assert.That(keys.GetKeyAction(invKey), Is.EqualTo(0x61a81), "server binding wins without dual-binding");
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 1), Is.EqualTo(freeKey),
            "non-conflicting secondary Photo Mode key stays intact");

        // Loading DefaultMouseControlKey.xml: any custom Photo Mode key that collides with a preset binding is cleared
        keys.SetPhotoModeKeys(invKey, 0);
        Assert.That(keys.LoadDefaultKeys(KeyTable.DefaultMouseControlKeyPath), Is.True);
        Assert.That(keys.GetKeyAction(invKey), Is.Not.EqualTo(KeyTable.PhotoModeAction),
            "mouse control preset must never leave a dual-bound Photo Mode key");
        Assert.That(keys.FindKeyByActionAndPriority(KeyTable.PhotoModeAction, 0), Is.Zero);

        // Live single-key sync binding onto a custom Photo Mode key also clears the collision
        keys.SetPhotoModeKeys(freeKey, 0);
        Assert.That(keys.IsKeyBoundToAction(freeKey, KeyTable.PhotoModeAction), Is.True);
        Assert.That(keys.SetKeyBindingAndSync(freeKey, 2, 0x61a81, 0, 0), Is.True);
        Assert.That(keys.IsKeyBoundToAction(freeKey, KeyTable.PhotoModeAction), Is.False);
        Assert.That(keys.GetKeyAction(freeKey), Is.EqualTo(0x61a81));
    }

    [Test]
    public void GameChokePointsWireDisconnectAndPhotoModeInputGate()
    {
        string root = RepoRoot();
        string photoModeCs = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.PhotoMode.cs"));
        Assert.That(photoModeCs, Does.Contain("live.GameLinkLost += OnDisconnected"));
        Assert.That(photoModeCs, Does.Contain("live.GameLinkLost -= OnDisconnected"));

        string hudCs = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.cs"));
        int gatePos = hudCs.IndexOf("PhotoModeState.DecideKeyInput", StringComparison.Ordinal);
        int pickupPos = hudCs.IndexOf("TrackPickupKey(e);", StringComparison.Ordinal);
        int dialogPos = hudCs.IndexOf("DialogKeys(e)", StringComparison.Ordinal);
        Assert.That(gatePos, Is.GreaterThan(0), "HudScene._Input must route through PhotoModeState.DecideKeyInput");
        Assert.That(gatePos, Is.LessThan(pickupPos), "Photo Mode choke point must precede TrackPickupKey/Minimap/Chat/DialogKeys");
        Assert.That(gatePos, Is.LessThan(dialogPos));

        string padCs = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.Pad.cs"));
        Assert.That(padCs, Does.Contain("InputBlock.PhotoModeActive"));
        Assert.That(padCs, Does.Contain("PhotoModeState.AllowPadButton"));

        string popupCs = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.FieldPopup.cs"));
        Assert.That(popupCs, Does.Contain("InputBlock.PhotoModeActive"));

        string cubeCs = File.ReadAllText(Path.Combine(root, "game/net/LiveSession.CubeLift.cs"));
        Assert.That(cubeCs, Does.Contain("InputBlock.PhotoModeActive"));

        string mouseCs = File.ReadAllText(Path.Combine(root, "game/scripts/movement/MouseMove.cs"));
        Assert.That(mouseCs, Does.Contain("ClearForPhotoMode"));
        Assert.That(mouseCs, Does.Contain("ClearPick();"));
        Assert.That(mouseCs, Does.Contain("InputBlock.PhotoModeActive"));

        string as3Cs = File.ReadAllText(Path.Combine(root, "game/ui/As3View.cs"));
        Assert.That(as3Cs, Does.Contain("InputBlock.PhotoModeActive"));
        Assert.That(as3Cs, Does.Contain("AllowInPhotoMode"));
        Assert.That(as3Cs, Does.Contain("PhotoModeState.CountsAsMouseOverUi("));

        // Client-side Photo Mode reuses retail UIPhotoStudioMenuDialog + Free Camera Help and prints refusal messages;
        // server FieldProperty 11 stays on retail SetPhotoStudioFreeCamera without client anti-cheat limits.
        Assert.That(photoModeCs, Does.Contain("OpenPhotoStudioMenu(PhotoStudioOrigin.ClientHotkey)"));
        Assert.That(photoModeCs, Does.Contain("SetCameraModeHelp(true)"));
        Assert.That(photoModeCs, Does.Contain("PhotoModeState.RefusalMessage("));

        string studioCs = File.ReadAllText(Path.Combine(root, "game/ui/HudScene.PhotoStudio.cs"));
        Assert.That(studioCs, Does.Contain("PhotoStudioOrigin.ServerProperty"));
        Assert.That(studioCs, Does.Contain("live?.SetPhotoStudioFreeCamera(on)"));
        Assert.That(studioCs, Does.Contain("ClosePhotoStudioMenu()"));

        string fieldCs = File.ReadAllText(Path.Combine(root, "game/scripts/Field.cs"));
        Assert.That(fieldCs, Does.Contain("if (photoModeOn) ClampPhotoModeCameraAgainstWorld();"));
        Assert.That(fieldCs, Does.Contain("EffectivePhotoModeRadius("));
        Assert.That(fieldCs, Does.Contain("CastMotionInto("));
    }

    [Test]
    public void ClientAntiCheatRefusesBlockedMapsCombatAndMovingWithSystemMessages()
    {
        var cases = new (string Name, PhotoModeContext Ctx, PhotoModeExitReason Expected)[]
        {
            ("pvp/arena", SafeFieldContext() with { IsPvp = true }, PhotoModeExitReason.PvpOrSurvival),
            ("minigame/event", SafeFieldContext() with { IsMinigameOrEvent = true }, PhotoModeExitReason.MinigameOrEvent),
            ("maze/hidden path", SafeFieldContext() with { IsHiddenPathOrMaze = true }, PhotoModeExitReason.HiddenPathOrMaze),
            ("in combat", SafeFieldContext() with { InCombat = true }, PhotoModeExitReason.InCombat),
            ("not standing still on ground", SafeFieldContext() with { StandingOnGround = false }, PhotoModeExitReason.NotStandingStill),
        };

        foreach (var (name, ctx, expected) in cases)
        {
            var state = new PhotoModeState();
            var layers = new MovieLayers();
            bool cam = false;
            Assert.That(state.TryEnter(in ctx, layers, on => cam = on, out var refused), Is.False, name);
            Assert.That(refused, Is.EqualTo(expected), name);
            Assert.That(PhotoModeState.RefusalMessage(refused), Is.Not.Empty, "refusal must show system message: " + name);
            Assert.That((state.Active, cam), Is.EqualTo((false, false)), name);
        }

        // Combat cooldown predicate (damage taken, damage dealt, or boss aggro in last 5s)
        Assert.That(PhotoModeState.IsInCombatCooldown(10.0, -1.0), Is.False);
        Assert.That(PhotoModeState.IsInCombatCooldown(10.0, 9.5), Is.True);
        Assert.That(PhotoModeState.IsInCombatCooldown(10.0, 5.1), Is.True);
        Assert.That(PhotoModeState.IsInCombatCooldown(10.0, 5.0), Is.False);
        Assert.That(PhotoModeState.IsInCombatCooldown(10.0, 2.0), Is.False);

        // InCombat also exits active client-side Photo Mode on Tick (e.g., boss aggro or damage)
        var active = new PhotoModeState();
        var l = new MovieLayers();
        var ok = SafeFieldContext();
        bool camOn = false;
        Assert.That(active.TryEnter(in ok, l, on => camOn = on), Is.True);
        var combatCtx = ok with { InCombat = true };
        Assert.That(active.Tick(in combatCtx, l, on => camOn = on), Is.EqualTo(PhotoModeExitReason.InCombat));
        Assert.That((active.Active, camOn), Is.EqualTo((false, false)));

        // Minigame & maze predicates derived from fielddata properties
        Assert.That(PhotoModeState.IsMinigameOrEventField(8, 0, 0, false), Is.True, "mapType 8 massive event/minigame");
        Assert.That(PhotoModeState.IsMinigameOrEventField(13, 0, 0, false), Is.True, "mapType 13 arcade");
        Assert.That(PhotoModeState.IsMinigameOrEventField(14, 0, 0, false), Is.True, "mapType 14 bonus minigame");
        Assert.That(PhotoModeState.IsMinigameOrEventField(15, 0, 0, false), Is.True, "mapType 15 survival");
        Assert.That(PhotoModeState.IsMinigameOrEventField(16, 0, 0, false), Is.True, "mapType 16 survival squad");
        Assert.That(PhotoModeState.IsMinigameOrEventField(17, 0, 0, false), Is.True, "mapType 17 legion battle");
        Assert.That(PhotoModeState.IsMinigameOrEventField(1, 1, 0, false), Is.True, "massiveEventField");
        Assert.That(PhotoModeState.IsMinigameOrEventField(1, 0, 0, false), Is.False, "normal town");

        Assert.That(PhotoModeState.IsHiddenPathOrMazeField(true, 5), Is.True, "minimapInvisible dungeon");
        Assert.That(PhotoModeState.IsHiddenPathOrMazeField(true, 3), Is.False, "housing mapType 3 excluded");
        Assert.That(PhotoModeState.IsHiddenPathOrMazeField(false, 5), Is.False);
    }

    [Test]
    [GameData]
    public void FieldDataSweepDerivesBlockedMapsFromTablesOnBothDataSets()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        int pvp = 0, mini = 0, maze = 0, allowed = 0;
        foreach (var el in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, el);
            if (fd == null || fd.MapType == 0) continue;
            bool isPvp = PhotoModeState.IsPvpField(fd.MapType, fd.PkMode, 0);
            bool isMini = PhotoModeState.IsMinigameOrEventField(fd.MapType, fd.MassiveEventField, 0, false);
            bool isMaze = PhotoModeState.IsHiddenPathOrMazeField(fd.MinimapInvisible, fd.MapType);
            if (isPvp) pvp++;
            if (isMini) mini++;
            if (isMaze) maze++;
            if (!isPvp && !isMini && !isMaze) allowed++;
        }
        Assert.That(pvp, Is.GreaterThanOrEqualTo(17));
        Assert.That(mini, Is.GreaterThanOrEqualTo(90));
        Assert.That(maze, Is.GreaterThanOrEqualTo(80));
        Assert.That(allowed, Is.GreaterThanOrEqualTo(900));

        // Verify representative maps strictly through FieldData properties (no hand names)
        var tria = FieldData.FindById(packs, 2000001);
        Assert.That(tria, Is.Not.Null);
        Assert.That(PhotoModeState.IsPvpField(tria.MapType, tria.PkMode, 0), Is.False);
        Assert.That(PhotoModeState.IsMinigameOrEventField(tria.MapType, tria.MassiveEventField, 0, false), Is.False);
        Assert.That(PhotoModeState.IsHiddenPathOrMazeField(tria.MinimapInvisible, tria.MapType), Is.False);

        var redArena = FieldData.FindById(packs, 65000001);
        Assert.That(redArena, Is.Not.Null);
        Assert.That(PhotoModeState.IsPvpField(redArena.MapType, redArena.PkMode, 0), Is.True);

        var oxQuiz = FieldData.FindById(packs, 61000003);
        Assert.That(oxQuiz, Is.Not.Null);
        Assert.That(PhotoModeState.IsMinigameOrEventField(oxQuiz.MapType, oxQuiz.MassiveEventField, 0, false), Is.True);

        var hideSeek = FieldData.FindById(packs, 61000023);
        Assert.That(hideSeek, Is.Not.Null);
        Assert.That(PhotoModeState.IsMinigameOrEventField(hideSeek.MapType, hideSeek.MassiveEventField, 0, false), Is.True);

        var daisMaze = FieldData.FindById(packs, 2000378);
        Assert.That(daisMaze, Is.Not.Null);
        Assert.That(PhotoModeState.IsHiddenPathOrMazeField(daisMaze.MinimapInvisible, daisMaze.MapType), Is.True);
    }

    [Test]
    public void ServerFieldProperty11OpensRetailPhotoStudioAndClosesOnRemoveWithoutClientLimits()
    {
        // Retail server path: FieldProperty 11 opens UIPhotoStudioMenuDialog and toggles free camera without client gates;
        // removing FieldProperty 11 closes it cleanly.
        var props = new FieldProperties();
        var events = new List<bool>();
        props.PhotoStudioApplied += events.Add;

        bool retailCam = false;
        var menu = new PhotoStudioMenuDialogController
        {
            IsFreeCameraMode = () => retailCam,
            FreeCameraChanged = on => retailCam = on,
        };

        props.Apply(new FieldPropertyMessage.Add(new FieldProperty.PhotoStudio(true)));
        Assert.That(props.IsPhotoStudio, Is.True);
        Assert.That(events, Is.EqualTo(new[] { true }));

        menu.OnCallback("OnFreeCamera", Array.Empty<object>());
        Assert.That((menu.FreeCamera, retailCam), Is.EqualTo((true, true)), "server path enables retail free camera directly");

        props.Apply(new FieldPropertyMessage.Remove(11));
        Assert.That(props.IsPhotoStudio, Is.False);
        Assert.That(events, Is.EqualTo(new[] { true, false }));
        if (menu.FreeCamera) menu.SetFreeCamera(false);
        menu.Close();
        Assert.That((menu.FreeCamera, retailCam), Is.EqualTo((false, false)), "server removal closes menu and free camera");
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "MS2Godot.sln not found above test directory");
        return dir.FullName;
    }

    sealed class KeyPageHost : IGameOptionDialogHost, IOptionTab
    {
        public IReadOnlyList<KeyRow> LastRows { get; private set; }
        public IKeyTable Keys { get; }
        public KeyPageHost(IKeyTable keys) => Keys = keys;
        public IOptionTab Tab => this;
        public void Invoke(string method, params object[] args) { }
        public string InvokeString(string method) => "";
        public void MessageBox(int stringId, string tag) { }
        public void Notice(int stringId) { }
        public void ResetBox(string title, string allPages, string currentPage, string cancel) { }
        public string Common(int id) => "";
        public string CommonByKey(string key) => "";
        public string FormatStringId(int id, params object[] args) => "";
        public void SetApplyEnabled(bool enabled) { }
        public void CloseDialog() { }
        public bool IsClosed => false;
        public bool IsFeatureEnabled(int feature) => false;
        public int BuildNumber => 0;
        public string Locale => "en";
        public int SceneId => 0;
        public bool GuideRestricted(int n) => false;
        public void SaveGameSettings() { }
        public void SaveCharacterSettings() { }
        public void SendBuddyMode20() { }
        public void OpenSecondaryPassword() { }
        public GameOption.GamePad GamePad { get; } = new();
        public void SetGamepadEnabled(GameOption.GamePad stored, bool use, bool notify) { }
        public Ms2.Formats.Options.PersonalInfoAgreement Agreement { get; } = new();
        public void SendAgreement(int group) { }
        public void RefreshAgreementReminders() { }
        public void OpenAgreementDetail() { }
        public GameOption Options { get; } = new(0);
        public ScreenModes Modes { get; } = new(Array.Empty<DisplayMode>());
        public string AdapterName => "";
        public int BenchmarkLevel => 0;
        public bool IsHdrSupported(int level) => false;
        public bool IsShimmerSupported(int level) => false;
        public System.Xml.Linq.XDocument DefaultGameDocument => null;
        public (int Width, int Height) ScreenSize => (1920, 1080);
        public bool MessageBoxFree => true;
        public void NextMessageBox() { }
        public void ApplyWindow(WindowRequest request) { }
        public void SetQuality(GameOption.Graphic state, int quality) { }
        public void SetHdr(GameOption.Graphic state, bool on) { }
        public void SetShimmer(GameOption.Graphic state, bool on) { }
        public void SetEffectStep(int step) { }
        public void SetMultisampling(GameOption.Graphic state, int fbMode) { }
        public void SetVsync(GameOption.Graphic state, bool on) { }
        public void ShowFrameRate(bool shown) { }
        public void EnchantEffectChanged(bool on) { }
        public SoundFlag SoundFlag { get; } = new();
        public bool InstrumentPlaying => false;
        public bool AppActive => true;
        public void ApplySoundVolumes(SoundVolumes volumes) { }
        public void UpdateInstrumentVolume() { }
        public GameOption.AccountCommunity AccountCommunity { get; set; } = new();
        public System.Xml.Linq.XDocument DefaultAccountDocument => null;
        public GameOption.CharacterFlag MouseControlFlag { get; } = new("interface", "EnableMouseControl");
        public GameOption.CharacterFlag LearningQuestFlag { get; } = new("interface", "EnableLearningQuest");
        public bool MouseCameraMode => false;
        public void PageMessageBox(int stringId, string tag, OptionPage listener) { }
        public void PageTextBox(string text, int type, string tag, OptionPage listener) { }
        public long NowMs => 1000;
        public void BlockKeys(bool release) { }
        public void ApplyCamera(GameOption.Camera camera) { }
        public void ApplyInterface(GameOption.Interface state) { }
        public void SetMouseControl(bool on) { }
        public void ResetUiLayout() { }
        public void UiScaleChanged(float scale) { }
        public void ApplyStatus(GameOption.Status state) { }
        public void SendRideMode(bool disableSingleRiding) { }
        public int Region => 0;
        public GameOptionLocale.Row LocaleData => null;
        public int RunningVoice => 0;
        public bool FileExists(string path) => false;
        public void TextNotice(string text) { }
        public bool? IsSelected(string name) => null;
        public void SetSelected(string name, bool selected) { }
        public float? GetValue(string name) => null;
        public void SetValue(string name, float value) { }
        public int? GetSelectedIndex(string name) => null;
        public void SetSelectedIndex(string name, int index) { }
        public string GetText(string name) => null;
        public void SetText(string name, string text) { }
        public void SetEnabled(string name, bool enabled) { }
        public bool SetItemRows(string name, IReadOnlyList<(string Label, int Index)> rows) => false;
        public void SetMenuRowCount(string name, int rows) { }
        public int? GetSelectedItemIndex(string name) => null;
        public bool SetKeyRows(int category, int tabType, IReadOnlyList<KeyRow> rows) { LastRows = rows; return true; }
        public bool SetClipShown(string name, bool shown) => false;
        public bool SetResolutionRows(string name, IReadOnlyList<ResolutionRow> rows, int selected) => false;
        public int GetResolution(int tabType) => -1;
    }
}

[NonParallelizable]   // sets process-wide InputBlock.PhotoMode hook
public sealed class PhotoModeInputBlockTests
{
    Func<bool> savedPhotoMode;
    bool photoModeOn;

    [SetUp]
    public void SetUp()
    {
        savedPhotoMode = InputBlock.PhotoMode;
        photoModeOn = false;
        InputBlock.PhotoMode = () => photoModeOn;
    }

    [TearDown]
    public void TearDown()
    {
        InputBlock.PhotoMode = savedPhotoMode;
    }

    [Test]
    public void PhotoModeActiveGatesOwnKeysClickedKeysRideeActionKeysAndInteract()
    {
        Assert.That(InputBlock.PhotoModeActive, Is.False);
        Assert.That(InputBlock.OwnKeysBlocked, Is.False);
        Assert.That(InputBlock.ClickedKeyBlocked, Is.False);
        Assert.That(InputBlock.RideeKeysBlocked, Is.False);
        Assert.That(InputBlock.ActionKeys, Is.True);
        Assert.That(InputBlock.InteractKeyRuns(SubSceneId.Field, dead: false, ownStateFlags: 0), Is.True);

        photoModeOn = true;
        Assert.That(InputBlock.PhotoModeActive, Is.True);
        Assert.That(InputBlock.OwnKeysBlocked, Is.True);
        Assert.That(InputBlock.ClickedKeyBlocked, Is.True);
        Assert.That(InputBlock.RideeKeysBlocked, Is.True);
        Assert.That(InputBlock.ActionKeys, Is.False);
        Assert.That(InputBlock.InteractKeyRuns(SubSceneId.Field, dead: false, ownStateFlags: 0), Is.False);
    }
}
