using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/smart_push_gather_wiring.tscn): verifies live HudScene + LiveSession wiring for
/// SmartPush auto-interaction gather counting (CSmartPushAutoInteraction::vfunc_4, smartpush.cpp:1096-1106) and
/// character-switch mastery cleanup (LiveSession.LeaveCharacter):
/// 1. Real HudScene.SmartPushNotices wires RecipeOf, RecipeName, and sharedGatherCounts = LiveSession.Mastery.Gathering.
/// 2. LiveSession.SmartPushReceived -> HudScene.OnSmartPush for AutoFarming increments Mastery.Gathering even while the
///    nearby Rice Paddy cube is cooling down (State == 1, vfunc_14 has no cooldown/home filter) and shows the recipe name.
/// 3. AutoMining increments Mastery.Gathering even when CanShowGatheringEffect is false (vfunc_14 has no effect filter).
/// 4. Out-of-range (recipe == 0) and value == 0 replies do not pollute Mastery.Gathering.
/// 5. LiveSession.LeaveCharacter clears Mastery.Loaded, Exp, Received, and Gathering in-place without breaking
///    ReferenceEquals with HudScene.SmartPushNotices.GatherCounts.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class SmartPushGatherWiringCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SmartPushGatherWiringDriver());
    }
}

/// <summary>Driver at tree root so it outlives ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class SmartPushGatherWiringDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    LiveSession session;
    int stage, wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    void Finish()
    {
        if (LiveSession.Instance == session && session != null && !session.IsInsideTree())
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        foreach (var f in fails) GD.Print("smart_push_gather_wiring FAIL: " + f);
        GD.Print(fails.Count == 0 ? "smart_push_gather_wiring OK" : $"smart_push_gather_wiring {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready()
    {
        try
        {
            session = new LiveSession();
            typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);
            typeof(LiveSession).GetField("accountId", Private)!.SetValue(session, 777L);
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e)
        {
            fails.Add("setup threw " + e);
            Finish();
        }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            if (stage != 0) return;
            if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return;
            if (++wait < 15) return;
            stage = 1;
            RunChecks(hud);
            Finish();
        }
        catch (Exception e)
        {
            fails.Add("check threw " + e);
            Finish();
        }
    }

    void RunChecks(HudScene hud)
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var hudModel = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)!;
        var field = GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        var hudPlayer = (Player)typeof(HudScene).GetField("player", Private)!.GetValue(hud);
        Check(field != null, "Field was not loaded");
        Check(hudPlayer != null, "HudScene player was not loaded");
        if (field == null || hudPlayer == null) return;

        // Bind field and local player onto LiveSession (as FieldBuilt / TryBindPlayer do on live entry)
        typeof(LiveSession).GetField("triggerField", Private)!.SetValue(session, field);
        typeof(LiveSession).GetField("player", Private)!.SetValue(session, hudPlayer);
        typeof(LiveSession).GetMethod("NewFieldInteractObjects", Private)!.Invoke(session, new object[] { 2000001 });

        var notices = (SmartPushNotices)typeof(HudScene).GetProperty("SmartPushNotices", Private)!.GetValue(hud)!;
        Check(ReferenceEquals(notices.GatherCounts, session.Mastery.Gathering),
            "HudScene.SmartPushNotices.GatherCounts is not ReferenceEquals to LiveSession.Mastery.Gathering");
        Check(notices.RecipeOf != null, "HudScene.SmartPushNotices.RecipeOf is null (live auto-gather never counts)");
        Check(notices.RecipeName != null, "HudScene.SmartPushNotices.RecipeName is null");

        // Place a cooling-down (State == 1) Rice Paddy farming cube at the player's position:
        // CSmartPushAutoFunctionCubeObject::vfunc_14 has no cooldown or HomeOptionRows.CanChange filter.
        const int riceRecipeId = 60000011;
        var g = hudPlayer.GlobalPosition;
        var playerMs2 = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        var riceObj = new ObjectData();
        riceObj.Cube.Enabled = true;
        riceObj.Cube.ControlType = 8;
        riceObj.Cube.StateChangeAction = 1;
        riceObj.Cube.DefaultState = 1;
        riceObj.Cube.RecipeId = riceRecipeId;
        var riceCube = field.Cubes.Cells.Functions.Place(100, 5, riceObj, itemId: 50400191, owner: 777L, playerMs2);
        Check(riceCube.State == 1, $"precondition: test Rice Paddy cube should be cooling down (State=1), got {riceCube.State}");

        // Attach a mining gathering node whose recipe requires mastery > 0 (player has mastery 0, so CanShowGatheringEffect is false):
        // CSmartPushAutoInteractObject::vfunc_14 has no CanShowGatheringEffect filter.
        var interactTable = InteractObjectTable.Shared(packs);
        var miningRow = interactTable.Rows.First(r =>
            r.Type == InteractObjectMessage.KindGathering &&
            r.GatheringRecipeId != 0 &&
            hudModel.Tables.MasteryRecipes.Find(r.GatheringRecipeId) is { Type: 3, RequireMastery: > 0 });
        int miningRecipeId = miningRow.GatheringRecipeId;
        var posMs2 = FieldPortals.ToMs2(hudPlayer.GlobalPosition);
        var raw = new XEntity { Id = "test_mine_1", ModelName = "MS2InteractObject", Name = "obj_test_mine_1" };
        raw.Props["interactID"] = miningRow.Id.ToString();
        raw.Props["Position"] = $"{posMs2.X}, {posMs2.Y}, {posMs2.Z}";
        raw.Props["Rotation"] = "0, 0, 0";
        var flat = new FlatModel { Name = "MS2InteractMesh" };
        flat.Mixins.Add("MS2InteractObject");
        var mineEntity = new FieldEntity { Raw = raw, Flat = flat };
        session.InteractObjects.Attach(new[] { mineEntity });
        Check(session.FindNearbyGatheringRecipeForSmartPush(3) == 0,
            "precondition: vfunc_6 (with CanShowGatheringEffect) should reject locked mining node");

        // Capture MasteryNotice output while keeping HudScene's real handler
        var seenNotices = new List<string>();
        var prevNotice = notices.MasteryNotice;
        notices.MasteryNotice = text => { seenNotices.Add(text); prevNotice?.Invoke(text); };

        var autoFarming = hudModel.Tables.SmartPush.All.First(d => d.Content == "AutoFarming");
        var autoMining = hudModel.Tables.SmartPush.All.First(d => d.Content == "AutoMining");
        var smartPushEvent = (Action<SmartPushMessage>)typeof(LiveSession).GetField("SmartPushReceived", Private)!.GetValue(session);
        Check(smartPushEvent != null, "HudScene did not subscribe OnSmartPush to LiveSession.SmartPushReceived");
        if (smartPushEvent == null) return;

        // 1. AutoFarming reply through real HudScene.OnSmartPush
        smartPushEvent(new SmartPushMessage(Positional: true, X: autoFarming.Id, Y: 4, Mode: 0, StringId: 0));
        int riceCount = session.Mastery.Gathering.GetValueOrDefault(riceRecipeId);
        Check(riceCount == 4, $"AutoFarming positional reply (4) expected Mastery.Gathering[{riceRecipeId}] == 4, got {riceCount}");
        string riceName = hudModel.Tables.MasteryRecipeName(riceRecipeId);
        Check(seenNotices.Count == 1 && !string.IsNullOrEmpty(riceName) && seenNotices[0].Contains(riceName),
            $"AutoFarming MasteryNotice expected recipe name '{riceName}', got [{string.Join(", ", seenNotices)}]");

        // 2. AutoMining reply through real HudScene.OnSmartPush (despite CanShowGatheringEffect == false)
        smartPushEvent(new SmartPushMessage(Positional: true, X: autoMining.Id, Y: 2, Mode: 0, StringId: 0));
        int mineCount = session.Mastery.Gathering.GetValueOrDefault(miningRecipeId);
        Check(mineCount == 2, $"AutoMining positional reply (2) expected Mastery.Gathering[{miningRecipeId}] == 2, got {mineCount}");

        // 3. value <= 0 must not increment
        smartPushEvent(new SmartPushMessage(Positional: true, X: autoFarming.Id, Y: 0, Mode: 0, StringId: 0));
        Check(session.Mastery.Gathering.GetValueOrDefault(riceRecipeId) == 4,
            "AutoFarming reply with value 0 must not change gather count");

        // 4. Out-of-range (recipe == 0) must not pollute GatherCounts[0]
        hudPlayer.GlobalPosition += new Vector3(10_000f, 0f, 0f);
        smartPushEvent(new SmartPushMessage(Positional: true, X: autoFarming.Id, Y: 3, Mode: 0, StringId: 0));
        Check(!session.Mastery.Gathering.ContainsKey(0),
            "Out-of-range AutoFarming reply must not insert key 0 into Mastery.Gathering");
        Check(session.Mastery.Gathering.GetValueOrDefault(riceRecipeId) == 4,
            "Out-of-range AutoFarming reply must not change Rice Paddy count");

        // 5. LeaveCharacter() must clear Mastery (Loaded, Exp, Received, Gathering) in-place
        session.Mastery.Load(new[] { 0, 0, 0, 120, 0, 0, 240 });
        session.Mastery.MarkReceived(999);
        Check(session.Mastery.Loaded && session.Mastery.Get(6) == 240 && session.Mastery.Gathering.Count == 2,
            "precondition: Mastery should be populated before LeaveCharacter");
        typeof(LiveSession).GetMethod("LeaveCharacter", Private)!.Invoke(session, null);
        Check(!session.Mastery.Loaded, "LeaveCharacter() did not reset Mastery.Loaded");
        Check(session.Mastery.Get(3) == 0 && session.Mastery.Get(6) == 0, "LeaveCharacter() did not clear Mastery.Exp");
        Check(session.Mastery.Received.Count == 0, "LeaveCharacter() did not clear Mastery.Received");
        Check(session.Mastery.Gathering.Count == 0, "LeaveCharacter() did not clear Mastery.Gathering");
        Check(ReferenceEquals(notices.GatherCounts, session.Mastery.Gathering),
            "LeaveCharacter() must clear Mastery.Gathering in-place (preserving ReferenceEquals)");
    }
}
