using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_quests.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR; the density and the safe edges come
/// from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the quest journal of a HudScene without a session in its layout for a phone, taken
/// through its states with real presses. Each picture is measured (<see cref="PhoneMeasure"/>): what is not in the middle, not in
/// line, cut, too near or too small fails the check by its name. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneQuestCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneQuestDriver { Name = "PhoneQuestDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneQuestDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int PlayerLevel = 45;
    static readonly string[] EveryButton = { "giveup", "gotoNpc", "gotoDungeon", "gotoReEntry", "gotoDispatch", "partyFind", "partyFindCancel" };

    public Vector2I Wanted;
    readonly List<string> fails = new();
    string shotDir;
    int shot;
    HudScene hud;
    QuestTable table;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone quests FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("questLog");
    QuestDialogController Log => Field<QuestDialogController>("questLogSide");
    PhoneQuestCanvas Canvas => Movie?.View?.Native as PhoneQuestCanvas;
    PhoneQuestWindow Win => Canvas?.Window;
    QuestWindowState Quests => Win.Quests;

    void Button(Vector2 at, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0,
    });
    async Task Move(Vector2 at)
    {
        GetViewport().WarpMouse(at);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = Vector2.One });
        await Frames(2);
    }

    /// <summary>Presses a part of the window where it stands on the screen.</summary>
    async Task Tap(PhoneArea area, string name)
    {
        Win.Settle();
        if (area.Find(name) is not { } p) { Check(false, name + " is not there"); return; }
        var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        var pixel = new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f);
        var at = GetWindow().GetFinalTransform().AffineInverse() * pixel;
        await Move(at);
        Button(at, true); await Frames(2);
        Button(at, false); await Frames(2);
    }

    async Task Look(string name)
    {
        await Move(GetWindow().GetFinalTransform().AffineInverse() * new Vector2(Wanted.X / 2f, Wanted.Y - 1));       // the hand is drawn below the screen, not in the picture
        await Seconds(0.15);
        for (int i = 0; i < 300 && Win.Counting && Win.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var set = Canvas.Set;
        // a unit of the window is a pixel of the screen, and both begin at the same corner
        if (hud.FindChild("PhoneQuestCanvas", true, false) is Node2D canvas && canvas.GetGlobalTransformWithCanvas() is var t
            && (t.Origin.Length() > 0.05f || Math.Abs(t.X.X - 1) > 0.0001f || Math.Abs(t.Y.Y - 1) > 0.0001f))
            Check(false, $"{name}: the window's corner lies at {t.Origin} of the screen, a unit is {t.X.X} by {t.Y.Y} pixels");
        var c = PhoneMeasure.Of(Win, set.Ink, set.Art, image);
        GD.Print($"phone quests {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
        Ticks(name, image);
    }

    /// <summary>A ticked box has a tick that is seen: white on black. An open popup dims what lies under it.</summary>
    void Ticks(string name, Image image)
    {
        foreach (var a in Win.Popup.Hidden ? Win.Areas.Where(a => !a.Hidden) : new[] { Win.Popup })
            foreach (var p in a.Parts.Where(p => !p.Off))
                foreach (var i in p.Icons.Where(i => i.Name.Contains("#export_checkbox")))
                {
                    float light = 0;
                    for (int y = i.Box.Y + i.Box.H / 4; y < i.Box.Bottom - i.Box.H / 4; y++)
                        for (int x = i.Box.X + i.Box.W / 4; x < i.Box.Right - i.Box.W / 4; x++) light = Math.Max(light, image.GetPixel(x, y).Luminance);
                    bool on = i.Name.Contains("selected");
                    ticks += on ? 1 : 0;
                    Check(on ? light > 0.8f : light < 0.4f, $"{name}: the box of {p.Name} is {(on ? "ticked" : "not ticked")}, its lightest pixel has {light:0.00}");
                }
    }
    int ticks;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot-dir") shotDir = args[i + 1];
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone quests: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<Ms2.Ui.UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        CharacterFolder.Shot = new CharacterFolder(1, 2);
        CharacterFolder.Shot.Delete("QuestDialog.xml");
        table = (QuestTable)Call("SessionQuestTable");
        GetViewport().Disable3D = true;
        bool original = Settings.OriginalInventory;
        var touch = Settings.TouchWindows;
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            await Walk();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    async Task Open()
    {
        ulong t = Time.GetTicksUsec();
        Call("OpenQuestLog", 0);
        GD.Print($"phone quests: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        await Seconds(1);
        Check(Movie != null && Log is { IsClosed: false } && Win != null, "the phone's window opens");
    }

    async Task Walk()
    {
        Call("OpenQuestLog", 0); await Frames(5);
        Log.Log.State = QuestShotState.Played(table, PlayerLevel);
        Log.Detail.Buttons = (_, q) => EveryButton.Skip(q.Id % 7).Take(q.Id % 4).ToArray();
        (Log.OpenTab, Log.OpenSubTab) = (0, 1);
        await Open();
        Check(Field<object>("questArt") == null && Field<object>("questArtStarted") == null, "the desktop's journal pictures are made only for its own window");
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        var categories = Win.Areas.First(a => a.Name == "categories");
        for (int t = 0; t < Quests.Tabs; t++)
        {
            await Tap(categories, "category " + t);
            for (int s = 0; s < Quests.SubTabs; s++)
            {
                await Tap(Win.List, "state " + s);
                Check((Quests.Tab, Quests.SubTab) == (t, s), $"category {t} and state {s} open by a tap");
                await Look($"category{t}-state{s}");
                // the first quest, its chapter opened for it
                if (FirstQuest() < 0 && Quests.RowCount > 0 && Quests.Row(0).Renderer == QuestWindowState.ChapterRow) await Tap(Win.List, "chapter " + Quests.Row(0).Chapter);
                int row = FirstQuest();
                if (row < 0) continue;
                await Tap(Win.List, "quest " + Quests.Row(row).Id);
                Check(Quests.Id == Quests.Row(row).Id, "a tap shows the quest");
                await Look($"category{t}-state{s}-quest");
            }
        }
        await Tap(categories, "category 0");
        await Tap(Win.List, "state 1");
        int box = Enumerable.Range(0, Quests.RowCount).FirstOrDefault(i => QuestWindowState.CanCheck(Quests.Row(i)), -1);
        if (box >= 0) { await Tap(Win.List, "track " + Quests.Row(box).Id); await Look("tracked"); }
        await Tap(Win.List, "low levels");
        await Look("filter-says-why");
        await Seconds(3.2);
        await Tap(Win.Bar, "options");
        await Look("options");
        await Tap(Win.Popup, "option 1");
        await Look("options-one-turned");
        Check(ticks > 0, "no ticked box was seen");
        await Tap(Win.Popup, "save options");
        await Tap(Win.List, "state 2");
        Win.List.List.Scroll.Jump(Win.List.List.Scroll.Max); Win.Mark(Win.List);
        await Look("list-end");
        await Edges();

        var picks = Picks().ToList();
        Log.Log.State = new QuestShotState(table, PlayerLevel, picks.Select(p => p.Item2).Distinct());
        await Tap(Win.List, "state 1");
        foreach (var (name, id) in picks)
        {
            Log.SelectQuest(id);
            await Look(name);
            var scroll = Win.Detail.List.Scroll;
            if (scroll.Max > 0) { scroll.Jump(scroll.Max); Win.Mark(Win.Detail); await Look(name + "-end"); }
            if (name != "items" || Win.Detail.List.Parts.LastOrDefault(p => p.Name.StartsWith("reward ")) is not { } item) continue;
            await Tap(Win.Detail, item.Name);
            Check(Win.PopupName == "item", "a tap on a reward shows its details");
            await Look("item");
            Win.Back();
        }
        await Drawn();
        await Search();
        await Tap(Win.Bar, "close");
        await Seconds(0.6);
        Check(Movie == null, "the close button closes it");

        await Open();
        Settings.OriginalInventory = true;
        Call("OpenQuestLog", 0); await Seconds(1);
        Check(Log is { Native: null, IsClosed: false } && Movie?.Host.Child("m_questList") != null, "the original opens over the phone window's journal");
        Settings.OriginalInventory = false;
    }

    /// <summary>A screen that gets other safe edges with the same size: the open journal is laid out for them, and only then.</summary>
    async Task Edges()
    {
        var (open, edges) = (Win, TouchDisplay.TestSafe);
        // a done quest of the first category: a journal that is opened on it would show another list
        if (FirstQuest() < 0) { Win.List.List.Scroll.Jump(0); Win.Mark(Win.List); await Tap(Win.List, "chapter " + Quests.Row(0).Chapter); }
        Quests.PickRow(FirstQuest());
        await Frames(2);
        var shown = (Quests.Tab, Quests.SubTab, Quests.SelectedId, Quests.Id);
        Check(shown is { Tab: 0, SubTab: 2, Id: not 0 } && shown.SelectedId == shown.Id, $"a done quest is selected before the edges change: {shown}");
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1.2);
        Check(Win != null && Win != open && Win.M.SafeLeft > open.M.SafeLeft, "other safe edges lay the open journal out again");
        var now = (Quests.Tab, Quests.SubTab, Quests.SelectedId, Quests.Id);
        Check(now == shown, $"the journal keeps its lists and its quest: {shown} before, {now} after");
        await Look("other-edges");
        open = Win;
        TouchDisplay.TestSafe = new Vector4(TouchDisplay.TestSafe.Z, 0, TouchDisplay.TestSafe.X, 0);
        await Seconds(1.2);
        Check(Win == open, "a device turned upside down keeps the open journal");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
        Check(Win != null && Win != open && Win.M.SafeLeft < open.M.SafeLeft, "the first edges lay it out again");
    }

    /// <summary>Where the first letter of the search's text is really drawn.</summary>
    async Task<Rect2I> FirstLetter()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var box = Win.SearchTextBox;
        int left = int.MaxValue, right = 0, top = int.MaxValue, bottom = 0;
        for (int x = box.X - 2; x < box.Right && (left == int.MaxValue || x < left + Win.SearchTextSize / 3); x++)
            for (int y = box.Y + Win.M.S(8); y < box.Bottom - Win.M.S(8); y++)
                if (image.GetPixel(x, y).Luminance > 0.55f) (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        return left == int.MaxValue ? default : new Rect2I(left, top, right - left + 1, bottom - top + 1);
    }

    void Type(string text)
    {
        foreach (char c in text)
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = (Key)char.ToUpperInvariant(c), PhysicalKeycode = (Key)char.ToUpperInvariant(c), Unicode = down ? c : 0, Pressed = down });
    }

    /// <summary>The search with real taps and keys: every state measured, the typed text where the window draws it.</summary>
    async Task Search()
    {
        Log.Log.State = QuestShotState.Played(table, PlayerLevel);
        await Tap(Win.List, "state 2"); await Tap(Win.List, "state 1");
        int all = Quests.RowCount;
        await Tap(Win.Bar, "open search");
        Check(Win.SearchOpen && Quests.SearchFocused, "a tap on the magnifier opens the field and gives it the keys");
        await Look("search-open");
        var names = Enumerable.Range(0, all).Select(Quests.Row).Where(n => n.Renderer == QuestWindowState.QuestRow).Select(n => Log.QuestName((int)n.Id) ?? n.Label).ToList();
        string word = names.SelectMany(n => n.Split(' ')).Where(w => w.Length is >= 3 and <= 10 && w.All(char.IsLetter)).First(w => names.Count(n => n.Contains(w, StringComparison.OrdinalIgnoreCase)) < names.Count);
        Type(word); await Frames(3);
        Check(Quests.SearchText == word && Quests.RowCount > 0 && Quests.RowCount < all, $"'{word}' typed is '{Quests.SearchText}' and leaves {Quests.RowCount} of {all} rows");
        await Look("search-typed");
        var typing = await FirstLetter();
        double first = Win.List.List.View.Y + 2 * Win.M.Foot;
        GD.Print($"phone quests: the first two rows of a search end at {first / Wanted.Y:P0} of the screen's height");
        Check(first < Wanted.Y * 0.5, "a keyboard over the lower half leaves the field and two rows free");
        Quests.EndSearch(); await Frames(3);
        await Look("search-found");
        var done = await FirstLetter();
        GD.Print($"phone quests: the text's first letter is at {typing} while typed, at {done} after");
        Check((typing.Position - done.Position).Abs() is { X: <= 2, Y: <= 2 } && Math.Abs(typing.Size.Y - done.Size.Y) <= 2, $"the typed text stands where the window writes it: {typing}, {done}");
        await Tap(Win.Bar, "clear search");
        Check(!Win.SearchOpen && Quests.RowCount == all, "the cross brings the list and the bar back");
        await Look("search-shut");
        await Seconds(0.4);      // a second tap in the same place within 0.35 s is not taken
        await Tap(Win.Bar, "open search");
        Type("zzzz"); await Frames(3);
        Check(Quests.NothingFound, "nothing is found");
        await Look("search-nothing");
        Win.Back(); Check(Win.SearchOpen && Quests.SearchText.Length == 0, "the way back empties the field");
        Win.Back(); Check(!Win.SearchOpen && !Quests.SearchFocused, "then shuts it");
        await Frames(3);
        Check(Movie != null, "and the window stays open");
    }

    /// <summary>An open window that nobody touches marks nothing to be drawn.</summary>
    async Task Drawn()
    {
        await Seconds(0.3);
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
    }

    int FirstQuest() => Enumerable.Range(0, Quests.RowCount).FirstOrDefault(i => Quests.Row(i).Renderer == QuestWindowState.QuestRow, -1);

    /// <summary>Quests that show each kind of content: the first of the table with it.</summary>
    IEnumerable<(string, int)> Picks()
    {
        var all = table.Quests.Where(q => table.ChapterText(q.Chapter) != null).OrderBy(q => q.Id).ToList();
        (string, Func<QuestData, bool>)[] kinds =
        {
            ("karma", q => q.Complete.Karma > 0), ("lu", q => q.Complete.Lu > 0), ("guild", q => q.Complete.GuildFund > 0), ("fame", q => q.Complete.UseMainFamePoint > 0),
            ("goals", q => q.Conditions.Count >= 3), ("goal-items", q => q.Conditions.Count >= 2 && q.Conditions.All(c => c.Type == 2)),
        };
        foreach (var (name, has) in kinds) if (all.FirstOrDefault(has) is { } q) yield return (name, q.Id);
        if (all.MaxBy(q => q.Complete.ChoiceRewards.Count) is { } items) yield return ("items", items.Id);
        if (all.MaxBy(q => QuestDetail.QuestStory(Log.Log, q, Log.Detail).Length) is { } story) yield return ("story", story.Id);
        if (all.MaxBy(q => table.QuestTitle(q.Id, false)?.Length ?? 0) is { } named) yield return ("long-name", named.Id);
    }
}
