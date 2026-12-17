using System;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_text_filters.tscn, needs the game data for the text's fonts): a script text field
/// with filters (a drop shadow and a glow the script set) and one with the placement's filters, each synced 200 times
/// unchanged after a warm-up. The filters part of the look is not made again for an unchanged sync (it was a new layout
/// array and its string every sync): each sync stays under <see cref="Bound"/> bytes and builds nothing. Filters are kept
/// by value as in Flash: a filter or the read list changed after the set builds nothing until it is set again; a changed
/// filter set again, a filter added and set back and filters taken off build the text again, and a placement list
/// replaced by another does too. A script filter's alpha is kept: a changed alpha set again builds the text again, and an
/// unblurred shadow is drawn with it. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldTextFiltersCheck : Node
{
    const long Bound = 64;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"field text filters: {e}"); GetTree().Quit(1); }
    }

    async System.Threading.Tasks.Task Run()
    {
        var fails = new System.Collections.Generic.List<string>();
        void Is(bool ok, string what) { if (!ok) fails.Add(what); }
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var scope = new UiScope(layout, assets);
        new Ms2.Avm2.Flash.Player(rt, layout).Start();

        AsTextField Field(string text)
        {
            var tf = (AsTextField)rt.GetClass("flash.text.TextField").Construct();
            tf.Symbol = new JsonObject
            {
                ["bounds"] = new JsonObject { ["x"] = 0.0, ["y"] = 0.0, ["w"] = 120.0, ["h"] = 20.0 },
                ["text"] = new JsonObject { ["size"] = 12.0, ["initial"] = "" },
            };
            tf.text = text;
            return tf;
        }

        var script = Field("script");
        var shadow = (AsDropShadowFilter)rt.GetClass("flash.filters.DropShadowFilter").Construct();
        var glow = (AsGlowFilter)rt.GetClass("flash.filters.GlowFilter").Construct();
        script.filters = new AsArray(rt, new object[] { shadow, glow });
        var placed = Field("placed");
        placed.PlaceFilters = new JsonArray(new JsonObject { ["type"] = "glow", ["color"] = "#000000", ["blurX"] = 2.0, ["blurY"] = 2.0, ["strength"] = 4.0 });
        var a = new FieldText(script, scope);
        var b = new FieldText(placed, scope);
        AddChild(a); AddChild(b);
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Is(a.Built && b.Built, "the fields were not built");

        long PerSync(FieldText t, out bool built)
        {
            built = false;
            for (int i = 0; i < 20; i++) built |= t.Sync();
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) built |= t.Sync();
            return (GC.GetAllocatedBytesForCurrentThread() - b0) / 200;
        }
        long sa = PerSync(a, out bool ba), sb = PerSync(b, out bool bb);
        GD.Print($"field text filters: script {sa} B/sync, placement {sb} B/sync");
        Is(sa < Bound, $"an unchanged sync of a field with script filters allocates {sa} B");
        Is(sb < Bound, $"an unchanged sync of a field with placement filters allocates {sb} B");
        Is(!ba && !bb, "an unchanged sync built the text again");

        // filters are kept by value (Flash): a filter or the read list changed in place changes nothing until it is set again
        var before = a.Node;
        shadow.blurX = 8;
        Is(!a.Sync() && a.Node == before, "a filter changed after it was set built the text again");
        script.filters = new AsArray(rt, new object[] { shadow, glow });
        Is(a.Sync() && a.Node != before, "a changed filter set again did not build the text again");
        Is(!a.Sync(), "the sync after a change built again");

        // a filter's alpha is its colour's alpha (DropShadowFilter::alphaSet / GlowFilter::alphaSet, sfr_as3_10.cpp:1218-1229):
        // a changed alpha set again builds the text again, and the shadow is drawn with it; alpha 1 writes the colour as before
        before = a.Node;
        shadow.alpha = 0.5;
        Is(!a.Sync() && a.Node == before, "a filter alpha changed after the set built the text again");
        script.filters = new AsArray(rt, new object[] { shadow, glow });
        Is(a.Sync() && a.Node != before, "a filter alpha changed and set again did not build the text again");
        Is(FieldText.FilterColor(0x123456, 1) == "#123456", "an opaque filter colour is not written as #rrggbb");
        Is(FieldText.FilterColor(0xff123456, 0.5) == "#1234567f", $"alpha 0.5 wrote {FieldText.FilterColor(0xff123456, 0.5)}, not #1234567f");
        var hard = Field("hard");
        var hardShadow = (AsDropShadowFilter)rt.GetClass("flash.filters.DropShadowFilter").Construct();
        hardShadow.blurX = hardShadow.blurY = 0;     // an unblurred shadow is the label's own: its colour can be read back
        hardShadow.alpha = 0.25;
        hard.filters = new AsArray(rt, new object[] { hardShadow });
        var h = new FieldText(hard, scope);
        AddChild(h);
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        float ha = h.Node?.Label?.LabelSettings?.ShadowColor.A ?? -1;
        Is(Mathf.Abs(ha - 63 / 255f) < 1e-3f, $"a shadow with alpha 0.25 is drawn with alpha {ha}, not 63/255");

        before = a.Node;
        ((AsArray)script.filters).Items.Add(rt.GetClass("flash.filters.GlowFilter").Construct());
        Is(!a.Sync() && a.Node == before, "a filter added to the read list (not set back) built the text again");
        var list = (AsArray)script.filters;
        list.Items.Add(rt.GetClass("flash.filters.GlowFilter").Construct());
        script.filters = list;
        Is(a.Sync() && a.Node != before, "a filter added to the list and set back did not build the text again");
        before = a.Node;
        script.filters = new AsArray(rt, new object[] { glow });
        Is(a.Sync() && a.Node != before, "filters taken off did not build the text again");
        before = a.Node;
        script.filters = null;
        Is(a.Sync() && a.Node != before, "filters set to none did not build the text again");
        Is(!a.Sync(), "a field without filters built again");

        before = b.Node;
        placed.PlaceFilters = new JsonArray(new JsonObject { ["type"] = "glow", ["color"] = "#ffffff", ["blurX"] = 2.0, ["blurY"] = 2.0, ["strength"] = 4.0 });
        Is(b.Sync() && b.Node != before, "another placement list did not build the text again");
        before = b.Node;
        placed.PlaceFilters = (JsonArray)placed.PlaceFilters.DeepClone();
        Is(!b.Sync() && b.Node == before, "an equal placement list built the text again");

        // parent-clip filter forwarding (MovieClipNode.Build): scale != ScreenScale keeps scale / RasterScale for shadow offset
        const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
        var shadowBlurField = typeof(GlyphShadow).GetField("blur", Priv)!;
        var shadowOffsetField = typeof(GlyphShadow).GetField("offset", Priv)!;
        var def14 = new JsonObject { ["size"] = 14.0, ["initial"] = "Shadowed", ["color"] = "#ffffff" };
        var box14 = new Rect2(0, 0, 120, 24);
        var childNode = new TextNode(scope, def14, box14, "dynamicText", 0.5, 0.5);
        AddChild(childNode);
        var drop = new JsonArray(new JsonObject { ["type"] = "dropShadow", ["color"] = "#000000", ["blurX"] = 4.0, ["strength"] = 1.0, ["distance"] = 4.0, ["angle"] = 0.0 });
        childNode.ApplyFilters(drop, 1.0f);   // parent scale 1.0 over a 0.5-scaled child clip (ScreenScale = 0.5)
        float wantOff0 = 4.0f * 1.0f / childNode.RasterScale;
        var gotOff0 = childNode.Shadow != null ? (Vector2)shadowOffsetField.GetValue(childNode.Shadow)! : Vector2.Zero;
        Is(Mathf.Abs(gotOff0.X - wantOff0) < 1e-3f, $"parent filter shadow offset at scale!=ScreenScale was {gotOff0.X:F3}, want {wantOff0:F3}");
        Is(childNode.RescaleBy(1.5), "child node with parent shadow failed RescaleBy");
        float wantOff1 = 4.0f * 1.5f / childNode.RasterScale;
        var gotOff1 = childNode.Shadow != null ? (Vector2)shadowOffsetField.GetValue(childNode.Shadow)! : Vector2.Zero;
        Is(Mathf.Abs(gotOff1.X - wantOff1) < 1e-3f, $"parent filter shadow offset after RescaleBy was {gotOff1.X:F3}, want {wantOff1:F3}");

        // non-shadow parent filter preserves an existing child shadow and its cached filter state across RescaleBy
        var keptShadow = new TextNode(scope, def14, box14, "dynamicText", 1.0, 1.0);
        AddChild(keptShadow);
        keptShadow.ApplyFilters(drop, 1.0f);
        keptShadow.ApplyFilters(new JsonArray(new JsonObject { ["type"] = "blur", ["blurX"] = 2.0 }), 0.5f);
        Is(keptShadow.RescaleBy(1.5), "node after non-shadow ApplyFilters failed RescaleBy");
        float gotBlur = keptShadow.Shadow != null ? (float)shadowBlurField.GetValue(keptShadow.Shadow)! : -1f;
        Is(Mathf.Abs(gotBlur - 6.0f) < 1e-3f, $"non-shadow ApplyFilters clobbered child shadow across RescaleBy: blur={gotBlur:F3}, want 6.000");
        Is(typeof(TextNode).GetField("appliedFilters", Priv) == null, "dead appliedFilters field still present on TextNode");

        // skipped same-ramp rescale and shadow update read no LabelSettings properties on either blurred or hard shadows
        var skipBlur = new TextNode(scope, def14, box14, "dynamicText", 1.0, 1.0);
        AddChild(skipBlur);
        skipBlur.ApplyFilters(drop, 1.0f);
        var savedBlurLs = skipBlur.Label.LabelSettings;
        int redraws0 = GlyphShadow.UpdateRedraws;
        bool blurRescaled = false, blurChanged = true;
        try
        {
            skipBlur.Label.LabelSettings = null;
            blurRescaled = skipBlur.Rescale(0.96, 0.96, out blurChanged);
            if (blurRescaled) skipBlur.RescaleFilters(0.96f);
        }
        catch (Exception ex) { fails.Add($"same-ramp blurred rescale touched LabelSettings: {ex.GetType().Name}"); }
        finally { skipBlur.Label.LabelSettings = savedBlurLs; }
        Is(blurRescaled && !blurChanged, $"same-ramp blurred rescale failed without LabelSettings (rescaled={blurRescaled}, changed={blurChanged})");
        Is(GlyphShadow.UpdateRedraws == redraws0, $"same-ramp blurred shadow update redrew ({GlyphShadow.UpdateRedraws - redraws0})");

        var skipHard = new TextNode(scope, def14, box14, "dynamicText", 1.0, 1.0);
        AddChild(skipHard);
        skipHard.ApplyFilters(new JsonArray(new JsonObject { ["type"] = "dropShadow", ["color"] = "#000000", ["blurX"] = 0.0, ["strength"] = 1.0, ["distance"] = 2.0, ["angle"] = 0.0 }), 1.0f);
        var savedHardLs = skipHard.Label.LabelSettings;
        bool hardRescaled = false, hardChanged = true;
        try
        {
            skipHard.Label.LabelSettings = null;
            hardRescaled = skipHard.Rescale(0.96, 0.96, out hardChanged);
            if (hardRescaled) skipHard.RescaleFilters(0.96f);
        }
        catch (Exception ex) { fails.Add($"same-ramp hard-shadow rescale touched LabelSettings: {ex.GetType().Name}"); }
        finally { skipHard.Label.LabelSettings = savedHardLs; }
        Is(hardRescaled && !hardChanged, $"same-ramp hard-shadow rescale failed without LabelSettings (rescaled={hardRescaled}, changed={hardChanged})");

        // ShrinkToFit still causes Rescale to return false so the caller rebuilds
        var shrunkNode = new TextNode(scope, new JsonObject { ["size"] = 14.0, ["initial"] = "WWWWWWWWWWWWWW", ["color"] = "#ffffff" }, new Rect2(0, 0, 24, 24), "dynamicText", 1.0, 1.0);
        AddChild(shrunkNode);
        shrunkNode.ShrinkToFit();
        Is(!shrunkNode.Rescale(0.96, 0.96, out _), "ShrinkToFit node unexpectedly succeeded Rescale");

        // NpcPresence.SetLabel with an explicit font size keeps cached font size in sync and invalidates same-ramp Rescale
        var tagNode = new TextNode(scope, def14, box14, "dynamicText", 1.0, 1.0);
        var tagClip = new MovieClipNode(null, scope, null, null, 1.0, 1.0);
        tagClip.Children.Add(new MovieClipNode.Child { Name = "textField", Node = tagNode });
        tagClip.AddChild(tagNode);
        AddChild(tagClip);
        Ms2Godot.World.NpcPresence.SetLabel(tagClip, "Tag", 10, Colors.White);
        Is(tagNode.LabelFontSize == 10, $"NpcPresence.SetLabel(size=10) left cached LabelFontSize={tagNode.LabelFontSize}, want 10");
        Is(!tagNode.Rescale(0.96, 0.96, out _), "NpcPresence.SetLabel(size=10) unexpectedly succeeded same-ramp Rescale");

        // rejected ramp-crossing Rescale leaves RasterScale and ScreenScale untouched (both FontSize mismatch and null LabelSettings)
        var rejNode = new TextNode(scope, def14, box14, "dynamicText", 1.0, 1.0);
        AddChild(rejNode);
        float r0 = rejNode.RasterScale, s0 = rejNode.ScreenScale;
        rejNode.Label.LabelSettings.FontSize = 10;
        Is(!rejNode.Rescale(1.8, 1.8, out _), "externally resized node unexpectedly succeeded ramp-crossing Rescale");
        Is(rejNode.RasterScale == r0 && rejNode.ScreenScale == s0,
            $"rejected Rescale (FontSize mismatch) mutated scale state: RasterScale={rejNode.RasterScale:F4} (want {r0:F4}), ScreenScale={rejNode.ScreenScale:F4} (want {s0:F4})");

        var nullLsNode = new TextNode(scope, def14, box14, "dynamicText", 1.0, 1.0);
        AddChild(nullLsNode);
        float nr0 = nullLsNode.RasterScale, ns0 = nullLsNode.ScreenScale;
        var savedNullLs = nullLsNode.Label.LabelSettings;
        bool nullRescaled = true;
        try
        {
            nullLsNode.Label.LabelSettings = null;
            nullRescaled = nullLsNode.Rescale(1.8, 1.8, out _);
        }
        finally { nullLsNode.Label.LabelSettings = savedNullLs; }
        Is(!nullRescaled, "null LabelSettings node unexpectedly succeeded ramp-crossing Rescale");
        Is(nullLsNode.RasterScale == nr0 && nullLsNode.ScreenScale == ns0,
            $"rejected Rescale (null LabelSettings) mutated scale state: RasterScale={nullLsNode.RasterScale:F4} (want {nr0:F4}), ScreenScale={nullLsNode.ScreenScale:F4} (want {ns0:F4})");

        GD.Print($"field text filters: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
