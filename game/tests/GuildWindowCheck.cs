using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/guild_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR, --text PERCENT):
/// the guild window of a HudScene without a session, over guilds of its own: outside a guild, as its master and as a member who may do
/// nothing. Every page, every small window and the option that brings the original window. Quits with 0 when all of it holds.
/// --guilds out,master,member: only some of the guilds.
/// --part align: the places of the labels and cut texts of the native window instead.
/// --old-guilds: the older system of guilds, which has the championship.
/// --steps FILE plays the steps of a text file instead and prints what the window asked and sent at each.
/// </summary>
public partial class GuildWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 800);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new GuildWindowDriver { Name = "GuildWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

/// <summary>Guilds for the guild checks.</summary>
static class GuildFixture
{
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    const int All = 4095;
    static readonly string[] Names = { "Boss", "Aria", "Wanderer", "Lucky", "WWWWWWWWWWWW", "Kay", "Bee", "Orin", "Tamsin", "Pip", "Quill", "Rook", "Sable" };

    /// <summary>The player (<paramref name="me"/>) in a guild: its master, or a member with the given rights.</summary>
    public static GuildInfo Guild(GuildBook book, string me, bool master, int rights = 0)
    {
        long now = Now;
        var info = new GuildInfo
        {
            Id = 7, Name = "Maple Wanderers", MaxMembers = 60, MasterCharId = master ? 12 : 13, MasterName = master ? me : "Boss", Exp = 52_000, Fund = 123_456, EventFund = 40, CreateTime = now - 400 * 86400L,
            Notice = string.Join("\n", Enumerable.Range(1, 9).Select(i => $"{i}. Meet at the guild house, <b>as typed & more</b>.")), HouseLevel = 2, HouseTheme = 1, F358 = 1200,
        };
        for (int i = 0; i <= Names.Length; i++)
            info.Members.Add(new GuildMember
            {
                Mode = 3, Grade = i == 0 ? (master ? 0 : 1) : i == 1 ? (master ? 1 : 0) : 2 + i % 3, Name = i == 0 ? me : Names[i - 1], CharId = 12 + i, Level = 10 + i * 13 % 50, JobCode = 100 * (1 + i * 3 % 11) + i % 2,
                Triple = (i * 5123 % 7000, 40, 7), ItemLevel = i * 1100 % 13000, Contribution = i * 1300 % 17000, TotalContribution = i * 17000 % 190000, Offline = i % 3 == 2 ? 1 : 0, MapId = 2000062, Channel = 1 + i % 4,
                Memo = i is 1 or 5 ? "Back on Monday" : "", LastSeen = now - i * 7200, Fc8 = now - 90 * 86400L, Raid = { [1] = i * 7 % 40 },
            });
        string[] grades = { "Master", "Officer", "Member", "Friend", "Recruit", "Guest" };
        for (int g = 0; g < grades.Length; g++) info.Grades.Add(new GuildGrade(g, grades[g], g == 0 ? All : g == 1 ? rights : 0));
        for (int i = 0; i < 40; i++) info.StorageItems.Add(new GuildStorageItem(i % 3 == 0 ? 20000004 : i % 3 == 1 ? 11400003 : 30000001, 1 + i % 5, 1 + i * 3, false, false, false, false));
        // the skills in turn: ready, in use with seconds, minutes, hours or days left, cooling
        int turn = 0;
        int Left(int most) => Math.Min((turn / 3 % 4) switch { 0 => most * 2 / 3, 1 => 7500, 2 => 150, _ => 45 }, most);
        foreach (int id in book.SkillTable?.GuildSkillIds() ?? Enumerable.Empty<int>())
            if (book.SkillTable.Get(id, 1) is { } s) info.Skills.Add(new GuildSkillState(id, 1, (turn++ % 3) switch { 1 => now - s.Duration + Left(s.Duration), 2 => now - s.Duration - 5, _ => 0 }));
        foreach (int id in book.Events?.Ids() ?? Array.Empty<int>()) info.CustomEvents.Add((id, 0));
        return info;
    }

    public static void Fill(GuildBook b, string me, bool master, int rights, bool quiet = false)
    {
        long now = Now;
        b.Apply(new GuildMessage(0) { GuildId = 7, Info = Guild(b, me, master, rights) });
        if (quiet) return;
        b.Apply(new GuildMessage(0x55)
        {
            GuildRequests = Enumerable.Range(0, 11).Select(i => new GuildJoinRequestForGuild { Id = 900 + i, GuildId = 7, CharId = 300 + i, Name = i == 3 ? "WWWWWWWWWWWW" : "Applicant" + i, JobCode = 10 * (1 + i % 11), Job = 100 * (1 + i % 11) + i % 2, Level = 20 + i, Trophy = (i * 700, 3, 4), Time = now }).ToList(),
        });
        b.Apply(new GuildMessage(0x27) { PvpState = 1 });
        b.Apply(new GuildMessage(0x29) { Score = 1450, Wins = 7, Losses = 3 });
    }

    /// <summary>The answer to the storage history's question: gifts out of the storage, and what the guild was given.</summary>
    public static void Gifts(GuildBook b) => b.Apply(new GuildMessage(0x70)
    {
        StorageHistory = Enumerable.Range(0, 12).Select(i => new GuildStorageHistory(new GuildStorageParty(1, 12, "Player"), new GuildStorageParty(2 + i, 13 + i, i % 5 == 1 ? "WWWWWWWWWWWW" : "Boss"),
            new GuildStorageItem(i % 2 == 0 ? 20000004 : 20000028, (ushort)(1 + i % 4), 1 + i * 3, false, false, false, false), Now - i * 40_000L)).ToList(),
    });

    /// <summary>The answer to the history page's question.</summary>
    public static void History(GuildBook b)
    {
        long now = Now;
        b.Apply(new GuildMessage(0x4a)
        {
            PvpHistory = Enumerable.Range(0, 7).Select(i => new GuildPvpHistory
            {
                Result = i % 2, FirstGuildId = 7, SecondGuildId = 20 + i, FirstGuildName = "Maple Wanderers", SecondGuildName = "Rivals " + (i + 1), Time = now - (7 - i) * 86400L,
                FirstMembers = new[] { "12,Player:13,Boss", "14,Kay", "15,WWWWWWWWWWWW:16,Tamsin", "", "" }, SecondMembers = new[] { "40,Fox:41,Owl", "42,Bear", "43,Crow", "44,Elk", "" }, RoundResults = new[] { (byte)'W', (byte)(i % 2 == 0 ? 'W' : 'L'), (byte)'L', (byte)0, (byte)0 },
            }).ToList(),
        });
        b.Apply(new GuildMessage(0x4b) { PvpSeasonHistory = Enumerable.Range(0, 9).Select(i => new GuildPvpSeasonHistory { SeasonName = "Season " + (i + 1), Rank = 3 + i * 41, Grade = 1 + i % 7, Wins = 4 + i, Losses = i }).ToList() });
    }

    public static void Search(GuildBook b) => b.Apply(new GuildMessage(0x57)
    {
        SearchCount = 9,
        Results = Enumerable.Range(0, 9).Select(i => new GuildSearchEntry { GuildId = 50 + i, Name = i == 2 ? "WWWWWWWWWWWW" : "Guild " + i, Trophy = (i * 90_000, 5, 6), MemberCount = 5 + i, Capacity = 60, Exp = i * 9000, MasterId = 70 + i, MasterName = i == 2 ? "WWWWWWWWWWWW" : "Master" + i }).ToList(),
    });
}

public partial class GuildWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new(), asked = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    GuildBook book;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("guild window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog Movie => Field<MovieDialog>("guildMovie");
    GuildDialogController Guild => Field<GuildDialogController>("guild");
    AsDisplayObject Entity => (AsDisplayObject)Movie.Host.Entity;
    GuildWindow Window => Guild.Native as GuildWindow;
    static bool NativeAsked => !OS.GetCmdlineUserArgs().Contains("--window-ui=classic");
    static bool OldGuilds => OS.GetCmdlineUserArgs().Contains("--old-guilds");
    /// <summary>--without A,B: the data without these features.</summary>
    static readonly string[] Without = OldGuilds ? ["GuildSystem01"] : (GuildWindowCheck.Arg("--without") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
    static bool Pinned => OS.GetCmdlineUserArgs().Any(static a => a.StartsWith("--window-ui="));

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, name + ".png"));
        if (Window is { } w) File.WriteAllLines(Path.Combine(shotDir, name + ".txt"), w.Parts.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Hit.Part} {p.Hit.Index} [{p.X:0.#},{p.Y:0.#} {p.Width:0.#}x{p.Height:0.#}] {p.Symbol} {p.Label}{(p.Enabled ? "" : " gray")}")));
    }

    /// <summary>The window over a guild of its own; <paramref name="kind"/>: out, master, quiet (its master, nobody asks to join), member or officer (every right).</summary>
    async Task Open(string kind)
    {
        Guild?.CloseAtOnce();
        await Frames(2);
        book = new GuildBook { Send = p => asked.Add("sent " + p.GetType().Name) };
        book.Notice += (t, type, log) => asked.Add($"notice \"{t}\"");
        book.Box += t => asked.Add($"box \"{t}\"");
        typeof(HudScene).GetField("offlineGuild", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        Call("GuildState");
        if (Without.Length > 0 && Movie == null)
        {
            var model = Field<UiModel>("hudModel");
            var byData = model.FeatureEnabledByName;
            model.FeatureEnabledByName = f => f == "GuildPvP" && OldGuilds || !Without.Contains(f) && byData(f);
        }
        string me = book.PlayerName() ?? "Me";
        if (kind != "out") GuildFixture.Fill(book, me, kind is "master" or "quiet", kind == "officer" ? 4095 : 0, kind == "quiet");
        var watch = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        Call("OpenGuild");
        if (OldGuilds || OS.GetCmdlineUserArgs().Contains("--cup"))
        {
            Guild.GuildChampionshipOpen = book.GuildChampionshipOpen = () => true;
            if (Window == null) Guild.Host.Invoke(Guild.Host.Entity, "setupCategory", true);
        }
        GD.Print($"   opened ({kind}) in {watch.Elapsed.TotalMilliseconds:0.0} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
        if (kind == "out") GuildFixture.Search(book);
        Guild.PlayerCharId = () => 12;
        Guild.ShowBox = d => { asked.Add($"box {d.Type} \"{d.Msg}\""); box = d; };
        await Seconds(0.8);
        GD.Print($"   at {Entity.x:0.##}, {Entity.y:0.##}, {Guild.Features}, {(Guild.RegionNA ? "global" : "Korean")} data");
    }
    MessageBoxData box;

    /// <summary>Places are those of the window of the guild house's levels, not of the guild window.</summary>
    bool inHouse;

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var movie = inHouse ? Field<MovieDialog>("guildHouseUpgradeMovie") : Movie;
        var e = (AsDisplayObject)movie.Host.Entity;
        return movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    void Move(Vector2 p)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse });
        mouse = p;
    }

    void Button(MouseButton b, bool down) => Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = down && b == MouseButton.Left ? MouseButtonMask.Left : 0 });

    async Task Click(double x, double y, MouseButton b = MouseButton.Left)
    {
        Move(At(x, y)); await Frames(3);
        Button(b, true); await Frames(2); Button(b, false); await Frames(4);
    }

    async Task Away() { Move(new Vector2(3, 3)); await Frames(3); }

    async Task Type(string text)
    {
        foreach (char ch in text)
        {
            var key = (Key)char.ToUpperInvariant(ch);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true }); await Frames(1);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false }); await Frames(1);
        }
    }

    public override async void _Ready()
    {
        shotDir = GuildWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            if (int.TryParse(GuildWindowCheck.Arg("--text"), out int percent)) Settings.TextSize = percent;
            await Seconds(3);
            if (GuildWindowCheck.Arg("--steps") is { } file) await RunSteps(File.ReadAllLines(file)); else if (GuildWindowCheck.Arg("--part") == "align") await CheckAlign(); else if (GuildWindowCheck.Arg("--part") == "house") await CheckHouse(); else await Pages();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "guild window: OK" : $"guild window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly string[] InGuild = { "Info", "Member", "Skill", "MemberSkill", "Event", "House", "Storage", "Raid", "ChampionShip", "ChampionShipHistroy", "AcceptMember", "Manager" };

    /// <summary>Every page of the window, in every guild, with its second tab.</summary>
    /// <summary>The words left of the button for the rankings end before it: beside it is only the page's light ground.</summary>
    async Task ClearOfRank(string name)
    {
        if (Window?.PartOf(new(GuildSpot.PvpRank, 0)) is not { } b) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        int dark = 0;
        for (double y = b.Y + 7; y < b.Y + b.Height - 7; y += .5)
        {
            var p = At(b.X - 2, y);
            if (image.GetPixel((int)p.X, (int)p.Y).Luminance < .45f) dark++;
        }
        Check(dark == 0, $"{name}: the words run under the button for the rankings");
        // the words beside the sign for the ranks end above the coloured bar
        if (Window.PartOf(new(GuildSpot.GradeHelp, 0)) is not { } h) return;
        dark = 0;
        for (double x = h.X + 40; x < h.X + 120; x += .5)
        {
            var p = At(x, b.Y - 47);
            if (image.GetPixel((int)p.X, (int)p.Y).Luminance < .2f) dark++;
        }
        Check(dark == 0, $"{name}: the words beside the sign for the ranks run into the bar below");
    }

    /// <summary>The words of the buttons with the longest labels are high enough to read: rows of the button with ink in them.</summary>
    async Task LabelsReadable(string name)
    {
        foreach (var spot in new[] { GuildSpot.PvpRank, GuildSpot.Capacity })
        {
            if (Window?.PartOf(new(spot, 0)) is not { Enabled: true } b) continue;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Vector2 from = At(b.X + 4, b.Y + 4), to = At(b.X + b.Width - 4, b.Y + b.Height - 4);
            int rows = 0;
            for (int y = (int)from.Y; y < to.Y; y++)
                for (int x = (int)from.X; x < to.X; x++)
                    if (image.GetPixel(x, y).Luminance < .5f) { rows++; break; }
            Check(rows >= 5, $"{name}: the words of {spot} are only {rows} pixels high");
        }
    }

    async Task Pages()
    {
        foreach (string kind in (GuildWindowCheck.Arg("--guilds") ?? "out,master,member").Split(','))
        {
            await Open(kind);
            Check(Guild.Native != null == NativeAsked, "the window asked for opens");
            foreach (string page in kind == "out" ? new[] { "Join", "Create" } : InGuild)
            {
                Guild.OpenCategoryPage(page);
                if (page == "ChampionShipHistroy") GuildFixture.History(book);
                await Seconds(0.4);
                await Away();
                await Shot($"{kind}-{page}");
                await ClearOfRank($"{kind}-{page}");
                await LabelsReadable($"{kind}-{page}");
                if (page is not ("Join" or "House" or "Storage" or "Raid" or "ChampionShipHistroy") || kind == "member") continue;
                await Click(GuildWindow.PageX + 175, GuildWindow.PageY + 28);
                await Away();
                await Seconds(0.3);
                await Shot($"{kind}-{page}-2");
                await ClearOfRank($"{kind}-{page}-2");
            }
        }
        if (NativeAsked) await Pad();
        // the option changes the open window at once, on its tab; a window asked for by the start does not follow it
        if (Pinned) return;
        await Open("master");
        for (int i = 0; i < Window.Tabs.Count; i++) if (Window.Tabs[i].Page == GuildPage.Manage) { Window.PickTab(i); break; }
        await Seconds(0.4);
        Choose(true);
        await Seconds(0.8);
        Check(Guild is { IsClosed: false, Native: null }, "the option brings the original window");
        await Shot("option-original");
        Choose(false);
        await Seconds(0.8);
        Check(Window?.Page == GuildPage.Manage, "and the native one again, on its page");
        await Shot("option-native");
        // closed and opened in one step, with an answer's window over it
        Window?.PickMail();
        Guild.CloseAtOnce();
        Call("OpenGuild");
        await Seconds(0.6);
        Check(Window is { Popup: GuildPopup.None }, "closed and opened at once it is there, without the letter");
        Choose(true);
        Guild.CloseAtOnce();
        Call("OpenGuild");
        await Seconds(0.6);
        Check(Guild is { IsClosed: false, Native: null }, "closed and opened at once the original is there");
        Choose(false);
        await Seconds(0.6);
        Check(Window != null, "and the native one after it");
    }

    /// <summary>The pad's mouse cursor works the tabs, the rows and the buttons, and the question after them.</summary>
    async Task Pad()
    {
        await Open("master");
        await PadHand.Use(this, true);
        async Task Press(GuildSpot spot, int index, string what)
        {
            if (Window.PartOf(new(spot, index)) is not { } p) { Check(false, $"pad: {what} is not there"); return; }
            var screen = GetWindow().GetFinalTransform();
            Vector2 from = screen * At(p.X, p.Y), to = screen * At(p.X + p.Width, p.Y + p.Height);
            Check(await PadHand.Click(this, (from + to) / 2, (to - from) / 2), $"pad: the cursor reaches {what}");
        }
        int tab = Window.Tabs.TakeWhile(static t => t.Page != GuildPage.Manage).Count();
        await Press(GuildSpot.Tab, tab, "a tab");
        await Seconds(0.3);
        Check(Window.Page == GuildPage.Manage, $"pad: a press opens the tab, not {Window.Page}");
        await Press(GuildSpot.Row, 2, "a member");
        Check(Window.Chosen == Window.Managed[2], "pad: a press picks the member");
        asked.Clear();
        await Press(GuildSpot.Expel, 0, "expel");
        Check(asked.Count == 1 && asked[0].StartsWith("box"), "pad: a press asks once: " + string.Join(", ", asked));
        await PadHand.Use(this, false);
    }

    /// <summary>The option "Original windows", as its check box sets it.</summary>
    void Choose(bool original)
    {
        Settings.OriginalInventory = original;
        Call("ShowNativeParts");
    }

    async Task RunSteps(string[] lines)
    {
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double Num(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
            asked.Clear();
            switch (a[0])
            {
                case "open": await Open(a[1]); break;
                case "page": Guild.OpenCategoryPage(a[1]); if (a[1] == "ChampionShipHistroy") GuildFixture.History(book); await Seconds(0.4); break;
                case "windows": Choose(a[1] == "classic"); await Seconds(0.8); break;
                case "over": Move(At(Num(1), Num(2))); break;
                case "click": await Click(Num(1), Num(2), a.Contains("right") ? MouseButton.Right : MouseButton.Left); break;
                case "drag": Move(At(Num(1), Num(2))); await Frames(2); Button(MouseButton.Left, true); await Frames(2); for (int i = 1; i <= 8; i++) { Move(At(Num(1) + (Num(3) - Num(1)) * i / 8, Num(2) + (Num(4) - Num(2)) * i / 8)); await Frames(1); } Button(MouseButton.Left, false); await Frames(2); break;
                case "down": Button(MouseButton.Left, true); break;
                case "up": Button(MouseButton.Left, false); break;
                case "away": await Away(); break;
                case "wheel": for (int i = 0; i < Math.Abs((int)Num(1)); i++) { var w = Num(1) > 0 ? MouseButton.WheelDown : MouseButton.WheelUp; Button(w, true); Button(w, false); await Frames(2); } break;
                case "type": await Type(line[5..]); break;
                case "upgrade": Call("ToggleGuildHouseUpgrade"); inHouse = (bool)typeof(HudScene).GetProperty("GuildHouseUpgradeOpen", Private)!.GetValue(hud)!;
                    if (inHouse) Field<GuildHouseUpgradeDialogController>("guildHouseUpgrade").ShowBox = d => { asked.Add($"box {d.Type} \"{d.Msg}\""); box = d; };
                    await Seconds(0.6); break;
                case "house": book.Apply(new GuildMessage(0x39) { Name = book.PlayerName() ?? "Me", HouseLevel = (int)Num(1), HouseTheme = (int)Num(2) }); break;
                case "gifts": GuildFixture.Gifts(book); break;
                case "key":
                    foreach (bool down in new[] { true, false }) { Input.ParseInputEvent(new InputEventKey { Keycode = Enum.Parse<Key>(a[1]), PhysicalKeycode = Enum.Parse<Key>(a[1]), Pressed = down }); await Frames(2); }
                    break;
                case "wait": await Seconds(Num(1)); break;
                case "answer": box?.Callback?.Invoke((int)Num(1), box); break;
                case "refuse": book.Apply(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = (int)Num(1) }); break;
                case "strings":
                    var assets = Field<UiAssets>("assets");
                    foreach (var kv in (IReadOnlyDictionary<string, string>)typeof(UiAssets).GetMethod("StringTable", Private | BindingFlags.Public | BindingFlags.Static)!.Invoke(assets, new object[] { a.Length > 2 ? a[2] : "en" }))
                        if (kv.Key.Contains(a[1], StringComparison.OrdinalIgnoreCase)) GD.Print($"   {kv.Key} = {kv.Value}");
                    break;
                case "places":     // where the original has the parts of one of its clips now
                    void Print(AsDisplayObject o, string at, int deep)
                    {
                        GD.Print(string.Create(CultureInfo.InvariantCulture, $"   {at}{o.name}: {o.x:0.##},{o.y:0.##} scale {o.scaleX:0.####},{o.scaleY:0.####} {o.width:0.#}x{o.height:0.#} shown {o.visible} {o.alpha:0.##}"));
                        if (deep > 0 && o is AsContainer c) for (int i = 0; i < c.Children.Count; i++) Print(c.Children[i], at + "  ", deep - 1);
                    }
                    if (Field<GuildHouseUpgradeDialogController>("guildHouseUpgrade").Host.Child(a[1]) is AsDisplayObject part) Print(part, "", a.Length > 2 ? (int)Num(2) : 2);
                    break;
                case "shot": await Seconds(0.2); await Shot(a[1]); break;
                default: Check(false, "unknown step " + line); break;
            }
            await Seconds(0.15);
            GD.Print("STEP " + line);
            foreach (var q in asked) GD.Print("   asked " + q);
        }
    }
}
