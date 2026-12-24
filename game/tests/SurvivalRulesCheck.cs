using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// The Mushking Royale windows of the running HUD with the global client's rules (res://tests/survival_rules.tscn): the menu entry while
/// the mode is closed, a refused queue request, the pass window and its reward tooltip, the result window and its bonus tooltip, and the
/// character window on a survival field. Arguments: --shot-dir DIR writes a picture of each, --text-size N sets the text size. Prints
/// "survival rules PASS" or FAIL; quits with 0 or 1.
/// </summary>
public partial class SurvivalRulesCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        if (Arg("--text-size") is { } size) Settings.TextSize = int.Parse(size);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SurvivalRulesDriver { ShotDir = Arg("--shot-dir") });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class SurvivalRulesDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public string ShotDir;
    readonly List<string> fails = new();
    HudScene hud;
    int shot;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("survival rules FAIL: " + f);
        GD.Print("survival rules " + (fails.Count == 0 ? "PASS" : "FAIL"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    async Task Shot(string name)
    {
        await Seconds(0.6);
        if (ShotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(ShotDir, $"{++shot:00}-{name}.png"));
    }

    /// <summary>The tooltip of a movie's element, shown as its rollover shows it, for the picture; its text.</summary>
    async Task<string> Tip(MovieDialog movie, UiController c, string element, string instance, string name)
    {
        var tip = c.GetTooltip(new object[] { element });
        if (tip == null) return null;
        var icon = Find(movie.Host.Entity as Ms2.Avm2.Flash.AsDisplayObject, instance);
        Check(icon != null, $"the movie has no {instance}");
        if (icon != null)
        {
            var b = icon.GetBounds(null);
            var at = movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        }
        await Seconds(0.6);
        await Shot(name);
        return tip["text"] as string;
    }

    static Ms2.Avm2.Flash.AsDisplayObject Find(Ms2.Avm2.Flash.AsDisplayObject o, string name)
    {
        if (o == null || o.InstanceName == name) return o;
        if (o is Ms2.Avm2.Flash.AsContainer c)
            foreach (var child in c.Children)
                if (Find(child, name) is { } found) return found;
        return null;
    }

    async Task Run()
    {
        while ((hud = GetTree().CurrentScene as HudScene) == null || Field<UiModel>("hudModel") == null) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await Seconds(3);
        var model = Field<UiModel>("hudModel");
        bool pass = model.IsFeatureEnabled(MapleSurvivalManager.PassModeFeature);
        int entry = pass ? MapleSurvivalPassDialogController.UiId : MapleSurvivalDialogController.UiId;
        bool Shown() => pass ? hud.MapleSurvivalPass != null : hud.MapleSurvivalLobby != null;
        var m = (MapleSurvivalManager)typeof(HudScene).GetProperty("Survival", Private)!.GetValue(hud);
        var sent = new List<IOutPacket>();
        m.Send = sent.Add;
        bool global = true;
        m.Gms2 = () => global;
        void Season(int active) =>
            m.Apply(new SurvivalPacket(SurvivalPacket.SeasonMode) { Season = new SurvivalSeason(1, active, 0, "Season 1", 0, new int[6]) });

        // closed: the entry says so and opens nothing; the Korean version opens it
        m.TableOpen = () => false;
        Season(0);
        Call("GameMenuToggle", entry);
        Check(!Shown(), "a closed mode opened its window");
        string closed = Field<string>("lastSystemNotice") ?? "";
        GD.Print("survival rules: closed notice " + closed);
        Check(closed.Length != 0 || string.IsNullOrEmpty(model.Tables.Common("s_maple_survival_game_menu_no_next_period")), "a closed mode gave no notice");
        await Shot("menu-closed");
        global = false;
        Call("GameMenuToggle", entry);
        Check(Shown(), "the Korean version refused its window");
        Call("GameMenuToggle", entry);
        await Seconds(0.5);
        global = true;

        // running: the window; a refused request is a box and sends nothing
        Season(1);
        m.Apply(new SurvivalPacket(SurvivalPacket.UpdateStatsMode) { GoldPass = true, Level = 60, Exp = 10, SilverClaimed = 60, GoldClaimed = 60 });
        Call("GameMenuToggle", entry);
        await Seconds(1);
        Check(Shown(), "a running mode did not open its window");
        await Shot("window");
        if (hud.MapleSurvivalPass is { } p)
        {
            string text = await Tip(Field<MovieDialog>("mapleSurvivalPassMovie"), p, "m_passRewardInfo", "m_passRewardInfo", "reward-tooltip");
            GD.Print("survival rules: reward tooltip " + (text ?? "none").Replace("\n", " | "));
        }
        m.OnSurvivalField = () => true;
        if (hud.MapleSurvivalPass != null) hud.MapleSurvivalPass.OnRegister(); else hud.MapleSurvivalLobby?.OnRegister();
        Check(sent.Count == 0, "a refused request went out");
        Check(MessageBoxLayer.Instance?.Shown == true, "the refusal showed no box");
        await Shot("refused");
        MessageBoxLayer.Instance?.Click(0);
        await Seconds(0.3);
        Call("GameMenuToggle", entry);

        // the result of a squad's win with two bonuses
        var values = new int[16];
        values[SurvivalGameResultDialogController.Record4] = 20;
        values[SurvivalGameResultDialogController.Rank] = 1;
        values[SurvivalGameResultDialogController.Seconds] = 605;
        values[SurvivalGameResultDialogController.Record15] = 4;
        var r = (SurvivalGameResultDialogController)Call("EnsureSurvivalResult", m);
        r.SquadField = () => true;
        r.WinnerNames = () => "Ann, Bob";
        r.OnGameFinish(true);
        m.Apply(new SurvivalPacket(SurvivalPacket.ResultMode) { ResultValues = values, ResultFloats = new[] { 10f, 0f, 0f, 25f } });
        await Seconds(2);
        await Shot("result");
        string bonus = await Tip(Field<MovieDialog>("survivalResultMovie"), r, "buffIcon", "m_svlLevelBuffUpIcon", "result-tooltip");
        Check(bonus?.Split('\n').Length == 2, "the bonus tooltip: " + bonus);
        r.Close();
        await Seconds(0.5);

        // the character window on a survival field
        Call("ToggleMyInfo");
        await Seconds(1);
        await Shot("character");
        Call("ToggleMyInfo");
        await Seconds(0.5);
        Set("survivalFieldBlock", typeof(HudScene).GetField("xblock", Private)!.GetValue(hud));
        Set("survivalField", true);
        Call("ToggleMyInfo");
        await Seconds(1);
        await Shot("character-survival-field");
    }
}
