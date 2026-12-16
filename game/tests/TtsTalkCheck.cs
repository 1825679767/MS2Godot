using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/tts_talk.tscn) of accessibility text-to-speech on a real NPC talk dialog page
/// (<see cref="TalkCinematicController"/> + <see cref="TalkVoice"/> + <see cref="GameTts"/>) using the
/// <c>MS2_TTS_LOG</c> test hook. Verifies:
/// 1. Unvoiced talk page speaks speaker name + stripped page text;
/// 2. Voiced talk page plays the game voice and suppresses TTS (no double voice);
/// 3. Advancing and closing stop TTS.
/// Quits with 0 when all pass, else 1.
/// </summary>
public partial class TtsTalkCheck : Node
{
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"tts talk check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        string logPath = TestHooks.Env(Hook.TTS_LOG);
        Check(!string.IsNullOrEmpty(logPath), "MS2_TTS_LOG must be set for TtsTalkCheck");
        if (string.IsNullOrEmpty(logPath)) return;
        if (File.Exists(logPath)) File.Delete(logPath);

        Settings.Tts = true;
        Settings.TtsVoice = TtsSpeaker.AutoVoice;
        Settings.TtsRate = "1.25";
        GameTts.SetBackendForCheck(null);
        GameTts.ApplySettings();

        var packs = PackSet.Shared(Settings.DataDir);
        var assets = UiAssets.Shared(packs);
        var lang = GameOptions.StringLanguage;
        var scripts = NpcScriptTable.Load(packs, lang);
        var tables = GameTables.Shared(packs, lang);

        NpcScriptTable.Npc unvoicedNpc = null;
        NpcScriptTable.Content unvoiced = null;
        NpcScriptTable.Content voiced = null;
        foreach (var npc in scripts.AllNpcs())
        {
            foreach (var s in npc.Scripts)
                foreach (var c in s.Contents)
                {
                    if (unvoiced == null && string.IsNullOrEmpty(c.VoiceId) && TtsSpeaker.PlainText(c.Text).Length > 0)
                    { unvoicedNpc = npc; unvoiced = c; }
                    if (voiced == null && !string.IsNullOrEmpty(c.VoiceId) && TtsSpeaker.PlainText(c.Text).Length > 0)
                        voiced = c;
                    if (unvoiced != null && voiced != null) break;
                }
            if (unvoiced != null && voiced != null) break;
        }
        Check(unvoiced != null && voiced != null, "found unvoiced and voiced talk pages");
        if (unvoiced == null || voiced == null) return;

        int voiceHandle = 0;
        var ctrl = new TalkCinematicController
        {
            Talking = true,
            TalkNpcId = unvoicedNpc.Id,
            Content = TalkCinematicController.TalkContent.Of(unvoiced, s => scripts.Resolve(s, "Hero")),
            ButtonSet = 4,
            NpcName = id => scripts.NpcDisplayName(id),
            NpcIllust = _ => "",
            FileExists = _ => false,
            ClientWidth = 1280,
            ClientHeight = 720,
            MovieScale = 1.43,
        };
        var talkVoice = new TalkVoice(ctrl, v => string.IsNullOrEmpty(v) ? 0 : ++voiceHandle, _ => { });
        var talkTts = GameTts.BindTalk(ctrl, () => talkVoice.Count > 0);
        ctrl.SendNext += _ => { };
        ctrl.SendEnd += () => { };

        var (_, player) = assets.Movies.Open(ctrl.Movie, r => r.Budget = 20_000_000);
        player.StageW = 1837; player.StageH = 1034;
        var host = new UiHost(player, ctrl, new UiModel(tables));
        Check(host.Load(), "loaded uitalkcinematic");
        for (int i = 0; i < 60 && !ctrl.IsLoaded; i++) player.Tick();
        Check(ctrl.IsLoaded, "talk cinematic loaded");

        ctrl.OnCallback("OnTalkComplete", Array.Empty<object>());
        ctrl.OnServerPage(TalkCinematicController.TalkContent.Of(voiced, s => scripts.Resolve(s, "Hero")), 3);
        ctrl.OnCallback("OnTalkComplete", Array.Empty<object>());
        ctrl.OnServerPage(TalkCinematicController.TalkContent.Of(unvoiced, s => scripts.Resolve(s, "Hero")), 4);
        ctrl.EndTalk();
        talkTts.Stop();

        Check(File.Exists(logPath), "TTS log file written");
        if (!File.Exists(logPath)) return;
        var lines = File.ReadAllLines(logPath);
        int speaks = 0, stops = 0;
        foreach (var l in lines)
        {
            if (l.StartsWith("SPEAK ")) speaks++;
            else if (l == "STOP") stops++;
        }
        Check(speaks == 2, $"expected 2 SPEAK calls (2 unvoiced pages, voiced page skipped), got {speaks}");
        Check(stops == 2, $"expected 2 STOP calls (on advance to voiced page and on close while speaking), got {stops}");
        string expectedBody = TtsSpeaker.PlainText(TalkCinematicController.TalkContent.Of(unvoiced, s => scripts.Resolve(s, "Hero")).Script);
        Check(lines.Length > 0 && Array.Exists(lines, l => l.StartsWith("SPEAK ") && l.Contains(expectedBody)),
            "SPEAK log contains stripped talk page body");
    }
}
