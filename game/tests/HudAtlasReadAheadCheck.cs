using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/hud_atlas_readahead.tscn, game data) of the HUD movies whose first drawing comes on an event
/// during play (<see cref="UiController.ReadAheadClasses"/>: the chat balloon, the sale sign mark): with no loading screen
/// up, the atlases their play-time clips can draw are read ahead on the shared readers (<see cref="MovieDialog.ClassAtlases"/>), and the
/// first balloon and the first mark made later read none of their atlases on the main thread (<see cref="UiAssets.AtlasMainReads"/>
/// counts 0 over the show), taking the read ones instead. Before, the first balloon read and decoded three atlases (886x319,
/// 996x991, 1024x1023) in its frame, and the first mark one (990x150).
/// The movies' atlas files are written first if missing (the setup step's files: same key, same bytes). Quits with 0 when all
/// hold, else 1.
/// </summary>
public partial class HudAtlasReadAheadCheck : Node
{
    readonly List<string> fails = new();
    void Is(bool ok, string what) { if (!ok) fails.Add(what); }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var assets = new UiAssets(packs);
            var model = new UiModel(GameTables.Shared(packs, assets.Language)) { HasLocalPlayer = true };
            Is(!World.FieldContents.CoverUp, "no loading screen in the check");

            var balloons = new ChatBalloonController { ProgressiveLoading = false, Duration = 60_000 };
            ChatBalloonController.Entity shown = null;
            await Check(packs, assets, model, balloons, [ChatBalloonController.EntityClass, ChatBalloonController.PlainSkinClass], () =>
            {
                var actor = new ChatBalloonController.Actor { ObjectId = 1, IsNpc = true, ActorAdded = true };
                var e = balloons.NpcBalloon(actor) ?? throw new InvalidOperationException("no balloon entity");
                ChatBalloonController.SetText(e, "All hail the empress, keeper of the light of this world.");
                balloons.Start(e);
                balloons.Process(_ => (500f, 400f));
                shown = e;
            }, () =>
            {
                // then a player's line: a PC's balloon draws the background's other frame (open's bNpc false)
                balloons.Stop(shown);
                var pcActor = new ChatBalloonController.Actor { ObjectId = 2, IsPc = true, ActorAdded = true };
                var e = balloons.PcBalloon(pcActor) ?? throw new InvalidOperationException("no pc balloon entity");
                ChatBalloonController.SetText(e, "Anyone up for the lair run?");
                balloons.Start(e);
                balloons.Process(_ => (700f, 400f));
            });

            var pc = new Ms2.Formats.Model.Vec3(0, 0, 1000);
            var marks = new HouseMarkController
            {
                TickMs = () => 0, PcPosition = () => pc, Project = _ => (640f, 520f), IconState = _ => (1, 0), SaleState = _ => (4, 1000),
                Address = _ => new HouseMarkController.AddressArgs(0, "Map", "", "1,000", "", "For sale"), PlaySound = _ => { },
            };
            await Check(packs, assets, model, marks, [HouseMarkController.MarkClass], () => { marks.Add(5, new Ms2.Formats.Model.Vec3(300, 0, 1000), true); marks.Tick(); });
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "hud atlas read-ahead: ok" : $"hud atlas read-ahead: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Check(PackSet packs, UiAssets assets, UiModel model, UiController c, string[] classes, Action show, Action after = null)
    {
        Is(c.ReadAheadClasses != null && c.ReadAheadClasses.SequenceEqual(classes), $"{c.Movie}: reads ahead the atlases of {string.Join(", ", classes)}");
        var movie = new MovieDialog(assets, c, model, new Vector2(1280, 720));
        int main0 = UiAssets.AtlasMainReads;
        AddChild(movie);
        var files = movie.ClassAtlases(classes);
        Is(files.Count > 0, $"{c.Movie}: its classes draw no atlas");
        // the setup step's atlas files for this movie
        var (store, config) = AtlasCache.StoreOf(packs);
        Is(store != null, "the pack set has an atlas store");
        if (store == null) return;
        var entries = files.Select(f => packs.FindByFileName("Resource/Gfx", f)).Where(e => e != null).ToList();
        ImageCache.BuildAll(store, entries, AtlasCache.Piece, n => AtlasCache.KeyOf(n, config), n => packs.Read("Resource/Gfx", n), null,
            (n, e) => fails.Add($"{n}: not built ({e.Message})"));

        // the readers read while frames go on (at most AtlasesWaiting of the movie's wait for a frame to take them)
        UiAssets.AtlasReads reads = null;
        for (int i = 0; i < 600; i++)
        {
            await Frames(1);
            reads = movie.ClassAtlasReads;
            if (reads != null && reads.Read >= Math.Min(reads.Files.Count, UiAssets.AtlasesWaiting) || reads == null && i >= 30) break;
        }
        Is(reads != null, $"{c.Movie}: no read-ahead started");
        // no frame processes the movie for its read atlases before a show takes one (its open's own read atlases go first)
        int polled = 0;
        while (movie.IsProcessing() && polled < 90) { polled++; await Frames(1); }
        Is(!movie.IsProcessing(), $"{c.Movie}: processed every frame while no show took a read atlas");
        int mainLoad = UiAssets.AtlasMainReads - main0;
        // what the read-ahead holds until the first show: the decoded pixels of the read files
        long held = 0;
        int heldFiles = 0;
        foreach (var r in reads?.Files ?? [])
            if (r.State == 2) { heldFiles++; held += r.Pixels?.Bytes.Count ?? 0; }
        int main1 = UiAssets.AtlasMainReads;
        show();
        await Frames(3);
        int mainShow = UiAssets.AtlasMainReads - main1;
        GD.Print($"hud atlas read-ahead: {c.Movie} names {files.Count} ({string.Join(", ", files)}), {reads?.Read ?? 0} read ({heldFiles} held before the show, {held / 1048576.0:0.0} MB decoded), {mainLoad} read on the main thread at the load, the first show took {reads?.Taken ?? 0} and read {mainShow} on the main thread");
        Is(reads?.Taken > 0, $"{c.Movie}: the first show took no read atlas (it drew none, or read them itself)");
        Is(mainShow == 0, $"{c.Movie}: the first show read {mainShow} atlases on the main thread");
        // a show that took them all lets the read-ahead go at once, not AtlasShowFrames later
        if (reads != null && reads.Taken == reads.Files.Count) Is(movie.ClassAtlasReads == null, $"{c.Movie}: the read-ahead kept after its show took all {reads.Taken}");
        // a later show (a player's balloon after the npc's) reads none either; the ones no first show took are let go
        // AtlasShowFrames after it (90 frames go)
        int taken = reads?.Taken ?? 0, main2 = UiAssets.AtlasMainReads;
        after?.Invoke();
        await Frames(90);
        int mainAfter = UiAssets.AtlasMainReads - main2;
        int kept = reads?.Files.Count(r => r.State == 2) ?? 0;
        GD.Print($"hud atlas read-ahead: {c.Movie} took {taken} at the first show, {reads?.Taken ?? 0} with the later show ({mainAfter} read on the main thread), let go of {(reads?.Files.Count ?? 0) - (reads?.Taken ?? 0)}");
        Is(mainAfter == 0, $"{c.Movie}: the later show read {mainAfter} atlases on the main thread");
        Is(movie.ClassAtlasReads == null && kept == 0, $"{c.Movie}: {kept} read atlases kept past the first show");
        movie.QueueFree();
        await Frames(1);
    }
}
