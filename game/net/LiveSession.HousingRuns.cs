#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's housing steps (among the combat steps of MS2_LIVE_MOVES). Each runs a path the game has; none changes
/// how the game behaves.
/// placefree:item[:ahead:side]  the build mode with the item, the guide put on the free cell <c>ahead</c> cells in front and
///              <c>side</c> cells to the right of the pc (2 and 0 by default; up while the cell is taken), the place
///              (ConfirmPlacement), the build mode off; the cell is kept for the item; checks: the cube is on the cell.
/// useat:item   a walk to the item's cube (the cell placefree kept, else the first placed one of that item) and the action key;
///              logs the own state, the own pc's sequence, the trigger editor and the label heads.
/// removeat:item  the build mode, the guide on the item's cell, the remove (E, the confirm box's first button), the build mode
///              off; checks: the cell is empty.
/// ownplot      the pc GM-placed (/coord) on its own plot's middle cell on this field; logs the point; checks: an own plot.
/// keptcells:on|gone  each cell placefree kept: on checks its cube is there with a drawn node; gone checks the cell is
///              empty and has no node (a plot release with the flag byte 0 clears the plot's placed cubes), then forgets them;
///              checks: at least one cell is kept.
/// housestate[:tag]  logs the own state, the trigger editor, each label head (cell, colour, shown, visible), each animated
///              function cube actor (cell, sequence, upright), the balls and the object counts.
/// setsfx:item:want  the set and house effects at the item's cube (the cell placefree kept, else the first placed one):
///              logs the kept set effect, the house effect and the actor sequence its set played; want set / house / none
///              checks a set effect / a house effect / neither is kept; any other want is the sequence the set played.
/// editorclose  the trigger editor's close (the dialog's vfunc_67: FunctionCube mode 7), then the housestate line.
/// ballwatch:s  logs each ball's place and speed once a second for s seconds; checks: every ball comes to rest.
/// ballkick     the pc stands 80 off the nearest ball, faces it and attacks: a skill hit kicks a ball.
/// bannerkey[:id]  a walk to the nearest banner (or banner id) until the banner action polls, the action key; checks: the
///              banner dialog opens.
/// liftwheel:item[:design]  (design: the decor planner move first, RequestMoveFieldMode 4, and the return after) the build
///              mode with the item, the guide on a free plot cell 2 ahead, a place, the wheel up twice, a place at the risen
///              cell, the wheel down once; each wheel goes through the cube mode's wheel handler (the field under the mouse)
///              and the guide's rise is let settle; logs the guide's z, band, cell and the craft's lift after each; checks:
///              both cubes are on their cells and the second is two cells over the first.
/// guideflight:item  the build mode with the item, then the arrow keys held for the guide's float (forward, left, back,
///              right; each held 0.9 s), a wheel up, a place after the forward and the left legs and after the rise, the build
///              mode off; logs the guide's point, the own pc's point and the camera's target after each leg; checks: each leg
///              moves the guide its way, the pc stays, the camera's target is the guide while it is out and the pc after.
/// stancebuild:item  a skill key pressed (the battle stance), the bag opened, then the build mode with the item; checks: the weapons
///              were in the hands and the bag open before, the weapons are in the sheath and the bag is closed in the mode.
/// bannerreserve[:hour]  in the open banner dialog: a small png put in the image folder, the file list read, the first file
///              picked, tomorrow's hour picked, the upload asked and the terms box agreed (0x13); waits for the dialog to
///              close (the 0x14 answer starts the upload, its result closes it); checks: no error notice, the done box, the hour listed as the own pc's.
/// bannerprice[:hour]  in the open banner dialog: tomorrow's hour (default 15) picked, its fee label checked for the pay type's
///              icon, the mouse over that hour's slot until its tooltip shows, the tooltip's text checked for the icon; a shot.
/// bannerlist[:days]  in the open banner dialog: the given days ahead (default 1), the hour list logged and shot.
/// bannerdrawn[:s[:id]]  Esc (the login's guide window), a walk to 300 off the nearest banner (or banner id), facing it, a
///              shot; then waits up to s seconds (default 600) for a banner (that banner, with an id) whose shown picture is a downloaded file set on its picture mesh (another client's registration);
///              logs the banner, the file and the drawn count; checks: the picture is drawn; a shot.
/// </summary>
public partial class LiveSession
{
    readonly Dictionary<int, (int X, int Y, int Z)> housingCells = new();

    internal async Task<bool> HousingStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step.StartsWith("placefree:", StringComparison.Ordinal)) { await PlaceFreeStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("useat:", StringComparison.Ordinal)) { await UseAtStep(step, hud, frames, until, shot); return true; }
        if (step.StartsWith("removeat:", StringComparison.Ordinal)) { await RemoveAtStep(step, frames, until, shot, check); return true; }
        if (step == "ownplot") { await OwnPlotStep(step, hud, frames, check); return true; }
        if (step == "keptcells:on" || step == "keptcells:gone") { KeptCellsStep(step, shot, check); return true; }
        if (step == "housestate" || step.StartsWith("housestate:", StringComparison.Ordinal)) { LogHouseState(step); return true; }
        if (step.StartsWith("setsfx:", StringComparison.Ordinal)) { SetsFxStep(step, check); return true; }
        if (step.StartsWith("ballwatch:", StringComparison.Ordinal)) { await BallWatchStep(step, frames, check); return true; }
        if (step == "editorclose") { TriggerEditor.Close(); await frames(60); LogHouseState(step); shot("editorclose.png"); return true; }
        if (step == "ballkick") { await BallKickStep(hud, frames); return true; }
        if (step.StartsWith("liftwheel:", StringComparison.Ordinal)) { await LiftWheelStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("maidpay:", StringComparison.Ordinal)) { await MaidPayStep(step, frames, until, shot, check); return true; }
        if (step.StartsWith("cubeguidewatch:", StringComparison.Ordinal)) { await GuideWatchStep(step, frames, until, shot, check); return true; }
        if (step.StartsWith("guideflight:", StringComparison.Ordinal)) { await GuideFlightStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("stancebuild:", StringComparison.Ordinal)) { await StanceBuildStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("cubeclick:", StringComparison.Ordinal)) { await CubeClickStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("cubewheel:", StringComparison.Ordinal)) { await CubeWheelStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("cubeesc:", StringComparison.Ordinal)) { await CubeEscStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("cubeface:", StringComparison.Ordinal)) { await CubeFaceStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("spaceplace:", StringComparison.Ordinal)) { await SpacePlaceStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("cubetalk:", StringComparison.Ordinal)) { await CubeTalkStep(step, hud, frames, until, shot, check); return true; }
        if (step == "cubesearch") { await CubeSearchStep(step, hud, frames, until, shot, check); return true; }
        if (step == "cubeenter") { await CubeEnterStep(step, hud, frames, until, shot, check); return true; }
        if (step == "bannerkey" || step.StartsWith("bannerkey:", StringComparison.Ordinal)) { await BannerKeyStep(step, hud, frames, until, shot, check); return true; }
        if (step == "bannerreserve" || step.StartsWith("bannerreserve:", StringComparison.Ordinal)) { await BannerReserveStep(step, hud, frames, until, shot, check); return true; }
        if (step == "bannerprice" || step.StartsWith("bannerprice:", StringComparison.Ordinal)) { await BannerPriceStep(step, hud, frames, until, shot, check); return true; }
        if (step == "bannerlist" || step.StartsWith("bannerlist:", StringComparison.Ordinal)) { await BannerListStep(step, hud, frames, shot, check); return true; }
        if (step == "bannerdrawn" || step.StartsWith("bannerdrawn:", StringComparison.Ordinal)) { await BannerDrawnStep(step, hud, frames, until, shot, check); return true; }
        return false;
    }

    static Vector3 GodotOf(Ms2.Formats.Model.Vec3 v) => new((float)v.X, (float)v.Z, -(float)v.Y);
    static Vector3 GodotOfCell((int X, int Y, int Z) c) =>
        new(c.X * Ms2.Ui.CubeCell.Size, c.Z * Ms2.Ui.CubeCell.Size, -c.Y * Ms2.Ui.CubeCell.Size);

    (int X, int Y, int Z)? HousingCellOf(int itemId)
    {
        if (housingCells.TryGetValue(itemId, out var c)) return c;
        var cells = FieldCubeCells();
        if (cells == null) return null;
        foreach (int key in cells.PlacedKeys)
            if (cells.TryCubeItemAtKey(key, out var it) && it?.ItemId == itemId) return Ms2.Ui.CubeCell.Unpack(key);
        return null;
    }

    // the cell a point stands in: a cube's centre is its cell times the size on x and y, so those round (CubeCell.Of truncates,
    // for the game's corner points); z, measured from the cell's floor, truncates
    static (int X, int Y, int Z) NearCell(System.Numerics.Vector3 p) =>
        ((int)MathF.Round(p.X / Ms2.Ui.CubeCell.Size), (int)MathF.Round(p.Y / Ms2.Ui.CubeCell.Size), (int)(p.Z / Ms2.Ui.CubeCell.Size));

    int HousingItemAt(int key) => FieldCubeCells() is { } cells && cells.TryCubeItemAtKey(key, out var it) ? it?.ItemId ?? 0 : 0;

    bool HasBuildItemReady(int itemId, Ui.HudScene hud, out bool ready, out bool pending, out int held)
    {
        ready = hud.CubePaletteReadyScripted;
        pending = CubeCraft.Current?.RequestPending ?? false;
        held = CubeCraft.Current?.Item?.ItemId ?? 0;
        return CubeCraft.InCubeMode && CubeCraft.Guide != null && ready && !pending && held == itemId;
    }

    /// <summary>Live harness: enters build mode for <paramref name="itemId"/>, waits for the cube palette to open and settle its
    /// remembered focus row (UIUGCCubePaletteDialog::RefreshCubeList @0x140eed620, uiugccubepalettedialog.cpp:1470),
    /// re-selects <paramref name="itemId"/> when the palette switched to another cube, and verifies that the palette is ready,
    /// no item request is pending (Unk_PCCubeCraft::RequestCube, cubecraft_2.cpp:602), and the active craft holds
    /// <paramref name="itemId"/> with a guide. On failure, logs the cause, leaves build mode, and returns false so the caller
    /// never places another item.</summary>
    internal async Task<bool> EnterBuildModeWithItem(string step, int itemId, Ui.HudScene hud,
        Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string, bool> check)
    {
        if (!SendCraftModeStart(itemId)) GD.Print($"live: {step}: the build mode ask was refused (not on a build cell)");
        await until(() => CubeCraft.InCubeMode && CubeCraft.Guide != null && PaletteHotKey != null && hud.CubePaletteReadyScripted, 60 * 10);
        if (CubeCraft.InCubeMode && hud.CubePaletteReadyScripted)
        {
            await frames(60);
            await until(() => hud.CubePaletteReadyScripted && CubeCraft.Current is { RequestPending: false }, 60 * 5);
            if (CubeCraft.Current?.Item?.ItemId != itemId)
            {
                int heldBefore = CubeCraft.Current?.Item?.ItemId ?? 0;
                bool row = hud.CubePaletteSelectItemScripted(itemId);
                if (!row) SendCraftSelect(itemId);
                GD.Print($"live: build mode {step}: palette held {heldBefore}, row of {itemId} picked {row}" + (row ? "" : ", sent RequestCube 1"));
                await until(() => CubeCraft.Current?.Item?.ItemId == itemId && CubeCraft.Current is { RequestPending: false }, 60 * 10);
                await frames(30);
            }
        }
        if (HasBuildItemReady(itemId, hud, out bool ready, out bool pending, out int held)) return true;
        GD.Print($"live: build mode {step}: failed to hold item {itemId} (cube mode {CubeCraft.CubeMode}, guide {CubeCraft.Guide != null}, paletteReady {ready}, pending {pending}, held {held}); leaving build mode without placing");
        check($"{step}: the build mode with item {itemId} (cube mode {CubeCraft.CubeMode}, paletteReady {ready}, pending {pending}, item {held})", false);
        if (CubeCraft.InCubeMode)
        {
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5);
            await frames(30);
        }
        return false;
    }

    /// <summary>Live harness: re-verifies the build-mode, guide, palette-ready, no-pending-request, and held-item invariants
    /// immediately before <see cref="ConfirmPlacement"/>; on mismatch, logs a clear failure and exits build mode without
    /// placing.</summary>
    internal async Task<bool> ConfirmBuildItemBeforePlace(string step, string phase, int itemId, Ui.HudScene hud,
        Func<Func<bool>, int, Task> until, Action<string, bool> check)
    {
        if (HasBuildItemReady(itemId, hud, out bool ready, out bool pending, out int held)) return true;
        GD.Print($"live: build mode {step}: not ready for {phase} of item {itemId} (cube mode {CubeCraft.CubeMode}, guide {CubeCraft.Guide != null}, paletteReady {ready}, pending {pending}, held {held}); leaving build mode without placing");
        check($"{step}: craft ready for {phase} of {itemId} (cube mode {CubeCraft.CubeMode}, paletteReady {ready}, pending {pending}, item {held})", false);
        if (CubeCraft.InCubeMode)
        {
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5);
        }
        return false;
    }

    async Task PlaceFreeStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        var a = step["placefree:".Length..].Split(':');
        int itemId = int.Parse(a[0]);
        int ahead = a.Length > 1 ? int.Parse(a[1]) : 2, side = a.Length > 2 ? int.Parse(a[2]) : 0;
        if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        var cells = FieldCubeCells();
        var guide = CubeCraft.Guide;
        bool readyNow = HasBuildItemReady(itemId, hud, out _, out _, out int heldNow);
        check($"{step}: the build mode with the item (item {heldNow})", readyNow && cells != null && guide != null && OwnPlayer != null);
        if (cells == null || guide == null || OwnPlayer == null || !readyNow)
        {
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5);
            return;
        }
        var g = OwnPlayer.GlobalPosition;
        var f = -OwnPlayer.GlobalTransform.Basis.Z;
        var fw = new System.Numerics.Vector3(f.X, -f.Z, 0);
        var right = new System.Numerics.Vector3(fw.Y, -fw.X, 0);
        var (cx, cy, cz) = NearCell(new System.Numerics.Vector3(g.X, -g.Z, g.Y) + fw * Ms2.Ui.CubeCell.Size * ahead
            + right * Ms2.Ui.CubeCell.Size * side + new System.Numerics.Vector3(0, 0, 10));
        // the asked cell when it is free and on the plot, else the nearest free plot cell at the same floor level: a column
        // climb meets the home's height limit (error 43) and a cell off the plot the area limit (error 44)
        var (px, py, _) = NearCell(new System.Numerics.Vector3(g.X, -g.Z, g.Y));
        // outdoors (no home area) the cell is also over a map cube of the own plot (the server looks for its sellable tile)
        var plotKeys = cells.Bounds == null ? cells.OwnedPlotKeys(accountId, CubeMap?.MapId ?? 0) : null;
        bool Free(int x, int y) => cells.IsCellInBounds(x, y) && !(x == px && y == py) && !cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(x, y, cz))
            && (plotKeys == null || plotKeys.Contains(Ms2.Ui.CubeCell.Key(x, y, cz - 1)));
        (int X, int Y)? pick = null;
        for (int r = 0; r <= 6 && pick == null; r++)
            for (int dx = -r; dx <= r && pick == null; dx++)
                for (int dy = -r; dy <= r && pick == null; dy++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && Free(cx + dx, cy + dy)) pick = (cx + dx, cy + dy);
        GD.Print($"live: housing {step}: asked cell ({cx},{cy},{cz}), plot {cells.Bounds?.ToString() ?? "none"}, height {cells.Height}, picked {pick?.ToString() ?? "none"}");
        if (pick is { } pk) (cx, cy) = pk;
        int key = Ms2.Ui.CubeCell.Key(cx, cy, cz);
        // GuideCell takes the guide's point moved by (75, 75, -200), so this point lands on the cell
        guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
        await frames(10);
        if (!await ConfirmBuildItemBeforePlace(step, "place", itemId, hud, until, check)) return;
        var stop = ConfirmPlacement();
        await until(() => HousingItemAt(key) == itemId, 60 * 5); await frames(30);
        GD.Print($"live: housing {step}: cell ({cx},{cy},{cz}) key 0x{key:x}, place {stop}, cube {HousingItemAt(key)}");
        check($"{step}: the cube is on cell ({cx},{cy},{cz})", HousingItemAt(key) == itemId);
        if (HousingItemAt(key) == itemId) housingCells[itemId] = (cx, cy, cz);
        shot($"placefree_{itemId}.png");
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
    }

    async Task OwnPlotStep(string step, Ui.HudScene hud, Func<int, Task> frames, Action<string, bool> check)
    {
        var stand = OwnPlotStandPoint();
        check($"{step}: an own plot on this field ({stand})", stand != null);
        if (stand is not { } at) return;
        hud.SubmitChatLine($"/coord {at.X:0} {at.Y:0} {at.Z:0} -f");
        await frames(180);
        int n = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        if (FieldCubeCells()?.OwnedPlotKeys(accountId, CubeMap?.MapId ?? 0) is { } keys)
            foreach (int key in keys)
            {
                var k = Ms2.Ui.CubeCell.Unpack(key);
                n++; x0 = Math.Min(x0, k.X); y0 = Math.Min(y0, k.Y); x1 = Math.Max(x1, k.X); y1 = Math.Max(y1, k.Y);
            }
        GD.Print($"live: housing {step}: stand {at.X:0} {at.Y:0} {at.Z:0}, pc {OwnPoint}, plot cubes {n} x {x0}..{x1} y {y0}..{y1}");
    }

    void KeptCellsStep(string step, Action<string> shot, Action<string, bool> check)
    {
        bool gone = step == "keptcells:gone";
        var cubes = triggerField != null && IsInstanceValid(triggerField) ? triggerField.PlacedCubes : null;
        check($"{step}: cells kept ({housingCells.Count})", housingCells.Count > 0 && cubes != null);
        foreach (var (item, c) in housingCells)
        {
            int key = Ms2.Ui.CubeCell.Key(c.X, c.Y, c.Z);
            int at = HousingItemAt(key);
            bool drawn = cubes?.NodeAt(key) != null;
            GD.Print($"live: housing {step}: item {item} cell ({c.X},{c.Y},{c.Z}) cube {at} drawn {drawn}");
            check($"{step}: item {item} cell ({c.X},{c.Y},{c.Z})", gone ? at == 0 && !drawn : at == item && drawn);
        }
        shot($"keptcells_{(gone ? "gone" : "on")}.png");
        if (gone) housingCells.Clear();
    }

    async Task LiftWheelStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        var a = step["liftwheel:".Length..].Split(':');
        int itemId = int.Parse(a[0]);
        bool design = a.Length > 1 && a[1] == "design";
        string tag = design ? "design" : "build";
        int entered = 0; void Entered(int map, long ms) => entered++;
        FieldEntered += Entered;
        try
        {
            if (design)
            {
                bool asked = SendRequestMoveFieldMode(4);
                await until(() => entered > 0 && CubeMap?.PlotMode == 1, 60 * 30); await frames(180);
                GD.Print($"live: housing {step}: decor planner move sent {asked}, entered {entered} map {FieldId} plot mode {CubeMap?.PlotMode}");
                check($"{step}: the design mode (plot mode {CubeMap?.PlotMode})", CubeMap?.PlotMode == 1);
                if (CubeMap?.PlotMode != 1) return;
            }
            if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
            await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
            LogLift(step, "created");
            shot($"lift_{tag}_0_created.png");
            var cells = FieldCubeCells();
            var guide = CubeCraft.Guide;
            if (cells == null || guide == null || OwnPlayer == null) { check($"{step}: cube map and guide", false); return; }
            var g = OwnPlayer.GlobalPosition;
            var f = -OwnPlayer.GlobalTransform.Basis.Z;
            var fw = new System.Numerics.Vector3(f.X, -f.Z, 0);
            var (px, py, pz) = NearCell(new System.Numerics.Vector3(g.X, -g.Z, g.Y) + new System.Numerics.Vector3(0, 0, 10));
            var (cx, cy, _) = NearCell(new System.Numerics.Vector3(g.X, -g.Z, g.Y) + fw * Ms2.Ui.CubeCell.Size * 2);
            int cz = pz;
            bool Free(int x, int y) => cells.IsCellInBounds(x, y) && !(x == px && y == py)
                && !cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(x, y, cz)) && !cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(x, y, cz + 2));
            (int X, int Y)? pick = null;
            for (int r = 0; r <= 6 && pick == null; r++)
                for (int dx = -r; dx <= r && pick == null; dx++)
                    for (int dy = -r; dy <= r && pick == null; dy++)
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && Free(cx + dx, cy + dy)) pick = (cx + dx, cy + dy);
            GD.Print($"live: housing {step}: pc cell ({px},{py},{pz}), asked ({cx},{cy},{cz}), plot {cells.Bounds?.ToString() ?? "none"}, height {cells.Height}, picked {pick?.ToString() ?? "none"}");
            if (pick is not { } pk) { check($"{step}: a free plot cell", false); return; }
            (cx, cy) = pk;
            // the guide over the cell (GuideCell moves the point by (75, 75, -200)), its band taken there as StateFloat's
            // vfunc_4 does on a placed guide
            guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
            guide.RiseSpeed = 0f;
            guide.UpdateBand();
            await frames(10);
            LogLift(step, "on the cell");
            int key1 = await LiftPlace(step, "first", itemId, hud, frames, until);
            check($"{step}: the first cube is on ({cx},{cy},{cz})", key1 == Ms2.Ui.CubeCell.Key(cx, cy, cz));
            shot($"lift_{tag}_1_placed.png");
            for (int i = 1; i <= 2; i++)
            {
                await Wheel(step, true, frames, until);
                LogLift(step, $"wheel up {i}");
                shot($"lift_{tag}_2_up{i}.png");
            }
            var risen = CubeCraft.Current?.Cell;
            check($"{step}: two wheels up lift the craft cell two over the first ({risen})", risen is { } rc && Ms2.Ui.CubeCell.Key(rc) == Ms2.Ui.CubeCell.Key(cx, cy, cz + 2));   // the craft cell is in field units
            int key2 = await LiftPlace(step, "second", itemId, hud, frames, until);
            check($"{step}: the second cube is on ({cx},{cy},{cz + 2})", key2 == Ms2.Ui.CubeCell.Key(cx, cy, cz + 2));
            shot($"lift_{tag}_3_placed.png");
            await Wheel(step, false, frames, until);
            LogLift(step, "wheel down");
            check($"{step}: the wheel down lowers the craft cell one ({CubeCraft.Current?.Cell})", CubeCraft.Current?.Cell is { } dc && Ms2.Ui.CubeCell.Key(dc) == Ms2.Ui.CubeCell.Key(cx, cy, cz + 1));
            shot($"lift_{tag}_4_down.png");
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
            if (design)
            {
                entered = 0;
                bool back = SendRequestMoveFieldMode(3);
                await until(() => entered > 0, 60 * 30); await frames(120);
                GD.Print($"live: housing {step}: return sent {back}, entered {entered} map {FieldId} plot mode {CubeMap?.PlotMode}");
            }
        }
        finally { FieldEntered -= Entered; }
    }

    async Task GuideFlightStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["guideflight:".Length..]);
        if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
        await frames(30);
        if (CubeCraft.Guide is not { } g || OwnPlayer == null || triggerField == null) { check($"{step}: guide, pc and field", false); return; }
        var pc0 = OwnPlayer.GlobalPosition;
        bool OnGuide() => triggerField.CameraTarget is { } t && t.DistanceTo(new Vector3(g.Position.X, g.Position.Z, -g.Position.Y)) < 1f;
        void Log(string phase) => GD.Print($"live: housing {step}: {phase}: guide ({g.Position.X:0},{g.Position.Y:0},{g.Position.Z:0}) busy {g.Busy}, craft cell {CubeCraft.Current?.Cell}, pc {FieldPortals.ToMs2(OwnPlayer.GlobalPosition)}, camera target {triggerField.CameraTarget?.ToString() ?? "none"} on guide {OnGuide()}");
        Log("created");
        check($"{step}: the camera's target is the guide once it is made", OnGuide());
        shot("guideflight_0_created.png");
        // the move keys' m_pos98 (x +1 left, y +1 forward) turned by the camera: each leg's world direction is checked against
        // the guide's own record of it (MoveInput) rather than a fixed axis
        var legs = new (Key Key, string Name, float X, float Y, bool Place)[]
            { (Key.Up, "forward", 0, 1, true), (Key.Left, "left", 1, 0, true), (Key.Down, "back", 0, -1, false), (Key.Right, "right", -1, 0, false) };
        int n = 1;
        foreach (var leg in legs)
        {
            var before = g.Position;
            System.Numerics.Vector3 seen = default;
            Input.ParseInputEvent(new InputEventKey { Keycode = leg.Key, PhysicalKeycode = leg.Key, Pressed = true });
            for (int i = 0; i < 54; i++) { await frames(1); if (g.MoveInput != System.Numerics.Vector3.Zero) seen = g.MoveInput; }
            Input.ParseInputEvent(new InputEventKey { Keycode = leg.Key, PhysicalKeycode = leg.Key, Pressed = false });
            await frames(20);
            var moved = g.Position - before;
            Log($"{leg.Name} held 0.9 s, moved ({moved.X:0},{moved.Y:0},{moved.Z:0}), move input ({seen.X},{seen.Y})");
            check($"{step}: {leg.Name}: the guide floats ({moved.Length():0} units) with move input ({seen.X},{seen.Y})",
                moved.Length() > 100f && seen.X == leg.X && seen.Y == leg.Y);
            check($"{step}: {leg.Name}: the pc stays ({OwnPlayer.GlobalPosition.DistanceTo(pc0):0.#} off)", OwnPlayer.GlobalPosition.DistanceTo(pc0) < 5f);
            check($"{step}: {leg.Name}: the camera follows the guide", OnGuide());
            shot($"guideflight_{n++}_{leg.Name}.png");
            if (leg.Place) await FlightPlace(step, leg.Name, itemId, hud, frames, until, check, pc0);
        }
        await Wheel(step, true, frames, until);
        Log("wheel up");
        shot($"guideflight_{n++}_up.png");
        await FlightPlace(step, "risen", itemId, hud, frames, until, check, pc0);
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
        var back = triggerField.CameraTarget;
        GD.Print($"live: housing {step}: build mode off: guide {CubeCraft.Guide != null}, camera target {back?.ToString() ?? "none"}, pc {OwnPlayer.GlobalPosition}");
        check($"{step}: the camera's target is the pc again", back is { } bt && bt.DistanceTo(OwnPlayer.GlobalPosition) < 1f);
        shot($"guideflight_{n}_off.png");
    }

    async Task StanceBuildStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["stancebuild:".Length..]);
        hud.OpenInventoryScripted();
        await until(() => hud.InventoryOpenScripted, 60 * 5);
        int used = 0;
        for (int dik = 2; dik <= 11 && !player.InBattle; dik++)
        {
            if (!hud.CastKeyPressScripted(dik)) continue;
            used = dik;
            await until(() => player.InBattle, 60);
        }
        await until(() => player.WeaponsHeld, 60 * 2);
        GD.Print($"live: housing {step}: key id {used}, battle stance {player.InBattle}, weapons held {player.WeaponsHeld}, bag open {hud.InventoryOpenScripted}");
        check($"{step}: before: the battle stance, the weapons in the hands, the bag open", player.InBattle && player.WeaponsHeld && hud.InventoryOpenScripted);
        shot("stancebuild_0_before.png");
        SendCraftModeStart(itemId);
        await until(() => CubeCraft.InCubeMode, 60 * 10);
        bool stance = player.InBattle;
        await frames(3);
        check($"{step}: in the build mode (battle stance {stance}): the weapons are in the sheath", CubeCraft.InCubeMode && !player.WeaponsHeld);
        await until(() => !hud.InventoryOpenScripted, 60 * 4);
        check($"{step}: in the build mode: the bag is closed", !hud.InventoryOpenScripted);
        shot("stancebuild_1_mode.png");
        if (!CubeCraft.InCubeMode) return;
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5);
        await frames(30);
    }

    async Task FlightPlace(string step, string phase, int itemId, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string, bool> check, Vector3 pc0)
    {
        if (CubeCraft.Current is not { } c || CubeCraft.Guide is not { } g) return;
        int key = Ms2.Ui.CubeCell.Key(c.Cell);
        if (HousingItemAt(key) != 0 || g.Busy) { GD.Print($"live: housing {step}: {phase}: cell {c.Cell} taken or out of the build cells, no place"); return; }
        int placed = await LiftPlace(step, phase, itemId, hud, frames, until);
        var pcCell = NearCell(new System.Numerics.Vector3(pc0.X, -pc0.Z, pc0.Y));
        var cc = NearCell(c.Cell);
        int off = Math.Max(Math.Abs(cc.X - pcCell.X), Math.Abs(cc.Y - pcCell.Y));
        check($"{step}: {phase}: a cube placed at {c.Cell}, {off} cells from the pc", placed == key && off >= 1);
    }

    void LogLift(string step, string phase)
    {
        var g = CubeCraft.Guide;
        GD.Print($"live: housing {step}: {phase}: guide z {g?.Position.Z ?? 0:0.#} band {g?.Band ?? 0} rise {g?.RiseSpeed ?? 0:0.##}, craft cell {CubeCraft.Current?.Cell} lift {CubeCraft.Current?.Lift ?? 0}");
    }

    /// <summary>One wheel notch to the cube mode's wheel handler (<see cref="_UnhandledInput"/>) with the mouse over the first
    /// field point no dialog covers (the palette sits at the centre); with every point covered the step is called as the
    /// wheel would. Waits for the guide's rise to settle.</summary>
    async Task Wheel(string step, bool up, Func<int, Task> frames, Func<Func<bool>, int, Task> until)
    {
        var vp = GetViewport();
        var size = vp.GetVisibleRect().Size;
        Vector2 at = default; bool ui = true;
        foreach (var f in WheelPoints)
        {
            at = size * f;
            vp.WarpMouse(at);
            await frames(10);     // the views sample the mouse every 50 ms (As3View.SampleMouseOver)
            if (!(ui = Ms2Godot.Ui.As3View.AnyMouseOverUi(vp))) break;
        }
        float before = CubeCraft.Current?.Lift ?? 0;
        if (ui) { GD.Print($"live: housing {step}: a dialog under every mouse point, the lift step called directly"); CubeLiftStep(up); }
        else
        {
            GD.Print($"live: housing {step}: wheel at {at}");
            _UnhandledInput(new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true, Position = at });
        }
        await frames(2);
        await until(() => CubeCraft.Guide is not { } g || g.RiseSpeed == 0f, 60 * 5);
        await frames(20);
        GD.Print($"live: housing {step}: wheel {(up ? "up" : "down")} lift {before} -> {CubeCraft.Current?.Lift ?? 0}");
    }

    static readonly Vector2[] WheelPoints = { new(0.5f, 0.5f), new(0.5f, 0.25f), new(0.3f, 0.3f), new(0.7f, 0.3f) };

    async Task<int> LiftPlace(string step, string phase, int itemId, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until)
    {
        if (CubeCraft.Current is not { } c) return -1;
        int key = Ms2.Ui.CubeCell.Key(c.Cell);
        if (!HasBuildItemReady(itemId, hud, out _, out _, out int held)) { GD.Print($"live: housing {step}: {phase} place not ready (item {held})"); return -1; }
        var stop = ConfirmPlacement();
        await until(() => HousingItemAt(key) == itemId, 60 * 5); await frames(30);
        GD.Print($"live: housing {step}: {phase} place at {c.Cell} key 0x{key:x}: {stop}, cube {HousingItemAt(key)}");
        await until(() => CubeCraft.Current is { RequestPending: false }, 60 * 5);
        return HousingItemAt(key) == itemId ? key : -1;
    }

    /// <summary>Harness: walks the own pc toward <paramref name="to"/> (Godot axes) until it is within <paramref name="stop"/> on the
    /// flat, it stops gaining ground for a second, or <paramref name="maxFrames"/> pass; returns the flat distance left.</summary>
    async Task<float> DriveTo(string step, Ui.HudScene hud, Func<int, Task> frames, Vector3 to, float stop, int maxFrames)
    {
        float dist = hud.DriveTowardScripted(to, true), mark = dist;
        for (int i = 1; i <= maxFrames && dist > stop; i++)
        {
            await frames(1);
            dist = hud.DriveTowardScripted(to, true);
            if (i % 60 != 0) continue;
            var pm = FieldPortals.ToMs2(player.GlobalPosition);
            GD.Print($"live: housing {step}: drive {i / 60} s, pc ({pm.X:F0},{pm.Y:F0},{pm.Z:F0}), {dist:F0} away, state {player.State}");
            if (mark - dist < 5f) break;
            mark = dist;
        }
        hud.DriveEnd();
        return dist;
    }

    async Task UseAtStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot)
    {
        int itemId = int.Parse(step["useat:".Length..]);
        await until(() => HousingCellOf(itemId) != null, 60 * 10);    // a home entered just now loads its cubes after the field
        if (HousingCellOf(itemId) is not { } c || player == null) { GD.Print($"live: housing {step}: no cube of item {itemId}"); return; }
        var at = GodotOfCell(c);
        // the pc walks to a free side cell of the cube (on the plot, no cube in it, the one nearest the pc), around a cube in
        // the way by a path over the free cells, then on toward the cube until it is in the action key's reach
        var cells = FieldCubeCells();
        var me0 = FieldPortals.ToMs2(player.GlobalPosition);
        float size = Ms2.Ui.CubeCell.Size;
        // the layer the pc walks on (a stacked cube's side cells are read on it, not on the cube's own layer)
        var (px, py, pz) = NearCell(new System.Numerics.Vector3((float)me0.X, (float)me0.Y, (float)me0.Z + 10f));
        (int X, int Y)? stand = null; double best = double.MaxValue;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            int sx = c.X + dx, sy = c.Y + dy;
            if (cells == null || !cells.IsCellInBounds(sx, sy) || cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(sx, sy, pz))) continue;
            double d = (me0.X - sx * size) * (me0.X - sx * size) + (me0.Y - sy * size) * (me0.Y - sy * size);
            if (d < best) { best = d; stand = (sx, sy); }
        }
        float dist;
        if (stand is { } sc)
        {
            // a breadth-first path over the free plot cells of the pc's layer, from the pc's cell to the stand cell
            var from = new Dictionary<(int, int), (int, int)> { [(px, py)] = (px, py) };
            var open = new Queue<(int, int)>(); open.Enqueue((px, py));
            while (open.Count > 0 && !from.ContainsKey(sc))
            {
                var (qx, qy) = open.Dequeue();
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var n = (qx + dx, qy + dy);
                    if (from.ContainsKey(n) || !cells.IsCellInBounds(n.Item1, n.Item2) || cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(n.Item1, n.Item2, pz))) continue;
                    from[n] = (qx, qy); open.Enqueue(n);
                }
            }
            var path = new List<(int, int)>();
            if (!from.ContainsKey(sc) && cells.Bounds is { } bb)
            {
                // no path: the plot's cells on the pc's layer, row by row (# a cube, . free, P the pc, S the stand cell)
                var grid = new StringBuilder();
                for (int gy = bb.MinY; gy <= bb.MaxY; gy++)
                {
                    grid.Append(' ');
                    for (int gx = bb.MinX; gx <= bb.MaxX; gx++)
                        grid.Append((gx, gy) == (px, py) ? 'P' : (gx, gy) == sc ? 'S'
                            : cells.HasCubeAtKey(Ms2.Ui.CubeCell.Key(gx, gy, pz)) ? '#' : '.');
                }
                GD.Print($"live: housing {step}: no path on layer {pz}, rows y {bb.MinY}..{bb.MaxY}, x {bb.MinX}..{bb.MaxX}:{grid}");
            }
            if (from.ContainsKey(sc)) for (var k = ((int, int))sc; k != (px, py); k = from[k]) path.Add(k);
            path.Reverse();
            if (path.Count == 0) path.Add(sc);
            float left = 0f;
            foreach (var (wx, wy) in path)
            {
                var w = GodotOfCell((wx, wy, pz)); w.Y = player.GlobalPosition.Y;
                left = await DriveTo(step, hud, frames, w, 40f, 60 * 6);
            }
            GD.Print($"live: housing {step}: path of {path.Count} cells from ({px},{py})");
            GD.Print($"live: housing {step}: stand cell ({sc.X},{sc.Y},{pz}), {left:F0} from it");
        }
        else GD.Print($"live: housing {step}: no free side cell of ({c.X},{c.Y},{c.Z})");
        dist = await DriveTo(step, hud, frames, at, 110f, 60 * 4);
        hud.DriveEnd(); hud.FaceScripted(at); await frames(30);
        int before = OwnCurStateIdNow;
        bool polled = PollFunctionCube(FieldPortals.ToMs2(player.GlobalPosition));
        GD.Print($"live: housing {step}: at {dist:F0} from cell ({c.X},{c.Y},{c.Z}), state 0x{before:x}, cube action polls {polled}");
        var me = FieldPortals.ToMs2(player.GlobalPosition);
        foreach (int oc in new[] { 1, 2, 4 })
            if (FieldCubeCells()?.Functions?.Find(Ms2.Ui.FunctionCubes.Key(oc, Ms2.Ui.CubeCell.Key(c.X, c.Y, c.Z))) is { } fc)
                GD.Print($"live: housing {step}: function cube {fc.Id} kind {fc.Kind} subkind {fc.SubKind} by key {fc.ByActionKey} usable {fc.Usable} "
                    + $"model {fc.HasModel} at ({fc.Position.X:F0},{fc.Position.Y:F0},{fc.Position.Z:F0}), pc ({me.X:F0},{me.Y:F0},{me.Z:F0})");
        var fcn = player.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
        GD.Print($"live: housing {step}: the action key's current action {fcn?.CurrentAction}, polled cube {functionCubeAction.CurrentId}, plot mode {CubeMap?.PlotMode}, own home {CubeMap?.Owner == OwnAccountId}");
        await PressActionKey(frames);
        await frames(90);
        GD.Print($"live: housing {step}: after the action key state 0x{OwnCurStateIdNow:x}, pc sequence '{player.Anim?.CurrentAnimation}' playing {player.Anim?.IsPlaying()}, trigger editor {(TriggerEditor.IsOpen ? $"open on {TriggerEditor.CubeId}" : "closed")}");
        LogHouseState(step);
        shot($"useat_{itemId}.png");
    }

    async Task RemoveAtStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        // removeat:last: the cube the last spaceplace/cubetalk step put down
        bool last = step == "removeat:last";
        int itemId = last ? lastPlaced.Item : int.Parse(step["removeat:".Length..]);
        if ((last ? lastPlaced.Cell : HousingCellOf(itemId)) is not { } c) { check($"{step}: a cube of item {itemId}", false); return; }
        int key = Ms2.Ui.CubeCell.Key(c.X, c.Y, c.Z);
        int state = OwnCurStateIdNow;
        bool sent = SendCraftModeEnter();
        await until(() => CubeCraft.InCubeMode && CubeCraft.Guide != null, 60 * 10); await frames(60);
        GD.Print($"live: housing {step}: build mode request {sent}, in cube mode {CubeCraft.InCubeMode} (state before 0x{state:x}, now 0x{OwnCurStateIdNow:x})");
        if (CubeCraft.Guide is not { } guide) { check($"{step}: the build mode", false); return; }
        guide.Position = new System.Numerics.Vector3(c.X * Ms2.Ui.CubeCell.Size, c.Y * Ms2.Ui.CubeCell.Size, c.Z * Ms2.Ui.CubeCell.Size + 210f);
        await frames(10);
        int aimed = Ms2.Ui.CubeCell.Key(CubeCraft.Current.Cell);
        var rm = CubeRemoveKey();
        await frames(30);
        if (rm == Ms2.Ui.CubeCraftState.EditStop.Confirm) Ms2.Ui.Hud.MessageBoxQueue.Clear(0);
        await until(() => HousingItemAt(key) == 0, 60 * 5);
        if (HousingItemAt(key) != 0 && rm == Ms2.Ui.CubeCraftState.EditStop.Confirm)
        {
            GD.Print($"live: housing {step}: the box's close did not run the remove; the first button's path directly");
            CubeRemove();
            await until(() => HousingItemAt(key) == 0, 60 * 5);
        }
        await frames(30);
        GD.Print($"live: housing {step}: aimed 0x{aimed:x} for 0x{key:x}, remove {rm}, cell {(HousingItemAt(key) == 0 ? "empty" : "still holds a cube")}, state 0x{OwnCurStateIdNow:x}");
        check($"{step}: cell ({c.X},{c.Y},{c.Z}) is empty", HousingItemAt(key) == 0);
        if (HousingItemAt(key) == 0) housingCells.Remove(itemId);
        LogHouseState(step);
        shot($"removeat_{itemId}.png");
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
    }

    void SetsFxStep(string step, Action<string, bool> check)
    {
        var a = step["setsfx:".Length..].Split(':');
        int itemId = int.Parse(a[0]);
        var placed = (player?.GetParent() as Field)?.PlacedCubes;
        if (HousingCellOf(itemId) is not { } c || placed == null) { check($"{step}: a cube of item {itemId}", false); return; }
        string got = placed.SetsScripted(Ms2.Ui.CubeCell.Key(c.X, c.Y, c.Z));
        GD.Print($"live: housing {step}: cell ({c.X},{c.Y},{c.Z}) {got}");
        bool set = !got.StartsWith("set 0 ", StringComparison.Ordinal), house = !got.Contains(" house 0 ", StringComparison.Ordinal);
        check($"{step}: {got}", a[1] switch { "set" => set, "house" => house, "none" => !set && !house, _ => got.EndsWith(" seq " + a[1], StringComparison.Ordinal) });
    }

    void LogHouseState(string tag)
    {
        var sb = new StringBuilder();
        sb.Append($"live: housing state [{tag}] own state 0x{OwnCurStateIdNow:x}, trigger editor {(TriggerEditor.IsOpen ? $"open on {TriggerEditor.CubeId}" : "closed")}");
        var fc = player?.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
        var heads = fc?.GetChildren().OfType<CubeUgcHeadLayer>().FirstOrDefault();
        sb.Append($"\nlive: housing heads {(heads == null ? "none" : heads.Describe())}");
        var placed = (player?.GetParent() as Field)?.PlacedCubes;
        sb.Append($"\nlive: housing animated {(placed == null ? "none" : placed.DescribeAnimated())}");
        var balls = fc?.UgcBalls?.Manager;
        sb.Append($"\nlive: housing balls {balls?.Count ?? 0}");
        if (balls != null)
            foreach (var b in balls.All)
                sb.Append($" [{b.PositionMs2.X:F0},{b.PositionMs2.Y:F0},{b.PositionMs2.Z:F0} v {b.LinearVelocity.Length():F1}]");
        sb.Append($"\nlive: housing objects {Performance.GetMonitor(Performance.Monitor.ObjectCount)} nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)} resources {Performance.GetMonitor(Performance.Monitor.ObjectResourceCount)}");
        GD.Print(sb.ToString());
    }

    async Task BallWatchStep(string step, Func<int, Task> frames, Action<string, bool> check)
    {
        int secs = int.Parse(step["ballwatch:".Length..]);
        var fc = player?.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
        var balls = fc?.UgcBalls?.Manager;
        float last = -1;
        for (int s = 0; s < secs; s++)
        {
            await frames(60);
            if (balls == null) break;
            var sb = new StringBuilder($"live: housing {step} t={s + 1}s balls {balls.Count}");
            last = 0;
            foreach (var b in balls.All)
            {
                float v = b.LinearVelocity.Length();
                last = Math.Max(last, v);
                sb.Append($" [{b.PositionMs2.X:F0},{b.PositionMs2.Y:F0},{b.PositionMs2.Z:F0} v {v:F1}]");
            }
            GD.Print(sb.ToString());
        }
        check($"{step}: every ball came to rest (top speed {last:F1})", balls != null && balls.Count > 0 && last < 1f);
    }

    async Task BallKickStep(Ui.HudScene hud, Func<int, Task> frames)
    {
        var balls = (player?.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents)?.UgcBalls?.Manager;
        if (balls == null || balls.Count == 0 || player == null) { GD.Print("live: housing ballkick: no ball"); return; }
        var me = FieldPortals.ToMs2(player.GlobalPosition);
        var b = balls.All.OrderBy(x => (x.PositionMs2.X - me.X) * (x.PositionMs2.X - me.X) + (x.PositionMs2.Y - me.Y) * (x.PositionMs2.Y - me.Y)).First();
        var at = new Vector3(b.PositionMs2.X, b.PositionMs2.Z, -b.PositionMs2.Y);
        var dir = at - player.GlobalPosition; dir.Y = 0;
        GD.Print($"live: housing ballkick: ball at ({b.PositionMs2.X:F0},{b.PositionMs2.Y:F0},{b.PositionMs2.Z:F0}), {dir.Length():F0} away");
        // what holds the ball up: the down ray the ball layer casts (UgcBallLayer.ProbeFloorMs2), from the ball's top to 400
        // under its bottom, and the pc's own height
        using (var q = new PhysicsRayQueryParameters3D
        {
            CollisionMask = Movement.MoveConfig.DownRayGroups, HitBackFaces = false, HitFromInside = false,
            From = at + Vector3.Up * b.Radius, To = at - Vector3.Up * (b.Radius + 400f),
        })
        {
            using var hit = player.GetWorld3D().DirectSpaceState.IntersectRay(q);
            string what = hit.Count == 0 ? "nothing" : $"{((Vector3)hit["position"]).Y:F0} on {(hit["collider"].AsGodotObject() as Node)?.GetPath().ToString() ?? "?"}";
            GD.Print($"live: housing ballkick: awake {b.Awake}, radius {b.Radius:F0}, down ray hits {what}, pc z {me.Z:F0}");
            q.From = player.GlobalPosition + Vector3.Up * 10f; q.To = player.GlobalPosition + Vector3.Up * 1200f; q.HitBackFaces = true;
            using var up = player.GetWorld3D().DirectSpaceState.IntersectRay(q);
            GD.Print($"live: housing ballkick: over the pc the first hit is {(up.Count == 0 ? "nothing" : $"{((Vector3)up["position"]).Y:F0}, normal {(Vector3)up["normal"]}")}");
        }
        // a ball moves on a skill's hit (the tag pass's TryKick), so the pc stands 80 off the ball on its side, faces it and
        // attacks; a hosted ball starts on the pc, which then stands off against its facing
        if (dir.Length() < 20f) { dir = -player.GlobalTransform.Basis.Z; dir.Y = 0; }
        if (dir.LengthSquared() < 0.01f) dir = Vector3.Forward;
        var stand = at - dir.Normalized() * 80f; stand.Y = player.GlobalPosition.Y;
        float dist = hud.DriveTowardScripted(stand, false);
        for (int i = 0; i < 60 * 8 && dist > 30; i++) { dist = hud.DriveTowardScripted(stand, false); await frames(1); }
        hud.DriveEnd(); await frames(20);
        hud.FaceScripted(at); await frames(10);
        bool cast = hud.AttackScripted();
        float top = 0;
        for (int i = 0; i < 60 * 2; i++) { await frames(1); top = Math.Max(top, b.LinearVelocity.Length()); }
        GD.Print($"live: housing ballkick: attack {(cast ? "cast" : "refused")} {dist:F0} from the stand point, ball now "
            + $"({b.PositionMs2.X:F0},{b.PositionMs2.Y:F0},{b.PositionMs2.Z:F0}) v {b.LinearVelocity.Length():F1}, top {top:F1}");
    }

    async Task BannerKeyStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        await until(() => UgcBanners.Count > 0, 60 * 20);
        if (UgcBanners.Count == 0 || player == null) { check("bannerkey: the field has banners", false); return; }
        int want = step.Length > "bannerkey:".Length ? int.Parse(step["bannerkey:".Length..]) : 0;
        var near = BannerTarget(want);
        GD.Print($"live: housing bannerkey: {UgcBanners.Count} banner(s): {string.Join(" ", BannerRegistry.All.Select(b => $"{b.BannerId} ({b.Position.X:F0},{b.Position.Y:F0},{b.Position.Z:F0})"))}; {(want != 0 ? $"banner {want}" : "nearest")} ({near.X:F0},{near.Y:F0},{near.Z:F0})");
        var at = GodotOf(near);
        float dist = hud.DriveTowardScripted(at, true);
        // with an id the walk goes on past the other banners until the action polls that one
        bool polled = false;
        bool Polled() => PollUgcBanner(FieldPortals.ToMs2(player.GlobalPosition)) && (want == 0 || RegistUgcAction.Current?.BannerId == (uint)want);
        for (int i = 0; i < 60 * (want != 0 ? 90 : 30) && dist > 60 && !(polled = Polled()); i++)
        { dist = hud.DriveTowardScripted(at, true); await frames(1); }
        hud.DriveEnd(); hud.FaceScripted(at); await frames(30);
        polled = PollUgcBanner(FieldPortals.ToMs2(player.GlobalPosition));
        GD.Print($"live: housing bannerkey: at {dist:F0} from the banner, the banner action polls {polled} (banner {RegistUgcAction.Current?.BannerId ?? 0})");
        await PressActionKey(frames);
        await until(() => hud.BannerDialog != null, 60 * 5); await frames(60);
        GD.Print($"live: housing bannerkey: dialog {(hud.BannerDialog != null ? $"open on banner {hud.BannerDialog.BannerId}" : "not open")}");
        check("bannerkey: the action key opens the banner dialog", hud.BannerDialog != null);
        shot("bannerkey.png");
    }

    async Task BannerDrawnStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        var args = step.Split(':');
        int secs = args.Length > 1 ? int.Parse(args[1]) : 600;
        int want = args.Length > 2 ? int.Parse(args[2]) : 0;
        await until(() => UgcBanners.Count > 0, 60 * 20);
        if (UgcBanners.Count == 0 || player == null) { check("bannerdrawn: the field has banners", false); return; }
        // the login's guide window covers the field: Esc closes it
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true });
        await frames(2);
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = false });
        await frames(30);
        var near = BannerTarget(want);
        var at = GodotOf(near);
        float dist = hud.DriveTowardScripted(at, true);
        for (int i = 0; i < 60 * (want != 0 ? 90 : 30) && dist > 300; i++) { dist = hud.DriveTowardScripted(at, true); await frames(1); }
        hud.DriveEnd(); hud.FaceScripted(at); await frames(60);
        var field = Field.Active?.BannerPictures;
        var pc = FieldPortals.ToMs2(player.GlobalPosition);
        GD.Print($"live: housing bannerdrawn: at {dist:F0} from the banner ({near.X:F0},{near.Y:F0},{near.Z:F0}), pc at ({pc.X:F0},{pc.Y:F0},{pc.Z:F0}); field picture meshes {field?.Count ?? 0}, drawn {field?.Drawn ?? 0}");
        shot("bannerdrawn_before.png");
        int id = 0;
        Ms2.Ui.Hud.UgcBannerPictures.Picture pic = default;
        bool Drawn()
        {
            var pics = BannerPictures; var f = Field.Active?.BannerPictures;
            if (pics == null || f == null) return false;
            foreach (var (b, p) in pics.AllShown)
                if (p.Source == Ms2.Ui.Hud.UgcBannerPictures.Source.File && (want == 0 || b == want) && f.IsDrawn(b)) { id = b; pic = p; return true; }
            return false;
        }
        await until(Drawn, 60 * secs);
        bool ok = Drawn();
        await frames(60);
        var reg = ok ? BannerPictures?.Registered(id) : null;
        GD.Print($"live: housing bannerdrawn: {(ok ? $"banner {id} draws file kind {pic.Kind} \"{pic.Name}\" (registered {(reg != null ? "yes" : "no")})" : "no downloaded picture drawn")}; drawn {Field.Active?.BannerPictures?.Drawn ?? 0}");
        check("bannerdrawn: a registered banner's downloaded picture is drawn on its mesh", ok);
        shot("bannerdrawn.png");
    }

    /// <summary>The banner a banner step walks to: the banner id's place (<see cref="BannerRegistry"/>), or the banner nearest
    /// the pc when the id is 0 or not in the field.</summary>
    Ms2.Formats.Model.Vec3 BannerTarget(int bannerId)
    {
        if (bannerId != 0 && BannerRegistry.Find((uint)bannerId) is { } o) return new(o.Position.X, o.Position.Y, o.Position.Z);
        if (bannerId != 0) GD.Print($"live: housing banner {bannerId} is not in the field, the nearest banner instead");
        var me = FieldPortals.ToMs2(player.GlobalPosition);
        return UgcBanners.OrderBy(b => (b.X - me.X) * (b.X - me.X) + (b.Y - me.Y) * (b.Y - me.Y)).First();
    }

    async Task BannerReserveStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        // bannerreserve:now asks for the current hour of today in the server's zone (the server takes an hour that has not
        // ended), so a second client can see the banner in the same run; an hour number asks for that hour of the next day.
        string arg = step.Length > "bannerreserve:".Length ? step["bannerreserve:".Length..] : "12";
        bool thisHour = arg == "now";
        int hour = thisHour ? Ms2.Net.MsTime.LocalTm(ServerTime).Hour : int.Parse(arg);
        var dlg = hud.BannerDialog;
        if (dlg == null) { check($"{step}: the banner dialog is open", false); return; }
        string dir = ProjectSettings.GlobalizePath("user://ugc/image/");
        System.IO.Directory.CreateDirectory(dir);
        using (var img = Image.CreateEmpty(64, 64, false, Image.Format.Rgb8))
        {
            img.Fill(new Color(0.2f, 0.6f, 0.9f));
            img.SavePng(System.IO.Path.Combine(dir, "harness-banner.png"));
        }
        dlg.RefreshFileList();
        dlg.SelectThumbnail(0);
        if (!thisHour) dlg.MoveDay(1);
        dlg.SetHourPicked(hour, true);
        await frames(30);
        int date = dlg.SelectedDate.Date, bannerId = dlg.BannerId;
        var ugc = dlg.Manager;
        int notices0 = hud.SystemNoticesScripted.Count;
        GD.Print($"live: housing {step}: banner {dlg.BannerId}, files {dlg.Manager.FileCount}, picked {string.Join(",", dlg.PickedHours)}, price {dlg.TotalPrice()} (pay {dlg.PayType()})");
        shot("bannerreserve_dialog.png");
        bool asked = dlg.UploadFile(0);
        await frames(30);
        var box = hud.ShownBoxScripted();
        GD.Print($"live: housing {step}: upload asked {asked}, box {(box == null ? "none" : $"0x{box.Id:x}")}");
        shot("bannerreserve_terms.png");
        if (asked && box != null) hud.BagBoxAnswerScripted(box, 0, "terms,checkbox0:true");
        bool sent = dlg.ReservePending;   // read before any frame: the mode 0x14 answer clears it
        GD.Print($"live: housing {step}: reserve sent {sent}");
        check($"{step}: the reserve went out", asked && sent);
        await until(() => hud.BannerDialog == null, 60 * 30); await frames(60);
        var after = hud.ShownBoxScripted();
        GD.Print($"live: housing {step}: dialog {(hud.BannerDialog == null ? "closed" : "still open")}, box {(after == null ? "none" : $"0x{after.Id:x} \"{after.Msg}\"")}");
        check($"{step}: the upload ran and closed the dialog", hud.BannerDialog == null);
        var (notices, lastNotice) = hud.SystemNoticesScripted;
        GD.Print($"live: housing {step}: notices since the reserve {notices - notices0}{(notices > notices0 ? $", last \"{lastNotice}\"" : "")}");
        check($"{step}: no error notice", notices == notices0);
        check($"{step}: the done box (common 0x468) shows", after != null && after.Msg == Ms2.Ui.Hud.MessageBoxData.Common(0x468));
        shot("bannerreserve_done.png");
        if (after != null) { hud.BagBoxAnswerScripted(after, 0, ""); await frames(15); }
        await until(() => ugc.GetReserveBannerHours(bannerId, date).ContainsKey(hour), 60 * 10);
        var listed = ugc.GetReserveBannerHours(bannerId, date);
        GD.Print($"live: housing {step}: banner {bannerId} day {date} reserved hours {string.Join(",", listed.Select(kv => $"{kv.Key}:{kv.Value.Name}/{kv.Value.State}"))}");
        check($"{step}: the banner lists hour {hour} of {date} as {Me.User?.Name}", listed.TryGetValue(hour, out var mine) && mine.Name == Me.User?.Name);
    }

    /// <summary>bannerprice:&lt;hour&gt;  in the open banner dialog (GitHub issue #140): the fee label and the hour tooltip carry the
    /// pay type's icon (FUN_1418fec00's s_common_payment img, uicommon.cpp:912-926).</summary>
    async Task BannerPriceStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        var dlg = hud.BannerDialog;
        if (dlg == null) { check($"{step}: the banner dialog is open", false); return; }
        int hour = step.Length > "bannerprice:".Length ? int.Parse(step["bannerprice:".Length..]) : 15;
        dlg.MoveDay(1);
        dlg.SetHourPicked(hour, true);
        await frames(30);
        string icon = dlg.PayType() == 10 ? "export_common_icon_rbmerat" : "export_common_icon_merat";
        string fee = hud.BannerFeeTextScripted() ?? "";
        GD.Print($"live: housing {step}: banner {dlg.BannerId} picked {string.Join(",", dlg.PickedHours)}, price {dlg.TotalPrice()} (pay {dlg.PayType()}), fee label \"{fee}\"");
        check($"{step}: the fee label carries {icon}", fee.Contains(icon, StringComparison.OrdinalIgnoreCase));
        string tipText = (dlg.GetTooltip(new object[] { "m_timeSlot" + hour }) as Ms2.Ui.AsTooltip)?["text"] as string ?? "";
        GD.Print($"live: housing {step}: hour {hour} tooltip text \"{tipText}\"");
        check($"{step}: the hour tooltip text carries {icon}", tipText.Contains(icon, StringComparison.OrdinalIgnoreCase));
        Vector2? at = hud.BannerHourPointScripted(hour);
        GD.Print($"live: housing {step}: hour {hour} slot point {(at is { } a ? a.ToString() : "none")}");
        if (at == null)
        {
            // no named row to hover: the movie's own tooltip route for the same type string (getTooltip "m_timeSlot<hour>")
            GD.Print($"live: housing {step}: pinned {hud.PinBannerHourTipScripted(hour)}");
            await frames(40);
            check($"{step}: the hour {hour} tooltip shows", Ui.HudScene.OpenTooltipsScripted() > 0);
        }
        else if (at is { } pt)
        {
            Input.WarpMouse(new Vector2(20, 20)); await frames(10);
            Input.WarpMouse(pt);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = pt, GlobalPosition = pt });
            await until(() => Ui.HudScene.OpenTooltipsScripted() > 0, 60 * 5); await frames(40);
            GD.Print($"live: housing {step}: slot at {pt}, tooltips open {Ui.HudScene.OpenTooltipsScripted()}");
            check($"{step}: the hour {hour} tooltip shows on hover", Ui.HudScene.OpenTooltipsScripted() > 0);
        }
        shot("bannerprice.png");
        dlg.SetHourPicked(hour, false);
        dlg.MoveDay(-1);
        await frames(15);
    }

    /// <summary>bannerlist:&lt;days&gt;  in the open banner dialog: moves the given days ahead and shoots the hour list (the reserved hours
    /// drawn with their owner's name).</summary>
    async Task BannerListStep(string step, Ui.HudScene hud, Func<int, Task> frames, Action<string> shot, Action<string, bool> check)
    {
        var dlg = hud.BannerDialog;
        if (dlg == null) { check($"{step}: the banner dialog is open", false); return; }
        int days = step.Length > "bannerlist:".Length ? int.Parse(step["bannerlist:".Length..]) : 1;
        if (days != 0) dlg.MoveDay(days);
        await frames(60);
        var listed = dlg.Manager.GetReserveBannerHours(dlg.BannerId, dlg.SelectedDate.Date);
        GD.Print($"live: housing {step}: banner {dlg.BannerId} day {dlg.SelectedDate.Date} reserved hours {string.Join(",", listed.Select(kv => $"{kv.Key}:{kv.Value.Name}/{kv.Value.State}"))}");
        check($"{step}: the dialog lists a reserved hour", listed.Count > 0);
        shot("bannerlist.png");
    }
}
#endif
