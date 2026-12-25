using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_menu.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR; the density and the safe edges come
/// from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the menu of a player of a HudScene without a session in its layout for a phone, opened from
/// places all over the screen and with real presses. Each picture is measured (<see cref="PhoneMeasure"/>), the words of the lines in
/// every language of the data too. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneMenuCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneMenuDriver { Name = "PhoneMenuDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneMenuDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Member = 3;
    /// <summary>The widest name a character can have.</summary>
    static readonly string LongName = new('W', 12);

    public Vector2I Wanted;
    readonly List<string> fails = new();
    string shotDir;
    int shot;
    HudScene hud;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone menu FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    PopupMenuController Menu => Field<PopupMenuController>("popupMenu");
    MovieDialog Movie => Field<MovieDialog>("popupMovie");
    PhoneMenuCanvas Canvas => Movie?.View?.Native as PhoneMenuCanvas;
    PhoneMenuWindow Win => Canvas?.Window;

    Vector2 Unit(Vector2 pixel) => GetWindow().GetFinalTransform().AffineInverse() * pixel;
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
    async Task Tap(Vector2 pixel)
    {
        var at = Unit(pixel);
        await Move(at);
        Button(at, true); await Frames(2);
        Button(at, false); await Frames(2);
    }
    async Task TapLine(int id)
    {
        Win.Settle();
        if (Win.Popup.Find(PhoneMenuWindow.PartOf(id)) is not { } p) { Check(false, $"line {id:x} is not there"); return; }
        await Seconds(0.4);      // past the time of a double tap
        await Tap(new Vector2(p.Box.X + p.Box.W / 2f, p.Box.Y + p.Box.H / 2f));
    }

    async Task Look(string name, bool keep = true)
    {
        await Move(Unit(new Vector2(2, 2)));       // the pointer is not in the picture
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (keep && shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        if (Canvas.GetGlobalTransformWithCanvas() is var t && (t.Origin.Length() > 0.05f || Math.Abs(t.X.X - 1) > 0.0001f || Math.Abs(t.Y.Y - 1) > 0.0001f))
            Check(false, $"{name}: the menu's corner lies at {t.Origin} of the screen, a unit is {t.X.X} by {t.Y.Y} pixels");
        var c = PhoneMeasure.Of(Win, Canvas.Set.Ink, Canvas.Set.Art, image);
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
        Win.Settle();
        double mm = Win.M.Screen.Dpi / 25.4;
        double least = Win.Lines.Min(l => Win.Popup.Find(PhoneMenuWindow.PartOf(l.Id)).Box.H) / mm;
        Check(least >= 7, $"{name}: a line is {least:0.00} mm high");
        foreach (var l in Win.Lines)
            if (Win.Popup.Find(PhoneMenuWindow.PartOf(l.Id)) is { } p && string.Concat(p.Texts.Select(x => x.Text)).Replace(" ", "") != l.Label.Replace(" ", ""))
                Check(false, $"{name}: \"{l.Label}\" is written \"{string.Join("|", p.Texts.Select(x => x.Text))}\"");
        measured++;
        GD.Print($"phone menu {name}: {Win.Lines.Count} lines of {least:0.0} mm, letters {Win.Popup.Find(PhoneMenuWindow.PartOf(Win.Lines[0].Id)).LabelSize}, box {Win.Popup.Box}, {c.Buttons} buttons, {c.Texts} texts, {c.Faults.Count} faults");
    }
    int measured;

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
        GD.Print($"phone menu: {measured} measured, " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        GetViewport().Disable3D = true;
        bool original = Settings.OriginalInventory;
        var touch = Settings.TouchWindows;
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            await Frames(3);
            await Walk();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    /// <summary>The menu of a member, opened as a tap there opens it.</summary>
    async Task OpenAt(Vector2 pixel, Action open)
    {
        Menu?.ClosePopup();
        await Tap(pixel);
        open();
        await Frames(2);
        Check(Menu is { IsClosed: false } && Win is { Open: true }, $"the phone's menu opens from {pixel}");
        Win?.Settle();
    }

    void OpenMember() => Call("OpenPartySlotMenu", 200f, 200f, Member);

    /// <summary>The longest menu: another player in the own home, who is in no list.</summary>
    void OpenLongest()
    {
        var c = (PopupMenuController)Call("EnsurePopupMenu");
        c.ClosePopup();
        c.WorldToMovie = _ => (900, 500);
        c.InOwnHome = c.WeddingEnabled = () => true;
        c.PlayerInField = _ => true;
        c.OpenOnFieldPc(77, 2, new PopupMenuTarget { Name = LongName, CharacterId = 4002, Alive = true });
    }

    bool Under(Vector2 at, PhoneRect box) => at.X >= box.X - Win.M.Tap / 2 && at.X < box.Right + Win.M.Tap / 2 && at.Y >= box.Y - Win.M.Tap / 2 && at.Y < box.Bottom + Win.M.Tap / 2;

    async Task Walk()
    {
        if (Field<object>("partyBook") is not PartyBook { IsInParty: true }) typeof(HudScene).GetField("partyBook", Private).SetValue(hud, PartyFixture.Book(0, Field<UiModel>("hudModel").Player));
        ulong t = Time.GetTicksUsec();
        Call("EnsurePopupMenu");
        GD.Print($"phone menu: made in {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        Check(Win != null, "the menu is the phone's own");
        if (Win == null) return;

        // from all over the screen: beside the finger, or with nothing dangerous near it
        var m = Win.M;
        Vector2 At(double x, double y) => new((float)(m.SafeLeft + (m.SafeRight - m.SafeLeft) * x), (float)(m.SafeTop + (m.SafeBottom - m.SafeTop) * y));
        foreach (var (name, open) in new (string, Action)[] { ("member", OpenMember), ("longest", OpenLongest) })
            foreach (var (x, y) in new[] { (0.06, 0.25), (0.5, 0.5), (0.97, 0.1), (0.9, 0.95), (0.03, 0.97) })
            {
                var finger = At(x, y);
                await OpenAt(finger, open);
                if (Win is not { Open: true }) return;
                await Look($"{name}-{x * 100:0}-{y * 100:0}", x is 0.06 or 0.5);
                foreach (var l in Win.Lines.Where(l => l.Danger))
                    Check(!Under(finger, Win.Popup.Find(PhoneMenuWindow.PartOf(l.Id)).Box), $"{name} from {finger}: \"{l.Label}\" is under the finger");
            }

        // a tap beside it, a double tap, the way back
        int called = 0;
        Menu.ItemClicked += (_, _) => called++;
        // without the guide, which waits while the menu is open and comes back with the tap
        string Windows() => string.Join(" ", MovieDialog.Open.Where(d => MovieDialog.IsViewShown(d) && d != Movie).Select(d => d.Host.Controller.Movie).Where(m => m != "uiguideevent").Order());
        // over buttons of the game too, which open their window when the menu is not there
        foreach (var beside in new[] { At(0.99, 0.99), At(0.97, 0.95), At(0.93, 0.95) })
        {
            await OpenAt(At(0.1, 0.2), OpenMember);
            await Seconds(0.4);
            string before = Windows();
            await Tap(beside);
            await Seconds(0.3);
            Check(Menu.IsClosed && !Win.Open && called == 0, $"a tap beside the menu at {beside} closes it");
            Check(Windows() == before, $"a tap beside the menu at {beside} does more than that: {Windows()}, before {before}");
        }
        await OpenAt(At(0.1, 0.2), OpenMember);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true });
        await Frames(3);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = false });
        await Frames(3);
        Check(Menu.IsClosed && !Win.Open, "the way back closes it");

        // what asks first: the box stands free, and the menu is gone
        await OpenAt(At(0.1, 0.2), OpenMember);
        await TapLine(PopupMenuController.KickFromParty);
        Check(MessageBoxQueue.Layer is { InputGuarded: true }, "the question takes the second tap of a double tap");
        await Seconds(0.6);
        Check(MessageBoxQueue.Current() is { Type: 1, Extra: "expelMember:FixtureArcher" }, $"removing a member asks first: {MessageBoxQueue.Current()?.Extra}");
        Check(Menu.IsClosed && !Win.Open, "the menu is not over the question");
        if (shotDir != null) { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); using var asked = GetViewport().GetTexture().GetImage(); asked.SavePng(Path.Combine(shotDir, $"{++shot:00}-question.png")); }
        MessageBoxQueue.Next();
        await Seconds(0.6);
        Check(MessageBoxQueue.Current() == null, "the question is gone");

        // a box that comes by itself, and leaving the field: the menu goes and gives the move and skill keys back
        await OpenAt(At(0.1, 0.2), OpenMember);
        Check(Menu.KeysHeld, "the open menu takes the keys");
        MessageBoxQueue.Show(MessageBoxQueue.Create(0, "Hello", null, ""));
        Check(Menu.IsClosed && !Win.Open && !Menu.KeysHeld, "a box that comes up closes the menu");
        await OpenAt(At(0.1, 0.2), OpenMember);
        await Frames(5);
        Check(!Menu.IsClosed, "a box that was there already leaves a new menu open");
        MessageBoxQueue.Next();
        await Seconds(0.6);
        Check(!Menu.IsClosed && MessageBoxQueue.Current() == null, "a box that goes leaves the menu open");
        Menu.ClosePopup();
        await OpenAt(At(0.1, 0.2), OpenMember);
        Call("OnSceneLeft");
        Check(Menu.IsClosed && !Win.Open && !Menu.KeysHeld, "leaving the field closes the menu");
        await Frames(3);

        // a line that is switched off
        await OpenAt(At(0.1, 0.2), OpenMember);
        var lines = Win.Lines.Select((l, i) => l with { Off = i % 3 == 1 }).ToList();
        Win.Show("FixtureArcher", lines, 300, 300);
        await Look("switched-off");
        Menu.ClosePopup();

        await Words();
        await Originals();
    }

    /// <summary>Every line there is, in every language of the data, each in full.</summary>
    async Task Words()
    {
        var packs = Field<UiAssets>("assets").Packs;
        var ids = new[]
        {
            PopupMenuController.Trade, PopupMenuController.ViewCharacter, PopupMenuController.Whisper, PopupMenuController.InviteToGroupChat, PopupMenuController.VisitHouse, PopupMenuController.InviteToMyHome,
            PopupMenuController.Propose, PopupMenuController.AddFriend, PopupMenuController.KickFromParty, PopupMenuController.MakePartyLeader, PopupMenuController.VoteToKick, PopupMenuController.InviteToGuild,
            PopupMenuController.GrantFurnishingRights, PopupMenuController.Unblock, PopupMenuController.EditBlockReason, PopupMenuController.HomeBlockRemove, PopupMenuController.HomeBlockMemo,
            PopupMenuController.CoupleAction, PopupMenuController.HomeSmite, PopupMenuController.HomeKick, PopupMenuController.Report,
        };
        var rest = new[]
        {
            PopupMenuController.ViewOwnCharacter, PopupMenuController.LeaveParty, PopupMenuController.ReadyCheck, PopupMenuController.InviteToParty, PopupMenuController.Unfriend, PopupMenuController.Block,
            PopupMenuController.HomeBlockAdd, PopupMenuController.HomeRevive, PopupMenuController.ViewPet, PopupMenuController.UnsummonPet, PopupMenuController.SummonParty, PopupMenuController.CreateClub,
        };
        var languages = packs.List("Xml").Where(e => e.StartsWith("string/") && e.EndsWith("/korflash.xml")).Select(e => e.Split('/')[1]).Distinct().Order().ToList();
        Check(languages.Count > 0, "the data has no language");
        string locale = LobbyFeatures.LocaleOf(packs);
        foreach (var language in languages)
        {
            var tables = GameTables.Shared(packs, language);
            var flash = Ms2.Formats.World.GameStrings.FlashTable(packs, language, locale);
            string Label(int id) => id switch
            {
                PopupMenuController.SummonParty => flash.GetValueOrDefault("$s_party_recall_button"),
                PopupMenuController.CreateClub => flash.GetValueOrDefault("$s_party_createclub_button"),
                _ => tables.PopupMenuName(id),
            };
            foreach (var (part, all) in new[] { ("all", ids), ("rest", rest) })
            {
                await OpenAt(new Vector2(m0, m0), OpenMember);
                foreach (int id in all) if (string.IsNullOrWhiteSpace(Label(id))) GD.Print($"phone menu: {language} has no words for {id:x}");
                Win.Show(LongName, all.Select(id => new PhoneMenuLine(id, Label(id), PopupMenuController.IsDanger(id))).Where(l => !string.IsNullOrWhiteSpace(l.Label)), Wanted.X / 3.0, Wanted.Y / 2.0);
                await Look($"{language}-{part}");
                Menu.ClosePopup();
            }
        }
    }
    const float m0 = 300;

    /// <summary>With the original windows chosen the movie shows the menu, and the phone's comes back with the option.</summary>
    async Task Originals()
    {
        Settings.OriginalInventory = true;
        await Frames(3);
        Call("OpenPartySlotMenu", 200f, 200f, Member);
        await Seconds(0.5);
        Check(Canvas == null && Menu is { IsClosed: false } && Movie.View.Native == null, "the original's menu opens when the original windows are chosen");
        Menu.ClosePopup();
        Settings.OriginalInventory = false;
        await Frames(3);
        await OpenAt(new Vector2(m0, m0), OpenMember);
        Check(Canvas != null, "and the phone's again after that");
        Menu.ClosePopup();
    }
}
