using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Accessibility;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

public partial class ShopWindowDriver
{
    /// <summary>
    /// Lays item names of the data set out in the open form's product cell and writes one line for each to a file: the lines
    /// shown, how much smaller they are drawn, whether something is left out, and the lines' widths. A run with each window gives
    /// two files to compare. <paramref name="every"/>: only each so manieth name, and the longest ones. The names go in as the
    /// controller writes them, coloured.
    /// </summary>
    async Task Names(int every)
    {
        var tables = Field<Ms2.Ui.UiModel>("hudModel").Tables;
        var all = (IEnumerable<string>)typeof(Ms2.Ui.GameTables).GetProperty("ItemNames", Private)!.GetValue(tables);
        var names = all.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Order(StringComparer.Ordinal).ToArray();
        if (every > 1) names = names.Where((_, i) => i % every == 0).Union(names.OrderByDescending(n => n.Length).Take(200)).ToArray();
        var found = Descendants(Field<MovieDialog>("shopMovie")).ToArray();
        var lines = new List<string>(names.Length);
        if (found.OfType<ShopCanvas>().FirstOrDefault() is { } canvas) foreach (var n in names) lines.Add(n + "\t" + InCanvas(canvas, Coloured(n)));
        else
        {
            var fields = found.OfType<FieldText>().Where(f => f.Field.name == "textField" && f.Field.wordWrap && f.Field.height > 40 && f.Field.TextAutoSize == "shrink" && f.IsVisibleInTree()).ToArray();
            Check(fields.Length > 0, "a name field");
            for (int at = 0; at < names.Length; at += fields.Length)
            {
                int n = Math.Min(fields.Length, names.Length - at);
                for (int i = 0; i < n; i++) fields[i].Field.htmlText = Coloured(names[at + i]);
                await Frames(2);
                for (int i = 0; i < n; i++)
                {
                    var node = fields[i].Node;
                    var shown = node.ShownLines();
                    float k = node.Label.Scale.X;
                    lines.Add(names[at + i] + "\t" + Told(shown.Count, node.Scale.X, node.NumLines > shown.Count, shown.Select(l => l.RawWidth * k)));
                }
            }
        }
        if (shotDir != null) File.WriteAllLines(Path.Combine(shotDir, $"names-{(found.OfType<ShopCanvas>().Any() ? "native" : "classic")}-{namesRun++}.txt"), lines);
        GD.Print($"   {lines.Count} names, {lines.Count(l => l.Contains(" cut"))} cut");
    }

    int namesRun;

    /// <summary>Lists the texts of the open movie: path, how it makes a text fit, box, and the text.</summary>
    void TextFields()
    {
        foreach (var f in Descendants(Field<MovieDialog>("shopMovie")).OfType<FieldText>().Where(f => f.IsVisibleInTree()).Select(f => f.Field)
            .Select(f => $"{PathOf(f)} {f.TextAutoSize} {f.width:0}x{f.height:0} wrap {f.wordWrap} \"{f.Text}\"").Distinct()) GD.Print("   text " + f);
    }

    /// <summary>How many texts the open native window cut at their fields. The window's cuts are its texts and the restock bar.</summary>
    void NothingCut()
    {
        if (Field<Ms2.Ui.Shop.ShopController>("shop").Native == null) return;
        var canvas = Descendants(Field<MovieDialog>("shopMovie")).OfType<ShopCanvas>().First();
        var gauge = typeof(ShopCanvas).GetField("gauge", Private)!.GetValue(canvas);
        var used = typeof(DrawLayer).GetField("cutsUsed", Private)!;
        var layers = LayersOf(canvas, "", new HashSet<object>(ReferenceEqualityComparer.Instance)).Where(l => !ReferenceEquals(l.Layer, gauge)).ToArray();
        // a line with a picture is higher than the fields of a price and of the coins, and as much of it shows in the original
        var cut = layers.Where(l => (int)used.GetValue(l.Layer)! > 0 && !l.Path.EndsWith(".Price") && l.Path != ".coinText").ToArray();
        foreach (var (path, layer) in cut) GD.Print($"   cut x{used.GetValue(layer)}: {path}");
        Check(layers.Length > 10 && cut.Length == 0, $"texts cut in {cut.Length} of {layers.Length} layers");
    }

    static IEnumerable<(string Path, DrawLayer Layer)> LayersOf(object o, string path, HashSet<object> seen)
    {
        if (o is null or string or Godot.GodotObject and not ShopCanvas || o.GetType().IsPrimitive || !seen.Add(o)) yield break;
        if (o is DrawLayer layer) { yield return (path, layer); yield break; }
        if (o is System.Collections.IEnumerable many)
        {
            int i = 0;
            foreach (var x in many) { foreach (var l in LayersOf(x, $"{path}[{i}]", seen)) yield return l; i++; }
            yield break;
        }
        if (o.GetType().Namespace != typeof(ShopCanvas).Namespace) yield break;
        foreach (var f in o.GetType().GetFields(Private | BindingFlags.Public | BindingFlags.Instance))
            foreach (var l in LayersOf(f.GetValue(o), $"{path}.{f.Name}", seen)) yield return l;
    }

    /// <summary>Opens and closes the shop's forms in turn, and says what is left of them.</summary>
    async Task Reopen(int times)
    {
        for (int i = 0; i < 10; i++) await OpenAndClose(i % 5, null);
        await Settle();
        double objects = Performance.GetMonitor(Performance.Monitor.ObjectCount), nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        var opened = new List<WeakReference>();
        for (int i = 0; i < times; i++) await OpenAndClose(i % 5, opened);
        await Settle();
        int left = opened.Count(w => w.IsAlive);
        double moreObjects = Performance.GetMonitor(Performance.Monitor.ObjectCount) - objects, moreNodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - nodes;
        GD.Print($"   {times} times: {left} of {opened.Count} kept, objects {moreObjects:+0;-0;0}, nodes {moreNodes:+0;-0;0}");
        Check(left <= 4 && moreNodes < 10 && moreObjects < times, "a closed shop leaves nothing behind");      // the last one may still be held
        OpenForm(0, true);
        await Seconds(1);
    }

    async Task OpenAndClose(int form, List<WeakReference> opened)
    {
        OpenForm(form, form % 2 == 0);
        await Seconds(0.4);
        if (opened != null) Remember(opened);
        Field<Ms2.Ui.Shop.ShopController>("shop").Close();
        await Seconds(0.3);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void Remember(List<WeakReference> opened)
    {
        var dialog = Field<MovieDialog>("shopMovie");
        opened.Add(new WeakReference(dialog.Host));
        opened.Add(new WeakReference(dialog.Host.Entity));
        if (Descendants(dialog).OfType<ShopCanvas>().FirstOrDefault() is { } canvas) opened.Add(new WeakReference(canvas));
        if (Field<Ms2.Ui.Shop.ShopController>("shop").Native is { } window) opened.Add(new WeakReference(window));
    }

    async Task Settle()
    {
        listened = null;
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Seconds(0.3); }
    }

    /// <summary>In how many of 240 frames an untouched shop's canvas runs, and what the main thread allocates in one.</summary>
    async Task Idle()
    {
        var canvas = Descendants(Field<MovieDialog>("shopMovie")).OfType<ShopCanvas>().FirstOrDefault();
        await Seconds(1.5);
        int ran = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 240; i++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (canvas?.IsProcessing() == true) ran++; }
        GD.Print($"   idle: ran in {ran} of 240 frames, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 240} B a frame");
    }

    static string PathOf(AsDisplayObject o)
    {
        string path = "";
        for (int i = 0; o != null && i < 5; o = o.parent as AsDisplayObject, i++) path = (o.InstanceName ?? "?") + (path == "" ? "" : ".") + path;
        return path;
    }

    static string Coloured(string name) => $"<FONT color='#ffffff'>{name}</FONT>";

    static string Told(int lines, float scale, bool cut, IEnumerable<float> widths) =>
        $"{lines} x{scale:0.00}{(cut ? " cut" : "")} {string.Join(" ", widths.Select(w => MathF.Round(w)))}";

    /// <summary>What the canvas' own drawing of a name comes to (NativeWindowCanvas.DrawRich).</summary>
    static string InCanvas(ShopCanvas canvas, string html)
    {
        var (block, shrink, room) = LaidOut(canvas, (PictureText)typeof(ShopCanvas).GetMethod("NameField", Private)!.Invoke(canvas, new[] { CellOf(canvas) }), html);
        return Told(block.Count, shrink, block.Height * shrink > room.Y + 1, block.Lines.Select(l => l.Width));
    }

    static object CellOf(ShopCanvas canvas)
    {
        var skin = typeof(ShopCanvas).GetField("skin", Private)!.GetValue(canvas);
        return skin.GetType().GetProperty("Cell")!.GetValue(skin);
    }

    static (RichText Block, float Size, Vector2 Room) LaidOut(ShopCanvas canvas, PictureText field, string html)
    {
        var style = (PaintStyle)typeof(NativeWindowCanvas).GetMethod("StyleOf", Private)!.Invoke(canvas, new object[] { field });
        var room = field.Rect.Size / field.Scale - new Vector2(4, 4);
        var (block, size) = ((RichText, float))typeof(NativeWindowCanvas).GetMethod("LaidOut", Private)!.Invoke(canvas, new object[] { style, html, room.X + 4, room, true })!;
        return (block, size, room);
    }

    /// <summary>The label of a sold out product stands on one line of its button, in letters that can be read.</summary>
    void SoldOutLabel()
    {
        if (Descendants(Field<MovieDialog>("shopMovie")).OfType<ShopCanvas>().FirstOrDefault() is not { } canvas) return;
        string label = ((UiAssets)typeof(NativeWindowCanvas).GetField("assets", Private)!.GetValue(canvas)!).Str("$s_shop_soldout");
        var pic = (NativePicture)typeof(ShopCanvas).GetMethod("ChildAt", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new[] { typeof(ShopCanvas).GetField("pics", Private)!.GetValue(canvas), CellOf(canvas), "m_soldOut", 0 });
        if (pic.Texts.Count == 0) { GD.Print("   sold out label: none in this shop's cells"); return; }
        var (block, size, _) = LaidOut(canvas, pic.Texts[0], label);
        GD.Print($"   sold out label \"{label}\": {block.Count} lines x{size:0.00}");
        Check(block.Count == 1 && size > 0.6f, "the sold out label is one readable line");
    }

    static IEnumerable<Node> Descendants(Node of)
    {
        foreach (var c in of.GetChildren(true))
        {
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }
}
