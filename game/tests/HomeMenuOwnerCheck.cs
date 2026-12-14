using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/home_menu_owner.tscn): the game menu's home button in the own house. UpdateContractAndHomeMenu
/// (uigamemenudialog.cpp:1162-1175) enables it from the cube map's owner and the field's homeReturnable; the client's menu loads
/// after LoadUgcMap, here it is up before it, with the owner 0 from the field reset. So the UGC map event has to refresh the entry:
/// owner 0 (not the own account): enabled; LoadUgcMap names the own account: disabled; another account's house: enabled.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class HomeMenuOwnerCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new HomeMenuOwnerDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class HomeMenuOwnerDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Own = 7001, Other = 7002;
    const int HomeField = 62000000;
    LiveSession session;
    HudScene hud;
    GameMenuController menu;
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
        foreach (var f in fails) GD.Print("home_menu_owner FAIL: " + f);
        GD.Print(fails.Count == 0 ? "home_menu_owner OK" : $"home_menu_owner {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready()
    {
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    void SetOwner(long owner) => typeof(CubeMapInfo).GetProperty("Owner")!.SetValue(session.CubeMap, owner);

    /// <summary>LiveSession.OnLoadUgcMap's last step, after FieldEntry.LoadUgcMap gave the owner.</summary>
    void RaiseUgcMapHomeSet() => ((Action)typeof(LiveSession).GetField("UgcMapHomeSet", Private)!.GetValue(session))?.Invoke();

    /// <summary>m_enabled[0x16] (SetMenuEnable): 1 enabled, 0 disabled, -1 never set.</summary>
    int HomeEnabled() => ((Dictionary<int, int>)typeof(GameMenuController).GetField("enabled", Private)!.GetValue(menu)!)
        .TryGetValue(0x16, out int v) ? v : -1;

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            if (stage != 0) return;
            if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
            if (++wait < 30) return;
            hud = h;
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            Check(HomeOptionHost.FieldIsHome(packs, HomeField), $"precondition: field {HomeField} has map type 3 in this data set");
            Check(Ms2.Formats.World.FieldData.FindById(packs, HomeField)?.HomeReturnable == false, "precondition: the home field is not homeReturnable");
            menu = (GameMenuController)typeof(HudScene).GetField("gameMenu", Private)!.GetValue(hud);
            Check(menu != null, "precondition: the game menu is up");
            if (menu == null) { Finish(); return; }
            typeof(LiveSession).GetField("accountId", Private)!.SetValue(session, Own);
            var enter = new ServerEnter { ObjectId = 1, CharacterId = 1, Channel = 1, Wallet = new long[14], UnlockedMaps = Array.Empty<int>(), UnlockedTaxis = Array.Empty<int>() };
            typeof(LiveSession).GetField("entry", Private)!.SetValue(session,
                new GameEntry(enter, null, new RequestFieldEnter(0, HomeField, 0, 0, 0, 0, default, default, 0)));
            Check(session.FieldId == HomeField, "precondition: the session's field is the home field");

            // the menu loaded in the new field before LoadUgcMap: the owner is still 0 (CubeMapInfo.Reset)
            SetOwner(0);
            menu.UpdateHomeMenu();
            Check(HomeEnabled() == 1, $"owner 0 (not the own account) should enable the home button, state {HomeEnabled()}");

            // LoadUgcMap names the own account: the home button of the own house is disabled (homeReturnable false)
            SetOwner(Own);
            RaiseUgcMapHomeSet();
            Check(HomeEnabled() == 0, $"the own house must disable the home button after LoadUgcMap, state {HomeEnabled()}");

            // another account's house: shown
            SetOwner(Other);
            RaiseUgcMapHomeSet();
            Check(HomeEnabled() == 1, $"another account's house must enable the home button, state {HomeEnabled()}");

            SetOwner(Own);
            RaiseUgcMapHomeSet();
            Check(HomeEnabled() == 0, $"back in the own house the home button is disabled again, state {HomeEnabled()}");
            stage = 1;
            Finish();
        }
        catch (Exception e)
        {
            fails.Add($"stage {stage} threw {e}");
            Finish();
        }
    }
}
