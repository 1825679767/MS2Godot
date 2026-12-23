using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/blue_marble_board.tscn, with game data), GitHub issue #253: the Mapleopoly board and the card reverse table
/// are drawn the same at every interface size, and the board's cover hides the whole window. In each window (16:9, ultrawide, 4:3)
/// at interface sizes 0.8 to 1.2 and the experimental 150 %, by a change of the window with the board open: the cover holds the
/// window, the board, the lap rewards and the exit button are inside it, and the board is as large as the window allows (the
/// client's own size at 1920 x 1080). Before that: the board is not shown until its message filled it, and a roll shows its result.
/// <c>-- --shots DIR</c> saves pictures (needs a display as large as the windows). Quits with 0 when all hold, else 1.
/// </summary>
public partial class BlueMarbleBoardCheck : Node
{
    static readonly Vector2I[] Windows = { new(1920, 1080), new(1280, 720), new(2560, 1440), new(3440, 1440), new(1024, 768) };
    static readonly (float Option, int Extra)[] Sizes = { (1f, 100), (1.1f, 100), (0.8f, 100), (1.2f, 100), (1f, 150) };
    /// <summary>Item ids with pictures on both data sets (food, gems, potions); the ones the data lacks are left out.</summary>
    static readonly int[] RewardIds = { 20000001, 20000028, 20000029, 30000001, 30001179, 20300078, 20000527, 40100001, 20300041, 20000562 };

    string shots;
    int failures, checks;
    UiAssets assets;
    UiModel model;
    CanvasLayer layer;

    void Check(bool ok, string what) { checks++; if (ok) return; failures++; GD.Print("blue marble board: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    void Shot(string name)
    {
        if (shots != null) GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shots, name + ".png"));
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shots") shots = args[i + 1];
        try { await Run(); }
        catch (Exception e) { Check(false, "exception " + e); }
        GD.Print($"blue marble board: {(failures == 0 ? "ok" : "FAIL")}, {checks} checks, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MapleopolyMessage Board(int position, int free)
    {
        var items = RewardIds.Where(id => model.Tables.Items.Get(id)?.IconPath is { Length: > 0 }).ToArray();
        Check(items.Length > 0, "no reward item of the check is in the data");
        var cells = new List<MapleopolyCell>();
        for (int i = 0; i < 28; i++)
            cells.Add(i switch
            {
                0 => new(6, 0, 0),
                7 or 21 => new(9, 0, 0),
                14 => new(8, 0, 0),
                4 => new(3, 5, 0),
                11 => new(4, 0, 0),
                12 => new(5, 0, 0),
                16 => new(2, 5, 0),
                20 => new(3, 3, 0),
                24 => new(2, 3, 0),
                _ => new(MapleopolyCell.ItemKind, items[i % items.Length], 1 + i % 5),
            });
        return new(MapleopolyMessage.Load, position, free, 30001179, 1, cells, 0, 0, 0, 0, 0, 0);
    }

    static As3View View(Node m) => m.GetChildren().Select(c => c as As3View ?? c.GetChildren().OfType<As3View>().FirstOrDefault()).First(v => v != null);

    static bool Shown(MovieDialog m) => Rt.ToBoolean(m.Host.Get(m.Host.Entity, "visible"));

    static Vector2 ToWindow(MovieDialog m, Vector2 stage)
    {
        var v = View(m);
        return v.GetGlobalTransformWithCanvas().Origin + stage * v.StageScale;
    }

    /// <summary>The part's rectangle in the window.</summary>
    Rect2 On(MovieDialog m, object part)
    {
        var b = ((AsDisplayObject)part).GetBounds(null);
        var a = ToWindow(m, new Vector2((float)b.X, (float)b.Y));
        var z = ToWindow(m, new Vector2((float)(b.X + b.W), (float)(b.Y + b.H)));
        return new Rect2(a, z - a);
    }

    /// <summary>The pixels of the rectangle as dark as the result's brown letters.</summary>
    int DarkPixels(Rect2 at)
    {
        var image = GetViewport().GetTexture().GetImage();
        int n = 0;
        for (int y = Math.Max(0, (int)at.Position.Y); y < Math.Min(image.GetHeight(), (int)at.End.Y); y++)
            for (int x = Math.Max(0, (int)at.Position.X); x < Math.Min(image.GetWidth(), (int)at.End.X); x++)
            {
                var c = image.GetPixel(x, y);
                if (c.R < 0.55f && c.G < 0.35f && c.B < 0.25f) n++;
            }
        return n;
    }

    async Task Run()
    {
        var root = GetTree().Root;
        root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;   // the window's own pixels, as in the game
        root.Size = Windows[0];
        await Frames(3);
        assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        model = new UiModel(GameTables.Shared(assets.Packs, assets.Language)) { HasLocalPlayer = true };
        layer = new CanvasLayer { Name = "Minigame" };
        root.AddChild(layer);
        layer.AddChild(new ColorRect { Color = new Color(0.35f, 0.75f, 0.4f), Size = new Vector2(4000, 4000) });   // the bright field

        var board = new BlueMarbleGameDialogController { Rewards = LapRewards };
        var m = new MovieDialog(assets, board, model, root.Size);
        layer.AddChild(m);
        rewardPlaces = () => m.Host.Get(m.Host.Child("m_rewardSlot"), "m_bg") is AsDisplayObject ? 14 : 6;
        await Frames(20);
        Check(!Shown(m), "the board shows before its message");
        Shot("0-loading");
        board.OnMessage(Board(5, 0));
        await Frames(3);
        Check(Shown(m), "the board does not show after its message");
        await Frames(60);
        await Sweep("board", m, h =>
        {
            var all = new Rect2(Vector2.Zero, root.Size);
            Check(On(m, h.Child("m_bg")).Encloses(all), $"{Where()}: the cover {On(m, h.Child("m_bg"))} leaves the window's edge free");
            foreach (var part in new[] { "board0", "board7", "board14", "board21" })
                Check(all.Encloses(On(m, h.Get(h.Child(part), "m_hitArea"))), $"{Where()}: {part} {On(m, h.Get(h.Child(part), "m_hitArea"))} is cut off");
            foreach (var part in new[] { "m_rewardSlot", "m_close" })
            {
                var r = On(m, h.Get(h.Child(part), part == "m_close" ? "button" : "m_bg") as AsDisplayObject ?? h.Child(part));   // the older movie's reward list is one clip
                Check(all.Encloses(r), $"{Where()}: {part} {r} is cut off");
            }
        });

        var host = m.Host;
        foreach (var (window, position, d1, d2) in new[] { (Windows[0], 12, 3, 4), (Windows[1], 20, 4, 4), (Windows[2], 26, 1, 5) })
        {
            root.Size = window;
            m.Relayout(root.Size);
            await Frames(4);
            var notify = (AsDisplayObject)host.Child("m_notifyDice");
            var text = (AsDisplayObject)host.Get(host.Get(notify, "result"), "textField");
            int dark0 = DarkPixels(On(m, text));
            board.OnCallback("onDice", Array.Empty<object>());
            board.OnMessage(new(MapleopolyMessage.Roll, position, 0, 0, 0, null, 1, d1, d2, 0, 0, 0));
            for (int i = 0; i < 400 && !notify.visible; i++) await Frames(1);
            Check(notify.visible, "the roll's result does not show");
            string shown = null;
            int dark = 0;
            for (int i = 0; i < 1000 && notify.visible; i++)
            {
                await Frames(1);
                if (Rt.ToNumber(host.Get(notify, "currentFrame")) is < 40 or > 70 || shown != null) continue;
                shown = Rt.ToString(host.Get(text, "text"));
                dark = DarkPixels(On(m, text));
                Shot($"roll-{window.X}x{window.Y}");
            }
            GD.Print($"blue marble board: {window}: the result \"{shown}\" with {dark} dark pixels, {dark0} before");
            Check(shown != null && shown.Contains((d1 + d2).ToString()), $"the result's text is \"{shown}\"");
            Check(dark > dark0 + 50, $"{window}: the result's text is not drawn ({dark} dark pixels, {dark0} before)");
            board.OnMessage(new(MapleopolyMessage.ResultKind, position, 0, 0, 0, null, 0, 0, 0, 0, 0, 0));
            for (int i = 0; i < 1500 && !Rt.ToBoolean(host.Get(host.Child("m_dice"), "enabled")); i++) await Frames(1);
            Check(Rt.ToBoolean(host.Get(host.Child("m_dice"), "enabled")), "the dice button is not back after the move");
        }
        rewardPlaces = null;
        m.QueueFree();

        var cards = new CardReverseGameDialogController();
        m = new MovieDialog(assets, cards, model, root.Size);
        layer.AddChild(m);
        await Frames(20);
        await Sweep("cards", m, h =>
        {
            var r = On(m, h.Child("m_body"));
            Check(new Rect2(Vector2.Zero, root.Size).Encloses(r), $"{Where()}: the card table {r} is cut off");
        });
        m.QueueFree();
        await Frames(2);
    }

    string Where() => $"{GetTree().Root.Size.X}x{GetTree().Root.Size.Y} size {UiScale.OptionScale:0.00} extra {UiScale.ExtraScalePercent}";

    /// <summary>The lap rewards the movie has room for: 14, or 6 in the older movie, whose list has no panel.</summary>
    Func<int> rewardPlaces;

    IReadOnlyList<BlueMarbleReward> LapRewards()
    {
        var items = RewardIds.Where(id => model.Tables.Items.Get(id) != null).ToArray();
        int places = rewardPlaces?.Invoke() ?? 14;
        return Enumerable.Range(0, places).Select(i => new BlueMarbleReward(i, items[i % items.Length], 1, 1 + i)).ToArray();
    }

    async Task Sweep(string name, MovieDialog m, Action<UiHost> check)
    {
        var root = GetTree().Root;
        foreach (var w in Windows)
        {
            float drawn = 0f;
            foreach (var (option, extra) in Sizes)
            {
                root.Size = w;
                UiScale.SetOptionScale(option);
                UiScale.SetExtraScale(extra);
                m.Relayout(root.Size);
                await Frames(4);
                check(m.Host);
                float scale = View(m).StageScale;
                if (drawn == 0f) drawn = scale;
                Check(Mathf.Abs(scale - drawn) < 1e-4f, $"{Where()}: {name} drawn at {scale}, at size 1 at {drawn}");
                if (w == Windows[0]) Check(Mathf.Abs(scale - 1f) < 1e-4f, $"{Where()}: {name} drawn at {scale}, the client's is 1");
                if (option == 1.1f || extra == 150) Shot($"{name}-{w.X}x{w.Y}-{option:0.0}-{extra}");
            }
        }
        root.Size = Windows[0];
        UiScale.SetOptionScale(1f);
        UiScale.SetExtraScale(100);
        m.Relayout(root.Size);
        await Frames(4);
    }
}
