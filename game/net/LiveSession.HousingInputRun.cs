#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// Live harness for the build mode's keys, each through real key events:
/// spaceplace:item  the build mode with the item, the guide left where its rise settles (no scripted move), the Space key;
///             logs the pc's point and the guide's point, cell, check and look; checks: the cube is on the guide's cell.
/// cubetalk:item  the build mode with the item, the guide left where it settles, a quest postbox talk opened without an npc,
///             the Space key: checks the talk went on a page (or ended) and nothing was placed; then the talk ended and the
///             Space key again: checks the cube is on the guide's cell.
/// cubesearch  the build mode (the palette open), Enter: checks the search box took the focus; the first row's first two
///             letters typed and Enter: checks the palette's search is that text and the list is shorter; the build mode off.
/// cubeenter  the build mode (the palette open), Enter under each holder of the key: a focused chat input, a world map opened
///             over the palette, a talk (the palette hidden); checks the palette's search box took no focus each time; then
///             Enter with none of them: checks the box takes the focus.
/// </summary>
public partial class LiveSession
{
    ((int X, int Y, int Z)? Cell, int Item) lastPlaced;     // for removeat:last

    static async Task PressKey(Func<int, Task> frames, Key key, char text = '\0')
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = text, Pressed = true });
        await frames(3);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = text, Pressed = false });
        await frames(10);
    }

    int GuideCellKey(out (int X, int Y, int Z) cell)
    {
        cell = default;
        if (CubeCraft.Current is not { } c) return 0;
        var at = Ms2.Ui.CubeCell.Of(c.Cell);
        cell = (at.X, at.Y, at.Z);
        return Ms2.Ui.CubeCell.Key(at.X, at.Y, at.Z);
    }

    void LogGuide(string step, string phase, Ui.HudScene hud) =>
        GD.Print($"live: {step}: {phase}: pc {(player != null && IsInstanceValid(player) ? World.FieldPortals.ToMs2(player.GlobalPosition) : null)}, "
            + $"guide {CubeCraft.Guide?.Position}, cell {CubeCraft.Current?.Cell}, check {CubeCraft.Current?.Check}, look {CubeCraft.Current?.GuideAsset}, {BuildWhy()}, {hud.CubePaletteEnterGateScripted()}");

    // the build validator's answer for the guide's cell and the lock's inputs (the housing grades, the construction unlock)
    string BuildWhy()
    {
        if (CubeCraft.BuildContext is not { } ctx || CubeCraft.Current is not { } c) return "no build context";
        var at = Ms2.Ui.CubeCell.Of(c.Cell);
        var r = Ms2.Ui.CubeBuildValidator.Build(ctx, (at.X, at.Y, at.Z), c.Item);
        return $"build {r.Outcome} code 0x{r.Code:x} open {r.OpenReason}, locked {CubeCraft.IsItemLocked(c.Item?.ItemId ?? 0)}, "
            + $"grade {Housing.Grade}, in owner's house {Housing.InOwnersHouse} (owner grade {Housing.OwnerGrade}), unlocked {CubeCraft.ConstructionUnlocked}";
    }

    // an item not in the bag asks first (box 0x1a, PlaceOrBuySelected); yes buys and places it
    async Task AnswerBuyBox(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, int key, int itemId)
    {
        await until(() => HousingItemAt(key) == itemId || hud.ShownBoxScripted() != null, 60 * 5); await frames(20);
        if (hud.ShownBoxScripted() is { } buy)
        {
            shot($"{step.Split(':')[0]}_buy_box.png");
            GD.Print($"live: {step}: Space box \"{buy.Msg}\" yes: {(hud.BagBoxAnswerScripted(buy, 0, buy.Extra ?? "") ? "answered" : "no box")}");
        }
        await until(() => HousingItemAt(key) == itemId, 60 * 5); await frames(30);
        if (HousingItemAt(key) == itemId) lastPlaced = (Ms2.Ui.CubeCell.Unpack(key), itemId);
    }

    async Task SpacePlaceStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["spaceplace:".Length..]);
        if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
        await frames(40);
        LogGuide(step, "settled", hud);
        int key = GuideCellKey(out var cell);
        shot("spaceplace_guide.png");
        await PressKey(frames, Key.Space);
        await AnswerBuyBox(step, hud, frames, until, shot, key, itemId);
        LogGuide(step, "after Space", hud);
        check($"{step}: Space put the cube on the guide's cell {cell} (cube {HousingItemAt(key)})", key != 0 && HousingItemAt(key) == itemId);
        shot("spaceplace_placed.png");
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
    }

    async Task CubeTalkStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["cubetalk:".Length..]);
        if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
        await frames(40);
        LogGuide(step, "settled", hud);
        int key = GuideCellKey(out var cell);
        var talk = World.NpcTalk.Current;
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        bool begun = false;
        if (talk != null && packs != null)
            foreach (var q in World.NpcTalk.ClientQuests(packs).PostboxQuestIds)
                if (begun = talk.BeginTalkWithoutNpc((int)q, World.NpcTalk.ClientQuests(packs).Quest((int)q)?.StartNpc ?? 0)) break;
        await until(() => talk?.Open == true, 60 * 5); await frames(60);
        int page = talk?.Page ?? -1, script = talk?.ScriptId ?? 0;
        GD.Print($"live: {step}: talk begun {begun}, open {talk?.Open}, script {script}, page {page}, guide cell {cell} check {CubeCraft.Current?.Check}");
        check($"{step}: a talk is open in the build mode", talk?.Open == true && CubeCraft.InCubeMode);
        shot("cubetalk_open.png");
        int taken = talk?.ActionKeysTakenScripted ?? 0;
        await PressKey(frames, Key.Space);
        await frames(60);
        int took = (talk?.ActionKeysTakenScripted ?? 0) - taken;
        GD.Print($"live: {step}: after Space: talk took {took}, open {talk?.Open}, script {talk?.ScriptId}, page {talk?.Page}, cube on the cell {HousingItemAt(key)}, action keys {Ms2.Ui.InputBlock.ActionKeys}");
        check($"{step}: Space went to the talk (took {took}, page {page} -> {talk?.Page}, open {talk?.Open})", took == 1);
        check($"{step}: Space under the talk placed nothing and asked nothing (cube {HousingItemAt(key)}, box {hud.ShownBoxScripted()?.Msg})",
            key != 0 && HousingItemAt(key) == 0 && hud.ShownBoxScripted() == null);
        shot("cubetalk_space.png");
        talk?.End();
        await until(() => talk?.Open != true, 60 * 5); await frames(60);
        await PressKey(frames, Key.Space);
        await AnswerBuyBox(step, hud, frames, until, shot, key, itemId);
        GD.Print($"live: {step}: after the talk, Space: cube on the cell {HousingItemAt(key)}");
        check($"{step}: with the talk ended Space places (cube {HousingItemAt(key)})", HousingItemAt(key) == itemId);
        shot("cubetalk_placed.png");
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
    }

    async Task<bool> OpenPalette(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string, bool> check)
    {
        SendCraftModeEnter();
        await until(() => CubeCraft.InCubeMode && hud.CubePaletteReadyScripted, 60 * 10); await frames(60);
        if (hud.CubePaletteSearchScripted() is { Focused: false }) return true;
        check($"{step}: the palette is open with its box unfocused ({hud.CubePaletteSearchScripted()})", false);
        return false;
    }

    async Task ClosePalette(Func<int, Task> frames, Func<Func<bool>, int, Task> until)
    {
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
    }

    async Task CubeEnterStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        // a chat input focused without its window raised (the whisper key's way)
        if (!await OpenPalette(step, hud, frames, until, check)) return;
        bool chat = hud.FocusChatInputScripted();
        await frames(10);
        GD.Print($"live: {step}: chat input focused {chat}: {hud.CubePaletteEnterGateScripted()}");
        await PressKey(frames, Key.Enter);
        var s = hud.CubePaletteSearchScripted();
        GD.Print($"live: {step}: chat: after Enter: {s}, chat input {hud.ChatInputActiveScripted}, {hud.CubePaletteEnterGateScripted()}");
        check($"{step}: a focused chat input keeps Enter (staged {chat}, box focused {s?.Focused})", chat && s?.Focused == false);
        shot("cubeenter_chat.png");
        hud.ReleaseChatInputsScripted();
        await ClosePalette(frames, until);

        // a world map opened over the palette
        if (!await OpenPalette(step, hud, frames, until, check)) return;
        hud.OpenWorldMapScripted();
        await until(hud.WorldMapOpenScripted, 60 * 10); await frames(60);
        GD.Print($"live: {step}: world map open {hud.WorldMapOpenScripted()}: {hud.CubePaletteEnterGateScripted()}");
        await PressKey(frames, Key.Enter);
        s = hud.CubePaletteSearchScripted();
        GD.Print($"live: {step}: world map: after Enter: {s}, {hud.CubePaletteEnterGateScripted()}");
        check($"{step}: a world map over the palette keeps Enter (map {hud.WorldMapOpenScripted()}, box focused {s?.Focused})",
            hud.WorldMapOpenScripted() && s?.Focused == false);
        shot("cubeenter_worldmap.png");
        hud.CloseWorldMapScripted();
        hud.ReleaseChatInputsScripted();
        await frames(30);
        await ClosePalette(frames, until);

        // a talk (the dialog layer hidden)
        if (!await OpenPalette(step, hud, frames, until, check)) return;
        var talk = World.NpcTalk.Current;
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        if (talk != null && packs != null)
            foreach (var q in World.NpcTalk.ClientQuests(packs).PostboxQuestIds)
                if (talk.BeginTalkWithoutNpc((int)q, World.NpcTalk.ClientQuests(packs).Quest((int)q)?.StartNpc ?? 0)) break;
        await until(() => talk?.Open == true, 60 * 5); await frames(60);
        GD.Print($"live: {step}: talk open {talk?.Open}: {hud.CubePaletteEnterGateScripted()}");
        await PressKey(frames, Key.Enter);
        s = hud.CubePaletteSearchScripted();
        GD.Print($"live: {step}: talk: after Enter: {s}, {hud.CubePaletteEnterGateScripted()}");
        check($"{step}: a palette hidden under a talk reads no Enter (talk {talk?.Open}, box focused {s?.Focused})", talk?.Open == true && s?.Focused == false);
        shot("cubeenter_talk.png");
        talk?.End();
        await until(() => talk?.Open != true, 60 * 5); await frames(60);
        hud.ReleaseChatInputsScripted();
        await ClosePalette(frames, until);

        // none of them: the palette takes Enter
        if (!await OpenPalette(step, hud, frames, until, check)) return;
        GD.Print($"live: {step}: none: {hud.CubePaletteEnterGateScripted()}");
        await PressKey(frames, Key.Enter);
        s = hud.CubePaletteSearchScripted();
        GD.Print($"live: {step}: none: after Enter: {s}");
        check($"{step}: with none of them Enter focuses the box (box focused {s?.Focused})", s?.Focused == true);
        shot("cubeenter_none.png");
        await ClosePalette(frames, until);
    }

    async Task CubeSearchStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        SendCraftModeEnter();
        await until(() => CubeCraft.InCubeMode && hud.CubePaletteReadyScripted, 60 * 10); await frames(60);
        if (hud.CubePaletteSearchScripted() is not { } s0) { check($"{step}: the palette is open", false); return; }
        GD.Print($"live: {step}: open: {s0}, {hud.CubePaletteEnterGateScripted()}");
        shot("cubesearch_open.png");
        await PressKey(frames, Key.Enter);
        var s1 = hud.CubePaletteSearchScripted();
        GD.Print($"live: {step}: after Enter: {s1}, {hud.CubePaletteEnterGateScripted()}");
        check($"{step}: Enter gives the search box the focus", s1?.Focused == true);
        string text = s0.First is { Length: >= 2 } f ? f[..2] : s0.First ?? "";
        foreach (char ch in text) await PressKey(frames, Key.None, ch);
        var s2 = hud.CubePaletteSearchScripted();
        bool typed = s2?.Box == text;
        if (!typed) hud.CubePaletteSearchTextScripted(text);
        GD.Print($"live: {step}: text '{text}' {(typed ? "typed" : "set by script")}: {hud.CubePaletteSearchScripted()}");
        shot("cubesearch_typed.png");
        await PressKey(frames, Key.Enter);
        await frames(30);
        var s3 = hud.CubePaletteSearchScripted();
        GD.Print($"live: {step}: after the second Enter: {s3}");
        check($"{step}: Enter searches the box's text ('{s3?.Search}', {s0.Listed} -> {s3?.Listed} rows)", text.Length > 0 && s3?.Search == text && s3?.Listed < s0.Listed);
        shot("cubesearch_searched.png");
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(30);
    }
}
#endif
