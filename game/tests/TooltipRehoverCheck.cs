#if MS2_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Ms2.Devtools;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/tooltip_rehover.tscn, needs the game data): item tooltips in the tooltip layer's movie
/// (CommonTooltip, the "Original windows" option), made and destroyed the way a hover over a bag cell does. A second hover over the same item parses
/// no html without images again (an IMG's box is the field's own), makes no text definition again and builds no text node
/// again (the fields take the nodes the last tooltip's fields let go, FieldText.Pool). Each hover still builds a new tooltip,
/// as the client's createTooltip does; only its fields' text and text nodes are taken from the earlier build.
/// Every tooltip's fields (their text, lines and run styles) equal those of the same tooltip built with nothing kept:
/// after another item (an enchant and sockets change the item's tooltip), after a tooltip destroyed in the frame it was
/// made, and at another window size. A second sweep over the game menu's drop-down entries builds no text node: each
/// entry's roll over and roll out go to its state's frame, whose label is a new text field, and that field takes the node
/// the last frame's label let go. Quits with 0 when all hold, else 1.
/// </summary>
public partial class TooltipRehoverCheck : Node
{
    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"tooltip rehover: {e}"); GetTree().Quit(1); }
    }

    int nextId = 9000;

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static void Fields(Node n, List<FieldText> into)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is FieldText f) into.Add(f);
            Fields(c, into);
        }
    }

    // the shown tooltip's fields: each one's text, line count and run styles, in tree order
    static string Signature(TooltipLayer layer)
    {
        var fields = new List<FieldText>();
        Fields(layer.Movie, fields);
        var sb = new StringBuilder();
        foreach (var f in fields)
        {
            if (f.Node is not { } t || !IsInstanceValid(t)) { sb.Append("(unbuilt)\n"); continue; }
            string text = t.Text;
            sb.Append(text.Length).Append(':').Append(text).Append('|').Append(t.NumLines).Append('|');
            for (int i = 0; i < text.Length; i++) { var st = t.StyleAt(i); if (!st.IsPlain) sb.Append(i).Append('=').Append(st.GetHashCode()).Append(','); }
            sb.Append('\n');
        }
        return $"{fields.Count} fields\n{sb}";
    }

    async System.Threading.Tasks.Task Run()
    {
        var fails = new List<string>();
        void Is(bool ok, string what) { if (!ok) fails.Add(what); }
        Settings.OriginalInventory = true;      // the movie's tooltip is what this looks at
        var layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("tooltip rehover: no data"); GetTree().Quit(1); return; }
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var model = new UiModel(GameTables.Shared(assets.Packs, assets.Language));
        var rect = new Dictionary<string, object> { ["x"] = 400.0, ["y"] = 200.0, ["width"] = 40.0, ["height"] = 40.0 };

        var plain = new ItemBrowserSettings();
        var enchanted = new ItemBrowserSettings { Enchant = 5, Sockets = 2 };
        var items = new (string Name, int Id, ItemBrowserSettings S)[]
        {
            ("gear", 11400016, plain), ("gear +5 two sockets", 11400016, enchanted), ("socketed gear", 11200006, enchanted),
        };
        object Data(int id, ItemBrowserSettings s) => ItemBrowserModel.Build(model, id, s) is { } b ? b.Tooltip : null;

        int shown = 0;
        async System.Threading.Tasks.Task<string> Hover(int id, ItemBrowserSettings s, bool closeAtOnce = false)
        {
            var data = Data(id, s);
            if (data == null) { fails.Add($"item {id} has no tooltip data"); return ""; }
            int tid = ++nextId;
            UiHost.Tooltips.Call("createTooltip", new object[] { tid, data, rect });
            shown = layer.Controller.Open.Count;
            if (closeAtOnce) { UiHost.Tooltips.Call("destroyTooltip", new object[] { tid }); await Frames(3); return ""; }
            await Frames(4);
            var sig = Signature(layer);
            UiHost.Tooltips.Call("destroyTooltip", new object[] { tid });
            await Frames(2);
            return sig;
        }

        // the tooltip movie is loaded once its root took initializeClass: a createTooltip before that is dropped
        for (int i = 0; i < 600 && UiHost.Tooltips != null; i++)
        {
            await Frames(1);
            var probe = ++nextId;
            UiHost.Tooltips.Call("createTooltip", new object[] { probe, Data(items[0].Id, items[0].S), rect });
            bool up = layer.Controller.Open.Count > 0;
            UiHost.Tooltips.Call("destroyTooltip", new object[] { probe });
            if (up) break;
        }
        Is(UiHost.Tooltips != null, "no tooltip layer controller");
        await Frames(4);

        async System.Threading.Tasks.Task<string> Cold(int id, ItemBrowserSettings s)
        {
            TextNode.Parsed.Clear(); FieldText.ClearDefs();
            return await Hover(id, s);
        }

        var cold = new string[items.Length];
        for (int i = 0; i < items.Length; i++) cold[i] = await Cold(items[i].Id, items[i].S);
        for (int i = 0; i < items.Length; i++) Is(cold[i].Length > 20 && !cold[i].StartsWith("0 fields"), $"the {items[i].Name} tooltip shows no fields");
        Is(cold[0] != cold[1], "the enchanted gear's tooltip equals the plain one (the check cannot see an item change)");

        // warm: every item after the others, the first one twice
        TextNode.Parsed.Clear(); FieldText.ClearDefs();
        await Hover(items[0].Id, items[0].S);
        int parses = TextNode.HtmlParses, made = FieldText.DefsMade, nodes = TextNode.Made;
        var again = await Hover(items[0].Id, items[0].S);
        int reParses = TextNode.HtmlParses - parses, reMade = FieldText.DefsMade - made, reNodes = TextNode.Made - nodes;
        int fieldCount = again.Length > 0 ? int.Parse(again[..again.IndexOf(' ')]) : 0;
        GD.Print($"tooltip rehover: second hover parsed {reParses} htmls, made {reMade} text definitions, built {reNodes} text nodes for {fieldCount} fields, shown {shown}");
        Is(reParses == 0, $"a second hover over the same item parsed {reParses} htmls without images again");
        Is(reMade == 0, $"a second hover over the same item made {reMade} text definitions again");
        Is(fieldCount > 0 && reNodes == 0, $"a second hover over the same item built {reNodes} text nodes again for its {fieldCount} fields");
        Is(again == cold[0], "the second hover's fields differ from the tooltip built with nothing kept");
        for (int i = 1; i < items.Length; i++) Is(await Hover(items[i].Id, items[i].S) == cold[i], $"the {items[i].Name} tooltip after another item differs from its cold build");
        Is(await Hover(items[0].Id, items[0].S) == cold[0], "the gear tooltip after the others differs from its cold build");

        // the bag sweep: every gear and consumable of a full bag once, then again; the second round builds nothing new
        var live = new ItemBrowserSettings { Rarity = 4, Enchant = 10, Sockets = 2 };
        var sweep = new List<(int Id, ItemBrowserSettings S)>();
        foreach (int id in new[] { 11300451, 11400397, 11500317, 11600392, 11700419, 11400003, 11400012, 11500006, 11600002, 11700027, 15100002, 15300005 }) sweep.Add((id, live));
        foreach (int id in new[] { 20000004, 20000013, 20000005, 20000006, 20000007, 20000008, 20000009 }) sweep.Add((id, plain));
        sweep.RemoveAll(x => Data(x.Id, x.S) == null);
        foreach (var (id, s) in sweep) await Hover(id, s);
        parses = TextNode.HtmlParses; made = FieldText.DefsMade; nodes = TextNode.Made;
        foreach (var (id, s) in sweep) await Hover(id, s);
        reParses = TextNode.HtmlParses - parses; reMade = FieldText.DefsMade - made; reNodes = TextNode.Made - nodes;
        GD.Print($"tooltip rehover: second round over {sweep.Count} items parsed {reParses} htmls, made {reMade} text definitions, built {reNodes} text nodes");
        Is(sweep.Count >= 12, $"only {sweep.Count} sweep items have tooltip data");
        Is(reParses == 0, $"a second round over the bag parsed {reParses} htmls without images again");
        Is(reMade == 0, $"a second round over the bag made {reMade} text definitions again");
        Is(reNodes == 0, $"a second round over the bag built {reNodes} text nodes again");

        // a tooltip destroyed in the frame it was made (the bag closed mid-hover), then the next one
        await Hover(items[1].Id, items[1].S, closeAtOnce: true);
        Is(await Hover(items[1].Id, items[1].S) == cold[1], "the tooltip after one destroyed at once differs from its cold build");

        // another window size: the fields are built at the new scale
        var root = GetTree().Root;
        var size0 = root.Size;
        root.Size = new Vector2I(size0.X * 3 / 4, size0.Y * 3 / 4);
        await Frames(4);
        var small = await Hover(items[2].Id, items[2].S);
        var smallCold = await Cold(items[2].Id, items[2].S);
        Is(small == smallCold, "at another window size a tooltip differs from its cold build");
        root.Size = size0;
        await Frames(4);
        Is(await Hover(items[2].Id, items[2].S) == cold[2], "back at the first size a tooltip differs from its cold build");

        // the game menu's drop-down entries (GameMenuRenderer, a CLIK ListItemRenderer): each roll over and roll out goes to
        // its state's frame, whose label is a new text field; the second sweep takes the nodes the first one let go
        var menu = new MovieDialog(assets, new GameMenuController { Table = GameMenuTable.Load(assets.Packs, model.IsFeatureEnabled) }, model, new Vector2(1280, 720));
        AddChild(menu);
        await Frames(30);
        var p = menu.Player;
        Ms2.Avm2.Flash.AsDisplayObject Renderer(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            for (; o != null; o = o.Parent) if (o.Class?.LocalName is "GameMenuRenderer" or "UIGameMenuDialog_renderer") return o;
            return null;
        }
        static Ms2.Avm2.Flash.AsDisplayObject Under(Ms2.Avm2.Flash.AsDisplayObject o, string name)
        {
            for (var a = o; a != null; a = a.Parent) if (a.InstanceName == name) return o;
            return null;
        }
        // the character group's button; its roll over opens the list (SystemDropdown.handleMouseRollOver -> showDropdown)
        var groupHits = new List<(double X, double Y)>();
        for (double y = 0; y < p.StageH; y += 4) for (double x = 0; x < p.StageW; x += 4)
            if (Under(p.MouseTarget(x, y), "charactergroup") != null) groupHits.Add((x, y));
        Is(groupHits.Count > 0, "no character group button in the game menu");
        var groupAt = groupHits.Count > 0 ? groupHits[groupHits.Count / 2] : default;
        var entries = new List<(double X, double Y)>();
        if (groupHits.Count > 0)
        {
            p.MouseMove(groupAt.X, groupAt.Y);
            // the list takes no hit test until its 200 ms fade in ends (SystemDropdown.onTweenComplete)
            await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
            await Frames(2);
            var seen = new HashSet<Ms2.Avm2.Flash.AsDisplayObject>();
            for (double y = 0; y < p.StageH; y += 4) for (double x = 0; x < p.StageW; x += 4)
                if (Renderer(p.MouseTarget(x, y)) is { } r && seen.Add(r)) entries.Add((x + 8, y + 6));
        }
        async System.Threading.Tasks.Task<int> SweepMenu()
        {
            int before = TextNode.Made;
            foreach (var (x, y) in entries) { p.MouseMove(x, y); await Frames(2); }
            p.MouseMove(groupAt.X, groupAt.Y);
            await Frames(2);
            return TextNode.Made - before;
        }
        int firstSweep = await SweepMenu();
        int secondSweep = await SweepMenu();
        GD.Print($"tooltip rehover: game menu entries {entries.Count}, first sweep built {firstSweep} text nodes, second sweep built {secondSweep}");
        Is(entries.Count >= 5, $"only {entries.Count} game menu entries under the pointer");
        Is(firstSweep > 0, "the first sweep over the game menu built no text node (the check cannot see a state frame)");
        Is(secondSweep == 0, $"a second sweep over the game menu entries built {secondSweep} text nodes again");
        menu.QueueFree();

        if (fails.Count > 0)
        {
            var dir = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("SCENES_OUT") ?? ".", "tooltip-rehover");
            System.IO.Directory.CreateDirectory(dir);
            for (int i = 0; i < items.Length; i++) System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"cold{i}.txt"), cold[i]);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "again.txt"), again);
        }
        GD.Print($"tooltip rehover: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
#endif
