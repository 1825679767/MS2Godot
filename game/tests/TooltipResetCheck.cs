#if MS2_DEVTOOLS
using System;
using System.Collections.Generic;
using Godot;
using Ms2.Devtools;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/tooltip_reset.tscn, needs the game data): the ways the game ends a tooltip the Smooth delay
/// option still holds hidden, in the tooltip layer's movie as the game runs it. The option changed while one waits (the
/// settings reload: Instant and Classic show it at once). Quits with 0 when all hold, else 1.
/// </summary>
public partial class TooltipResetCheck : Node
{
    readonly List<string> fails = new();
    int checks;
    int nextId = 9500;
    TooltipLayer layer;
    TooltipController tips;
    UiAssets assets;
    UiModel model;
    object item;

    static readonly Dictionary<string, object> Rect = new() { ["x"] = 400.0, ["y"] = 200.0, ["width"] = 40.0, ["height"] = 40.0 };

    void Is(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"tooltip reset: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async System.Threading.Tasks.Task Ms(double ms) => await ToSignal(GetTree().CreateTimer(ms / 1000, true), SceneTreeTimer.SignalName.Timeout);

    /// <summary>The settings reload with the option's env value (the env wins over the files: nothing is written).</summary>
    static void Option(string mode)
    {
        System.Environment.SetEnvironmentVariable("MS2_TOOLTIP_DELAY", mode);
        Settings.ReloadFromDisk();
    }

    int Create()
    {
        int id = ++nextId;
        UiHost.Tooltips.Call("createTooltip", new object[] { id, item, Rect });
        return id;
    }

    bool Visible(int id) => tips.TooltipById(id) is { visible: true };

    /// <summary>Each section starts from no tooltip, no timer and no Smooth grace (an Esc), so one section's failure does
    /// not carry into the next.</summary>
    async System.Threading.Tasks.Task Clean()
    {
        Option("");
        tips.DestroyTooltips();
        await Frames(2);
    }

    async System.Threading.Tasks.Task Run()
    {
        Option("");
        layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("tooltip reset: no data"); GetTree().Quit(1); return; }
        tips = layer.Controller;
        assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        model = new UiModel(GameTables.Shared(assets.Packs, assets.Language));
        item = ItemBrowserModel.Build(model, 11400016, new ItemBrowserSettings())?.Tooltip;
        if (item == null) { GD.PrintErr("tooltip reset: no item tooltip data"); GetTree().Quit(1); return; }
        // the tooltip movie is loaded once its root took initializeClass: a createTooltip before that is dropped
        bool up = false;
        for (int i = 0; i < 600 && !up; i++)
        {
            await Frames(1);
            int probe = Create();
            up = tips.Open.Count > 0;
            UiHost.Tooltips.Call("destroyTooltip", new object[] { probe });
        }
        if (!up) { GD.PrintErr("tooltip reset: the tooltip movie never loaded"); GetTree().Quit(1); return; }
        await Frames(4);

        await Clean(); await OptionChanged();

        Option("");
        GD.Print($"tooltip reset: {checks} checks, {fails.Count} failed");
        foreach (var f in fails) GD.PrintErr("tooltip reset FAIL: " + f);
        GetTree().Quit(fails.Count == 0 && checks >= 8 ? 0 : 1);
    }

    /// <summary>The option changed while a Smooth tooltip waits: Instant and Classic show it at once, no timer is left, and
    /// Smooth set again starts no grace from the close before.</summary>
    async System.Threading.Tasks.Task OptionChanged()
    {
        foreach (var to in new[] { "instant", "classic" })
        {
            Option("smooth");
            int id = Create();
            Is(!Visible(id) && tips.Held == 1, $"option {to}: the tooltip waits under smooth (held {tips.Held})");
            Option(to);
            Is(tips.Held == 0, $"option {to}: the timer stopped (held {tips.Held})");
            Is(Visible(id), $"option {to}: shown at once");
            UiHost.Tooltips.Call("destroyTooltip", new object[] { id });
        }
        Option("smooth");
        int shown = Create();
        await Ms(250);
        Is(Visible(shown), "smooth: shown after its wait");
        UiHost.Tooltips.Call("destroyTooltip", new object[] { shown });
        Option("instant");
        Option("smooth");
        int next = Create();
        Is(!Visible(next), "smooth set again: the next tooltip waits as a first one");
        UiHost.Tooltips.Call("destroyTooltip", new object[] { next });
        Option("");
        await Frames(2);
    }

}
#endif
