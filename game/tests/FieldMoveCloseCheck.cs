using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_move_close.tscn): a field move closes the open dialogs, as the client's world unload does
/// (HandleWorldLoadedMessage result 7, worldservice_1.cpp:3815 -> FUN_141bcf8d0 -> UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150
/// -> CUIService::FUN_141ada610(0x620001d), uiservice.cpp:1141 -> CloseClosableDialogs, uiservice.cpp:1496), and keeps the ones the
/// next entry opens again (FUN_141ad9e50, uiservice.cpp:714-790). On the HUD (offline, 02000001_tw_tria) it opens
/// <list type="bullet">
/// <item>the trigger timer 0x4e95 (as the Trigger packet's timer dialog opens it, HudScene.OnTriggerTimer) and the room timer
/// 0x4e3a (a RoomTimer start of type 1): the always-on field timers;</item>
/// <item>the inventory, the character info, the skill book and the quest log: ordinary windows;</item>
/// <item>the guild battle HUD 0x4ec4 and result 0x4ec7 (flags 0 and 1, neither flag 2), as HudScene.OpenGuildTeam and
/// ShowGuildTeamResult host them; the result's unload sends Pvp 0x68 for a guild battle (vfunc_26 @0x141340bb0);</item>
/// </list>
/// then moves through FieldContents.ServerMove (2000062, then back to 2000001) and checks after each move that every one of them is
/// closed, that the game menu and quest guide are the same open dialogs and a minimap is open, and that no dialog of MovieDialog.Live is still
/// open other than the reopened ones (the offline Tria load opens none), and that each move sent one 0x68. The HUD's own movies (every
/// MovieDialog up before the first open) must each be in the tree after every move, or replaced by a new movie of the same window
/// (the minimap is made per field): a movie the move releases and nothing loads again is gone for the session (the whisper
/// notify 0x4e5e, which FUN_141ad9e50 opens at every field entry, uiservice.cpp:733). The whisper notify must also be loaded
/// and take a whisper after each move. Last the guild dialogs
/// open again and the game scene's leave (HudScene.OnSceneLeft, the SceneChange.SceneLeft handler: UISceneGame::vfunc_49,
/// uiscenegame.cpp:218, runs the same CloseClosableDialogs) must close both and send one more 0x68. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldMoveCloseCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FieldMoveCloseDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class FieldMoveCloseDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly int[] Route = { 2000062, 2000001 };
    HudScene hud;
    int wait, failures;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<(string Name, Func<UiController> Get)> opened = new();
    object minimapSide, gameMenu, questGuideMovie;
    /// <summary>The HUD's own movies before the first open, with their window's controller type.</summary>
    readonly List<(MovieDialog Movie, Type Window)> hudMovies = new();
    /// <summary>The Pvp 0x68 requests the guild result sent.</summary>
    int guildCloses;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    static void Set(object o, string name, object v) => o.GetType().GetField(name, Private)!.SetValue(o, v);
    static void Call(object o, string name, params object[] args)
    {
        foreach (var m in o.GetType().GetMethods(Private))
            if (m.Name == name && m.GetParameters().Length == args.Length) { m.Invoke(o, args); return; }
        throw new MissingMethodException(o.GetType().Name, name);
    }
    static bool IsDialog(UiController c) => typeof(UiController).GetProperty("IsDialogEntity", Private)?.GetValue(c) is true;
    static bool Reopened(UiController c) => c.GetType().GetProperty("ReopenedAtFieldEnter")?.GetValue(c) is true;
    void Fail(string what) { failures++; GD.Print("field move close: FAIL " + what); }

    bool Settled() => Field.LoadComplete && GetTree().GetFirstNodeInGroup(FieldContents.Group) is FieldContents { Portals: not null };

    enum Phase { Hud, Opening, Moving, SceneLeaveOpening, SceneLeft }
    Phase phase;
    int moves;

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 480_000) { Fail($"timed out in {phase}, move {moves}"); Finish(); return; }
        if (phase == Phase.Hud)
        {
            if (GetTree().CurrentScene is not HudScene h || !Settled()) return;
            if (++wait < 30) return;
            hud = h; wait = 0;
            minimapSide = Get(hud, "minimapSide"); gameMenu = Get(hud, "gameMenu"); questGuideMovie = Get(hud, "questGuide");
            if (minimapSide == null || gameMenu == null || questGuideMovie == null) Fail("the base HUD (minimap, game menu, quest guide) is not up");
            foreach (var m in Movies()) hudMovies.Add((m, m.Host.Controller.GetType()));
            GD.Print($"field move close: {hudMovies.Count} HUD movies before the moves");
            if (Get(hud, "whisperNotify") is not WhisperNotifyController { Loaded: true }) Fail("the whisper notify is not loaded on the HUD");
            OpenAll();
            phase = Phase.Opening;
            return;
        }
        if (hud == null || !IsInstanceValid(hud)) { Fail("the HUD was freed"); Finish(); return; }
        if (phase == Phase.SceneLeaveOpening)
        {
            if (++wait < 30) return;
            wait = 0;
            foreach (var (name, get) in opened)
                if (get() is not { IsClosed: false }) Fail($"{name} did not open before the scene leave");
            int before = guildCloses;
            // the handler the live HUD hangs on SceneChange.SceneLeft (HudScene.WatchParty; offline there is no party book to hang it)
            typeof(HudScene).GetMethod("OnSceneLeft", Private)!.Invoke(hud, null);
            foreach (var (name, get) in opened)
                if (get() is { IsClosed: false }) Fail($"scene leave: {name} is still open");
            if (guildCloses != before + 1) Fail($"scene leave: the guild result sent {guildCloses - before} Pvp 0x68, not 1");
            GD.Print($"field move close: scene leave: guild 0x68 sent {guildCloses - before}");
            phase = Phase.SceneLeft;
            return;
        }
        if (phase == Phase.SceneLeft) { Finish(); return; }
        if (phase == Phase.Opening)
        {
            // the movies load over a few frames; then every window must report open before the move
            if (++wait < 30) return;
            wait = 0;
            foreach (var (name, get) in opened)
                if (get() is not { IsClosed: false }) Fail($"{name} did not open before move {moves + 1}");
            GD.Print("field move close: open before the move: " + OpenNames());
            GD.Print($"field move close: move {moves + 1} -> {Route[moves]}");
            FieldContents.ServerMove(GetTree(), Route[moves]);
            moves++;
            phase = Phase.Moving;
            return;
        }
        if (!Settled()) { wait = 0; return; }
        if (++wait < 30) return;
        wait = 0;
        Check();
        if (moves == Route.Length)
        {
            opened.Clear();
            OpenGuildDialogs();
            phase = Phase.SceneLeaveOpening;
            return;
        }
        OpenAll();
        phase = Phase.Opening;
    }

    /// <summary>Every MovieDialog in the tree that is not released, with a controller.</summary>
    List<MovieDialog> Movies()
    {
        var all = new List<MovieDialog>();
        void Walk(Node n) { if (n is MovieDialog m && !m.Released && m.Host?.Controller != null) all.Add(m); foreach (var c in n.GetChildren()) Walk(c); }
        Walk(GetTree().Root);
        return all;
    }

    string OpenNames() => string.Join(", ", MovieDialog.Live.Where(c => IsDialog(c) && !c.IsClosed).Select(c => c.GetType().Name).Distinct());

    /// <summary>Opens the swept windows; each opener runs alone, so one that throws fails only itself.</summary>
    void OpenAll()
    {
        opened.Clear();
        Open("trigger timer", OpenTriggerTimer, () => Get(hud, "triggerTimer") as UiController);
        Open("room timer", () =>
        {
            var rt = (RoomTimerManager)Get(hud, "roomTimer");
            rt.Dispatch(new Ms2.Net.Packets.RoomTimerMessage(Ms2.Net.Packets.RoomTimerMessage.Start)
            { Type = Ms2.Net.Packets.RoomTimerMessage.TimerDialog, StartTick = 1, Duration = 600_000 });
        }, () => Get(hud, "timerDialog") as UiController);
        Open("inventory", () => Call(hud, "ToggleInventory"), () => Get(hud, "inventory") as UiController);
        Open("character info", () => Call(hud, "ToggleMyInfo"), () => Get(hud, "myInfo") as UiController);
        Open("skill book", () => Call(hud, "ToggleSkillBook"), () => Get(hud, "skillBook") as UiController);
        Open("quest log", () => Call(hud, "ToggleQuestLog"), () => Get(hud, "questLogSide") as UiController);
        OpenGuildDialogs();
    }

    void OpenGuildDialogs()
    {
        Open("guild battle HUD", OpenGuildTeam, () => Get(hud, "guildTeamMovie") != null ? Get(hud, "guildTeam") as UiController : null);
        Open("guild battle result", OpenGuildResult, () => Get(hud, "guildTeamResultMovie") != null ? Get(hud, "guildTeamResult") as UiController : null);
    }

    /// <summary>HudScene.OpenGuildTeam with an offline controller: HostPvpDialog puts its movie on the HUD's root.</summary>
    void OpenGuildTeam()
    {
        var c = Get(hud, "guildTeam") as PvPGuildTeamDialogController ?? new PvPGuildTeamDialogController();
        Set(hud, "guildTeam", c);
        if (Get(hud, "guildTeamMovie") != null) return;
        Set(hud, "guildTeamMovie", HostPvp(c, m => { if (Get(hud, "guildTeamMovie") == m) Set(hud, "guildTeamMovie", null); }));
    }

    /// <summary>HudScene.GuildTeamResult and ShowGuildTeamResult with a guild battle's result (mode 0) whose sends are counted.</summary>
    void OpenGuildResult()
    {
        var c = Get(hud, "guildTeamResult") as PvPGuildTeamResultDialogController;
        if (c == null)
        {
            c = new PvPGuildTeamResultDialogController
            {
                Tables = ((UiModel)Get(hud, "hudModel")).Tables,
                Send = p => { if (p is Ms2.Net.Packets.PvpRequest { Mode: PvPGuildTeamResultDialogController.CloseRequest }) guildCloses++; },
            };
            c.SetGuildBattleResult(new Ms2.Net.Packets.PvpGuildBattleResult(new Ms2.Net.Packets.PvpResultGuild("a", 1, 3, 4, 5, ""),
                new Ms2.Net.Packets.PvpResultGuild("b", 2, 1, 6, -7, ""), 2));
            Set(hud, "guildTeamResult", c);
        }
        if (Get(hud, "guildTeamResultMovie") != null) return;
        Set(hud, "guildTeamResultMovie", HostPvp(c, m => { if (Get(hud, "guildTeamResultMovie") == m) Set(hud, "guildTeamResultMovie", null); }));
    }

    MovieDialog HostPvp(UiController c, Action<MovieDialog> dropped) =>
        (MovieDialog)typeof(HudScene).GetMethod("HostPvpDialog", Private)!.Invoke(hud, new object[] { c, dropped });

    void Open(string name, Action open, Func<UiController> get)
    {
        try { open(); opened.Add((name, get)); }
        catch (Exception e) { Fail($"{name} could not be opened: {e.GetBaseException().Message}"); }
    }

    /// <summary>HudScene.OnTriggerTimer's open (FUN_141862110 kind 1, a duration above 0) with an offline timer: the controller,
    /// its unload handler and its movie on the HUD's root.</summary>
    void OpenTriggerTimer()
    {
        var c = Get(hud, "triggerTimer") as TriggerTimerDialogController ?? new TriggerTimerDialogController { ServerTick = () => 0, PlayEffect = _ => 0 };
        Set(hud, "triggerTimer", c);
        if (Get(hud, "triggerTimerMovie") != null) return;
        c.Unloaded += (Action)Delegate.CreateDelegate(typeof(Action), hud, typeof(HudScene).GetMethod("TriggerTimerUnloaded", Private)!);
        var movie = new MovieDialog((UiAssets)Get(hud, "assets"), c, (UiModel)Get(hud, "hudModel"), ScreenMode.PixelSize(hud.GetWindow()));
        Set(hud, "triggerTimerMovie", movie);
        ((Control)Get(hud, "uiRoot")).AddChild(movie);
    }

    void Check()
    {
        int n = moves;
        foreach (var (name, get) in opened)
            if (get() is { IsClosed: false }) Fail($"move {n}: {name} is still open");
        if (Get(hud, "triggerTimerMovie") != null) Fail($"move {n}: the trigger timer's movie is still loaded");
        if (Get(hud, "timerDialogMovie") != null) Fail($"move {n}: the room timer's movie is still loaded");
        if (guildCloses != n) Fail($"move {n}: the guild result sent {guildCloses} Pvp 0x68 over {n} moves");
        // the HUD's minimap is made for each field (HudScene.SwapField), which ends as FUN_141ad9e50's reopen of 0x4e29 does
        if (Get(hud, "minimapSide") is not UiController { IsClosed: false }) Fail($"move {n}: no minimap is open after the move");
        if (!ReferenceEquals(Get(hud, "gameMenu"), gameMenu) || ((UiController)gameMenu).IsClosed) Fail($"move {n}: the game menu was not kept");
        if (!ReferenceEquals(Get(hud, "questGuide"), questGuideMovie)) Fail($"move {n}: the quest guide was not kept");
        var left = MovieDialog.Live.Where(c => IsDialog(c) && !c.IsClosed && !Reopened(c)).Select(c => c.GetType().Name).Distinct().ToList();
        GD.Print($"field move close: move {n} to {Get(hud, "xblock")}: open {OpenNames()}");
        GD.Print($"field move close: move {n}: open and not reopened by the entry: {(left.Count == 0 ? "none" : string.Join(", ", left))}");
        // the whole registry, not only the swept windows: a dialog the unload passed by stays open over the move
        if (left.Count > 0) Fail($"move {n}: open over the move and not reopened by the entry: {string.Join(", ", left)}");
        // the HUD's own movies: kept, or loaded again for the new field
        var now = Movies();
        var lost = hudMovies.Where(h => (!IsInstanceValid(h.Movie) || h.Movie.Released) && !now.Any(m => m.Host.Controller.GetType() == h.Window))
            .Select(h => h.Window.Name).Distinct().ToList();
        GD.Print($"field move close: move {n}: HUD movies released and not loaded again: {(lost.Count == 0 ? "none" : string.Join(", ", lost))}");
        if (lost.Count > 0) Fail($"move {n}: HUD movies released by the move and not loaded again: {string.Join(", ", lost)}");
        // UIWhisperNotifyDialog::AddWhisper (@0x141b51e30) does nothing unless its movie is loaded (FUN_1422dc2d0)
        var whisper = Get(hud, "whisperNotify") as WhisperNotifyController;
        long sender = 9_000_000 + n;
        if (whisper is not { Loaded: true }) Fail($"move {n}: the whisper notify is not loaded");
        else
        {
            whisper.AddWhisper(sender, "field move close", "");
            if (whisper.LastCall != "addWhisper" || whisper.LastArgs?[0] as string != sender.ToString(System.Globalization.CultureInfo.InvariantCulture))
                Fail($"move {n}: a whisper did not reach the whisper notify");
        }
    }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"field move close: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
