using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ui_assets_share.tscn) of what the UiAssets of one pack set share:
/// <list type="bullet">
/// <item>the fonts: two UiAssets get the same font of a class, plain and readable; a readable font is the class's outlines
/// with light hinting at the asked oversampling; the class's TTF bytes are let go once the engine holds them;</item>
/// <item><see cref="UiAssets.Shared"/> is one object per pack set, and the string table is read once per language;</item>
/// <item><see cref="UiAssets.ReadLayout"/>: the native windows' pictures of every UiAssets read one copy of a movie's layout,
/// which goes with its last reader; a dialog's <see cref="UiAssets.LoadLayout"/> is never that copy;</item>
/// <item>the atlases: a texture something draws stays the one every UiAssets gets; one nothing draws any more stays kept
/// through collections while the most recent atlases fit <see cref="UiAssets.AtlasKeepBudget"/> (a closed dialog opened
/// again takes the same texture; the former shape made it again after any collection); one past
/// <see cref="UiAssets.AtlasKeepLargest"/> is not kept; past the budget the least recently asked one is let go, a
/// collection takes it, and the next <see cref="UiAssets.Atlas"/> makes it again, with the same pixels; a scene that ends (<see cref="UiAssets.ReleaseKeptAtlases"/>) lets go of the kept atlases it asked last, and not
/// of ones another UiAssets asked after it.</item>
/// </list>
/// Needs MS2_DATA (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class UiAssetsShareCheck : Node
{
    const string FontClass = "$Font_SD_Neo_3";

    public override async void _Ready()
    {
        var fails = new List<string>();
        void Is(bool ok, string what) { if (!ok) fails.Add(what); }
        var packs = PackSet.Shared(Settings.DataDir);
        var a = new UiAssets(packs);
        var b = new UiAssets(packs);

        var plain = a.FontFor(FontClass);
        Is(plain is FontFile, $"{FontClass} is a game font (got {plain?.GetType().Name})");
        Is(ReferenceEquals(plain, b.FontFor(FontClass)), "two UiAssets made two plain fonts");
        var readable = a.FontFor(FontClass, true, 1.25f);
        Is(ReferenceEquals(readable, b.FontFor(FontClass, true, 1.25f)), "two UiAssets made two readable fonts");
        Is(!ReferenceEquals(readable, plain), "the readable font is the plain one");
        if (readable is FontFile rf)
            Is(rf.Hinting == TextServer.Hinting.Light && Mathf.IsEqualApprox(rf.Oversampling, 1.25f), $"readable font: hinting {rf.Hinting}, oversampling {rf.Oversampling}");
        if (plain is FontFile pf)
            Is(pf.Hinting == TextServer.Hinting.None && pf.Antialiasing == TextServer.FontAntialiasing.Gray, $"plain font: hinting {pf.Hinting}, antialiasing {pf.Antialiasing}");
        // each font is its own duplicate: another readable size changes neither the first one nor the plain font
        var readable2 = a.FontFor(FontClass, true, 2f);
        Is(!ReferenceEquals(readable2, readable), "two oversamplings got one font");
        if (readable is FontFile rf1 && readable2 is FontFile rf2 && plain is FontFile pf2)
            Is(Mathf.IsEqualApprox(rf1.Oversampling, 1.25f) && Mathf.IsEqualApprox(rf2.Oversampling, 2f) && pf2.Hinting == TextServer.Hinting.None && pf2.Oversampling == 0,
                $"fonts share settings: oversampling {rf1.Oversampling} / {rf2.Oversampling}, plain hinting {pf2.Hinting}, plain oversampling {pf2.Oversampling}");
        Is(!a.FontBytesHeld(FontClass), "the TTF bytes are still held after the font was made");
        // the same pixels as a font made from its own copy of the TTF (as each font was made before): the glyphs of small
        // hinted text, rasterized by both
        if (plain is FontFile pf3 && readable is FontFile rf3)
        {
            var own = new FontFile { Data = pf3.Data, Antialiasing = pf3.Antialiasing, Hinting = TextServer.Hinting.Light, GenerateMipmaps = false, Oversampling = 1.25f };
            Is(SameRaster(rf3, own, 11) && SameRaster(rf3, own, 12), "a readable font's glyphs differ from a font with its own TTF copy");
            var ownPlain = new FontFile { Data = pf3.Data, Antialiasing = pf3.Antialiasing, Hinting = TextServer.Hinting.None, GenerateMipmaps = false };
            Is(SameRaster(pf3, ownPlain, 12), "a plain font's glyphs differ from a font with its own TTF copy");
        }
        // the same glyphs: a line shaped with either font measures the same at the same size
        var w1 = plain.GetStringSize("Maple 123", HorizontalAlignment.Left, -1, 12);
        var w2 = readable.GetStringSize("Maple 123", HorizontalAlignment.Left, -1, 12);
        Is(w1.X > 0 && Mathf.Abs(w1.X - w2.X) < 2, $"plain and readable widths differ ({w1.X} / {w2.X})");

        Is(ReferenceEquals(UiAssets.Shared(packs), UiAssets.Shared(packs)), "UiAssets.Shared made two instances");
        Is(a.Str("$") == "" && a.Str("$") == b.Str("$"), "the string table's \"$\" entry");

        // the layouts the native windows' pictures read: one copy for readers on several workers, none of them a dialog's
        // own copy, and let go with its readers
        foreach (var m in new[] { "component_v1", "commonresource" })
        {
            var (one, same, own, gone) = ReadLayouts(packs, m);
            Is(one, $"{m}: a symbol for the native pictures to read");
            Is(same, $"{m}: the native windows' pictures read copies of their own");
            Is(own, $"{m}: a dialog got the layout the native pictures read");
            for (int i = 0; i < 3 && gone.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Is(!gone.IsAlive, $"{m}: the layout stays after its last reader");
        }

        string file = null, other = null;
        foreach (var m in new[] { "commonresource", "MessageBoxLayer", "Tooltip" })
        {
            try
            {
                foreach (var f in Files(a.LoadLayout(m)).Where(f => packs.FindByFileName("Resource/Gfx", f) != null))
                    if (file == null) file = f;
                    else if (other == null && !string.Equals(f, file, StringComparison.OrdinalIgnoreCase)) other = f;
            }
            catch (Exception) { }
            if (other != null) break;
        }
        Is(file != null && other != null, "two atlas files of the common movies");
        // the common movies' atlases are past the default largest kept one (4 MB, 1 MB): the checks set their own
        // budget and largest, from the atlases' own bytes
        long budget = UiAssets.AtlasKeepBudget, largest = UiAssets.AtlasKeepLargest;
        if (file != null && other != null)
        try
        {
            UiAssets.AtlasKeepBudget = UiAssets.AtlasKeepLargest = 64L << 20;
            var sprite = new Sprite2D { Texture = a.Atlas(file) };
            AddChild(sprite);
            var size = sprite.Texture?.GetSize();
            Is(size != null, $"{file} loads");
            ulong held = sprite.Texture?.GetInstanceId() ?? 0;
            byte[] pixels = sprite.Texture?.GetImage()?.GetData();
            for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Is(b.Atlas(file)?.GetInstanceId() == held, "a drawn atlas was made again");

            // nothing draws it any more (its dialog closed): kept while the recent atlases fit the budget
            sprite.Texture = null;
            sprite.QueueFree();
            sprite = null;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Is(IsInstanceValid(InstanceFromId(held)) && b.Atlas(file)?.GetInstanceId() == held, "a closed dialog's atlas was let go within the keep budget");
            var kept = a.KeptAtlases;
            Is(kept.Bytes > 0 && kept.Bytes <= UiAssets.AtlasKeepBudget, $"kept {kept.Bytes} bytes, budget {UiAssets.AtlasKeepBudget}");

            // a scene that ends (its own UiAssets, c) lets go of what it asked last: other goes at the next collection, file
            // (asked last through b) stays kept
            var c = new UiAssets(packs);
            ulong scene = c.Atlas(other)?.GetInstanceId() ?? 0;
            Is(scene != 0 && a.KeptAtlases.Count == kept.Count + 1, $"{other}: {a.KeptAtlases.Count} atlases kept after a scene's ask, {kept.Count} before");
            long otherBytes = a.KeptAtlases.Bytes - kept.Bytes;
            c.ReleaseKeptAtlases();
            c = null;
            Is(a.KeptAtlases.Count == kept.Count && a.KeptAtlases.Bytes == kept.Bytes, $"{a.KeptAtlases.Count} atlases ({a.KeptAtlases.Bytes} bytes) kept after the scene released its own, {kept.Count} ({kept.Bytes}) before");
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Is(!IsInstanceValid(InstanceFromId(scene)), $"{other}: a scene's atlas was kept after the scene released its own");
            Is(IsInstanceValid(InstanceFromId(held)) && b.Atlas(file)?.GetInstanceId() == held, $"{file}: an atlas another UiAssets asked last went with the scene's");

            // one past the largest kept is not kept: once nothing draws it, a collection takes it
            UiAssets.AtlasKeepLargest = otherBytes - 1;
            ulong big = a.Atlas(other)?.GetInstanceId() ?? 0;
            Is(big != 0 && a.KeptAtlases.Count == kept.Count, $"{other}: {a.KeptAtlases.Count} atlases kept after asking one past the largest ({otherBytes} bytes), {kept.Count} before");
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Is(!IsInstanceValid(InstanceFromId(big)), $"{other}: an atlas past the largest kept that nothing draws was kept");
            UiAssets.AtlasKeepLargest = 64L << 20;

            // a budget of other's bytes: asking it lets every other kept one go (the least recently asked first), and a
            // collection takes file
            UiAssets.AtlasKeepBudget = otherBytes;
            a.TrimKeptAtlases();
            var second = a.Atlas(other);
            Is(second != null && a.KeptAtlases.Count == 1, $"{other}: {a.KeptAtlases.Count} atlases kept past a one-atlas budget");
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            Is(!IsInstanceValid(InstanceFromId(held)), "an atlas past the keep budget that nothing draws was kept");
            var again = b.Atlas(file);
            Is(again != null && again.GetInstanceId() != held && again.GetSize() == size, $"{file} made again after it was let go");
            Is(pixels != null && again?.GetImage()?.GetData() is { } p2 && p2.AsSpan().SequenceEqual(pixels), $"{file} made again with other pixels");
            Is(a.KeptAtlases.Count == 1 && a.KeptAtlases.Bytes <= otherBytes, $"{a.KeptAtlases.Count} atlases ({a.KeptAtlases.Bytes} bytes) kept past a one-atlas budget");
        }
        finally { UiAssets.AtlasKeepBudget = budget; UiAssets.AtlasKeepLargest = largest; }

        GD.Print($"ui assets share: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // four readers of a movie's first named symbol at once, each with its own UiAssets: whether there is one, whether all got
    // the same, whether a dialog's layout has another, and the symbol. Not inlined, so no local of the caller holds it.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (bool One, bool Same, bool Own, WeakReference Symbol) ReadLayouts(PackSet packs, string movie)
    {
        var dialog = Ms2.Swf.LayoutSymbols.Of(new UiAssets(packs).LoadLayout(movie)["symbols"]);
        int id = dialog.Named[0].Id;
        var arts = new Ui.Native.NativeArt[4];
        var got = new System.Text.Json.Nodes.JsonObject[arts.Length];
        System.Threading.Tasks.Task.WaitAll(Enumerable.Range(0, arts.Length).Select(i => System.Threading.Tasks.Task.Run(() =>
            got[i] = (arts[i] = new Ui.Native.NativeArt(new UiAssets(packs))).Symbol(movie, "#" + id))).ToArray());
        GC.KeepAlive(arts);
        return (got[0] != null, got.All(g => ReferenceEquals(g, got[0])), !ReferenceEquals(dialog.Get(id), got[0]), new WeakReference(got[0]));
    }

    // the glyph raster of the printable ASCII range at a size: the same textures, byte for byte
    static bool SameRaster(FontFile x, FontFile y, int size)
    {
        var key = new Vector2I(size, 0);
        x.RenderRange(0, key, 0x20, 0x7E);
        y.RenderRange(0, key, 0x20, 0x7E);
        int n = x.GetTextureCount(0, key);
        if (n == 0 || n != y.GetTextureCount(0, key)) { GD.Print($"glyph textures at {size}: {n} / {y.GetTextureCount(0, key)}"); return false; }
        for (int i = 0; i < n; i++)
            if (x.GetTextureImage(0, key, i)?.GetData() is not { } dx || y.GetTextureImage(0, key, i)?.GetData() is not { } dy || !dx.AsSpan().SequenceEqual(dy))
            { GD.Print($"glyph texture {i} at {size} differs"); return false; }
        return true;
    }

    static IEnumerable<string> Files(System.Text.Json.Nodes.JsonObject layout)
    {
        IEnumerable<System.Text.Json.Nodes.JsonNode> images = (layout?["images"] as System.Text.Json.Nodes.JsonArray ?? new()).AsEnumerable();
        if (layout?["library"] is System.Text.Json.Nodes.JsonObject lib)
            foreach (var (_, v) in lib) images = images.Concat(v?["images"] as System.Text.Json.Nodes.JsonArray ?? new());
        foreach (var n in images)
            if (n?["file"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var f) && f.Length > 0) yield return f;
    }
}
