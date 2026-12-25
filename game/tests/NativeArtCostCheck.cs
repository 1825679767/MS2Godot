using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless guard (res://tests/native_art_cost.tscn) of what the pictures of the native windows and HUD parts cost to flatten. Every
/// session makes them, so their managed bytes are garbage of each start: flattening through the layouts' JSON form took 30 MB
/// for the first six, 20 of them for the skill book. For each art it prints the pieces and the time (not judged) and fails when
/// <list type="bullet">
/// <item>the pictures take more managed bytes than the art's cap, about 1.4 times what they need;</item>
/// <item>a picture is made again when the same ones are asked for again: they are made once.</item>
/// </list>
/// Each art is made twice and the second one counts: the first also reads what the process keeps (the movies' exported images).
/// Between them the shared layouts, which are held weakly, are collected: a session starts without them, and with them read already
/// the costly form hides behind what the first one parsed.
/// A new native window gets a row here. MS2_DATA is the data set. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NativeArtCostCheck : Node
{
    static readonly (string Name, string Movie, Action<NativePictures> Ask, double CapKb)[] Arts =
    {
        ("buffs", BuffStripCanvas.Movie, BuffStripCanvas.Ask, 60),
        ("target bar", TargetBarCanvas.Movie, TargetBarCanvas.Ask, 380),
        ("main bar", MainInfoCanvas.Movie, MainBarCanvas.AskBar, 2250),
        ("exp bar", ExpBarCanvas.MovieOf(false), ExpBarCanvas.AskExp, 185),
        ("prestige bar", ExpBarCanvas.MovieOf(true), ExpBarCanvas.AskPrestige, 255),
        ("kill counter", KillCountCanvas.Movie, KillCountCanvas.Ask, 760),
        ("cast bar", CastBarCanvas.Movie, CastBarCanvas.Ask, 260),
        ("bag", "uiinventorydialog", BagCanvas.Ask, 1050),
        ("character", CharacterCanvas.Movie, CharacterCanvas.Ask, 2650),
        ("skill", SkillCanvas.Movie, SkillCanvas.Ask, 4400),
        ("item tooltip", "CommonTooltip", ItemTooltipCanvas.Ask, 230),
        ("npc talk", TalkCanvas.Movie, TalkCanvas.Ask, 1800),
        ("bank", StoreCanvas.BankMovie, StoreCanvas.AskBank, 750),
        ("storage cube", StoreCanvas.CubeMovie, StoreCanvas.AskCube, 560),
        ("shop", ShopCanvas.Movie, ShopCanvas.Ask, 4900),
        ("enchant", EnchantCanvas.Movie, EnchantCanvas.Ask, 4300),
        ("enchant film", EnchantCanvas.Movie, EnchantFilm.Ask, 3700),
        ("change attributes", EnchantCanvas.Movie, RemakeCanvas.Ask, 3950),
        ("change attributes film", EnchantCanvas.Movie, RemakeFilm.Ask, 3600),
        ("black market", BlackMarketCanvas.Movie, BlackMarketCanvas.Ask, 4900),
        ("quest journal", QuestCanvas.Movie, QuestCanvas.Ask, 1350),
        ("options", OptionCanvas.Movie, OptionCanvas.Ask, 1120),
        ("friends", CommunityCanvas.Movie, CommunityCanvas.Ask, 1250),
        ("friends question", CommunityQueryCanvas.Movie, CommunityQueryCanvas.Ask, 200),
        ("guild", GuildCanvas.Movie, GuildCanvas.Ask, 4300), ("guild house", GuildHouseCanvas.Movie, GuildHouseCanvas.Ask, 2000),
        ("mailbox", MailCanvas.Movie, MailCanvas.Ask, 1600),
        ("mail writing", MailSendCanvas.Movie, MailSendCanvas.Ask, 1350),
        ("trade", TradeCanvas.Movie, TradeCanvas.Ask, 3000),
        ("party search", PartySearchCanvas.Movie, PartySearchCanvas.Ask, 3000),
        ("party register", PartyRegisterCanvas.Movie, PartyRegisterCanvas.Ask, 3000),
        ("world map", WorldMapCanvas.Movie, WorldMapCanvas.Ask, 3900),
        ("phone world map", WorldMapCanvas.Movie, PhoneMapCanvas.Ask, 1950),
        ("quest tracker", QuestGuideCanvas.Movie, QuestGuideCanvas.Ask, 600),
        ("party", PartyCanvas.Movie, PartyCanvas.Ask, 500),
        ("minimap", MinimapCanvas.Movie, MinimapCanvas.Ask, 3800),
        ("chat", ChatCanvas.Movie, ChatCanvas.Ask, 1200),
        ("group chat", GroupChatCanvas.Movie, GroupChatCanvas.Ask, 600),
        ("group chat bar", GroupChatBarCanvas.Movie, GroupChatBarCanvas.Ask, 100),
        ("phone chat", ChatCanvas.Movie, PhoneChatCanvas.Ask, 800),
        ("message box", MessageBoxCanvas.Movie, MessageBoxCanvas.Ask, 5000),
        ("phone chat button", PhoneChatCanvas.ButtonMovie, PhoneChatCanvas.AskButton, 20),
        ("server list", ServerCanvas.Movie, ServerCanvas.Ask, 920),
        ("server list boxes", ServerCanvas.BoxMovie, ServerCanvas.AskBoxes, 30),
    };

    public override void _Ready()
    {
        var fails = new List<string>();
        try
        {
            var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
            foreach (var art in Arts)
            {
                Make(assets, art.Movie, art.Ask);
                Collect();
                var (line, first, again, pictures) = Make(assets, art.Movie, art.Ask);
                GD.Print($"native art cost: {art.Name}: {line}");
                if (pictures == 0) fails.Add($"{art.Name}: no pictures");
                if (first > art.CapKb) fails.Add($"{art.Name}: {first:0} KB for its pictures, cap {art.CapKb:0}");
                if (again > 0) fails.Add($"{art.Name}: {again} pictures made again for the same ones asked for");
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"native art cost: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static (string Line, double First, int Again, int Pictures) Make(UiAssets assets, string movie, Action<NativePictures> ask)
    {
        var layouts = new NativeArt(assets);
        var pics = new NativePictures(layouts, movie);
        var read = Time(() => layouts.Find(movie, "no_such_class"));    // the movie's layout and the shared ones
        var first = Time(() => pics.Prepare(ask));
        int flattened = pics.Flattened;
        var again = Time(() => pics.Prepare(ask));
        int remade = pics.Flattened - flattened;
        var made = pics.Made.ToArray();
        return ($"layouts {read.Kb:0} KB {read.Ms:0.0} ms, pictures {first.Kb:0} KB {first.Ms:0.0} ms, again {again.Kb:0} KB and {remade} made again; "
            + $"{made.Length} pictures, {made.Sum(p => p.Picture.Quads.Count)} pieces, {pics.AtlasFiles().Count} atlases", first.Kb, remade, made.Length);
    }

    static void Collect()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    }

    static (double Kb, double Ms) Time(Action a)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread(), from = Stopwatch.GetTimestamp();
        a();
        return ((GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024.0, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }
}
