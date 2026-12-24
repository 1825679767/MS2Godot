using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/touch_hud.tscn, game data) of the HUD's places while the touch controls show (port extension), in the offline
/// field with a full HUD: three tracked quests, a party of four, a boss bar, a cast bar, an open chat, a tutorial bubble and notices.
/// Prints where every part is and which touch button it meets, and checks that no movie shows anything under a button or on another
/// part, for both hands with the menu's icons in either corner; that those icons keep their row, columns and margins there and open
/// their lists inside the safe area; that the tracker's rows and the chat take a finger; that a finger scrolls the chat's lines and
/// the camera stays; that an icon's picture is in the middle of its image; that nothing is allocated; and that every part is exactly
/// at home before the controls come up and after each way they go, windows the player moved too, whose saved places stay.
/// <c>--shot-dir DIR</c> saves pictures, <c>--size WxH</c> sizes the window, <c>--safe L,T,R,B</c> gives a safe area's insets,
/// <c>--inches N</c> the screen's diagonal, <c>--places off</c> leaves every part at home (the check fails then: what it was like
/// without the places), <c>--census on</c> only prints where the HUD movies without a place show (<c>own</c>: just those the HUD
/// holds itself), <c>--pictures none</c> only saves a picture of each of the four layouts, and with names of parts
/// (<c>--pictures Party,Quests</c>) without those, <c>--hide Party,Quests</c> checks the four layouts without them, <c>--part hud</c> or <c>--part layouts</c> runs only the first half or only the four
/// layouts (<c>--part right</c>, <c>left</c>: one hand's), so that they can run side by side; <c>--part quests</c> only checks the
/// quests and the party as one panel in the corner (on a phone's screen), <c>quests-window</c> the panel and the chat behind an open window; <c>--part compact</c> plays the compact controls
/// (<c>--boss NPC</c>: with that boss), <c>compact-places</c> measures them in all four layouts, <c>compact-guests</c> what a field shows for a while beside them (<c>--chat off</c>: with the chat windows),
/// <c>compact-after</c> whether the chat and the tracker come back from a fight; <c>--part field-event</c> opens a field event's entrance
/// and an NPC's side talk beside them; <c>--part state</c> checks what
/// an open menu list, a held buff and a full strip leave behind. Needs <c>--options-file</c> after "--". Quits 0 when all hold, 1 on a failure, 2 without --options-file.
/// </summary>
public partial class TouchHudCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false, places = true, census = false, own = false;
        var size = new Vector2I(1920, 1080);
        string shots = null, safe = null, without = null, hide = null, part = null, chat = null;
        float inches = 0f;
        int boss = 0;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--options-file") optionsFile = true;
            if (args[i] == "--places") places = args[i + 1] != "off";
            if (args[i] == "--census") (census, own) = (args[i + 1] != "off", args[i + 1] == "own");
            if (args[i] == "--shot-dir") shots = args[i + 1];
            if (args[i] == "--safe") safe = args[i + 1];
            if (args[i] == "--pictures") without = args[i + 1];
            if (args[i] == "--hide") hide = args[i + 1];
            if (args[i] == "--part") part = args[i + 1];
            if (args[i] == "--chat") chat = args[i + 1];
            if (args[i] == "--boss") int.TryParse(args[i + 1], out boss);
            if (args[i] == "--inches") float.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out inches);
            if (args[i] == "--size" && args[i + 1].Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h))
                size = new Vector2I(w, h);
        }
        if (!optionsFile)
        {
            GD.Print("touch hud: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        if (inches <= 0f) inches = size.X == 3120 ? 6.7f : size == new Vector2I(2560, 1600) ? 10f : 6.5f;
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", safe);
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", (size.Length() / inches).ToString(System.Globalization.CultureInfo.InvariantCulture));
        GetTree().Root.Size = size;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TouchHudDriver { ShotDir = shots, NoPlaces = !places, Census = census, OwnOnly = own, Without = without, Hide = hide, Part = part, FullChat = chat == "off", Boss = boss, Name = "TouchHudDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class TouchHudDriver : Node, ICastingEventListener
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    public string ShotDir;
    public bool NoPlaces;
    public string Without;      // only pictures, and without these parts
    public string Hide;         // these parts are not there, as where the native short forms take over
    public bool FullChat;       // the chat windows with the compact controls
    public string Part;         // hud, layouts, left or right: only these checks
    readonly List<string> fails = new();
    HudScene hud;
    TouchLayout layout;
    IEnumerator<int> run;
    int ticks, wait;
    ulong until;

    void ICastingEventListener.OnCastingFinished() { }
    void ICastingEventListener.OnCastingCancelled() { }

    void Check(bool ok, string what) { if (!ok) { fails.Add(what); GD.PrintErr("touch hud: " + what); } }
    static void Say(string s) => GD.Print("touch hud: " + s);

    object Get(string field) => typeof(HudScene).GetField(field, Private)!.GetValue(hud);
    void Set(string field, object value) => typeof(HudScene).GetField(field, Private)!.SetValue(hud, value);
    object Call(string method, params object[] a) => typeof(HudScene).GetMethod(method, Private)!.Invoke(hud, a);

    void Shot(string name)
    {
        if (ShotDir == null || DisplayServer.GetName() == "headless") return;
        var size = GetTree().Root.Size;
        string side = System.Environment.GetEnvironmentVariable("MS2_TOUCH_SAFE") is { } s && s.StartsWith("0,0,") && !s.StartsWith("0,0,0") ? "R" : "L";
        string path = $"{ShotDir}/hud-{size.X}x{size.Y}{side}-{name}.png";
        GetViewport().GetTexture().GetImage().SavePng(path);
        Say($"shot {path}");
    }

    /// <summary>Three quests in progress, one of them tracked, unless the command line names others: read before the HUD makes its tracker.</summary>
    public override void _EnterTree() => GetTree().NodeAdded += GiveQuests;
    public override void _ExitTree() => GetTree().NodeAdded -= GiveQuests;

    static void GiveQuests(Node n)
    {
        if (n is HudScene h) typeof(HudScene).GetField("questState", Private)!.SetValue(h, "60:1,2,10001172:1");
    }

    /// <summary>The offline party, unless the command line has it already.</summary>
    void GiveParty()
    {
        if (Get("partyBook") != null) return;
        Set("partyFixture", true);
        Call("WatchParty");
        if (Get("partyMovie") == null) Call("OpenParty");
    }

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; run = Run(); }
            else if (++ticks > 1800) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if ((Without ?? Hide) is { } hidden && Get("touchUp") is true)
            foreach (var part in hidden.Split(','))
                if (Enum.TryParse<TouchHudPart>(part, out var p) && PartMovie(p) is { View: { } view }) view.Visible = false;
        if (NoPlaces && layout != null)
        {
            Call("HomeTouchPlaces", true);
            Set("touchPlaceLayout", layout.Resolved);
            Set("touchPlaceCheck", double.MaxValue);
        }
        npcs?.Process((float)delta);
        if (wait-- > 0 || Time.GetTicksMsec() < until) return;
        try
        {
            if (run.MoveNext()) { wait = run.Current; return; }
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Done();
    }

    void Done()
    {
        SetProcess(false);
        Say(fails.Count == 0 ? "OK" : $"FAIL {fails.Count}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // ---- what the HUD shows ----

    IEnumerable<MovieDialog> Movies(Node n)
    {
        foreach (var k in n.GetChildren())
        {
            if (k is MovieDialog m && MovieDialog.IsViewShown(m) && m.Host?.Entity is AsDisplayObject { EffectivelyVisible: true }) yield return m;
            foreach (var d in Movies(k)) yield return d;
        }
    }

    /// <summary>What a movie shows of an object, in window pixels; a part drawn without a movie has nothing on its clip and says its room itself.</summary>
    static Rect2 OnScreen(MovieDialog m, AsDisplayObject o)
    {
        var b = o is AsContainer c ? c.VisibleBounds() : o.GetBounds(o);
        if (b.IsEmpty && o == m.Host.Entity && o.EffectivelyVisible && m.Host.Controller?.PartHost is { } own) b = own.Area;
        if (b.IsEmpty) return default;
        var (x0, y0) = o.LocalToGlobal(b.X, b.Y);
        var (x1, y1) = o.LocalToGlobal(b.X + b.W, b.Y + b.H);
        var t = m.View.GetGlobalTransformWithCanvas();
        var p = t * new Vector2((float)x0, (float)y0);
        return new Rect2(p, t * new Vector2((float)x1, (float)y1) - p).Abs();
    }

    static bool Meets(Rect2 r, Vector2 at, float radius) =>
        at.DistanceSquaredTo(new Vector2(Mathf.Clamp(at.X, r.Position.X, r.End.X), Mathf.Clamp(at.Y, r.Position.Y, r.End.Y))) < radius * radius;

    void Report(string when)
    {
        foreach (var m in Movies(GetTree().Root))
        {
            var r = OnScreen(m, (AsDisplayObject)m.Host.Entity);
            if (r.Size == Vector2.Zero) continue;
            string hits = "";
            for (var b = TouchButton.None + 1; b < (TouchButton)TouchLayout.Buttons; b++)
                if (layout.Shown(b) && Meets(r, new Vector2(layout.X(b), layout.Y(b)), layout.Radius(b)))
                    hits += $" {b}{(m.View.HitsShapesAt(new Vector2(layout.X(b), layout.Y(b))) ? "!" : "")}";
            Say($"{when} {m.Host.Controller.TypeName} layer {m.TouchLayer} {r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0}{(hits == "" ? "" : " meets" + hits)}");
            if (m.Host.Controller.TypeName is "MainPlayerInfo" or "GameMenuDialog" or "QuestGuideDialog" or "NoticeDialog" && m.Host.Entity is AsContainer c)
                foreach (var k in c.Children)
                    if (k != null && OnScreen(m, k) is { } kr && kr.Size != Vector2.Zero)
                        Say($"{when}    {k.name} {k.Class.Name} {(k.IsVisible ? "" : "hidden ")}at {k.x:0},{k.y:0} {kr.Position.X:0},{kr.Position.Y:0} {kr.Size.X:0}x{kr.Size.Y:0}");
        }
    }

    // ---- the full HUD ----

    void Fill()
    {
        var boss = hud.TargetBar.Track(77001);
        (boss.IsNpc, boss.NpcClass, boss.Tag4, boss.IsBoss) = (true, 4, true, true);
        (boss.Hp, boss.MaxHp, boss.PrevHp, boss.Name, boss.Level, boss.Race) = (7_400_000, 12_000_000, 12_000_000, "Boss", 60, 2);
        hud.TargetBar.Hit(boss, hud.TargetBar.LocalTargetId);
        Buffs();
        for (int i = 1; i <= 40; i++) HudScene.ChatLog.AddSystemLine($"Line {i} of the chat log, long enough to fill a row of the window", 0);
    }

    /// <summary>Five buffs and five debuffs on the own player.</summary>
    void Buffs(int good = 5, int bad = 5)
    {
        int[] left = { good, bad };
        var info = (MainPlayerInfoController)Get("playerInfo");
        info.OwnBuffs ??= (Ms2.Ui.Skills.AdditionalBuffList)Get("ownBuffs");   // only a live session binds it
        var table = ((UiModel)Get("hudModel")).Tables.Additional;
        foreach (uint id in BuffIds())
        {
            if (left[0] + left[1] == 0) break;
            if (table.GetLevel(id, 1) is not { IsHideBuffIcon: false, DurationTick: > 0, Icon.Length: > 0 } level || left[level.IsBuff ? 0 : 1] == 0) continue;
            int had = info.Effects.Keys.Count();
            info.AddCustomBuffEffect((int)id, unchecked((int)(info.OwnBuffs.ServerTick() + 600_000)));
            if (info.Effects.Keys.Count() > had) left[level.IsBuff ? 0 : 1]--;
        }
        Check(left[0] + left[1] == 0, $"{left[0]} buffs and {left[1]} debuffs are missing");
    }

    static IEnumerable<uint> BuffIds()
    {
        foreach (uint from in new uint[] { 10000001, 10100001, 10200001, 10300001, 10400001, 10500001, 10600001, 10700001, 49100001, 50000001, 50001001, 100000001 })
            for (uint i = 0; i < 1000; i++) yield return from + i;
    }

    void Cast()
    {
        if (Get("castingBar") is MovieDialog { Host.Controller: CastingBarController c }) c.StartCasting(this, new CastingParam { Duration = 60000, ShowTime = true, Text = "Casting" });
        else Say("no cast bar");
    }

    void Tutorial()
    {
        uint id = hud.GuideEvent.Strings.Ids.FirstOrDefault(i => hud.GuideEvent.Strings.Text(i).Length is > 60 and < 140);
        hud.GuideEvent.ShowTutorial(1, (int)id, true);
        hud.GuideEvent.ShowSummary(1, (int)id, 60000);
    }

    /// <summary>For a yield: at least this long and a few frames; the places follow what changes inside a part every 1.5 s.</summary>
    int Settle(int ms = 1900) { until = Time.GetTicksMsec() + (ulong)ms; return 6; }

    // ---- what is checked ----

    static readonly TouchHudPart[] Parts = Enum.GetValues<TouchHudPart>().Where(p => p >= TouchHudPart.BossBar && p != TouchHudPart.MenuRow).ToArray();
    MovieDialog PartMovie(TouchHudPart p) => Call("TouchPartMovie", p) as MovieDialog;
    TouchHudPlaces Places => (TouchHudPlaces)Get("touchPlaces");

    /// <summary>The movies of the parts that show, each once.</summary>
    List<MovieDialog> PartMovies() => Parts.Select(PartMovie).Where(m => MovieDialog.IsViewShown(m)
        && m.Host?.Entity is AsDisplayObject { EffectivelyVisible: true }).Distinct().ToList();

    /// <summary>No part has a shape under a button that shows (its middle and two rings of points), nor on another part's shape
    /// (every 6 pixels of the window).</summary>
    void CheckClear(string when)
    {
        var movies = PartMovies();
        int points = 0;
        foreach (var m in movies)
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
            {
                if (!layout.Shown(b)) continue;
                int hits = 0;
                Vector2 first = default;
                for (int i = 0; i < 49; i++, points++)
                {
                    float r = i == 0 ? 0f : i <= 16 ? layout.Radius(b) * .5f : layout.Radius(b) - 1f;
                    var at = new Vector2(layout.X(b), layout.Y(b)) + Vector2.FromAngle(Mathf.Tau * i / 16f + (i > 32 ? .19f : 0f)) * r;
                    if (m.View.HitsShapesAt(at) && !OnlyHitArea(m, at) && hits++ == 0) first = at;
                }
                Check(hits == 0, $"{when}: {m.Host.Controller.TypeName} under {b} at {hits} of 49 points, first {(hits == 0 ? "" : Under(m, first))}");
            }
        // the menu's bottom row: its icons take the finger with an unseen shape over the picture, so its box counts
        if (Places.Width(TouchHudPart.MenuRow) > 0f)
        {
            var row = new Rect2(Places.X(TouchHudPart.MenuRow), Places.Y(TouchHudPart.MenuRow), Places.Width(TouchHudPart.MenuRow), Places.Height(TouchHudPart.MenuRow));
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                Check(!layout.Shown(b) || !Meets(row, new Vector2(layout.X(b), layout.Y(b)), layout.Radius(b)), $"{when}: {b} lies on the menu's bottom icons");
            Say($"{when}: the menu's bottom icons start at {row.Position.Y:0.0}, the large button ends at {layout.Y(TouchButton.Slot1) + layout.Radius(TouchButton.Slot1):0.0}");
        }
        var size = GetTree().Root.Size;
        var on = new Dictionary<(string, string), (int, Vector2)>();
        for (int y = 3; y < size.Y; y += 6)
            for (int x = 3; x < size.X; x += 6)
            {
                MovieDialog first = null;
                foreach (var m in movies)
                {
                    if (!m.View.HitsShapesAt(new Vector2(x, y))) continue;
                    if (m.Host.Controller is MainPlayerInfoController && BesideTheName(m, new Vector2(x, y))) continue;
                    if (QuestGlow(m, new Vector2(x, y))) continue;
                    if (first == null) { first = m; continue; }
                    var key = (first.Host.Controller.TypeName, m.Host.Controller.TypeName);
                    on[key] = on.TryGetValue(key, out var had) ? (had.Item1 + 1, had.Item2) : (1, new Vector2(x, y));
                }
            }
        foreach (var (k, v) in on) Check(false, $"{when}: {k.Item1} and {k.Item2} lie on each other at {v.Item1} points, first {Under(movies.Find(m => m.Host.Controller.TypeName == k.Item1), v.Item2)} and {Under(movies.Find(m => m.Host.Controller.TypeName == k.Item2), v.Item2)}");
        Say($"{when}: {movies.Count} parts, {points} points of the buttons tested, {on.Count} pairs on each other");
    }

    /// <summary>Whether the topmost thing at a point is the unseen shape a menu icon only takes the mouse with: a button of the
    /// controls over its edge hides nothing and gets the finger first. So is the soft end of the quest button's glow.</summary>
    static bool OnlyHitArea(MovieDialog m, Vector2 at) => Under(m, at).Contains("m_hitArea") || QuestGlow(m, at);

    static bool QuestGlow(MovieDialog m, Vector2 at) => m.Host.Controller is GameMenuController && Under(m, at) is var path && path.Contains("m_quest")
        && (path.Contains("effect") || !QuestPicture(m).HasPoint(at));

    /// <summary>The quest button's own picture, without the glow round it.</summary>
    static Rect2 QuestPicture(MovieDialog m)
    {
        if (m.Host.Child("m_quest") is not AsDisplayObject quest) return default;
        var (x, y) = quest.LocalToGlobal(0, 0);
        var place = m.View.GetGlobalTransformWithCanvas();
        return new Rect2(place * new Vector2((float)x, (float)y), new Vector2(HudScene.QuestButtonW, HudScene.QuestButtonH) * place.Scale);
    }

    /// <summary>The own player's name stands in the middle of a wide text field: beside its letters the field shows nothing.</summary>
    static bool BesideTheName(MovieDialog m, Vector2 at)
    {
        if (m.Host.Get(m.Host.Child("m_playerInfo"), "m_tag") is not AsTextField tag) return false;
        var box = OnScreen(m, tag);
        // the field's outermost pixel takes the point although its box, in whole numbers, ends before it
        if (!Under(m, at).EndsWith("m_tag flash.text.TextField") && !(Under(m, at).IndexOf('>') < 0 && box.Grow(2f).HasPoint(at))) return false;
        float half = (float)(tag.textWidth / tag.width) * box.Size.X * .5f + 4f;
        return Mathf.Abs(at.X - box.GetCenter().X) > half;
    }

    /// <summary>A point and the shown objects of a movie whose boxes have it, down to the smallest.</summary>
    static string Under(MovieDialog m, Vector2 at)
    {
        string path = $"{at.X:0},{at.Y:0}";
        for (var c = m.Host.Entity as AsContainer; c != null;)
        {
            AsDisplayObject next = null;
            foreach (var k in c.Children) if (k is { IsVisible: true } && OnScreen(m, k).HasPoint(at)) next = k;
            if (next != null) path += $" > {next.InstanceName ?? "-"} {next.Class.Name}";
            c = next as AsContainer;
        }
        return path;
    }

    /// <summary>Where the parts' movies and the menu's icons are, as text to the thousandth of a pixel.</summary>
    string HomeText()
    {
        var text = new System.Text.StringBuilder();
        foreach (var part in Parts)
        {
            if (PartMovie(part) is not { Player.HostLoader: { } loader, Host.Entity: AsContainer e } || part == TouchHudPart.CastBar) continue;
            var (x, y) = e.LocalToGlobal(0, 0);
            text.Append($"{part} {loader.Matrix.Tx:0.###},{loader.Matrix.Ty:0.###} {x:0.###},{y:0.###}");
            if (part is TouchHudPart.Portrait or TouchHudPart.Buffs) Spots(e, 2, text);
            text.Append('\n');
        }
        return text.ToString();
    }

    static void Spots(AsContainer c, int deep, System.Text.StringBuilder text)
    {
        foreach (var k in c.Children)
        {
            if (k == null) continue;
            text.Append($" {k.Matrix.Tx:0.###},{k.Matrix.Ty:0.###},{k.Matrix.A:0.###},{k.Matrix.D:0.###}");
            if (deep > 1 && k is AsContainer inner) Spots(inner, deep - 1, text);
        }
    }

    void CheckHome(string home, string when)
    {
        string now = HomeText();
        CheckBuffsHome(when);
        // a part made since the start is at home where the client has it
        var first = home.Split('\n').Select(l => l.Split(' ')[0]).ToHashSet();
        now = string.Join('\n', now.Split('\n').Where(l => first.Contains(l.Split(' ')[0]) || !l.Contains(" 0,0 0,0")));
        Check(now == home, $"{when}: not every part is at home\n{string.Join("\n", now.Split('\n').Except(home.Split('\n')))}\nwas\n{string.Join("\n", home.Split('\n').Except(now.Split('\n')))}");
    }

    void Finger(int id, Vector2 at, bool down) =>
        Input.ParseInputEvent(new InputEventScreenTouch { Index = id, Position = GetViewport().GetFinalTransform() * at, Pressed = down });
    void Drag(int id, Vector2 at) => Input.ParseInputEvent(new InputEventScreenDrag { Index = id, Position = GetViewport().GetFinalTransform() * at });
    TouchOwner OwnerAt(Vector2 at) => (TouchOwner)Call("TouchOwnerAt", GetViewport(), at);
    static float Yaw => (float)typeof(Field).GetField("camYaw", Private)!.GetValue(Field.Active)!;

    long Measure(int n)
    {
        var tick = (Action<double>)Delegate.CreateDelegate(typeof(Action<double>), hud, typeof(HudScene).GetMethod("TickTouch", Private)!);
        for (int i = 0; i < 200; i++) tick(1.0 / 60.0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        ulong t = Time.GetTicksUsec();
        for (int i = 0; i < n; i++) tick(1.0 / 60.0);
        ulong took = Time.GetTicksUsec() - t;
        long all = GC.GetAllocatedBytesForCurrentThread() - before;
        Say($"a tick takes {took / (double)n:0.00} us");
        var place = (Action)Delegate.CreateDelegate(typeof(Action), hud, typeof(HudScene).GetMethod("PlaceTouchParts", Private)!);
        var shown = (Func<uint>)Delegate.CreateDelegate(typeof(Func<uint>), hud, typeof(HudScene).GetMethod("TouchPartsShown", Private)!);
        var guide = (QuestGuideController)Get("questGuideSide");
        Cost("a placing round", place);
        Cost("a look at what shows", () => shown());
        Cost("the tracker's rows", () => { _ = guide.ListTop; _ = guide.ListedRows; _ = guide.ListHeight(4); });
        return all;
    }

    static void Cost(string what, Action run)
    {
        for (int i = 0; i < 50; i++) run();
        long before = GC.GetAllocatedBytesForCurrentThread();
        ulong t = Time.GetTicksUsec();
        for (int i = 0; i < 100; i++) run();
        ulong took = Time.GetTicksUsec() - t;
        Say($"{what}: {(GC.GetAllocatedBytesForCurrentThread() - before) / 100.0:0.##} B, {took / 100.0:0.0} us");
    }

    /// <summary>The rows on the tracker's page, their middles.</summary>
    List<Vector2> Rows()
    {
        var rows = new List<Vector2>();
        var m = PartMovie(TouchHudPart.Quests);
        if (m != null && (QuestGuideController)Get("questGuideSide") is { Part: { } part } guide)
            foreach (var row in part.Rows)
                rows.Add(Window(m, part.Root, part.PlaceOf(row)) is var at ? new Vector2(at.GetCenter().X, at.Position.Y + Mathf.Min(at.Size.Y, 20f) * .5f) : default);
        else if (m?.Host.GetSlot(m.Host.Entity, "m_dragContainer") is AsContainer page)
            foreach (var o in page.Children)
                if (o is { EffectivelyVisible: true } d && OnScreen(m, d) is var r && r.Size.Y > 0f && Places.X(TouchHudPart.Quests) is var x)
                    rows.Add(new Vector2(x + Places.Width(TouchHudPart.Quests) * .5f, r.Position.Y + Mathf.Min(r.Size.Y, 20f) * .5f));
        return rows;
    }

    /// <summary>
    /// How far what is visible of a slot's picture is drawn from the middle of its button, in pixels of the screen. A skill's
    /// picture with a badge on the rim is larger than the hexagon, which is in the middle of the image.
    /// </summary>
    void CheckIcons()
    {
        float worst = 0f;
        foreach (var (slot, i) in ((TouchSlot[])Get("touchSlots")).Select((s, i) => (s, i)))
        {
            if (slot.Icon?.GetImage() is not { } image) continue;
            if (image.IsCompressed()) image.Decompress();
            var used = image.GetUsedRect();
            bool badge = !slot.IsItem && (used.Size.X > 46 || used.Size.Y > 52);
            var middle = badge ? new Vector2(.5f, .5f) : ((Vector2)used.Position + (Vector2)used.Size * .5f) / image.GetSize();
            float wide = layout.Radius(slot.IsItem ? TouchButton.Item1 : TouchButton.Slot2) * 1.84f;
            Vector2 art = (middle - new Vector2(.5f, .5f)) * wide, off = art - slot.IconOff * wide;
            float far = Mathf.Max(Mathf.Abs(off.X), Mathf.Abs(off.Y));
            worst = Mathf.Max(worst, far);
            Check(far <= 1f, $"the picture of slot {i + 1} is {off.X:0.0},{off.Y:0.0} px from the middle of its button");
            if (badge || art != Vector2.Zero) Say($"icon {i + 1} {(slot.IsItem ? "item" : "skill")} picture {used}{(badge ? " with a badge" : "")}: {art.X:0.0},{art.Y:0.0} px off in its image, {off.X:0.0},{off.Y:0.0} px on the button");
        }
        Say($"icons: worst {worst:0.0} px from the middle of a button");
    }

    /// <summary>The first line the chat shows.</summary>
    int ChatFirst(MovieDialog chat) => Call("TouchChatWindow", chat) is ChatWindow w ? w.Log.Scroll.First : ((AsTextField)Call("TouchChatLog", chat)).scrollV;

    /// <summary>A phone's own keyboard sends enter and delete as keys: with a field of a window focused they are text, not a player
    /// who went to the keyboard.</summary>
    IEnumerator<int> TypingKeepsTheControls()
    {
        var chat = PartMovie(TouchHudPart.Chat);
        if (ChatField.Of(chat) is not { } field) { Check(false, "the chat has no input"); yield break; }
        chat.Player.SetFocus(field, "mouse");
        yield return 5;
        Check(InputBlock.TextFieldFocused() || As3View.FocusedInputField(out _) != null, "the chat's input is not focused");
        foreach (var k in new[] { Key.Delete, Key.Backspace, Key.A })
        {
            foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
            yield return 5;
            Check(!(bool)Get("touchHidden"), $"{k} in the chat's input hides the controls");
        }
        chat.Player.SetFocus(null, "mouse");
        yield return Settle();
        Check((bool)Get("touchUp"), "the controls are gone after a text");
        Say("typing: the controls stay");
    }

    IEnumerator<int> Run()
    {
        layout = (TouchLayout)Get("touchLayout");
        bool compact = Part is "compact" or "compact-places" or "compact-guests" or "compact-after" or "field-event", panel = Part is "quests" or "quests-left" or "quests-right" or "quests-window";
        TouchControlsDriver.Seed(hud, dash: compact || panel, compact || panel ? TouchLayout.CompactPlaces : TouchLayout.Places);
        Settings.TouchCompactChat = !FullChat && (compact && Part != "compact-after" || panel) ? TouchOptions.Mode.Auto : TouchOptions.Mode.Off;    // off: the chat windows have places among the others
        Settings.TouchCompactControls = compact || panel ? TouchOptions.Mode.Auto : TouchOptions.Mode.Off;
        GiveParty();
        if (compact)
        {
            for (var each = Part switch { "compact" => Compact(), "compact-guests" => CompactGuests(), "compact-after" => CompactAfter(), "field-event" => FieldEvent(), _ => CompactPlaces() }; each.MoveNext();) yield return each.Current;
            yield break;
        }
        Fill();
        yield return Settle();
        Check(PartMovie(TouchHudPart.Party) != null, "the HUD has no party");
        Check(Rows().Count > 0, "the tracker has no quest");
        var saved = MoveAndSave();
        Check(saved.Values.Count(t => t.Length > 0) >= 2, "no window saves its place");
        Get("gameMenu").GetType().GetMethod("MarkDirty")!.Invoke(Get("gameMenu"), null);    // the quests above give the menu one icon more when it is made new
        yield return Settle();
        string home = HomeText();
        menuHome = MenuMiddles();
        MeasureGroundAtHome();
        Check(Parts.All(p => PartMovie(p)?.Player?.HostLoader is not { } l || (l.Matrix.Tx == 0.0 && l.Matrix.Ty == 0.0)), "a part is not at home before the controls come up");
        Shot("off");
        yield return 1;
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();
        Check((bool)Get("touchUp"), "the option on brings nothing up");
        // the other parts keep clear of its room only if it was measured, with a movie or without one
        var boss = PartMovie(TouchHudPart.BossBar);
        Check(boss != null && Places.Width(TouchHudPart.BossBar) > 200f, $"the boss bar takes no room: {PlaceBox(TouchHudPart.BossBar)}");
        Say($"the boss bar has {PlaceBox(TouchHudPart.BossBar)}, {(boss?.Host.Controller.PartHost == null ? "the original" : "drawn without a movie")}");
        if (Without != null)
        {
            for (var each = FourLayouts(picturesOnly: true); each.MoveNext();) yield return each.Current;
            yield break;
        }
        if (panel)
        {
            for (var each = Part == "quests-window" ? PanelBehindWindow() : QuestPanel(home); each.MoveNext();) yield return each.Current;
            yield break;
        }
        if (Part is "layouts" or "left" or "right")
        {
            for (var each = FourLayouts(); each.MoveNext();) yield return each.Current;
            yield return Settle();
            Call("ExitTouch");
            CheckHome(home, "at the scene's end");
            yield break;
        }
        if (Part == "state")
        {
            for (var each = State(home); each.MoveNext();) yield return each.Current;
            yield break;
        }
        CheckSaved(saved, "with the controls up");
        long idle = Measure(2000);
        Check(idle == 0, $"idle, 2000 ticks allocate {idle} B");
        Cast();
        yield return 30;
        Report("full");
        Shot("full");
        CheckClear("full");
        CheckIcons();
        yield return 1;
        if (Census)
        {
            for (var each = TakeCensus(); each.MoveNext();) yield return each.Current;
            yield break;
        }
        if (!NoPlaces)
        {
            for (var each = ComeAndGo(); each.MoveNext();) yield return each.Current;
            for (var each = HeldStill(); each.MoveNext();) yield return each.Current;
            for (var each = FishingFinger(); each.MoveNext();) yield return each.Current;
            for (var each = PopupKeepsTheStick(); each.MoveNext();) yield return each.Current;
            for (var each = Kills("kills"); each.MoveNext();) yield return each.Current;
        }

        // the tracker's rows and the chat's lines under a finger
        // (a phone's own panel stands in for the tracker's rows and has its own check: the window itself is measured here)
        Settings.TouchCompact = TouchOptions.Mode.Off;
        yield return Settle();
        var rows = Rows();
        Check(rows.Count > 0, "the tracker shows no quest");
        foreach (var at in rows) Check(OwnerAt(at) == TouchOwner.Ui, $"a finger on the quest at {at.X:0},{at.Y:0} is the {OwnerAt(at)}'s");
        Say($"tracker: {rows.Count} quests take a finger");
        CheckTrackerEdge(rows);
        Settings.TouchCompact = TouchOptions.Mode.Auto;
        yield return Settle();
        var chat = PartMovie(TouchHudPart.Chat);
        var box = chat != null ? (Rect2)Call("TouchChatLines", chat) : default;
        Check(box.HasArea(), "no chat");
        if (box.HasArea())
        {
            var at = box.GetCenter();
            Check(OwnerAt(at) == TouchOwner.Scroll, $"a finger on the chat's lines is the {OwnerAt(at)}'s");
            float yaw = Yaw;
            int was = ChatFirst(chat);
            Finger(0, at, true);
            yield return 2;
            for (int i = 1; i <= 10; i++) { Drag(0, at + new Vector2(3f * i, box.Size.Y * .04f * i)); yield return 1; }
            int up = ChatFirst(chat);
            for (int i = 10; i >= 0; i--) { Drag(0, at + new Vector2(3f * i, box.Size.Y * .04f * i)); yield return 1; }
            int back = ChatFirst(chat);
            Finger(0, at, false);
            yield return 3;
            Say($"chat: line {was}, dragged down {up}, back {back}");
            Check(up < was, "a finger down the chat does not scroll its lines");
            Check(back == was, "the chat's lines do not come back with the finger");
            Check(Yaw == yaw, "a drag on the chat turns the camera");
        }

        for (var each = TypingKeepsTheControls(); each.MoveNext();) yield return each.Current;

        // each way the controls go
        var key = new InputEventKey { PhysicalKeycode = Key.F13, Keycode = Key.F13, Pressed = true };
        Input.ParseInputEvent(key);
        yield return Settle(300);
        CheckHome(home, "after a key");
        Check(!(bool)Get("touchUp"), "a key leaves the controls up");
        Finger(0, layout.Width * new Vector2(.5f, .25f), true);
        yield return 2;
        Finger(0, layout.Width * new Vector2(.5f, .25f), false);
        yield return Settle();
        Check((bool)Get("touchUp"), "a finger does not bring the controls back");
        CheckClear("back");
        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle(300);
        CheckHome(home, "with the option off");
        CheckSaved(saved, "with the option off");
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();
        if (!NoPlaces && Part != "hud") for (var each = FourLayouts(); each.MoveNext();) yield return each.Current;
        yield return Settle();
        Call("ExitTouch");
        CheckHome(home, "at the scene's end");
        yield return Settle();

        Cast();
        Tutorial();
        Call("ShowReconnectNotify", 1, 5);
        hud.SystemText.ShowMessage("A notice of the field, in one line", SystemTextController.Info, 0);
        Call("OpenAutoRevive", 30000);
        ((Node)Get("uiRoot")).AddChild(new MovieDialog((UiAssets)Get("assets"), new RevivalDialogController(), (UiModel)Get("hudModel"), ScreenMode.PixelSize(GetWindow())));
        yield return 40;
        Report("notes");
        Shot("notes");
        yield return 1;
    }
}
