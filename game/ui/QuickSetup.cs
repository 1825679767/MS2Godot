using System.Globalization;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The first-run quick setup (ours; the client has no such screen, rules in <see cref="QuickSetupPlan"/>): three short pages
/// before login on the very first launch, display (screen mode, resolution, UI scale), controls (keyboard or pad, button
/// prompt style; a Steam Deck preselects the pad and its prompts) and text size. Skip on every page; Done or Skip stores
/// "done", so it never opens by itself again. Interface > Client > Quick setup opens it again in game.
/// A changed display asks to keep it, as the options' Graphics page does (<see cref="GameOptionDialog"/>'s keep question):
/// no answer in <see cref="KeepSeconds"/> seconds puts the old mode back.
/// </summary>
public sealed partial class QuickSetup : CanvasLayer
{
    public const string NodeName = "QuickSetupLayer";
    /// <summary>How long the display keep question waits before it reverts.</summary>
    public const int KeepSeconds = GraphicOptionPage.KeepDisplaySeconds;
    public static readonly string[] Titles = { "Display", "Controls", "Text size" };

    readonly System.Action finished;
    readonly Control[] pages = new Control[3];
    int page;
    bool closed;
    Label title, status, keepLabel, preview;
    Button back, next, skip;
    HBoxContainer navRow, keepRow;
    Button keepButton;
    static readonly StringName UiLeft = "ui_left", UiRight = "ui_right";
    OptionButton modeOption, sizeOption, scaleOption, inputOption, promptOption, textOption;
    System.Collections.Generic.List<QuickSetupPlan.SizeRow> sizes;
    (int Mode, int Row, int Width, int Height)? revertTo;
    double keepLeft;
    int keepShown = -1;
    bool steamDeck;

    QuickSetup(System.Action finished)
    {
        this.finished = finished;
        Name = NodeName;
        Layer = 30;
    }

    /// <summary>Opens the quick setup over everything; <paramref name="finished"/> runs once after Done or Skip.</summary>
    public static QuickSetup Open(System.Action finished = null)
    {
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null) return null;
        if (tree.Root.GetNodeOrNull<QuickSetup>(NodeName) is { } existing) { existing.Name = NodeName + "Old"; existing.QueueFree(); }
        var q = new QuickSetup(finished);
        tree.Root.AddChild(q);
        return q;
    }

    /// <summary>The page shown (0 display, 1 controls, 2 text size).</summary>
    public int Page => page;
    /// <summary>The display keep question is up.</summary>
    public bool AskingKeep => revertTo != null;

    public override void _Ready()
    {
        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.55f), MouseFilter = Control.MouseFilterEnum.Stop };
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(backdrop);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(center);
        var panel = StartupBackdrop.MakeFormPanel(opaque: true);
        center.AddChild(panel);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(480, 0) };
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);

        title = new Label { Name = "Title", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 18);
        box.AddChild(title);
        box.AddChild(Hint("Quick setup. Everything here can be changed later in the options. Left and right change a choice."));

        pages[0] = BuildDisplay();
        pages[1] = BuildControls();
        pages[2] = BuildText();
        foreach (var p in pages) box.AddChild(p);

        keepRow = new HBoxContainer { Name = "KeepRow", Visible = false };
        keepRow.AddThemeConstantOverride("separation", 10);
        keepLabel = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        keepRow.AddChild(keepLabel);
        keepRow.AddChild(keepButton = MakeButton("Keep", "Keep", KeepDisplay));
        keepRow.AddChild(MakeButton("Revert", "Revert", RevertDisplay));
        box.AddChild(keepRow);

        status = new Label { Name = "Status", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        status.AddThemeColorOverride("font_color", new Color(1f, 0.8f, 0.55f));
        box.AddChild(status);

        navRow = new HBoxContainer { Name = "NavRow" };
        navRow.AddThemeConstantOverride("separation", 10);
        skip = MakeButton("Skip", "Skip", Finish);
        navRow.AddChild(skip);
        navRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        back = MakeButton("Back", "Back", () => ShowPage(page - 1));
        navRow.AddChild(back);
        next = MakeButton("Next", "Next", OnNext);
        navRow.AddChild(next);
        box.AddChild(navRow);

        SetProcess(false);
        ShowPage(0);
    }

    static Label Hint(string text)
    {
        var l = new Label { Text = GameOptions.UiText(text), AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 1, 1, 0.75f) };
        return l;
    }

    // a game pad's A is not bound to ui_accept (the front end's pad layer does that for its own screens): confirm it here, as LanguagePick does
    static Button MakeButton(string name, string text, System.Action pressed)
    {
        var b = new Button { Name = name, Text = GameOptions.UiText(text), CustomMinimumSize = new Vector2(96, 34) };
        b.Pressed += () => pressed();
        b.GuiInput += e =>
        {
            if (e is InputEventJoypadButton { ButtonIndex: JoyButton.A, Pressed: true }) { b.AcceptEvent(); b.EmitSignal(BaseButton.SignalName.Pressed); }
        };
        return b;
    }

    /// <summary>A labelled choice; left and right (keys or the pad's d-pad) step through it, so no popup is needed on a pad.</summary>
    static OptionButton Choice(VBoxContainer page, string name, string label, System.Collections.Generic.IEnumerable<string> items)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        row.AddChild(new Label { Text = GameOptions.UiText(label), CustomMinimumSize = new Vector2(150, 0) });
        var o = new OptionButton { Name = name, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false };
        foreach (var it in items) o.AddItem(GameOptions.UiText(it));
        o.GuiInput += e =>
        {
            int step = e.IsActionPressed(UiLeft) ? -1 : e.IsActionPressed(UiRight) ? 1
                : e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.DpadLeft } ? -1
                : e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.DpadRight } ? 1 : 0;
            if (step == 0 || o.ItemCount == 0) return;
            o.AcceptEvent();
            int at = ((o.Selected < 0 ? 0 : o.Selected) + step + o.ItemCount) % o.ItemCount;
            o.Select(at);
            o.EmitSignal(OptionButton.SignalName.ItemSelected, at);
        };
        row.AddChild(o);
        page.AddChild(row);
        return o;
    }

    Control BuildDisplay()
    {
        var p = new VBoxContainer { Name = "DisplayPage" };
        p.AddThemeConstantOverride("separation", 8);
        var g = GameOptions.Current.GraphicOption;
        modeOption = Choice(p, "Mode", "Screen mode", QuickSetupPlan.ModeLabels);
        modeOption.Select(QuickSetupPlan.IndexOfScreenMode(g.ScreenMode));
        sizes = QuickSetupPlan.Sizes(ScreenMode.Modes.Modes);
        var labels = new string[sizes.Count];
        for (int i = 0; i < sizes.Count; i++)
            labels[i] = sizes[i].Width.ToString(CultureInfo.InvariantCulture) + " x " + sizes[i].Height.ToString(CultureInfo.InvariantCulture);
        sizeOption = Choice(p, "Size", "Resolution", labels);
        int si = QuickSetupPlan.IndexOfSize(sizes, g.Width, g.Height, g.ResolutionIndex);
        if (si >= 0) sizeOption.Select(si);
        var scales = new string[QuickSetupPlan.ScaleSteps.Length];
        for (int i = 0; i < scales.Length; i++)
            scales[i] = QuickSetupPlan.ScaleSteps[i].ToString(CultureInfo.InvariantCulture) + "%"
                + (QuickSetupPlan.ScaleSteps[i] == GameOption.Interface.DefaultExperimentalScale ? GameOptions.ChineseUi ? "（默认）" : " (Default)" : "");
        scaleOption = Choice(p, "Scale", "UI scale", scales);
        scaleOption.Select(QuickSetupPlan.NearestScaleStep(Settings.UiScale));
        p.AddChild(Hint("A larger UI scale helps on 1440p and 4K screens."));
        return p;
    }

    Control BuildControls()
    {
        var p = new VBoxContainer { Name = "ControlsPage" };
        p.AddThemeConstantOverride("separation", 8);
        steamDeck = QuickSetupPlan.SteamDeckEnv(System.Environment.GetEnvironmentVariable(OskPlatform.SteamDeckVar));
        var pre = QuickSetupPlan.Preselect(steamDeck, Movement.PadPoll.Model, CurrentPadUse(), Settings.PadPromptStyle);
        inputOption = Choice(p, "Input", "Play with", QuickSetupPlan.InputLabels);
        inputOption.Select(pre.Pad ? 1 : 0);
        promptOption = Choice(p, "Prompts", "Button prompts", PadPromptOptions.Labels);
        promptOption.Select(PadPromptOptions.ToIndex(pre.Style));
        p.AddChild(Hint(steamDeck || Movement.PadPoll.Model == PadModel.SteamDeck
            ? "Steam Deck found: the pad and its button prompts are chosen."
            : "Key and pad bindings are in the options' key settings."));
        return p;
    }

    Control BuildText()
    {
        var p = new VBoxContainer { Name = "TextPage" };
        p.AddThemeConstantOverride("separation", 8);
        var labels = new string[Ms2.Ui.Accessibility.TextSizePolicy.Choices.Length];
        int at = 0;
        for (int i = 0; i < labels.Length; i++)
        {
            labels[i] = Ms2.Ui.Accessibility.TextSizePolicy.Choices[i].Label;
            if (Ms2.Ui.Accessibility.TextSizePolicy.ParsePercent(Ms2.Ui.Accessibility.TextSizePolicy.Choices[i].Value) == Settings.TextSize) at = i;
        }
        textOption = Choice(p, "TextSize", "Text size", labels);
        textOption.Select(at);
        preview = new Label { Name = "Preview", Text = GameOptions.UiText("The quick brown fox jumps over the lazy dog."), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        p.AddChild(preview);
        textOption.ItemSelected += _ => ShowPreview();
        ShowPreview();
        return p;
    }

    void ShowPreview()
    {
        int pct = Ms2.Ui.Accessibility.TextSizePolicy.ParsePercent(Ms2.Ui.Accessibility.TextSizePolicy.Choices[System.Math.Max(0, textOption.Selected)].Value);
        preview.AddThemeFontSizeOverride("font_size", 16 * pct / 100);
    }

    /// <summary>The pad switch shown: the playing character's, else the stored default for new characters.</summary>
    static bool CurrentPadUse() => Flow.Session.Chosen?.User != null ? GameOptions.GamePad.Use : Settings.PadDefault;

    void ShowPage(int to)
    {
        page = System.Math.Clamp(to, 0, pages.Length - 1);
        for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == page;
        title.Text = GameOptions.UiText(Titles[page]) + "  (" + (page + 1).ToString(CultureInfo.InvariantCulture) + "/" + pages.Length.ToString(CultureInfo.InvariantCulture) + ")";
        back.Visible = page > 0;
        next.Text = GameOptions.UiText(page == pages.Length - 1 ? "Done" : "Next");
        status.Text = "";
        // the first choice of the page takes the focus, so a pad or the keys work at once
        var first = page == 0 ? modeOption : page == 1 ? inputOption : textOption;
        if (first.IsInsideTree()) first.GrabFocus();
        else first.Ready += first.GrabFocus;
    }

    void OnNext()
    {
        if (closed || AskingKeep) return;
        switch (page)
        {
            case 0: ApplyDisplay(); break;
            case 1: ApplyControls(); ShowPage(2); break;
            default: ApplyText(); Finish(); break;
        }
    }

    /// <summary>Display: the UI scale at once; a changed mode or size is switched (ScreenMode.Switch, the Graphics page's
    /// switch) and asked to keep; else on to the next page.</summary>
    void ApplyDisplay()
    {
        int scale = QuickSetupPlan.ScaleSteps[System.Math.Max(0, scaleOption.Selected)];
        if (scale != Settings.UiScale)
        {
            var err = Settings.SaveUiScale(scale);
            if (err != Error.Ok) GD.PushWarning($"quick setup: ui_scale not saved ({err})");
        }
        Settings.FirstRunUiScaleSuggested = 0;   // the player chose: no first-run scale banner
        var g = GameOptions.Current.GraphicOption;
        int mode = QuickSetupPlan.ScreenModeOf(modeOption.Selected);
        int row = sizeOption.Selected >= 0 && sizeOption.Selected < sizes.Count ? sizes[sizeOption.Selected].Row : g.ResolutionIndex;
        if (mode == g.ScreenMode && row == g.ResolutionIndex) { ShowPage(1); return; }
        var before = (g.ScreenMode, g.ResolutionIndex, g.Width, g.Height);
        g.ScreenMode = mode;
        g.ResolutionIndex = row;
        if (!ScreenMode.Switch(mode, row))
        {
            (g.ScreenMode, g.ResolutionIndex, g.Width, g.Height) = before;
            status.Text = GameOptions.UiText("This display mode cannot be used here.");
            return;
        }
        GameOptions.Save();
        GD.Print($"quick setup: display mode {mode} {g.Width}x{g.Height}");
        revertTo = before;
        keepLeft = KeepSeconds;
        keepShown = -1;
        keepRow.Visible = true;
        navRow.Visible = false;
        SetProcess(true);
        UpdateKeepLabel();
        keepButton.GrabFocus();
    }

    public override void _Process(double delta)
    {
        if (revertTo == null) { SetProcess(false); return; }
        keepLeft -= delta;
        if (keepLeft <= 0) { RevertDisplay(); return; }
        UpdateKeepLabel();
    }

    void UpdateKeepLabel()
    {
        int s = (int)System.Math.Ceiling(keepLeft);
        if (s == keepShown) return;   // the text only when the second changes
        keepShown = s;
        keepLabel.Text = GameOptions.ChineseUi ? $"保留当前显示设置吗？{s} 秒后将还原。" : "Keep this display? It goes back in " + s.ToString(CultureInfo.InvariantCulture) + " s.";
    }

    void KeepDisplay()
    {
        if (revertTo == null) return;
        revertTo = null;
        EndKeep();
        ShowPage(1);
    }

    /// <summary>The keep question's No or its countdown: the old mode and size back, stored again.</summary>
    public void RevertDisplay()
    {
        if (revertTo is not { } r) return;
        revertTo = null;
        var g = GameOptions.Current.GraphicOption;
        g.ScreenMode = r.Mode;
        g.ResolutionIndex = r.Row;
        ScreenMode.Switch(r.Mode, r.Row);
        g.Width = r.Width;
        g.Height = r.Height;
        GameOptions.Save();
        modeOption.Select(QuickSetupPlan.IndexOfScreenMode(r.Mode));   // perf-ok: OptionButton.Select, not LINQ
        int si = QuickSetupPlan.IndexOfSize(sizes, r.Width, r.Height, r.Row);
        if (si >= 0) sizeOption.Select(si);   // perf-ok: OptionButton.Select, not LINQ
        EndKeep();
        status.Text = GameOptions.UiText("The display was put back.");
        modeOption.GrabFocus();
    }

    void EndKeep()
    {
        SetProcess(false);
        keepRow.Visible = false;
        navRow.Visible = true;
    }

    /// <summary>Controls: the pad switch (the default for new characters, and the playing character's own in game) and the
    /// button prompt style, saved as the options' Experimental page saves it.</summary>
    void ApplyControls()
    {
        bool pad = inputOption.Selected == 1;
        var err = Settings.SavePadDefault(pad);
        if (err != Error.Ok) GD.PushWarning($"quick setup: pad_default not saved ({err})");
        if (Flow.Session.Chosen?.User != null && GameOptions.GamePad.Use != pad)
            GameOptions.SetGamepadEnabled(GameOptions.GamePad, pad, notify: pad);
        new ExperimentalOptions().SaveChoices(new[]
        {
            new System.Collections.Generic.KeyValuePair<string, int>(PadPromptOptions.Key, System.Math.Max(0, promptOption.Selected)),
        });
    }

    void ApplyText()
    {
        var value = Ms2.Ui.Accessibility.TextSizePolicy.Choices[System.Math.Max(0, textOption.Selected)].Value;
        new ExperimentalOptions().SaveChoiceValues(new[] { new System.Collections.Generic.KeyValuePair<string, string>("text_size", value) });
    }

    /// <summary>Done or Skip: an open keep question reverts, the state becomes done, the layer goes and the caller goes on.</summary>
    public void Finish()
    {
        if (closed) return;
        RevertDisplay();
        closed = true;
        var err = Settings.SaveQuickSetupState(QuickSetupPlan.Done);
        if (err != Error.Ok) GD.PushWarning($"quick setup: state not saved ({err})");
        GD.Print("quick setup: done");
        QueueFree();
        finished?.Invoke();
    }

    /// <summary>For the check scene: Next as the button does.</summary>
    public void PressNext() => OnNext();
    /// <summary>For the check scene: Back as the button does.</summary>
    public void PressBack() { if (!AskingKeep) ShowPage(page - 1); }
    /// <summary>For the check scene: picks a choice of the page (Mode, Size, Scale, Input, Prompts, TextSize).</summary>
    public void Pick(string name, int index)
    {
        var o = name switch
        {
            "Mode" => modeOption, "Size" => sizeOption, "Scale" => scaleOption,
            "Input" => inputOption, "Prompts" => promptOption, "TextSize" => textOption, _ => null,
        };
        if (o == null || index < 0 || index >= o.ItemCount) return;
        o.Select(index);
        o.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }
    /// <summary>For the check scene: the selected index of a choice (-1 when unknown).</summary>
    public int Picked(string name) => name switch
    {
        "Mode" => modeOption.Selected, "Size" => sizeOption.Selected, "Scale" => scaleOption.Selected,
        "Input" => inputOption.Selected, "Prompts" => promptOption.Selected, "TextSize" => textOption.Selected, _ => -1,
    };
}
