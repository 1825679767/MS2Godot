using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--life, native windows: the atlas pages a closed window leaves in texture memory.</summary>
public partial class SkillWindowDriver
{
    NativeWindowArt Art(string of) => Field<NativeWindowArt>(of);

    /// <summary>The pages of the two windows that are loaded, after full collections. The keep of small atlases a repeat open
    /// takes its pages from is off meanwhile (<see cref="UiAssets.AtlasKeepBudget"/>).</summary>
    async Task<HashSet<string>> Loaded(IEnumerable<string> files)
    {
        for (int i = 0; i < 4; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Frames(5); }
        return Alive(files);
    }

    // not in the async method: its state would hold a texture
    [MethodImpl(MethodImplOptions.NoInlining)]
    HashSet<string> Alive(IEnumerable<string> files)
    {
        var shared = (Dictionary<string, WeakReference<Texture2D>>)typeof(UiAssets).GetProperty("SharedAtlases", Private)!.GetValue(Field<UiAssets>("assets"))!;
        lock (shared) return files.Where(f => shared.TryGetValue(f, out var w) && w != null && w.TryGetTarget(out _)).ToHashSet();
    }

    async Task CheckPages()
    {
        long budget = UiAssets.AtlasKeepBudget;
        UiAssets.AtlasKeepBudget = 0;
        Field<UiAssets>("assets").TrimKeptAtlases();
        try { await CheckPagesLetGo(); }
        finally { UiAssets.AtlasKeepBudget = budget; }
    }

    async Task CheckPagesLetGo()
    {
        void Pages(HashSet<string> now, HashSet<string> before, string what) =>
            Check(now.SetEquals(before), what + ": left loaded " + string.Join(", ", now.Except(before)) + "; gone " + string.Join(", ", before.Except(now)));
        void Open(string window) => typeof(HudScene).GetMethod(window, Private)!.Invoke(hud, null);
        void CloseBag() => Field<InventoryController>("inventory")?.CloseAtOnce();

        // both windows once, so that their pictures are there to ask for their files
        await Reopen(); Open("OpenInventory"); await Seconds(0.5);
        var skillFiles = Art("skillArt").Pictures.AtlasFiles();
        var bagFiles = Art("bagArt").Pictures.AtlasFiles();
        var all = skillFiles.Union(bagFiles).ToList();
        Book.CloseAtOnce(); CloseBag(); await Frames(3);
        var closed = await Loaded(all);
        // what is still loaded with both closed is drawn by the HUD or the item tooltip, not by the windows
        Check(Art("skillArt").Pictures.HeldFiles().Count == 0 && Art("bagArt").Pictures.HeldFiles().Count == 0, "a closed window's pictures hold pages");
        Check(!closed.Contains(skillFiles.First(f => !bagFiles.Contains(f))), "the skill window's own page is loaded while it is closed");

        await Reopen();
        var first = (await Loaded(all)).Except(closed).ToList();
        var looks = await Texts();
        var jobs = Book.Jobs;       // a player of the second job rank: the first one's tree of it is refused
        jobs.Read(2, jobs.JobGroupId, UiFixture.NewCharacterSkillBook(Field<UiModel>("hudModel").Tables.Skills.Jobs, jobs.JobGroupId).Skills);
        int rank = Book.JobLevel;
        Book.OnCallback("onChangeSubJob", new object[] { rank == 1 ? 1.0 : 0.0 }); await Seconds(0.5);
        Check(Book.JobLevel != rank, "the other rank is shown");
        var both = (await Loaded(all)).Except(closed).ToList();
        GD.Print($"skill window: pages loaded with both windows closed {closed.Count}, opened {first.Count} more, with the other rank {both.Count} more");
        Check(first.Count > 0, "an open window has pages of its own");
        Check(both.Count > first.Count, "the other rank has a page of its own");
        Book.CloseAtOnce(); await Frames(3);
        Pages(await Loaded(all), closed, "both ranks looked at, closed");

        // two windows that share a page
        await Reopen(); Open("OpenInventory"); await Seconds(0.5);
        var bagHolds = Art("bagArt").Pictures.HeldFiles();
        var shared = bagHolds.Intersect(Art("skillArt").Pictures.HeldFiles()).ToList();
        GD.Print("skill window: pages shared with the bag: " + string.Join(", ", shared));
        Check(shared.Count > 0, "the bag and the skill window share a page");
        Book.CloseAtOnce(); await Frames(3);
        Pages(await Loaded(all), closed.Union(bagHolds).ToHashSet(), "the skill window closed over the open bag");
        CloseBag(); await Frames(3);
        Pages(await Loaded(all), closed, "then the bag closed");

        // made anew while the one before is still there, as the inventory is
        Open("OpenInventory"); await Seconds(0.5); Open("OpenInventory"); await Seconds(0.5);
        Check(Art("bagArt").Pictures.HeldFiles().Count > 0, "the window made in place of an open one keeps its pages");
        CloseBag(); await Frames(3);
        Pages(await Loaded(all), closed, "made anew, closed");

        // closed in the frame it opens, and freed while its pages are still read ahead
        Open("OpenSkillBook"); var book = Book; book.CloseAtOnce();
        Open("OpenInventory"); CloseBag(); await Seconds(0.5);
        Pages(await Loaded(all), closed, "closed in the frame of its open");
        for (int i = 0; i < 3; i++)
        {
            int asked = UiAssets.AtlasReadsNamed;
            var canvas = new SkillCanvas(new SkillWindowHost(book), Field<UiAssets>("assets"), Art("skillArt"), _ => null, _ => { });
            Check(UiAssets.AtlasReadsNamed > asked, "the pages of the last open are read ahead of the drawing");
            await Frames(i);
            canvas.Free();
        }
        await Seconds(0.5);
        Pages(await Loaded(all), closed, "freed before it was drawn");

        int late = Art("skillArt").Pictures.Late.Count;
        await Reopen();
        Check(Art("skillArt").Pictures.Late.Count == late, "opened again it makes no picture anew");
        Check(Same(await Texts(), looks), "opened again it looks as before");
        Book.CloseAtOnce(); await Frames(3);
    }
}
