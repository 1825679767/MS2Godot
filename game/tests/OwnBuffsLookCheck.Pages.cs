using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

public partial class OwnBuffsLookDriver
{
    /// <summary>A native window lets go of its atlas pages when it closes. The strip on the screen keeps its own, also those it draws
    /// with only later, and lets go of them when the movie's icons take its place.</summary>
    async Task Pages()
    {
        if (!Asked("pages")) return;
        List<string> Held(string art) => ((NativeWindowArt)Get(hud, art))?.Pictures.HeldFiles() ?? new();
        void Open(string window) => hud.GetType().GetMethod(window, Private).Invoke(hud, null);
        async Task<Image> Strip()
        {
            await Fresh(false);
            await At(3000);
            await Frames(6);
            return await Shot();
        }

        using var before = await Strip();
        var own = Held("buffArt");
        if (own.Count == 0) Fail("the strip on the screen holds no page");
        for (int round = 0; round < 2; round++)
        {
            Open("OpenSkillBook");
            Open("OpenInventory");
            await Frames(30);
            if (Held("skillArt").Count == 0 || Held("bagArt").Count == 0) Fail("an open window holds no page");
            ((SkillBookTreeController)Get(hud, "skillBook")).CloseAtOnce();
            ((InventoryController)Get(hud, "inventory")).CloseAtOnce();
            await Frames(6);
            if (Held("skillArt").Count + Held("bagArt").Count != 0) Fail("a closed window holds pages");
            if (own.Except(Held("buffArt")).ToList() is { Count: > 0 } gone) Fail("the strip lost its pages with a window: " + string.Join(", ", gone));
        }
        using (var after = await Shot()) Judge("pages-windows-closed", before, after);
        using (var anew = await Strip()) Judge("pages-new-buffs", before, anew);
        Mode(true);
        await Frames(6);
        if (Held("buffArt").Count != 0) Fail("the strip that is gone holds pages");
        using (var again = await Strip()) Judge("pages-strip-again", before, again);
        GD.Print($"own buffs look: pages: the strip holds {own.Count}");
    }
}
