using System;
using Godot;
using Ms2Godot.Net;

namespace Ms2Godot.Ui;

// ---- compact skill control: uiskillcompactcontrol run by its own ActionScript, UISkillCompactControlDialog's C++ side as
// SkillCompactControlController (game menu entry 27 "compactkey", key action 400031: CUIService::ToggleDialog(0x4ef6))

public partial class HudScene
{
    MovieDialog skillCompactMovie;              // from open until OnEndClose
    Ms2.Ui.Hud.SkillCompactControlController skillCompact;
    int[] skillCompactShot;                     // --skillcompact subJob[,level]

    bool SkillCompactOpen => skillCompact?.IsClosed == false;

    /// <summary>CUIService::ToggleDialog(0x4ef6): open when closed, else vfunc_67.</summary>
    void ToggleSkillCompact()
    {
        if (!SkillCompactOpen) OpenSkillCompact();
        else skillCompact.Close();
    }

    /// <summary>
    /// Opens the compact skill control window over the live session's skill book: the window asks for the saved tabs
    /// (SkillMacro mode 0) and takes the 0xD1 mode 0 answer; its close sends them back (mode 1) and keeps them as the skill
    /// system's compact configs. With no live session, over a new character's book of the HUD's job and an answer with no tabs
    /// (the window then makes its one default tab). A live session without its book yet opens nothing.
    /// </summary>
    void OpenSkillCompact()
    {
        if (GuideRefusesOpen("SkillCompactControl")) return;
        if (skillCompactMovie != null) { skillCompactMovie.Host.Unload(); skillCompactMovie.QueueFree(); skillCompactMovie = null; }
        var live = LiveSession.Instance;
        var tables = hudModel.Tables.Skills;
        var book = live != null ? live.SkillBook : Ms2.Ui.UiFixture.NewCharacterSkillBook(tables.Jobs, hudModel.Player.SubJob / 10);
        if (book == null) { GD.Print("skill compact: the live session has no skill book yet"); return; }
        var jobs = Ms2.Ui.Skills.JobSystem.ForPlayer(hudModel, book);   // with the skill set and the tier levels (JobSystemCli::vfunc_1 / vfunc_2)
        var c = new Ms2.Ui.Hud.SkillCompactControlController { Jobs = jobs, KeySet = Ms2.Ui.KeyTable.PromptPriority };   // CKeyTable::FUN_1414319f0
        // ASTooltip(pPlayer, 0x10, 2) + FUN_1409e1b80(id, 0) -> FUN_1409e1c50(id, level, 0)
        var tipPlayer = SkillTooltipPlayer(jobs);
        c.SkillTooltip = (id, level) =>
        {
            tipPlayer.Level = hudModel.Player.Level;
            return Ms2.Ui.Skills.SkillTooltip.Build(hudModel.Tables, tipPlayer, id, level, 0x10, false);
        };
        Action<Ms2.Net.Packets.SkillMacroPacket> onMacro = c.OnSkillMacro;
        if (live != null)
        {
            c.RequestTabs += live.RequestSkillMacro;
            c.Save += live.SaveSkillMacro;
            c.ConfigsChanged += tabs => { live.CompactConfigs = tabs; FeedCompactConfigs(tabs, true); };   // SetCompactConfigs (FUN_140fa1400)
            live.SkillMacro += onMacro;
        }
        else
        {
            c.RequestTabs += () => Callable.From(() => c.OnSkillMacro(Ms2.Net.Packets.SkillMacroPacket.Read(
                new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.SkillMacroPacket.Write(0, Array.Empty<Ms2.Net.Packets.SkillMacroTab>()))))).CallDeferred();
            c.Save += tabs => GD.Print($"skill compact: {tabs.Count} tabs are not sent (no live session)");
            c.ConfigsChanged += tabs => FeedCompactConfigs(tabs, true);   // SetCompactConfigs (FUN_140fa1400)
        }
        c.HotKeyCapture += on =>   // CSkillSystem::FUN_141767df0 (skillslot.cpp:2558-2567)
        {
            Player.SetOwnStateFlags(Ms2.Ui.Hud.SkillCompactControlController.HotKeyStateFlag, on);
            compact.HotKeyCapture(on, (uint)Time.GetTicksMsec());
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            if (live != null) live.SkillMacro -= onMacro;
            m.Host.Unload();
            m.QueueFree();
            if (skillCompactMovie == m) skillCompactMovie = null;
        };
        skillCompact = c; skillCompactMovie = m;
        uiRoot.AddChild(m);
    }

    /// <summary>The client key id of a physical key (the first one <see cref="GodotKeyOfId"/> maps to it: the left one of a pair), 0 for none.</summary>
    static int IdOfGodotKey(Key key)
    {
        for (int id = 1; id < GodotKeysById.Length; id++)
            if (GodotKeyOfId(id) == key) return id;
        return 0;
    }

    /// <summary>The client key id of a key event: <see cref="IdOfGodotKey"/>, but the right Ctrl, Shift, Alt or Windows key
    /// (InputEventKey.Location Right) gives the right key's id, the higher one of its pair (NiInputKeyboard's KEY_RCONTROL,
    /// KEY_RSHIFT, KEY_RMENU, KEY_RWIN). A key with no side, or a platform that reports none, gives the left id.</summary>
    internal static int IdOfKey(InputEventKey k)
    {
        int id = IdOfGodotKey(k.PhysicalKeycode);
        if (k.Location != KeyLocation.Right) return id;
        int other = Ms2.Ui.KeyboardKeys.OtherSideOf(id);
        return other > id ? other : id;
    }

    /// <summary>The window's keys: while its hot key field reads a key (vfunc_13 @0x140f9e700), every press goes to it.</summary>
    bool SkillCompactKeys(InputEventKey k)
    {
        if (!SkillCompactOpen || !ViewShown(skillCompactMovie)) return false;
        skillCompact.KeySet = Ms2.Ui.KeyTable.PromptPriority;   // CKeyTable::FUN_1414319f0
        if (skillCompact.CapturingKey) return skillCompact.OnKey(IdOfKey(k));
        return false;
    }

    /// <summary>The pad's held keys for the hot key capture: the active joypad's buttons by their slot
    /// (<see cref="Ms2Godot.Movement.PadPoll.KeyDown"/>), the triggers by the client's analog threshold.</summary>
    internal static bool PadKeyDown(int key) => Ms2Godot.Movement.PadPoll.KeyDown(key);

    internal static readonly System.Func<int, bool> padKeyDown = PadKeyDown;

    /// <summary>vfunc_13 @0x140f9e700's pad side, each frame while the window's hot key field reads a key and the pad option is
    /// on (the pad is polled only then, SetGamePadEnabled): FindActiveComboPrefixKey(0) and FindActiveKey(0) over the pad's keys
    /// (<see cref="Ms2.Ui.Hud.SkillCompactControlController.OnPadKeys"/>). No allocation.</summary>
    /// <summary>The options dialog's key edit takes the pressed key (CGameOptionInputDefault::vfunc_8): Escape is a key then too. Nothing
    /// pressed during it acts in the game: not a key the client has no id for, nor one pressed while its question waits.</summary>
    bool OptionKeys(InputEventKey k)
    {
        if (!ViewShown(optionMovie) || optionDialog is not { IsEditingKey: true } d) return false;
        int id = IdOfKey(k);
        return id == 0 || d.OnKeyId(id) || k.Keycode != Key.Escape && MessageBoxLayer.Instance?.Shown == true;
    }

    /// <summary>A key's release in the options dialog's key edit: a Ctrl, Shift or Alt pressed in the edit binds on its release, so a
    /// wheel notch with it held can bind the wheel key first (<see cref="Ms2.Formats.Options.WheelKeys"/>).</summary>
    bool OptionKeyUp(InputEventKey k) =>
        !k.Pressed && ViewShown(optionMovie) && optionDialog is { IsEditingKey: true } d && IdOfKey(k) is var id and not 0 && d.OnKeyUpId(id);

    /// <summary>The same polled on the pad: the shoulder key held (FindActiveComboPrefixKey) and the key held (FindActiveKey), while the
    /// pad option is on; a shoulder key alone binds once it is let go. No allocation.</summary>
    void OptionPadKeys()
    {
        if (!ViewShown(optionMovie) || optionDialog is not { IsEditingKey: true } d) { optionCellNew = true; return; }
        if (!appFocused || !Ms2Godot.Movement.MoveInput.IsAppActive || !GameOptions.GamePad.Use) return;
        var keys = hudModel?.Keys;
        if (keys == null) return;
        int prefix = Ms2.Ui.KeyTable.FindActiveComboPrefixKey(padKeyDown), active = keys.FindActivePadKey(padKeyDown);
        // the button that began the edit is still held: it is not the key
        if (optionCellNew && (prefix | active) != 0) return;
        optionCellNew = false;
        d.OnPadKeys(prefix, active);
    }

    bool optionCellNew = true;

    /// <summary>A window's key field is reading the pad's keys (<see cref="OptionPadKeys"/>, <see cref="SkillCompactPadKeys"/>): the
    /// press is the key it binds and runs no action (the client's key dispatch gives the dialog's vfunc_13 the key first).</summary>
    bool PadKeyCaptured => GameOptions.GamePad.Use
        && ((ViewShown(optionMovie) && optionDialog is { IsEditingKey: true })
            || (SkillCompactOpen && ViewShown(skillCompactMovie) && skillCompact.CapturingKey));

    void SkillCompactPadKeys()
    {
        OptionPadKeys();
        if (!SkillCompactOpen || !ViewShown(skillCompactMovie)) return;
        skillCompact.KeySet = Ms2.Ui.KeyTable.PromptPriority;   // CKeyTable::FUN_1414319f0
        // CKeyTable::FindActiveKey / FindActiveComboPrefixKey (keytable.cpp:1648, :1672) and MS2InputService::IsKeyDownGated
        // (ms2inputservice.cpp:236) return 0/false when g_bAppActive == 0.
        if (!appFocused || !Ms2Godot.Movement.MoveInput.IsAppActive || !skillCompact.CapturingKey || !GameOptions.GamePad.Use) return;
        var keys = hudModel?.Keys;
        if (keys == null) return;
        skillCompact.OnPadKeys(Ms2.Ui.KeyTable.FindActiveComboPrefixKey(padKeyDown), keys.FindActivePadKey(padKeyDown));
    }
}
