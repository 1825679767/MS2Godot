using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The quest tracker and the party frames drawn natively beside the movies' (res://tests/tracker_party_look.tscn): the offline HUD gets
/// the same quests and members in both modes, at rest and under the mouse, at several window, interface and text sizes.
/// <c>-- --out DIR</c> gets a picture per case (the movie's, ours, the difference). Quits with 1 when more than <c>--allow N</c>
/// pixels (60) of a case differ clearly (<c>--only a,b</c>: the cases whose name starts so), or when a still part keeps running.
/// Needs <c>--party-fixture</c> and a <c>--questlog-state</c>.
/// </summary>
public partial class TrackerPartyLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TrackerPartyLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class TrackerPartyLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    /// <summary>What appears has come to rest after this long.</summary>
    const int Settled = 1500;
    /// <summary>After a change while the list stands: the arrival light runs 1.4 s, and a movie counts frames, so a slow frame makes it longer.</summary>
    const int SettledAfter = 3000;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    QuestGuideController guide;
    PartyController party;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o.GetType().GetField(name, Private)?.GetValue(o);
    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    static bool Asked(string name) => Arg("--only") is not { } only || only.Split(',').Any(name.StartsWith);

    void Fail(string what) { failures++; GD.Print("tracker and party look: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Pass(int ms) { for (ulong from = Time.GetTicksMsec(); Time.GetTicksMsec() - from < (ulong)ms;) await Frames(1); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 380_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started && guide?.PartHost == null) WatchCovers();
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"tracker and party look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MovieDialog Tracker => (MovieDialog)Get(hud, "questGuide");
    MovieDialog Party => (MovieDialog)Get(hud, "partyMovie");

    void Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        if ((guide.PartHost == null) != classic) Fail($"the tracker did not change (original {classic})");
        if ((party.PartHost == null) != classic) Fail($"the party frames did not change (original {classic})");
    }

    /// <summary>The rest of the interface blinks and changes by itself.</summary>
    readonly List<(CanvasItem Item, Color Was)> dimmed = new();
    readonly List<CanvasLayer> hidden = new();
    void Alone(Node own)
    {
        foreach (var (i, c) in dimmed) if (IsInstanceValid(i)) i.Modulate = c;
        foreach (var l in hidden) if (IsInstanceValid(l)) l.Visible = true;
        dimmed.Clear();
        hidden.Clear();
        while (own.GetParent() is { } above && own != hud)
        {
            foreach (var n in above.GetChildren())
                if (n != own && n is CanvasItem item && item.Modulate.A > 0) { dimmed.Add((item, item.Modulate)); item.Modulate = Colors.Transparent; }
                else if (n != own && n is CanvasLayer { Visible: true } layer) { hidden.Add(layer); layer.Visible = false; }
            own = above;
        }
    }

    /// <summary>A part of the dialog's own space on the screen.</summary>
    async Task<Image> Drawn(MovieDialog dialog, Rect2 part)
    {
        Alone(dialog.View);
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        var (x, y) = ((AsDisplayObject)dialog.Host.Entity).LocalToGlobal(0, 0);
        var at = dialog.View.GetGlobalTransformWithCanvas() * new Rect2(part.Position + new Vector2((float)x, (float)y), part.Size);
        var cut = all.GetRegion(new Rect2I((Vector2I)at.Position, (Vector2I)at.Size).Intersection(new Rect2I(Vector2I.Zero, all.GetSize())));
        cut.Convert(Image.Format.Rgb8);
        return cut;
    }

    /// <summary>A line one pixel wide counts apart: a picture's edge at a part of a pixel.</summary>
    static (int Apart, int Lines, Image Picture) Compare(Image a, Image b)
    {
        var size = a.GetSize();
        byte[] p = a.GetData(), q = b.GetData(), d = new byte[p.Length];
        int apart = 0, lines = 0;
        var far = new bool[p.Length / 3 + 1];
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            int m = 0;
            for (int k = 0; k < 3; k++)
            {
                int by = Math.Abs(p[i + k] - q[i + k]);
                m = Math.Max(m, by);
                d[i + k] = (byte)Math.Min(255, by * 4);
            }
            far[i / 3] = m > 16;
        }
        for (int i = 0; i < far.Length - 1; i++)
            if (far[i]) if (i > 0 && far[i - 1] || far[i + 1]) apart++; else lines++;
        using var diff = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, d);
        var sheet = Image.CreateEmpty(size.X * 3 + 8, size.Y, false, Image.Format.Rgb8);
        sheet.Fill(Colors.Magenta);
        var whole = new Rect2I(Vector2I.Zero, size);
        sheet.BlitRect(a, whole, Vector2I.Zero);
        sheet.BlitRect(b, whole, new Vector2I(size.X + 4, 0));
        sheet.BlitRect(diff, whole, new Vector2I(size.X * 2 + 8, 0));
        return (apart, lines, sheet);
    }

    void Judge(string name, Image a, Image b, int more)
    {
        int allow = (int.TryParse(Arg("--allow"), out int n) ? n : 60) + more;
        var (apart, lines, picture) = a.GetSize() == b.GetSize() ? Compare(a, b) : (int.MaxValue, 0, (Image)a.Duplicate());
        GD.Print($"tracker and party look: {name}: {apart} pixels differ clearly, {lines} in lines one pixel wide");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
    }

    /// <summary>The mouse stands at a point of the dialog's own space, or away from it.</summary>
    static void Mouse(MovieDialog dialog, Vector2? at)
    {
        var o = (AsDisplayObject)dialog.Host.Entity;
        var (x, y) = at is { } p ? o.LocalToGlobal(p.X, p.Y) : (2, 2);
        dialog.Player.MouseMove(x, y);
    }

    readonly Dictionary<string, Image> movies = new();

    // ---- the quests

    static object Goals(params (string Text, bool Met)[] goals) =>
        goals.Select(g => (object)new Dictionary<string, object> { ["text"] = g.Text, ["satisfied"] = g.Met ? 1 : 0 }).ToList();

    object Quest(uint id, string icon, string title, object goals, string chapter = "[Epic] Chapter 1", string index = "", string alliance = null, string period = null,
        bool satisfied = false, bool navi = false, bool traced = false, int type = 1, params string[] go)
    {
        var o = new List<(string, object)>
        {
            ("id", id), ("type", type), ("repeat", 0), ("satisfied", satisfied ? 1 : 0), ("progress", 1), ("icon", icon), ("title", title), ("chapterName", chapter),
            ("questIndex", index), ("acceptedDate", (double)id), ("forceRegistGuide", false), ("conditions", goals), ("navi", navi ? 1 : 0), ("tracing", traced ? 1 : 0),
        };
        if (alliance != null) o.Add(("alliance", alliance));
        if (go.Length > 0) o.Add(("gotoButton", go.Cast<object>().ToList()));
        if (period != null) { o.Add(("period", period)); o.Add(("expired", 0)); }
        return guide.Host.Obj(o.ToArray());
    }

    void Build(object mission, bool dungeon, params object[] quests)
    {
        if (guide.Part != null) { guide.Frames.Build(mission, dungeon, quests); return; }
        guide.Host.Invoke("clearAll");
        if (mission != null) guide.Host.Invoke("addMission", mission, dungeon ? "dungeon" : "field");
        guide.Host.Invoke("buildAll", quests.ToList());
    }

    /// <summary>What happens to one quest while the tracker shows, told to the movie or to the frames.</summary>
    void Add(object quest) { if (guide.Part != null) guide.Frames.Add(quest); else guide.Host.Invoke("addEntity", quest); }
    void Update(object quest) { if (guide.Part != null) guide.Frames.Update(quest); else guide.Host.Invoke("updateEntity", quest); }
    void Remove(uint id) { if (guide.Part != null) guide.Frames.Remove(id); else guide.Host.Invoke("removeEntity", id); }

    async Task Quests(string name, Action show, Vector2? mouse = null, bool press = false, int more = 0, Func<bool> rests = null, Action then = null)
    {
        if (!Asked(name)) return;
        foreach (bool classic in new[] { true, false })
        {
            Mode(classic);
            Alone(Tracker.View);     // before the mouse: a part hidden till now does not take it
            await Frames(2);
            Mouse(Tracker, null);
            show();
            await Pass(Settled);
            if (then != null) { then(); await Pass(SettledAfter); }
            if (mouse != null)
            {
                Mouse(Tracker, mouse);
                await Frames(3);
                if (press) Tracker.Player.MouseButton(true, 0);
                await Pass(700);
            }
            var seen = await Drawn(Tracker, new Rect2(-12, -8, 320, 700));
            bool runs = Tracker.View.FindChild("QuestTracker", true, false)?.IsProcessing() == true;
            if (press) { Tracker.Player.MouseButton(false, 0); await Frames(2); }
            if (classic) { movies[name] = seen; continue; }
            if (rests?.Invoke() != false && Tracker.View.FindChild("QuestTracker", true, false) is null) Fail($"{name}: no canvas");
            else if (rests?.Invoke() != false && runs) Fail($"{name}: the still tracker runs every frame");
            Judge(name, movies[name], seen, more);
            seen.Dispose();
            movies[name].Dispose();
        }
    }

    static readonly string[] Covers = { "m_bgBlur", "m_chapterBlur" };
    readonly SortedDictionary<string, float> covers = new(StringComparer.Ordinal);
    int coversSeen;

    /// <summary>A row of the movie has two white boxes over its ground and its bar in every frame of its own art. How much of them shows, each frame
    /// the movie draws the tracker.</summary>
    void WatchCovers()
    {
        void Look(AsDisplayObject o, double alpha)
        {
            alpha = o.IsVisible ? alpha * o.alpha : 0;
            if (Array.IndexOf(Covers, o.name) >= 0)
            {
                coversSeen++;
                covers[o.name] = Math.Max(covers.GetValueOrDefault(o.name), (float)alpha);
            }
            else if (o is AsContainer box) foreach (var c in box.Children) if (c != null) Look(c, alpha);
        }
        if (Tracker is { } movie && movie.Host.Entity is AsDisplayObject top) Look(top, 1);
    }

    /// <summary>Everything that happens to a row in the movie: it comes, is done, is traced, is let go and goes. The native tracker draws no white boxes over a
    /// row, and the picture census leaves them out, because none of this shows them.</summary>
    async Task RowsWithoutCovers()
    {
        if (!Asked("covers")) return;
        Mode(true);
        object one = Goals(("Defeat Snails (3/10)", false)), all = Goals(("Defeat Snails (10/10)", true));
        guide.Host.Invoke("clearAll");
        await Pass(300);
        guide.Host.Invoke("addEntity", Quest(1, "progress", "A quest", one));
        guide.Host.Invoke("addEntity", Quest(2, "epic", "Another", one));
        await Pass(1500);
        guide.Host.Invoke("updateEntity", Quest(1, "progress", "A quest", all));
        await Pass(1500);
        guide.Host.Invoke("updateEntity", Quest(1, "satisfied", "A quest", all, satisfied: true));
        await Pass(3000);
        guide.Host.Invoke("setTracingEntity", 2u, true);
        await Pass(1500);
        guide.Host.Invoke("setTracingEntity", 2u, false);
        await Pass(1500);
        guide.Host.Invoke("removeEntity", 1u);
        await Pass(1500);
        GD.Print($"tracker and party look: covers: seen {coversSeen} times, most of them shown " + string.Join(", ", covers.Select(c => $"{c.Key} {c.Value:0.##}")));
        if (covers.Count != Covers.Length) Fail("covers: the movie's rows have not both boxes");
        foreach (var (name, most) in covers) if (most > 0) Fail($"covers: the movie shows {name}, {most:0.##} of it");
    }

    /// <summary>The cases that hold every kind of text and picture, once more under another setting.</summary>
    /// <remarks><paramref name="rounded"/>: pixels of words that stand one pixel further left or right. A glyph's place is rounded to the
    /// window's pixels, and where it falls between two of them the label's sum and the canvas's go either way; no row or picture moves.</remarks>
    async Task Again(string setting, int rounded = 0)
    {
        object one = Goals(("Defeat Snails (3/10)", false)), more = Goals(("Defeat Snails (10/10)", true), ("Talk to somebody whose name and place are too long to stand in one line of this list", false));
        if (Arg("--part") != "party")
            await Quests(setting + "-quests", () => Build(null, false, Quest(1, "progress", "A quest", one, navi: true),
                Quest(2, "epic", "A quest with a much longer title than one line can hold", more, period: "Until December 31, 23:59", go: "gotoNpc")), new Vector2(150, 90), more: rounded);
        if (Arg("--part") != "tracker") await Members(setting + "-party", () => { }, new Vector2(150, 55));
    }

    /// <summary>The dialogs of a parent in the order they are drawn. One that was replaced keeps its slot until its nodes are freed, so a
    /// dialog's own index moves while a neighbour changes too.</summary>
    static string Order(Node parent) => string.Join(" ", parent.GetChildren().OfType<MovieDialog>().Where(d => !d.Released && !d.IsQueuedForDeletion())
        .Select(d => d.Host?.Controller?.Movie));

    /// <summary>Changed back and forth while they run, the parts keep their place among the HUD's and still take the mouse.</summary>
    async Task Switches()
    {
        if (!Asked("switch")) return;
        foreach (var dialog in new Func<MovieDialog>[] { () => Tracker, () => Party })
        {
            var parent = dialog().GetParent();
            string order = Order(parent);
            for (int turn = 0; turn < 6; turn++)
            {
                Mode(turn % 2 == 0);
                await Frames(4);
                if (dialog().GetParent() != parent || Order(parent) != order) Fail($"switch {turn}: the dialogs stand in the order {Order(parent)}, not {order}");
                var o = (AsDisplayObject)dialog().Host.Entity;
                var (x, y) = o.LocalToGlobal(150, 60);
                if (dialog().Player.MouseTarget(x, y) is not AsDisplayObject under || under is AsStage) Fail($"switch {turn}: {dialog().Name} does not take the mouse");
            }
        }
        GD.Print("tracker and party look: switch: done");
    }

    async Task Trackers()
    {
        guide.TraceQuest = r => { r.BeamYawDeg = 25; r.DistanceText = "128m"; return 0; };
        object one = Goals(("Defeat Snails (3/10)", false)), more = Goals(("Defeat Snails (10/10)", true), ("Talk to somebody whose name and place are too long to stand in one line of this list", false));
        void Plain() => Build(null, false, Quest(1, "progress", "A quest", one, index: "3/8"), Quest(2, "epic", "A quest with a much longer title than one line can hold", more),
            Quest(3, "event", "An event", one, period: "Until December 31, 23:59", go: "gotoNpc"), Quest(4, "repeat", "Again", one, go: new[] { "gotoDungeon", "partyFind" }));
        // first: the movie keeps the room of a mission that is gone
        await Quests("empty", () => Build(null, false));
        await Quests("quests", Plain);
        await Quests("quests-over", Plain, new Vector2(150, 90));
        await Quests("quests-press", Plain, new Vector2(150, 90), press: true);
        await Quests("quests-close", Plain, new Vector2(279, 50));
        await Quests("quests-page", () => Build(null, false, Enumerable.Range(1, 9).Select(i => Quest((uint)i, "progress", "Quest " + i, one)).ToArray()), new Vector2(246, 16));
        foreach (string alliance in new[] { "darkwind", "mapleunion", "lumiknight", "triaroyalguard", "greenhood", "georg" })
            await Quests("alliance-" + alliance, () => Build(null, false, Quest(1, "progress", "A quest", more, alliance: alliance)));
        // what stands after a change is what stands when it comes so
        object[] Nine() => Enumerable.Range(1, 9).Select(i => Quest((uint)i, "progress", "Quest " + i, one)).ToArray();
        void Two() => Build(null, false, Quest(1, "progress", "A quest", one), Quest(2, "epic", "Another", one));
        await Quests("then-grows", Two, then: () => Update(Quest(1, "progress", "A quest", more)));
        await Quests("then-shrinks", () => Build(null, false, Quest(1, "progress", "A quest", more), Quest(2, "epic", "Another", one)), then: () => Update(Quest(1, "progress", "A quest", one)));
        await Quests("then-comes", Two, then: () => Add(Quest(3, "event", "A third", more)));
        await Quests("then-goes", () => Build(null, false, Nine()), then: () => Remove(2));
        await Quests("types", () => Build(null, false, Enumerable.Range(0, 4).Select(i => Quest((uint)(9 - i), "progress", "Type " + i, one, type: i)).ToArray()));
        await Quests("recommended", Two, then: () => Add(Quest(3, "epic", "Recommended", one, type: 0)));
        void Navi() => Build(null, false, Quest(1, "progress", "A quest", one, navi: true), Quest(2, "epic", "A quest with a much longer title than one line can hold", more, navi: true, traced: true, go: "gotoNpc"));
        await Quests("navi", Navi);
        await Quests("navi-trace", Navi, new Vector2(60, 110));
        // the light round a done quest's icon runs on by itself; the row's own light stands under the mouse
        await Quests("done", () => Build(null, false, Quest(1, "satisfied", "A quest", more, satisfied: true)), new Vector2(150, 90), more: 700, rests: () => false);
        object Mission(string goal = null)
        {
            var o = new List<(string, object)> { ("conditions", Goals(("Defeat 30 monsters (30/30)", true), ("Find 3 hidden chests (1/3)", false), ("Reach the top of the tower without being hit by any of the falling stones (0/1)", false))), ("toggle", 0) };
            if (goal != null) o.Add(("dungeonGoal", goal));
            return guide.Host.Obj(o.ToArray());
        }
        await Quests("mission", () => Build(Mission(), false, Quest(1, "progress", "A quest", one)));
        await Quests("mission-over", () => Build(Mission(), false, Quest(1, "progress", "A quest", one)), new Vector2(278, 17));
        // folded by its button: goals that come folded keep the minus in the movie, the canvas shows the folded sign for both
        await Quests("mission-folded", () => Build(Mission(), false, Quest(1, "progress", "A quest", one)), then: () =>
        {
            Mouse(Tracker, new Vector2(278, 17));
            Tracker.Player.MouseButton(true, 0);
            Tracker.Player.MouseButton(false, 0);
            Mouse(Tracker, null);
        });
        await Quests("dungeon", () => Build(Mission("Defeat the lord of the tower"), true, Quest(1, "progress", "A quest", one)));
    }

    // ---- the party

    static PartyMember Member(int i) => new()
    {
        User = new PartyUser { CharacterId = 10 + i, AccountId = 110 + i, Name = "Member" + i, Level = (short)(i * 11), Job = 10 * (i % 9 + 1), Hp = 100 - i * 9, MaxHp = 100, MapId = 2000062, Channel = 1 },
    };

    async Task Members(string name, Action show, Vector2? mouse = null, bool press = false, int more = 0)
    {
        if (!Asked(name)) return;
        foreach (bool classic in new[] { true, false })
        {
            Mode(classic);
            Alone(Party.View);     // before the mouse: a part hidden till now does not take it
            await Frames(2);
            Mouse(Party, null);
            show();
            await Pass(Settled);
            if (mouse != null)
            {
                Mouse(Party, mouse);
                await Frames(3);
                if (press) Party.Player.MouseButton(true, 0);
                await Pass(700);
            }
            var seen = await Drawn(Party, new Rect2(-4, -8, 340, 640));
            bool runs = Party.View.FindChild("PartyFrames", true, false)?.IsProcessing() == true;
            if (press) { Party.Player.MouseButton(false, 0); await Frames(2); }
            if (classic) { movies[name] = seen; continue; }
            if (Party.View.FindChild("PartyFrames", true, false) is null) Fail($"{name}: no canvas");
            else if (runs) Fail($"{name}: the still frames run every frame");
            Judge(name, movies[name], seen, more);
            seen.Dispose();
            movies[name].Dispose();
        }
    }

    async Task Parties()
    {
        await Members("party", () => { });
        await Members("party-over", () => { }, new Vector2(150, 55));
        await Members("party-ten", () => { for (int i = 0; i < 6; i++) party.AddMember(Member(i)); });
        Vector2 Under(PartyButtons which) => new(140, party.Party.Members.Count * 38 + 20);
        await Members("party-button", () => { }, Under(PartyButtons.Recall));
        await Members("party-button-press", () => { }, Under(PartyButtons.Recall), press: true);
        var vote = PartyVote.Create(PartyVote.KickUser);
        (vote.Id, vote.Expires, vote.Name, vote.Owner, vote.Target, vote.Reason) = (1, party.ServerNow() + 3600, "FixtureArcher", 4, 3, 2);
        foreach (long id in new long[] { 2, 3, 4 }) vote.Participants.Add(id);
        vote.Yes.Add(4);
        party.Party.Apply(new PartyVoteStart(PartyVote.KickUser, vote), PartyFixture.SelfCharacterId, true);
        long now = party.ServerNow();
        party.ServerNow = () => now;
        await Members("vote", party.RefreshAll, more: 150);
        party.Party.Apply(new PartyVoteReply(PartyFixture.SelfCharacterId, true), PartyFixture.SelfCharacterId, true);
        await Members("voted", party.RefreshAll, more: 150);
        party.Party.Apply(new PartyVoteEnd(), PartyFixture.SelfCharacterId, true);
    }

    async Task Run()
    {
        guide = (QuestGuideController)Get(hud, "questGuideSide");
        party = (PartyController)Get(hud, "party");
        if (guide == null || party == null) { Fail("no tracker or no party (--questlog-state, --party-fixture)"); return; }
        var ground = new CanvasLayer { Layer = 9 };
        AddChild(ground);
        ground.AddChild(new ColorRect { Color = new Color(0.45f, 0.55f, 0.4f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });
        // the movie keeps the room of a mission that is gone until the next field, and the field's own one is there from the start
        guide.Missions = null;
        bool original = Settings.OriginalInventory;
        int scale = Settings.UiScale;
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        if (int.TryParse(Arg("--scale"), out int asked)) { Scale(asked); await Frames(10); }
        if (int.TryParse(Arg("--height"), out int high)) { GetWindow().Size = new Vector2I(high * 16 / 9, high); await Frames(10); }
        if (Arg("--part") != "party") await Trackers();
        if (Arg("--part") != "party") await RowsWithoutCovers();
        if (Arg("--part") != "tracker") await Parties();
        await Switches();
        (int text, bool font) = (Settings.TextSize, Settings.ReadableFont);
        Settings.TextSize = 150;
        await Again("text");
        Settings.TextSize = text;
        Settings.ReadableFont = !font;
        await Again("font", rounded: 100);
        Settings.ReadableFont = font;
        GetWindow().Size = new Vector2I(1920, 1080);
        await Frames(10);
        await Again("1080", rounded: 2000);
        Scale(150);
        await Frames(10);
        await Again("1080-150");
        Scale(scale);
        Mode(original);
    }
}
