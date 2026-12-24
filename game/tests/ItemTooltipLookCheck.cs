using System.Globalization;
using System.Text;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Shows an item tooltip for every part one can have (res://tests/item_tooltip_look.tscn, needs the game data and a display).
/// Each sample is what <see cref="ItemTooltip"/> makes for a real item, some with one part set on top, so that every part is
/// seen alone and all of them together.
/// Args after "--": --out DIR saves a picture per sample; --only TEXT takes the samples whose name has the text;
/// --wait N lets each stand N frames before its picture;
/// --items ID,ID adds those items as samples "id_ID" (their first hover in this run);
/// --boxes DIR writes where each drawn piece of a tooltip lies; --same checks instead that the original tooltip and ours lie at
/// the same place, and that an open one follows the options; --every I/N compares the texts of every item instead. Quits with 0 when every sample showed, else 1.
/// </summary>
public partial class ItemTooltipLookCheck : Node
{
    sealed record Sample(string Name, IDictionary<string, object> Data);

    UiModel model;
    readonly List<Sample> samples = new();

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"item tooltip look: {e}"); GetTree().Quit(1); }
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    string Common(string key) => model.Tables.Common(key) ?? key;

    Dictionary<string, object> ById(int id, int rank = 1, int flags = 0)
    {
        var t = new ItemTooltip(model, flags) { Localize = k => k };
        return t.FillById(id, rank) ? new Dictionary<string, object>(t.Data) : null;
    }

    Dictionary<string, object> Bag(int id, int rank, int flags = 0x80)
    {
        var item = Item.Create(model.Tables.Items, id, rank);
        var t = new ItemTooltip(model, flags) { Localize = k => k };
        return item != null && t.Fill(item) ? new Dictionary<string, object>(t.Data) : null;
    }

    void Add(string name, IDictionary<string, object> data)
    {
        if (data == null) GD.Print($"item tooltip look: {name}: not in this data");
        else samples.Add(new Sample(name, data));
    }

    List<ItemData> rows;

    /// <summary>Every item with a name, in id order.</summary>
    List<ItemData> Rows() => rows ??= model.Tables.ItemNameIds().Order().Select(i => model.Tables.Items.Get(i)).Where(d => d != null).ToList();

    int First(Func<ItemData, bool> pick, int skip = 0)
    {
        foreach (var d in Rows())
            if (pick(d) && skip-- == 0) return d.Id;
        return 0;
    }

    static Dictionary<string, object> With(Dictionary<string, object> data, params (string Key, object Value)[] parts)
    {
        if (data == null) return null;
        var res = new Dictionary<string, object>(data);
        foreach (var (k, v) in parts) res[k] = v;
        return res;
    }

    void MakeSamples()
    {
        int gear = new[] { 11300451, 11400016, 11200006 }.First(i => model.Tables.Items.Get(i) != null);
        int plain = First(d => d.Type == 2 && !d.IsCashItem && d.IconPath.Length != 0);
        Dictionary<string, object> Plain() => ById(plain);
        for (int rank = 1; rank <= 6; rank++) Add($"grade{rank}", ById(gear, rank));
        Add("plain", Plain());
        Add("bare", new Dictionary<string, object> { ["tooltip"] = "export_common_tooltip_kindsItem", ["itemName"] = "Name", ["itemGrade"] = 1, ["iconPath"] = Plain()["iconPath"] });
        Dictionary<string, object> Bare() => new(samples.First(s => s.Name == "bare").Data);
        Add("bag_gear", Bag(gear, 4));
        var pair = new ItemTooltip(model, 0x80) { Localize = k => k };
        var (a, b) = (Item.Create(model.Tables.Items, gear, 3), Item.Create(model.Tables.Items, gear, 4));
        Add("compare", pair.FillCompare(a, b) ? pair.Data : null);

        // each flag of the header
        foreach (var key in new[] { "itemCash", "itemSkin", "itemPcBang", "itemVIP", "itemWedding", "itemPet", "itemPiece", "itemPetSkin", "ugctag", "itemIconLock", "itemIconUnLock", "dropShadowDisable" })
            Add("flag_" + key, With(Bare(), (key, key == "itemPcBang" ? 1 : true)));
        foreach (int r in new[] { 1, 2, 3, 4, 5, 6 }) Add("petrank" + r, With(Bare(), ("itemPetRank", r)));
        Add("quest_begin", With(Bare(), ("questBeginAble", 1), ("itemQuestInfo", Common("s_msg_tooltip_equip_quest_info"))));
        Add("quest_progress", With(Bare(), ("questProgress", 1), ("itemQuestInfo", Common("s_msg_tooltip_equip_quest_info"))));
        Add("gemlevel", With(Bare(), ("gemstoneLevel", 9)));
        Add("enchant15", With(Bare(), ("gemstoneLevel", 15)));
        Add("season", With(Bare(), ("itemSeason", "12")));
        Add("unlimited", With(Bare(), ("unlimited", 12)));
        Add("movie", With(Bare(), ("itemMovie", First(d => d.Movie.Length != 0) is > 0 and int m ? model.Tables.Items.Get(m).Movie : "")));

        // each text part
        string shortText = Common("s_msg_dclick_usable"), longText = string.Join(" ", Enumerable.Repeat(shortText, 6));
        foreach (var key in new[] { "itemKinds", "itemDescription", "itemGuideDescription", "itemDamage", "notExchange", "extraComment", "customizeColor", "itemSellPrice", "itemCreateTime",
                     "designOrgItemName", "itemUsePeriod", "itemManufacture", "ugcItemLimitRegister", "itemLockInfo", "itemEquip", "enableUseDbClick", "enablePreview", "enableCompareSwap", "enablePuton",
                     "itemStatus", "itemSocket", "itemMerge" })
        {
            Add("text_" + key, With(Bare(), (key, shortText)));
            Add("long_" + key, With(Bare(), (key, longText)));
        }
        Add("long_name", With(Bare(), ("itemName", longText)));
        Add("extra_center", With(Bare(), ("extraComment", shortText), ("extraCommentAlign", "center")));
        static Dictionary<string, object> Row(string t, string c) => new() { ["text"] = t, ["color"] = c };
        Add("extra_rows", With(Bare(), ("extraDescription", new List<object> { Row(shortText, "aaaaaa"), Row(shortText, "ff4040"), Row(longText, "aaaaaa") })));
        Add("stat_text", With(Bare(), ("statDescription", new Dictionary<string, object> { ["type"] = 0, ["text"] = longText })));
        Add("stat_value", With(Bare(), ("statDescription", new Dictionary<string, object> { ["type"] = 2, ["title"] = "Attack", ["extraup"] = 0, ["min"] = 1234, ["max"] = 5678 })));
        Add("gauge", With(Bare(), ("itemStatus", "Row\nEXPgauge:\n\n<font color='#ff0000'>Next</font>"), ("itemEnchantExpString", "30 / 100"), ("itemEnchantExpPercent", 30)));
        for (uint idx = 0; idx < 8; idx++)
            Add("superchat_idx" + idx, With(Bare(), ("previewSuperWorldChat", new Dictionary<string, object> { ["text"] = shortText, ["colorIdx"] = idx })));
        Add("sell_and_line", With(Bare(), ("notExchange", "Cannot be traded"), ("itemSellPrice", "120")));
        Add("sell_and_lines", With(Bare(), ("notExchange", "Cannot be traded\nCannot be sold\nBound"), ("itemSellPrice", "120")));
        Add("movie_and_hints", With(Bare(), ("itemMovie", First(d => d.Movie.Length != 0) is > 0 and int mh ? model.Tables.Items.Get(mh).Movie : ""),
            ("enablePuton", "Put on"), ("extraComment", shortText), ("enableUseDbClick", "Use"), ("itemMerge", "Merge")));
        Dictionary<string, object> Market(string desc, string tag) => new()
            { ["seller"] = "Seller", ["desc"] = desc, ["tag"] = tag, ["sellcount"] = "12", ["selldate"] = "-", ["sellprice"] = "1,200<img src = 'export_common_icon_merat' vspace = '-4'>< / img>" };
        Add("market", With(Bare(), ("marketDesc", Market("Text", "tag"))));
        Add("market_long", With(Bare(), ("marketDesc", Market(longText, longText))));
        Add("market_bare", With(Bare(), ("marketDesc", Market("", ""))));
        Add("text_boxes", With(Bare(), ("textBgArr", new List<object> { longText, "Two\nrows", "One" })));
        Add("extra_texts_long_last", With(Bare(), ("textBgArr", new List<object> { "One", "Two\nrows", longText })));
        // the order of the boxes, from both ends of the member list, and with some of them only
        var boxes = new List<(string, object)>
        {
            ("itemMovie", First(d => d.Movie.Length != 0) is > 0 and int mo ? model.Tables.Items.Get(mo).Movie : ""), ("enableCompareSwap", "Swap"), ("enableUseDbClick", "Use"),
            ("previewSuperWorldChat", new Dictionary<string, object> { ["text"] = "Chat", ["colorIdx"] = 1u }), ("enablePreview", "Preview"), ("itemDamage", "Damage"),
            ("itemStatusSet", new List<object> { "Set" }), ("itemCompare", new List<object> { Change("HP", "statValue", 120, true) }), ("itemMerge", "Merge"), ("itemQuestInfo", "Quest"),
            ("extraComment", "Comment"), ("customizeColorData", new Dictionary<string, object> { ["color"] = Colour(0xffff8040), ["desc"] = "Colour" }), ("enablePuton", "Put on"),
            ("ugcItemLimitRegister", "Limit"), ("petEvolution", "Evolution"), ("itemLockInfo", "Lock"),
            ("marketDesc", Market("Text", "")), ("textBgArr", new List<object> { "Extra" }),
        };
        Add("order_a", With(Bare(), boxes.ToArray()));
        Add("order_b", With(Bare(), Enumerable.Reverse(boxes).ToArray()));
        Add("order_c", With(Bare(), boxes.Where((_, i) => i % 2 == 0).ToArray()));
        Add("order_d", With(Bare(), boxes.Where((_, i) => i % 2 == 1).ToArray()));
        foreach (string left in new[] { "itemMovie", "itemMerge", "enablePuton" })
            Add("order_no_" + left, With(Bare(), boxes.Where(b => b.Item1 != left).ToArray()));
        // which boxes stay in the first column when the panel leaves less and less room
        var small = boxes.Where(b => b.Item1 != "itemMovie").Append(("itemPackageList", new List<object> { new Dictionary<string, object> { ["itemName"] = "Row", ["itemGrade"] = 1, ["itemCount"] = 1 } })).ToArray();
        string Lines(int n) => string.Join("\n", Enumerable.Repeat("Line", n));
        for (int n = 38; n > 0; n -= 2)
            Add("fill_" + n.ToString("00"), With(With(Bare(), ("itemDescription", Lines(n))), small));
        foreach (int n in new[] { 6, 24 })
            Add("fill_compare_" + n, new Dictionary<string, object>
            {
                ["tooltip"] = "export_common_tooltip_tooltipCompare",
                ["rhsTooltip"] = With(With(Bare(), ("itemDescription", Lines(n))), small), ["lhsTooltip"] = With(Bare(), ("itemDescription", Lines(n)), ("itemDamage", "Damage")),
            });
        foreach (int type in new[] { 1, 3 })
            Add("stat_type" + type, With(Bare(), ("statDescription", new Dictionary<string, object> { ["type"] = type, ["title"] = "Attack", ["text"] = "Text", ["min"] = 12, ["max"] = 56 })));
        Add("evolution", With(Bare(), ("petEvolution", "Evolution" + "gauge:\n\n"), ("petEvolutionGauge", "3 / 10"), ("petEvolutionPercent", 30)));
        foreach (int p in new[] { 0, 100 })
            Add("evolution_" + p, With(Bare(), ("petEvolution", "Evolution" + "gauge:\n\n"), ("petEvolutionGauge", p + " / 100"), ("petEvolutionPercent", p)));
        Add("gauge_full", With(Bare(), ("itemStatus", "Row\nEXPgauge:\n\n<font color='#ff0000'>Next</font>"), ("itemEnchantExpString", "100 / 100"), ("itemEnchantExpPercent", 100)));
        Add("set_two", With(Bare(), ("itemStatusSet", new List<object> { "First\nrow", "Second\nrow\nrow" })));
        static Dictionary<string, object> Change(string n, string k, double v, bool up) => new() { ["statName"] = n, [k] = v, ["up"] = up };
        Add("compare_rows", With(Bare(), ("itemCompare", new List<object> { Change("HP", "statValue", 120, true), Change("Attack", "statRate", 0.15, false), Change("Defense", "statValue", 7, false) })));
        Add("superchat", With(Bare(), ("previewSuperWorldChat", new Dictionary<string, object> { ["text"] = shortText, ["colorIdx"] = 1u })));
        static Dictionary<string, object> Colour(uint c) => new() { ["realColor"] = c, ["visibleColor"] = c };
        Add("colours", With(Bare(), ("customizeColorData", new Dictionary<string, object> { ["color"] = Colour(0xffff8040), ["desc"] = shortText })));
        // real items
        Add("item_furnishing", ById(First(d => model.Tables.Housing?.Get(d.Id) != null)));
        Add("item_set_furnishing", ById(First(d => model.Tables.Housing?.Get(d.Id) is { SetItemId: not 0 })));
        Add("item_pet", Bag(First(d => d.IsPetItem), 3));
        Add("item_pet_id", ById(First(d => d.IsPetItem), 3));
        Add("item_gem", ById(First(d => d.IsGemstone), 4));
        Add("item_cash", ById(First(d => d.IsCashItem)));
        Add("item_skin", ById(First(d => d.HasSkinType)));
        Add("item_piece", ById(First(d => d.IsPieceItem)));
        Add("item_story", Bag(First(d => d.FunctionName == "StoryBook"), 1));
        Add("item_superchat", ById(First(d => d.FunctionName == "SuperWorldChat")));
        Add("item_emoticon", ById(First(d => d.FunctionName == "ChatEmoticonAdd")));
        Add("item_maid", ById(First(d => d.MaidId > 0)));
        Add("item_mount", ById(First(d => d.IsRideItem)));
        Add("item_movie", ById(First(d => d.Movie.Length != 0)));
        Add("item_box_key", ById(First(d => d.FunctionName == "OpenItemBoxWithKey")));
        int set = First(d => model.Tables.SetItems.HasSetItem(d.OriginOrItemId));
        Add("item_set", Bag(set, 4));
        // lists of items: a break list, and a box with few and with many
        Dictionary<string, object> Box(int least, int most) => Rows().Where(d => d.Type == 0x19).Select(d => ById(d.Id))
            .FirstOrDefault(t => t != null && t.TryGetValue("itemPackageList", out var l) && l is List<object> list && list.Count >= least && list.Count <= most);
        var few = Box(1, 3);
        Add("box_few", few);
        Add("box_some", Box(5, 9));
        Add("box_many", Box(16, 40));
        if (few != null)
        {
            Add("break_list", With(Bare(), ("itemBreakIngredientList", few["itemPackageList"])));
            foreach (var cls in new[] { "export_common_tooltip_item_package", "export_common_tooltip_item_package_and_name" })
                Add(cls[^12..], new Dictionary<string, object> { ["tooltip"] = cls, ["itemPackageList"] = few["itemPackageList"], ["itemName"] = "Name", ["itemGrade"] = 3 });
        }
        if (Box(5, 9) is { } more)
            foreach (var cls in new[] { "export_common_tooltip_item_package", "export_common_tooltip_item_package_and_name" })
                Add("more_" + cls[^12..], new Dictionary<string, object> { ["tooltip"] = cls, ["itemPackageList"] = more["itemPackageList"], ["itemName"] = "Name", ["itemGrade"] = 3 });
        // a list's rows in every grade, with a name of two lines and one too long
        var grades = Enumerable.Range(0, 8).Select(g => (object)new Dictionary<string, object>
        {
            ["itemName"] = g == 6 ? shortText + "\n" + shortText : g == 7 ? longText : "Grade " + g, ["itemGrade"] = g, ["itemCount"] = g * 20, ["iconPath"] = Plain()["iconPath"],
        }).ToList();
        Add("package_grades", new Dictionary<string, object> { ["tooltip"] = "export_common_tooltip_item_package", ["itemPackageList"] = grades });
        Add("break_grades", With(Bare(), ("itemBreakIngredientList", grades)));
        Add("pinned", With(ById(gear, 4), ("closeButton", true)));
        Add("compare_many", new Dictionary<string, object>
        {
            ["tooltip"] = "export_common_tooltip_tooltipCompare",
            ["rhsTooltip"] = With(ById(gear, 4), ("itemDamage", "Damage")), ["lhsTooltip"] = With(ById(gear, 3), small),
        });
        // every part in one
        var all = ById(gear, 4);
        foreach (var s in samples.Where(s => s.Name.StartsWith("text_") || s.Name is "gauge" or "extra_rows" or "stat_text" or "evolution" or "set_two" or "compare_rows" or "colours" or "superchat" or "break_list" or "quest_begin" or "gemlevel"))
            foreach (var (k, v) in s.Data)
                if (k is not ("tooltip" or "itemName" or "itemGrade" or "iconPath")) all[k] = v is string t && s.Name.StartsWith("text_") ? k + ": " + t : v;
        Add("all_parts", all);
        MakeLineSamples();
        MakeGlobalSamples();
        MakeMarketSamples();
    }

    async Task Run()
    {
        string outDir = null, boxes = null, every = null, list = null, only = "", items = "";
        bool same = false;
        int wait = 5;
        var args = OS.GetCmdlineUserArgs();
        foreach (var a in args) same |= a == "--same";
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--out") outDir = args[i + 1];
            else if (args[i] == "--boxes") boxes = args[i + 1];
            else if (args[i] == "--every") every = args[i + 1];
            else if (args[i] == "--list") list = args[i + 1];
            else if (args[i] == "--items") items = args[i + 1];
            else if (args[i] == "--only") only = args[i + 1];
            else if (args[i] == "--wait") wait = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
        }
        foreach (var d in new[] { outDir, boxes }) if (d != null) DirAccess.MakeDirRecursiveAbsolute(d);
        var layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("item tooltip look: no data"); GetTree().Quit(1); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        model = new UiModel(GameTables.Shared(packs, new UiAssets(packs).Language)) { HasLocalPlayer = true };
        var ground = new CanvasLayer { Layer = -10 };
        ground.AddChild(new ColorRect { Color = new Color(0.35f, 0.45f, 0.5f), AnchorRight = 1, AnchorBottom = 1 });
        AddChild(ground);
        MakeSamples();
        foreach (var item in items.Split(',', StringSplitOptions.RemoveEmptyEntries)) Add("id_" + item, ById(int.Parse(item, CultureInfo.InvariantCulture)));
        if (same)
        {
            // the player goes to the original windows and back in the options: the worker makes our pictures, not the first hover
            Expect(!layer.ItemsPrepared, "the pictures were asked for before the switch: the next line proves nothing");
            bool original = Settings.OriginalInventory;
            foreach (bool on in new[] { true, false }) { Settings.OriginalInventory = on; TooltipLayer.OriginalWindowsChanged(); }
            Expect(layer.ItemsPrepared, "a switch back to our windows does not start on their pictures");
            Settings.OriginalInventory = original;
        }
        int id = 7000, failed = 0, native = 0, ran = 0;
        var rect = new Dictionary<string, object> { ["x"] = 8.0, ["y"] = 8.0, ["width"] = 32.0, ["height"] = 32.0 };
        var opener = samples[0];
        for (int i = 0; i < 600; i++)
        {
            await Frames(1);
            UiHost.Tooltips?.Call("createTooltip", new object[] { ++id, opener.Data, rect });
            bool up = Up(layer);
            UiHost.Tooltips?.Call("destroyTooltip", new object[] { id });
            if (up) break;
        }
        if (same) { await Same(layer, only); return; }
        if (every != null) { await Every(layer, every, list, only, outDir); return; }
        foreach (var s in samples)
        {
            if (!only.Split(',').Any(s.Name.Contains)) continue;
            ran++;
            UiHost.Tooltips.Call("createTooltip", new object[] { ++id, new Dictionary<string, object>(s.Data) { ["tooltipAlign"] = 3 }, rect });
            await Frames(wait);
            if (!Up(layer)) { failed++; GD.Print($"item tooltip look: FAIL {s.Name}: nothing shown"); }
            bool drawn = layer.Items.Tips.Shown.Count > 0;
            if (drawn) native++;
            if (drawn == Settings.OriginalInventory) { failed++; GD.Print($"item tooltip look: FAIL {s.Name}: drawn by {(drawn ? "the client" : "the movie")}"); }
            if (boxes != null && layer.Items.Tips.Shown is [var own])
                System.IO.File.WriteAllText(System.IO.Path.Combine(boxes, s.Name + ".txt"), Pieces(own));
            if (boxes != null && layer.Controller.TooltipById(id) is AsDisplayObject tip)
            {
                var text = new StringBuilder();
                Boxes(tip, 0, text);
                System.IO.File.WriteAllText(System.IO.Path.Combine(boxes, s.Name + ".txt"), text.ToString());
            }
            if (outDir != null)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var img = GetViewport().GetTexture().GetImage();
                img.SavePng(System.IO.Path.Combine(outDir, s.Name + ".png"));
            }
            UiHost.Tooltips.Call("destroyTooltip", new object[] { id });
            await Frames(2);
        }
        GD.Print($"item tooltip look: {ran} samples, {native} drawn without the movie, {(failed == 0 ? "ok" : failed + " failed")}");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    static bool Up(TooltipLayer layer) => layer.Controller.Open.Count > 0 || layer.Items.Tips.Shown.Count > 0;

    /// <summary>A line per piece of a tooltip the client draws.</summary>
    static string Pieces(Ms2.Ui.Items.ItemTip tip)
    {
        var to = new StringBuilder();
        to.Append(CultureInfo.InvariantCulture, $"at {tip.X:0.##},{tip.Y:0.##} {tip.Layout.Width:0.##}x{tip.Layout.Height:0.##}\n");
        foreach (var p in tip.Layout.Pieces)
            to.Append(CultureInfo.InvariantCulture, $"{p.Kind} {p.Symbol} {p.Child} at {tip.X + p.X:0.##},{tip.Y + p.Y:0.##} {p.W:0.##}x{p.H:0.##} {p.Text}\n");
        return to.ToString();
    }

    /// <summary>A line per shown piece: its name, where it lies on the stage, and a field's font and text.</summary>
    static void Boxes(AsDisplayObject o, int depth, StringBuilder to)
    {
        if (!o.IsVisible) { return; }
        var (x, y) = o.LocalToGlobal(0, 0);
        var b = o.GetBounds(null);
        to.Append(' ', depth).Append(CultureInfo.InvariantCulture, $"{o.InstanceName} {o.Class?.Name} at {x:0.##},{y:0.##} box {b.X:0.##},{b.Y:0.##} {b.W:0.##}x{b.H:0.##}");
        if (o.alpha < 1) to.Append(CultureInfo.InvariantCulture, $" alpha {o.alpha:0.##}");
        if (o is AsMovieClip { totalFrames: > 1 } m) to.Append(CultureInfo.InvariantCulture, $" frame {m.currentFrame}/{m.totalFrames}");
        if (o is AsTextField f)
            to.Append(CultureInfo.InvariantCulture, $" text {f.FontClass} {f.FontSize:0.##} v:{f.VerticalAlign} s:{f.TextAutoSize} #{(f.RenderHtml ?? "").Length} col {f.textColor:x6} lead {f.Leading} auto {f.autoSize} wrap {f.wordWrap} tw {f.textWidth:0.#} th {f.textHeight:0.#} '{f.Text.Replace('\n', '|')[..Math.Min(60, f.Text.Length)]}'");
        to.Append('\n');
        if (o is AsContainer c) foreach (var child in c.Children) Boxes(child, depth + 1, to);
    }
}
