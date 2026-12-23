using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/dialog_close_in_load.tscn): a window with nothing to show closes itself while it loads, and with
/// Instant window animation it unloads there (UIDialog::vfunc_67, uidialog.cpp:607-616), before the HUD subscribed to its close or
/// kept its movie. For the market's register window of no product, the party search's register window without the search window
/// and the home window outside a home, on the offline HUD: once the frame is over the movie is released and out of the live list,
/// the HUD keeps no movie, and the controller's unload was told once, after one open and after two opens in one frame. A register
/// window that has something to show stays open. The Classic animation closes them at its tween's end. Quits with 0 when all hold,
/// else 1.
/// </summary>
public partial class DialogCloseInLoadCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new DialogCloseInLoadDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class DialogCloseInLoadDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    sealed record Window(string Name, string Movie, string Field, string ControllerField, Action<HudScene> Open);

    static readonly Window[] Windows =
    {
        new("market register", "uimeratmarketregisterdialog", "meratRegisterMovie", "meratRegister", h => h.OpenMeratMarketRegister(1)),
        new("party search register", "uipartysearchregisterdialog", "partySearchRegisterMovie", "partySearchRegister", h => Call(h, "OpenPartySearchRegister")),
        new("home info", "uihomeinfodialog", "homeInfoMovie", "homeInfo", h => Call(h, "OpenHomeInfo")),
    };

    HudScene hud;
    LiveSession session;
    int stage, at, opens = 1, wait, failures, told;
    WindowAnimationMode mode = WindowAnimationMode.Instant;
    UiController watched;
    MovieDialog open;
    readonly ulong startMs = Time.GetTicksMsec();

    static object Call(HudScene h, string method) => typeof(HudScene).GetMethod(method, Any, Type.EmptyTypes)!.Invoke(h, null);
    static object Get(HudScene h, string field) => typeof(HudScene).GetField(field, Any)!.GetValue(h);
    static void Put(HudScene h, string field, object v) => typeof(HudScene).GetField(field, Any)!.SetValue(h, v);

    void Fail(string what) { failures++; GD.Print("dialog close in load: FAIL " + what); }

    static void Collect(Node n, List<MovieDialog> into)
    {
        if (n is MovieDialog m) { into.Add(m); return; }
        foreach (var c in n.GetChildren()) Collect(c, into);
    }

    List<MovieDialog> Shown(string movie)
    {
        var all = new List<MovieDialog>();
        Collect(GetTree().Root, all);
        return all.Where(m => !m.Released && string.Equals(m.Host.Controller.Movie, movie, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    void Finish(string what)
    {
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        if (hud != null) Put(hud, "liveHome", null);
        session?.QueueFree();
        GD.Print("dialog close in load: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Fail("timeout"); Finish($"stage {stage} window {at}"); return; }
        if (wait > 0) { wait--; return; }
        try { Step(); }
        catch (Exception e) { Fail(e.GetBaseException().ToString()); Finish($"stage {stage} window {at}"); }
    }

    void Step()
    {
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h) return;
                hud = h;
                wait = 30;
                stage = 1;
                return;
            case 1:
                session = new LiveSession { Name = "LiveSession" };
                typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
                typeof(LiveSession).GetField("selfObject", Any)!.SetValue(session, 1);     // the home window keeps still until the own player is there
                Put(hud, "liveHome", session);
                if (Get(hud, "partyBook") == null) Put(hud, "partyBook", session.Party);
                var model = (UiModel)Get(hud, "hudModel");
                model.WindowAnimation = () => mode;
                Put(hud, "menuModel", model);
                stage = 2;
                return;
            case 2:                       // open, once or twice in this frame
            {
                if (at == Windows.Length)
                {
                    at = 0;
                    if (mode == WindowAnimationMode.Classic) { stage = 4; mode = WindowAnimationMode.Instant; return; }
                    if (opens == 1) { opens = 2; return; }
                    opens = 1;
                    mode = WindowAnimationMode.Classic;
                    return;
                }
                var w = Windows[at];
                told = 0;
                w.Open(hud);
                watched = (UiController)Get(hud, w.ControllerField);
                watched.Unloaded += Told;
                if (opens == 2) w.Open(hud);
                wait = mode == WindowAnimationMode.Classic ? 60 : 1;
                stage = 3;
                return;
            }
            case 3:                       // the next frames: nothing left of it
            {
                var w = Windows[at];
                string of = $"{w.Name} ({mode}, {opens} opens in the frame)";
                if (!watched.IsClosed) Fail($"{of}: did not close in its load");
                int left = Shown(w.Movie).Count;
                if (left != 0) Fail($"{of}: {left} closed movies stay in the tree");
                if (MovieDialog.Live.Contains(watched)) Fail($"{of}: the closed window is still in the live list");
                if (Get(hud, w.Field) != null) Fail($"{of}: the HUD keeps the closed movie");
                // a controller kept across opens (the party search's) hears of each of its closes, one made per open of its own
                int want = ReferenceEquals(watched, Get(hud, w.ControllerField)) ? opens : 1;
                if (told != want) Fail($"{of}: the unload was told {told} times, not {want}");
                watched.Unloaded -= Told;
                at++;
                stage = 2;
                return;
            }
            case 4:                       // a register window with something to show stays, after one that closed itself in the same frame
            {
                hud.OpenMeratMarketRegister(1);
                var c = hud.OpenMeratMarketRegister();
                if (c == null) { Fail("the register window did not open"); Finish("last window"); return; }
                watched = c;
                open = (MovieDialog)Get(hud, "meratRegisterMovie");
                wait = 5;
                stage = 5;
                return;
            }
            case 5:
                if (watched.IsClosed || !IsInstanceValid(open) || open.Released || Get(hud, "meratRegisterMovie") != open) Fail("the open register window went with the one before it");
                if (Shown(open.Host.Controller.Movie).Count != 1) Fail("not one register window");
                watched.Close();
                wait = 3;
                stage = 6;
                return;
            case 6:
                if (Get(hud, "meratRegisterMovie") != null) Fail("the register window's close left its movie");
                Finish($"{Windows.Length} windows");
                return;
        }
    }

    void Told() => told++;
}
