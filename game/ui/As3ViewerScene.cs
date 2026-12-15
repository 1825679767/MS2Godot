#if MS2_TESTHOOKS
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using FlashPlayer = Ms2.Avm2.Flash.Player;
using AsName = Ms2.Avm2.Name;
using Ms2.Formats.Pack;

namespace Ms2Godot.Ui;

/// <summary>
/// Development scene for the ActionScript route: runs UI movies' own AS3 (Ms2.Avm2) and draws them with <see cref="As3View"/>.
/// Args after `--`: --movie NAME [--scenario login|login-id|minimap|expbar|questlog] [--out FILE.png] [--frames N] [--gen DLL]
/// [--oracle] [--tab N --subtab N --scroll N]. --gen loads the translated movie code (tools/UiGen); --oracle runs the
/// interpreter anyway. The questlog scenario is the quest log driven by its client controller over the shot fixture's
/// quest state (QuestShotState, not game data).
/// Without --out the movie stays up and takes mouse and keyboard input.
/// </summary>
public partial class As3ViewerScene : Control
{
    string movie = "uilogindialog", scenario, outFile; int frames = 30, tab = 1, subTab = 0, scroll = 0;
    As3View view; int wait = -1;

    public override void _Ready()
    {
        var a = TestHooks.Args();
        for (int i = 0; i + 1 < a.Length; i++)
        {
            if (a[i] == Flag.MOVIE) movie = a[i + 1];
            if (a[i] == Flag.SCENARIO) scenario = a[i + 1];
            if (a[i] == Flag.OUT) outFile = a[i + 1];
            if (a[i] == Flag.FRAMES) frames = int.Parse(a[i + 1]);
            if (a[i] == Flag.GEN) GD.Print($"translated code: {GeneratedCode.LoadAssembly(a[i + 1])} blocks");
            if (a[i] == Flag.TAB) tab = int.Parse(a[i + 1]);
            if (a[i] == Flag.SUBTAB) subTab = int.Parse(a[i + 1]);
            if (a[i] == Flag.SCROLL) scroll = int.Parse(a[i + 1]);
        }
        if (System.Array.IndexOf(a, Flag.ORACLE) >= 0) Interp.UseOracle = true;
        if (scenario == "questlog") movie = "uiquestdialog";
        var data = Settings.DataDir;
        if (string.IsNullOrEmpty(data)) { GD.PushError("need MS2_DATA"); GetTree().Quit(2); return; }
        RenderingServer.SetDefaultClearColor(new Color(0.35f, 0.5f, 0.35f));
        var packs = new PackSet(data);
        var assets = new UiAssets(packs);
        var src = new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        var (rt, p) = src.Open(movie, r => r.Budget = 20_000_000);
        rt.Trace = s => GD.Print("[as3] " + s);
        p.External = (n, args) => { GD.Print($"[ExternalInterface] {n}({string.Join(", ", args.Select(Rt.Describe))})"); return null; };
        view = new As3View(p, assets) { AutoPlay = outFile == null };
        // the game runs its movies with the stage at the window size (noScale); the movies scale themselves (Common.getUIScale)
        var size = GetViewportRect().Size;
        p.StageW = size.X; p.StageH = size.Y;
        view.StageScale = 1;
        AddChild(view);
        if (scenario == "questlog")
        {
            QuestLogScenario(packs, p);
            foreach (var e in rt.Errors) GD.PushWarning("[as3 error] " + e);
            if (outFile != null) { for (int i = 0; i < frames; i++) p.Tick(); view.Sync(); wait = 4; }
            return;
        }
        if (!p.Start()) GD.PushWarning("construct failed");
        for (int i = 0; i < 5; i++) p.Tick();
        // the client's dialog wrapper invokes "alignment" on the movie's entity (ASGameEntity::vfunc_25)
        if (p.FindOwner("alignment") is { } al) p.Call(al, "alignment");
        // a dialog is shown by the client's UIDialog open path (m_30->Invoke("startOpen"))
        if (p.FindOwner("startOpen") is { } op) { p.RT.SetProperty(op, AsName.Public("visible"), Rt.True); p.Call(op, "startOpen"); }
        RunScenario(p);
        foreach (var e in rt.Errors) GD.PushWarning("[as3 error] " + e);
        if (outFile != null) { for (int i = 0; i < frames; i++) p.Tick(); view.Sync(); wait = 4; }
    }

    void QuestLogScenario(PackSet packs, FlashPlayer p)
    {
        var table = Ms2.Quest.QuestTable.Load(packs, new Ms2.Formats.World.GameStrings(packs, GameOptions.StringLanguage).Languages, Ms2.Ui.LobbyFeatures.LocaleOf(packs), _ => true);
        var fd = Ms2.Formats.World.FieldData.Document(packs);
        var log = new Ms2.Quest.QuestLog(table, new Ms2.Quest.QuestShotState(table, 30))
        { Meta = Ms2.Quest.FieldMeta.Load(packs), FieldCodes = Ms2.Quest.QuestTable.FieldCodes(packs, fd) };
        var c = new Ms2.Ui.Hud.QuestDialogController { Log = log, OpenTab = tab, OpenSubTab = subTab };
        var model = new Ms2.Ui.UiModel(new Ms2.Ui.GameTables(packs, GameOptions.StringLanguage));
        Ms2.Ui.UiFixture.Apply(model);
        var h = new Ms2.Ui.UiHost(p, c, model);
        GD.Print($"quest log: {(Interp.UseOracle ? "oracle" : GeneratedCode.Count > 0 ? "translated" : "interpreter")} load={h.Load()}");
        for (int i = 0; i < 30; i++) p.Tick();
        if (scroll != 0) h.Set(h.Child("m_questList"), "scrollPosition", scroll);
    }

    void RunScenario(FlashPlayer p)
    {
        switch (scenario)
        {
            case "login":
            case "login-id":
            {
                var dlg = p.FindOwner("onEnterKey");
                if (dlg == null) return;
                var id = (AsDisplayObject)p.RT.GetProperty(p.RT.GetProperty(dlg, AsName.Public("m_inputID")), AsName.Public("textField"));
                var b = id.GetBounds(null);
                p.Click(b.X + b.W / 2, b.Y + b.H / 2); p.Tick();
                if (p.Focus is AsTextField ft) ft.setSelection(0, ft.Text.Length);
                foreach (var ch in "tester") p.Key(char.ToUpperInvariant(ch), ch, true);
                p.Tick();
                if (scenario == "login-id") break;   // the restored client's id_typed shot: the id typed, the caret in its field
                p.Call(dlg, "onTabKey"); p.Tick();
                foreach (var ch in "secret") p.Key(char.ToUpperInvariant(ch), ch, true);
                break;
            }
            case "minimap":
            {
                var dlg = p.FindOwner("createEntity");
                if (dlg == null) return;
                int x = 60;
                foreach (var kind in new[] { "portal", "friendly", "enemy", "taming_pet" })
                {
                    p.Call(dlg, "createEntity", p.NewObject(("mcname", kind), ("frame", kind), ("layer", kind), ("x", x), ("y", 90), ("visible", true),
                        ("showtext", false), ("showguide", false), ("name", kind)));
                    x += 40;
                }
                break;
            }
            case "expbar":
            {
                var dlg = p.FindOwner("setExp");
                if (dlg != null) p.Call(dlg, "setExp", 42.5, 10.0, "42.50%", 3);
                break;
            }
            case "saturation":
            {
                // the dye palette (component_v1 export_custom_palette, which the dye and beauty shop movies place) with its
                // saturation bar coloured by the bar's own setRGB (GradientButton.drawLinearRGB: a linear gradient fill),
                // scaled 1.5 times on the stage
                object pal = null;
                p.RT.Guard("palette", null, p.RT, r => pal = r.Construct(r.GetClass("export_custom_palette"), System.Array.Empty<object>()));
                if (pal is not AsDisplayObject d) { GD.PushError("saturation: no export_custom_palette"); return; }
                d.x = 100; d.y = 60; d.scaleX = d.scaleY = 1.5;
                p.Stage.addChild(d);
                var bar = (AsDisplayObject)p.RT.GetProperty(pal, AsName.Public("m_saturation"));
                p.Call(bar, "setRGB", 0xCC3366u);
                var b = bar.GetBounds(null);
                GD.Print($"saturation bar at {b.X:0.#},{b.Y:0.#} {b.W:0.#}x{b.H:0.#}");
                break;
            }
        }
    }

    public override void _Process(double delta)
    {
        if (wait < 0 || --wait > 0) return;
        GetViewport().GetTexture().GetImage().SavePng(outFile);
        GD.Print("saved " + outFile);
        GetTree().Quit();
    }
}
#endif
