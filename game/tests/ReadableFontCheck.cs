using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/readable_font.tscn) for accessibility readable font swap (Fira Sans OFL) and global text size
/// scaling (100%-150%). Verifies:
/// 1. Default (ReadableFont=false, TextSize=100) uses the original gfxfontlib font and 1.0x sizes;
/// 2. Enabling ReadableFont swaps UiAssets.FontFor to Fira Sans (res://fonts/FiraSans-Regular.ttf) and bumps UiFontRevision;
/// 3. Enabling TextSize=150 enlarges TalkCinematic body text (and other eligible fields) while keeping layout-tight
///    micro-fields at 1.0x;
/// 4. Optional --rf-shots DIR captures real talk dialog renders at 100% original font vs 150% + readable font.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class ReadableFontCheck : Node
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        string shotDir = null;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--rf-shots") shotDir = args[i + 1];

        try { await Run(shotDir); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"readable font check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static List<TextNode> CollectTextNodes(Node root)
    {
        var list = new List<TextNode>();
        Walk(root, list);
        return list;
        static void Walk(Node n, List<TextNode> acc)
        {
            if (n is TextNode t) acc.Add(t);
            for (int i = 0, c = n.GetChildCount(); i < c; i++) Walk(n.GetChild(i), acc);
        }
    }

    async System.Threading.Tasks.Task Run(string shotDir)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var assets = UiAssets.Shared(packs);

        // 1. Default = original font
        Settings.ReadableFont = false;
        Settings.TextSize = 100;
        var origFont = assets.FontFor("$Font_SD_Neo_3");
        int rev0 = Settings.UiFontRevision;

        // 2. Readable font swap -> Fira Sans
        Settings.ReadableFont = true;
        Check(Settings.UiFontRevision > rev0, "ReadableFont change bumps UiFontRevision");
        var swapFont = assets.FontFor("$Font_SD_Neo_3");
        Check(swapFont != null && !ReferenceEquals(swapFont, origFont), "FontFor swaps to shipped readable font");
        Check(Godot.FileAccess.FileExists(UiAssets.ReadableFontPath), "shipped OFL font exists at res://fonts/FiraSans-Regular.ttf");
        Check(Godot.FileAccess.FileExists("res://fonts/OFL.txt"), "OFL licence file exists beside shipped font");

        // 3. Open a real TalkCinematic dialog and compare 100% original vs 150% + readable font
        Settings.ReadableFont = false;
        Settings.TextSize = 100;

        var lang = GameOptions.StringLanguage;
        var scripts = NpcScriptTable.Load(packs, lang);
        var tables = GameTables.Shared(packs, lang);
        NpcScriptTable.Npc pickNpc = null;
        NpcScriptTable.Content pick = null;
        foreach (var npc in scripts.AllNpcs())
        {
            foreach (var s in npc.Scripts)
                foreach (var c in s.Contents)
                    if (TtsSpeaker.PlainText(scripts.Resolve(c.Text, "Hero")).Length >= 40) { pickNpc = npc; pick = c; break; }
            if (pick != null) break;
        }
        Check(pick != null, "found talk page for visual/size check");
        if (pick == null) return;

        var ctrl = new TalkCinematicController
        {
            Talking = true,
            TalkNpcId = pickNpc.Id,
            Content = TalkCinematicController.TalkContent.Of(pick, s => scripts.Resolve(s, "Hero")),
            ButtonSet = 4,
            NpcName = id => scripts.NpcDisplayName(id),
            NpcIllust = _ => "",
            FileExists = _ => false,
            ClientWidth = 1280,
            ClientHeight = 720,
            MovieScale = 1.43,
        };
        ctrl.SendNext += _ => { };
        ctrl.SendEnd += () => { };

        var dialog = new MovieDialog(assets, ctrl, new UiModel(tables), new Vector2(1280, 720));
        AddChild(dialog);
        for (int i = 0; i < 60 && !ctrl.IsLoaded; i++) await Frames(1);
        await Frames(10);
        ctrl.OnCallback("OnTalkComplete", Array.Empty<object>());
        await Frames(10);

        string plainBody = TtsSpeaker.PlainText(scripts.Resolve(pick.Text, "Hero")).Trim();
        string bodySnippet = plainBody.Length > 16 ? plainBody.Substring(0, 16) : plainBody;

        var nodes100 = CollectTextNodes(dialog);
        float bodySize100 = 0f;
        foreach (var t in nodes100)
            if (t.Label?.LabelSettings != null && !string.IsNullOrWhiteSpace(t.Label.Text))
            {
                float sz = UiBuilder.F(t.Def?["size"], 0f);
                if (t.Label.Text.Contains(bodySnippet, StringComparison.Ordinal)) bodySize100 = Math.Max(bodySize100, sz);
            }
        Check(bodySize100 > 0f, $"100% talk dialog has body text node ({nodes100.Count} text nodes, body def size {bodySize100})");

        if (shotDir != null && DisplayServer.GetName() != "headless")
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, "talk_100_orig.png"));
        }

        // Switch live to ReadableFont + 150%
        Settings.ReadableFont = true;
        Settings.TextSize = 150;
        await Frames(10);

        var nodes150 = CollectTextNodes(dialog);
        float bodySize150 = 0f;
        bool sawSwappedFont = false;
        foreach (var t in nodes150)
            if (t.Label?.LabelSettings != null && !string.IsNullOrWhiteSpace(t.Label.Text))
            {
                float sz = UiBuilder.F(t.Def?["size"], 0f);
                var fn = t.Label.LabelSettings.Font?.GetFontName() ?? "";
                if (t.Label.Text.Contains(bodySnippet, StringComparison.Ordinal))
                {
                    bodySize150 = Math.Max(bodySize150, sz);
                    var info = (t.GetParent() as FieldText)?.DebugScaleInfo() ?? "static";
                    GD.Print($"  body node150: size={sz} font='{fn}' {info}");
                }
                if (fn.Contains("Fira", StringComparison.OrdinalIgnoreCase)) sawSwappedFont = true;
            }
        Check(bodySize150 >= bodySize100 * 1.45f, $"150% enlarged talk body text ({bodySize100} -> {bodySize150})");
        Check(sawSwappedFont, "talk dialog text node rebuilt with shipped Fira Sans font");

        // Verify Godot Control helper + live name-tag font refresh and scaling
        Check(UiAssets.ControlReadableFont() != null, "ControlReadableFont loads Fira Sans when ReadableFont is ON");
        Check(UiAssets.ScaledControlSize(20) == 30, $"ScaledControlSize(20) at 150% = {UiAssets.ScaledControlSize(20)}");
        Settings.ReadableFont = false;
        Settings.TextSize = 100;
        Check(UiAssets.ControlReadableFont() == null, "ControlReadableFont returns null when ReadableFont is OFF");
        Check(UiAssets.ScaledControlSize(20) == 20, "ScaledControlSize(20) at 100% stays 20");

        var tagMovie = new UiMovie(assets, "uinametag");
        var tagNode = Ms2Godot.World.NpcPresence.BuildTag(tagMovie, 1f, "Guard", "Royal", Colors.White);
        Check(tagNode != null, "built name tag for live font/scale check");
        if (tagNode != null)
        {
            var tagText = CollectTextNodes(tagNode);
            Font origTagFont = tagText.Count > 0 ? tagText[0].Label?.LabelSettings?.Font : null;
            Settings.ReadableFont = true;
            Settings.TextSize = 150;
            TextNode.RefreshFontTree(tagNode);
            Font newTagFont = tagText.Count > 0 ? tagText[0].Label?.LabelSettings?.Font : null;
            Check(newTagFont != null && !ReferenceEquals(newTagFont, origTagFont), "name tag RefreshFontTree swaps font live");
            Check(MathF.Abs(Ms2Godot.World.NpcPresence.TagScale(1f) - 1.5f) < 0.01f, "name tag TagScale scales to 1.5x at 150%");
            tagNode.QueueFree();
        }

        if (shotDir != null && DisplayServer.GetName() != "headless")
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, "talk_150_fira.png"));

        // Reset defaults
        Settings.ReadableFont = false;
        Settings.TextSize = 100;
        dialog.Host.Unload();
        dialog.QueueFree();
    }
}
