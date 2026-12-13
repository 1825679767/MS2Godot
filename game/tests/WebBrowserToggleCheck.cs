using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/web_browser_toggle.tscn): the HUD's in-client browser windows over a recording page backend.
/// Opens the HUD (res://ui/hud.tscn) and checks that
/// <list type="bullet">
/// <item>the game menu toggle for 0x4e6a (entries 14 / 36 "maver", key row 400015) opens the web browser and a second toggle closes
/// it and its browser;</item>
/// <item>the community pop-up's link (UIWebBrowserPopup 0x4f40 Navigate(url, 1)) opens the pop-up, which asks for news type 5, and
/// the news reply of type 5 opens browser 5 at the address with the token;</item>
/// <item>without a page backend the toggle opens no window and the maview home goes to the system browser.</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class WebBrowserToggleCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        WebBrowser.Service.SetMaviewUrl("https://maview.invalid");
        WebBrowser.Service.Pages = WebBrowserToggleDriver.Pages;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new WebBrowserToggleDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class WebBrowserToggleDriver : Node
{
    sealed class Recorder : IWebPages
    {
        public readonly List<string> Calls = new();
        public void Open(int id, string page, string token, int windowType) => Calls.Add($"open {id} {page} {token} {windowType}");
        public void Navigate(int id, string url) => Calls.Add($"go {id} {url}");
        public void Command(int id, int kind) => Calls.Add($"cmd {id} {kind}");
        public void SetWindowType(int id, int windowType) => Calls.Add($"type {id} {windowType}");
        public void Show(int id, bool show) => Calls.Add($"show {id} {show}");
        public void Resize(int id, int width, int height) => Calls.Add($"size {id} {width}x{height}");
        public void Close(int id) => Calls.Add($"close {id}");
    }

    internal static readonly IWebPages Pages = new Recorder();
    static List<string> Calls => ((Recorder)Pages).Calls;

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    int step, wait;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<string> failures = new();
    string shellLog;

    static object Get(HudScene hud, string name) =>
        (object)typeof(HudScene).GetField(name, Any)?.GetValue(hud) ?? typeof(HudScene).GetProperty(name, Any)?.GetValue(hud);

    static object Call(HudScene hud, string name, params object[] args) => typeof(HudScene).GetMethod(name, Any)!.Invoke(hud, args);

    static bool Has(string call) => Calls.Contains(call);

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { failures.Add($"timed out at step {step}"); Finish(); return; }
        if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return;
        ++wait;
        switch (step)
        {
            case 0:
                if (wait < 40) return;
                Calls.Clear();
                Call(hud, "GameMenuToggle", WebBrowserDialogController.UiId);
                Next();
                return;
            case 1:
                if (wait < 60) return;
                if (!(bool)Get(hud, "WebBrowserLoaded")) { failures.Add("the 0x4e6a toggle opened no web browser"); Finish(); return; }
                if (!Has("show 0 True")) failures.Add("the opened web browser did not show browser 0: " + string.Join(", ", Calls));
                Calls.Clear();
                Call(hud, "GameMenuToggle", WebBrowserDialogController.UiId);
                Next();
                return;
            case 2:
                if (wait < 30) return;
                if ((bool)Get(hud, "WebBrowserLoaded")) failures.Add("a second 0x4e6a toggle left the web browser open");
                if (!Has("close 0")) failures.Add("the second toggle did not close browser 0: " + string.Join(", ", Calls));
                Calls.Clear();
                Call(hud, "NavigatePopup", "maview:/Rank/Main");
                Next();
                return;
            case 3:
            {
                if (wait < 60) return;
                if (!(bool)Get(hud, "WebPopupLoaded")) { failures.Add("the community link opened no pop-up browser"); Finish(); return; }
                var router = (NewsNotificationRouter)Call(hud, "MakeNewsRouterFor");
                router.Handle(new Ms2.Net.Packets.NewsNotification(0, "tok", true, NewsNotificationRouter.Popup));
                const string open = "open 5 https://maview.invalid/Rank/Main tok 1";
                if (!Has(open)) failures.Add($"news type 5 did not give \"{open}\": " + string.Join(", ", Calls));
                GD.Print("web browser toggle: pop-up calls " + string.Join(", ", Calls));
                ((WebBrowserPopupController)Get(hud, "webPopup")).Close();
                // without a page backend: no window, the maview home goes to the system browser
                WebBrowser.Service.Pages = null;
                shellLog = ProjectSettings.GlobalizePath("user://web-browser-toggle-shell.log");
                System.IO.File.WriteAllText(shellLog, "");
                System.Environment.SetEnvironmentVariable(Hook.SHELL_OPEN_LOG, shellLog);
                Call(hud, "GameMenuToggle", WebBrowserDialogController.UiId);
                Next();
                return;
            }
            case 4:
                if (wait < 30) return;
                if ((bool)Get(hud, "WebBrowserLoaded")) failures.Add("without a page backend the toggle opened the web browser");
                string shell = System.IO.File.ReadAllText(shellLog).Trim();
                if (shell.TrimEnd('/') != "https://maview.invalid") failures.Add($"without a page backend the system browser got \"{shell}\", not the maview home");
                Finish();
                return;
        }
    }

    void Next() { step++; wait = 0; }

    void Finish()
    {
        SetProcess(false);
        GD.Print($"web browser toggle: {(failures.Count == 0 ? "ok" : "FAIL: " + string.Join("; ", failures))}");
        GetTree().Quit(failures.Count == 0 ? 0 : 1);
    }
}
