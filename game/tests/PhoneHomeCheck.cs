using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Touch;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The windows the client opens by itself in the player's own house (home info, home menu, housing points) on a phone: away while
/// the phone's menu is closed, so that the quests, the chat line and the minimap are free, and all there with the menu open. What they
/// then cover is only noted. <c>--size WxH --text 100..150 --shot-dir D</c>.</summary>
public partial class PhoneHomeCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (MailWindowCheck.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TouchMode = TouchOptions.Mode.On;
        TouchDisplay.TestDevice = true;
        Settings.TextSize = int.Parse(MailWindowCheck.Arg("--text") ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneHomeDriver { Name = "PhoneHomeDriver", Wanted = size });
    }
}

public partial class PhoneHomeDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Own = 7001;
    const int HomeField = 62000000;
    public Vector2I Wanted;
    readonly List<string> fails = new();
    LiveSession session;
    HudScene hud;
    string shotDir;

    void Check(bool ok, string what) { if (ok) return; fails.Add(what); GD.Print("phone home FAIL: " + what); }
    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    MovieDialog Movie(string name) => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as MovieDialog;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private).Invoke(hud, args);

    public override void _Ready()
    {
        shotDir = MailWindowCheck.Arg("--shot-dir");
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private).SetValue(session, 1);
        typeof(LiveSession).GetProperty("Instance").SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        if (LiveSession.Instance == session && !session.IsInsideTree())
        {
            typeof(LiveSession).GetProperty("Instance").SetValue(null, null);
            session.Free();
        }
        GD.Print("phone home: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Shot(string name)
    {
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    static readonly string[] Windows = ["homeInfoMovie", "homeMenuMovie", "housingPointMovie"];

    /// <summary>What a window shows, in pixels.</summary>
    static Rect2 Box(MovieDialog m)
    {
        var b = WindowBounds.Shown(m.Host.Controller.ShownPart, m.Player.StageW, m.Player.StageH);
        var t = m.View.GetGlobalTransformWithCanvas();
        var at = t * new Vector2((float)b.X, (float)b.Y);
        return new Rect2(at, t * new Vector2((float)(b.X + b.W), (float)(b.Y + b.H)) - at);
    }

    async Task Open(int what)
    {
        var m = typeof(HudScene).GetMethod("SetTouchOpen", Private);
        m.Invoke(hud, [Enum.ToObject(m.GetParameters()[0].ParameterType, what)]);
        await Frames(40);
    }

    async Task Run()
    {
        for (int i = 0; i < 6000 && (GetTree().CurrentScene is not HudScene || !Field.LoadComplete); i++) await Frames(1);
        hud = GetTree().CurrentScene as HudScene;
        if (hud == null) { Check(false, "no HUD"); return; }
        for (int i = 0; i < 300 && GetViewport().GetVisibleRect().Size != Wanted; i++) await Frames(1);
        await Frames(60);
        typeof(LiveSession).GetField("accountId", Private).SetValue(session, Own);
        var enter = new ServerEnter { ObjectId = 1, CharacterId = 1, Channel = 1, Wallet = new long[14], UnlockedMaps = Array.Empty<int>(), UnlockedTaxis = Array.Empty<int>() };
        typeof(LiveSession).GetField("entry", Private).SetValue(session, new GameEntry(enter, null, new RequestFieldEnter(0, HomeField, 0, 0, 0, 0, default, default, 0)));
        typeof(CubeMapInfo).GetProperty("Owner").SetValue(session.CubeMap, Own);
        typeof(HudScene).GetField("liveHome", Private).SetValue(hud, session);
        Call("OpenHomeInfo");
        Call("OpenHomeMenu");
        Call("OpenHousingPointOnEntry");
        await Frames(90);
        foreach (var name in Windows) Check(Movie(name) != null, name + " did not open");
        // the game start opens the daily missions: a window over all of this
        if ((bool)typeof(HudScene).GetProperty("DailyMissionOpen", Private).GetValue(hud)) Call("ToggleDailyMission");
        await Frames(60);
        foreach (var (open, tag) in new[] { (0, "closed"), (1, "menu"), (2, "map"), (0, "again") })
        {
            await Open(open);
            int now = Convert.ToInt32(typeof(HudScene).GetField("touchOpen", Private).GetValue(hud));
            Check(now == open, $"{tag}: what is open went from {open} to {now} by itself");
            await Shot(tag);
            foreach (var name in Windows)
                if (Movie(name) is { } m) GD.Print($"phone home {tag}: {name} drawn {m.IsVisibleInTree() && !m.Folded} form {m.Phone?.Form} {Box(m)}");
            foreach (var part in Enum.GetValues<TouchHudPart>())
                if (part >= TouchHudPlaces.FirstPlaced && Call("TouchPlaceBox", part) is Rect2 { Size.X: > 0f } r) GD.Print($"phone home {tag}: {part} {r}");
            var screen = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size);
            foreach (var name in Windows)
            {
                if (Movie(name) is not { } m) { Check(false, $"{tag}: {name} is gone"); continue; }
                bool drawn = m.IsVisibleInTree() && !m.Folded;
                Check(drawn == (open == 1), $"{tag}: {name} is {(drawn ? "on the screen" : "away")}");
                if (!drawn || open != 1) continue;
                var box = Box(m);
                Check(screen.Grow(2f).Encloses(box), $"{tag}: {name} {box} is not whole on the screen");
                foreach (var part in Enum.GetValues<TouchHudPart>())
                    if (part >= TouchHudPlaces.FirstPlaced && Call("TouchPlaceBox", part) is Rect2 { Size.X: > 0f } r && r.Intersects(box))
                        GD.Print($"phone home NOTE: {tag}: {name} {box} lies over {part} {r}");     // the PC's places, until they have a page for fingers
            }
        }
        await Again();
    }

    static bool Drawn(MovieDialog m) => m != null && GodotObject.IsInstanceValid(m) && !m.Released && m.IsVisibleInTree() && !m.Folded;
    void Expect(string tag, bool drawn, params string[] names) { foreach (var name in names) Check(Drawn(Movie(name)) == drawn, $"{tag}: {name} is {(drawn ? "away" : "on the screen")}"); }

    /// <summary>What happens to the windows while they are away: they come back with the menu, whole and up to date.</summary>
    async Task Again()
    {
        // the owner's words change while they are away
        const string Words = "Mind the step";
        typeof(CubeMapInfo).GetProperty("Message").SetValue(session.CubeMap, Words);
        Call("OnHomeInfoRefresh", LiveSession.HomeInfoRefresh.Notice);
        await Frames(10);
        Expect("words", false, Windows);
        await Open(1);
        Expect("words", true, Windows);
        Check(Said(Movie("homeInfoMovie").Host.Entity as AsContainer).Any(t => t.Contains(Words)), "words: the new ones show with the menu");
        await Shot("words");

        // opened anew, with the menu open and closed: no frame shows one while the menu is closed
        foreach (int open in new[] { 1, 0 })
        {
            await Open(open);
            Call("OpenHomeInfo");
            Call("OpenHomeMenu");
            bool seen = false;
            for (int i = 0; i < 60; i++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw);
                seen |= Drawn(Movie("homeInfoMovie")) || Drawn(Movie("homeMenuMovie"));
            }
            Check(seen == (open == 1), $"opened anew with {open} open: {(seen ? "seen" : "not seen")}");
            Expect($"opened anew with {open} open", open == 1, Windows);
        }

        // the controls with everything on the screen: nothing is put away there
        var compact = Settings.TouchCompactControls;
        Settings.TouchCompactControls = TouchOptions.Mode.Off;
        await Frames(40);
        Expect("full controls", true, Windows);
        Settings.TouchCompactControls = compact;
        await Frames(40);
        Expect("small controls again", false, Windows);
        Settings.TouchMode = TouchOptions.Mode.Off;
        await Frames(40);
        Expect("no controls", true, Windows);
        Settings.TouchMode = TouchOptions.Mode.On;
        await Frames(40);
        Expect("controls again", false, Windows);

        // the player dies with the menu open, and is up again
        await Open(1);
        var player = ((UiModel)typeof(HudScene).GetField("hudModel", Private).GetValue(hud)).Player;
        player.HpCur = 0;
        await Frames(30);
        player.HpCur = player.HpMax;
        await Open(0);
        await Open(1);
        Expect("after a death", true, Windows);

        // somebody else's house: only the owner's words, by the same rule
        await Open(0);
        typeof(CubeMapInfo).GetProperty("Owner").SetValue(session.CubeMap, Own + 1);
        Call("OpenHomeInfo");
        await Frames(60);
        Expect("a guest", false, "homeInfoMovie");
        await Open(1);
        Expect("a guest", true, "homeInfoMovie");
        await Shot("guest");

        // out of the house with the menu open: the windows go, and the menu's own parts stay
        foreach (var name in new[] { "homeInfo", "homeMenu", "housingPoint" })
            (typeof(HudScene).GetField(name, Private).GetValue(hud) as UiController)?.Close();
        await Frames(40);
        foreach (var name in Windows) Check(!Drawn(Movie(name)), $"left: {name} is still there");
        Expect("left", true, "gameMenuMovie");
        await Open(0);
        Expect("left", false, "gameMenuMovie");
        await GuideLine();
    }

    /// <summary>The guide's line in the middle of the screen (the quest of the first house shows one) and the first-use help have
    /// the same place: the help waits.</summary>
    async Task GuideLine()
    {
        bool Help() => ((Rect2)typeof(HudScene).GetField("touchHelpBox", Private).GetValue(hud)).Size.X > 0f;
        bool read = Settings.TouchHelpRead;
        Settings.TouchHelpRead = false;
        await Frames(10);
        Check(Help(), "guide line: no help before it");
        hud.GuideEvent.ShowSummary(1, 110);
        await Frames(40);
        Check(!Help(), "guide line: the help lies under it");
        await Shot("guideline");
        hud.GuideEvent.HideSummary(1);
        await Frames(10);
        Check(Help(), "guide line: the help is not back after it");
        Settings.TouchHelpRead = read;
    }

    static IEnumerable<string> Said(AsContainer of)
    {
        foreach (var c in of.Children)
            if (c is AsTextField f) yield return f.Text;
            else if (c is AsContainer inner) foreach (string t in Said(inner)) yield return t;
    }
}
