using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The field's action keys go through the key table (UISceneGame::vfunc_13 uiscenegame.cpp:1385-1587, then
/// ExecuteActionKey keytable.cpp:727-900), on the restore (KMS) and the GMS2 default table.</summary>
[DataFixture]
public class FieldShortcutsTests
{
    static KeyTable Table(string variable)
    {
        var d = DataSets.DirOf(variable);
        if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) Assert.Ignore($"{variable} is not set");
        return new KeyTable(TestData.Packs(d), "en");
    }

    static bool AllFeatures(int _) => true;

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryDialogActionOfTheDefaultTableOpensItsDialogFromItsKey(string variable)
    {
        var keys = Table(variable);
        int checkedRows = 0;
        foreach (long action in FieldShortcuts.DialogActions)
        {
            int expected = FieldShortcuts.DialogOfAction(action, AllFeatures);
            Assert.That(expected, Is.Not.Zero, $"action {action} names a dialog");
            foreach (int key in keys.KeysOfAction(action))
            {
                Assert.That(FieldShortcuts.DialogOfKey(keys, key, AllFeatures, out long got), Is.EqualTo(expected), $"key {key}");
                Assert.That(got, Is.EqualTo(action));
                checkedRows++;
            }
        }
        Assert.That(checkedRows, Is.GreaterThan(10), "the default table binds the dialog actions");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheMinimapActionIsBoundInTheDefaultTable(string variable)
    {
        var keys = Table(variable);
        Assert.That(keys.KeysOfAction(FieldShortcuts.MinimapExtendViewAction), Is.Not.Empty);
        foreach (int key in keys.KeysOfAction(FieldShortcuts.MinimapExtendViewAction))
        {
            Assert.That(keys.IsKeyBoundToAction(key, FieldShortcuts.MinimapExtendViewAction), Is.True);
            Assert.That(FieldShortcuts.DialogOfKey(keys, key, AllFeatures, out _), Is.Zero, "it is polled by the minimap, not a dialog toggle");
        }
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheInstallActionIsBoundInTheDefaultTableAndTogglesCraftMode(string variable)
    {
        // UISceneGame::vfunc_13 (uiscenegame.cpp:1442-1450): action 0x493ed ("install", default B = DIK 0x30)
        // toggles craft mode unless guide limit 0x13 (CubeKeyAll) holds or no local player exists.
        var keys = Table(variable);
        var bound = keys.KeysOfAction(FieldShortcuts.InstallAction).ToList();
        Assert.That(bound, Does.Contain(0x30), "default key table binds DIK 0x30 (B) to install (0x493ed)");
        int key = 0x30;
        Assert.That(FieldShortcuts.DialogOfKey(keys, key, AllFeatures, out _), Is.Zero);
        Assert.That(FieldShortcuts.ResolveInstallKey(keys, key, restricted: false, hasLocalPlayer: true, inCubeMode: false),
            Is.EqualTo(FieldShortcuts.InstallKeyAction.Enter));
        Assert.That(FieldShortcuts.ResolveInstallKey(keys, key, restricted: false, hasLocalPlayer: true, inCubeMode: true),
            Is.EqualTo(FieldShortcuts.InstallKeyAction.Exit));
        Assert.That(FieldShortcuts.ResolveInstallKey(keys, key, restricted: true, hasLocalPlayer: true, inCubeMode: false),
            Is.EqualTo(FieldShortcuts.InstallKeyAction.Blocked));
        Assert.That(FieldShortcuts.ResolveInstallKey(keys, key, restricted: false, hasLocalPlayer: false, inCubeMode: false),
            Is.EqualTo(FieldShortcuts.InstallKeyAction.Blocked));

        // Rebinding moves the build-mode hotkey to the new key and drops the old one
        keys.SetBinding(key, 0, 0, 0, 0);
        Assert.That(FieldShortcuts.ResolveInstallKey(keys, key, restricted: false, hasLocalPlayer: true, inCubeMode: false),
            Is.EqualTo(FieldShortcuts.InstallKeyAction.None));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ARebindMovesTheShortcutAndTheOldKeyOpensNothing(string variable)
    {
        var keys = Table(variable);
        long action = 400001;                                   // inventory
        int old = keys.KeysOfAction(action).First();
        keys.SetBinding(old, 0, 0, 0, 0);
        int free = 0;                                           // the first named key the default table leaves unbound
        for (int k = 1; k < 0xd0 && free == 0; k++)
            if (k != old && keys.GetKeyAction(k) == 0 && keys.SetBinding(k, 2, action, 0, 0)) free = k;
        Assert.That(free, Is.Not.Zero);
        Assert.That(FieldShortcuts.DialogOfKey(keys, free, AllFeatures, out _), Is.EqualTo(FieldShortcuts.Inventory));
        Assert.That(FieldShortcuts.DialogOfKey(keys, old, AllFeatures, out _), Is.Zero, "the old key no longer opens it");
    }

    /// <summary>The closet shortcuts (uiscenegame.cpp:1590-1599): each of the ten actions answers from the key it is bound to, a
    /// rebind moves it, and feature 0xe3 gates them.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AClosetShortcutAnswersFromItsBoundKey(string variable)
    {
        const int first = Hud.ClosetDialogController.FirstKeyId;
        static bool Closet(int f) => f == Hud.ClosetDialogController.ClosetFeature;
        var keys = Table(variable);
        var free = Enumerable.Range(1, 0xcf).Where(k => KeyTable.IsKeyRebindable(k) && keys.TryGetBinding(k, out var b) && b.Code == 0).Take(2).ToArray();
        Assert.That(free, Has.Length.EqualTo(2));
        for (int i = 0; i < 0xd0; i++) Assert.That(FieldShortcuts.ClosetTabOfKey(keys, i, Closet), Is.Zero, "no default key");
        for (long action = first; action <= 0xdbbaa; action++)
        {
            Assert.That(keys.SetBinding(free[0], 2, action, 0, 0), Is.True);
            Assert.That(FieldShortcuts.ClosetTabOfKey(keys, free[0], Closet), Is.EqualTo(action));
            Assert.That(FieldShortcuts.ClosetTabOfKey(keys, free[0], _ => false), Is.Zero, "feature 0xe3 off");
            Assert.That(FieldShortcuts.DialogOfKey(keys, free[0], AllFeatures, out _), Is.Zero, "no dialog row");
        }
        Assert.That(keys.SetBinding(free[0], 2, first + 10, 0, 0), Is.False, "the key table has ten closet actions");
        keys.SetBinding(free[0], 0, 0, 0, 0);
        keys.SetBinding(free[1], 2, first, 0, 0);
        Assert.That((FieldShortcuts.ClosetTabOfKey(keys, free[0], Closet), FieldShortcuts.ClosetTabOfKey(keys, free[1], Closet)), Is.EqualTo((0L, (long)first)));
        Assert.That(FieldShortcuts.ClosetTabOfKey(null, free[1], Closet), Is.Zero);
    }

    /// <summary>uiscenegame.cpp:1471-1489: "My Home" is on T in both default tables; the three beauty shop keys have no default
    /// key and answer from the key they are bound to. No other key clicks a menu entry, and none of the four is a dialog toggle.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheHomeAndBeautyKeysClickTheGameMenusEntries(string variable)
    {
        const int keyT = 0x14;
        var keys = Table(variable);
        Assert.That(FieldShortcuts.MenuEntryOfKey(keys, keyT), Is.EqualTo(FieldShortcuts.MenuEntry.Home));
        for (int i = 0; i < 0xd0; i++)
            if (i != keyT) Assert.That(FieldShortcuts.MenuEntryOfKey(keys, i), Is.EqualTo(FieldShortcuts.MenuEntry.None), $"key {i}");
        int free = Enumerable.Range(1, 0xcf).First(k => KeyTable.IsKeyRebindable(k) && keys.TryGetBinding(k, out var b) && b.Code == 0);
        foreach (var (action, entry) in new[]
        {
            (300035L, FieldShortcuts.MenuEntry.Home), (300042L, FieldShortcuts.MenuEntry.BeautyHair),
            (300043L, FieldShortcuts.MenuEntry.BeautyItem), (300044L, FieldShortcuts.MenuEntry.BeautySkin),
        })
        {
            Assert.That(keys.SetBinding(free, 2, action, 0, 0), Is.True, $"{action}");
            Assert.That(FieldShortcuts.MenuEntryOfKey(keys, free), Is.EqualTo(entry), $"{action}");
            Assert.That(FieldShortcuts.DialogOfKey(keys, free, AllFeatures, out _), Is.Zero, $"{action}");
            Assert.That(Special(action, gm: 99), Is.EqualTo(FieldShortcuts.SpecialKey.None), $"{action}");
        }
        keys.SetBinding(keyT, 0, 0, 0, 0);
        Assert.That(FieldShortcuts.MenuEntryOfKey(keys, keyT), Is.EqualTo(FieldShortcuts.MenuEntry.None), "T unbound");
        Assert.That(FieldShortcuts.MenuEntryOfKey(null, keyT), Is.EqualTo(FieldShortcuts.MenuEntry.None));
    }

    [Test]
    public void FeatureGatedRowsOpenOnlyWithTheirFeature()
    {
        Assert.That(FieldShortcuts.DialogOfAction(400018, f => f == FieldShortcuts.FinderFeature), Is.EqualTo(FieldShortcuts.DungeonFinder));
        Assert.That(FieldShortcuts.DialogOfAction(400018, _ => false), Is.EqualTo(FieldShortcuts.DungeonSearch));
        Assert.That(FieldShortcuts.DialogOfAction(400020, _ => false), Is.Zero);
        Assert.That(FieldShortcuts.DialogOfAction(400020, f => f == FieldShortcuts.PvpArenaFeature), Is.EqualTo(FieldShortcuts.PvpArena));
        Assert.That(FieldShortcuts.DialogOfAction(400038, _ => false), Is.Zero);
        Assert.That(FieldShortcuts.DialogOfAction(400038, f => f == FieldShortcuts.LapenshardFeature), Is.EqualTo(FieldShortcuts.Lapenshard));
        Assert.That(FieldShortcuts.DialogOfAction(300001, AllFeatures), Is.Zero, "a movement action opens nothing");
    }

    [Test]
    public void NoKeyTableNoShortcut()
    {
        Assert.That(FieldShortcuts.DialogOfKey(null, 1, AllFeatures, out _), Is.Zero);
        Assert.That(FieldShortcuts.DialogOfKey(KeyTable.CreateEmpty(), 1, AllFeatures, out _), Is.Zero);
    }

    static FieldShortcuts.SpecialKey Special(long action, int gm = 0, bool alive = true, bool lqOpen = false, bool feature = true, bool shut = false) =>
        FieldShortcuts.SpecialOfAction(action, _ => feature, c => shut && c == FieldShortcuts.LapenshardShutdownContent, gm, alive, lqOpen);

    /// <summary>UISceneGame::vfunc_13 (uiscenegame.cpp:1421-1428) + ExecuteActionKey (keytable.cpp:753-775): the beauty keys are
    /// GM keys from level 0x32 and taken below it; 400011 needs a living local player.</summary>
    [Test]
    public void TheBeautyKeysAreGmKeysAndAlwaysTaken()
    {
        Assert.That(Special(400011, gm: 0x31), Is.EqualTo(FieldShortcuts.SpecialKey.Taken));
        Assert.That(Special(400011, gm: 0x32), Is.EqualTo(FieldShortcuts.SpecialKey.BeautyScene));
        Assert.That(Special(400011, gm: 0x32, alive: false), Is.EqualTo(FieldShortcuts.SpecialKey.Taken));
        Assert.That(Special(400010, gm: 0x32), Is.EqualTo(FieldShortcuts.SpecialKey.Taken));
        Assert.That(FieldShortcuts.DialogOfAction(400011, _ => true), Is.Zero);
    }

    /// <summary>keytable.cpp:861-879: 400028 is the game menu's design entry; 400030 closes the open learning quest dialog,
    /// else runs OpenLearningQuestDialog.</summary>
    [Test]
    public void TheGameMenuKeysRunItsEntries()
    {
        Assert.That(Special(400028), Is.EqualTo(FieldShortcuts.SpecialKey.UgcDesign));
        Assert.That(Special(400030), Is.EqualTo(FieldShortcuts.SpecialKey.OpenLearningQuest));
        Assert.That(Special(400030, lqOpen: true), Is.EqualTo(FieldShortcuts.SpecialKey.CloseLearningQuest));
    }

    /// <summary>keytable.cpp:831-840: with feature 0xd3, content 0x5b shut down shows notice 0x2f7 instead of the dialog;
    /// without the shutdown, or without the feature, the dialog table decides.</summary>
    [Test]
    public void TheLapenshardKeyAsksTheContentShutdownFirst()
    {
        Assert.That(Special(400038, shut: true), Is.EqualTo(FieldShortcuts.SpecialKey.ShutdownNotice));
        Assert.That(Special(400038), Is.EqualTo(FieldShortcuts.SpecialKey.None));
        Assert.That(Special(400038, feature: false, shut: true), Is.EqualTo(FieldShortcuts.SpecialKey.None));
        Assert.That(FieldShortcuts.LapenshardShutdownNotice, Is.EqualTo(0x2f7));
    }

    /// <summary>Plain dialog rows and unbound actions stay with <see cref="FieldShortcuts.DialogOfAction"/>.</summary>
    [Test]
    public void OtherActionsAreNotSpecial()
    {
        foreach (long a in FieldShortcuts.DialogActions)
            if (a != 400038) Assert.That(Special(a, gm: 99), Is.EqualTo(FieldShortcuts.SpecialKey.None), $"{a}");
        Assert.That(Special(300013, gm: 99), Is.EqualTo(FieldShortcuts.SpecialKey.None));
    }

    /// <summary>300014 (0x493ee), asked by the key walk (uiscenegame.cpp:1408): ExecuteActionKey sends Trigger with byte 4
    /// (keytable.cpp:776-782), at any GM level.</summary>
    [Test]
    public void TheNextTriggerKeySendsTriggerModeFour()
    {
        Assert.That(FieldShortcuts.NextTriggerAction, Is.EqualTo(0x493ee));
        Assert.That(Special(0x493ee), Is.EqualTo(FieldShortcuts.SpecialKey.NextTrigger));
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        var packet = new Ms2.Net.Packets.NextTriggerRequest();
        packet.Write(w);
        Assert.That(packet.Op, Is.EqualTo(Ms2.Net.Outbound.Trigger));
        Assert.That(w.ToArray(), Is.EqualTo(new byte[] { 4 }));
    }

    /// <summary>The key options' actions nothing of ours reads, each with its reason.</summary>
    static readonly Dictionary<long, string> WithoutReader = new()
    {
        [400010] = "opens the developer beauty dialog 0x4e79, which is not ported: the key is taken",
        [600001] = "switches the client's developer mode",
    };

    /// <summary>The actions a reader asks for by its own constant: the held keys, the polled ones and the windows' own.</summary>
    static readonly long[] OwnReaders =
    {
        KeyTable.MoveUpAction, KeyTable.MoveDownAction, KeyTable.MoveLeftAction, KeyTable.MoveRightAction,
        KeyTable.JumpAction, KeyTable.InteractAction, KeyTable.WalkAction, KeyTable.CrawlAction, KeyTable.CancelAction,
        KeyTable.PhotoModeAction,
        Ms2.Ui.Hud.ActionTooltipController.ActionKey1dCode,
        Ms2.Formats.World.CameraZoomInput.ZoomInAction, Ms2.Formats.World.CameraZoomInput.ZoomOutAction,
        CameraAngleToggle.Action,
        Ms2.Ui.Hud.SceneGameHotkeys.ScreenshotAction,
        Ms2.Ui.Skills.SkillCast.AttackAction,
        Ms2.Ui.Hud.MessengerController.ActionWhisper,
        Ms2.Ui.Hud.CashShopDialogController.PreviewAction,
        FieldShortcuts.MinimapExtendViewAction,
        Ms2.Ui.Hud.InventoryController.SkinPutOnAction,
        PadInput.LeftClickSetting, PadInput.RightClickSetting, PadInput.CursorModeSetting,
    };

    /// <summary>Every action the key options let the player bind (table/keysetting.xml, type 2) does something: with a key bound to it
    /// one of the field's key walks answers, or a reader names it, or it stands in <see cref="WithoutReader"/>.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryActionOfTheKeyOptionsHasAReader(string variable)
    {
        var keys = Table(variable);
        int free = Enumerable.Range(1, 0x91).First(k => KeyTable.IsKeyRebindable(k) && keys.TryGetBinding(k, out var b) && b.Code == 0);
        bool Read(long action)
        {
            if (OwnReaders.Contains(action) || KeyTable.IsPrefixOnlyAction(action)) return true;
            if (Special(action, gm: 99) is not (FieldShortcuts.SpecialKey.None or FieldShortcuts.SpecialKey.Taken)) return true;
            Assert.That(keys.SetBinding(free, 2, action, 0, 0), Is.True, $"{action} can be bound");
            bool read = FieldShortcuts.DialogOfKey(keys, free, AllFeatures, out _) != 0 || FieldShortcuts.IsInstallKey(keys, free)
                || FieldShortcuts.IsHudToggleKey(keys, free) || FieldShortcuts.MenuEntryOfKey(keys, free) != FieldShortcuts.MenuEntry.None
                || FieldShortcuts.ClosetTabOfKey(keys, free, AllFeatures) != 0
                || Ms2.Ui.Hud.MainPlayerInfoController.PageActionOfKey(keys, free) != 0;
            keys.SetBinding(free, 0, 0, 0, 0);
            return read;
        }
        var actions = Enumerable.Range(0, 40).SelectMany(n => keys.GetSettingList(n) ?? Array.Empty<Ms2.Formats.Options.KeySetting>())
            .Where(s => s.Type == 2).Select(s => s.Action).Distinct().ToList();
        Assert.That(actions, Has.Count.GreaterThan(60));
        Assert.That(actions.Where(a => !Read(a)), Is.EquivalentTo(WithoutReader.Keys));
    }
}
