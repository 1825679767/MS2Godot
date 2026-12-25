using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless census (res://tests/native_picture_census.tscn) of everything the native windows (bag, skill book, character, bank, storage cube,
/// shop, black market, world map, quest journal, friends and their question, quest tracker, party frames, target bar, own buffs, item tooltip, npc talk, minimap, main bar, experience bars,
/// chat, group chats and their bar, phone chat, message boxes, options)
/// draw from the player's UI packs. A picture that lacks a part closes the native window for the session and the original one opens
/// (<see cref="NativePictures.Broken"/>), so nothing the shipped packs hold may be missing:
/// <list type="bullet">
/// <item>the pictures each window asks for when its art is made have every part, and their atlases are in the packs; every
/// part asked of a symbol is one it has;</item>
/// <item>every frame of every symbol the window names, and of every clip inside those symbols, has every part. A
/// picture cannot hold the turned mask of a slot's cooldown clock (the windows draw its disc themselves) nor a polygon; the only
/// polygons are areas nobody sees, masks (m_mask), whose cutting the windows do themselves, and the chat's strike line (m_strike), drawn by the canvas.
/// The npc talk's rewards have masks too: the window draws parts of those symbols only, and the parts it asks for are whole (above).
/// The main bar has more of both, all in <see cref="BarAreas"/>, and a second clock, the gauge of a slot's charges. The guild window has
/// the clock of a skill that runs and the bar of its donation box (<see cref="GuildAreas"/>).
/// Two boxes of the quest tracker's rows that never show are left out.</item>
/// </list>
/// Data sets: MS2_DATA, or the folders of MS2_CENSUS_DATA (separated by ':'). Quits with 0 when all hold, else 1.
/// </summary>
public partial class NativePictureCensusCheck : Node
{
    readonly List<string> fails = new();

    public override void _Ready()
    {
        try
        {
            string sets = System.Environment.GetEnvironmentVariable("MS2_CENSUS_DATA");
            int set = 0;
            foreach (string dir in string.IsNullOrEmpty(sets) ? new[] { Settings.DataDir } : sets.Split(':'))
                Walk($"set {++set}", new UiAssets(PackSet.Shared(dir)));
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"native picture census: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Walk(string set, UiAssets assets)
    {
        Walk(set, assets, "uiinventorydialog", BagCanvas.Ask, typeof(BagCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, SkillCanvas.Movie, SkillCanvas.Ask, typeof(SkillCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, CharacterCanvas.Movie, CharacterCanvas.Ask, typeof(CharacterCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, StoreCanvas.BankMovie, StoreCanvas.AskBank, typeof(StoreCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, StoreCanvas.CubeMovie, StoreCanvas.AskCube, typeof(StoreCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, ShopCanvas.Movie, ShopCanvas.Ask, typeof(ShopCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, EnchantCanvas.Movie, EnchantCanvas.Ask, typeof(EnchantCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, EnchantCanvas.Movie, EnchantFilm.Ask, typeof(EnchantFilm), typeof(PanelFilm), typeof(NativeWindowCanvas));
        Walk(set, assets, EnchantCanvas.Movie, RemakeCanvas.Ask, typeof(RemakeCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, EnchantCanvas.Movie, RemakeFilm.Ask, typeof(RemakeFilm), typeof(PanelFilm), typeof(NativeWindowCanvas));
        Walk(set, assets, BlackMarketCanvas.Movie, BlackMarketCanvas.Ask, typeof(BlackMarketCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, QuestCanvas.Movie, QuestCanvas.Ask, typeof(QuestCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, CommunityCanvas.Movie, CommunityCanvas.Ask, typeof(CommunityCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, CommunityQueryCanvas.Movie, CommunityQueryCanvas.Ask, typeof(CommunityQueryCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, GuildCanvas.Movie, GuildCanvas.Ask, typeof(GuildCanvas), typeof(GuildCanvasBase), typeof(NativeWindowCanvas));
        Walk(set, assets, GuildHouseCanvas.Movie, GuildHouseCanvas.Ask, typeof(GuildHouseCanvas), typeof(GuildCanvasBase), typeof(NativeWindowCanvas));
        Walk(set, assets, MailCanvas.Movie, MailCanvas.Ask, typeof(MailCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, MailSendCanvas.Movie, MailSendCanvas.Ask, typeof(MailSendCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, TradeCanvas.Movie, TradeCanvas.Ask, typeof(TradeCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, PartySearchCanvas.Movie, PartySearchCanvas.Ask, typeof(PartySearchCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, PartyRegisterCanvas.Movie, PartyRegisterCanvas.Ask, typeof(PartyRegisterCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, WorldMapCanvas.Movie, WorldMapCanvas.Ask, typeof(WorldMapCanvas), typeof(MapPainter), typeof(NativeWindowCanvas));
        Walk(set, assets, WorldMapCanvas.Movie, PhoneMapCanvas.Ask, typeof(PhoneMapCanvas), typeof(MapPainter));
        Walk(set, assets, TargetBarCanvas.Movie, TargetBarCanvas.Ask, typeof(TargetBarCanvas));
        Walk(set, assets, KillCountCanvas.Movie, KillCountCanvas.Ask, typeof(KillCountCanvas));
        Walk(set, assets, CastBarCanvas.Movie, CastBarCanvas.Ask, typeof(CastBarCanvas));
        Walk(set, assets, PartyCanvas.Movie, PartyCanvas.Ask, typeof(PartyCanvas));
        Walk(set, assets, QuestGuideCanvas.Movie, QuestGuideCanvas.Ask, typeof(QuestGuideCanvas));
        Walk(set, assets, "CommonTooltip", ItemTooltipCanvas.Ask, typeof(ItemTooltipCanvas), typeof(ItemTooltipLayout));
        Walk(set, assets, TalkCanvas.Movie, TalkCanvas.Ask, typeof(TalkCanvas));
        Walk(set, assets, MinimapCanvas.Movie, MinimapCanvas.Ask, typeof(MinimapCanvas));
        Walk(set, assets, BuffStripCanvas.Movie, BuffStripCanvas.Ask, typeof(BuffStripCanvas));
        Walk(set, assets, MainInfoCanvas.Movie, MainBarCanvas.AskBar, typeof(MainInfoCanvas), typeof(SlotRow), typeof(MainBarCanvas), typeof(PadCanvas), typeof(BagSlotLook));
        Walk(set, assets, ExpBarCanvas.MovieOf(false), ExpBarCanvas.AskExp, typeof(ExpBarCanvas));
        Walk(set, assets, ExpBarCanvas.MovieOf(true), ExpBarCanvas.AskPrestige, typeof(ExpBarCanvas));
        Walk(set, assets, ChatCanvas.Movie, ChatCanvas.Ask, typeof(ChatCanvas));
        Walk(set, assets, GroupChatCanvas.Movie, GroupChatCanvas.Ask, typeof(GroupChatCanvas));
        Walk(set, assets, GroupChatBarCanvas.Movie, GroupChatBarCanvas.Ask, typeof(GroupChatBarCanvas));
        Walk(set, assets, ChatCanvas.Movie, PhoneChatCanvas.Ask, typeof(PhoneChatCanvas));
        Walk(set, assets, MessageBoxCanvas.Movie, MessageBoxCanvas.Ask, typeof(MessageBoxCanvas), typeof(MessageBoxLayout));
        Walk(set, assets, PhoneChatCanvas.ButtonMovie, PhoneChatCanvas.AskButton, typeof(PhoneChatCanvas));
        Walk(set, assets, OptionCanvas.Movie, OptionCanvas.Ask, typeof(OptionCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, ServerCanvas.Movie, ServerCanvas.Ask, typeof(ServerCanvas), typeof(NativeWindowCanvas));
        Walk(set, assets, ServerCanvas.BoxMovie, ServerCanvas.AskBoxes, typeof(ServerCanvas));
    }

    /// <summary>The two white boxes over a row of the quest tracker: the movie keeps them hidden through everything that happens to a row
    /// (tracker_party_look, its case "covers"), and the native tracker does not ask for them.</summary>
    static bool NeverShown(string movie, string what) => movie == QuestGuideCanvas.Movie && what is "colour offset on m_bgBlur" or "colour offset on m_chapterBlur";

    /// <summary>Whether the symbol is a slot's cooldown clock or the gauge of its charges, or has one somewhere inside.</summary>
    static bool HoldsClock(NativeArt layouts, string movie, string symbol)
    {
        if (symbol.EndsWith("/m_cooldown", StringComparison.Ordinal) || symbol.EndsWith("/m_recharge/m_gauge", StringComparison.Ordinal)
            || movie == GuildCanvas.Movie && symbol.EndsWith("/m_icon/m_duration", StringComparison.Ordinal)) return true;
        return layouts.Find(movie, symbol) is { } f && f.Scope.Symbol(f.Id)?["timeline"]?["children"] is JsonArray children
            && children.Select(c => (string)c["name"]).Where(n => !string.IsNullOrEmpty(n)).Distinct().Any(n => HoldsClock(layouts, movie, symbol + "/" + n));
    }

    /// <summary>Whether the polygon of the symbol is not one a picture lacks: the area it is hit by, a mask, or the line through a
    /// chat channel's old price, which the canvas draws as a plain bar.</summary>
    static bool OnlyAnArea(NativePictures pics, string movie, string symbol, int frame)
    {
        var areas = movie == MainInfoCanvas.Movie ? BarAreas : movie == GuildCanvas.Movie || movie == GuildHouseCanvas.Movie ? GuildAreas : Areas;
        return Array.IndexOf(areas, symbol[(symbol.LastIndexOf('/') + 1)..]) >= 0
            || !pics.Part(symbol, "seen", (name, _) => Array.IndexOf(areas, name) < 0, frame, Transform2D.Identity, nested: frame).Left.Contains("polygon");
    }

    /// <summary>A text colour ("#0000FF") among a window's names; a symbol without a class is "#" and its number.</summary>
    static bool IsColour(string name) => name.Length == 7 && name[0] == '#' && name.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    static readonly string[] Areas = { "hitarea", "m_hitarea", "m_mask", "m_strike" };

    /// <summary>The main bar's: the areas of the HP and the SP half, whose alpha is 0 (the export gives them these names), and the
    /// mount's bars, with a mask for the trailing part and a black ground that the bar itself covers.</summary>
    static readonly string[] BarAreas = { "m_mask", "__id1_", "__id2_", "m_rideeHP", "m_rideeSP", "m_gage", "m_leadmask" };

    /// <summary>The guild window's: the mask of the picture viewer, and the bar of the donation box with its ground and its full part, which
    /// the canvas draws as plain bars.</summary>
    static readonly string[] GuildAreas = { "hitarea", "m_hitarea", "m_mask", "m_imgaeMask", "m_slider", "track", "m_statusBar" };

    void Walk(string set, UiAssets assets, string movie, Action<NativePictures> ask, params Type[] naming)
    {
        string at = $"{set} {movie}";
        var art = NativeWindowArt.Finish(NativeWindowArt.Start(assets, movie, ask), assets, movie, ask);
        art.EndReads();
        if (art.Pictures.Broken is { } broken) fails.Add($"{at}: the window does not open: {broken}");
        foreach (string left in art.Pictures.Missing) fails.Add($"{at}: asked for, not whole: {left}");
        foreach (string part in art.Pictures.Unknown) fails.Add($"{at}: asked for, not in the symbol: {part}");

        // the names the window's code holds beside the ones it asked for: what is drawn later only (a colour, "#0000FF", is no name)
        var symbols = new HashSet<string>(art.Pictures.Made.Select(m => m.Name.Split(' ')[0]));
        foreach (var type in naming)
            foreach (var f in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                if (f.FieldType == typeof(string) && f.GetValue(null) is string name && name.Length > 2 && !IsColour(name) && art.Pictures.Has(name)) symbols.Add(name);

        if (movie is "uiinventorydialog" or CharacterCanvas.Movie or StoreCanvas.BankMovie or StoreCanvas.CubeMovie or ShopCanvas.Movie or EnchantCanvas.Movie or BlackMarketCanvas.Movie or QuestCanvas.Movie or MailCanvas.Movie or GuildCanvas.Movie or TradeCanvas.Movie or PartySearchCanvas.Movie)
            foreach (string name in BagSlotLook.Symbols) if (!art.Pictures.Has(name)) fails.Add($"{at}: no slot picture {name}");

        var layouts = new NativeArt(assets);
        var pics = new NativePictures(layouts, movie);
        var left_ = new SortedDictionary<string, string>(StringComparer.Ordinal);
        int frames = 0, quads = 0;
        var seen = new HashSet<(string, int)>();
        var queue = new Queue<string>(symbols.Where(s => s.Length > 0).OrderBy(s => s, StringComparer.Ordinal));
        pics.Prepare(p =>
        {
            while (queue.TryDequeue(out string symbol))
            {
                if (layouts.Find(movie, symbol) is not { } found || !seen.Add((found.Scope.MovieKey, found.Id))) continue;
                for (int f = Math.Max(1, p.Timeline(symbol).Frames) - 1; f >= 0; f--)
                {
                    var pic = p.Get(symbol, f, Transform2D.Identity, f);
                    frames++; quads += pic.Quads.Count;
                    foreach (string what in pic.Left)
                        if (!NeverShown(movie, what) && (what == "polygon" ? !OnlyAnArea(p, movie, symbol, f) : what != "mask" || !(movie == TalkCanvas.Movie || HoldsClock(layouts, movie, symbol))))
                            left_.TryAdd($"{symbol}: {what}", $"frame {f}, children {string.Join(" ", (found.Scope.Symbol(found.Id)?["timeline"]?["children"] as JsonArray)?.Select(c => (string)c["name"] ?? "-").Distinct() ?? [])}");
                }
                if (found.Scope.Symbol(found.Id)?["timeline"]?["children"] is JsonArray children)
                    foreach (var c in children)
                        if ((string)c["name"] is { Length: > 0 } child and not "m_mask") queue.Enqueue(symbol + "/" + child);
            }
        });
        foreach (var (what, where) in left_) fails.Add($"{at}: {what} ({where})");
        foreach (string file in pics.AtlasFiles().Concat(art.Pictures.AtlasFiles()).Distinct())
            if (assets.Packs.FindByFileName("Resource/Gfx", file) == null) fails.Add($"{at}: no atlas {file}");
        if (seen.Count == 0 || quads == 0) fails.Add($"{at}: nothing walked");
        GD.Print($"native picture census: {at}: {symbols.Count} names, {seen.Count} symbols, {frames} frames, {quads} pieces, {left_.Count} not whole");
    }
}
