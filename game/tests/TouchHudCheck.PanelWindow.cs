using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// <c>--part quests-window</c>: the quests in the phone's corner and the phone's chat behind one open window. The screen is dark
/// there and takes no finger: a tap on it, over the open list, over the chat or on the bare ground, changes neither; the back key
/// closes the window first, and what was open behind it is as it was and takes a finger again.
/// </summary>
public partial class TouchHudDriver
{
    /// <summary>The phone's back key, as the system sends it.</summary>
    void Back() => GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest);

    /// <summary>A point of a box, or of the whole screen, that no open window covers and that is none of <paramref name="not"/>.</summary>
    Vector2? DarkPoint(Rect2 box, params Rect2[] not)
    {
        var windows = GetTree().Root.FindChildren("*", "", true, false).OfType<MovieDialog>()
            .Where(m => !m.Released && ViewShown(m) && Ms2.Ui.Touch.TouchRoute.IsWindow(m.TouchLayer)).ToList();
        for (float y = box.Position.Y + 10f; y < box.End.Y; y += 14f)
            for (float x = box.Position.X + 10f; x < box.End.X; x += 14f)
            {
                var at = new Vector2(x, y);
                if (!not.Any(r => r.HasPoint(at)) && !windows.Any(m => m.View.HitsShapesAt(at))) return at;
            }
        return null;
    }

    Rect2 ChatWindow(PhoneChat chat)
    {
        var at = ((MovieDialog)Get("groupMessenger")).View.GetGlobalTransformWithCanvas();
        var r = chat.WindowRect;
        var from = at * new Vector2((float)r.X, (float)r.Y);
        return new Rect2(from, at * new Vector2((float)(r.X + r.W), (float)(r.Y + r.H)) - from);
    }

    /// <summary>The bar itself is on, whether the scene it stands in shows now or not.</summary>
    bool SlotBarShows() => ((MainPlayerInfoController)Get("playerInfo")).SkillBar is Ms2.Avm2.Flash.AsDisplayObject { IsVisible: true };

    static readonly string[] Aside = { "sidePopupMovie", "globalPortalMovie" };

    /// <summary>What comes at the screen's side by itself: a guide with a word, and a field event's entrance.</summary>
    void AsideCome()
    {
        ((SidePopupTalkController)Get("sidePopup")).ShowPopup(new SidePopupTalkParam(0, "", SidePopupTalkController.FieldWarIcon, 60000, "", "", "A guide's word."));
        var portal = (GlobalPortalController)typeof(HudScene).GetMethod("GlobalPortal", Private)!.Invoke(hud, null);
        portal.RetryDelay = () => 0;
        portal.OnPacket(new Ms2.Net.Packets.GlobalPortalPacket.Notice(77, 1, "s_massive_event_message", "", "s_massive_event_portal_name", "", ""));
    }

    void AsideGo()
    {
        ((SidePopupTalkController)Get("sidePopup")).Unload();
        ((GlobalPortalController)Get("globalPortal")).OnPacket(new Ms2.Net.Packets.GlobalPortalPacket.End());
    }

    IEnumerator<int> PanelBehindWindow()
    {
        if (Get("phoneChat") is not PhoneChat chat) { Check(false, "the chat has no phone form"); yield break; }
        Settings.TouchWindows = TouchOptions.Mode.On;       // this computer has no touch screen
        Guide.Missions = null;
        Panel.Restore(false, false);
        GiveMembers(4);
        GiveList(mission: false);
        int traced = 0;
        yield return Settle(500);
        var screen = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size);
        foreach (bool left in new[] { false, true })
        {
            Settings.TouchLeftHanded = left;
            yield return Settle(500);
            // the desktop's skill window, enlarged: a phone has it when the player's UI files lack a part of the phone's own
            Set("skillPhoneBroken", true);
            Call("ToggleSkillBook");
            yield return Settle(1500);
            foreach (int f in CarrySkill($"window-{(left ? "left" : "right")}-desktop-skills")) yield return f;
            Call("ToggleSkillBook");
            yield return Settle(900);
            Set("skillPhoneBroken", false);
            foreach (var (name, toggle, movie) in new[] { ("skills", "ToggleSkillBook", "skillBookMovie"), ("bag", "ToggleInventory", "inventoryMovie") })
                foreach (string behind in new[] { "strip", "list", "chat" })
                {
                    string when = $"window-{(left ? "left" : "right")}-{name}-{behind}";
                    Panel.OpenList(behind == "list");
                    if (behind == "chat") chat.Open(); else chat.Close();
                    yield return Settle(600);
                    string State() => $"list {Panel.Open}, chat {chat.IsOpen}, {Get("compactAt")} {Panel.Now}";
                    string before = State();
                    bool aside = name == "skills" && behind == "strip";
                    if (aside)
                    {
                        AsideCome();
                        yield return Settle(1000);
                        foreach (string m in Aside) Check(Shows(m) != null, $"{when}: {m} is not there before the window opens");
                    }
                    Call(toggle);
                    yield return Settle(1500);
                    if (aside) foreach (string m in Aside) Check(Get(m) is MovieDialog { Folded: true }, $"{when}: {m} lies over the window");
                    Check(PhoneWindows.Covers, $"{when}: the window does not take the screen");
                    Check(!SlotBarShows(), $"{when}: the original bar of slots shows behind the window");
                    Check(State() == before, $"{when}: the window changes what is behind it: {State()}, before {before}");
                    Check(Get("guideEvent") is MovieDialog { Folded: true }, $"{when}: a guide's tip and arrows lie over the window");
                    Shot(when);
                    yield return 1;
                    if (name == "bag" && behind == "strip" && !left)
                    {
                        // laid out again, as with another size of the window
                        var bag = (PhoneBagWindow)Get("phoneBag");
                        bag.State = bag.State with { Search = "a", Typing = true };
                        yield return Settle(300);
                        Call("RelayoutPhoneBag");
                        yield return Settle(1500);
                        var again = Get("phoneBag") as PhoneBagWindow;
                        Check(again != null && again != bag && again.State.Search == "a", $"{when}: laid out again the bag looks for \"{again?.State.Search}\", before \"a\"");
                        if (again != null) { again.SearchTextSet?.Invoke(""); again.SearchChanged(""); }
                        yield return Settle(300);
                    }
                    var own = behind == "chat" ? ChatWindow(chat) : PanelBoxes().Where(b => b.Name == "quests").Select(b => b.Box).FirstOrDefault();
                    var spots = new List<(string, Vector2?)> { ("over it", DarkPoint(own)), ("on the bare ground", DarkPoint(screen, own)) };
                    foreach (var (where, spot) in spots)
                    {
                        if (spot is not { } at) { Say($"{when}: the window leaves nothing free {where}"); continue; }
                        foreach (int f in Tap(at)) yield return f;
                        yield return Settle(300);
                        Say($"{when}: a tap {where} at {at.X:0},{at.Y:0}");
                        Check(State() == before, $"{when}: a tap on the dark {where} makes it {State()}, before {before}");
                        Check(PhoneWindows.Covers, $"{when}: a tap on the dark {where} closes the window");
                        if (behind == "list" && !Panel.Open) { Panel.OpenList(true); yield return Settle(300); }
                        if (behind == "chat" && !chat.IsOpen) { chat.Open(); yield return Settle(300); }
                    }
                    Back();
                    for (int i = 0; i < 300 && (PhoneWindows.Covers || Get(movie) is MovieDialog { Released: false }); i++) yield return 1;
                    yield return 2;
                    Check(Get("guideEvent") is MovieDialog { Folded: var folded } && folded == (behind == "chat"),
                        $"{when}: the window closed, a guide's tip and arrows {(behind == "chat" ? "lie over the open chat" : "stay away")}");
                    Check(!PhoneWindows.Covers && Get(movie) is not MovieDialog { Released: false }, $"{when}: the back key leaves the window");
                    if (aside)
                    {
                        foreach (string m in Aside) Check(Shows(m) != null, $"{when}: {m} is not back with the window closed");
                        AsideGo();
                        yield return Settle(800);
                    }
                    Check(State() == before, $"{when}: the back key closes more than the window: {State()}, before {before}");
                    Check((bool)Get("touchUp") && (bool)Get("compactOn"), $"{when}: the back key puts the controls away");
                    if (!(bool)Get("touchUp")) { foreach (int f in Tap(layout.Width * new Vector2(.5f, .22f))) yield return f; Panel.OpenList(behind == "list"); yield return Settle(300); }
                    if (Get(movie) is MovieDialog { Released: false }) { Call(toggle); yield return Settle(900); }
                    if (behind == "chat") continue;
                    // the finger is the panel's again
                    if (behind == "list")
                    {
                        foreach (int f in Tap(layout.Width * new Vector2(.5f, .22f))) yield return f;
                        yield return Settle(300);
                        Check(!Panel.Open, $"{when}: a tap beside the list leaves it open once the window is gone");
                    }
                    else if (Guide.Part.Strip is { } strip)
                    {
                        var at = QuestTouch(strip).GetCenter();
                        // at once, and down for longer than the windows are left unlooked at (12 frames): the finger stays the strip's
                        foreach (int f in Tap(at, 14)) yield return f;
                        yield return Settle(300);
                        Check(Panel.Open, $"{when}: a tap on the strip does nothing once the window is gone ({tapMs} ms down)");
                        traced++;
                    }
                }
        }
        Check(traced > 0, "no strip was tapped");
        // a member's menu over the open list: a tap beside it closes the menu, and the list stays for the next
        Settings.TouchLeftHanded = false;
        chat.Close();
        Panel.OpenList(true);
        yield return Settle(600);
        if (Panel.Now.Members != CompactMembers.None)
        {
            foreach (int f in Tap(MemberRow(Side.Party.Members.Last(m => !m.Offline).CharacterId.ToString()).GetCenter())) yield return f;
            for (int i = 0; i < 30 && Get("popupMenu") is not PopupMenuController { IsClosed: false }; i++) yield return 5;
            Check(Get("popupMenu") is PopupMenuController { IsClosed: false }, "no menu over the list");
            Check(Panel.Open, "the menu closes the list");
            foreach (int f in Tap(layout.Width * new Vector2(.5f, .22f))) yield return f;
            for (int i = 0; i < 30 && Get("popupMenu") is PopupMenuController { IsClosed: false }; i++) yield return 5;
            Check(Get("popupMenu") is not PopupMenuController { IsClosed: false }, "a tap beside the menu leaves it open");
            Check(Panel.Open, "a tap beside the menu closes the list too");
        }
        Panel.OpenList(false);
        // a talk and a message box: the controls pause, and nothing comes up in their place
        var layers = MovieLayerHost.Layers;
        foreach (var (what, into, back) in new (string, System.Action, System.Action)[] { ("a talk", layers.EnterTalk, layers.LeaveTalk),
            ("a message box", () => MessageBoxQueue.Show(new MessageBoxData(0) { Msg = "Test" }), () => MessageBoxQueue.Clear(0)) })
        {
            into();
            yield return Settle(300);
            Check(!(bool)Get("touchUp") && !SlotBarShows(), $"{what}: the controls {((bool)Get("touchUp") ? "stay up" : "are away")}, the original bar of slots {(SlotBarShows() ? "shows" : "is away")}");
            Shot("bar-" + what.Replace(' ', '-'));
            yield return 1;
            back();
            yield return Settle(500);
            Check((bool)Get("touchUp"), $"{what}: the controls are not up again");
        }
        Settings.TouchWindows = TouchOptions.Mode.Auto;
        yield return Settle(300);
    }

    /// <summary>A skill held in the window, carried onto a round button beside it and let go there is meant for that button's place.</summary>
    IEnumerable<int> CarrySkill(string when)
    {
        string Dragged() => (string)typeof(UiStage).GetField("dragBindId", Private)!.GetValue(hud.UiStage);
        var book = (MovieDialog)Get("skillBookMovie");
        if (book.Host.Controller is not SkillBookTreeController { Native: SkillWindow window }) { Check(false, $"{when}: the skill window is not the native one"); yield break; }
        var free = Skills().Where(b => layout.X(b) > 0f && !book.View.HitsShapesAt(Middle(b))).ToList();
        Check(free.Count > 0, $"{when}: the window leaves no round button free");
        if (free.Count == 0) yield break;
        var b = free[0];
        string from = null, onto = null;
        var drop = hud.UiStage.OutsideSlot;
        for (int i = 0; i < window.SkillCount && string.IsNullOrEmpty(from); i++)
        {
            if (!window.CanPutOnBar(i)) continue;
            var (x, y) = SkillWindow.SkillPlace(window.Skill(i));
            var (sx, sy) = ((AsDisplayObject)book.Host.Entity).LocalToGlobal(x + 37, y + 40);
            var at = book.View.GetGlobalTransformWithCanvas() * new Vector2((float)sx, (float)sy);
            Finger(0, at, true);
            yield return Settle(700);
            for (int k = 1; k <= 4; k++) { Drag(0, at.Lerp(Middle(b), k / 4f)); yield return 2; }
            from = Dragged();
            if (!string.IsNullOrEmpty(from)) hud.UiStage.OutsideSlot = () => onto = drop();
            Finger(0, Middle(b), false);
            yield return 4;
            hud.UiStage.OutsideSlot = drop;
        }
        Say($"{when}: {from} carried onto {b} ends on {onto}");
        Check(onto == MainPlayerInfoController.SlotNameOf(layout.SlotOf((int)b, Reader.Page)), $"{when}: a skill carried onto {b} goes to {onto ?? "no slot"}, from {from ?? "no icon"}");
    }
}
