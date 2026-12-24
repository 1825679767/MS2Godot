using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Launch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/server_restart.tscn, started by tools/scenes/server-restart.sh, which gives it a profile of its own and
/// waits for the last client): servers with their own game files. MS2_DATA is the common folder, MS2_GMS2_DATA the other server's. Four clients, each
/// one started by the one before it through the real page: the list, the login with the server's own files, the login with the common
/// files again, and the list with a message for a folder that is gone. What each saw goes to user://server-restart-check.txt.
/// With MS2_CHECK_OWN and MS2_CHECK_COMMON ("host:port user file", the password is the file's second line) the two are real servers and
/// the second and third client log in up to the character list.
/// </summary>
public partial class ServerRestartCheck : Node
{
    static string Report => ProjectSettings.GlobalizePath("user://server-restart-check.txt");
    static string ListPath => ProjectSettings.GlobalizePath("user://" + ServerList.DefaultFileName);
    static string Env(string name) => System.Environment.GetEnvironmentVariable(name);
    static readonly string Common = Env("MS2_DATA"), Own = Env("MS2_GMS2_DATA");
    const string Gone = "/nowhere/Data";

    static readonly string[] OwnServer = Env("MS2_CHECK_OWN")?.Split(' ', 3), CommonServer = Env("MS2_CHECK_COMMON")?.Split(' ', 3);
    static string AddressOf(string[] server, string none) => server?[0] ?? none;

    int fails, client;
    bool drives;        // the node that stays while the scenes change

    static void Tell(string line)
    {
        GD.Print("server restart: " + line);
        File.AppendAllText(Report, line + "\n");
    }

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails++;
        Tell($"FAIL client {client}: {what}");
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<T> Reached<T>(Func<T, bool> ready = null) where T : Node
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 600)
        {
            if (GetTree()?.CurrentScene is T at && (ready == null || ready(at))) { await Frames(20); return at; }
            await Frames(1);
        }
        throw new TimeoutException($"no {typeof(T).Name}: {GetTree().CurrentScene?.Name}");
    }

    public override void _Ready()
    {
        if (drives) _ = RunAll(); else GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ServerRestartCheck { drives = true });
    }

    async Task RunAll()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        if (fails > 0) Tell("end: failed"); else if (client == 4) Tell("end: ok"); else return;      // the restart ends this client
        GetTree().Quit(fails > 0 ? 1 : 0);
    }

    async Task Run()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var before = File.Exists(Report) ? File.ReadAllLines(Report) : Array.Empty<string>();
        client = before.Count(l => l.StartsWith("client ", StringComparison.Ordinal)) + 1;
        if (client > 4) { Check(false, "a fifth client: the restart does not end"); return; }
        long pressed = before.LastOrDefault(l => l.StartsWith("pressed ", StringComparison.Ordinal)) is { } at ? long.Parse(at.Split(' ')[1]) : now;
        string dir = RunFiles.Folder;       // waits for the client before
        Tell($"client {client} pid {System.Environment.ProcessId}, {now - pressed} ms after the press");
        if (client > 1)
        {
            string last = before.Last(l => l.StartsWith("client ", StringComparison.Ordinal)).Split(' ')[3].TrimEnd(',');
            Check(!OperatingSystem.IsLinux() || !Directory.Exists("/proc/" + last), "the client before is gone");
            var args = OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()).ToArray();
            Check(args.Count(a => a.StartsWith(ServerStart.Argument, StringComparison.Ordinal)) == 1, "one word in the arguments: " + string.Join(' ', args));
            Check(!args.Any(a => a.Contains(Own) || a.Contains(Gone) || a.Contains("127.0.0.")), "no folder and no server in the arguments");
            Check(Directory.GetFiles(ProjectSettings.GlobalizePath("user://restart")).Length == 0, "the note for this client is used up");
        }
        Check(dir == client switch { 2 => Own, 4 => Gone, _ => null }, "the folder of this run");

        // the start as a player has it, without the questions of the first one
        if (GameOptions.LanguagePickNeeded) GameOptions.ConfirmLanguage(GameOptions.PreselectedLanguage);
        Settings.SaveQuickSetupState(Ms2.Ui.QuickSetupPlan.Done);
        if (client == 1)
        {
            File.Delete(ListPath);
            var list = ServerList.Load(ListPath);
            foreach (var (name, address, files) in new[] { ("Own files", AddressOf(OwnServer, "127.0.0.2:9"), Own), ("Common files", AddressOf(CommonServer, "127.0.0.3:9"), null), ("No files", "127.0.0.4:9", Gone) })
            {
                Check(list.Add(name, address, out string problem), problem);
                list.UseFiles(list.Count - 1, files);
            }
            Check(list.Save(ListPath, out string unsaved), unsaved);
        }
        GetTree().ChangeSceneToFile("res://setup.tscn");
        switch (client)
        {
            case 1: await Connect(await Reached<LauncherScene>(l => l.BackdropDone), "Own files"); break;
            case 2:
            case 3:
                await Reached<LoginScene>();
                Tell($"login of client {client}: {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pressed} ms after the press");
                Check(Settings.DataDir == (client == 2 ? Own : Common), "the loaded files");
                Check(AddressOf(client == 2 ? OwnServer : CommonServer, client == 2 ? "127.0.0.2:9" : "127.0.0.3:9").StartsWith(Net.LiveSession.UsedHost + ":", StringComparison.Ordinal), "the server of the press: " + Net.LiveSession.UsedHost);
                // a channel pinned for the run belongs to the common server (this process only: the next client inherits the pin again)
                if (client == 2) System.Environment.SetEnvironmentVariable(Hook.LIVE_CHANNEL, null);
                if ((client == 2 ? OwnServer : CommonServer) is { } real) await LogIn(real[1], File.ReadAllLines(real[2])[1]);
                if (fails > 0) return;
                GetTree().ChangeSceneToFile(Flow.GameFlow.LauncherScene);
                var page = await Reached<LauncherScene>(l => l.BackdropDone);
                if (client == 2) { await Connect(page, "Common files"); break; }
                await Connect(page, "No files");
                Check(page.Servers.Question == ServerAsk.None && !page.Servers.Leaving && page.Servers.Note.Length > 0, $"a folder that is gone is told here: {page.Servers.Question} {page.Servers.Note}");
                // and one that goes between the look and the next start
                RunFiles.Restart(GetTree(), ServerList.Load(ListPath).Entries[2], Gone);
                break;
            case 4:
                var back = await Reached<LauncherScene>(l => l.BackdropDone);
                Check(Settings.DataDir == Common, "the common files instead");
                Check(back.Servers.Note.Length > 0 && !back.Servers.Note.Contains("nowhere"), "the list says why: " + back.Servers.Note);
                Tell("note: " + back.Servers.Note);
                break;
        }
    }

    async Task LogIn(string user, string password)
    {
        var flow = GetTree().Root.GetNodeOrNull<Flow.GameFlow>("GameFlow");
        var login = (LoginScene)GetTree().CurrentScene;
        for (int i = 0; i < 1200 && (login.Controller.Host?.Entity == null || !Ms2.Ui.Hud.MessageBoxQueue.IsIdle); i++) await Frames(1);
        var c = login.Controller;
        foreach (var (field, text) in new[] { ("m_inputID", user), ("m_inputPW", password) })
            if (c.Host.Get(c.Host.Entity, field) is { } input) c.Host.Set(input, "text", text);
        await Frames(5);
        foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = down });
        for (int i = 0; i < 3000 && flow.Current != Flow.GameFlow.State.Lobby; i++) await Frames(1);
        Check(flow.Current == Flow.GameFlow.State.Lobby, "the login reaches the character list: " + flow.Current + " " + Net.LiveSession.Instance?.LastLoginRefusal?.State);
        Tell($"character list of client {client}");
        await Frames(120);
        using (var picture = GetViewport().GetTexture().GetImage()) picture.SavePng(ProjectSettings.GlobalizePath($"user://characters-{client}.png"));
        Net.LiveSession.Instance?.SendRequestQuitAndDisconnect();
        await Frames(60);
    }

    /// <summary>Two presses on the button when the server is down, as these all are.</summary>
    async Task Connect(LauncherScene page, string name)
    {
        var s = page.Servers;
        s.Choose(Enumerable.Range(0, s.Count).First(i => s.NameOf(i) == name));
        for (int i = 0; i < 600 && s.Pending > 0; i++) await Frames(1);
        Tell($"pressed {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        s.Connect();
        if (s.Question == ServerAsk.Down) s.Yes();
        for (int i = 0; i < 120; i++) await Frames(1);
    }
}
