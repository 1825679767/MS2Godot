using System;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Flow;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// On-display check for web links in chat (res://tests/chat_web_link_check.tscn; needs MS2_SHELL_OPEN_LOG, so nothing
/// opens a real browser): enters the HUD, adds a player's chat line with an address, clicks the address in the chat
/// window's movie and checks that the confirm box shows the site and the whole address, that Cancel, the Enter key and the
/// Escape key open nothing and OK hands the address to the system browser (the shell-open log) once. The box of the longest
/// address that becomes a link stays on the screen. Then the option off draws the line as plain text and a click asks
/// nothing. --out DIR saves the line, the boxes and the line without links. The window size comes from the
/// options file (--options-file). Quits with 0 when all of that holds, else 1.
/// </summary>
public partial class ChatWebLinkCheck : Node
{
    public override void _Ready() => GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ChatWebLinkDriver());
}

public partial class ChatWebLinkDriver : Node
{
    // a top-level name the client's URL ban list (banUrl.xml: .com, .net, .org ... on Korean data) leaves alone, so the
    // address reaches the line as typed on both data sets
    const string Address = "https://guide.example/route?page=2&lang=en";
    string shotDir, openLog;
    int failures;

    void Fail(string msg) { failures++; GD.Print("chat-web-link-check: FAIL " + msg); }
    async System.Threading.Tasks.Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async System.Threading.Tasks.Task<bool> Until(Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    void Shot(string name)
    {
        if (string.IsNullOrEmpty(shotDir)) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(shotDir, name));
    }

    string[] Opened() => File.Exists(openLog) ? File.ReadAllLines(openLog) : Array.Empty<string>();

    static AsTextField FindText(AsDisplayObject o, string text)
    {
        if (o is AsTextField t && t.Text.Contains(text, StringComparison.Ordinal)) return t;
        if (o is AsContainer c) foreach (var k in c.Children) if (FindText(k, text) is { } r) return r;
        return null;
    }

    /// <summary>A left click in the chat window's movie on the middle of the address, as the mouse gives it.</summary>
    bool ClickAddress(MessengerController chat)
    {
        var field = FindText(chat.Host.Player.Root, Address);
        if (field == null) return false;
        var box = field.getCharBoundaries(field.Text.IndexOf(Address, StringComparison.Ordinal) + Address.Length / 2);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        chat.Host.Player.Click(gx, gy);
        return true;
    }

    /// <summary>A key pressed and let go, as the window gives it.</summary>
    async System.Threading.Tasks.Task Press(Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
            await Frames(3);
        }
        await Frames(20);
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--out") shotDir = args[i + 1];
        openLog = TestHooks.Env(Hook.SHELL_OPEN_LOG);
        if (string.IsNullOrEmpty(openLog)) { Done("MS2_SHELL_OPEN_LOG is not set (the check would open a browser)"); return; }
        File.WriteAllText(openLog, "");

        Settings.ChatWebLinks = true;
        var hud = GD.Load<PackedScene>(GameFlow.GameScene).Instantiate<HudScene>();
        GetTree().Root.AddChild(hud);
        if (!await Until(() => HudScene.ChatLog.Windows.Count > 0 && HudScene.ChatLog.Windows[0].Host?.Player != null, 1800))
        {
            Done("HUD did not finish loading");
            return;
        }
        await Frames(45);
        var chat = HudScene.ChatLog.Windows[0];
        GD.Print($"chat-web-link-check: content {GetViewport().GetVisibleRect().Size.X}x{GetViewport().GetVisibleRect().Size.Y}");

        HudScene.ChatLog.OnUserChat(new ChatMessage(11, 201, "FriendAlpha", false, 0, $"the route is on {Address} (second page)", 0, false, 0, "", 0, 0, 0));
        await Frames(20);
        if (!HudScene.ChatLog.Logs.Last().Msg.Contains("event:" + ChatWebLinks.Event, StringComparison.Ordinal)) Fail("the line has no web link");
        Shot("weblink_line.png");

        // a click asks first; Cancel opens nothing
        if (!ClickAddress(chat)) { Done("the address is not drawn in the chat window"); return; }
        if (!await Until(() => MessageBoxQueue.Current() != null, 120)) { Done("a click on the address showed no box"); return; }
        await Frames(20);
        var asked = MessageBoxQueue.Current();
        if (!asked.Msg.Contains(System.Net.WebUtility.HtmlEncode(Address), StringComparison.Ordinal)) Fail($"the box does not show the whole address: '{asked.Msg}'");
        if (!asked.Msg.Contains("Site: guide.example\n", StringComparison.Ordinal)) Fail($"the box does not show the site: '{asked.Msg}'");
        if (Opened().Length != 0) Fail("something opened before the answer");
        Shot("weblink_confirm.png");
        MessageBoxQueue.Layer.OnClick(1, asked.Id, "", null);
        await Frames(20);
        if (!MessageBoxQueue.IsIdle) Fail("Cancel left the box up");
        if (Opened().Length != 0) Fail("Cancel opened the address");

        // Enter leaves the box alone, Escape closes it; neither opens anything
        ClickAddress(chat);
        if (!await Until(() => MessageBoxQueue.Current() != null, 120)) { Done("a click after Cancel showed no box"); return; }
        await Frames(20);
        await Press(Key.Enter);
        if (MessageBoxQueue.IsIdle) Fail("Enter answered the box");
        if (Opened().Length != 0) Fail("Enter opened the address");
        await Press(Key.Escape);
        if (!MessageBoxQueue.IsIdle) Fail("Escape left the box up");
        if (Opened().Length != 0) Fail("Escape opened the address");
        MessageBoxQueue.Clear(0);
        await Frames(5);

        // the longest address, with the longest site
        string longest = "https://" + string.Concat(Enumerable.Repeat(new string('w', 60) + ".", 4)) + "example/";
        longest += new string('W', ChatWebLinks.MaxLength - longest.Length);
        MessageBoxQueue.ShowMessageBox(ChatWebLinks.ConfirmText(ChatWebLinks.Check(longest)), 1, null, "");
        await Frames(30);
        Shot("weblink_longest.png");
        MessageBoxQueue.Clear(0);
        await Frames(20);

        // OK opens it once
        ClickAddress(chat);
        if (!await Until(() => MessageBoxQueue.Current() != null, 120)) { Done("a second click showed no box"); return; }
        await Frames(5);
        MessageBoxQueue.Layer.OnClick(0, MessageBoxQueue.Current().Id, "", null);
        await Frames(20);
        var opened = Opened();
        if (opened.Length != 1 || opened[0] != Address) Fail($"OK opened [{string.Join(", ", opened)}], expected {Address}");

        // the option off: plain text, a click asks nothing
        Settings.ChatWebLinks = false;
        HudScene.ChatLog.SetWebLinks(false);
        await Frames(20);
        if (HudScene.ChatLog.Logs.Last().Msg.Contains(ChatWebLinks.Event, StringComparison.Ordinal)) Fail("the option off kept the link");
        ClickAddress(chat);
        await Frames(30);
        if (!MessageBoxQueue.IsIdle) Fail("a click with the option off showed a box");
        Shot("weblink_off.png");
        Settings.ChatWebLinks = true;
        HudScene.ChatLog.SetWebLinks(true);

        hud.QueueFree();
        await Frames(5);
        Done(null);
    }

    void Done(string fail)
    {
        if (fail != null) Fail(fail);
        GD.Print($"chat-web-link-check: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
