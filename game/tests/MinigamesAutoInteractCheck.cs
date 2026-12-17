using System;
using System.IO;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scripted scene check (res://tests/minigames_auto_interact.tscn) covering five player-visible fixes on both KMS and GMS2 data:
/// tool camera TypingGame input block, NPC shop PlotIndoorSize/PackageIndoorSize mismatch detection, PlayArcade mode 0 HUD
/// hiding + mode 14 state flag 0x200, BannerAction key 0x19 captions/click dispatch, and SmartPush StateAutoInteraction (0x39).
/// Pass --shot-dir &lt;dir&gt; under Xvnc to capture before/after HUD screenshots for PlayArcade mode 0.
/// </summary>
public partial class MinigamesAutoInteractCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        string shotDir = "";
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MinigamesAutoInteractDriver { ShotDir = shotDir });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MinigamesAutoInteractDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public string ShotDir { get; set; } = "";

    LiveSession session;
    HudScene hud;
    Player player;
    int stage, wait, failures;
    readonly ulong startMs = Time.GetTicksMsec();

    void Fail(string msg) { failures++; GD.PrintErr("minigames+autointeract check: FAIL " + msg); }
    void Check(string label, bool cond) { if (!cond) Fail(label); else GD.Print("minigames+autointeract check: PASS " + label); }

    void Shot(string file)
    {
        if (string.IsNullOrEmpty(ShotDir)) return;
        Directory.CreateDirectory(ShotDir);
        var img = GetViewport().GetTexture().GetImage();
        if (img != null) img.SavePng(Path.Combine(ShotDir, file));
    }

    void Finish(string summary)
    {
        InputBlock.TypingGame = false;
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        session?.QueueFree();
        GD.Print($"minigames+autointeract check: {(failures == 0 ? "OK" : "FAIL")} {summary} (failures={failures})");
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 90_000) { Fail("timeout"); Finish("timeout"); return; }
        if (wait > 0) { wait--; return; }

        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h) return;
                hud = h;
                player = GetTree().GetFirstNodeInGroup(Player.Group) as Player;
                if (player == null) return;
                session = new LiveSession { Name = "LiveSession" };
                typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
                typeof(LiveSession).GetField("player", Any)?.SetValue(session, player);
                typeof(LiveSession).GetField("selfObject", Any)?.SetValue(session, 1);
                typeof(HudScene).GetField("player", Any)?.SetValue(hud, player);
                wait = 10;
                stage = 1;
                break;

            case 1:
                // 1) Tool camera TypingGame block
                InputBlock.TypingGame = false;
                Check("tool camera unblocked initially", !InputBlock.ToolCameraBlocked);
                InputBlock.TypingGame = true;
                Check("tool camera blocked when TypingGame=true", InputBlock.ToolCameraBlocked);
                InputBlock.TypingGame = false;

                // 2) Shop PlotIndoorSize + PackageIndoorSize on real data
                VerifyShopPlotIndoorSize();

                // 3) BannerAction key 0x19 + captions
                VerifyBannerAction();

                // 4) SmartPush StateAutoInteraction (0x39)
                VerifySmartPushAutoInteraction();

                // 5) PlayArcade mode 0 HUD hiding + mode 14 flag 0x200 (shot before)
                Shot("arcade_before.png");
                var onArcade = typeof(HudScene).GetMethod("OnPlayArcade", Any);
                var startMsg = new PlayArcadeMessage(PlayArcadeMessage.Start, 1, 0, null, 0, 0, 0, 0, 0, 0, null, 0, false);
                onArcade?.Invoke(hud, new object[] { startMsg });
                wait = 8;
                stage = 2;
                break;

            case 2:
                Shot("arcade_started.png");
                var playerInfo = typeof(HudScene).GetField("playerInfo", Any)?.GetValue(hud) as MainPlayerInfoController;
                var targetBar = typeof(HudScene).GetField("targetBar", Any)?.GetValue(hud) as Control;
                var killCount = typeof(HudScene).GetField("killCount", Any)?.GetValue(hud) as Control;
                var nameTag = typeof(HudScene).GetField("playerNameTag", Any)?.GetValue(hud) as PlayerNameTag;
                bool nameTagArcadeHidden = (bool)(typeof(PlayerNameTag).GetField("arcadeHidden", Any)?.GetValue(nameTag) ?? false);

                Check("PlayArcade mode 0 hides damage layer 8", !MovieLayerHost.Layers.IsVisible(CommonDepth.Damage));
                Check("PlayArcade mode 0 hides upper HP bar (0x4e3d)", targetBar == null || !targetBar.Visible);
                Check("PlayArcade mode 0 hides kill count (0x4e51)", killCount == null || !killCount.Visible);
                Check("PlayArcade mode 0 sets UIMainPlayerInfo hide mask 2", playerInfo == null || (playerInfo.HideMask & MainPlayerInfoController.ArcadeHideReason) != 0);
                Check("PlayArcade mode 0 hides own PC name tag", nameTag == null || nameTagArcadeHidden);

                var onArcade14 = typeof(HudScene).GetMethod("OnPlayArcade", Any);
                onArcade14?.Invoke(hud, new object[] { new PlayArcadeMessage(PlayArcadeMessage.Input, 0, 0, null, 0, 0, 0, 0, 0, 0, null, 0, false) });
                Check("PlayArcade mode 14 false adds state flag 0x200", (player.StateFlags & PlayArcadeHud.InputLockStateFlag) != 0 && !player.CanAct);

                onArcade14?.Invoke(hud, new object[] { new PlayArcadeMessage(PlayArcadeMessage.Input, 0, 0, null, 0, 0, 0, 0, 0, 0, null, 0, true) });
                Check("PlayArcade mode 14 true clears state flag 0x200", (player.StateFlags & PlayArcadeHud.InputLockStateFlag) == 0 && player.CanAct);

                // Re-lock input via mode 14 and ensure RestorePlayArcadeHud clears both HUD hide and flag 0x200
                onArcade14?.Invoke(hud, new object[] { new PlayArcadeMessage(PlayArcadeMessage.Input, 0, 0, null, 0, 0, 0, 0, 0, 0, null, 0, false) });
                typeof(HudScene).GetMethod("RestorePlayArcadeHud", Any)?.Invoke(hud, null);
                wait = 6;
                stage = 3;
                break;

            case 3:
                Shot("arcade_restored.png");
                var playerInfoAfter = typeof(HudScene).GetField("playerInfo", Any)?.GetValue(hud) as MainPlayerInfoController;
                var killCountAfter = typeof(HudScene).GetField("killCount", Any)?.GetValue(hud) as Control;
                Check("PlayArcade restore re-enables damage layer 8", MovieLayerHost.Layers.IsVisible(CommonDepth.Damage));
                Check("PlayArcade restore clears UIMainPlayerInfo hide mask 2", playerInfoAfter == null || (playerInfoAfter.HideMask & MainPlayerInfoController.ArcadeHideReason) == 0);
                Check("PlayArcade restore shows kill count (0x4e51)", killCountAfter == null || killCountAfter.Visible);
                Check("PlayArcade restore clears mode 14 state flag 0x200", (player.StateFlags & PlayArcadeHud.InputLockStateFlag) == 0 && player.CanAct);
                Finish("all checks ran");
                break;
        }
    }

    void VerifyShopPlotIndoorSize()
    {
        var createShop = typeof(HudScene).GetMethod("CreateShopController", Any);
        var shop = createShop?.Invoke(hud, new object[] { session }) as ShopController;
        if (shop == null) { Fail("CreateShopController returned null"); return; }

        var packs = PackSet.Shared(Settings.DataDir);
        var maps = session.UgcMaps();
        var packages = new UgcMapPackages(packs);

        var plotsBySize = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("ugcmap/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(Path.GetFileNameWithoutExtension(entry), out int id) || id <= 0) continue;
            var g = maps?.GroupOf(id, 1);
            if (g == null || string.IsNullOrEmpty(g.IndoorSizeType)) continue;
            plotsBySize.TryAdd(g.IndoorSizeType, id);
        }

        ItemData pkgItem = null;
        string pkgSize = null;
        int matchPlot = 0, mismatchPlot = 0;
        foreach (string entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("exportedugcmap/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string pkgName = Path.GetFileNameWithoutExtension(entry);
            var candidate = new ItemData { Id = 20000001, FunctionName = "UGCMapPackage", FunctionParameter = pkgName };
            candidate.FunctionArgs.Add(pkgName);
            string s = ShopController.ResolvePackageIndoorSize(candidate, packages);
            if (string.IsNullOrEmpty(s)) continue;
            if (plotsBySize.TryGetValue(s, out int m)) { pkgItem = candidate; pkgSize = s; matchPlot = m; break; }
            if (pkgItem == null) { pkgItem = candidate; pkgSize = s; }
        }
        foreach (var kv in plotsBySize)
            if (kv.Key != pkgSize) { mismatchPlot = kv.Value; break; }

        Check("shop found real UGCMapPackage + plot", pkgItem != null && (matchPlot != 0 || mismatchPlot != 0));
        if (pkgItem == null) return;

        if (matchPlot != 0)
        {
            session.Home.Apply(new ResponseCubeHomeInfo(1, matchPlot, 0, 0, "", 1, 0, 0, 0), 1, out _);
            Check("shop PlotIndoorSize matches plot (no agreement)", shop.UgcHome().PlotIndoorSize == pkgSize && !shop.NeedsUgcAgreement(pkgItem));
        }

        if (mismatchPlot != 0)
        {
            session.Home.Apply(new ResponseCubeHomeInfo(1, mismatchPlot, 0, 0, "", 1, 0, 0, 0), 1, out _);
            Check("shop PlotIndoorSize flags mismatched plot", shop.UgcHome().PlotIndoorSize != null && shop.UgcHome().PlotIndoorSize != pkgSize && shop.NeedsUgcAgreement(pkgItem));
        }
    }

    void VerifyBannerAction()
    {
        Check("ActionKeyCode(Banner) == 0x19", session.ActionKeyCode(ActionKeyTarget.Banner) == BannerActionState.ActionKey);
        var ba = typeof(LiveSession).GetField("bannerAction", Any)?.GetValue(session) as BannerActionState;
        Check("BannerAction state initialized", ba != null);
        if (ba == null) return;

        Check("BannerAction polls RPS target", ba.Poll(true, true, false, 777, true, BannerState.BannerRps));
        string rpsCap = session.ActionKeyCaption(BannerActionState.ActionKey);
        Check("BannerAction RPS caption non-empty", !string.IsNullOrEmpty(rpsCap));

        Check("BannerAction polls CoupleDance target", ba.Poll(true, true, false, 778, true, BannerState.BannerCoupleDance));
        string danceCap = session.ActionKeyCaption(BannerActionState.ActionKey);
        var hudModel = typeof(HudScene).GetField("hudModel", Any)?.GetValue(hud) as UiModel;
        bool hasDanceKey = !string.IsNullOrEmpty(hudModel?.Tables.Common(BannerActionState.CaptionCoupleDanceKey));
        Check("BannerAction CoupleDance caption matches string table", hasDanceKey ? (!string.IsNullOrEmpty(danceCap) && danceCap != rpsCap) : danceCap == "");
    }

    void VerifySmartPushAutoInteraction()
    {
        var manager = typeof(HudScene).GetField("smartPushManager", Any)?.GetValue(hud) as SmartPushManager;
        var push = typeof(SmartPushManager).GetField("field", Any)?.GetValue(manager) as SmartPushField;
        Check("SmartPushField StartAutoInteraction wired", push?.StartAutoInteraction != null);
        Check("SmartPushField FindNearbyGatheringRecipe wired", push?.FindNearbyGatheringRecipe != null);
        Check("SmartPushField FindNearbyFunctionCubeRecipe wired", push?.FindNearbyFunctionCubeRecipe != null);
        Check("SmartPushField RecipeMaxGatherCount wired", push?.RecipeMaxGatherCount != null);
        if (push?.StartAutoInteraction == null) return;

        var hudModel = typeof(HudScene).GetField("hudModel", Any)?.GetValue(hud) as UiModel;
        int autoPushId = 0;
        if (hudModel != null)
        {
            foreach (var d in hudModel.Tables.SmartPush.All)
                if (d.ActionValue is >= 3 and <= 6) { autoPushId = d.Id; break; }
        }
        Check("SmartPushTable has auto-interaction row", autoPushId != 0);
        if (autoPushId == 0) return;

        push.StartAutoInteraction(autoPushId, 3, 30000001);
        Check("StateAutoInteraction entered (0x39)", session.AutoInteracting && session.OwnCurStateId(false) == AutoInteractionState.StateId);

        session.TickInteract(default, playerMoved: true);
        Check("StateAutoInteraction cancelled on move", !session.AutoInteracting);
    }
}
